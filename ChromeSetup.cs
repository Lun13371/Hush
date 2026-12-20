using System.Diagnostics;
using System.IO;

namespace Hush;

internal static class ChromeSetup
{
    public static string Folder => Path.Combine(Errors.Folder, "ChromeExtension");
    private static readonly string[] Files = ["worker.js", "player.js", "relay.js", "manifest.json"];

    public static void Extract(string folder)
    {
        Directory.CreateDirectory(folder);
        var assembly = typeof(ChromeSetup).Assembly;
        foreach (string file in Files)
        {
            using Stream input = assembly.GetManifestResourceStream("Chrome." + file)
                ?? throw new InvalidDataException("Не удалось прочитать файл расширения: " + file);
            string destination = Path.Combine(folder, file);
            string temporary = destination + ".tmp";
            using (var output = File.Create(temporary)) input.CopyTo(output);
            File.Move(temporary, destination, true);
        }
    }

    public static void OpenExtensionsPage()
    {
        var locations = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData };
        var chrome = locations.Select(root => Path.Combine(Environment.GetFolderPath(root), @"Google\Chrome\Application\chrome.exe")).FirstOrDefault(File.Exists);
        if (chrome == null) throw new FileNotFoundException("Google Chrome");
        using var process = Process.Start(new ProcessStartInfo(chrome, "chrome://extensions/") { UseShellExecute = false });
    }
}
