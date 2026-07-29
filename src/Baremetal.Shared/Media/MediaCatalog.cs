namespace Baremetal.Shared.Media;

/// <summary>Provider-neutral choices for the Studio source download experience.</summary>
public sealed record MediaCatalog(IReadOnlyList<MediaProduct> Products)
{
    public static readonly MediaCatalog Empty = new(Array.Empty<MediaProduct>());
}

public sealed record MediaProduct(string Id, string DisplayName, IReadOnlyList<MediaRelease> Releases);

public sealed record MediaRelease(
    string Id,
    string DisplayName,
    IReadOnlyList<MediaArchitectureOption> Architectures);

public sealed record MediaArchitectureOption(
    MediaArchitecture Architecture,
    IReadOnlyList<MediaLanguage> Languages);

public sealed record MediaLanguage(string Tag, string DisplayName);
