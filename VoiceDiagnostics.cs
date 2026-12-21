using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Actions;

/// <summary>
/// Diagnoses a captured or replayed utterance through the selected voice engine and search.
/// </summary>
internal static class VoiceDiagnostics
{
    public static int Run(string directory, string? wavPath = null)
    {
        Directory.CreateDirectory(directory);
        string logPath = Path.Combine(directory, "voice.txt");
        var sb = new StringBuilder();
        void Log(string line) => sb.AppendLine(line);

        try
        {
            Log("=== Actions Voice Diagnostic ===");
            using var voice = new LocalVoiceInput();
            Log($"Speech engine: {voice.Engine}");
            Log($"VoiceDir: {voice.DirectoryPath ?? "(not found)"}");
            Log($"ActiveModel: {voice.ModelLabel ?? "(none)"}");
            Log($"SpeechLanguage: {(voice.UsesParakeet ? "auto" : Localization.LoadSpeechLanguage())}");
            AppIndex.Refresh();
            if (wavPath != null) Log($"Replay: {wavPath}");
            else voice.WarmUp();
            var wav = wavPath == null ? Record(directory, Log) : File.ReadAllBytes(wavPath);
            if (wav == null)
            {
                Log("NOTE: No speech triggered above threshold. Play raw.wav to check microphone input and gain.");
                File.WriteAllText(logPath, sb.ToString());
                return 0;
            }

            var result = voice.TranscribeDetailedAsync(wav, CancellationToken.None)
                .GetAwaiter().GetResult();
            Log($"Transcription elapsed: {result.ElapsedMs} ms, error: {result.Error ?? "none"}");
            Log($"Raw JSON: {result.RawJson ?? "(null)"}");
            Log($"Cleaned transcript: {result.Text ?? "(empty)"}");

            if (!string.IsNullOrWhiteSpace(result.Text))
            {
                using var ml = new LocalModel();
                var finalHits = Suggest(result.Text, ml);
                string hitSummary = finalHits.Length == 0
                    ? "(no match)"
                    : string.Join(", ", finalHits.Select(h => $"{h.Item.Id}({h.Score:0.00}) {h.Item.Title}"));
                Log($"Matched actions: {hitSummary}");
            }

            File.WriteAllText(logPath, sb.ToString());
            return result.Error == null ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log("EXCEPTION: " + ex);
            File.WriteAllText(logPath, sb.ToString());
            return 1;
        }
    }

    /// <summary>Runs the same search stages as the palette, without its web search fallback.</summary>
    internal static SearchHit[] Suggest(string text, LocalModel model)
    {
        var lexical = Search.FindScored(text);
        if (!Search.NeedsModel(text, lexical)) return lexical;
        var predictions = model.Predict(text, CancellationToken.None).GetAwaiter().GetResult();
        return predictions.Length == 0 ? lexical : Search.Merge(lexical, predictions);
    }

    static byte[]? Record(string directory, Action<string> log)
    {
        var devices = VoiceCapture.ListInputDevices();
        log($"WinMM input devices ({devices.Length}):");
        foreach (var device in devices) log("  " + device);
        if (devices.Length == 0)
            throw new InvalidOperationException("No Windows audio input devices found.");

        var capture = VoiceCapture.RecordDetailedAsync(CancellationToken.None, recordRawAll: true)
            .GetAwaiter().GetResult();
        if (capture.RawWav != null)
            File.WriteAllBytes(Path.Combine(directory, "raw.wav"), capture.RawWav);
        if (capture.ProcessedWav != null)
            File.WriteAllBytes(Path.Combine(directory, "processed.wav"), capture.ProcessedWav);

        log($"Capture error: {capture.Error ?? "none"}");
        log($"Frames: total={capture.TotalFrames} ({capture.TotalFrames * 64} ms), speech={capture.SpeechFrames} ({capture.SpeechFrames * 64} ms)");
        log(string.Format(CultureInfo.InvariantCulture,
            "Levels: noiseFloor={0:0.0} RMS, trigger={1:0.0} RMS, peakRms={2:0.0} RMS, peakSample={3}/32767, autoGain={4:0.00}x",
            capture.NoiseFloorRms, capture.TriggerThresholdRms, capture.PeakRms, capture.PeakSample, capture.AppliedGain));
        log($"SpeechDetected: {capture.SpeechDetected}");
        log($"Saved WAVs: raw={capture.RawWav?.Length ?? 0} bytes, processed={capture.ProcessedWav?.Length ?? 0} bytes");
        return capture.ProcessedWav;
    }
}
