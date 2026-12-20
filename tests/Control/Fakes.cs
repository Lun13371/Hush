using System.Windows.Media.Imaging;

namespace Windows.Media.Control
{
    public enum GlobalSystemMediaTransportControlsSessionPlaybackStatus
    {
        Closed, Opened, Changing, Stopped, Playing, Paused
    }

    public sealed class GlobalSystemMediaTransportControlsSessionPlaybackInfo
    {
        public GlobalSystemMediaTransportControlsSessionPlaybackStatus PlaybackStatus { get; set; }
    }

    public sealed class GlobalSystemMediaTransportControlsSession
    {
        public GlobalSystemMediaTransportControlsSessionPlaybackStatus Status { get; set; }
        public bool AcceptCommands { get; set; } = true;
        public bool AcceptPause { get; set; } = true;
        public bool AcceptPlay { get; set; } = true;
        public bool AcceptToggle { get; set; } = true;
        public List<string> Commands { get; } = new();

        public GlobalSystemMediaTransportControlsSessionPlaybackInfo GetPlaybackInfo() =>
            new() { PlaybackStatus = Status };

        internal Task<bool> Execute(string command)
        {
            Commands.Add(command);
            if (!AcceptCommands) return Task.FromResult(false);
            switch (command)
            {
                case "Pause":
                    if (!AcceptPause) return Task.FromResult(false);
                    Status = GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused;
                    return Task.FromResult(true);
                case "Play":
                    if (!AcceptPlay) return Task.FromResult(false);
                    Status = GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    return Task.FromResult(true);
                case "PlayPause":
                    if (!AcceptToggle) return Task.FromResult(false);
                    Status = Status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                        ? GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused
                        : GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                    return Task.FromResult(true);
                case "Next":
                case "Previous":
                    return Task.FromResult(true);
                default:
                    return Task.FromResult(false);
            }
        }
    }
}

namespace Hush
{
    using Windows.Media.Control;
    using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
    using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

    // Fake mixer mirroring AudioMixer.Channel Observe/Apply semantics (no real audio).
    internal sealed class AudioMixer : IDisposable
    {
        private float original = .7f;
        private float? written;
        private double factor = 1;

        public AudioMixer(MusicSource source) { Last = this; Source = source; }
        public MusicSource Source { get; private set; }
        public void SetSource(MusicSource source) { Dispose(); factor = 1; Source = source; }
        public static AudioMixer? Last { get; private set; }
        public string? Error { get; set; }
        public bool Connected { get; set; } = true;
        public bool Audible { get; set; }
        public float ActualVolume { get; set; } = .7f;
        public float Original => original;
        public int Volume => (int)Math.Round(original * 100);
        public int Writes { get; private set; }

        public void SetVolume(int percent)
        {
            original = Math.Clamp(percent, 0, 100) / 100f;
            Apply(factor, true);
        }

        public void SetFactor(double value)
        {
            factor = Math.Clamp(value, 0, 1);
            Observe();
            Apply(factor);
        }

        public void Refresh()
        {
            Error = null;
            Observe();
            Apply(factor);
        }

        public void ManualSet(float value) => ActualVolume = value;

        private void Observe()
        {
            float level = ActualVolume;
            if (written == null || Math.Abs(level - written.Value) > .001f)
            {
                original = level;
                written = null;
            }
        }

        private void Apply(double f, bool force = false)
        {
            float value = (float)(original * f);
            if (!force && ((written == null && f == 1) || written == value)) return;
            ActualVolume = value;
            Writes++;
            written = f == 1 ? null : value;
        }

        public void Dispose()
        {
            Observe();
            Apply(1);
        }
    }

    // Fake media bridge with controllable Spotify session and Chrome signal (no real media).
    internal sealed class MediaBridge : IDisposable
    {
        public MediaBridge(MusicSource source) { Last = this; Source = source; }
        public MusicSource Source { get; private set; }
        public string SourceName => Sources.Name(Source);
        public void SetSource(MusicSource source) { Spotify = null; Source = source; Playing = ChromePlaying = false; }
        public static MediaBridge? Last { get; private set; }
        public Session? Spotify { get; set; }
        public bool Playing { get; set; }
        public bool ChromePlaying { get; set; }
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public BitmapSource? Cover { get; set; }
        public string? Error { get; set; }
        public bool SyncPlayingFromSession { get; set; } = true;
        public int Refreshes { get; private set; }
        public event Action? TrackChanged;

        public Task RefreshAsync()
        {
            Refreshes++;
            if (SyncPlayingFromSession && Spotify is { } s)
                Playing = s.Status == Status.Playing;
            return Task.CompletedTask;
        }

        public static Task<bool> SendAsync(Session session, string command) => session.Execute(command);

        public void RaiseTrackChanged() => TrackChanged?.Invoke();

        public void Dispose() { Spotify = null; }
    }
}
