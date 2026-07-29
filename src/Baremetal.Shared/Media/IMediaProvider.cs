namespace Baremetal.Shared.Media;

/// <summary>
/// Pluggable source of Microsoft-hosted media metadata. Implementations are responsible for source-host
/// validation; the transfer layer only consumes a freshly resolved descriptor.
/// </summary>
public interface IMediaProvider
{
    string Name { get; }

    Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default);

    /// <summary>Resolve a fresh CDN URL for a selection. Never return a previously cached CDN URL.</summary>
    Task<MediaDescriptor> ResolveAsync(MediaSelection selection, CancellationToken cancellationToken = default);
}
