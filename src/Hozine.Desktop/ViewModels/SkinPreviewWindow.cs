using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Hozine.Core.Models;
using Hozine.Core.Services;

namespace Hozine.Desktop.ViewModels;

/// <summary>2D 皮肤预览（正面视图，逐部位裁剪拼合）。</summary>
public static class SkinPreviewWindow
{
    public static async Task ShowAsync(Window owner, AppPaths paths, Account account)
    {
        var file = Path.Combine(paths.Cache, "skins", account.Uuid + ".png");
        if (!File.Exists(file))
        {
            await SkinService.GetHeadAsync(paths, account);
        }
        if (!File.Exists(file))
        {
            await Dialogs.InfoAsync(owner, "皮肤预览", "这个账户没有可用的皮肤数据（离线账户没有皮肤）。");
            return;
        }

        const double scale = 6;
        var canvas = new Canvas { Width = 16 * scale, Height = 32 * scale };
        try
        {
            var bitmap = new Bitmap(file);
            void Part(int sx, int sy, int sw, int sh, double dx, double dy)
            {
                var crop = new CroppedBitmap(bitmap, new PixelRect(sx, sy, sw, sh));
                var image = new Image
                {
                    Source = crop,
                    Width = sw * scale,
                    Height = sh * scale,
                    Stretch = Stretch.Fill
                };
                RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.None);
                Canvas.SetLeft(image, dx * scale);
                Canvas.SetTop(image, dy * scale);
                canvas.Children.Add(image);
            }

            Part(8, 8, 8, 8, 4, 0);      // 头
            Part(20, 20, 8, 12, 4, 8);   // 身体
            Part(44, 20, 4, 12, 0, 8);   // 右臂
            Part(36, 52, 4, 12, 12, 8);  // 左臂
            Part(4, 20, 4, 12, 4, 20);   // 右腿
            Part(20, 52, 4, 12, 8, 20);  // 左腿
        }
        catch
        {
            await Dialogs.InfoAsync(owner, "皮肤预览", "皮肤文件无法解析。");
            return;
        }

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22), Spacing = 14 };
        panel.Children.Add(new TextBlock
        {
            Text = account.Name,
            FontSize = 18,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#101319")),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = canvas
        });
        panel.Children.Add(new TextBlock
        {
            Text = account.TypeText,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#8A93A6")),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Children.Add(new Button
        {
            Content = "关闭",
            Classes = { "primary" },
            HorizontalAlignment = HorizontalAlignment.Center,
            MinWidth = 90
        });

        var window = new Window
        {
            Title = "皮肤预览",
            Width = 280,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151920")),
            Content = panel,
            ShowInTaskbar = false
        };
        ((Button)panel.Children[^1]).Click += (_, _) => window.Close();
        await window.ShowDialog(owner);
    }
}
