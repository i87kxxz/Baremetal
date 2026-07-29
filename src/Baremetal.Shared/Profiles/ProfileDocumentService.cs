using System.Text.Json;
using System.Text.Json.Serialization;
using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Validation;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Baremetal.Shared.Profiles;

/// <summary>
/// Default profile document service: wizard DTO → model → YAML, schema validation, import/export.
/// YAML property names follow <see cref="JsonPropertyNameAttribute"/> on the shared models.
/// </summary>
public sealed class ProfileDocumentService : IProfileDocumentService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        // YamlDotNet object graphs often surface numeric scalars as strings.
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    private static readonly ISerializer YamlSerializer = new SerializerBuilder()
        .WithNamingConvention(NullNamingConvention.Instance)
        .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
        .Build();

    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder()
        .IgnoreUnmatchedProperties()
        .Build();

    public ProvisionProfile Build(ProfileWizardInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var profile = new ProvisionProfile
        {
            Name = input.Name?.Trim() ?? string.Empty,
            Disk = new DiskConfig
            {
                Layout = string.IsNullOrWhiteSpace(input.DiskLayout) ? "efi-single" : input.DiskLayout.Trim(),
                Selector = new DiskSelector
                {
                    BusType = string.IsNullOrWhiteSpace(input.BusType) ? "any" : input.BusType.Trim(),
                    MinimumSizeGib = input.MinimumSizeGib > 0 ? input.MinimumSizeGib : 32,
                    ExcludeRemovable = input.ExcludeRemovable,
                    ExcludeWinPeMedia = input.ExcludeWinPeMedia,
                    Serial = NullIfWhiteSpace(input.PreferredSerial),
                },
            },
            Image = new ImageConfig
            {
                Kind = input.ImageKind?.Trim() ?? string.Empty,
                Type = string.IsNullOrWhiteSpace(input.ImageType) ? "wim" : input.ImageType.Trim(),
                Path = input.ImagePath?.Trim() ?? string.Empty,
                Index = input.ImageIndex < 1 ? 1 : input.ImageIndex,
            },
            Hostname = NullIfWhiteSpace(input.Hostname),
        };

        profile.Locale = BuildLocale(input);
        profile.Oobe = BuildOobe(input);
        profile.Security = BuildSecurity(input);

        var user = BuildUser(input);
        if (user is not null)
        {
            profile.Users.Add(user);
        }

        return profile;
    }

    public string ToYaml(ProvisionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var json = JsonSerializer.Serialize(profile, JsonOptions);
        using var doc = JsonDocument.Parse(json);
        var graph = ConvertElement(doc.RootElement);
        return YamlSerializer.Serialize(graph);
    }

    public ProvisionProfile FromYaml(string yaml)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(yaml);

        var trimmed = yaml.TrimStart();
        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return JsonSerializer.Deserialize<ProvisionProfile>(yaml, JsonOptions)
                   ?? throw new InvalidOperationException("JSON profile deserialized to null.");
        }

        object? yamlObject;
        try
        {
            yamlObject = YamlDeserializer.Deserialize<object>(yaml);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Invalid YAML profile: {ex.Message}", ex);
        }

        if (yamlObject is null)
        {
            throw new InvalidOperationException("YAML profile document was empty.");
        }

        var json = JsonSerializer.Serialize(YamlProfileGraph.Normalize(yamlObject));
        return JsonSerializer.Deserialize<ProvisionProfile>(json, JsonOptions)
               ?? throw new InvalidOperationException("YAML profile deserialized to null.");
    }

    public ProfileValidationResult Validate(ProvisionProfile profile, string? schemaPath = null) =>
        ProfileSchemaValidator.Validate(profile, schemaPath);

    public ProfileValidationResult ValidateYaml(string yaml, string? schemaPath = null) =>
        ProfileSchemaValidator.ValidateYamlText(yaml, schemaPath);

    public string RoundTripYaml(string yaml)
    {
        var model = FromYaml(yaml);
        return ToYaml(model);
    }

    public void ExportFile(ProvisionProfile profile, string path)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(full, ToYaml(profile));
    }

    public ProvisionProfile ImportFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            throw new FileNotFoundException("Profile file not found.", full);
        }

        return FromYaml(File.ReadAllText(full));
    }

    private static LocaleConfig? BuildLocale(ProfileWizardInput input)
    {
        var language = NullIfWhiteSpace(input.Language);
        var region = NullIfWhiteSpace(input.Region);
        var keyboard = NullIfWhiteSpace(input.Keyboard);
        var timezone = NullIfWhiteSpace(input.Timezone);
        if (language is null && region is null && keyboard is null && timezone is null)
        {
            return null;
        }

        return new LocaleConfig
        {
            Language = language,
            Region = region,
            Keyboard = keyboard,
            Timezone = timezone,
        };
    }

    private static OobeConfig? BuildOobe(ProfileWizardInput input)
    {
        if (input.CreateLocalAccounts is null && input.HideSupportedPages is null)
        {
            return null;
        }

        return new OobeConfig
        {
            CreateLocalAccounts = input.CreateLocalAccounts,
            HideSupportedPages = input.HideSupportedPages,
        };
    }

    private static SecurityConfig? BuildSecurity(ProfileWizardInput input)
    {
        if (input.CleanupUnattendSecrets is null)
        {
            return null;
        }

        return new SecurityConfig
        {
            CleanupUnattendSecrets = input.CleanupUnattendSecrets,
        };
    }

    private static UserAccount? BuildUser(ProfileWizardInput input)
    {
        var name = NullIfWhiteSpace(input.UserName);
        if (name is null)
        {
            return null;
        }

        var mode = NullIfWhiteSpace(input.PasswordMode)
                   ?? throw new ArgumentException(
                       "PasswordMode is required when UserName is set (prompt or generated; no plaintext).",
                       nameof(input));

        var password = new PasswordSpec { Mode = mode };
        if (string.Equals(mode, "generated", StringComparison.OrdinalIgnoreCase))
        {
            // Schema requires output for generated; Studio wizard defaults match demo.yaml.
            password.Output = NullIfWhiteSpace(input.PasswordOutput) ?? "file";
            if (string.Equals(password.Output, "file", StringComparison.OrdinalIgnoreCase))
            {
                password.Destination = NullIfWhiteSpace(input.PasswordDestination) ?? "provisioning-media";
            }
            else
            {
                password.Destination = NullIfWhiteSpace(input.PasswordDestination);
            }
        }
        else
        {
            password.Output = NullIfWhiteSpace(input.PasswordOutput);
            password.Destination = NullIfWhiteSpace(input.PasswordDestination);
        }

        return new UserAccount
        {
            Name = name,
            Groups = input.UserGroups is { Count: > 0 }
                ? input.UserGroups.Where(static g => !string.IsNullOrWhiteSpace(g)).Select(static g => g.Trim()).ToList()
                : new List<string>(),
            Password = password,
        };
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object? ConvertElement(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(static p => p.Name, static p => ConvertElement(p.Value), StringComparer.Ordinal),
            JsonValueKind.Array => element.EnumerateArray().Select(ConvertElement).ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => element.TryGetInt64(out var l)
                ? l
                : element.TryGetDouble(out var d) ? d : element.GetRawText(),
            JsonValueKind.Null => null,
            _ => element.GetRawText(),
        };
}
