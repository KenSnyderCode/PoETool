using System.Diagnostics;
using Microsoft.Win32;

namespace PoETool;

/// The download is one file. Started from anywhere, even from inside the zip, it copies itself to the player's own
/// program folder, starts from there, and appears in the Start menu and in Windows' list of installed apps.
static class Installation
{
    /// Another name, for trying an installation beside the real one.
    public static readonly string Name = "PoETool" + Environment.GetEnvironmentVariable("POETOOL_TEST");
    private const string UninstallKeys = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    public const string RemoveArgument = "--uninstall", QuietArgument = "--quiet";

    /// Where the program is, and where it keeps its settings. What came inside the file is unpacked elsewhere.
    public static readonly string Home = Path.GetDirectoryName(Environment.ProcessPath!)!;
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
    private static readonly string Exe = Path.Combine(Folder, "PoETool.exe");
    private static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");

    public static readonly Icon Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!)!;

    /// A build with all its files beside it (run.cmd) is used where it is.
    private static bool IsSingleFile => !SamePath(AppContext.BaseDirectory, Home);
    public static bool IsInstalled => SamePath(Environment.ProcessPath!, Exe);
    public static bool IsNeeded => IsSingleFile && !IsInstalled;

    /// Copies this file into place, over an older version if there is one, and starts it.
    public static void Install()
    {
        Directory.CreateDirectory(Folder);
        CloseOthers();
        // Copying the contents only: the "downloaded from the internet" mark, which the player has just
        // agreed to, would make Windows ask again at every start.
        using (var from = File.OpenRead(Environment.ProcessPath!))
        using (var to = File.Create(Exe + ".new")) from.CopyTo(to);
        File.Move(Exe + ".new", Exe, true);

        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var link = shell.CreateShortcut(Shortcut);
        link.TargetPath = Exe;
        link.WorkingDirectory = Folder;
        link.Save();
        using (var key = Registry.CurrentUser.CreateSubKey($@"{UninstallKeys}\{Name}"))
        {
            key.SetValue("DisplayName", Name);
            key.SetValue("DisplayIcon", Exe);
            key.SetValue("InstallLocation", Folder);
            key.SetValue("UninstallString", $"\"{Exe}\" {RemoveArgument}");
            key.SetValue("QuietUninstallString", $"\"{Exe}\" {RemoveArgument} {QuietArgument}");
            key.SetValue("NoModify", 1);
            key.SetValue("NoRepair", 1);
        }
        Process.Start(new ProcessStartInfo(Exe) { WorkingDirectory = Folder })?.Dispose();
    }

    /// Takes away everything Install made. The loot filters stay, as the game may be using one.
    public static void Remove()
    {
        if (!IsInstalled) return;
        CloseOthers();
        Startup.Set(false);
        File.Delete(Shortcut);
        Registry.CurrentUser.DeleteSubKeyTree($@"{UninstallKeys}\{Name}", false);
        // A running program can't delete itself, so this waits until it has ended.
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rd /s /q \"{Folder}\"")
            { CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
    }

    private static void CloseOthers()
    {
        foreach (var other in Process.GetProcessesByName("PoETool"))
            using (other)
            {
                if (other.Id == Environment.ProcessId || other.SessionId != Process.GetCurrentProcess().SessionId) continue;
                // A trial only closes its own.
                if (Name != "PoETool" && !SamePath(other.MainModule?.FileName ?? "", Exe)) continue;
                other.Kill();
                other.WaitForExit(5000);
            }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
