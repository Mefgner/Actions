using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;

namespace Actions;

/// <summary>Implements IDesktop: shell, audio, clipboard, theme and lock through Windows APIs.</summary>
internal sealed class WindowsActions : IDesktop
{
    static readonly WindowsActions Desktop = new();

    public static Action? OnOpenSettings { get; set; }

    public static void Execute(Suggestion item) => item.Spec.Run(Desktop, item);

    public void OpenAppSettings() => OnOpenSettings?.Invoke();

    public void OpenDownloads() => OpenShellTarget(DownloadsPath());

    public void OpenSystemApp(string exeName) =>
        OpenShellTarget(Path.Combine(Environment.SystemDirectory, exeName));

    public void OpenShellTarget(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    public void OpenDefaultBrowser()
    {
        try
        {
            using var choice = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            var progId = choice?.GetValue("ProgId") as string;
            if (!string.IsNullOrWhiteSpace(progId))
            {
                using var cmdKey = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
                if (cmdKey?.GetValue(null) is string cmd && !string.IsNullOrWhiteSpace(cmd))
                {
                    var exe = ExtractExecutablePath(cmd);
                    if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                    {
                        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
                        return;
                    }
                }
            }
        }
        catch { }

        // Fallback if registry lookup fails: open default browser via active search engine home.
        OpenShellTarget("https://www.google.com");
    }

    static string? ExtractExecutablePath(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.StartsWith('"'))
        {
            int end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : null;
        }
        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    public void CopyToClipboard(string text)
    {
        if (!string.IsNullOrEmpty(text))
            Clipboard.SetText(text);
    }

    public void CopyFile(string path) =>
        Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { path });

    public void RevealFile(string path)
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        Process.Start(new ProcessStartInfo(explorer, $"/select,\"{path}\"") { UseShellExecute = false })?.Dispose();
    }

    public void CleanClipboard()
    {
        if (Clipboard.ContainsText())
            Clipboard.SetText(Clipboard.GetText());
    }

    public void LockScreen() => LockWorkStation();

    public void ToggleWindowsTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: true);
        if (key == null) return;
        int current = key.GetValue("AppsUseLightTheme") is int v ? v : 1;
        int next = current == 0 ? 1 : 0;
        key.SetValue("AppsUseLightTheme", next, RegistryValueKind.DWord);
        key.SetValue("SystemUsesLightTheme", next, RegistryValueKind.DWord);
        ThemeManager.Apply();
        AnnounceTheme();
    }

    static readonly object announcing = new();
    static int themeChange;

    // Every open window repaints before it answers, which takes a second or more. The palette must not wait for that.
    static void AnnounceTheme()
    {
        int change = Interlocked.Increment(ref themeChange);
        Task.Run(() =>
        {
            lock (announcing)
            {
                if (change != Volatile.Read(ref themeChange)) return; // A later change announces the final theme
                SendMessageTimeout(new nint(0xFFFF), 0x001A, 0, "ImmersiveColorSet", 2, 1000, out _);
            }
        });
    }

    public void SetVolume(int percent) => WithEndpoint(endpoint =>
    {
        endpoint.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, Guid.Empty);
        return 0;
    });

    public void SetMute(bool mute) => WithEndpoint(endpoint =>
    {
        endpoint.SetMute(mute, Guid.Empty);
        return 0;
    });

    public static int ReadVolume() => WithEndpoint(endpoint =>
    {
        endpoint.GetMasterVolumeLevelScalar(out float value);
        return (int)Math.Round(value * 100);
    });

    internal static string DownloadsPath()
    {
        SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var path);
        try { return Marshal.PtrToStringUni(path) ?? throw new DirectoryNotFoundException(); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    static int WithEndpoint(Func<IAudioEndpointVolume, int> work)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            devices.GetDefaultAudioEndpoint(0, 1, out var device);
            try
            {
                device.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out var endpoint);
                try { return work((IAudioEndpointVolume)endpoint); }
                finally { Marshal.ReleaseComObject(endpoint); }
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(devices); }
    }

    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, string lParam, uint flags, uint timeout, out nint result);

    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    interface IMMDevice
    {
        void Activate(in Guid id, uint context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    // Unused entries preserve the native Core Audio vtable order.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        void SetMasterVolumeLevelScalar(float value, in Guid context);
        void GetMasterVolumeLevel();
        void GetMasterVolumeLevelScalar(out float value);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, in Guid context);
    }
}
