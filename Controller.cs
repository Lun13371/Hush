using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Hush;

public sealed partial class Controller : ObservableObject
{
    private readonly AudioMixer mixer;
    private readonly MediaBridge media;
    private Ducking duck = new();
    private WebBridge? web;
    private int webTab, generation;
    public bool IsWeb => media.Source.Web();
    public bool IsDesktop => !IsWeb;
    [ObservableProperty] public partial string ChromeStatus { get; private set; } = "Выберите источник «Chrome» на главной для проверки связи.";
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background);
    private readonly BitmapImage fallback = new(new Uri("pack://application:,,,/Assets/Cover.png"));
    private long nextScan, nextMedia, nextSense, testEnd, messageEnd;
    private bool busy, stopping, overridden, attempted, manualMute;
    private Session? pausedByUs;
    private Task? pendingPause;
    private string? audioError;
    public Settings Options { get; }
    public event Action? NewTrack;
    [ObservableProperty] public partial string Title { get; private set; } = "Spotify";
    [ObservableProperty] public partial string Artist { get; private set; } = "Включите музыку в Spotify";
    [ObservableProperty] public partial string PlaybackIcon { get; private set; } = "\uE768";
    [ObservableProperty] public partial string PlaybackText { get; private set; } = "Воспроизвести";
    [ObservableProperty] public partial string State { get; private set; } = "Подключение…";
    [ObservableProperty] public partial string Notice { get; private set; } = "";
    [ObservableProperty] public partial string LevelText { get; private set; } = "—";
    [ObservableProperty] public partial string TestText { get; private set; } = "Проверить эффект";
    [ObservableProperty] public partial bool Available { get; private set; }
    [ObservableProperty] public partial bool Transport { get; private set; }
    [ObservableProperty] public partial bool Engaged { get; private set; }
    [ObservableProperty] public partial ImageSource? Art { get; private set; }
    private int volume;
    public int Volume
    {
        get => volume;
        set
        {
            if (!Available) return;
            if (web != null)
            {
                value = Math.Clamp(value, 0, 100);
                if (SetProperty(ref volume, value)) _ = web.SendAsync("Volume", value);
                return;
            }
            try { mixer.SetVolume(value); SetProperty(ref volume, mixer.Volume); }
            catch (Exception ex) when (Errors.Audio(ex)) { Warn(Errors.Report("Не удалось изменить громкость плеера.", ex)); }
        }
    }

    private MusicSource Selected => Enum.IsDefined((MusicSource)Options.MusicSource) ? (MusicSource)Options.MusicSource : MusicSource.Spotify;
    public Controller(Settings settings)
    {
        Options = settings;
        mixer = new AudioMixer(Selected);
        media = new MediaBridge(Selected);
        if (IsWeb) web = new WebBridge(Selected);
        Art = fallback;
        timer.Interval = TimeSpan.FromMilliseconds(100);
        timer.Tick += Tick;
        media.TrackChanged += () => NewTrack?.Invoke();
        Options.PropertyChanged += (_, e) =>
        {
            if (stopping) return;
            if (e.PropertyName == nameof(Settings.MusicSource)) ChangePlayer();
            if (e.PropertyName is nameof(Settings.Enabled) or nameof(Settings.Mode))
            {
                testEnd = 0;
                attempted = overridden = false;
            }
        };
    }

    private void ChangePlayer()
    {
        generation++;
        _ = ResumeAsync();
        web?.Dispose();
        web = null;
        media.SetSource(Selected);
        mixer.SetSource(Selected);
        audioError = null;
        nextScan = nextMedia = nextSense = testEnd = messageEnd = 0;
        manualMute = attempted = overridden = Available = Transport = false;
        duck = new();
        webTab = 0;
        Title = media.SourceName;
        Artist = "Подключение…";
        Art = fallback;
        if (IsWeb) web = new WebBridge(Selected);
        else ChromeStatus = "Для проверки выберите плеер с пометкой «Chrome» на главной.";
        OnPropertyChanged(nameof(IsWeb));
        OnPropertyChanged(nameof(IsDesktop));
        Tick(null, EventArgs.Empty);
        if (mixer.Error != null) Warn(mixer.Error);
    }

    public void Start() { timer.Start(); Tick(null, EventArgs.Empty); }
    public void Warn(string text) { Notice = text; messageEnd = Environment.TickCount64 + 7500; }
    private void Playback(bool playing)
    {
        PlaybackIcon = playing ? "\uE769" : "\uE768";
        PlaybackText = playing ? "Пауза" : "Воспроизвести";
    }

    private async Task ReadMedia()
    {
        int version = generation;
        busy = true;
        try
        {
            await media.RefreshAsync();
            if (version != generation || stopping) return;
            Transport = media.Spotify != null;
            Title = string.IsNullOrWhiteSpace(media.Title) ? media.SourceName : media.Title;
            Artist = !Transport ? "Запустите трек в приложении" : string.IsNullOrWhiteSpace(media.Artist) ? media.SourceName : media.Artist;
            Art = media.Cover ?? fallback;
            Playback(media.Playing);
        }
        finally { busy = false; }
    }

    private void ReadTab(WebBridge bridge, WebBridge.Snapshot? tab)
    {
        int id = tab?.Tab ?? 0;
        ChromeStatus = bridge.Error ?? (tab == null ? "Ожидание подключения расширения" : id > 0 ? $"Подключено • {media.SourceName}" : "Расширение на связи. Откройте или обновите плеер.");
        if (webTab != id)
        {
            webTab = id;
            attempted = overridden = false;
            bridge.SetFactor(duck.Level);
        }
        Transport = id > 0;
        Available = Transport && tab!.Volume >= 0;
        if (Available) SetProperty(ref volume, tab!.Volume, nameof(Volume));
        bool changed = Transport && !string.IsNullOrWhiteSpace(tab!.Title) && (tab.Title != Title || tab.Artist != Artist && tab.Artist.Length > 0);
        Title = string.IsNullOrWhiteSpace(tab?.Title) ? media.SourceName : tab.Title;
        Artist = tab == null ? "Ожидание расширения Hush" : !Transport ? "Откройте плеер в Chrome и включите трек" :
            string.IsNullOrWhiteSpace(tab.Artist) ? media.SourceName : tab.Artist;
        Playback(tab?.Playing == true);
        if (changed) NewTrack?.Invoke();
    }

    private void Tick(object? sender, EventArgs args)
    {
        long now = Environment.TickCount64;
        if (stopping) return;
        var tab = web?.State;
        if (web != null) ReadTab(web, tab);
        else if (!busy && now >= nextMedia) { nextMedia = now + 400; _ = ReadMedia(); }
        try
        {
            if (web == null && now >= nextScan)
            {
                nextScan = now + 1500;
                mixer.Refresh();
                audioError = mixer.Error;
                Available = mixer.Connected;
                SetProperty(ref volume, mixer.Volume, nameof(Volume));
            }
            if (now >= nextSense)
            {
                nextSense = now + 90;
                bool signal = web != null ? Transport && tab?.Other == true :
                    (Options.Detection != 2 && media.ChromePlaying) || (Options.Detection != 1 && mixer.Audible);
                duck.Detect(now, Options.Enabled, signal, Options.Delay, Options.Wait);
            }
            bool testing = now < testEnd;
            Engaged = testing || duck.Active;
            bool pause = Engaged && Options.Mode == 1;
            if (web != null)
            {
                if (pause && !attempted && !overridden && tab?.Playing == true)
                {
                    attempted = true;
                    _ = web.SendAsync("Pause");
                }
                if (!pause && attempted) _ = web.SendAsync("Release");
            }
            else if (pendingPause?.IsCompleted != false)
            {
                if (!pause && pausedByUs != null) _ = ResumeAsync();
                else if (pause && !overridden && !attempted && media.Playing && media.Spotify != null)
                    pendingPause = PauseAsync(media.Spotify);
            }
            if (!pause) overridden = attempted = false;
            double goal = manualMute ? 0 : !Engaged || pause ? 1 : Options.Mode == 2 ? 0 : Options.Amount / 100d;
            double old = duck.Level;
            double level = duck.Fade(now, goal, Options.Down, Options.Up);
            if (level != old)
            {
                if (web != null) web.SetFactor(level);
                else mixer.SetFactor(level);
            }
            int ms = duck.Fading ? 30 : 100;
            if (timer.Interval.TotalMilliseconds != ms) timer.Interval = TimeSpan.FromMilliseconds(ms);
            TestText = testing ? "Завершить проверку" : "Проверить эффект";
            LevelText = Available ? $"{Math.Round(volume * level)}%" : "—";
            bool paused = pausedByUs != null || tab?.Paused == true;
            State = testing ? "Проверка эффекта" : manualMute ? "Звук выключен вручную" : !Options.Enabled ? "Автоприглушение отключено" :
                Engaged ? pause ? paused ? $"Chrome • {media.SourceName} на паузе" : "Chrome • воспроизведение" : "Chrome • музыка приглушена" :
                duck.Fading ? "Восстанавливаем громкость" : "Ожидание звука в Chrome";
            if (now >= messageEnd) Notice = web != null ? web.Error ?? tab?.Error ?? "" : audioError ?? media.Error ??
                (Available && !Transport ? "Плеер не передаёт медиасессию Windows. Доступна только громкость." : "");
        }
        catch (Exception ex) when (Errors.Audio(ex)) { Warn(Errors.Report("Микшер недоступен. Проверьте устройство вывода.", ex)); }
    }

    private async Task PauseAsync(Session session)
    {
        attempted = true;
        int version = generation;
        if (await MediaBridge.SendAsync(session, "Pause"))
        {
            if (version != generation) await MediaBridge.SendAsync(session, "Play");
            else if (!overridden) pausedByUs = session;
        }
        else Warn($"{media.SourceName} не принял паузу. Попробуйте режим «Приглушить».");
    }

    private async Task ResumeAsync()
    {
        var session = pausedByUs;
        pausedByUs = null;
        if (session == null) return;
        try
        {
            if (session.GetPlaybackInfo()?.PlaybackStatus == Status.Paused && !await MediaBridge.SendAsync(session, "Play"))
                Warn("Не удалось продолжить музыку. Нажмите «Воспроизвести».");
        }
        catch (Exception e) { Warn(Errors.Report("Медиасессия закрыта.", e)); }
    }

    public async Task Execute(string action)
    {
        switch (action)
        {
            case "Test":
                if (testEnd > Environment.TickCount64) testEnd = 0;
                else if (!(Options.Mode == 1 ? Transport : Available)) Warn("Сначала запустите трек в выбранном плеере.");
                else testEnd = Environment.TickCount64 + 3000 + (long)(1000 * Options.Down);
                break;
            case "Toggle": Options.Enabled = !Options.Enabled; break;
            case "Mute": manualMute = !manualMute; break;
            case "Up":
            case "Down":
                if (!Available) Warn("Громкость недоступна. Запустите трек в выбранном плеере.");
                else { manualMute = false; Volume += action == "Up" ? Options.Step : -Options.Step; }
                break;
            case "PlayPause":
            case "Next":
            case "Previous":
                if (!Transport) { Warn("Сначала запустите трек в выбранном плеере."); return; }
                if (action == "PlayPause" && Engaged && Options.Mode == 1) { overridden = true; pausedByUs = null; }
                bool sent = web != null ? await web.SendAsync(action) : media.Spotify is { } target && await MediaBridge.SendAsync(target, action);
                if (!sent) Warn("Плеер не принял команду.");
                else if (action != "PlayPause" && Engaged && Options.Mode == 1) attempted = false;
                nextMedia = 0;
                break;
        }
    }

    public async Task StopAsync()
    {
        stopping = true;
        timer.Stop();
        web?.Dispose();
        mixer.Dispose();
        if (pendingPause != null) await pendingPause;
        await ResumeAsync();
        media.Dispose();
    }
}
