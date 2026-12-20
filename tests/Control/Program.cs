using System.Reflection;
using Hush;
using Windows.Media.Control;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

internal static class Program
{
    private static readonly Type ControllerType = typeof(Controller);
    private static readonly MethodInfo TickMethod = ControllerType.GetMethod("Tick", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo NextScan = ControllerType.GetField("nextScan", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo NextMedia = ControllerType.GetField("nextMedia", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo NextSense = ControllerType.GetField("nextSense", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static int passed, failed;

    [STAThread]
    private static int Main()
    {
        try
        {
            InitWpf();
            DuckingTiming();
            Restore();
            ManualMixerChange();
            ManualControllerVolume();
            ManualMute();
            PauseMode();
            PauseOverride();
            PauseRejected();
            StopWhilePaused();
            SwitchPlayer();
            Check(Sources.IsYandexMusic(@"C:\Programs\Яндекс Музыка.exe"), "localized Yandex executable");
            Check(Sources.IsMusic("ru.yandex.music", MusicSource.YandexMusic), "Yandex session");
            Check(Sources.IsMusicProcess("Yandex Music", MusicSource.YandexMusic), "Yandex audio");
            foreach (var source in Enum.GetValues<MusicSource>())
                Check(!Sources.IsMusic("Chrome", source) && !Sources.IsMusicProcess("chrome", source), "Chrome is never writable: " + source);
            Check(!Sources.IsMusicProcess("Spotify", MusicSource.YandexMusic) && !Sources.IsMusicProcess("Yandex Music", MusicSource.Spotify), "desktop sessions isolated");
            Check(!Sources.IsYandexMusic(@"C:\Yandex Music\chrome.exe"), "folder name alone cannot select Chrome");
            var temp = System.IO.Directory.CreateTempSubdirectory("HushChrome-");
            try
            {
                ChromeSetup.Extract(temp.FullName);
                ChromeSetup.Extract(temp.FullName);
                Check(temp.GetFiles().Length == 4 && temp.GetFiles().All(f => f.Length > 0), "embedded extension extraction and update");
            }
            finally { temp.Delete(true); }
            BridgeTest.Run().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("FAIL unhandled: " + ex);
        }
        Console.WriteLine(failed == 0 ? $"PASS: {passed} checks" : $"FAILED: {failed} failed, {passed} passed");
        return failed == 0 ? 0 : 1;
    }

    private static void InitWpf()
    {
        // Hush's real Application startup registers the WPF pack: URI scheme and the default
        // resource assembly; unit-test hosts must do the same before Controller's fallback image loads.
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
    }

    private static (Controller c, Settings s, AudioMixer mixer, MediaBridge media) New(int mode = 0, bool enabled = true)
    {
        var settings = new Settings { Enabled = enabled, Mode = mode, Delay = 0, Wait = 0, Down = 0, Up = 0, Amount = 20, Step = 5 };
        var c = new Controller(settings);
        return (c, settings, AudioMixer.Last!, MediaBridge.Last!);
    }

    private static void Tick(Controller c)
    {
        NextScan.SetValue(c, 0L);
        NextMedia.SetValue(c, 0L);
        NextSense.SetValue(c, 0L);
        TickMethod.Invoke(c, new object?[] { null, EventArgs.Empty });
    }

    private static void Section(string name) => Console.WriteLine("-- " + name);

    private static void Check(bool condition, string name, string? detail = null)
    {
        if (condition) { passed++; Console.WriteLine("  ok   " + name); }
        else { failed++; Console.WriteLine("  FAIL " + name + (detail != null ? " — " + detail : "")); }
    }

    private static void Near(double actual, double expected, string name) =>
        Check(Math.Abs(actual - expected) < 1e-3, name, $"actual={actual:F4}, expected={expected:F4}");

    private static void DuckingTiming()
    {
        Section("Ducking timing/fade (real Ducking.cs, synthetic time)");
        var d = new Ducking();
        d.Detect(0, true, true, 0.3, 2);
        Check(!d.Active, "inactive before attack delay (t=0)");
        d.Detect(299, true, true, 0.3, 2);
        Check(!d.Active, "inactive just before attack delay (t=299)");
        d.Detect(300, true, true, 0.3, 2);
        Check(d.Active, "active at attack delay (t=300)");
        Near(d.Fade(300, .2, .5, 1), 1, "fade starts at 1");
        Near(d.Fade(550, .2, .5, 1), .6, "fade midpoint (smoothstep, t=550)");
        Near(d.Fade(800, .2, .5, 1), .2, "fade reaches target (t=800)");
        Check(!d.Fading, "not fading at target");

        d.Detect(900, true, false, .3, 2);
        d.Detect(1500, true, true, .3, 2);
        d.Detect(1600, true, false, .3, 2);
        d.Detect(3599, true, false, .3, 2);
        Check(d.Active, "release needs continuous quiet (still active at 3599)");
        d.Detect(3600, true, false, .3, 2);
        Check(!d.Active, "released after full quiet interval (t=3600)");
        Near(d.Fade(3600, 1, .5, 1), .2, "release fade starts from ducked level");
        Near(d.Fade(4100, 1, .5, 1), .6, "release fade midpoint");
        Near(d.Fade(4600, 1, .5, 1), 1, "release fade complete");

        d.Detect(4700, true, true, .3, 2);
        d.Detect(5000, true, true, .3, 2);
        Check(d.Active, "re-engages after delay");
        d.Detect(5200, false, true, .3, 2);
        Check(!d.Active, "disabling drops active immediately");
    }

    private static void Restore()
    {
        Section("Restore / enabled toggle / StopAsync");
        var (c, _, mixer, _) = New();
        mixer.Audible = true;
        Tick(c);
        Check(c.Engaged, "duck mode engages on audible signal");
        Near(mixer.ActualVolume, .14, "ducked volume = 70% * 20%");
        Check(c.State == "Chrome • музыка приглушена", "ducked state", c.State);
        Check(c.LevelText == "14%", "level text reflects ducked volume", c.LevelText);

        mixer.Audible = false;
        Tick(c);
        Check(!c.Engaged, "disengages when signal stops");
        Near(mixer.ActualVolume, .7, "restored to original 70%");
        Check(c.State == "Ожидание звука в Chrome", "idle state after restore", c.State);
        Check(c.LevelText == "70%", "level text restored", c.LevelText);

        mixer.Audible = true;
        Tick(c);
        Near(mixer.ActualVolume, .14, "re-ducked on new signal");
        c.Options.Enabled = false;
        Tick(c);
        Near(mixer.ActualVolume, .7, "disabling auto-duck restores volume");
        Check(!c.Engaged, "not engaged when disabled");
        Check(c.State == "Автоприглушение отключено", "disabled state", c.State);
        c.Options.Enabled = true;
        Tick(c);
        Check(c.Engaged, "re-enabled auto-duck engages immediately");
        Near(mixer.ActualVolume, .14, "re-ducked after re-enabling");

        c.StopAsync().GetAwaiter().GetResult();
        Near(mixer.ActualVolume, .7, "StopAsync restores ducked original volume");
    }

    private static void ManualMixerChange()
    {
        Section("Manual change in Windows mixer");
        var (c, _, mixer, _) = New();
        mixer.Audible = true;
        Tick(c);
        Near(mixer.ActualVolume, .14, "precondition ducked at 14%");
        mixer.ManualSet(.4f);
        Tick(c);
        Near(mixer.ActualVolume, .08, "manual 40% observed and re-ducked (40% * 20%)");
        Near(mixer.Original, .4, "manual volume adopted as new original");
        Check(c.Volume == 40, "controller reports new 40% volume", c.Volume.ToString());
        Check(c.LevelText == "8%", "level text shows 8%", c.LevelText);
        mixer.Audible = false;
        Tick(c);
        Near(mixer.ActualVolume, .4, "release restores user's manual 40%, not old 70%");
        Check(c.LevelText == "40%", "level text shows manual 40% after restore", c.LevelText);
    }

    private static void ManualControllerVolume()
    {
        Section("Manual controller volume Up/Down while ducked");
        var (c, _, mixer, _) = New();
        mixer.Audible = true;
        Tick(c);
        Check(c.Volume == 70, "initial controller volume 70", c.Volume.ToString());
        c.Execute("Up").GetAwaiter().GetResult();
        Check(c.Volume == 75, "Up raises controller volume to 75", c.Volume.ToString());
        Near(mixer.ActualVolume, .15, "Up applied through active duck factor (75% * 20%)");
        c.Execute("Down").GetAwaiter().GetResult();
        Check(c.Volume == 70, "Down returns controller volume to 70", c.Volume.ToString());
        Near(mixer.ActualVolume, .14, "Down applied through active duck factor");
        mixer.Audible = false;
        Tick(c);
        Near(mixer.ActualVolume, .7, "release restores controller-set 70%");
    }

    private static void ManualMute()
    {
        Section("Manual Mute toggle");
        var (c, _, mixer, _) = New();
        Tick(c);
        Check(!c.Engaged, "idle without signal");
        c.Execute("Mute").GetAwaiter().GetResult();
        Tick(c);
        Near(mixer.ActualVolume, 0, "manual Mute fades to zero");
        Check(c.State == "Звук выключен вручную", "manual mute state", c.State);
        Check(c.LevelText == "0%", "level text 0%", c.LevelText);
        c.Execute("Mute").GetAwaiter().GetResult();
        Tick(c);
        Near(mixer.ActualVolume, .7, "manual Mute off restores original 70%");
        Check(c.State == "Ожидание звука в Chrome", "idle state after unmute", c.State);
    }

    private static void PauseMode()
    {
        Section("Pause mode: pause / resume");
        var (c, _, mixer, media) = New(mode: 1);
        var session = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing };
        media.Spotify = session;
        media.Playing = true;
        media.ChromePlaying = true;
        media.Title = "Song";
        media.Artist = "Artist";
        Tick(c);
        Check(c.Engaged, "pause mode engages on Chrome signal");
        Check(session.Commands.Contains("Pause"), "Pause sent to Spotify", string.Join(",", session.Commands));
        Check(session.Status == Status.Paused, "fake session paused");
        Near(mixer.ActualVolume, .7, "pause mode leaves mixer volume untouched");
        Check(c.State == "Chrome • Spotify на паузе", "paused state", c.State);

        Tick(c);
        Check(session.Commands.Count(x => x == "Pause") == 1, "Pause not repeated while engaged");

        media.ChromePlaying = false;
        mixer.Audible = false;
        Tick(c);
        Check(session.Commands.Last() == "Play", "Play sent when signal stops", string.Join(",", session.Commands));
        Check(session.Status == Status.Playing, "fake session resumed");
        Check(!c.Engaged, "disengaged after signal stops");
        Check(c.State == "Ожидание звука в Chrome", "idle state after resume", c.State);
    }

    private static void PauseOverride()
    {
        Section("Pause mode: manual override");
        var (c, _, mixer, media) = New(mode: 1);
        var session = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing };
        media.Spotify = session;
        media.Playing = true;
        media.ChromePlaying = true;
        Tick(c);
        Tick(c);
        c.Execute("PlayPause").GetAwaiter().GetResult();
        Check(session.Status == Status.Playing, "manual PlayPause resumes Spotify");
        Check(session.Commands.SequenceEqual(new[] { "Pause", "PlayPause" }), "commands Pause,PlayPause", string.Join(",", session.Commands));
        Tick(c);
        Check(session.Commands.Count(x => x == "Pause") == 1, "controller does not pause again after manual override");
        Check(c.State == "Chrome • воспроизведение", "state shows user playback", c.State);
        media.ChromePlaying = false;
        mixer.Audible = false;
        Tick(c);
        Check(!session.Commands.Contains("Play"), "no forced Play after manual override");
        Check(session.Status == Status.Playing, "manual playback remains playing");
    }

    private static void PauseRejected()
    {
        Section("Pause mode: rejected pause command");
        var (c, _, mixer, media) = New(mode: 1);
        var session = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing, AcceptPause = false };
        media.Spotify = session;
        media.Playing = true;
        media.ChromePlaying = true;
        Tick(c);
        Check(session.Commands.Count(x => x == "Pause") == 1, "Pause attempt sent once", string.Join(",", session.Commands));
        Check(session.Status == Status.Playing, "session stayed playing");
        Check(c.State == "Chrome • воспроизведение", "state shows playing", c.State);
        Check(c.Notice.Contains("Spotify не принял паузу"), "warning shown for rejected pause", c.Notice);
        Tick(c);
        Check(session.Commands.Count(x => x == "Pause") == 1, "rejected pause not retried while engaged");

        media.ChromePlaying = false;
        Tick(c);
        session.AcceptPause = true;
        media.ChromePlaying = true;
        Tick(c);
        Check(session.Status == Status.Paused, "pause retried after re-engage once accepted");
        Check(c.State == "Chrome • Spotify на паузе", "paused state after retry", c.State);
    }

    private static void SwitchPlayer()
    {
        Section("Changing sources releases only the previous player");
        var (c, settings, mixer, media) = New(mode: 1);
        var old = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing };
        media.Spotify = old;
        media.ChromePlaying = true;
        Tick(c);
        settings.MusicSource = 1;
        Check(old.Status == Status.Playing, "resume previous source");
        Check(mixer.Source == MusicSource.YandexMusic && media.Source == mixer.Source, "Yandex target for both interfaces");
        var next = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing };
        media.Spotify = next;
        media.ChromePlaying = true;
        Tick(c);
        Check(next.Status == Status.Paused && c.State.Contains("Яндекс Музыка"), "pause Yandex only");
        mixer.Audible = true;
        settings.MusicSource = 3;
        Tick(c);
        Check(!c.Engaged && !c.Transport && !c.Available, "web without extension ignores aggregate Chrome sound");
        Check(next.Status == Status.Playing, "restore Yandex on switching to Chrome");
        c.StopAsync().GetAwaiter().GetResult();
    }

    private static void StopWhilePaused()
    {
        Section("Pause mode: StopAsync resumes Spotify paused by controller");
        var (c, _, mixer, media) = New(mode: 1);
        var session = new GlobalSystemMediaTransportControlsSession { Status = Status.Playing };
        media.Spotify = session;
        media.Playing = true;
        media.ChromePlaying = true;
        Tick(c);
        Check(session.Status == Status.Paused, "precondition paused by controller");
        c.StopAsync().GetAwaiter().GetResult();
        Check(session.Commands.Last() == "Play", "Play sent on shutdown", string.Join(",", session.Commands));
        Check(session.Status == Status.Playing, "Spotify resumed on shutdown");
    }
}
