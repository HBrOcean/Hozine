using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Hozine.Core.Models;

namespace Hozine.Desktop.ViewModels;

/// <summary>实例编辑对话框（名称 / 内存 / Java / 图标）。</summary>
public static class EditInstanceDialog
{
    public static async Task<bool> ShowAsync(Window owner, MainWindowViewModel shell, InstanceItemViewModel item)
    {
        var instance = item.Model;
        var javaList = shell.Service.CachedJava;

        var nameBox = new TextBox { Text = instance.Name, Watermark = "实例名称" };

        var memoryValue = new TextBlock
        {
            Text = $"{(instance.MemoryMb ?? shell.Service.Config.Settings.MaxMemoryMb)} MB",
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var slider = new Slider
        {
            Minimum = 1024,
            Maximum = 16384,
            TickFrequency = 512,
            IsSnapToTickEnabled = true,
            Value = Math.Clamp(instance.MemoryMb ?? shell.Service.Config.Settings.MaxMemoryMb, 1024, 16384)
        };
        slider.PropertyChanged += (_, e) =>
        {
            if (e.Property == Slider.ValueProperty) memoryValue.Text = $"{(int)slider.Value} MB";
        };

        var javaChoices = new List<string> { "跟随全局设置" };
        javaChoices.AddRange(javaList.Select(j => $"{j.Display}   ·   {j.Path}"));
        var javaCombo = new ComboBox
        {
            ItemsSource = javaChoices,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            SelectedIndex = 0
        };
        if (!string.IsNullOrEmpty(instance.JavaPath))
        {
            var index = javaList.FindIndex(j => j.Path == instance.JavaPath);
            if (index >= 0) javaCombo.SelectedIndex = index + 1;
        }

        var iconButton = new Button { Content = "选择图片…", Classes = { "ghost" } };
        var iconHint = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(instance.IconPath) ? "使用首字母占位图" : Path.GetFileName(instance.IconPath),
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#8A93A6")),
            VerticalAlignment = VerticalAlignment.Center
        };
        iconButton.Click += async (_, _) =>
        {
            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "选择实例图标",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("图片") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp" } }
                }
            });
            var file = files.FirstOrDefault();
            var path = file?.TryGetLocalPath();
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                var dest = Path.Combine(shell.Service.Paths.InstanceDir(instance.Id), "icon.png");
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(path, dest, true);
                instance.IconPath = dest;
                iconHint.Text = Path.GetFileName(path);
            }
            catch (Exception ex)
            {
                shell.Notify("设置图标失败：" + ex.Message, true);
            }
        };

        var saveButton = new Button { Content = "保存", Classes = { "primary" }, MinWidth = 88 };
        var cancelButton = new Button { Content = "取消", Classes = { "ghost" }, MinWidth = 88 };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 10
        };
        buttons.Children.Add(cancelButton);
        buttons.Children.Add(saveButton);

        var panel = new StackPanel { Margin = new Thickness(26, 22, 26, 22), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = "实例设置", FontSize = 18, FontWeight = FontWeight.SemiBold });
        panel.Children.Add(Label("名称"));
        panel.Children.Add(nameBox);
        panel.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { Label("最大内存"), memoryValue }
        });
        Grid.SetColumn(memoryValue, 1);
        panel.Children.Add(slider);
        panel.Children.Add(Label("Java 运行时"));
        panel.Children.Add(javaCombo);
        panel.Children.Add(Label("图标"));
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { iconButton, iconHint }
        });
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = "实例设置",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#151920")),
            Content = panel,
            ShowInTaskbar = false
        };

        saveButton.Click += (_, _) =>
        {
            var name = nameBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(name)) instance.Name = name!;
            instance.MemoryMb = (int)slider.Value;
            instance.JavaPath = javaCombo.SelectedIndex <= 0 ? null : javaList[javaCombo.SelectedIndex - 1].Path;
            window.Close(true);
        };
        cancelButton.Click += (_, _) => window.Close(false);

        return await window.ShowDialog<bool>(owner);
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = new SolidColorBrush(Color.Parse("#8A93A6"))
    };
}
