namespace Hush;

internal enum MusicSource { Spotify, YandexMusic, SpotifyWeb, YandexWeb }

internal static class Sources
{
    public static bool Web(this MusicSource source) => source is MusicSource.SpotifyWeb or MusicSource.YandexWeb;
    public static string Name(MusicSource source) => source is MusicSource.YandexMusic or MusicSource.YandexWeb ? "Яндекс Музыка" : "Spotify";

    public static bool IsBrowser(string id) => id.Equals("Chrome", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("Chrome.", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("Google.Chrome", StringComparison.OrdinalIgnoreCase)
        || id.EndsWith(@"\chrome.exe", StringComparison.OrdinalIgnoreCase);

    public static bool IsSpotify(string id) => id.Equals("Spotify", StringComparison.OrdinalIgnoreCase)
        || id.Equals("Spotify.exe", StringComparison.OrdinalIgnoreCase)
        || id.StartsWith("SpotifyAB.SpotifyMusic_", StringComparison.OrdinalIgnoreCase)
        || id.EndsWith(@"\Spotify.exe", StringComparison.OrdinalIgnoreCase);

    private static bool YandexName(string name) => name.ToLowerInvariant() is
        "яндекс музыка" or "яндекс.музыка" or "яндексмузыка" or "яндекс музыка beta" or
        "yandex music" or "yandex.music" or "yandexmusic" or "yandex-music" or "yandex music beta";

    public static bool IsYandexMusic(string id)
    {
        string name = System.IO.Path.GetFileName(id);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return YandexName(name) || name.ToLowerInvariant() is "ru.yandex.music" or "com.yandex.music" or
            "ru.yandex.desktop.music" or "ru.yandex.music.desktop" or "com.yandex.yandexmusic" or
            "com.squirrel.yandexmusic.yandexmusic" or "com.squirrel.yandex-music.yandex-music"
            || name.StartsWith("A025C540.Yandex.Music_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("A025C540.YandexMusic_", StringComparison.OrdinalIgnoreCase);
    }

    // Browser targets are never writable through Windows, even if the extension disconnects.
    public static bool IsMusic(string id, MusicSource source) => source switch
    {
        MusicSource.YandexMusic => IsYandexMusic(id),
        MusicSource.Spotify => IsSpotify(id),
        _ => false
    };

    public static bool IsMusicProcess(string processName, MusicSource source) => source switch
    {
        MusicSource.YandexMusic => YandexName(processName),
        MusicSource.Spotify => processName.Equals("Spotify", StringComparison.OrdinalIgnoreCase),
        _ => false
    };
}
