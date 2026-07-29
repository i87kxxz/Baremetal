using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace Baremetal.Shared.Media;

/// <summary>Parses the small provider-owned projection of MCT catalog XML. Unknown elements are ignored.</summary>
internal static class MctCatalogParser
{
    private static readonly Regex BuildPrefix = new(
        @"^(?<build>\d{5})(?:\.(?<revision>\d+))?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static bool IsRecognizedCatalog(string xml)
    {
        try
        {
            var document = XDocument.Parse(xml, LoadOptions.None);
            return (NameIs(document.Root, "MCT") &&
                    document.Descendants().Any(e => NameIs(e, "PublishedMedia")) &&
                    document.Descendants().Any(e => NameIs(e, "File") && ChildValue(e, "FilePath") is not null))
                || document.Descendants().Any(e => NameIs(e, "Download") || NameIs(e, "Media"));
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    internal static IReadOnlyList<MctCatalogEntry> Parse(string xml)
    {
        try
        {
            var document = XDocument.Parse(xml, LoadOptions.None);
            var entries = ParseCurrentMctLayout(document);
            if (entries.Count == 0)
            {
                entries = document.Descendants().Where(e => NameIs(e, "Download") || NameIs(e, "Media"))
                .Select(ParseEntry)
                .Where(e => e is not null)
                .Cast<MctCatalogEntry>()
                .ToList();
            }

            if (entries.Count == 0)
            {
                throw new MediaProviderException("MCT catalog contains no usable media entries.");
            }

            return entries;
        }
        catch (MediaProviderException) { throw; }
        catch (Exception ex) when (ex is System.Xml.XmlException or ArgumentException)
        {
            throw new MediaProviderException("MCT catalog XML is malformed.", ex);
        }
    }

    private static List<MctCatalogEntry> ParseCurrentMctLayout(XDocument document)
    {
        if (!NameIs(document.Root, "MCT"))
        {
            return [];
        }

        var x64Files = document.Descendants()
            .Where(e => NameIs(e, "File"))
            .Where(e => string.Equals(ChildValue(e, "Architecture"), "x64", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // The current catalog repeats one physical ESD for every edition it contains and also lists
        // enterprise volume media. Edition remains a post-inspection choice, so prefer the consumer
        // multi-edition ESD and collapse those repeated edition rows.
        var consumerFiles = x64Files
            .Where(e => (ChildValue(e, "FileName") ?? string.Empty)
                .Contains("_CLIENTCONSUMER_RET_", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var candidates = consumerFiles.Count > 0 ? consumerFiles : x64Files;

        return candidates
            .Select(ParseCurrentFile)
            .Where(e => e is not null)
            .Cast<MctCatalogEntry>()
            .GroupBy(e => new
            {
                Product = e.ProductId.ToUpperInvariant(),
                Release = e.ReleaseId.ToUpperInvariant(),
                Language = e.LanguageTag.ToUpperInvariant(),
            })
            .Select(group => group.First())
            .ToList();
    }

    private static MctCatalogEntry? ParseCurrentFile(XElement element)
    {
        var fileName = ChildValue(element, "FileName");
        var url = ChildValue(element, "FilePath");
        var language = ChildValue(element, "LanguageCode");
        if (!IsSafeFileName(fileName) || string.IsNullOrWhiteSpace(url) ||
            string.IsNullOrWhiteSpace(language) ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var buildMatch = BuildPrefix.Match(fileName!);
        var build = buildMatch.Success ? buildMatch.Groups["build"].Value : "current";
        var revision = buildMatch.Success && buildMatch.Groups["revision"].Success
            ? buildMatch.Groups["revision"].Value
            : null;
        var identity = InferWindowsIdentity(build, revision);

        _ = long.TryParse(ChildValue(element, "Size"), out var length);
        return new MctCatalogEntry(
            identity.ProductId,
            identity.ProductName,
            identity.ReleaseId,
            identity.ReleaseName,
            language,
            ChildValue(element, "Language") ?? language,
            uri,
            fileName!,
            length > 0 ? length : null,
            ChildValue(element, "Sha1"));
    }

    private static WindowsIdentity InferWindowsIdentity(string build, string? revision) => build switch
    {
        "19041" or "19042" or "19043" or "19044" or "19045" =>
            new("windows-10", "Windows 10", "22h2", $"22H2 (build {BuildLabel(build, revision)})"),
        "22000" =>
            new("windows-11", "Windows 11", "21h2", $"21H2 (build {BuildLabel(build, revision)})"),
        "22621" =>
            new("windows-11", "Windows 11", "22h2", $"22H2 (build {BuildLabel(build, revision)})"),
        "22631" =>
            new("windows-11", "Windows 11", "23h2", $"23H2 (build {BuildLabel(build, revision)})"),
        "26100" =>
            new("windows-11", "Windows 11", "24h2", $"24H2 (build {BuildLabel(build, revision)})"),
        "26200" =>
            new("windows-11", "Windows 11", "25h2", $"25H2 (build {BuildLabel(build, revision)})"),
        _ =>
            new("windows-client", "Windows", "build-" + build, $"Build {BuildLabel(build, revision)}"),
    };

    private static string BuildLabel(string build, string? revision) =>
        string.IsNullOrWhiteSpace(revision) ? build : build + "." + revision;

    private static MctCatalogEntry? ParseEntry(XElement element)
    {
        var url = Value(element, "url", "uri", "downloadUrl");
        var product = Value(element, "productId", "product") ?? AncestorValue(element, "Product", "id", "productId");
        var release = Value(element, "releaseId", "release") ?? AncestorValue(element, "Release", "id", "releaseId");
        var language = Value(element, "language", "languageTag", "lang") ?? AncestorValue(element, "Language", "tag", "id", "language");
        var architecture = Value(element, "architecture", "arch") ?? AncestorValue(element, "Architecture", "name", "arch");
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(product) ||
            string.IsNullOrWhiteSpace(release) || string.IsNullOrWhiteSpace(language) ||
            !string.Equals(architecture, "x64", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var fileName = Value(element, "fileName", "filename") ?? Path.GetFileName(uri.LocalPath);
        if (!IsSafeFileName(fileName))
        {
            throw new MediaProviderException("MCT catalog contains an unsafe media filename.");
        }

        var lengthText = Value(element, "length", "size");
        _ = long.TryParse(lengthText, out var length);
        return new MctCatalogEntry(
            product, Value(element, "productName") ?? product,
            release, Value(element, "releaseName") ?? release,
            language, Value(element, "languageName") ?? language,
            uri, fileName, length > 0 ? length : null,
            Value(element, "sha1", "sha-1", "hash"));
    }

    internal static bool IsSafeFileName(string? value) => !string.IsNullOrWhiteSpace(value) &&
        value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
        !value.Contains("..", StringComparison.Ordinal) &&
        !value.Contains('/') && !value.Contains('\\') &&
        (value.EndsWith(".iso", StringComparison.OrdinalIgnoreCase) ||
         value.EndsWith(".esd", StringComparison.OrdinalIgnoreCase) ||
         value.EndsWith(".wim", StringComparison.OrdinalIgnoreCase));

    private static bool NameIs(XElement? element, string name) =>
        element is not null && element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);
    private static string? Value(XElement e, params string[] names) => names.Select(n => e.Attribute(n)?.Value ?? e.Elements().FirstOrDefault(x => NameIs(x, n))?.Value).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
    private static string? AncestorValue(XElement e, string ancestorName, params string[] names) => e.Ancestors().FirstOrDefault(a => NameIs(a, ancestorName)) is { } ancestor ? Value(ancestor, names) : null;
    private static string? ChildValue(XElement element, string name) =>
        element.Elements().FirstOrDefault(e => NameIs(e, name))?.Value is { } value &&
        !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;

    private sealed record WindowsIdentity(
        string ProductId,
        string ProductName,
        string ReleaseId,
        string ReleaseName);
}

internal sealed record MctCatalogEntry(
    string ProductId, string ProductName,
    string ReleaseId, string ReleaseName,
    string LanguageTag, string LanguageName,
    Uri Uri, string FileName, long? ContentLength, string? Sha1);
