namespace Baremetal.Shared.Media;

/// <summary>Explicit host policy owned by the MCT provider; redirects are checked one hop at a time.</summary>
public sealed class MicrosoftHostPolicy
{
    private readonly HashSet<string> _allowedHosts;

    public MicrosoftHostPolicy(IEnumerable<string>? allowedHosts = null)
    {
        _allowedHosts = new HashSet<string>(allowedHosts ?? DefaultHosts, StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyCollection<string> DefaultHosts { get; } = new[]
    {
        "go.microsoft.com",
        "download.microsoft.com",
        "software-download.microsoft.com",
        "dl.delivery.mp.microsoft.com",
        "delivery.mp.microsoft.com",
    };

    public bool IsAllowed(Uri uri) =>
        uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
        _allowedHosts.Contains(uri.Host);

    public void RequireAllowed(Uri uri, string context)
    {
        if (!IsAllowed(uri))
        {
            throw new MediaProviderException($"{context} must use HTTPS and an allowed Microsoft host; rejected '{uri}'.");
        }
    }
}
