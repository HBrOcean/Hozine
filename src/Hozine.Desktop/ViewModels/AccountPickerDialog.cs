using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Hozine.Core.Models;

namespace Hozine.Desktop.ViewModels;

/// <summary>启动前选择账户。</summary>
public static class AccountPickerDialog
{
    public static async Task<Account?> PickAsync(Window owner, IReadOnlyList<Account> accounts, Account? current)
    {
        if (accounts.Count == 0) return null;

        var list = new ListBox
        {
            ItemsSource = accounts,
            SelectedItem = current ?? accounts[0],
            MaxHeight = 260,
            ItemTemplate = new FuncDataTemplate<Account>((account, _) =>
            {
                if (account == null) return new TextBlock();
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                panel.Children.Add(new Border
                {
                    Width = 32,
                    Height = 32,
                    CornerRadius = new CornerRadius(16),
                    Background = new SolidColorBrush(Color.Parse("#26303D")),
                    Child = new TextBlock
                    {
                        Text = account.Initial,
                        FontSize = 13,
                        FontWeight = FontWeight.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                });
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
                text.Children.Add(new TextBlock { Text = account.Name, FontSize = 13 });
                text.Children.Add(new TextBlock
                {
                    Text = account.TypeText,
                    FontSize = 10,
                    Foreground = new SolidColorBrush(Color.Parse("#8A93A6"))
                });
                panel.Children.Add(text);
                return panel;
            })
        };

        var startButton = new Button { Content = "启动游戏", Classes = { "primary" }, MinWidth = 100 };
        var cancelButton = new Button { Content = "取消", Classes = { "ghost" }, MinWidth = 80 };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Children = { cancelButton, startButton }
        };

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22), Spacing = 14 };
        panel.Children.Add(new TextBlock { Text = "选择启动账户", FontSize = 17, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(list);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = "选择账户",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151920")),
            Content = panel,
            ShowInTaskbar = false
        };

        Account? result = null;
        startButton.Click += (_, _) =>
        {
            result = list.SelectedItem as Account;
            window.Close();
        };
        cancelButton.Click += (_, _) => window.Close();

        await window.ShowDialog(owner);
        return result;
    }
}
