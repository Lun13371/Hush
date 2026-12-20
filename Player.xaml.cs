using System.Windows;
using System.Windows.Controls;
namespace Hush;

public partial class Player : UserControl
{
    public Player() => InitializeComponent();
    public void Compact()
    {
        Album.Width = Album.Height = 90;
        TrackTitle.FontSize = 16;
    }
    private async void Run(object sender, RoutedEventArgs e) => await ((Controller)DataContext).Execute((string)((FrameworkElement)sender).Tag);
}
