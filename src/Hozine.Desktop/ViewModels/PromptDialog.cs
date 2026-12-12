using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hozine.Desktop.ViewModels;

/// <summary>轻量的单行输入对话框（用于「创建副本」这类需要名字的场景）。</summary>
public static class PromptDialog
{
    public static async Task<string?> AskAsync(Window owner, string title, string label, string initial,
        bool allowEmpty = false)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);

        var input = new TextBox { Text = initial, Watermark = label, MinWidth = 360 };
        var ok = new Button { Content = "确定", Classes = { "primary" }, MinWidth = 84 };
        var cancel = new Button { Content = "取消", Classes = { "ghost" }, MinWidth = 84 };

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = textSub });
        panel.Children.Add(input);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { cancel, ok }
        });

        var window = new Window
        {
            Title = title,
            Width = 430,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22"))),
            Content = panel,
            ShowInTaskbar = false
        };

        ok.Click += (_, _) =>
        {
            var value = input.Text?.Trim() ?? "";
            if (!allowEmpty && value.Length == 0) return;
            window.Close(value);
        };
        cancel.Click += (_, _) => window.Close((string?)null);
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) ok.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            else if (e.Key == Avalonia.Input.Key.Escape) window.Close((string?)null);
        };
        input.AttachedToVisualTree += (_, _) => { input.Focus(); input.SelectAll(); };

        return await window.ShowDialog<string?>(owner);
    }
}
