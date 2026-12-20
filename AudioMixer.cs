using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Hush;

// Music sessions are writable. Each output has its own original level.
internal sealed class AudioMixer : IDisposable
{
    private MusicSource source;

    public AudioMixer(MusicSource source = MusicSource.Spotify) => this.source = source;

    public void SetSource(MusicSource value)
    {
        if (source == value) return;
        Dispose();
        factor = 1;
        source = value;
    }

    private sealed class Channel(AudioSessionControl session)
    {
        public AudioSessionControl Session = session;
        public float Original = session.SimpleAudioVolume.Volume;
        private float? written;

        public void Observe()
        {
            float level = Session.SimpleAudioVolume.Volume;
            if (written == null || Math.Abs(level - written.Value) > .001f)
            {
                Original = level;
                written = null;
            }
        }

        public void Apply(double factor, bool force = false)
        {
            float value = (float)(Original * factor);
            if (!force && (written == null && factor == 1 || written == value)) return;
            Session.SimpleAudioVolume.Volume = value;
            written = factor == 1 ? null : value;
        }
    }

    private readonly Dictionary<string, Channel> music = new();
    private readonly List<AudioSessionControl> browser = new();
    private double factor = 1;
    public string? Error { get; private set; }
    public bool Connected => music.Count != 0;
    public int Volume => (int)Math.Round((music.Values.FirstOrDefault()?.Original ?? 0) * 100);
    public bool Audible => browser.Any(s => !s.SimpleAudioVolume.Mute && s.SimpleAudioVolume.Volume > 0 && s.AudioMeterInformation.MasterPeakValue > .001f);

    public void SetVolume(int percent)
    {
        foreach (var channel in music.Values)
        {
            channel.Original = Math.Clamp(percent, 0, 100) / 100f;
            channel.Apply(factor, true);
        }
    }

    public void SetFactor(double value)
    {
        factor = Math.Clamp(value, 0, 1);
        foreach (var channel in music.Values)
        {
            channel.Observe();
            channel.Apply(factor);
        }
    }

    public void Refresh()
    {
        Error = null;
        var found = new HashSet<string>();
        ClearBrowser();
        using var enumerator = new MMDeviceEnumerator();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            try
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
                            string name = process.ProcessName;
                            if (Sources.IsMusicProcess(name, source))
                            {
                                string id = session.GetSessionInstanceIdentifier;
                                found.Add(id);
                                if (!music.TryGetValue(id, out var channel)) music[id] = channel = new Channel(session);
                                else
                                {
                                    channel.Session.Dispose();
                                    channel.Session = session;
                                }
                                session = null;
                                channel.Observe();
                                channel.Apply(factor);
                            }
                            else if (name.Equals("chrome", StringComparison.OrdinalIgnoreCase))
                            {
                                browser.Add(session);
                                session = null;
                            }
                        }
                        catch (ArgumentException) when (session != null) { /* process ended during enumeration */ }
                        finally { session?.Dispose(); }
                    }
                }
            }
            catch (Exception ex) when (Errors.Audio(ex))
            {
                Error = Errors.Report("Не удалось прочитать микшер. Проверьте устройство вывода.", ex);
            }
        }
        foreach (string key in music.Keys.Where(k => !found.Contains(k)).ToArray()) Release(key);
    }

    private void ClearBrowser()
    {
        foreach (var session in browser) session.Dispose();
        browser.Clear();
    }

    private void Release(string key)
    {
        var channel = music[key];
        try { channel.Observe(); channel.Apply(1); }
        catch (Exception ex) when (Errors.Audio(ex))
        {
            Error = Errors.Report("Проверьте громкость плеера в микшере Windows.", ex);
        }
        finally { channel.Session.Dispose(); music.Remove(key); }
    }

    public void Dispose()
    {
        ClearBrowser();
        foreach (string key in music.Keys.ToArray()) Release(key);
    }
}
