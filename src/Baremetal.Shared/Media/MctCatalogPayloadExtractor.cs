using System.Diagnostics;
using System.Text;

namespace Baremetal.Shared.Media;

/// <summary>
/// Extracts the catalog document from products.cab using the Windows inbox expand.exe utility.
/// The archive member name is deliberately not assumed because expand.exe does not always preserve it.
/// </summary>
public sealed class MctCatalogPayloadExtractor : ICatalogPayloadExtractor
{
    public string ExtractXml(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var text = Encoding.UTF8.GetString(payload);
        if (text.TrimStart().StartsWith('<'))
        {
            return text;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new MediaProviderException("The MCT catalog is a CAB archive and requires Windows expand.exe.");
        }

        var directory = Path.Combine(Path.GetTempPath(), "baremetal-mct-" + Guid.NewGuid().ToString("N"));
        var extractionDirectory = Path.Combine(directory, "contents");
        Directory.CreateDirectory(extractionDirectory);
        var cab = Path.Combine(directory, "catalog.cab");
        try
        {
            File.WriteAllBytes(cab, payload);
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "expand.exe"),
                Arguments = $"-F:* \"{cab}\" \"{extractionDirectory}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new MediaProviderException("Could not start expand.exe to read the MCT catalog.");
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new MediaProviderException($"expand.exe could not extract the MCT catalog (exit {process.ExitCode}).");
            }

            var archiveFiles = Directory.EnumerateFiles(extractionDirectory, "*", SearchOption.AllDirectories).ToList();
            foreach (var archiveFile in archiveFiles)
            {
                string candidate;
                try
                {
                    candidate = File.ReadAllText(archiveFile, Encoding.UTF8);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    continue;
                }

                if (MctCatalogParser.IsRecognizedCatalog(candidate))
                {
                    return candidate;
                }
            }

            var members = archiveFiles.Count == 0
                ? "(none)"
                : string.Join(", ", archiveFiles.Select(Path.GetFileName));
            throw new MediaProviderException(
                $"MCT catalog archive contained no recognized catalog document. Members: {members}.");
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); } catch { /* best effort temporary cleanup */ }
        }
    }
}
