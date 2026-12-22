using System.Diagnostics;
using Microsoft.Win32;

namespace VoiceTyper;

// The setup exe is this same app under another name. It installs a copy of itself for the current user,
// so it needs no admin rights and the installed copy can update itself.
static class Installer
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VoiceTyper";

    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "VoiceTyper");
    public static readonly string Exe = Path.Combine(Folder, "VoiceTyper.exe");

    static readonly string StartMenuShortcut = Shortcut(Environment.SpecialFolder.Programs);
    static readonly string DesktopShortcut = Shortcut(Environment.SpecialFolder.DesktopDirectory);

    // Browsers may rename a download to "VoiceTyperSetup (1).exe".
    public static bool IsSetup => Path.GetFileName(Environment.ProcessPath!).StartsWith("VoiceTyperSetup", StringComparison.OrdinalIgnoreCase);
    public static bool Installed => File.Exists(Exe);

    static string Shortcut(Environment.SpecialFolder folder) => Path.Combine(Environment.GetFolderPath(folder), "Voice Typer.lnk");

    public static void Install(bool desktopShortcut, bool startWithWindows)
    {
        CloseRunning(_ => true);
        Directory.CreateDirectory(Folder);
        var fresh = Exe + ".new";
        using (var source = File.OpenRead(Environment.ProcessPath!))
        using (var target = File.Create(fresh)) source.CopyTo(target);
        Retry(() => File.Move(fresh, Exe, true));

        CreateShortcut(StartMenuShortcut);
        if (desktopShortcut) CreateShortcut(DesktopShortcut);
        else File.Delete(DesktopShortcut);
        Controller.SetStartsWithWindows(startWithWindows, Exe);

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Voice Typer");
        key.SetValue("DisplayVersion", Updater.Current.ToString());
        key.SetValue("Publisher", "CookiesCyan");
        key.SetValue("DisplayIcon", Exe);
        key.SetValue("InstallLocation", Folder);
        key.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{Exe}\" --uninstall --silent");
        key.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    // Keeps the version shown in Windows settings right after the app updated itself.
    public static void RefreshVersion()
    {
        if (!string.Equals(Environment.ProcessPath, Exe, StringComparison.OrdinalIgnoreCase)) return;
        using var key = Registry.CurrentUser.OpenSubKey(UninstallKey, true);
        key?.SetValue("DisplayVersion", Updater.Current.ToString());
    }

    // Removes everything except the exe that is running this. DeleteExe does that last.
    public static void Uninstall(bool deleteData)
    {
        CloseRunning(path => string.Equals(path, Exe, StringComparison.OrdinalIgnoreCase));
        File.Delete(StartMenuShortcut);
        File.Delete(DesktopShortcut);
        if (Controller.StartupCommand?.Contains(Exe, StringComparison.OrdinalIgnoreCase) == true) Controller.SetStartsWithWindows(false, Exe);
        if (deleteData && Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, true);
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
    }

    // The caller has to exit right after this, because an exe can only be deleted once it stopped running.
    public static void DeleteExe()
    {
        Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c \"for /l %i in (1,1,20) do @if exist \"{Exe}\" (del /q \"{Exe}\" \"{Exe}.old\" \"{Exe}.new\" & ping -n 2 127.0.0.1 >nul) & rd \"{Folder}\"\"",
            WorkingDirectory = Path.GetTempPath(),
            CreateNoWindow = true,
        });
    }

    static void CloseRunning(Func<string?, bool> match)
    {
        foreach (var process in Process.GetProcessesByName("VoiceTyper"))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId || !match(PathOf(process))) continue;
                if (EventWaitHandle.TryOpenExisting(Program.ExitEvent, out var exit))
                {
                    using (exit) exit.Set();
                    if (process.WaitForExit(4000)) continue;
                }
                process.Kill(); // versions before 1.2 can't be asked to close
                process.WaitForExit(4000);
            }
        }
    }

    static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
    }

    // Antivirus often holds a new exe for a moment.
    static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(300); }
        }
    }

    static void CreateShortcut(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var shortcut = shell.CreateShortcut(path);
        shortcut.TargetPath = Exe;
        shortcut.WorkingDirectory = Folder;
        shortcut.Description = "Type with your voice in any app";
        shortcut.Save();
    }
}
