using System.Net;

namespace Baremetal.Shared.Media;

/// <summary>
/// Secure automated provider for Microsoft Evaluation Center Windows media. Its versioned aka.ms
/// links and SHA-256 values are published by Microsoft and intentionally kept separate from MCT discovery.
/// </summary>
public sealed class MicrosoftEvaluationMediaProvider : IMediaProvider, IMediaProviderCapabilities
{
    private static readonly MicrosoftHostPolicy HostPolicy = new(new[]
    {
        "aka.ms",
        "go.microsoft.com",
        "software-static.download.prss.microsoft.com",
        "software.download.prss.microsoft.com",
    });

    private static readonly IReadOnlyList<EvaluationMedia> Media =
    [
        new("en-us", "English (United States)", "https://aka.ms/Win11E-ISO-25H2-en-us", "A61ADEAB895EF5A4DB436E0A7011C92A2FF17BB0357F58B13BBC4062E535E7B9"),
        new("en-gb", "English (United Kingdom)", "https://aka.ms/Win11E-ISO-25H2-en-gb", "6E861B93EB9501182AD2E4DC3FA8C411AFB6D7ED86A8CCBE37CA67D75470B95F"),
        new("zh-cn", "Chinese (Simplified)", "https://aka.ms/Win11E-ISO-25H2-zh-cn", "7B4AC87391B659F7724229682B642256289A1C00504056249F0F12029157D3D2"),
        new("zh-tw", "Chinese (Traditional)", "https://aka.ms/Win11E-ISO-25H2-zh-tw", "89626DA8FDFDD8D03C31BC911BC525145C9E07E3A5F1C299E0645F0AB7E38096"),
        new("fr-fr", "French", "https://aka.ms/Win11E-ISO-25H2-fr-fr", "300C8A8C470CC94B8502D2851F72A0EFC96F5699387DE86AC2E469544C9DE880"),
        new("de-de", "German", "https://aka.ms/Win11E-ISO-25H2-de-de", "056B8920FE23BA8ACE54895DF76F0926D7A71EEB8FDAA8F94FF8290CB18A540B"),
        new("it-it", "Italian", "https://aka.ms/Win11E-ISO-25H2-it-it", "969AA6A756DB8679F32FA0BDED6AED96758A69D4B04F6E966C8DB849FF122600"),
        new("ja-jp", "Japanese", "https://aka.ms/Win11E-ISO-25H2-ja-jp", "D86956634D5EE8EC91AC8E7C0B28A0F7E58D3A5B661BF661A1220E6A3F4649CE"),
        new("ko-kr", "Korean", "https://aka.ms/Win11E-ISO-25H2-ko-kr", "3098938EDAEA0A5D59E3D966514A4C0D1CBFD4F6CAE9D35CEB079FC3272099A4"),
        new("pt-br", "Portuguese (Brazil)", "https://aka.ms/Win11E-ISO-25H2-pt-br", "A5D6A86A9553BB730D1B723233108E90C1B9499F7284137218865919D4189DDD"),
        new("es-es", "Spanish", "https://aka.ms/Win11E-ISO-25H2-es-es", "DE1A797B6795B329AED61982FF6194CA53B13A225506332CFF96D52E4BE2841D"),
    ];

    private readonly IHttpMediaClient _http;

    public MicrosoftEvaluationMediaProvider(IHttpMediaClient? http = null)
    {
        _http = http ?? new HttpMediaClient();
    }

    public string Name => "Microsoft Evaluation Center";
    public bool SupportsAutomatedAcquisition => true;
    public string? AcquisitionLimitation =>
        "Windows 11 Enterprise Evaluation is time-limited evaluation media; it is not consumer retail media.";

    public Task<MediaCatalog> GetCatalogAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new MediaCatalog(
        [
            new MediaProduct(
                "windows-11-enterprise-evaluation",
                "Windows 11 Enterprise Evaluation",
                [
                    new MediaRelease(
                        "25h2",
                        "25H2 (90-day evaluation)",
                        [
                            new MediaArchitectureOption(
                                MediaArchitecture.X64,
                                Media.Select(media => new MediaLanguage(media.LanguageTag, media.LanguageName)).ToList()),
                        ]),
                ]),
        ]));

    public async Task<MediaDescriptor> ResolveAsync(
        MediaSelection selection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (!selection.ProductId.Equals("windows-11-enterprise-evaluation", StringComparison.OrdinalIgnoreCase) ||
            !selection.ReleaseId.Equals("25h2", StringComparison.OrdinalIgnoreCase) ||
            selection.Architecture != MediaArchitecture.X64)
        {
            throw new MediaProviderException(
                $"Microsoft Evaluation Center does not contain '{selection.Identity}'.");
        }

        var media = Media.SingleOrDefault(item =>
            item.LanguageTag.Equals(selection.LanguageTag, StringComparison.OrdinalIgnoreCase));
        if (media is null)
        {
            throw new MediaProviderException(
                $"Microsoft Evaluation Center does not contain language '{selection.LanguageTag}'.");
        }

        var resolved = await FollowRedirectsAsync(new Uri(media.AkaUri), cancellationToken);
        var fileName = Path.GetFileName(resolved.Uri.LocalPath);
        if (!MctCatalogParser.IsSafeFileName(fileName))
        {
            throw new MediaProviderException("Evaluation Center resolved an unsafe media filename.");
        }

        return new MediaDescriptor(
            selection,
            resolved.Uri,
            fileName,
            resolved.ContentLength,
            null,
            resolved.Uri.Host)
        {
            ExpectedHash = media.Sha256,
            ExpectedHashAlgorithm = MediaHashAlgorithm.Sha256,
        };
    }

    private async Task<ResolvedEndpoint> FollowRedirectsAsync(
        Uri initial,
        CancellationToken cancellationToken)
    {
        var current = initial;
        for (var hop = 0; hop < 6; hop++)
        {
            HostPolicy.RequireAllowed(current, "Evaluation Center redirect");
            using var response = await _http.GetAsync(current, cancellationToken);
            if (!IsRedirect(response.StatusCode))
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new MediaProviderException(
                        $"Evaluation Center request failed with HTTP {(int)response.StatusCode}.");
                }

                return new ResolvedEndpoint(current, response.Content.Headers.ContentLength);
            }

            var location = response.Headers.Location ??
                throw new MediaProviderException("Evaluation Center redirect did not specify Location.");
            current = location.IsAbsoluteUri ? location : new Uri(current, location);
        }

        throw new MediaProviderException("Evaluation Center redirect limit exceeded.");
    }

    private static bool IsRedirect(HttpStatusCode status) => status is
        HttpStatusCode.Moved or
        HttpStatusCode.Redirect or
        HttpStatusCode.RedirectMethod or
        HttpStatusCode.TemporaryRedirect or
        HttpStatusCode.PermanentRedirect;

    private sealed record EvaluationMedia(
        string LanguageTag,
        string LanguageName,
        string AkaUri,
        string Sha256);

    private sealed record ResolvedEndpoint(Uri Uri, long? ContentLength);
}
