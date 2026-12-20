using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Hush;

internal static class Errors
{
    // TEST COPY: storage is redirected to an isolated temp folder, never real LocalAppData.
    public static readonly string Folder = Environment.GetEnvironmentVariable("HUSH_SETTINGS_TEST_DIR") is { Length: > 0 } dir ? dir : throw new InvalidOperationException("HUSH_SETTINGS_TEST_DIR is not set; refusing to touch real user data.");
    public static bool Audio(Exception e) => e is COMException or InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidCastException;
    private static readonly Dictionary<string, long> seen = new();
    public static string Report(string message, Exception e)
    {
        lock (seen)
        {
            if (seen.TryGetValue(message, out long last) && Environment.TickCount64 - last < 60000) return message;
            seen[message] = Environment.TickCount64;
            try
            {
                Directory.CreateDirectory(Folder);
                var path = Path.Combine(Folder, "Hush.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTime.Now:s} {message}\n{e}\n");
            }
            catch (Exception logError) { System.Diagnostics.Trace.WriteLine(logError); return message + " Журнал недоступен."; }
        }
        return message;
    }
}

public sealed partial class Settings : ObservableObject
{
    [ObservableProperty] public partial bool Enabled { get; set; } = true;
    [ObservableProperty] public partial bool KeysEnabled { get; set; } = true;
    [ObservableProperty] public partial bool Osd { get; set; }
    [ObservableProperty] public partial int Mode { get; set; }
    [ObservableProperty] public partial int Detection { get; set; }
    [ObservableProperty] public partial int MusicSource { get; set; }
    [ObservableProperty] public partial int Amount { get; set; } = 20;
    [ObservableProperty] public partial int Step { get; set; } = 5;
    [ObservableProperty] public partial double Down { get; set; } = .5;
    [ObservableProperty] public partial double Up { get; set; } = 1;
    [ObservableProperty] public partial double Delay { get; set; } = .3;
    [ObservableProperty] public partial double Wait { get; set; } = 2;
    public Dictionary<string, string> Keys { get; set; } = Defaults();
    public static Dictionary<string, string> Defaults() => new()
    {
        ["PlayPause"] = "Ctrl+Alt+Space",
        ["Previous"] = "Ctrl+Alt+J",
        ["Next"] = "Ctrl+Alt+L",
        ["Up"] = "Ctrl+Alt+I",
        ["Down"] = "Ctrl+Alt+K",
        ["Mute"] = "",
        ["Toggle"] = "Ctrl+Alt+D",
        ["Show"] = ""
    };
    private static readonly string FileName = Path.Combine(Errors.Folder, "settings.json");
    public static Settings Load(out string? warning)
    {
        warning = null;
        try
        {
            if (!File.Exists(FileName)) return new();
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName)) ?? throw new JsonException();
            var keys = Defaults();
            foreach (string key in keys.Keys)
                if (s.Keys?.TryGetValue(key, out string? v) == true && v != null) keys[key] = v;
            s.Keys = keys;
            s.Mode = Math.Clamp(s.Mode, 0, 2);
            s.Detection = Math.Clamp(s.Detection, 0, 2);
            s.MusicSource = Math.Clamp(s.MusicSource, 0, 3);
            s.Step = Math.Clamp(s.Step, 1, 20);
            s.Amount = Math.Clamp(s.Amount, 0, 100);
            s.Delay = Math.Clamp(s.Delay, 0, 3);
            s.Wait = Math.Clamp(s.Wait, 0, 10);
            s.Up = Math.Clamp(s.Up, 0, 5);
            s.Down = Math.Clamp(s.Down, 0, 5);
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            warning = Errors.Report("Не удалось прочитать настройки. Загружены стандартные значения.", e);
            return new();
        }
    }
    public void Save()
    {
        Directory.CreateDirectory(Errors.Folder);
        File.WriteAllText(FileName + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(FileName + ".tmp", FileName, true);
    }
}
