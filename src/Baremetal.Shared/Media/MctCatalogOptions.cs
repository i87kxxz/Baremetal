namespace Baremetal.Shared.Media;

public sealed class MctCatalogOptions
{
    /// <summary>Undocumented MCT fwlink. This endpoint is replaceable behind IMediaProvider.</summary>
    public Uri CatalogUri { get; init; } = new("https://go.microsoft.com/fwlink/?LinkId=2156292");
    public TimeSpan CacheTtl { get; init; } = TimeSpan.FromHours(6);
    public string CachePath { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Baremetal", "media", "mct-products-cache.json");
}
