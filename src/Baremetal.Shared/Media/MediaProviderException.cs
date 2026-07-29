namespace Baremetal.Shared.Media;

public sealed class MediaProviderException : Exception
{
    public MediaProviderException(string message) : base(message) { }
    public MediaProviderException(string message, Exception innerException) : base(message, innerException) { }
}
