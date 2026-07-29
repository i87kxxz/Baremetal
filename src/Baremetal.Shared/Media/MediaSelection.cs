namespace Baremetal.Shared.Media;

/// <summary>Provider-neutral identity for a downloadable Windows image. Edition is deliberately excluded.</summary>
public sealed record MediaSelection(
    string ProductId,
    string ReleaseId,
    MediaArchitecture Architecture,
    string LanguageTag)
{
    public string Identity => string.Join("/", ProductId, ReleaseId, Architecture, LanguageTag);
}
