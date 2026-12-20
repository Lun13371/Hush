using System.Diagnostics;
using System.Reflection;
using Hush;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace MixerTest;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        int failures = 0;
        try
        {
            // Read-only view of actual Windows audio sessions for cross-checking AudioMixer flags.
            var actual = ListSessions(out string? enumError);
            Console.WriteLine("ACTUAL SESSIONS: " + string.Join(", ", actual));
            if (enumError != null) Console.WriteLine("ENUM ERROR: " + enumError);
            Console.WriteLine("PROCESSES: chrome=" + Process.GetProcessesByName("chrome").Length +
                              " spotify=" + Process.GetProcessesByName("Spotify").Length);

            using var mixer = new AudioMixer();
            for (int i = 1; i <= 5; i++)
            {
                mixer.Refresh();
                Console.WriteLine($"REFRESH {i}: Connected={mixer.Connected} Audible={mixer.Audible} Volume={mixer.Volume} Error={mixer.Error ?? "<null>"}");
                if (mixer.Error != null) failures++;
                Thread.Sleep(300);
            }

            bool actualSpotify = actual.Any(n => n.Equals("Spotify", StringComparison.OrdinalIgnoreCase));
            bool actualChrome = actual.Any(n => n.Equals("chrome", StringComparison.OrdinalIgnoreCase));
            int browserCount = BrowserCount(mixer);
            Console.WriteLine($"CROSSCHECK: actualSpotify={actualSpotify} mixerConnected={mixer.Connected}; actualChrome={actualChrome} browserSessions={browserCount} mixerAudible={mixer.Audible}");
            if (actualSpotify != mixer.Connected) failures++;
            if (actualChrome && browserCount == 0) failures++;
            Console.WriteLine("STUB ERRORS REPORTED: " + Errors.Reported.Count);
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("FATAL: " + ex);
        }
        Console.WriteLine(failures == 0 ? "PASS: independent AudioMixer read-only test" : $"FAIL: {failures} error(s)");
        return failures == 0 ? 0 : 1;
    }

    // Read-only check of recognized Chrome sessions (AudioMixer exposes only Audible, not the browser list).
    private static int BrowserCount(AudioMixer mixer) =>
        ((System.Collections.ICollection)typeof(AudioMixer).GetField("browser", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mixer)!).Count;

    // Read-only enumeration: only reads process names of active sessions; never touches volumes.
    private static List<string> ListSessions(out string? error)
    {
        error = null;
        var names = new List<string>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (int i = 0; i < sessions.Count; ++i)
                    {
                        AudioSessionControl? session = sessions[i];
                        try
                        {
                            if (session.State == AudioSessionState.AudioSessionStateExpired || session.GetProcessID == 0) continue;
                            using var process = Process.GetProcessById((int)session.GetProcessID);
                            names.Add(process.ProcessName);
                        }
                        catch (ArgumentException) { }
                        finally { session?.Dispose(); }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
        }
        return names;
    }
}
