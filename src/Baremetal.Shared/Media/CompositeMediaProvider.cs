namespace Baremetal.Shared.Media;

/// <summary>Combines replaceable providers while preserving the original IMediaProvider contract.</summary>
public sealed class CompositeMediaProvider : IMediaProvider, IMediaProviderCapabilities
{
    private readonly IReadOnlyList<IMediaProvider> _providers;

    public CompositeMediaProvider(IEnumerable<IMediaProvider> providers)
    {
        _providers = providers?.ToList() ?? throw new ArgumentNullException(nameof(providers));
        if (_providers.Count == 0)
        {
            throw new ArgumentException("At least one media provider is required.", nameof(providers));
        }
    }

    public string Name => "Microsoft media providers";
    public bool SupportsAutomatedAcquisition => _providers
        .OfType<IMediaProviderCapabilities>()
        .Any(capability => capability.SupportsAutomatedAcquisition);
    public string? AcquisitionLimitation => null;

    public async Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var products = new List<MediaProduct>();
        var failures = new List<Exception>();
        foreach (var provider in _providers)
        {
            try
            {
                var catalog = await provider.GetCatalogAsync(cancellationToken);
                products.AddRange(catalog.Products);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(ex);
            }
        }

        if (products.Count == 0 && failures.Count > 0)
        {
            throw new MediaProviderException(
                "No Microsoft media provider could supply a catalog.",
                new AggregateException(failures));
        }

        return new MediaCatalog(products);
    }

    public async Task<MediaDescriptor> ResolveAsync(
        MediaSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        foreach (var provider in _providers)
        {
            var catalog = await provider.GetCatalogAsync(cancellationToken);
            if (OwnsSelection(catalog, selection))
            {
                return await provider.ResolveAsync(selection, cancellationToken);
            }
        }

        throw new MediaProviderException($"No media provider owns selection '{selection.Identity}'.");
    }

    private static bool OwnsSelection(MediaCatalog catalog, MediaSelection selection) =>
        catalog.Products.Any(product =>
            product.Id.Equals(selection.ProductId, StringComparison.OrdinalIgnoreCase) &&
            product.Releases.Any(release =>
                release.Id.Equals(selection.ReleaseId, StringComparison.OrdinalIgnoreCase) &&
                release.Architectures.Any(architecture =>
                    architecture.Architecture == selection.Architecture &&
                    architecture.Languages.Any(language =>
                        language.Tag.Equals(selection.LanguageTag, StringComparison.OrdinalIgnoreCase)))));
}
