using System.Windows;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;

namespace Shengdong.Client.Ui;

/// <summary>
/// 运行时换肤：替换 Theme.Light / Theme.Dark 调色板字典，并同步 MaterialDesign 的基础主题。
/// 只有在这里读写主题，窗口本身不需要关心当前是深色还是浅色。
/// </summary>
public static class ThemeService
{
    private const string LightSource = "Ui/Theme.Light.xaml";
    private const string DarkSource = "Ui/Theme.Dark.xaml";

    public static bool IsDark { get; private set; }

    public static void Initialize()
    {
        var saved = AppServices.Settings.Theme;
        Apply(string.Equals(saved, "Dark", StringComparison.OrdinalIgnoreCase), persist: false);
    }

    public static void Toggle()
    {
        Apply(!IsDark);
    }

    public static void Apply(bool dark, bool persist = true)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        var dictionaries = app.Resources.MergedDictionaries;
        var replacement = new ResourceDictionary
        {
            Source = new Uri(dark ? DarkSource : LightSource, UriKind.Relative)
        };

        var existing = dictionaries.FirstOrDefault(dictionary =>
            dictionary.Source is { } source &&
            (source.OriginalString.EndsWith("Theme.Light.xaml", StringComparison.OrdinalIgnoreCase) ||
             source.OriginalString.EndsWith("Theme.Dark.xaml", StringComparison.OrdinalIgnoreCase)));

        if (existing is null)
        {
            dictionaries.Insert(0, replacement);
        }
        else
        {
            dictionaries[dictionaries.IndexOf(existing)] = replacement;
        }

        // MaterialDesign 的控件（下拉框、日期选择器、滚动条等）跟随同一套明暗设置。
        var palette = new PaletteHelper();
        var theme = palette.GetTheme();
        theme.SetBaseTheme(dark ? BaseTheme.Dark : BaseTheme.Light);
        theme.SetPrimaryColor(dark ? Color.FromRgb(0x7C, 0x8C, 0xFF) : Color.FromRgb(0x4A, 0x61, 0xEE));
        palette.SetTheme(theme);

        IsDark = dark;
        WindowTheme.ApplyAll();

        if (persist)
        {
            AppServices.Settings.Theme = dark ? "Dark" : "Light";
            LocalStore.Save(AppServices.Settings);
        }
    }
}
