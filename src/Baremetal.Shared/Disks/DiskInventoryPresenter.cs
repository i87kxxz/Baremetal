using System.Globalization;
using System.Text;

namespace Baremetal.Shared.Disks;

/// <summary>Formats read-only disk inventory for Studio lists (display-only; no mutate).</summary>
public static class DiskInventoryPresenter
{
    /// <summary>One display line per disk, ordered by disk number.</summary>
    public static IReadOnlyList<string> FormatLines(IEnumerable<DiskInventoryItem> disks)
    {
        ArgumentNullException.ThrowIfNull(disks);

        return disks
            .OrderBy(static d => d.Number)
            .Select(static d => d.DisplayText)
            .ToArray();
    }

    /// <summary>
    /// Human summary for empty / multi-disk presentation.
    /// Empty inventory returns a clear "no disks" message; multi-disk returns a numbered list.
    /// </summary>
    public static string FormatList(DiskInventoryResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (!result.Succeeded)
        {
            return string.IsNullOrWhiteSpace(result.Error)
                ? "Disk inventory unavailable."
                : result.Error!;
        }

        if (result.Disks.Count == 0)
        {
            return "No disks present.";
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{result.Disks.Count} disk(s):");
        var index = 1;
        foreach (var line in FormatLines(result.Disks))
        {
            sb.AppendLine();
            sb.Append(CultureInfo.InvariantCulture, $"  {index}. {line}");
            index++;
        }

        return sb.ToString();
    }
}
