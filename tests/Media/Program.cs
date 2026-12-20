using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Hush;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Hush;

// Minimal Errors stub so MediaBridge.cs compiles without the rest of the app.
internal static class Errors
{
    public static bool Audio(Exception ex) => ex is System.Runtime.InteropServices.COMException or InvalidOperationException or UnauthorizedAccessException;
    public static int Count;
    public static string Last = "";
    public static string Report(string message, Exception e)
    {
        Count++;
        Last = message + " :: " + e.GetType().Name;
        return message;
    }
}

internal static class Program
{
    static readonly string[] KnownApps = { "Spotify", "Chrome" };

    static bool IsSpotify(string id) => id.Equals("Spotify", StringComparison.OrdinalIgnoreCase)
        || id.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase)
        || id.EndsWith(@"\Spotify.exe", StringComparison.OrdinalIgnoreCase);
    static bool IsChrome(string id) => id.Equals("Chrome", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("Chrome.", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("Google.Chrome", StringComparison.OrdinalIgnoreCase)
        || id.EndsWith(@"\chrome.exe", StringComparison.OrdinalIgnoreCase);

    static int fails;
    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (!ok) fails++;
    }

    [STAThread]
    static int Main() => Run().GetAwaiter().GetResult();

    static async Task<int> Run()
    {
        // 1. Real GSMTC sessions: report identifiers only for Spotify/Chrome.
        var manager = await Manager.RequestAsync();
        var sessions = manager.GetSessions();
        Console.WriteLine($"sessions={sessions.Count}");
        var known = new List<string>();
        foreach (var s in sessions)
        {
            string id = s.SourceAppUserModelId ?? "";
            bool sp = IsSpotify(id), ch = IsChrome(id);
            if (!sp && !ch) { Console.WriteLine("other session: ignored"); continue; }
            known.Add(id);
            Console.WriteLine($"identified: id='{id}' spotify={sp} chrome={ch} status={s.GetPlaybackInfo()?.PlaybackStatus}");
        }
        Check(known.Count > 0, "at least one real Spotify/Chrome GSMTC session found");

        // 2. Bridge recognition.
        using var bridge = new MediaBridge();
        await bridge.RefreshAsync();
        Console.WriteLine($"bridge: spotifySession={bridge.Spotify != null} playing={bridge.Playing} chromePlaying={bridge.ChromePlaying} error={bridge.Error ?? "none"}");
        Check(bridge.Error == null, "no MediaBridge error on first refresh");
        bool hasRealSpotify = known.Any(IsSpotify);
        bool hasRealChrome = known.Any(IsChrome);
        if (hasRealSpotify) Check(bridge.Spotify != null, "Spotify session recognized");
        if (hasRealChrome) Check(bridge.ChromePlaying || sessions.All(s => !IsChrome(s.SourceAppUserModelId ?? "") || s.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing), "Chrome playing flag consistent with playing chrome session");

        // 3. Repeated refresh / stability / cover.
        int events = 0;
        bridge.TrackChanged += () => events++;
        bool hadCover = bridge.Cover != null;
        bool hadTitle = bridge.Title.Length > 0;
        bool stable = true;
        for (int i = 0; i < 20; i++)
        {
            await bridge.RefreshAsync();
            if (bridge.Error != null) { stable = false; Console.WriteLine($"iter {i}: error {bridge.Error}"); }
            await Task.Delay(250);
        }
        Console.WriteLine($"after 20 refreshes: spotifySession={bridge.Spotify != null} playing={bridge.Playing} chromePlaying={bridge.ChromePlaying} cover={bridge.Cover != null} titlePresent={bridge.Title.Length > 0} trackChangedEvents={events}");
        Check(stable, "20 consecutive refreshes without error");

        if (bridge.Spotify != null)
        {
            Check(bridge.Title.Length > 0 || bridge.Playing == false, "title readable when session active");
            Check(bridge.Cover != null, "cover bitmap available for Spotify session");
        }
        // 4. Dispose idempotence.
        bridge.Dispose();
        bridge.Dispose();
        Check(bridge.Spotify == null && bridge.Cover == null && bridge.Title.Length == 0, "Dispose clears state and is idempotent");
        Console.WriteLine($"errors.reported={Errors.Count} last={Errors.Last}");
        Check(Errors.Count == 0, "no Errors.Report calls");
        Console.WriteLine(fails == 0 ? "ALL PASS" : $"FAILED={fails}");
        return fails == 0 ? 0 : 1;
    }
}
