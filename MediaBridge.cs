using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Hush;

internal sealed class MediaBridge : IDisposable
{
    private Manager? manager;
    private volatile bool dirty = true;
    private long retryAt;
    private MusicSource source;
    public Session? Spotify { get; private set; }
    public MusicSource Source => source;
    public string SourceName => Sources.Name(source);
    public bool Playing { get; private set; }
    public bool ChromePlaying { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public BitmapSource? Cover { get; private set; }
    public string? Error { get; private set; }
    public event Action? TrackChanged;

    public MediaBridge(MusicSource source = MusicSource.Spotify) => this.source = source;

    public void SetSource(MusicSource value)
    {
        value = Enum.IsDefined(value) ? value : MusicSource.Spotify;
        if (source == value) return;
        DisposeTarget();
        source = value;
        dirty = true;
    }

    private void OnTrack(Session sender, MediaPropertiesChangedEventArgs args) => dirty = true;

    public async Task RefreshAsync()
    {
        if (Environment.TickCount64 < retryAt) return;
        try
        {
            manager ??= await Manager.RequestAsync();
            Session? target = null;
            bool targetPlaying = false;
            bool chromePlaying = false;
            foreach (var session in manager.GetSessions())
            {
                try
                {
                    string id = session.SourceAppUserModelId ?? "";
                    bool playing = session.GetPlaybackInfo()?.PlaybackStatus == Status.Playing;
                    if (Sources.IsBrowser(id)) chromePlaying |= playing;
                    if (!Sources.IsMusic(id, source)) continue;
                    if (target == null || playing && !targetPlaying)
                    {
                        target = session;
                        targetPlaying = playing;
                    }
                }
                catch (Exception ex) when (Errors.Audio(ex))
                {
                    Errors.Report("Медиасессия завершилась во время обновления.", ex);
                }
            }

            // Chrome is either the selected music source or the lecture source, never both.
            ChromePlaying = !source.Web() && chromePlaying;
            if (Spotify != target)
            {
                DisposeTarget();
                Spotify = target;
                if (target != null) target.MediaPropertiesChanged += OnTrack;
                dirty = true;
            }
            Playing = targetPlaying;
            Error = null;
            if (!dirty || target == null) return;
            dirty = false;
            var info = await target.TryGetMediaPropertiesAsync();
            if (target != Spotify) return;
            var changed = Title != info.Title || Artist != info.Artist;
            Title = info.Title ?? "";
            Artist = info.Artist ?? "";
            Cover = null;
            if (info.Thumbnail != null)
            {
                try
                {
                    using var data = await info.Thumbnail.OpenReadAsync();
                    if (target != Spotify) return;
                    using var stream = data.AsStreamForRead();
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 360;
                    bitmap.StreamSource = stream;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    Cover = bitmap;
                }
                catch (Exception ex) { Errors.Report("Обложка недоступна.", ex); }
            }
            if (changed && Title.Length > 0) TrackChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Error = Errors.Report("Нет доступа к медиасессиям Windows. Повтор через 3 с.", ex);
            DisposeTarget();
            manager = null;
            Playing = ChromePlaying = false;
            retryAt = Environment.TickCount64 + 3000;
            dirty = true;
        }
    }

    public static async Task<bool> SendAsync(Session session, string command)
    {
        try
        {
            return command switch
            {
                "Previous" => await session.TrySkipPreviousAsync(),
                "Next" => await session.TrySkipNextAsync(),
                "PlayPause" => await session.TryTogglePlayPauseAsync(),
                "Pause" => await session.TryPauseAsync(),
                "Play" => await session.TryPlayAsync(),
                _ => false
            };
        }
        catch (Exception ex) { Errors.Report("Медиаплеер не принял команду " + command, ex); return false; }
    }

    private void DisposeTarget()
    {
        if (Spotify != null)
        {
            try { Spotify.MediaPropertiesChanged -= OnTrack; }
            catch (Exception ex) when (Errors.Audio(ex)) { Errors.Report("Медиасессия завершена.", ex); }
        }
        Spotify = null;
        Playing = false;
        Title = Artist = "";
        Cover = null;
    }

    public void Dispose()
    {
        DisposeTarget();
        manager = null;
        ChromePlaying = false;
    }
}
