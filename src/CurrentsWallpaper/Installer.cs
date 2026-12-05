using Microsoft.Win32;

namespace CurrentsWallpaper;

/// <summary>Per-user install: copy to %LOCALAPPDATA%\Programs, start with Windows (HKCU Run key). No admin rights.</summary>
internal static class Installer
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CurrentsWallpaper";

    public static string InstallFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CurrentsWallpaper");

    public static bool IsAutostartEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void EnableAutostart(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, $"\"{exePath}\"");
    }

    public static void DisableAutostart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>
    /// Copies this executable (a self-contained single-file publish) and the user's cover to their per-user
    /// locations, enables autostart and launches the installed copy.
    /// </summary>
    public static void Install()
    {
        StopRunningCopies();
        Directory.CreateDirectory(InstallFolder);
        string target = Path.Combine(InstallFolder, "CurrentsWallpaper.exe");
        File.Copy(Environment.ProcessPath!, target, overwrite: true);

        string? cover = CoverImage.FindCoverPath(null) ?? CoverDownloader.TryDownload();
        Directory.CreateDirectory(Settings.Folder);
        if (cover != null && !Path.GetDirectoryName(Path.GetFullPath(cover))!.Equals(Settings.Folder, StringComparison.OrdinalIgnoreCase))
            File.Copy(cover, Path.Combine(Settings.Folder, "cover" + Path.GetExtension(cover).ToLowerInvariant()), overwrite: true);
        Settings.Load(); // writes default settings.json

        EnableAutostart(target);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
    }

    public static void Uninstall()
    {
        DisableAutostart();
        StopRunningCopies();
        try { Directory.Delete(InstallFolder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void StopRunningCopies()
    {
        int self = Environment.ProcessId;
        foreach (var p in System.Diagnostics.Process.GetProcessesByName("CurrentsWallpaper"))
        {
            if (p.Id == self) continue;
            try { p.Kill(); p.WaitForExit(3000); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
