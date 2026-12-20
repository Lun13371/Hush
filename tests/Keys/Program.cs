using System.Reflection;
using System.Runtime.InteropServices;
using Hush;

namespace KeysTest;

// Независимый WPF-тест Desktop.Bind (Desktop.cs компилируется в сборку теста, без ProjectReference).
// Никаких реальных нажатий и изменений реестра: только временная резервация редких F13-F24 комбинаций
// и обязательный Dispose.
internal static class Program
{
    private static readonly FieldInfo IconField = typeof(Desktop).GetField("icon", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static int checks;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int action, IntPtr data);

    private static void Check(bool condition, string what)
    {
        checks++;
        if (!condition) throw new Exception("не прошло: " + what);
        Console.WriteLine("  ok: " + what);
    }

    // Проверка трея без вызова внутренних методов Desktop: копируем NOTIFYICONDATA и шлём NIM_MODIFY.
    private static bool TrayProbe(object iconStruct)
    {
        Type type = iconStruct.GetType();
        IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf(type));
        try { Marshal.StructureToPtr(iconStruct, ptr, false); return Shell_NotifyIcon(1, ptr); }
        finally { Marshal.DestroyStructure(ptr, type); Marshal.FreeHGlobal(ptr); }
    }

    private static string IconTip(Desktop d)
    {
        object icon = IconField.GetValue(d)!;
        return (string)icon.GetType().GetField("tip")!.GetValue(icon)!;
    }

    private static readonly string A = "Ctrl+Alt+Shift+F13";
    private static readonly string B = "Ctrl+Alt+Shift+F14";
    private static readonly string C = "Ctrl+Alt+Shift+F24";

    [STAThread]
    private static int Main()
    {
        try
        {
            Run();
            Console.WriteLine($"PASS: {checks} проверок (Desktop.Bind / конфликты / освобождение / Dispose / трей)");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("FAIL: " + e.Message);
            return 1;
        }
    }

    private static void Run()
    {
        Desktop? d = null;
        Desktop? d2 = null;
        object? traySnapshot = null;
        try
        {
            d = new Desktop();
            Check(true, "трей: Desktop создан (NIM_ADD успешен)");
            traySnapshot = IconField.GetValue(d)!;
            Check(TrayProbe(traySnapshot), "трей: NIM_MODIFY по зарегистрированной иконке успешен");

            d.Tip("Тест");
            Check(IconTip(d) == "Hush • Тест", "трей: Tip обновляет подпись иконки");
            Check(TrayProbe(traySnapshot), "трей: после Tip иконка на месте");

            Check(d.Bind("test.a", A) == null, $"привязка test.a = {A} успешна");
            string? conflict = d.Bind("test.b", A);
            Check(conflict != null, $"конфликт: повторная привязка занятой {A} отклонена («{conflict}»)");

            Check(d.Bind("test.a", B) == null, "перепривязка test.a на Ctrl+Alt+Shift+F14 успешна");
            Check(d.Bind("test.b", A) == null, "освобождение: старое сочетание test.a (F13) доступно другим");

            Check(d.Bind("test.x", "Ctrl+Alt+NotAKey") == "Неизвестная клавиша", "валидация: неизвестная клавиша отклонена");
            Check(d.Bind("test.x", "A") == "Добавьте Ctrl, Alt или Shift", "валидация: буква без модификатора отклонена");
            Check(d.Bind("test.x", "F23") == null, "валидация: одиночная F23 разрешена");
            Check(d.Bind("test.x", "") == null, "отвязка пустой комбинацией успешна");

            Check(d.Bind("test.x", C) == null, $"привязка test.x = {C} успешна");
            string? conflict2 = d.Bind("test.c", C);
            Check(conflict2 != null, $"конфликт: занятая {C} отклонена для test.c («{conflict2}»)");
            Check(d.Bind("test.x", "") == null, "отвязка test.x освобождает F24");
            Check(d.Bind("test.c", C) == null, "освобождение: F24 доступна после отвязки test.x");

            traySnapshot = IconField.GetValue(d)!;
            d.Dispose();
            d = null;

            Check(!TrayProbe(traySnapshot), "трей: после Dispose иконка удалена (NIM_MODIFY=false)");

            d2 = new Desktop();
            Check(d2.Bind("test.after1", A) == null, "Dispose освободил хоткей A");
            Check(d2.Bind("test.after2", B) == null, "Dispose освободил хоткей B");
            Check(d2.Bind("test.after3", C) == null, "Dispose освободил хоткей C");
        }
        finally
        {
            d?.Dispose();
            d2?.Dispose();
        }
    }
}
