using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Hush;

public partial class App : Application
{
    private EventWaitHandle? activate;
    private RegisteredWaitHandle? listener;
    internal Desktop Shell { get; private set; } = null!;
    internal Controller Model { get; private set; } = null!;
    internal MainWindow Window { get; private set; } = null!;
    internal HashSet<string> Conflicts { get; } = new();
    internal bool Quitting { get; private set; }
    private Settings settings = null!;
    private Flyout? mini, toast;
    private bool unsaved;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Hush.Open.1", out bool first);
        if (!first)
        {
            if (!e.Args.Contains("--tray")) activate.Set();
            Shutdown(); return;
        }
        DispatcherUnhandledException += Unhandled;
        settings = Settings.Load(out string? warning);
        Shell = new Desktop();
        Model = new Controller(settings);
        Window = new MainWindow(this);
        MainWindow = Window;
        Model.NewTrack += () => Dispatcher.InvokeAsync(() =>
        {
            if (!Quitting && settings.Osd && mini?.IsVisible != true) (toast ??= new Flyout(this, true)).ShowAtTray();
        }, DispatcherPriority.Background);
        Model.PropertyChanged += (_, args) => { if (!Quitting && args.PropertyName == nameof(Controller.State)) Shell.Tip(Model.State); };
        Shell.Command += OnCommand;
        Register();
        saveTimer.Tick += (_, _) => Save();
        settings.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(Settings.KeysEnabled)) Register();
            unsaved = true;
            saveTimer.Stop(); saveTimer.Start();
        };
        listener = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => Dispatcher.InvokeAsync(ShowMain), null, Timeout.Infinite, false);
        Model.Start();
        if (warning != null) Model.Warn(warning);
        if (!e.Args.Contains("--tray", StringComparer.OrdinalIgnoreCase)) Window.Show();
    }
    internal void Register()
    {
        Conflicts.Clear();
        foreach (string id in settings.Keys.Keys) Shell.Bind(id, "");
        if (settings.KeysEnabled)
            foreach (var (id, combo) in settings.Keys)
                if (Shell.Bind(id, combo) != null) Conflicts.Add(id);
        if (Conflicts.Count > 0) Model.Warn("Есть занятые сочетания. Измените отмеченные клавиши в разделе «Горячие клавиши».");
        Window.RefreshButtons();
    }
    private async void OnCommand(string action)
    {
        if (Quitting || (settings.Keys.ContainsKey(action) && Window.Intercept(action))) return;
        switch (action)
        {
            case "Mini":
                toast?.Hide();
                (mini ??= new Flyout(this, false)).ShowAtTray();
                break;
            case "Menu": ShowMenu(); break;
            case "Show": ShowMain(); break;
            default: await Model.Execute(action); break;
        }
    }
    private void ShowMenu()
    {
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        void Add(string text, Action run, bool check = false)
        {
            var item = new MenuItem { Header = text, IsChecked = check };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add("Открыть Hush", ShowMain);
        Add("Мини-плеер", () => OnCommand("Mini"));
        menu.Items.Add(new Separator());
        Add("Автоприглушение", () => settings.Enabled = !settings.Enabled, settings.Enabled);
        Add("Горячие клавиши", () => settings.KeysEnabled = !settings.KeysEnabled, settings.KeysEnabled);
        menu.Items.Add(new Separator());
        Add("Выйти из Hush", Quit);
        menu.IsOpen = true;
        if (PresentationSource.FromVisual(menu) is HwndSource src) Desktop.SetForegroundWindow(src.Handle);
    }
    internal void ShowMain()
    {
        if (Quitting) return;
        mini?.Hide();
        Window.Show();
        if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
        Window.Activate(); Desktop.SetForegroundWindow(new WindowInteropHelper(Window).Handle);
    }
    internal void Save()
    {
        saveTimer.Stop();
        try { settings.Save(); unsaved = false; }
        catch (Exception ex) { Model.Warn(Errors.Report("Не удалось сохранить настройки.", ex)); }
    }
    internal async void Quit()
    {
        if (Quitting) return;
        Quitting = true;
        if (unsaved) Save();
        try { await Model.StopAsync(); }
        catch (Exception ex) { MessageBox.Show(Errors.Report("Проверьте громкость плеера в микшере Windows.", ex), "Hush"); }
        Shutdown();
    }
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        if (!Quitting) Quit();
        base.OnSessionEnding(e);
    }
    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        activate?.Dispose();
        Shell?.Dispose();
        base.OnExit(e);
    }
    private void Unhandled(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        DispatcherUnhandledException -= Unhandled;
        Errors.Report("Внутренняя ошибка Hush", e.Exception);
        MessageBox.Show($"Не удалось продолжить работу Hush: {e.Exception.GetBaseException().Message}\nЖурнал: {Errors.Folder}", "Hush", MessageBoxButton.OK, MessageBoxImage.Error);
        if (Model != null && !Quitting) Quit(); else Shutdown(1);
    }
}
