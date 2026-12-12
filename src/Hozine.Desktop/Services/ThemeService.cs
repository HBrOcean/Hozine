using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Hozine.Desktop.Services;

/// <summary>深色 / 浅色 / 跟随系统 三种主题模式（替换全局资源字典）。</summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; } = true;
    public static string Mode { get; private set; } = "dark";

    private static Application? _app;
    private static bool _hooked;

    public static void Apply(Application app, string? theme)
    {
        _app = app;
        Mode = Normalize(theme);

        if (!_hooked)
        {
            app.ActualThemeVariantChanged += (_, _) =>
            {
                if (Mode == "system") ApplyVariant(app);
            };
            _hooked = true;
        }

        if (Mode == "system")
        {
            // 跟随系统：让 Avalonia 自己决定，然后按实际变体加载字典
            app.RequestedThemeVariant = ThemeVariant.Default;
            ApplyVariant(app);
        }
        else
        {
            var dark = Mode != "light";
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
            ApplyVariant(app, dark);
        }
    }

    public static string Normalize(string? theme) => (theme ?? "").Trim().ToLowerInvariant() switch
    {
        "light" => "light",
        "system" => "system",
        _ => "dark"
    };

    private static void ApplyVariant(Application app)
    {
        var dark = app.ActualThemeVariant != ThemeVariant.Light;
        ApplyVariant(app, dark);
    }

    private static void ApplyVariant(Application app, bool dark)
    {
        IsDark = dark;
        var uri = new Uri(dark
            ? "avares://Hozine/Themes/Dark.axaml"
            : "avares://Hozine/Themes/Light.axaml");

        var dictionary = (ResourceDictionary)AvaloniaXamlLoader.Load(uri);
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(dictionary);
    }
}
