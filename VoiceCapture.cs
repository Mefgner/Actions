using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

internal sealed record VoiceCaptureReport(
    byte[]? RawWav,
    byte[]? ProcessedWav,
    double NoiseFloorRms,
    double TriggerThresholdRms,
    double PeakRms,
    short PeakSample,
    double AppliedGain,
    bool SpeechDetected,
    int TotalFrames,
    int SpeechFrames,
    string? Error = null,
    CaptureStop Stop = CaptureStop.None);

/// <summary>Why speech detection ended a capture. None means it was still listening when the audio ended.</summary>
internal enum CaptureStop { None, Silence, TooLong, NoSpeech }

/// <summary>Lets the user decide when a live capture ends. One instance serves one capture.</summary>
internal sealed class CaptureControl(bool manual)
{
    volatile bool manual = manual;
    volatile bool finishing;

    /// <summary>Speech detection no longer ends the capture. Audio recorded so far is kept.</summary>
    public bool Manual => manual;
    public bool Finishing => finishing;
    public void TakeOver() => manual = true;

    /// <summary>Ends the capture and keeps the audio, unlike cancellation.</summary>
    public void Finish()
    {
        manual = true;
        finishing = true;
    }
}

/// <summary>
/// Captures 16 kHz 16-bit mono PCM audio via native Windows WinMM (zero external dependencies)
/// with adaptive low-floor VAD, generous pre-roll, and automatic peak normalization for Whisper.
/// </summary>
internal static class VoiceCapture
{
    const int SampleRate = 16000;
    const int Channels = 1;
    const int BitsPerSample = 16;
    const int FrameMs = 64;
    const int FrameBytes = SampleRate * (BitsPerSample / 8) * FrameMs / 1000; // 2048 bytes
    const int BufferCount = 4;

    const int PreRollFrames = 8;           // ~512 ms before trigger so first syllables are never clipped
    const int CalibrationFrames = 3;       // ~192 ms initial ambient noise estimate
    const int MinSpeechFrames = 2;         // ~128 ms speech to trigger quickly on short words
    const int TrailingSilenceFrames = 12;  // ~768 ms silence after speech to auto-stop cleanly
    const int MaxWaitFrames = 95;          // ~6.1 s wait if user stays silent
    const int MaxSpeechFrames = 125;       // ~8.0 s max utterance length

    const int FinishTailFrames = 4;        // ~256 ms kept after a manual stop so the last sound is not cut
    const int MaxManualBytes = SampleRate * 2 * 30; // Stop a forgotten manual recording after 30 s

    const double MinNoiseFloor = 30.0;
    const double MaxNoiseFloor = 1200.0;
    const double MinTriggerRms = 160.0;
    const double MinKeepRms = 110.0;
    const double TargetPeak = 23000.0;     // ~ -3 dBFS for crisp Whisper input
    const double MaxAutoGain = 14.0;       // Never amplify pure silence into harsh static

    const uint CallbackFunction = 0x00030000;
    const uint WimData = 0x3C0;

    public static string[] ListInputDevices()
    {
        uint count = waveInGetNumDevs();
        var list = new List<string>((int)count);
        int size = Marshal.SizeOf<WaveInCapsW>();
        for (uint i = 0; i < count; i++)
        {
            if (waveInGetDevCapsW((nint)i, out var caps, size) == 0)
                list.Add($"[{i}] {caps.ProductName} ({caps.Channels} ch)");
        }
        return list.ToArray();
    }

    /// <summary>
    /// Records one spoken command and returns a normalized 16 kHz mono WAV byte array,
    /// or null if cancelled or only silence was heard. The control can replace automatic stopping at any time.
    /// </summary>
    public static async Task<byte[]?> RecordUtteranceAsync(CancellationToken token, CaptureControl control, Action<double>? onLevel = null)
    {
        var report = await Task.Run(() => RecordSync(token, true, onLevel, control: control), CancellationToken.None)
            .ConfigureAwait(false);
        if (!control.Manual) return report.ProcessedWav;
        return token.IsCancellationRequested || report.RawWav == null ? null : FinishManual(report.RawWav);
    }

    /// <summary>Normalizes a manual recording without its quiet edges. Pauses inside stay. Returns null for silence.</summary>
    internal static byte[]? FinishManual(byte[] rawWav)
    {
        var frames = ReadPcm(rawWav).Chunk(FrameBytes).ToArray();
        int first = Array.FindIndex(frames, frame => ComputeRms(frame) >= MinKeepRms);
        if (first < 0) return null;
        int last = Array.FindLastIndex(frames, frame => ComputeRms(frame) >= MinKeepRms);
        first = Math.Max(0, first - PreRollFrames);
        last = Math.Min(frames.Length - 1, last + PreRollFrames);
        return BuildWav(NormalizePcm(frames[first..(last + 1)].SelectMany(frame => frame).ToArray()).Pcm);
    }

    /// <summary>
    /// Detailed capture used by --check-voice diagnostics (optionally retains the entire raw recording).
    /// </summary>
    public static Task<VoiceCaptureReport> RecordDetailedAsync(
        CancellationToken token,
        bool recordRawAll = true,
        Action<double>? onLevel = null) =>
        Task.Run(() => RecordSync(token, recordRawAll, onLevel), CancellationToken.None);

    /// <summary>
    /// Streams normalized 0..1 microphone RMS levels until cancelled (used by SettingsWindow Test Mic).
    /// </summary>
    public static Task MonitorLevelAsync(int deviceId, Action<double> onLevel, CancellationToken token) =>
        Task.Run(() => MonitorSync(deviceId, onLevel, token), CancellationToken.None);

    static void MonitorSync(int deviceId, Action<double> onLevel, CancellationToken token)
    {
        var format = new WaveFormatEx
        {
            FormatTag = 1,
            Channels = Channels,
            SamplesPerSec = SampleRate,
            AvgBytesPerSec = SampleRate * Channels * (BitsPerSample / 8),
            BlockAlign = Channels * (BitsPerSample / 8),
            BitsPerSample = BitsPerSample,
            ExtraSize = 0
        };

        var done = new ManualResetEventSlim(false);
        bool stopping = false;
        nint hWaveIn = 0;
        var headers = new GCHandle[BufferCount];
        var buffers = new GCHandle[BufferCount];

        WaveInProc callback = (nint handle, uint msg, nint instance, nint param1, nint param2) =>
        {
            if (msg != WimData || stopping) return;
            var hdr = Marshal.PtrToStructure<WaveHdr>(param1);
            int recorded = (int)hdr.BytesRecorded;
            if (recorded > 0)
            {
                var frame = new byte[recorded];
                Marshal.Copy(hdr.Data, frame, 0, recorded);
                onLevel(NormalizeDisplayLevel(ComputeRms(frame)));
            }
            if (!stopping && !token.IsCancellationRequested)
                waveInAddBuffer(handle, param1, Marshal.SizeOf<WaveHdr>());
        };

        var callbackPin = GCHandle.Alloc(callback);
        try
        {
            uint res = waveInOpen(out hWaveIn, deviceId, ref format, callback, 0, CallbackFunction);
            if (res != 0 && deviceId != -1)
                res = waveInOpen(out hWaveIn, -1, ref format, callback, 0, CallbackFunction);
            if (res != 0) return;

            int hdrSize = Marshal.SizeOf<WaveHdr>();
            for (int i = 0; i < BufferCount; i++)
            {
                var buf = new byte[FrameBytes];
                buffers[i] = GCHandle.Alloc(buf, GCHandleType.Pinned);
                var hdr = new WaveHdr { Data = buffers[i].AddrOfPinnedObject(), BufferLength = (uint)FrameBytes };
                headers[i] = GCHandle.Alloc(hdr, GCHandleType.Pinned);
                nint hdrPtr = headers[i].AddrOfPinnedObject();
                if (waveInPrepareHeader(hWaveIn, hdrPtr, hdrSize) != 0 || waveInAddBuffer(hWaveIn, hdrPtr, hdrSize) != 0)
                    return;
            }
            if (waveInStart(hWaveIn) != 0) return;

            using var reg = token.Register(() => { stopping = true; done.Set(); });
            done.Wait();
        }
        finally
        {
            stopping = true;
            if (hWaveIn != 0)
            {
                waveInStop(hWaveIn);
                waveInReset(hWaveIn);
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                for (int i = 0; i < BufferCount; i++)
                    if (headers[i].IsAllocated) waveInUnprepareHeader(hWaveIn, headers[i].AddrOfPinnedObject(), hdrSize);
                waveInClose(hWaveIn);
            }
            for (int i = 0; i < BufferCount; i++)
            {
                if (headers[i].IsAllocated) headers[i].Free();
                if (buffers[i].IsAllocated) buffers[i].Free();
            }
            callbackPin.Free();
            done.Dispose();
        }
    }

    static double NormalizeDisplayLevel(double rms) =>
        Math.Clamp(Math.Log10(1.0 + rms / 140.0) / 1.5, 0.0, 1.0);

    static VoiceCaptureReport RecordSync(CancellationToken token, bool recordRawAll, Action<double>? onLevel,
        bool untilCancelled = false, CaptureControl? control = null)
    {
        var format = new WaveFormatEx
        {
            FormatTag = 1, // PCM
            Channels = Channels,
            SamplesPerSec = SampleRate,
            AvgBytesPerSec = SampleRate * Channels * (BitsPerSample / 8),
            BlockAlign = Channels * (BitsPerSample / 8),
            BitsPerSample = BitsPerSample,
            ExtraSize = 0
        };

        var done = new ManualResetEventSlim(false);
        var rawAll = recordRawAll ? new MemoryStream(SampleRate * 2 * 6) : null;
        var detector = new UtteranceDetector();
        bool stopping = false;
        int tailFrames = 0;
        string? openError = null;

        nint hWaveIn = 0;
        var headers = new GCHandle[BufferCount];
        var buffers = new GCHandle[BufferCount];

        WaveInProc callback = (nint handle, uint msg, nint instance, nint param1, nint param2) =>
        {
            if (msg != WimData || stopping) return;
            var hdr = Marshal.PtrToStructure<WaveHdr>(param1);
            int recorded = (int)hdr.BytesRecorded;
            if (recorded > 0)
            {
                var frame = new byte[recorded];
                Marshal.Copy(hdr.Data, frame, 0, recorded);
                rawAll?.Write(frame, 0, frame.Length);

                double rms = ComputeRms(frame);
                onLevel?.Invoke(NormalizeDisplayLevel(rms));
                bool ended = untilCancelled || control?.Manual == true
                    ? rawAll!.Length >= MaxManualBytes || control?.Finishing == true && ++tailFrames >= FinishTailFrames
                    : detector.Push(frame, rms);
                if (ended)
                {
                    stopping = true;
                    done.Set();
                    return;
                }
            }

            if (!stopping && !token.IsCancellationRequested)
                waveInAddBuffer(handle, param1, Marshal.SizeOf<WaveHdr>());
        };

        var callbackPin = GCHandle.Alloc(callback);
        try
        {
            int deviceId = Localization.LoadMicDeviceIndex();
            uint openRes = waveInOpen(out hWaveIn, deviceId, ref format, callback, 0, CallbackFunction);
            if (openRes != 0 && deviceId != -1)
                openRes = waveInOpen(out hWaveIn, -1, ref format, callback, 0, CallbackFunction);
            if (openRes != 0)
            {
                openError = $"waveInOpen failed with WinMM error code {openRes}";
            }
            else
            {
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                bool prepared = true;
                for (int i = 0; i < BufferCount; i++)
                {
                    var buf = new byte[FrameBytes];
                    buffers[i] = GCHandle.Alloc(buf, GCHandleType.Pinned);
                    var hdr = new WaveHdr
                    {
                        Data = buffers[i].AddrOfPinnedObject(),
                        BufferLength = (uint)FrameBytes
                    };
                    headers[i] = GCHandle.Alloc(hdr, GCHandleType.Pinned);
                    nint hdrPtr = headers[i].AddrOfPinnedObject();
                    if (waveInPrepareHeader(hWaveIn, hdrPtr, hdrSize) != 0 ||
                        waveInAddBuffer(hWaveIn, hdrPtr, hdrSize) != 0)
                    {
                        openError = "Failed to prepare WinMM audio buffers.";
                        prepared = false;
                        break;
                    }
                }

                if (prepared)
                {
                    if (waveInStart(hWaveIn) != 0)
                    {
                        openError = "waveInStart failed.";
                    }
                    else
                    {
                        using var reg = token.Register(() =>
                        {
                            stopping = true;
                            done.Set();
                        });
                        done.Wait();
                    }
                }
            }
        }
        finally
        {
            stopping = true;
            if (hWaveIn != 0)
            {
                waveInStop(hWaveIn);
                waveInReset(hWaveIn);
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                for (int i = 0; i < BufferCount; i++)
                {
                    if (headers[i].IsAllocated)
                        waveInUnprepareHeader(hWaveIn, headers[i].AddrOfPinnedObject(), hdrSize);
                }
                waveInClose(hWaveIn);
            }
            for (int i = 0; i < BufferCount; i++)
            {
                if (headers[i].IsAllocated) headers[i].Free();
                if (buffers[i].IsAllocated) buffers[i].Free();
            }
            callbackPin.Free();
            done.Dispose();
        }

        byte[]? rawWav = rawAll is { Length: > 0 } ? BuildWav(rawAll.ToArray()) : null;

        return detector.Report(rawWav, openError, token.IsCancellationRequested);
    }

    /// <summary>Records everything the microphone delivers until cancelled, without speech detection.</summary>
    public static async Task<(byte[]? Wav, string? Error)> RecordRawAsync(CancellationToken token, Action<double>? onLevel = null)
    {
        var report = await Task.Run(() => RecordSync(token, true, onLevel, untilCancelled: true), CancellationToken.None)
            .ConfigureAwait(false);
        return (report.RawWav, report.Error);
    }

    /// <summary>Replays a raw recording through the live speech detector, frame by frame.</summary>
    public static VoiceCaptureReport Replay(byte[] rawWav)
    {
        var pcm = ReadPcm(rawWav);
        var detector = new UtteranceDetector();
        for (int offset = 0; offset < pcm.Length; offset += FrameBytes)
        {
            var frame = pcm[offset..Math.Min(offset + FrameBytes, pcm.Length)];
            if (detector.Push(frame, ComputeRms(frame))) break;
        }
        return detector.Report(rawWav, null, cancelled: false);
    }

    /// <summary>Peak-normalizes a whole raw recording the way a live capture is normalized.</summary>
    public static byte[] NormalizeWav(byte[] rawWav) => BuildWav(NormalizePcm(ReadPcm(rawWav)).Pcm);

    /// <summary>RMS of each capture frame, for reporting recording quality.</summary>
    public static double[] FrameLevels(byte[] rawWav) =>
        ReadPcm(rawWav).Chunk(FrameBytes).Where(frame => frame.Length == FrameBytes).Select(ComputeRms).ToArray();

    /// <summary>Extracts the samples of a 16 kHz mono PCM16 WAV file.</summary>
    internal static byte[] ReadPcm(byte[] wav)
    {
        if (wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF")
            throw new InvalidDataException("Expected a WAV file.");
        bool supported = false;
        for (int offset = 12; offset <= wav.Length - 8;)
        {
            var id = Encoding.ASCII.GetString(wav, offset, 4);
            int size = BitConverter.ToInt32(wav, offset + 4);
            offset += 8;
            if (size < 0 || size > wav.Length - offset) break;
            if (id == "fmt " && size >= 16)
                supported = BitConverter.ToInt16(wav, offset) == 1 && BitConverter.ToInt16(wav, offset + 2) == Channels
                    && BitConverter.ToInt32(wav, offset + 4) == SampleRate && BitConverter.ToInt16(wav, offset + 14) == BitsPerSample;
            else if (id == "data" && supported)
                return wav[offset..(offset + (size & ~1))];
            offset += size + (size & 1);
        }
        throw new InvalidDataException("Expected 16 kHz mono PCM16 audio.");
    }

    /// <summary>Decides where an utterance starts and ends. Live capture and replays share it.</summary>
    sealed class UtteranceDetector
    {
        readonly MemoryStream captured = new(SampleRate * 2 * 4);
        readonly Queue<byte[]> preRoll = new(PreRollFrames + 1);
        double noiseFloor = 80.0;
        double triggerThreshold = MinTriggerRms;
        double peakRms;
        int frameCount;
        bool speechStarted;
        int speechFrames;
        int silenceFrames;
        int speechActiveFrames;
        CaptureStop stop;

        /// <summary>Adds one frame. Returns true when the capture should stop.</summary>
        public bool Push(byte[] frame, double rms)
        {
            if (rms > peakRms) peakRms = rms;
            frameCount++;

            if (speechStarted)
            {
                captured.Write(frame);
                speechActiveFrames++;
                double keepThreshold = Math.Max(noiseFloor * 1.7, MinKeepRms);
                silenceFrames = rms < keepThreshold ? silenceFrames + 1 : 0;
                stop = silenceFrames >= TrailingSilenceFrames ? CaptureStop.Silence
                    : speechActiveFrames >= MaxSpeechFrames ? CaptureStop.TooLong : CaptureStop.None;
                return stop != CaptureStop.None;
            }

            if (frameCount <= CalibrationFrames)
            {
                double avg = frameCount == 1 ? rms : (noiseFloor * (frameCount - 1) + rms) / frameCount;
                noiseFloor = Math.Clamp(avg, MinNoiseFloor, MaxNoiseFloor);
                triggerThreshold = Math.Max(noiseFloor * 2.5, MinTriggerRms);
            }
            else
            {
                triggerThreshold = Math.Max(noiseFloor * 2.5, MinTriggerRms);
                if (rms >= triggerThreshold)
                {
                    speechStarted = ++speechFrames >= MinSpeechFrames;
                }
                else
                {
                    speechFrames = 0;
                    noiseFloor = Math.Clamp(noiseFloor * 0.90 + rms * 0.10, MinNoiseFloor, MaxNoiseFloor);
                }
            }

            if (speechStarted)
            {
                foreach (var previous in preRoll) captured.Write(previous);
                preRoll.Clear();
                captured.Write(frame);
                speechActiveFrames++;
                return false;
            }
            preRoll.Enqueue(frame);
            while (preRoll.Count > PreRollFrames) preRoll.Dequeue();
            if (frameCount >= MaxWaitFrames) stop = CaptureStop.NoSpeech;
            return stop != CaptureStop.None;
        }

        public VoiceCaptureReport Report(byte[]? rawWav, string? error, bool cancelled)
        {
            byte[]? processed = null;
            short peakSample = 0;
            double gain = 1.0;
            if (error == null && !cancelled && speechStarted && captured.Length >= FrameBytes * MinSpeechFrames)
            {
                (var pcm, peakSample, gain) = NormalizePcm(captured.ToArray());
                processed = BuildWav(pcm);
            }
            return new VoiceCaptureReport(rawWav, processed, noiseFloor, triggerThreshold, peakRms, peakSample,
                gain, speechStarted, frameCount, speechActiveFrames, error, stop);
        }
    }

    internal static (byte[] Pcm, short PeakSample, double Gain) NormalizePcm(byte[] pcm16)
    {
        int peak = 0;
        for (int i = 0; i < pcm16.Length - 1; i += 2)
        {
            short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            int abs = s == short.MinValue ? 32768 : Math.Abs(s);
            if (abs > peak) peak = abs;
        }
        if (peak < 180 || peak >= TargetPeak)
            return (pcm16, (short)Math.Min(peak, short.MaxValue), 1.0);

        double gain = Math.Min(TargetPeak / peak, MaxAutoGain);
        var outBuf = new byte[pcm16.Length];
        for (int i = 0; i < pcm16.Length - 1; i += 2)
        {
            short s = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            int scaled = (int)Math.Clamp(Math.Round(s * gain), short.MinValue, short.MaxValue);
            outBuf[i] = (byte)(scaled & 0xFF);
            outBuf[i + 1] = (byte)((scaled >> 8) & 0xFF);
        }
        return (outBuf, (short)Math.Min(peak, short.MaxValue), gain);
    }

    internal static byte[] BuildWav(byte[] pcmData)
    {
        using var ms = new MemoryStream(44 + pcmData.Length);
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + pcmData.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * Channels * (BitsPerSample / 8));
        bw.Write((short)(Channels * (BitsPerSample / 8)));
        bw.Write((short)BitsPerSample);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(pcmData.Length);
        bw.Write(pcmData);
        return ms.ToArray();
    }

    static double ComputeRms(byte[] pcm16)
    {
        int samples = pcm16.Length / 2;
        if (samples == 0) return 0;
        double sum = 0;
        for (int i = 0; i < pcm16.Length - 1; i += 2)
        {
            short sample = (short)(pcm16[i] | (pcm16[i + 1] << 8));
            sum += (double)sample * sample;
        }
        return Math.Sqrt(sum / samples);
    }

    delegate void WaveInProc(nint hwi, uint uMsg, nint dwInstance, nint dwParam1, nint dwParam2);

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WaveInCapsW
    {
        public ushort ManufacturerId;
        public ushort ProductId;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ProductName;
        public uint Formats;
        public ushort Channels;
        public ushort Reserved1;
    }

    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint waveInGetDevCapsW(nint deviceId, out WaveInCapsW caps, int size);
    [DllImport("winmm.dll")] static extern uint waveInOpen(out nint hWaveIn, int deviceId, ref WaveFormatEx format, WaveInProc callback, nint instance, uint flags);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInStart(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInStop(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInReset(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInClose(nint hWaveIn);
}
