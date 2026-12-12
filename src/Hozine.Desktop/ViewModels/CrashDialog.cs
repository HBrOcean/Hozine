using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>游戏异常退出的诊断窗口：结论 + 建议 + 日志尾部。</summary>
public static class CrashDialog
{
    public static async Task ShowAsync(Window owner, CrashReport report,
        Func<string?>? packLogs = null)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var bg = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22")));
        var appBg = Brush("AppBg", new SolidColorBrush(Color.Parse("#0E1014")));
        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);
        var danger = Brush("Danger", new SolidColorBrush(Color.Parse("#E5534B")));
        var line = Brush("Line", new SolidColorBrush(Color.Parse("#252B36")));

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Margin = new Thickness(24, 20, 24, 20)
        };

        // 标题
        var head = new StackPanel { Spacing = 6 };
        head.Children.Add(new TextBlock
        {
            Text = "游戏异常退出",
            FontSize = 19,
            FontWeight = FontWeight.SemiBold,
            Foreground = textMain
        });
        head.Children.Add(new TextBlock
        {
            Text = report.Summary,
            FontSize = 14,
            Foreground = danger,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        // 建议
        var advicePanel = new StackPanel { Spacing = 6, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var advice in report.Advices)
        {
            advicePanel.Children.Add(new TextBlock
            {
                Text = "• " + advice,
                FontSize = 13,
                LineHeight = 21,
                TextWrapping = TextWrapping.Wrap,
                Foreground = textSub
            });
        }
        advicePanel.Children.Add(new TextBlock
        {
            Text = $"退出代码：{report.ExitCode} · 日志尾部 {report.LogLines} 行 · 扫描引擎：{Hozine.Core.Services.Native.NativeFast.Backend}",
            FontSize = 12,
            Foreground = textSub,
            Margin = new Thickness(0, 8, 0, 0),
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(advicePanel, 1);
        root.Children.Add(advicePanel);

        // 匹配到的一行
        if (!string.IsNullOrWhiteSpace(report.MatchedLine))
        {
            var matched = new Border
            {
                Background = appBg,
                BorderBrush = line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 12, 0, 0),
                Child = new SelectableTextBlock
                {
                    Text = report.MatchedLine,
                    FontFamily = new FontFamily("Consolas, Menlo, monospace"),
                    FontSize = 12,
                    Foreground = textSub,
                    TextWrapping = TextWrapping.Wrap
                }
            };
            Grid.SetRow(matched, 2);
            root.Children.Add(matched);
        }

        // 日志尾部
        var logBox = new TextBox
        {
            Text = string.Join(Environment.NewLine, report.Tail),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"),
            FontSize = 12,
            Margin = new Thickness(0, 12, 0, 0),
            Background = appBg,
            BorderBrush = line,
            Foreground = textSub
        };
        var logScroll = new ScrollViewer { Content = logBox, MaxHeight = 300 };
        Grid.SetRow(logScroll, 3);
        root.Children.Add(logScroll);

        // 按钮
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Margin = new Thickness(0, 16, 0, 0)
        };
        var packButton = new Button { Content = "打包日志", Classes = { "ghost" }, MinWidth = 96 };
        var openButton = new Button { Content = "打开日志目录", Classes = { "ghost" }, MinWidth = 110 };
        var copyButton = new Button { Content = "复制日志", Classes = { "ghost" }, MinWidth = 96 };
        var closeButton = new Button { Content = "关闭", Classes = { "primary" }, MinWidth = 88 };
        if (packLogs != null) buttons.Children.Add(packButton);
        buttons.Children.Add(openButton);
        buttons.Children.Add(copyButton);
        buttons.Children.Add(closeButton);
        Grid.SetRow(buttons, 4);
        root.Children.Add(buttons);

        var window = new Window
        {
            Title = "游戏异常退出",
            Width = 660,
            Height = 600,
            MinWidth = 520,
            MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Content = root,
            ShowInTaskbar = false
        };

        packButton.Click += (_, _) =>
        {
            try
            {
                var path = packLogs?.Invoke();
                if (string.IsNullOrEmpty(path))
                {
                    packButton.Content = "打包失败";
                    return;
                }
                packButton.Content = "已打包";
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = dir, UseShellExecute = true
                    });
            }
            catch
            {
                packButton.Content = "打包失败";
            }
        };

        openButton.Click += (_, _) =>
        {
            try
            {
                var dir = report.LogPath != null ? Path.GetDirectoryName(report.LogPath) : null;
                if (!string.IsNullOrEmpty(dir))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = dir, UseShellExecute = true
                    });
            }
            catch { }
        };
        copyButton.Click += async (_, _) =>
        {
            try
            {
                var text = $"{report.Summary}（代码 {report.ExitCode}）{Environment.NewLine}" +
                           string.Join(Environment.NewLine, report.Tail);
                if (window.Clipboard != null) await window.Clipboard.SetTextAsync(text);
                copyButton.Content = "已复制";
            }
            catch { }
        };
        closeButton.Click += (_, _) => window.Close();

        await window.ShowDialog(owner);
    }
}
