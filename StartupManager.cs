using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Actions;

/// <summary>
/// Manages per-user Windows Startup (HKCU\...\Run), Start Menu shortcut, and Uninstall registration.
/// Requires no administrator privileges.
/// </summary>
internal static class StartupManager
{
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Actions";
    const string AppName = "Actions";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    public static bool SetStartupEnabled(bool enabled, string? exePath = null)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key == null) return false;
            if (enabled)
            {
                var path = exePath ?? Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(path)) return false;
                key.SetValue(AppName, $"\"{path}\" --background", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    public static void RemoveUninstallRegistration()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
    }

    public static void RemoveStartMenuShortcut()
    {
        try
        {
            var shortcut = StartMenuShortcutPath;
            if (File.Exists(shortcut)) File.Delete(shortcut);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Removes Windows Startup, Start Menu shortcut, Installed Apps entry, and schedules folder cleanup.
    /// </summary>
    public static int UninstallSelf(bool quiet = false)
    {
        SetStartupEnabled(false);
        RemoveStartMenuShortcut();
        RemoveUninstallRegistration();

        var exeDir = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\');
        var defaultDir = Path.GetFullPath(DefaultInstallDir).TrimEnd('\\');

        // Only auto-delete the directory if running from an installed location (never delete a dev repo folder!).
        bool looksInstalled = exeDir.Equals(defaultDir, StringComparison.OrdinalIgnoreCase)
            || (!File.Exists(Path.Combine(exeDir, "Actions.csproj"))
                && Directory.GetParent(exeDir)?.Name.Equals("Programs", StringComparison.OrdinalIgnoreCase) == true);

        if (looksInstalled && Directory.Exists(exeDir))
        {
            try
            {
                var script = $"/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"{exeDir}\"";
                Process.Start(new ProcessStartInfo("cmd.exe", script)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                })?.Dispose();
            }
            catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { }
        }

        if (!quiet)
        {
            System.Windows.MessageBox.Show(
                Localization.Ui.UninstallDone,
                AppName,
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
        }
        return 0;
    }
}
