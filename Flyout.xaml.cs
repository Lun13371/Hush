using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Hush;

public partial class Flyout : Window
{
    private readonly App app;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    public Flyout(App owner, bool toast)
    {
        app = owner;
        InitializeComponent();
        DataContext = app.Model;
        SmallPlayer.Compact();
        if (toast)
        {
            Full.Visibility = Visibility.Collapsed;
            Toast.Visibility = Visibility.Visible;
            ShowActivated = false;
            timer.Tick += (_, _) => { timer.Stop(); Hide(); };
        }
        else Deactivated += (_, _) => Hide();
    }
    public void ShowAtTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 12;
        Top = area.Bottom - (Toast.Visibility == Visibility.Visible ? 90 : 300) - 12;
        Show();
        UpdateLayout();
        Top = area.Bottom - ActualHeight - 12;
        if (ShowActivated) { Activate(); Desktop.SetForegroundWindow(new WindowInteropHelper(this).Handle); }
        else { timer.Stop(); timer.Start(); }
    }
    private void Open(object sender, RoutedEventArgs e) { Hide(); app.ShowMain(); }
    private void Exit(object sender, RoutedEventArgs e) => app.Quit();
}
