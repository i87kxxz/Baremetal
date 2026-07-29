using Baremetal.Shared.Models.Profile;
using Baremetal.Shared.Validation;

namespace Baremetal.Shared.Profiles;

/// <summary>
/// Builds, serializes, validates, and round-trips provision profile YAML documents.
/// </summary>
public interface IProfileDocumentService
{
    /// <summary>Maps wizard-like input into a durable <see cref="ProvisionProfile"/> (no plaintext passwords).</summary>
    ProvisionProfile Build(ProfileWizardInput input);

    /// <summary>Serialize a profile to YAML using schema property names.</summary>
    string ToYaml(ProvisionProfile profile);

    /// <summary>Deserialize YAML (or JSON) text into a <see cref="ProvisionProfile"/>.</summary>
    ProvisionProfile FromYaml(string yaml);

    /// <summary>Validate a profile model against <c>schemas/profile.schema.json</c>.</summary>
    ProfileValidationResult Validate(ProvisionProfile profile, string? schemaPath = null);

    /// <summary>Validate YAML/JSON text against <c>schemas/profile.schema.json</c>.</summary>
    ProfileValidationResult ValidateYaml(string yaml, string? schemaPath = null);

    /// <summary>Import YAML → model → re-export YAML (round-trip).</summary>
    string RoundTripYaml(string yaml);

    /// <summary>Write a profile as YAML to <paramref name="path"/>.</summary>
    void ExportFile(ProvisionProfile profile, string path);

    /// <summary>Read a profile YAML/JSON file from <paramref name="path"/>.</summary>
    ProvisionProfile ImportFile(string path);
}
