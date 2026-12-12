using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>模组预检结果：重复 modid 标红，缺失前置标黄。</summary>
public static class ModPreflightDialog
{
    public static async Task ShowAsync(Window owner, ModPreflightResult result)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);
        var textFaint = Brush("TextFaint", Brushes.Gray);
        var danger = Brush("Danger", new SolidColorBrush(Color.Parse("#E5534B")));
        var warning = new SolidColorBrush(Color.Parse("#D9A441"));
        var line = Brush("Line", new SolidColorBrush(Color.Parse("#252B36")));
        var inputBg = Brush("InputBg", new SolidColorBrush(Color.Parse("#101319")));

        var list = new StackPanel { Spacing = 10 };
        foreach (var issue in result.Issues
                     .OrderBy(i => i.Kind == ModIssueKind.DuplicateModId ? 0 : 1))
        {
            var fatal = issue.Kind is ModIssueKind.DuplicateModId or ModIssueKind.UnreadableJar;
            var card = new Border
            {
                Background = inputBg,
                BorderBrush = line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 11, 14, 11)
            };
            var stack = new StackPanel { Spacing = 5 };
            stack.Children.Add(new TextBlock
            {
                Text = (fatal ? "● " : "○ ") + issue.Title,
                FontSize = 13.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = fatal ? danger : warning,
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(new TextBlock
            {
                Text = issue.Detail,
                FontSize = 12,
                Foreground = textSub,
                TextWrapping = TextWrapping.Wrap
            });
            foreach (var file in issue.Files)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "  · " + file,
                    FontSize = 11.5,
                    Foreground = textFaint,
                    TextWrapping = TextWrapping.Wrap
                });
            }
            card.Child = stack;
            list.Children.Add(card);
        }

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(22, 18, 22, 18) };

        var head = new StackPanel { Spacing = 5 };
        head.Children.Add(new TextBlock { Text = "模组预检", FontSize = 18, FontWeight = FontWeight.SemiBold, Foreground = textMain });
        head.Children.Add(new TextBlock
        {
            Text = $"扫描 {result.Scanned} 个 jar，发现 {result.Issues.Count} 个问题" +
                   (result.HasFatal ? "（其中包含可能直接导致崩溃的项）" : ""),
            FontSize = 12.5,
            Foreground = textSub,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(0, 14, 0, 0) };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        var close = new Button { Content = "知道了", Classes = { "primary" }, MinWidth = 96, HorizontalAlignment = HorizontalAlignment.Right };
        Grid.SetRow(close, 2);
        root.Children.Add(close);

        var window = new Window
        {
            Title = "模组预检",
            Width = 680,
            Height = 560,
            MinWidth = 520,
            MinHeight = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22"))),
            Content = root,
            ShowInTaskbar = false
        };
        close.Click += (_, _) => window.Close();

        await window.ShowDialog(owner);
    }
}
