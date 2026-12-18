using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ActionsSetup;

internal sealed record InstallOptions(
    string InstallDir,
    bool StartWithWindows,
    bool CreateStartMenuShortcut,
    bool LaunchAfterInstall);

internal static class InstallerEngine
{
    public const string AppName = "Actions";
    public const string AppVersion = "0.1.0";
    const string QuitSignalName = @"Local\Actions.Palette.Quit.1";
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Actions";
    const string PayloadResourceName = "Actions.payload.zip";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    public static string InstalledExePath(string? dir = null) =>
        Path.Combine(dir ?? DefaultInstallDir, "Actions.exe");

    public static string StartMenuShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"{AppName}.lnk");

    public static bool IsInstalled() => File.Exists(InstalledExePath());

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch { return false; }
    }

    public static Stream OpenPayloadStream()
    {
        var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName);
        if (embedded != null) return embedded;

        var adjacent = Path.Combine(AppContext.BaseDirectory, "payload.zip");
        if (File.Exists(adjacent)) return File.OpenRead(adjacent);

        throw new FileNotFoundException("Installer payload.zip was not found. Rebuild with build-installer.ps1.");
    }

    public static void ExtractPayloadTo(string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        using var stream = OpenPayloadStream();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        archive.ExtractToDirectory(targetDir, overwriteFiles: true);
    }

    public static void Install(InstallOptions options, Action<string> report)
    {
        report("Stopping any running instance...");
        StopRunningActions(options.InstallDir);

        report("Extracting Actions files...");
        ExtractPayloadTo(options.InstallDir);

        var exePath = InstalledExePath(options.InstallDir);
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Actions.exe missing after extraction.", exePath);

        if (options.CreateStartMenuShortcut)
        {
            report("Creating Start Menu shortcut...");
            CreateShortcut(StartMenuShortcutPath, exePath, options.InstallDir, "Actions command palette");
        }
        else if (File.Exists(StartMenuShortcutPath))
        {
            File.Delete(StartMenuShortcutPath);
        }

        report("Updating Windows Startup...");
        SetStartup(options.StartWithWindows, exePath);

        report("Registering in Installed Apps...");
        RegisterUninstall(options.InstallDir, exePath);

        if (options.LaunchAfterInstall)
        {
            report("Launching Actions...");
            Process.Start(new ProcessStartInfo(exePath)
            {
                WorkingDirectory = options.InstallDir,
                UseShellExecute = true
            })?.Dispose();
        }
    }

    public static void Uninstall(string installDir, Action<string> report)
    {
        report("Stopping running Actions...");
        StopRunningActions(installDir);

        report("Removing Windows Startup entry...");
        SetStartup(false, "");

        report("Removing Start Menu shortcut...");
        if (File.Exists(StartMenuShortcutPath))
            File.Delete(StartMenuShortcutPath);

        report("Removing Installed Apps entry...");
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKeyPath, throwOnMissingSubKey: false);

        report("Deleting program files...");
        if (Directory.Exists(installDir))
            Directory.Delete(installDir, recursive: true);
    }

    static void StopRunningActions(string installDir)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(QuitSignalName, out var quit))
            {
                using (quit) quit.Set();
                Thread.Sleep(350);
            }
        }
        catch { }

        var fullDir = Path.GetFullPath(installDir).TrimEnd('\\');
        foreach (var proc in Process.GetProcessesByName("Actions"))
        {
            try
            {
                var path = proc.MainModule?.FileName;
                if (path != null && Path.GetFullPath(path).StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                {
                    if (!proc.WaitForExit(1500))
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(1500);
                    }
                }
            }
            catch { }
            finally { proc.Dispose(); }
        }
    }

    static void SetStartup(bool enabled, string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (key == null) return;
        if (enabled)
            key.SetValue(AppName, $"\"{exePath}\" --background", RegistryValueKind.String);
        else
            key.DeleteValue(AppName, throwOnMissingValue: false);
    }

    static void RegisterUninstall(string installDir, string exePath)
    {
        long totalBytes = 0;
        foreach (var file in Directory.EnumerateFiles(installDir, "*", SearchOption.AllDirectories))
        {
            try { totalBytes += new FileInfo(file).Length; } catch { }
        }

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKeyPath);
        if (key == null) return;
        key.SetValue("DisplayName", AppName, RegistryValueKind.String);
        key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
        key.SetValue("Publisher", "Playing with OSes", RegistryValueKind.String);
        key.SetValue("DisplayIcon", $"\"{exePath}\",0", RegistryValueKind.String);
        key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
        key.SetValue("UninstallString", $"\"{exePath}\" --uninstall", RegistryValueKind.String);
        key.SetValue("QuietUninstallString", $"\"{exePath}\" --uninstall --quiet", RegistryValueKind.String);
        key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void CreateShortcut(string shortcutPath, string targetPath, string workingDir, string description)
    {
        var dir = Path.GetDirectoryName(shortcutPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var link = (IShellLinkW)new ShellLink();
        try
        {
            link.SetPath(targetPath);
            link.SetWorkingDirectory(workingDir);
            link.SetDescription(description);
            link.SetIconLocation(targetPath, 0);
            ((IPersistFile)link).Save(shortcutPath, true);
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, nint data, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int maxName);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int maxPath);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int maxPath);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int maxPath, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
    interface IPersistFile
    {
        void GetClassID(out Guid classId);
        void IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string fileName, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string fileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }
}
