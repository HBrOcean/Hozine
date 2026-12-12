using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Hozine.Desktop.Views;

public partial class ModsView : UserControl
{
    public ModsView() => InitializeComponent();
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
