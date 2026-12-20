using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Hush;

// Test stub: never touches LocalAppData or Hush.log; reports go to console only.
internal static class Errors
{
    public static List<string> Reported { get; } = new();

    public static bool Audio(Exception e) => e is COMException or InvalidOperationException or UnauthorizedAccessException or Win32Exception or InvalidCastException;

    public static string Report(string message, Exception e)
    {
        Reported.Add(message + " | " + e.GetType().Name + ": " + e.Message);
        Console.WriteLine("REPORT: " + message + " | " + e.GetType().Name + ": " + e.Message);
        return message;
    }
}
