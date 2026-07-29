using System.IO;
using System.Text.RegularExpressions;
using Baremetal.Studio.ViewModels.Pages;

namespace Baremetal.Studio.Tests;

public class StudioViewsSafetyTests
{
    private static string StudioRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var studio = Path.Combine(dir.FullName, "src", "Baremetal.Studio");
            if (Directory.Exists(studio) && File.Exists(Path.Combine(dir.FullName, "src", "Baremetal.sln")))
            {
                return studio;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate src/Baremetal.Studio.");
    }

    [Fact]
    public void StudioViewsXaml_ContainsNoEraseCommandStrings()
    {
        var viewsDir = Path.Combine(StudioRoot(), "Views");
        Assert.True(Directory.Exists(viewsDir), viewsDir);

        // Erase-shaped tokens requested for Wave 5 UX-safety. Match command-like forms so
        // benign UI words (e.g. property names containing "Format") do not false-positive
        // when scanning non-XAML; XAML views must not contain these at all.
        var patterns = new (string Name, string Pattern)[]
        {
            ("Clear-Disk", @"Clear-Disk"),
            ("Format", @"\bFormat(-Volume|-Disk)?\b"),
            ("Wipe", @"\bWipe\b"),
            ("AllowDestructive", @"\bAllowDestructive\b"),
        };

        var violations = new List<string>();
        foreach (var file in Directory.GetFiles(viewsDir, "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var relative = Path.GetRelativePath(StudioRoot(), file);
            foreach (var (name, pattern) in patterns)
            {
                if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    violations.Add($"{relative} contains erase token '{name}'");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Studio Views XAML must not contain erase command strings: " + string.Join("; ", violations));
    }

    [Fact]
    public void StudioSource_ContainsNoClearDiskOrAllowDestructiveInvocations()
    {
        var studio = StudioRoot();
        var patterns = new[]
        {
            @"Clear-Disk\s+",
            @"\bAllowDestructive\b",
            @"Format-Volume\s+",
            @"\bWipe-Disk\b",
        };

        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(studio, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".xaml" or ".xaml.cs"))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (var pattern in patterns)
            {
                if (Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                {
                    violations.Add($"{Path.GetRelativePath(studio, file)} matches /{pattern}/");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Baremetal.Studio must not contain erase invocations: " + string.Join("; ", violations));
    }

    [Fact]
    public void LocaleAccountXaml_PasswordBox_DoesNotBindPlaintextPassword()
    {
        var xamlPath = Path.Combine(StudioRoot(), "Views", "LocaleAccountStepView.xaml");
        Assert.True(File.Exists(xamlPath), xamlPath);

        var xaml = File.ReadAllText(xamlPath);
        Assert.Contains("<PasswordBox", xaml, StringComparison.Ordinal);
        // Must not two-way bind Password/string into the ViewModel (would risk YAML leakage).
        Assert.DoesNotContain("Password=\"{Binding", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Text=\"{Binding Password", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Text=\"{Binding SecurePassword", xaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ReviewPageViewModel_RequiredSummaryFields_Checklist()
    {
        var required = ReviewPageViewModel.RequiredSummaryFields;
        var expected = new[]
        {
            nameof(ReviewPageViewModel.SummaryImagePath),
            nameof(ReviewPageViewModel.SummaryImageIndex),
            nameof(ReviewPageViewModel.SummaryEditionName),
            nameof(ReviewPageViewModel.SummaryDiskSerial),
            nameof(ReviewPageViewModel.SummaryDiskDisplay),
            nameof(ReviewPageViewModel.SummaryHostname),
            nameof(ReviewPageViewModel.SummaryLanguage),
            nameof(ReviewPageViewModel.SummaryRegion),
            nameof(ReviewPageViewModel.SummaryKeyboard),
            nameof(ReviewPageViewModel.SummaryTimezone),
            nameof(ReviewPageViewModel.SummaryUserName),
            nameof(ReviewPageViewModel.SummaryPasswordMode),
            nameof(ReviewPageViewModel.SummaryPasswordOutput),
            nameof(ReviewPageViewModel.YamlPreview),
        };

        Assert.Equal(expected, required);

        var vmType = typeof(ReviewPageViewModel);
        foreach (var name in required)
        {
            Assert.True(
                vmType.GetProperty(name) is not null,
                $"ReviewPageViewModel is missing required summary property '{name}'.");
        }

        // Safety: review surfaces mode/output, never a plaintext password value property.
        Assert.Null(vmType.GetProperty("SummaryPassword"));
        Assert.Null(vmType.GetProperty("SummaryPasswordValue"));
        Assert.Null(vmType.GetProperty("SummaryPlaintextPassword"));
    }
}
