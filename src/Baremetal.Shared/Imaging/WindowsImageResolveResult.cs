namespace Baremetal.Shared.Imaging;

/// <summary>Outcome of <see cref="IWindowsImageResolver.Resolve"/>.</summary>
public sealed class WindowsImageResolveResult
{
    private WindowsImageResolveResult(bool succeeded, WindowsImageResolveSession? session, string? error)
    {
        Succeeded = succeeded;
        Session = session;
        Error = error;
    }

    public bool Succeeded { get; }

    /// <summary>Live session when <see cref="Succeeded"/>; dispose after payload copy.</summary>
    public WindowsImageResolveSession? Session { get; }

    public string? Error { get; }

    public static WindowsImageResolveResult Success(WindowsImageResolveSession session) =>
        new(true, session ?? throw new ArgumentNullException(nameof(session)), null);

    public static WindowsImageResolveResult Failure(string error) =>
        new(false, null, string.IsNullOrWhiteSpace(error) ? "Image resolve failed." : error);
}
