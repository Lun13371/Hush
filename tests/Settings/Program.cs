using Hush;

namespace HushSettingsTests;

internal static class Program
{
    private static readonly Dictionary<string, string> DefaultKeys = new()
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

    private static int passed;
    private static int failed;
    private static string testDir = "";

    private static int Main()
    {
        // The test copy of Settings.cs refuses to work without this variable, so real LocalAppData is never touched.
        testDir = Path.Combine(Path.GetTempPath(), "Hush-SettingsTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(testDir);
        Environment.SetEnvironmentVariable("HUSH_SETTINGS_TEST_DIR", testDir);
        Console.WriteLine($"temp settings dir: {testDir}");
        try
        {
            Run("значения по умолчанию без файла настроек", DefaultsWithoutFile);
            Run("save -> load: полный roundtrip и перезапись", SaveLoadRoundtrip);
            Run("частичный JSON: отсутствующие поля берут значения по умолчанию", PartialJsonKeepsDefaults);
            Run("лишние поля и ключи в JSON игнорируются", UnknownFieldsIgnored);
            Run("Keys: null и null-значения заменяются на умолчания", NullKeysFallback);
            Run("выходящие за пределы значения ограничиваются при загрузке", OutOfRangeClamped);
            Run("битый JSON: умолчания, предупреждение, Hush.log во временной папке", BrokenJsonWarnsAndLogsInTemp);
            Run("пустой файл и прочие виды битого JSON", BrokenJsonVariants);
            Run("save после битого файла восстанавливает настройки", SaveRecoversBrokenFile);
            Run("save создаёт отсутствующую папку настроек", SaveCreatesDirectory);
            Run("тестовая копия Settings.cs совпадает с исходником (кроме папки)", TestCopyMatchesAppSource);
        }
        finally
        {
            try
            {
                if (Directory.Exists(testDir)) Directory.Delete(testDir, true);
            }
            catch (Exception e)
            {
                Console.WriteLine($"WARN: не удалось удалить {testDir}: {e.Message}");
            }
        }
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception e)
        {
            failed++;
            Console.WriteLine($"FAIL  {name}\n      {e.GetType().Name}: {e.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: ожидалось [{expected}], получено [{actual}]");
    }

    private static string SettingsFile => Path.Combine(testDir, "settings.json");

    private static void ResetDir()
    {
        if (Directory.Exists(testDir)) Directory.Delete(testDir, true);
        Directory.CreateDirectory(testDir);
    }

    private static void WriteSettings(string json)
    {
        ResetDir();
        File.WriteAllText(SettingsFile, json);
    }

    private static void AssertKeys(Dictionary<string, string> actual, string name, params (string Key, string Value)[] overrides)
    {
        var expected = new Dictionary<string, string>(DefaultKeys);
        foreach (var (key, value) in overrides) expected[key] = value;
        Eq(expected.Count, actual.Count, $"{name}.Keys.Count");
        foreach (var (key, value) in expected)
        {
            Assert(actual.TryGetValue(key, out var got), $"{name}.Keys не содержит {key}");
            Eq(value, got ?? "<null>", $"{name}.Keys[{key}]");
        }
    }

    private static void AssertDefaults(Settings s, string name)
    {
        Eq(true, s.Enabled, $"{name}.Enabled");
        Eq(true, s.KeysEnabled, $"{name}.KeysEnabled");
        Eq(false, s.Osd, $"{name}.Osd");
        Eq(0, s.Mode, $"{name}.Mode");
        Eq(0, s.Detection, $"{name}.Detection");
        Eq(20, s.Amount, $"{name}.Amount");
        Eq(5, s.Step, $"{name}.Step");
        Eq(0.5, s.Down, $"{name}.Down");
        Eq(1.0, s.Up, $"{name}.Up");
        Eq(0.3, s.Delay, $"{name}.Delay");
        Eq(2.0, s.Wait, $"{name}.Wait");
        AssertKeys(s.Keys, name);
    }

    private static void DefaultsWithoutFile()
    {
        ResetDir();
        var s = Settings.Load(out string? warning);
        Eq<string?>(null, warning, "warning");
        AssertDefaults(s, "defaults");
        Assert(!File.Exists(SettingsFile), "settings.json не должен создаваться при Load");
        Eq(0, Directory.EnumerateFileSystemEntries(testDir).Count(), "папка настроек должна остаться пустой");

        var a = Settings.Defaults();
        a["PlayPause"] = "changed";
        Eq("Ctrl+Alt+Space", Settings.Defaults()["PlayPause"], "Defaults() должен возвращать новую копию");
    }

    private static void SaveLoadRoundtrip()
    {
        ResetDir();
        var s = Settings.Load(out string? w0);
        Eq<string?>(null, w0, "warning первоначальной загрузки");
        s.Enabled = false;
        s.KeysEnabled = false;
        s.Osd = true;
        s.Mode = 2;
        s.Detection = 1;
        s.Amount = 63;
        s.Step = 12;
        s.Down = 1.25;
        s.Up = 2.5;
        s.Delay = 0.75;
        s.Wait = 4.5;
        s.Keys = new Dictionary<string, string>(DefaultKeys)
        {
            ["PlayPause"] = "Ctrl+Shift+P",
            ["Mute"] = "Ctrl+Alt+M",
            ["Show"] = "Ctrl+Alt+S"
        };
        s.Save();

        Assert(File.Exists(SettingsFile), "settings.json должен быть создан");
        Assert(!File.Exists(SettingsFile + ".tmp"), "settings.json.tmp не должен оставаться");
        var json = File.ReadAllText(SettingsFile);
        Assert(json.Contains("\"Amount\": 63", StringComparison.Ordinal), "JSON должен быть отформатирован с отступами");
        Assert(json.Contains("\"PlayPause\"", StringComparison.Ordinal), "JSON должен содержать изменённый ключ");

        var l = Settings.Load(out string? w1);
        Eq<string?>(null, w1, "warning после валидного сохранения");
        Eq(false, l.Enabled, "roundtrip.Enabled");
        Eq(false, l.KeysEnabled, "roundtrip.KeysEnabled");
        Eq(true, l.Osd, "roundtrip.Osd");
        Eq(2, l.Mode, "roundtrip.Mode");
        Eq(1, l.Detection, "roundtrip.Detection");
        Eq(63, l.Amount, "roundtrip.Amount");
        Eq(12, l.Step, "roundtrip.Step");
        Eq(1.25, l.Down, "roundtrip.Down");
        Eq(2.5, l.Up, "roundtrip.Up");
        Eq(0.75, l.Delay, "roundtrip.Delay");
        Eq(4.5, l.Wait, "roundtrip.Wait");
        AssertKeys(l.Keys, "roundtrip", ("PlayPause", "Ctrl+Shift+P"), ("Mute", "Ctrl+Alt+M"), ("Show", "Ctrl+Alt+S"));

        l.Amount = 15;
        l.Save();
        var l2 = Settings.Load(out string? w2);
        Eq<string?>(null, w2, "warning после перезаписи");
        Eq(15, l2.Amount, "перезапись.Amount");
        Eq(false, l2.Enabled, "перезапись сохраняет остальные поля");
        AssertKeys(l2.Keys, "перезапись", ("PlayPause", "Ctrl+Shift+P"), ("Mute", "Ctrl+Alt+M"), ("Show", "Ctrl+Alt+S"));
    }

    private static void PartialJsonKeepsDefaults()
    {
        WriteSettings("""
        {
          "Amount": 42,
          "Keys": { "Mute": "Ctrl+Alt+M", "Show": "Ctrl+Alt+S" }
        }
        """);
        var s = Settings.Load(out string? warning);
        Eq<string?>(null, warning, "warning");
        Eq(42, s.Amount, "Amount");
        Eq(true, s.Enabled, "Enabled");
        Eq(true, s.KeysEnabled, "KeysEnabled");
        Eq(false, s.Osd, "Osd");
        Eq(0, s.Mode, "Mode");
        Eq(0, s.Detection, "Detection");
        Eq(5, s.Step, "Step");
        Eq(0.5, s.Down, "Down");
        Eq(1.0, s.Up, "Up");
        Eq(0.3, s.Delay, "Delay");
        Eq(2.0, s.Wait, "Wait");
        AssertKeys(s.Keys, "partial", ("Mute", "Ctrl+Alt+M"), ("Show", "Ctrl+Alt+S"));
    }

    private static void UnknownFieldsIgnored()
    {
        WriteSettings("""
        {
          "Enabled": false,
          "UnknownProperty": { "nested": [1, 2, 3] },
          "Keys": { "Next": "Ctrl+Alt+N", "Bogus": "Ctrl+Alt+B" }
        }
        """);
        var s = Settings.Load(out string? warning);
        Eq<string?>(null, warning, "warning");
        Eq(false, s.Enabled, "Enabled");
        Eq(20, s.Amount, "Amount по умолчанию");
        Assert(!s.Keys.ContainsKey("Bogus"), "неизвестный ключ должен отбрасываться");
        AssertKeys(s.Keys, "unknown", ("Next", "Ctrl+Alt+N"));
    }

    private static void NullKeysFallback()
    {
        WriteSettings("""{ "Keys": null }""");
        var s = Settings.Load(out string? w1);
        Eq<string?>(null, w1, "warning для Keys: null");
        AssertDefaults(s, "Keys: null");

        WriteSettings("""{ "Keys": { "Mute": null, "PlayPause": "Ctrl+Alt+P" } }""");
        var s2 = Settings.Load(out string? w2);
        Eq<string?>(null, w2, "warning для null-значения ключа");
        Eq(20, s2.Amount, "Amount по умолчанию");
        AssertKeys(s2.Keys, "null value", ("PlayPause", "Ctrl+Alt+P"));
    }

    private static void OutOfRangeClamped()
    {
        WriteSettings("""
        { "Mode": 9, "Detection": -4, "Step": 0, "Amount": 150, "Delay": -1, "Wait": 99, "Up": 10, "Down": -5 }
        """);
        var s = Settings.Load(out string? w1);
        Eq<string?>(null, w1, "warning (clamp)");
        Eq(2, s.Mode, "Mode max");
        Eq(0, s.Detection, "Detection min");
        Eq(1, s.Step, "Step min");
        Eq(100, s.Amount, "Amount max");
        Eq(0.0, s.Delay, "Delay min");
        Eq(10.0, s.Wait, "Wait max");
        Eq(5.0, s.Up, "Up max");
        Eq(0.0, s.Down, "Down min");
        AssertKeys(s.Keys, "clamp keys");

        WriteSettings("""
        { "Mode": -1, "Detection": 7, "Step": 99, "Amount": -5, "Delay": 9, "Wait": -3, "Up": -1, "Down": 99 }
        """);
        var s2 = Settings.Load(out string? w2);
        Eq<string?>(null, w2, "warning (clamp 2)");
        Eq(0, s2.Mode, "Mode min");
        Eq(2, s2.Detection, "Detection max");
        Eq(20, s2.Step, "Step max");
        Eq(0, s2.Amount, "Amount min");
        Eq(3.0, s2.Delay, "Delay max");
        Eq(0.0, s2.Wait, "Wait min");
        Eq(0.0, s2.Up, "Up min");
        Eq(5.0, s2.Down, "Down max");
    }

    private static void BrokenJsonWarnsAndLogsInTemp()
    {
        ResetDir();
        File.WriteAllText(SettingsFile, "{ \"Enabled\": true, ");
        var s = Settings.Load(out string? warning);
        Assert(warning != null, "ожидалось предупреждение о битом JSON");
        Assert(warning!.Contains("Не удалось прочитать настройки", StringComparison.Ordinal), $"неожиданный текст предупреждения: {warning}");
        AssertDefaults(s, "broken");

        var log = Path.Combine(testDir, "Hush.log");
        Assert(File.Exists(log), "Hush.log должен быть записан во временную папку");
        var logText = File.ReadAllText(log);
        Assert(logText.Contains("Не удалось прочитать настройки", StringComparison.Ordinal), "Hush.log должен содержать сообщение");
        Assert(logText.Contains("JsonException", StringComparison.Ordinal), "Hush.log должен содержать исключение");

        var files = Directory.GetFileSystemEntries(testDir)
            .Select(p => Path.GetFileName(p) ?? "")
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();
        Assert(files.SequenceEqual(new[] { "Hush.log", "settings.json" }), $"неожиданные файлы в temp: {string.Join(", ", files)}");
    }

    private static void BrokenJsonVariants()
    {
        string[] badJson =
        [
            "",
            "   \r\n",
            "null",
            "[]",
            "42",
            "\"text\"",
            "{",
            "{ \"Amount\": ",
            """{ "Amount": "abc" }""",
            """{ "Enabled": 1 }""",
            """{ "Amount": 1.5 }""",
            """{ "Keys": [] }""",
            """{ "Amount": 30, "Keys": { "Mute": "Ctrl+Alt+M" """,
            "/* comment */ {}"
        ];
        foreach (var json in badJson)
        {
            WriteSettings(json);
            var s = Settings.Load(out string? warning);
            Assert(warning != null, $"ожидалось предупреждение для JSON: {json.Replace("\r", "\\r").Replace("\n", "\\n")}");
            AssertDefaults(s, $"broken({json.Length})");
        }
    }

    private static void SaveRecoversBrokenFile()
    {
        ResetDir();
        File.WriteAllText(SettingsFile, "{ definitely not json");
        var s = Settings.Load(out string? w1);
        Assert(w1 != null, "битый файл должен дать предупреждение");
        s.Amount = 33;
        s.Mode = 1;
        s.Keys["Mute"] = "Ctrl+Alt+M";
        s.Save();
        Assert(!File.Exists(SettingsFile + ".tmp"), "tmp не должен остаться");

        var l = Settings.Load(out string? w2);
        Eq<string?>(null, w2, "после перезаписи предупреждений быть не должно");
        Eq(33, l.Amount, "recovered.Amount");
        Eq(1, l.Mode, "recovered.Mode");
        Eq(true, l.Enabled, "recovered.Enabled");
        AssertKeys(l.Keys, "recovered", ("Mute", "Ctrl+Alt+M"));
    }

    private static void SaveCreatesDirectory()
    {
        ResetDir();
        Directory.Delete(testDir, true);
        Assert(!Directory.Exists(testDir), "temp-папка должна быть удалена перед проверкой");
        var s = Settings.Load(out string? w1);
        Eq<string?>(null, w1, "warning когда файла и папки нет");
        AssertDefaults(s, "missing dir");
        s.Amount = 7;
        s.Save();

        Assert(Directory.Exists(testDir), "Save должен создать папку");
        Assert(File.Exists(SettingsFile), "Save должен создать settings.json");
        Assert(!File.Exists(SettingsFile + ".tmp"), "tmp не должен остаться");
        var l = Settings.Load(out string? w2);
        Eq<string?>(null, w2, "warning после сохранения");
        Eq(7, l.Amount, "Amount");
    }

    private static void TestCopyMatchesAppSource()
    {
        var root = FindRepoRoot();
        var appPath = Path.Combine(root, "Settings.cs");
        var copyPath = Path.Combine(root, "tests", "Settings", "Settings.TestCopy.cs");
        var appText = File.ReadAllText(appPath);
        var copyText = File.ReadAllText(copyPath);

        Assert(appText.Contains("SpecialFolder.LocalApplicationData", StringComparison.Ordinal), "ожидалось, что Settings.cs использует LocalApplicationData");
        Assert(copyText.Contains("HUSH_SETTINGS_TEST_DIR", StringComparison.Ordinal), "копия должна читать HUSH_SETTINGS_TEST_DIR");
        Assert(!copyText.Contains("LocalApplicationData", StringComparison.Ordinal), "копия не должна ссылаться на настоящий LocalApplicationData");
        Assert(copyText.Contains("refusing to touch real user data", StringComparison.Ordinal), "копия должна отказываться работать без HUSH_SETTINGS_TEST_DIR");

        var expected = NormalizeSettingsSource(appText);
        var actual = NormalizeSettingsSource(copyText);
        Assert(expected == actual, "Settings.TestCopy.cs разошлась с Settings.cs: обновите тестовую копию, оставив Folder перенаправленной в HUSH_SETTINGS_TEST_DIR");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Hush.csproj")) && File.Exists(Path.Combine(dir.FullName, "Settings.cs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Не найден корень репозитория (Hush.csproj + Settings.cs)");
    }

    private static string NormalizeSettingsSource(string text)
    {
        text = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n')
            .Where(line =>
            {
                var trimmed = line.Trim();
                return !trimmed.StartsWith("// TEST COPY", StringComparison.Ordinal)
                    && !trimmed.Contains("public static readonly string Folder =", StringComparison.Ordinal);
            })
            .Select(line => line.TrimEnd());
        return string.Join("\n", lines).Trim();
    }
}
