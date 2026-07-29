using System.IO;

namespace Baremetal.Studio.Services;

/// <summary>
/// Locates the baremetal repository root (directory containing <c>scripts/invoke-engine.ps1</c>).
/// </summary>
public static class RepositoryRootLocator
{
    public static string Find(string? startDirectory = null)
    {
        foreach (var start in new[]
                 {
                     startDirectory,
                     Directory.GetCurrentDirectory(),
                     AppContext.BaseDirectory,
                 })
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            var dir = new DirectoryInfo(Path.GetFullPath(start));
            while (dir is not null)
            {
                var invoke = Path.Combine(dir.FullName, "scripts", "invoke-engine.ps1");
                if (File.Exists(invoke))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }
        }

        throw new InvalidOperationException(
            "Could not locate the baremetal repository root (scripts/invoke-engine.ps1).");
    }
}
