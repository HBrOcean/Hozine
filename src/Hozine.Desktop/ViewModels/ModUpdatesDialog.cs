using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>已装模组的更新列表：逐项更新或一键全部更新。</summary>
public static class ModUpdatesDialog
{
    public static async Task ShowAsync(Window owner, ModUpdateScanResult scan,
        Func<ModUpdateInfo, Task> onUpdate, Func<IReadOnlyList<ModUpdateInfo>, Task> onUpdateAll)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);
        var textFaint = Brush("TextFaint", Brushes.Gray);
        var line = Brush("Line", new SolidColorBrush(Color.Parse("#252B36")));

        var status = new TextBlock
        {
            Text = $"共 {scan.Total} 个文件：{scan.Updates.Count} 个可更新 · {scan.UpToDate} 个已是最新 · {scan.Unknown} 个无法识别",
            FontSize = 12.5,
            Foreground = textSub,
            TextWrapping = TextWrapping.Wrap
        };

        var list = new StackPanel { Spacing = 8 };

        async Task RefreshRow(Border row, ModUpdateInfo info, Button button)
        {
            button.IsEnabled = false;
            button.Content = "更新中…";
            try
            {
                await onUpdate(info);
                row.Opacity = 0.45;
                button.Content = "已更新";
            }
            catch (Exception ex)
            {
                button.Content = "重试";
                button.IsEnabled = true;
                status.Text = "更新失败：" + ex.Message;
            }
        }

        foreach (var update in scan.Updates)
        {
            var row = new Border
            {
                Background = Brush("InputBg", new SolidColorBrush(Color.Parse("#101319"))),
                BorderBrush = line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 10, 14, 10)
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var text = new StackPanel { Spacing = 3 };
            text.Children.Add(new TextBlock
            {
                Text = update.FileName,
                FontSize = 12.5,
                Foreground = textMain,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            text.Children.Add(new TextBlock
            {
                Text = $"{update.CurrentVersion}  →  {update.LatestVersion}",
                FontSize = 11.5,
                Foreground = textFaint
            });
            var button = new Button { Content = "更新", Classes = { "ghost" }, MinWidth = 76 };
            button.Click += async (_, _) => await RefreshRow(row, update, button);
            if (!update.CanUpdate) { button.IsEnabled = false; button.Content = "无下载"; }
            grid.Children.Add(text);
            Grid.SetColumn(button, 1);
            grid.Children.Add(button);
            row.Child = grid;
            list.Children.Add(row);
        }

        if (scan.Updates.Count == 0)
        {
            list.Children.Add(new TextBlock
            {
                Text = "所有能识别的模组都是最新版本。",
                FontSize = 13,
                Foreground = textSub,
                Margin = new Thickness(2, 8, 0, 8)
            });
        }

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22, 18, 22, 18) };
        var head = new StackPanel { Spacing = 6 };
        head.Children.Add(new TextBlock { Text = "模组更新", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = textMain });
        head.Children.Add(status);
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var all = new Button { Content = "全部更新", Classes = { "primary" }, MinWidth = 110 };
        var close = new Button { Content = "关闭", Classes = { "ghost" }, MinWidth = 84 };
        all.IsEnabled = scan.Updates.Count > 0;
        buttons.Children.Add(all);
        buttons.Children.Add(close);
        Grid.SetRow(buttons, 2);
        root.Children.Add(buttons);

        var window = new Window
        {
            Title = "模组更新",
            Width = 620,
            Height = 560,
            MinWidth = 480,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22"))),
            Content = root,
            ShowInTaskbar = false
        };

        all.Click += async (_, _) =>
        {
            all.IsEnabled = false;
            var done = 0;
            var failed = 0;
            foreach (var update in scan.Updates)
            {
                all.Content = $"更新中 {done + 1}/{scan.Updates.Count}";
                status.Text = $"正在更新 {update.FileName} → {update.LatestVersion}";
                try { await onUpdate(update); }
                catch { failed++; }
                done++;
            }
            all.Content = "已全部更新";
            status.Text = failed == 0
                ? "全部更新完成，重启游戏后生效。"
                : $"完成 {done} 个，其中 {failed} 个失败，可逐个重试。";
            foreach (var row in list.Children.OfType<Border>()) row.Opacity = 0.45;
        };
        close.Click += (_, _) => window.Close();

        await window.ShowDialog(owner);
    }
}
