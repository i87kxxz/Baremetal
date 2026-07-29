namespace Baremetal.Shared.Imaging;

/// <summary>Outcome of <see cref="IImageInspector.Inspect"/> — never performs destructive image operations.</summary>
public sealed class ImageInspectResult
{
    public bool Succeeded { get; init; }

    public string? Error { get; init; }

    public ImageSourceInfo? Source { get; init; }

    public static ImageInspectResult Success(ImageSourceInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new ImageInspectResult { Succeeded = true, Source = source };
    }

    public static ImageInspectResult Failure(string error) =>
        new()
        {
            Succeeded = false,
            Error = string.IsNullOrWhiteSpace(error)
                ? "Image inspection failed."
                : error.Trim(),
        };
}
