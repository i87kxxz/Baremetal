using System.Windows;

namespace Baremetal.Studio.Services;

/// <summary>Swaps application MergedDictionaries between Themes/LightTheme and Themes/DarkTheme.</summary>
public sealed class ThemeService
{
    private static readonly Uri LightUri = new("Themes/LightTheme.xaml", UriKind.Relative);
    private static readonly Uri DarkUri = new("Themes/DarkTheme.xaml", UriKind.Relative);

    public bool IsDark { get; private set; }

    public void Apply(bool dark)
    {
        IsDark = dark;
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var target = dark ? DarkUri : LightUri;
        var dictionaries = app.Resources.MergedDictionaries;
        dictionaries.Clear();
        dictionaries.Add(new ResourceDictionary { Source = target });
    }

    public void Toggle() => Apply(!IsDark);
}
