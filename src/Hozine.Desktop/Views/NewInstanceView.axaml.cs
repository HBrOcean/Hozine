using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Hozine.Desktop.Views;

public partial class NewInstanceView : UserControl
{
    public NewInstanceView() => InitializeComponent();
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
