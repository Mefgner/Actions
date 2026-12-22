using System;
using System.Linq;

namespace Actions;

/// <summary>Checks for voice recording and transcripts. Left out of the default build.</summary>
internal static partial class Checks
{
    static partial void CheckVoice()
    {
        // Voice transcript cleaning, WAV header & auto-gain normalization check
        Check(LocalWhisper.CleanTranscript("  [BLANK_AUDIO]  ") == null, "whisper ignore blank");
        Check(LocalWhisper.CleanTranscript(" (music) Volume 35. ") == "Volume 35", "whisper clean transcript");
        Check(VoiceCapture.BuildWav(new byte[3200]).Length == 3244, "wav header length");
        Check(VoiceCapture.ReadPcm(VoiceCapture.BuildWav(new byte[3200])).Length == 3200, "wav round trip");
        static byte[] Tone(double seconds, short level) => Enumerable.Range(0, (int)(seconds * 16000))
            .SelectMany(i => BitConverter.GetBytes((short)(i / 20 % 2 == 0 ? level : -level))).ToArray();
        byte[] pausedSpeech = [.. Tone(.6, 5), .. Tone(1, 4000), .. Tone(1.2, 5), .. Tone(1, 4000), .. Tone(1, 5)];
        var cut = VoiceCapture.Replay(VoiceCapture.BuildWav(pausedSpeech));
        Check(cut.SpeechDetected && cut.TotalFrames is >= 36 and <= 39, "capture stops after a long pause");
        Check(!VoiceCapture.Replay(VoiceCapture.BuildWav(Tone(7, 5))).SpeechDetected, "capture ignores silence");

        // Manual recordings keep pauses, drop quiet edges and ignore silence
        byte[] Manual(byte[] pcm) => VoiceCapture.ReadPcm(VoiceCapture.FinishManual(VoiceCapture.BuildWav(pcm))!);
        Check(Manual(pausedSpeech).Length >= 3.2 * 32000, "manual recording keeps a long pause");
        Check(Manual([.. Tone(5, 5), .. Tone(1, 4000), .. Tone(5, 5)]).Length is >= 32000 and < 3 * 32000, "manual recording drops quiet edges");
        Check(VoiceCapture.FinishManual(VoiceCapture.BuildWav(Tone(2, 5))) == null, "manual recording ignores silence");

        var quietPcm = new byte[4];
        quietPcm[0] = 0xD0; quietPcm[1] = 0x07; // +2000 sample
        var (normPcm, peakIn, gain) = VoiceCapture.NormalizePcm(quietPcm);
        short peakOut = (short)(normPcm[0] | (normPcm[1] << 8));
        Check(peakIn == 2000 && gain > 10.0 && peakOut >= 22000, "voice auto-gain normalization");
    }
}
