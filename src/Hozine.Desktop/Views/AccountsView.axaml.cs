using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Hozine.Desktop.Views;

public partial class AccountsView : UserControl
{
    public AccountsView() => InitializeComponent();
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
