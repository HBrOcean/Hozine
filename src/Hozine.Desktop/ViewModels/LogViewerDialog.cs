using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>
/// 实时日志窗口：每 500 ms 读取 latest.log 的新增部分并追加显示。
/// 文件被轮转（长度变小）时从头重读。支持关键字过滤，只影响显示，不影响原文件。
/// </summary>
public static class LogViewerDialog
{
    private const int MaxLines = 5000;

    public static async Task ShowAsync(Window owner, LauncherService service, Instance? initial)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);
        var textFaint = Brush("TextFaint", Brushes.Gray);
        var line = Brush("Line", new SolidColorBrush(Color.Parse("#252B36")));
        var inputBg = Brush("InputBg", new SolidColorBrush(Color.Parse("#101319")));
        var mono = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, monospace");

        var instances = service.Config.Instances.ToList();
        if (instances.Count == 0)
        {
            await Dialogs.InfoAsync(owner, "实时日志", "还没有实例，先创建一个再来看日志。");
            return;
        }

        var instancePicker = new ComboBox
        {
            ItemsSource = instances,
            SelectedItem = instances.FirstOrDefault(i => i.Id == initial?.Id) ?? instances[0],
            Width = 240
        };
        instancePicker.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Instance>((instance, _) =>
            new TextBlock { Text = $"{instance.Name}  ({instance.Subtitle})", FontSize = 12 });

        var filterBox = new TextBox { Watermark = "只看包含…的行（如 ERROR / Exception）", Width = 280 };
        var followBox = new CheckBox { Content = "自动滚动", IsChecked = true, VerticalAlignment = VerticalAlignment.Center };

        var output = new SelectableTextBlock
        {
            FontFamily = mono,
            FontSize = 11.5,
            TextWrapping = TextWrapping.NoWrap,
            Foreground = textSub
        };
        var scroll = new ScrollViewer
        {
            Content = output,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Background = inputBg,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 10)
        };

        var pathText = new TextBlock { Text = "", FontSize = 11, Foreground = textFaint, TextTrimming = TextTrimming.CharacterEllipsis };

        // ---------- 读取状态 ----------
        var allLines = new List<string>();
        long offset = 0;
        string currentPath = "";
        long lastLength = -1;

        void Reset(Instance instance)
        {
            allLines.Clear();
            offset = 0;
            lastLength = -1;
            currentPath = Path.Combine(service.Paths.Logs, instance.Id, "latest.log");
            pathText.Text = currentPath;
            output.Text = File.Exists(currentPath) ? "" : "这个实例还没有启动过，日志文件不存在。";
        }

        void Render()
        {
            var filter = filterBox.Text?.Trim();
            IEnumerable<string> view = allLines;
            if (!string.IsNullOrEmpty(filter))
                view = allLines.Where(l => l.Contains(filter, StringComparison.OrdinalIgnoreCase));

            var builder = new StringBuilder();
            foreach (var l in view) builder.AppendLine(l);
            output.Text = builder.ToString();

            if (followBox.IsChecked == true) scroll.ScrollToEnd();
        }

        void Poll()
        {
            try
            {
                if (!File.Exists(currentPath)) return;
                var length = new FileInfo(currentPath).Length;
                if (length == lastLength) return;

                // 文件被清空或轮转 → 从头读
                if (length < offset)
                {
                    allLines.Clear();
                    offset = 0;
                }

                if (length > offset)
                {
                    using var fs = new FileStream(currentPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    fs.Seek(offset, SeekOrigin.Begin);
                    using var reader = new StreamReader(fs, Encoding.UTF8, true);
                    var chunk = reader.ReadToEnd();
                    offset = length;
                    lastLength = length;

                    foreach (var raw in chunk.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (raw.Length == 0) continue;
                        allLines.Add(raw);
                    }
                    if (allLines.Count > MaxLines) allLines.RemoveRange(0, allLines.Count - MaxLines);
                    Render();
                }
                else
                {
                    lastLength = length;
                }
            }
            catch (Exception ex)
            {
                pathText.Text = "读取失败：" + ex.Message;
            }
        }

        Reset((Instance)instancePicker.SelectedItem!);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Poll();

        instancePicker.SelectionChanged += (_, _) =>
        {
            if (instancePicker.SelectedItem is Instance instance) Reset(instance);
        };
        filterBox.TextChanged += (_, _) => Render();

        // ---------- 布局 ----------
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Margin = new Thickness(20, 16, 20, 16)
        };

        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        head.Children.Add(new TextBlock { Text = "实时日志", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = textMain, VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(instancePicker);
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 10, 0, 10) };
        toolbar.Children.Add(filterBox);
        toolbar.Children.Add(followBox);
        Grid.SetRow(toolbar, 1);
        root.Children.Add(toolbar);

        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 10, 0, 0) };
        footer.Children.Add(pathText);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var openFolder = new Button { Content = "打开日志目录", Classes = { "ghost" }, MinWidth = 110 };
        var close = new Button { Content = "关闭", Classes = { "primary" }, MinWidth = 84 };
        buttons.Children.Add(openFolder);
        buttons.Children.Add(close);
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        var window = new Window
        {
            Title = "实时日志",
            Width = 900,
            Height = 620,
            MinWidth = 620,
            MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22"))),
            Content = root,
            ShowInTaskbar = false
        };

        openFolder.Click += (_, _) =>
        {
            try
            {
                var dir = Path.GetDirectoryName(currentPath);
                if (!string.IsNullOrEmpty(dir))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch { }
        };
        close.Click += (_, _) => window.Close();
        window.Closed += (_, _) => timer.Stop();
        window.Opened += (_, _) =>
        {
            Poll();
            timer.Start();
        };

        await window.ShowDialog(owner);
    }
}
