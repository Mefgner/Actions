using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

/// <summary>
/// Captures 16 kHz 16-bit mono PCM audio via native Windows WinMM (zero external dependencies)
/// with adaptive ambient noise floor + automatic speech endpoint detection.
/// </summary>
internal static class VoiceCapture
{
    const int SampleRate = 16000;
    const int Channels = 1;
    const int BitsPerSample = 16;
    const int FrameMs = 64;
    const int FrameBytes = SampleRate * (BitsPerSample / 8) * FrameMs / 1000; // 2048 bytes
    const int BufferCount = 4;

    const int PreRollFrames = 5;           // ~320 ms before speech starts
    const int CalibrationFrames = 3;       // ~192 ms initial ambient estimate
    const int MinSpeechFrames = 3;         // ~192 ms minimum speech to avoid clicks
    const int TrailingSilenceFrames = 11;  // ~704 ms silence after speech to auto-stop
    const int MaxWaitFrames = 85;          // ~5.4 s wait if user stays silent
    const int MaxSpeechFrames = 120;       // ~7.7 s max utterance length

    const uint CallbackFunction = 0x00030000;
    const uint WimData = 0x3C0;

    /// <summary>
    /// Records one spoken command and returns a 16 kHz mono WAV byte array,
    /// or null if cancelled or only silence was heard.
    /// </summary>
    public static Task<byte[]?> RecordUtteranceAsync(CancellationToken token) =>
        Task.Run(() => RecordSync(token), CancellationToken.None);

    static byte[]? RecordSync(CancellationToken token)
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
        var captured = new MemoryStream(SampleRate * 2 * 4);
        var preRoll = new Queue<byte[]>(PreRollFrames + 1);
        double noiseFloor = 380;
        int frameCount = 0;
        bool speechStarted = false;
        int speechFrames = 0;
        int silenceFrames = 0;
        int speechActiveFrames = 0;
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
                double rms = ComputeRms(frame);
                frameCount++;

                if (!speechStarted)
                {
                    if (frameCount <= CalibrationFrames)
                    {
                        noiseFloor = Math.Clamp((noiseFloor * (frameCount - 1) + rms) / frameCount, 260, 1400);
                    }
                    else
                    {
                        double threshold = Math.Max(noiseFloor * 2.4, 580);
                        if (rms >= threshold)
                        {
                            speechFrames++;
                            if (speechFrames >= MinSpeechFrames)
                            {
                                speechStarted = true;
                                silenceFrames = 0;
                                while (preRoll.Count > 0)
                                {
                                    var prev = preRoll.Dequeue();
                                    captured.Write(prev, 0, prev.Length);
                                }
                            }
                        }
                        else
                        {
                            speechFrames = 0;
                            noiseFloor = Math.Clamp(noiseFloor * 0.92 + rms * 0.08, 260, 1400);
                        }
                    }

                    if (speechStarted)
                    {
                        captured.Write(frame, 0, frame.Length);
                        speechActiveFrames++;
                    }
                    else
                    {
                        preRoll.Enqueue(frame);
                        while (preRoll.Count > PreRollFrames) preRoll.Dequeue();
                        if (frameCount >= MaxWaitFrames)
                        {
                            stopping = true;
                            done.Set();
                            return;
                        }
                    }
                }
                else
                {
                    captured.Write(frame, 0, frame.Length);
                    speechActiveFrames++;
                    double keepThreshold = Math.Max(noiseFloor * 1.85, 440);
                    if (rms < keepThreshold)
                    {
                        silenceFrames++;
                        if (silenceFrames >= TrailingSilenceFrames)
                        {
                            stopping = true;
                            done.Set();
                            return;
                        }
                    }
                    else
                    {
                        silenceFrames = 0;
                    }
                    if (speechActiveFrames >= MaxSpeechFrames)
                    {
                        stopping = true;
                        done.Set();
                        return;
                    }
                }
            }

            if (!stopping && !token.IsCancellationRequested)
                waveInAddBuffer(handle, param1, Marshal.SizeOf<WaveHdr>());
        };

        var callbackPin = GCHandle.Alloc(callback);
        try
        {
            if (waveInOpen(out hWaveIn, -1, ref format, callback, 0, CallbackFunction) != 0)
                return null;

            int hdrSize = Marshal.SizeOf<WaveHdr>();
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
                    return null;
            }

            if (waveInStart(hWaveIn) != 0)
                return null;

            using var reg = token.Register(() =>
            {
                stopping = true;
                done.Set();
            });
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

        if (token.IsCancellationRequested || !speechStarted || captured.Length < FrameBytes * MinSpeechFrames)
            return null;

        return BuildWav(captured.ToArray());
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

    [DllImport("winmm.dll")] static extern uint waveInOpen(out nint hWaveIn, int deviceId, ref WaveFormatEx format, WaveInProc callback, nint instance, uint flags);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(nint hWaveIn, nint hdr, int size);
    [DllImport("winmm.dll")] static extern uint waveInStart(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInStop(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInReset(nint hWaveIn);
    [DllImport("winmm.dll")] static extern uint waveInClose(nint hWaveIn);
}
