using System.Globalization;
using System.Text.RegularExpressions;

namespace Baremetal.Shared.Imaging;

/// <summary>Parses text output from <c>dism /Get-ImageInfo</c> or <c>/Get-WimInfo</c>.</summary>
public static class DismWimInfoParser
{
    private static readonly Regex IndexLine = new(
        @"^\s*Index\s*:\s*(?<v>\d+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FieldLine = new(
        @"^\s*(?<k>Name|Description|Architecture|Version|Size)\s*:\s*(?<v>.*)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<ImageEditionInfo> Parse(string dismOutput)
    {
        if (string.IsNullOrWhiteSpace(dismOutput))
        {
            return Array.Empty<ImageEditionInfo>();
        }

        var editions = new List<ImageEditionInfo>();
        ImageEditionDraft? current = null;

        foreach (var rawLine in dismOutput.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
        {
            var line = rawLine.TrimEnd();
            var indexMatch = IndexLine.Match(line);
            if (indexMatch.Success)
            {
                if (current is not null)
                {
                    editions.Add(current.ToInfo());
                }

                current = new ImageEditionDraft
                {
                    Index = int.Parse(indexMatch.Groups["v"].Value, CultureInfo.InvariantCulture),
                };
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var field = FieldLine.Match(line);
            if (!field.Success)
            {
                continue;
            }

            var key = field.Groups["k"].Value;
            var value = field.Groups["v"].Value.Trim();
            switch (key.ToLowerInvariant())
            {
                case "name":
                    current.Name = value;
                    break;
                case "description":
                    current.Description = value;
                    break;
                case "architecture":
                    current.Architecture = value;
                    break;
                case "version":
                    current.Version = value;
                    break;
            }
        }

        if (current is not null)
        {
            editions.Add(current.ToInfo());
        }

        return editions;
    }

    private sealed class ImageEditionDraft
    {
        public int Index { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string? Architecture { get; set; }
        public string? Version { get; set; }

        public ImageEditionInfo ToInfo() => new()
        {
            Index = Index,
            Name = Name,
            Description = Description,
            Architecture = Architecture,
            Version = Version,
        };
    }
}
