using Microsoft.Win32;

namespace PoETool;

/// Whether Windows starts PoETool, for this user only. It then starts without its window.
static class Startup
{
    public const string Quiet = "--background";
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string Command => $"\"{Environment.ProcessPath}\" {Quiet}";

    public static bool IsOn
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(Key);
            return run?.GetValue(Installation.Name) is string;
        }
    }

    public static void Set(bool on)
    {
        using var run = Registry.CurrentUser.CreateSubKey(Key);
        if (on) run.SetValue(Installation.Name, Command);
        else run.DeleteValue(Installation.Name, false);
    }

    /// The program may have been moved to another folder since.
    public static void KeepPath()
    {
        if (IsOn) Set(true);
    }
}
