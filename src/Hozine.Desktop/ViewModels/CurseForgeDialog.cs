using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Hozine.Core.Models;
using Hozine.Core.Services;
using Hozine.Core.Services.Modpack;

namespace Hozine.Desktop.ViewModels;

/// <summary>
/// 从 CurseForge 安装模组：用 cfwidget 公共接口按 slug / 项目 ID 拉文件列表，
/// 再用 forgecdn 直链下载，不需要 API key。
/// </summary>
public static class CurseForgeDialog
{
    public static async Task ShowAsync(Window owner, LauncherService service, Instance instance,
        string contentType, Action<string, bool> notify)
    {
        var app = Application.Current;
        IBrush Brush(string key, IBrush fallback) =>
            app?.Resources.TryGetResource(key, null, out var v) == true && v is IBrush b ? b : fallback;

        var textMain = Brush("TextMain", Brushes.WhiteSmoke);
        var textSub = Brush("TextSub", Brushes.Gray);
        var textFaint = Brush("TextFaint", Brushes.Gray);
        var line = Brush("Line", new SolidColorBrush(Color.Parse("#252B36")));
        var inputBg = Brush("InputBg", new SolidColorBrush(Color.Parse("#101319")));

        var input = new TextBox
        {
            Watermark = "CurseForge 项目 ID 或 slug，例如 jei / 238222 / 项目页链接",
            Width = 420
        };
        var queryButton = new Button { Content = "查询", Classes = { "primary" }, MinWidth = 80 };
        var status = new TextBlock
        {
            Text = "输入后点查询，会列出最近的文件",
            FontSize = 11.5,
            Foreground = textFaint,
            Margin = new Thickness(2, 8, 2, 0)
        };
        var list = new ListBox { Background = inputBg, CornerRadius = new CornerRadius(8) };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<CfFileInfo>((file, _) =>
        {
            var panel = new StackPanel { Spacing = 2, Margin = new Thickness(2) };
            panel.Children.Add(new TextBlock
            {
                Text = file.Name,
                FontSize = 12.5,
                Foreground = textMain,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            panel.Children.Add(new TextBlock
            {
                Text = $"{file.Subtitle} · {string.Join("/", file.Versions.Take(4))}",
                FontSize = 11,
                Foreground = textFaint
            });
            return panel;
        });

        var installButton = new Button { Content = "安装到当前实例", Classes = { "primary" }, MinWidth = 140, IsEnabled = false };
        var closeButton = new Button { Content = "关闭", Classes = { "ghost" }, MinWidth = 84 };

        var subDir = contentType switch
        {
            "resourcepack" => "resourcepacks",
            "shader" => "shaderpacks",
            _ => "mods"
        };
        var targetDir = Path.Combine(service.Paths.InstanceGameDir(instance.Id), subDir);
        var files = new List<CfFileInfo>();

        static string ExtractKey(string raw)
        {
            var text = raw.Trim().TrimEnd('/');
            if (text.Length == 0) return text;
            if (int.TryParse(text, out _)) return text;
            var slash = text.LastIndexOf('/');
            var key = slash >= 0 ? text[(slash + 1)..] : text;
            var q = key.IndexOfAny(new[] { '?', '#' });
            if (q > 0) key = key[..q];
            return key;
        }

        async Task QueryAsync()
        {
            var key = ExtractKey(input.Text ?? "");
            if (string.IsNullOrWhiteSpace(key))
            {
                status.Text = "先填一个项目 ID 或 slug";
                return;
            }
            queryButton.IsEnabled = false;
            status.Text = "查询中…";
            try
            {
                var result = await CurseForgeClient.GetProjectFilesAsync(key);
                if (result == null)
                {
                    status.Text = "查不到这个项目，检查一下 ID / slug";
                    return;
                }
                var all = result.Value.Files;
                var matched = all
                    .Where(f => f.Versions.Contains(instance.GameVersion, StringComparer.OrdinalIgnoreCase))
                    .ToList();
                if (matched.Count == 0)
                    matched = all
                        .Where(f => f.Versions.Any(v => v.Contains(instance.GameVersion, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                var shown = matched.Count > 0 ? matched : all;
                // 把匹配当前加载器的文件排在前面（Fabric 实例优先显示 Fabric 版）
                var loaderKey = instance.Loader switch
                {
                    LoaderType.Fabric => "Fabric",
                    LoaderType.Forge => "Forge",
                    LoaderType.NeoForge => "NeoForge",
                    LoaderType.Quilt => "Quilt",
                    _ => ""
                };
                if (loaderKey.Length > 0)
                    shown = shown
                        .OrderByDescending(f => f.Versions.Any(v => v.Contains(loaderKey, StringComparison.OrdinalIgnoreCase)))
                        .ToList();

                files.Clear();
                files.AddRange(shown.Take(40));
                list.ItemsSource = files;
                status.Text = matched.Count > 0
                    ? $"{result.Value.Title}：{matched.Count} 个匹配 {instance.GameVersion} 的文件"
                    : $"{result.Value.Title}：没有精确匹配 {instance.GameVersion} 的文件，已列出最近版本";
                installButton.IsEnabled = files.Count > 0;
            }
            catch (Exception ex)
            {
                status.Text = "查询失败：" + ex.Message;
            }
            finally
            {
                queryButton.IsEnabled = true;
            }
        }

        queryButton.Click += async (_, _) => await QueryAsync();
        input.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) await QueryAsync();
        };

        installButton.Click += async (_, _) =>
        {
            if (list.SelectedItem is not CfFileInfo file) return;
            installButton.IsEnabled = false;
            installButton.Content = "下载中…";
            try
            {
                Directory.CreateDirectory(targetDir);
                var dest = Path.Combine(targetDir, file.Name);
                var downloader = new FileDownloader { MaxConcurrency = 1 };
                await downloader.DownloadOneAsync(new DownloadTaskItem
                {
                    Url = file.DirectUrl,
                    Destination = dest,
                    Size = file.FileSize,
                    Name = file.Name
                });
                installButton.Content = "已安装";
                status.Text = $"已安装 {file.Name}，重启游戏生效";
                notify($"已从 CurseForge 安装 {file.Name}", false);
            }
            catch (Exception ex)
            {
                installButton.Content = "重试";
                installButton.IsEnabled = true;
                status.Text = "下载失败：" + ex.Message;
            }
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Margin = new Thickness(22, 18, 22, 18)
        };

        var head = new StackPanel { Spacing = 5 };
        head.Children.Add(new TextBlock
        {
            Text = "从 CurseForge 安装",
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            Foreground = textMain
        });
        head.Children.Add(new TextBlock
        {
            Text = $"目标实例：{instance.Name}（{instance.Subtitle}）· 安装到 {subDir}/",
            FontSize = 12,
            Foreground = textSub
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 10),
            Children = { input, queryButton }
        };
        Grid.SetRow(bar, 1);
        root.Children.Add(bar);

        var body = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        Grid.SetRow(list, 0);
        body.Children.Add(list);
        Grid.SetRow(status, 1);
        body.Children.Add(status);
        Grid.SetRow(body, 2);
        root.Children.Add(body);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10,
            Margin = new Thickness(0, 12, 0, 0),
            Children = { closeButton, installButton }
        };
        Grid.SetRow(buttons, 3);
        root.Children.Add(buttons);

        var window = new Window
        {
            Title = "从 CurseForge 安装",
            Width = 720,
            Height = 600,
            MinWidth = 560,
            MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Surface", new SolidColorBrush(Color.Parse("#171B22"))),
            Content = root,
            ShowInTaskbar = false
        };
        closeButton.Click += (_, _) => window.Close();

        await window.ShowDialog(owner);
    }
}
