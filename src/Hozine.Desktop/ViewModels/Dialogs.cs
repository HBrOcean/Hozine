using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Hozine.Desktop.ViewModels;

public static class Dialogs
{
    public static async Task<bool> ConfirmAsync(Window owner, string title, string message,
        string okText = "确定", bool danger = false)
    {
        var okButton = new Button
        {
            Content = okText,
            Classes = { "primary" },
            MinWidth = 84
        };
        if (danger)
        {
            okButton.Background = new SolidColorBrush(Color.Parse("#E5534B"));
            okButton.Foreground = Brushes.White;
        }

        var cancelButton = new Button { Content = "取消", Classes = { "ghost" }, MinWidth = 84 };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(okButton);

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22), Spacing = 18 };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
            LineHeight = 24
        });
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151920")),
            Content = panel,
            ShowInTaskbar = false
        };

        okButton.Click += (_, _) => window.Close(true);
        cancelButton.Click += (_, _) => window.Close(false);
        return await window.ShowDialog<bool>(owner);
    }

    public static async Task InfoAsync(Window owner, string title, string message)
    {
        var okButton = new Button { Content = "知道了", Classes = { "primary" }, MinWidth = 90 };
        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22), Spacing = 18 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 24 });
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { okButton }
        });
        var window = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151920")),
            Content = panel,
            ShowInTaskbar = false
        };
        okButton.Click += (_, _) => window.Close();
        await window.ShowDialog(owner);
    }
}
