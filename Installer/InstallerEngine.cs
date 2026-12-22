using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ActionsSetup;

internal enum VoiceModelChoice
{
    Base,
    Small,
    None
}

internal sealed record InstallOptions(
    string InstallDir,
    bool StartWithWindows,
    bool CreateStartMenuShortcut,
    bool LaunchAfterInstall,
    VoiceModelChoice VoiceModel,
    bool AutoListen);

/// <summary>Unpacks Actions and registers it for the current user. Runs on .NET Framework 4.8, which Windows includes.</summary>
internal static class InstallerEngine
{
    public const string AppName = "Actions";
    public const string AppVersion = "0.4.2";
    const string QuitSignalName = @"Local\Actions.Palette.Quit.1";
    const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string UninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Actions";
    const string PayloadResourceName = "Actions.payload.zip";

    // Files of the first intent model, about 64 MB. An update extracts over the old folder and would leave them.
    static readonly string[] ObsoleteFiles =
    [
        "pack_model.py", @".model\mini_runtime.onnx", @".model\vocab.tsv", @".model\manifest.json", @".model\full_attention_741.npz"
    ];

    static readonly Dictionary<VoiceModelChoice, (string Id, string FileName, string Url)> VoiceModels = new()
    {
        [VoiceModelChoice.Base] = ("base", "ggml-base-q5_1.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base-q5_1.bin"),
        [VoiceModelChoice.Small] = ("small", "ggml-small-q5_1.bin", "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin")
    };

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

    public static VoiceModelChoice DetectInstalledVoiceModel(string? installDir = null)
    {
        var voiceDir = Path.Combine(installDir ?? DefaultInstallDir, "voice");
        if (!Directory.Exists(voiceDir) || !File.Exists(Path.Combine(voiceDir, "whisper-server.exe")))
            return VoiceModelChoice.None;
        if (File.Exists(Path.Combine(voiceDir, "ggml-small-q5_1.bin"))) return VoiceModelChoice.Small;
        if (File.Exists(Path.Combine(voiceDir, "ggml-base-q5_1.bin"))) return VoiceModelChoice.Base;
        return VoiceModelChoice.Base;
    }

    public static Stream OpenPayloadStream()
    {
        var embedded = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName);
        if (embedded != null) return embedded;

        var adjacent = Path.Combine(AppContext.BaseDirectory, "payload.zip");
        if (File.Exists(adjacent)) return File.OpenRead(adjacent);

        throw new FileNotFoundException("Installer payload.zip was not found. Rebuild with build-installer.ps1.");
    }

    /// <summary>A package built without -WithVoice has no voice files, so Setup does not offer voice input.</summary>
    public static bool PayloadHasVoice()
    {
        try
        {
            using var stream = OpenPayloadStream();
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            return archive.Entries.Any(entry => entry.FullName.Replace('/', '\\').StartsWith(@"voice\", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return false; }
    }

    public static void ExtractPayloadTo(string targetDir, VoiceModelChoice voiceChoice = VoiceModelChoice.Base)
    {
        Directory.CreateDirectory(targetDir);
        using var stream = OpenPayloadStream();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

        foreach (var entry in archive.Entries)
        {
            var rel = entry.FullName.Replace('/', '\\');
            if (rel.EndsWith("\\", StringComparison.Ordinal)) continue;

            bool isVoiceEntry = rel.StartsWith(@"voice\", StringComparison.OrdinalIgnoreCase);
            if (isVoiceEntry)
            {
                if (voiceChoice == VoiceModelChoice.None)
                    continue;
                // Skip bundled base model if the user picked Small (we download Small instead).
                if (voiceChoice != VoiceModelChoice.Base &&
                    rel.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            var destPath = Path.Combine(targetDir, rel);
            var destDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
            entry.ExtractToFile(destPath, overwrite: true);
        }

        // A package built without the model keeps whatever model is already installed.
        if (File.Exists(Path.Combine(targetDir, @".model\intent\intent.onnx")))
        {
            foreach (var path in ObsoleteFiles.Select(file => Path.Combine(targetDir, file)).Where(File.Exists))
                File.Delete(path);
        }

        var voiceDir = Path.Combine(targetDir, "voice");
        if (voiceChoice == VoiceModelChoice.None && Directory.Exists(voiceDir))
        {
            Directory.Delete(voiceDir, recursive: true);
        }
    }

    public static async Task InstallAsync(InstallOptions options, Action<string> report, CancellationToken token = default)
    {
        report("Stopping any running instance...");
        await Task.Run(() => StopRunningActions(options.InstallDir), token);

        report("Extracting Actions files...");
        await Task.Run(() => ExtractPayloadTo(options.InstallDir, options.VoiceModel), token);

        var exePath = InstalledExePath(options.InstallDir);
        if (!File.Exists(exePath))
            throw new FileNotFoundException("Actions.exe missing after extraction.", exePath);

        if (options.VoiceModel != VoiceModelChoice.None)
        {
            var spec = VoiceModels[options.VoiceModel];
            var voiceDir = Path.Combine(options.InstallDir, "voice");
            Directory.CreateDirectory(voiceDir);
            var modelPath = Path.Combine(voiceDir, spec.FileName);

            // Clean up other Whisper model sizes so disk stays lean.
            foreach (var existing in Directory.GetFiles(voiceDir, "ggml-*.bin"))
            {
                if (!Path.GetFileName(existing).Equals(spec.FileName, StringComparison.OrdinalIgnoreCase))
                    File.Delete(existing);
            }

            if (!File.Exists(modelPath))
            {
                await DownloadFileAsync(spec.Url, modelPath, spec.FileName, report, token).ConfigureAwait(false);
            }

            SaveUserSettings(new Dictionary<string, string>
            {
                ["voiceModel"] = spec.Id,
                ["autoListen"] = options.AutoListen ? "true" : "false"
            });
        }
        else
        {
            SaveUserSettings(new Dictionary<string, string>
            {
                ["autoListen"] = "false"
            });
        }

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

    static async Task DownloadFileAsync(string url, string destination, string label, Action<string> report, CancellationToken token)
    {
        report($"Downloading {label}...");
        var temp = destination + ".download";
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        long? total = resp.Content.Headers.ContentLength;

        using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
        using (var dst = File.Create(temp))
        {
            var buf = new byte[65536];
            long readTotal = 0;
            long lastReported = 0;
            int read;
            while ((read = await src.ReadAsync(buf, 0, buf.Length, token).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf, 0, read, token).ConfigureAwait(false);
                readTotal += read;
                if (readTotal - lastReported >= 512 * 1024 || (total != null && readTotal == total))
                {
                    lastReported = readTotal;
                    if (total is > 0)
                    {
                        int pct = (int)(readTotal * 100 / total.Value);
                        report($"Downloading {label}... {pct}% ({readTotal / 1048576.0:0.0} / {total.Value / 1048576.0:0.0} MB)");
                    }
                    else
                    {
                        report($"Downloading {label}... {readTotal / 1048576.0:0.0} MB");
                    }
                }
            }
        }
        File.Delete(destination);
        File.Move(temp, destination);
    }

    static void SaveUserSettings(Dictionary<string, string> updates)
    {
        try
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(appData)) return;
            var path = Path.Combine(appData, AppName, "settings.json");
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var json = new JavaScriptSerializer();
            if (File.Exists(path))
            {
                try
                {
                    foreach (var saved in json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path)))
                        if (saved.Value is string text) values[saved.Key] = text;
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { }
            }
            foreach (var update in updates)
                values[update.Key] = update.Value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, json.Serialize(values));
        }
        catch { }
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
                        // The language model runs as a child process and keeps files open.
                        Process.Start(new ProcessStartInfo("taskkill.exe", $"/PID {proc.Id} /T /F")
                        {
                            UseShellExecute = false, CreateNoWindow = true
                        })?.WaitForExit(3000);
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
