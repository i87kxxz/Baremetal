using System.Text;
using System.Xml.Linq;

namespace Baremetal.Shared.Imaging;

/// <summary>
/// Reads edition metadata from a WIM/ESD file by parsing the embedded XML resource.
/// Does not require DISM elevation. Read-only.
/// </summary>
public static class WimXmlMetadataReader
{
    private static readonly byte[] WimTag = "MSWIM\0\0\0"u8.ToArray();

    /// <summary>RESHDR_FLAG_COMPRESSED — XML must be decompressed (unsupported here).</summary>
    private const byte ReshdrFlagCompressed = 0x04;

    public static IReadOnlyList<ImageEditionInfo> TryRead(string wimOrEsdPath)
    {
        if (string.IsNullOrWhiteSpace(wimOrEsdPath) || !File.Exists(wimOrEsdPath))
        {
            return Array.Empty<ImageEditionInfo>();
        }

        try
        {
            using var stream = File.Open(wimOrEsdPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 208)
            {
                return Array.Empty<ImageEditionInfo>();
            }

            Span<byte> header = stackalloc byte[208];
            if (stream.Read(header) < 208)
            {
                return Array.Empty<ImageEditionInfo>();
            }

            if (!header[..8].SequenceEqual(WimTag))
            {
                return Array.Empty<ImageEditionInfo>();
            }

            // XmlData is RESHDR_DISK_SHORT at offset 72 (24 bytes):
            //   size_in_wim : 56-bit LE, flags : 1 byte, offset : u64, original_size : u64
            if (!TryReadReshdr(header[72..96], out var xmlOffset, out var xmlSizeInWim, out var xmlFlags, out _))
            {
                return Array.Empty<ImageEditionInfo>();
            }

            if ((xmlFlags & ReshdrFlagCompressed) != 0)
            {
                // Compressed XML would need WIM chunk decompression (XPRESS/LZX/LZMS).
                return Array.Empty<ImageEditionInfo>();
            }

            if (xmlOffset <= 0 || xmlSizeInWim <= 0 || xmlSizeInWim > 64 * 1024 * 1024)
            {
                return Array.Empty<ImageEditionInfo>();
            }

            if (xmlOffset + xmlSizeInWim > stream.Length)
            {
                return Array.Empty<ImageEditionInfo>();
            }

            stream.Position = xmlOffset;
            var xmlBytes = new byte[xmlSizeInWim];
            var read = 0;
            while (read < xmlBytes.Length)
            {
                var n = stream.Read(xmlBytes, read, xmlBytes.Length - read);
                if (n <= 0)
                {
                    break;
                }

                read += n;
            }

            if (read < xmlBytes.Length)
            {
                return Array.Empty<ImageEditionInfo>();
            }

            // XML may be UTF-16 LE (common in WIM) or UTF-8.
            string xmlText;
            if (xmlBytes.Length >= 2 && xmlBytes[0] == 0xFF && xmlBytes[1] == 0xFE)
            {
                xmlText = Encoding.Unicode.GetString(xmlBytes, 2, xmlBytes.Length - 2);
            }
            else if (xmlBytes.Length >= 2 && xmlBytes[1] == 0x00)
            {
                xmlText = Encoding.Unicode.GetString(xmlBytes);
            }
            else
            {
                xmlText = Encoding.UTF8.GetString(xmlBytes);
            }

            return ParseWimXml(xmlText);
        }
        catch
        {
            return Array.Empty<ImageEditionInfo>();
        }
    }

    /// <summary>Parse a 24-byte WIM RESHDR_DISK_SHORT.</summary>
    internal static bool TryReadReshdr(
        ReadOnlySpan<byte> reshdr24,
        out long offset,
        out long sizeInWim,
        out byte flags,
        out long originalSize)
    {
        offset = 0;
        sizeInWim = 0;
        flags = 0;
        originalSize = 0;

        if (reshdr24.Length < 24)
        {
            return false;
        }

        Span<byte> size8 = stackalloc byte[8];
        reshdr24[..7].CopyTo(size8);
        sizeInWim = BitConverter.ToInt64(size8);
        flags = reshdr24[7];
        offset = BitConverter.ToInt64(reshdr24[8..16]);
        originalSize = BitConverter.ToInt64(reshdr24[16..24]);
        return sizeInWim > 0 && offset > 0;
    }

    internal static IReadOnlyList<ImageEditionInfo> ParseWimXml(string xmlText)
    {
        if (string.IsNullOrWhiteSpace(xmlText))
        {
            return Array.Empty<ImageEditionInfo>();
        }

        var doc = XDocument.Parse(xmlText, LoadOptions.None);
        var images = doc.Root?.Elements().Where(e =>
            e.Name.LocalName.Equals("IMAGE", StringComparison.OrdinalIgnoreCase)).ToList()
            ?? new List<XElement>();

        var list = new List<ImageEditionInfo>();
        var ordinal = 1;
        foreach (var image in images)
        {
            var indexAttr = image.Attribute("INDEX")?.Value
                ?? image.Attribute("Index")?.Value;
            var index = int.TryParse(indexAttr, out var parsed) ? parsed : ordinal;

            string? name = image.Elements().FirstOrDefault(e =>
                e.Name.LocalName.Equals("NAME", StringComparison.OrdinalIgnoreCase))?.Value;
            string? arch = image.Elements().FirstOrDefault(e =>
                e.Name.LocalName.Equals("WINDOWS", StringComparison.OrdinalIgnoreCase))
                ?.Elements().FirstOrDefault(e =>
                    e.Name.LocalName.Equals("ARCH", StringComparison.OrdinalIgnoreCase))?.Value;
            string? version = null;
            var windows = image.Elements().FirstOrDefault(e =>
                e.Name.LocalName.Equals("WINDOWS", StringComparison.OrdinalIgnoreCase));
            if (windows is not null)
            {
                var major = windows.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("VERSION", StringComparison.OrdinalIgnoreCase))
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("MAJOR", StringComparison.OrdinalIgnoreCase))?.Value;
                var minor = windows.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("VERSION", StringComparison.OrdinalIgnoreCase))
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("MINOR", StringComparison.OrdinalIgnoreCase))?.Value;
                var build = windows.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("VERSION", StringComparison.OrdinalIgnoreCase))
                    ?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("BUILD", StringComparison.OrdinalIgnoreCase))?.Value;
                if (!string.IsNullOrWhiteSpace(major))
                {
                    version = $"{major}.{minor ?? "0"}.{build ?? "0"}";
                }
            }

            // ARCH in WIM XML is often 0=x86, 9=x64, 12=ARM64
            var architecture = arch switch
            {
                "0" => "x86",
                "9" => "x64",
                "12" => "arm64",
                _ => string.IsNullOrWhiteSpace(arch) ? string.Empty : arch,
            };

            list.Add(new ImageEditionInfo
            {
                Index = index,
                Name = string.IsNullOrWhiteSpace(name) ? $"Image {index}" : name.Trim(),
                Architecture = architecture,
                Version = version ?? string.Empty,
            });
            ordinal++;
        }

        return list;
    }
}
