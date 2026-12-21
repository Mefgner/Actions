using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

/// <summary>
/// Records the microphone through WASAPI raw mode, which bypasses Windows audio effects such as noise suppression.
/// Processing inside the driver or the microphone can remain. Used by the voice recorder only.
/// </summary>
internal static class RawVoiceCapture
{
    const int SampleRate = 16000;
    const int MaxBytes = SampleRate * 2 * 30;

    /// <summary>Reports whether the selected microphone says it supports raw mode.</summary>
    public static bool IsSupported()
    {
        object? device = null, store = null;
        try
        {
            device = OpenDevice();
            ((IMMDevice)device).OpenPropertyStore(0, out var properties);
            store = properties;
            var key = new PropertyKey { Id = new("8943B373-388C-4395-B557-BC6DBAFFAFDB"), Index = 2 };
            properties.GetValue(in key, out var value);
            return value.Type == 11 && value.Bool != 0;
        }
        catch (COMException) { return false; }
        finally { Release(store); Release(device); }
    }

    /// <summary>Records until cancelled and returns a 16 kHz mono WAV.</summary>
    public static Task<(byte[]? Wav, string? Error)> RecordAsync(CancellationToken token) => Task.Run(() =>
    {
        try { return (Record(token), (string?)null); }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return ((byte[]?)null, $"Raw capture failed: {ex.Message}");
        }
    }, CancellationToken.None);

    static byte[] Record(CancellationToken token)
    {
        object? device = null, client = null, capture = null;
        var format = new WaveFormat
        {
            Tag = 1, Channels = 1, SampleRate = SampleRate, BytesPerSecond = SampleRate * 2, BlockAlign = 2, Bits = 16
        };
        using var pcm = new MemoryStream();
        try
        {
            device = OpenDevice();
            ((IMMDevice)device).Activate(typeof(IAudioClient2).GUID, 23, 0, out client);
            var audio = (IAudioClient2)client;
            var properties = new ClientProperties { Size = (uint)Marshal.SizeOf<ClientProperties>(), Options = 1 }; // Raw
            audio.SetClientProperties(in properties);
            // Shared mode with automatic conversion to the speech format and a one second buffer.
            audio.Initialize(0, 0x80000000 | 0x08000000, 10_000_000, 0, in format, 0);
            audio.GetService(typeof(IAudioCaptureClient).GUID, out capture);
            var source = (IAudioCaptureClient)capture;
            audio.Start();
            try
            {
                while (!token.IsCancellationRequested && pcm.Length < MaxBytes)
                {
                    token.WaitHandle.WaitOne(20);
                    Drain(source, pcm);
                }
            }
            finally { audio.Stop(); }
            return VoiceCapture.BuildWav(pcm.ToArray());
        }
        finally { Release(capture); Release(client); Release(device); }
    }

    static void Drain(IAudioCaptureClient source, MemoryStream pcm)
    {
        for (source.GetNextPacketSize(out uint frames); frames > 0; source.GetNextPacketSize(out frames))
        {
            source.GetBuffer(out nint data, out uint count, out uint flags, out _, out _);
            var bytes = new byte[count * 2];
            if ((flags & 2) == 0) Marshal.Copy(data, bytes, 0, bytes.Length); // 2 marks silence
            source.ReleaseBuffer(count);
            pcm.Write(bytes);
        }
    }

    // Records the same microphone as the WinMM path.
    static IMMDevice OpenDevice()
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            int index = Localization.LoadMicDeviceIndex();
            IMMDevice chosen;
            if (index >= 0 && EndpointId(index) is { } id) devices.GetDevice(id, out chosen);
            else devices.GetDefaultAudioEndpoint(1, 0, out chosen);
            return chosen;
        }
        finally { Release(devices); }
    }

    static string? EndpointId(int index)
    {
        const uint queryId = 0x811, querySize = 0x812;
        if (waveInMessage(index, querySize, out nint size, 0) != 0 || size is < 2 or > 4096) return null;
        nint buffer = Marshal.AllocHGlobal(size);
        try { return waveInMessage(index, queryId, buffer, size) == 0 ? Marshal.PtrToStringUni(buffer) : null; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static void Release(object? instance)
    {
        if (instance != null) Marshal.ReleaseComObject(instance);
    }

    [DllImport("winmm.dll")] static extern uint waveInMessage(nint device, uint message, out nint size, nint unused);
    [DllImport("winmm.dll")] static extern uint waveInMessage(nint device, uint message, nint buffer, nint size);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WaveFormat { public ushort Tag, Channels; public uint SampleRate, BytesPerSecond; public ushort BlockAlign, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct ClientProperties { public uint Size; public int Offload; public int Category; public int Options; }
    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey { public Guid Id; public uint Index; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropertyValue { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public short Bool; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    // Unused entries preserve the native vtable order.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    interface IMMDevice
    {
        void Activate(in Guid id, uint context, nint args, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        void OpenPropertyStore(uint access, out IPropertyStore properties);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    interface IPropertyStore
    {
        void GetCount();
        void GetAt();
        void GetValue(in PropertyKey key, out PropertyValue value);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("726778CD-F60A-4EDA-82DE-E47610CD78AA")]
    interface IAudioClient2
    {
        void Initialize(int shareMode, uint flags, long bufferDuration, long period, in WaveFormat format, nint session);
        void GetBufferSize();
        void GetStreamLatency();
        void GetCurrentPadding();
        void IsFormatSupported();
        void GetMixFormat();
        void GetDevicePeriod();
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle();
        void GetService(in Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        void IsOffloadCapable();
        void SetClientProperties(in ClientProperties properties);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    interface IAudioCaptureClient
    {
        void GetBuffer(out nint data, out uint frames, out uint flags, out ulong position, out ulong time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }
}
