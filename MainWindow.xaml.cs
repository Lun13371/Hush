using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Button = Wpf.Ui.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Hush;

public partial class MainWindow : FluentWindow
{
    private readonly App app;
    private Controller Model => app.Model;
    private Settings Options => Model.Options;
    private readonly Dictionary<string, Button> buttons = new();
    private Button? capture;
    private readonly StackPanel[] pages;
    private Grid amount = null!;
    public MainWindow(App owner)
    {
        app = owner;
        InitializeComponent();
        DataContext = Model;
        SystemThemeWatcher.Watch(this, WindowBackdropType.Mica, true);
        pages = [Home, Duck, Keys, Prefs, ChromePage];
        ExtensionPath.Text = ChromeSetup.Folder;
        HomeNav.IsChecked = true;
        amount = AddSlider(Sliders, "Оставлять от громкости", "Amount", 100, 1, "%");
        AddSlider(Sliders, "Задержка до эффекта", "Delay", 3, .1, " с");
        AddSlider(Sliders, "Затухание", "Down", 5, .1, " с");
        AddSlider(Sliders, "Задержка возврата", "Wait", 10, .1, " с");
        AddSlider(Sliders, "Восстановление", "Up", 5, .1, " с");
        AddSlider(StepPanel, "Шаг громкости", "Step", 20, 1, "%", 1);
        Draw();
        Options.PropertyChanged += Changed;
        try { Startup.IsChecked = Desktop.AutoStart; }
        catch (Exception ex) { Model.Warn(Errors.Report("Не удалось прочитать параметры автозапуска.", ex)); }
        string[] labels = ["Пауза / Продолжить", "Предыдущий трек", "Следующий трек", "Громче", "Тише", "Включить / выключить звук", "Автоприглушение", "Открыть Hush"];
        int i = 0;
        foreach (var id in Options.Keys.Keys)
        {
            var panel = new DockPanel();
            var button = new Button { MinWidth = 172, Tag = id, HorizontalContentAlignment = HorizontalAlignment.Center };
            buttons[id] = button;
            DockPanel.SetDock(button, Dock.Right);
            panel.Children.Add(button);
            panel.Children.Add(new TextBlock { Text = labels[i++], VerticalAlignment = VerticalAlignment.Center });
            KeyRows.Children.Add(new Border { Style = (Style)FindResource("Panel"), Padding = new Thickness(17, 8, 12, 8), Child = panel });
            button.Click += (_, _) => { EndCapture(); capture = button; button.Content = "Нажмите клавиши…"; };
            button.LostKeyboardFocus += (_, _) => { if (capture == button) EndCapture(); };
        }
        RefreshButtons();
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => EndCapture();
    }

    private static Grid AddSlider(StackPanel parent, string label, string prop, int max, double tick, string unit, int min = 0)
    {
        var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(202) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(65) });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = tick, IsSnapToTickEnabled = true, SmallChange = tick, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.SetBinding(Slider.ValueProperty, new Binding("Options." + prop) { Mode = BindingMode.TwoWay });
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        var readout = new TextBlock { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        readout.SetBinding(TextBlock.TextProperty, new Binding("Options." + prop) { StringFormat = (tick == 1 ? "{0:0}" : "{0:0.0}") + unit });
        Grid.SetColumn(readout, 2);
        grid.Children.Add(readout);
        parent.Children.Add(grid);
        return grid;
    }
    private void Changed(object? sender, PropertyChangedEventArgs e) => Draw();
    private void Draw()
    {
        amount.IsEnabled = Options.Mode == 0;
        double y = 81 - (Options.Mode == 0 ? Options.Amount * .72 : 0);
        double left = 38 + Options.Delay * 19, right = 304 + Options.Wait * 7;
        double down = Options.Mode == 1 ? 0 : 20 + Options.Down * 22, up = Options.Mode == 1 ? 0 : 20 + Options.Up * 18;
        var path = FormattableString.Invariant($"M 0,9 L {left},9 C {left + down * .55},9 {left + down * .45},{y} {left + down},{y} L {right},{y} C {right + up * .55},{y} {right + up * .45},9 {right + up},9 L 500,9");
        Curve.Data = Geometry.Parse(path);
        Shade.Data = Geometry.Parse(path + " L 500,88 L 0,88 Z");
    }
    private void Navigate(object sender, RoutedEventArgs e)
    {
        var nav = (RadioButton)sender;
        var current = nav == HomeNav ? Home : nav == DuckNav ? Duck : nav == KeysNav ? Keys : nav == ChromeNav ? ChromePage : Prefs;
        Heading.Text = nav.Content.ToString();
        foreach (var page in pages) page.Visibility = current == page ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }
    private void GoDuck(object sender, RoutedEventArgs e) => DuckNav.IsChecked = true;
    private async void Test(object sender, RoutedEventArgs e) => await Model.Execute("Test");
    private void StartupClick(object sender, RoutedEventArgs e)
    {
        try { Desktop.AutoStart = Startup.IsChecked == true; }
        catch (Exception ex) { Startup.IsChecked = !Startup.IsChecked; Model.Warn(Errors.Report("Не удалось изменить автозапуск. Проверьте права на реестр.", ex)); }
    }
    private void ExitClick(object sender, RoutedEventArgs e) => app.Quit();
    private void GoChrome(object sender, RoutedEventArgs e) => ChromeNav.IsChecked = true;
    private void GoHome(object sender, RoutedEventArgs e) => HomeNav.IsChecked = true;
    private void InstallChrome(object sender, RoutedEventArgs e)
    {
        try { ChromeSetup.Extract(ChromeSetup.Folder); }
        catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
        {
            Model.Warn(Errors.Report("Не удалось распаковать расширение. Проверьте права на папку Hush.", ex));
            return;
        }
        try
        {
            System.Windows.Clipboard.SetText(ChromeSetup.Folder);
            SetupHint.Text = "Путь скопирован. В окне выбора папки нажмите Ctrl+V и Enter.";
        }
        catch (System.Runtime.InteropServices.ExternalException ex)
        {
            SetupHint.Text = Errors.Report("Буфер обмена занят. Скопируйте путь из поля ниже вручную.", ex);
        }
        try { ChromeSetup.OpenExtensionsPage(); }
        catch (Exception ex) when (ex is Win32Exception or System.IO.IOException or InvalidOperationException)
        {
            Model.Warn(Errors.Report("Папка готова. Откройте chrome://extensions/ вручную в Chrome.", ex));
        }
    }
    public void RefreshButtons()
    {
        foreach (var (id, btn) in buttons)
        {
            var combo = Options.Keys[id];
            btn.Content = (app.Conflicts.Contains(id) ? "⚠ " : "") + (combo == "" ? "Назначить" : combo.Replace("+", " + "));
        }
    }
    private void EndCapture() { if (capture != null) { capture = null; RefreshButtons(); } }
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (capture == null) return;
        e.Handled = true;
        if (e.Key == Key.Escape) { EndCapture(); return; }
        string? combo = e.Key is Key.Delete or Key.Back ? "" : Desktop.Capture(e);
        if (combo == null || e.IsRepeat) return;
        string id = (string)capture.Tag;
        if (Options.Keys[id] != combo || app.Conflicts.Contains(id))
        {
            string? error = app.Shell.Bind(id, combo);
            if (error != null) { Model.Warn(error); return; }
            app.Conflicts.Remove(id);
            Options.Keys[id] = combo;
            app.Save();
        }
        EndCapture();
    }
    public bool Intercept(string id)
    {
        if (capture == null) return false;
        if (id == (string)capture.Tag) EndCapture(); else Model.Warn("Это сочетание уже назначено в Hush.");
        return true;
    }
    private void Reset(object sender, RoutedEventArgs e) { Options.Keys = Settings.Defaults(); app.Register(); app.Save(); }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!app.Quitting) { e.Cancel = true; Hide(); }
        base.OnClosing(e);
    }
}
