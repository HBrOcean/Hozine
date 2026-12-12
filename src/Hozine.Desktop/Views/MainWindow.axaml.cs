using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Hozine.Desktop.ViewModels;

namespace Hozine.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Opened += (_, _) => RestoreBounds();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.LogLines.CollectionChanged += (_, _) =>
            {
                if (vm.LogLines.Count > 0 && this.FindControl<ListBox>("LogList") is { } list)
                    list.ScrollIntoView(vm.LogLines[^1]);
            };
        }
    }

    private void RestoreBounds()
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var s = vm.Service.Config.Settings;
        if (s.WindowWidth >= 1020 && s.WindowHeight >= 660)
        {
            Width = s.WindowWidth;
            Height = s.WindowHeight;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) { base.OnKeyDown(e); return; }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        if (!ctrl)
        {
            base.OnKeyDown(e);
            return;
        }

        // Ctrl+1..7 切页，Ctrl+L 实时日志，Ctrl+F 聚焦搜索
        var page = e.Key switch
        {
            Key.D1 or Key.NumPad1 => "home",
            Key.D2 or Key.NumPad2 => "new",
            Key.D3 or Key.NumPad3 => "mods",
            Key.D4 or Key.NumPad4 => "servers",
            Key.D5 or Key.NumPad5 => "saves",
            Key.D6 or Key.NumPad6 => "accounts",
            Key.D7 or Key.NumPad7 => "settings",
            _ => null
        };
        if (page != null)
        {
            vm.Navigate(page);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.L)
        {
            vm.OpenLogViewerCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F)
        {
            FocusSearchBox();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void FocusSearchBox()
    {
        if (DataContext is not MainWindowViewModel vm) return;
        // 首页与模组页各有一个搜索框，按当前页面找第一个可见的
        var boxes = this.GetVisualDescendants().OfType<TextBox>()
            .Where(b => b.IsEffectivelyVisible && b.Watermark?.Contains("搜索") == true)
            .ToList();
        if (boxes.Count > 0) boxes[0].Focus();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            var s = vm.Service.Config.Settings;
            s.WindowWidth = (int)Math.Max(1020, Width);
            s.WindowHeight = (int)Math.Max(660, Height);
            vm.Service.Config.SaveSettings();
        }
        base.OnClosing(e);
    }
}
