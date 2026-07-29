namespace Baremetal.Shared.Media;

public interface ICatalogPayloadExtractor
{
    string ExtractXml(byte[] payload);
}
