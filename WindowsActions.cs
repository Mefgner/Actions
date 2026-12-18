using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Actions;

internal static class WindowsActions
{
    public static void Execute(Suggestion item) => item.Spec.Run(item);

    public static void OpenDownloads() => OpenShellTarget(DownloadsPath());

    public static void OpenSystemApp(string exeName) =>
        OpenShellTarget(Path.Combine(Environment.SystemDirectory, exeName));

    public static void OpenShellTarget(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    public static void SetVolume(int percent) => WithEndpoint(endpoint =>
    {
        endpoint.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, Guid.Empty);
        return 0;
    });

    public static void SetMute(bool mute) => WithEndpoint(endpoint =>
    {
        endpoint.SetMute(mute, Guid.Empty);
        return 0;
    });

    public static int ReadVolume() => WithEndpoint(endpoint =>
    {
        endpoint.GetMasterVolumeLevelScalar(out float value);
        return (int)Math.Round(value * 100);
    });

    static string DownloadsPath()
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
