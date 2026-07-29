namespace Baremetal.Shared.Media;

/// <summary>Optional additive metadata describing whether a provider can return secure download descriptors.</summary>
public interface IMediaProviderCapabilities
{
    bool SupportsAutomatedAcquisition { get; }
    string? AcquisitionLimitation { get; }
}
