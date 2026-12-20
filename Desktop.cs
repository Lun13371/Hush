using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Hush;

internal sealed class Desktop : IDisposable
{
    private const int TrayMessage = 0x8001;
    private readonly HwndSource source = new(new HwndSourceParameters("Hush.Messages") { WindowStyle = 0, Width = 0, Height = 0 });
    private readonly int recreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Dictionary<int, string> shortcuts = new();
    private IconData icon;
    private int counter;
    public event Action<string>? Command;
    public Desktop()
    {
        source.AddHook(Hook);
        icon = new IconData
        {
            size = Marshal.SizeOf<IconData>(),
            window = source.Handle,
            id = 1,
            flags = 7,
            message = TrayMessage,
            handle = ExtractIcon(0, Environment.ProcessPath!, 0),
            tip = "Hush"
        };
        if (icon.handle == 0 || !Shell_NotifyIcon(0, ref icon)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось добавить Hush в трей.");
    }

    public void Tip(string state)
    {
        string next = "Hush • " + state;
        if (icon.tip == next) return;
        icon.tip = next;
        if (!Shell_NotifyIcon(1, ref icon)) Shell_NotifyIcon(0, ref icon);
    }

    private nint Hook(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == recreated) Shell_NotifyIcon(0, ref icon);
        string? command = msg switch
        {
            0x312 => shortcuts.GetValueOrDefault((int)w),
            TrayMessage => (int)l switch { 0x202 => "Mini", 0x205 => "Menu", 0x208 => "PlayPause", _ => null },
            _ => null
        };
        if (command != null)
        {
            handled = true;
            source.Dispatcher.InvokeAsync(() => Command?.Invoke(command));
        }
        return 0;
    }

    public string? Bind(string id, string combo)
    {
        int old = shortcuts.FirstOrDefault(p => p.Value == id).Key;
        if (combo.Length > 0)
        {
            var parts = combo.Split('+');
            if (!Enum.TryParse<Key>(parts[^1], out var key) || KeyInterop.VirtualKeyFromKey(key) == 0) return "Неизвестная клавиша";
            int mods = (parts.Contains("Alt") ? 1 : 0) | (parts.Contains("Ctrl") ? 2 : 0) | (parts.Contains("Shift") ? 4 : 0);
            if (mods == 0 && key is not (>= Key.F1 and <= Key.F24 or >= Key.NumPad0 and <= Key.Divide)) return "Добавьте Ctrl, Alt или Shift";
            do { counter = counter % 0xbffe + 1; } while (shortcuts.ContainsKey(counter));
            if (!RegisterHotKey(source.Handle, counter, mods | 0x4000, KeyInterop.VirtualKeyFromKey(key))) return "Сочетание занято или зарезервировано Windows";
            shortcuts.Add(counter, id);
        }
        if (old != 0) { UnregisterHotKey(source.Handle, old); shortcuts.Remove(old); }
        return null;
    }

    public static string? Capture(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return null;
        var mods = Keyboard.Modifiers;
        return (mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "") + (mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "") + (mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "") + key;
    }

    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string Launch => $"\"{Environment.ProcessPath}\" --tray";
    public static bool AutoStart
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Run); return string.Equals(key?.GetValue("Hush") as string, Launch, StringComparison.OrdinalIgnoreCase); }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Run);
            if (value) key.SetValue("Hush", Launch);
            else key.DeleteValue("Hush", false);
        }
    }
    public void Dispose()
    {
        foreach (int id in shortcuts.Keys) UnregisterHotKey(source.Handle, id);
        Shell_NotifyIcon(2, ref icon);
        DestroyIcon(icon.handle);
        source.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int size;
        public nint window;
        public int id, flags, message;
        public nint handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string tip;
        public int state, mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string info;
        public int timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string title;
        public int infoFlags;
        public Guid guid;
        public nint balloon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Shell_NotifyIcon(int action, ref IconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern nint ExtractIcon(nint instance, string file, int index);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint handle, int id, int mods, int vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint handle, int id);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
}
