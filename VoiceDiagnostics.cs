using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Actions;

/// <summary>
/// Interactive diagnostic for voice input: Actions.exe --check-voice &lt;dir&gt;
/// Lists audio devices, records one spoken phrase, saves raw.wav + processed.wav for playback,
/// runs Whisper + Search/MiniLM, and writes a full report to &lt;dir&gt;\voice.txt.
/// </summary>
internal static class VoiceDiagnostics
{
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        string logPath = Path.Combine(directory, "voice.txt");
        var sb = new StringBuilder();
        void Log(string line) => sb.AppendLine(line);

        try
        {
            Log("=== Actions Voice Diagnostic ===");
            var devices = VoiceCapture.ListInputDevices();
            Log($"WinMM input devices ({devices.Length}):");
            foreach (var d in devices) Log("  " + d);
            if (devices.Length == 0)
            {
                Log("ERROR: No Windows audio input devices found.");
                File.WriteAllText(logPath, sb.ToString());
                return 1;
            }

            using var whisper = new LocalWhisper();
            Log($"VoiceDir: {whisper.VoiceDirectory ?? "(not found)"}");
            Log($"WhisperServer: {whisper.ServerExePath ?? "(not found)"}");
            Log($"ActiveModel: {whisper.ActiveModel?.Label ?? "(none)"} ({whisper.ActiveModel?.Path ?? "-"})");

            // Warm up Whisper while capturing so startup overlaps with recording.
            whisper.WarmUp();

            var capture = VoiceCapture.RecordDetailedAsync(CancellationToken.None, recordRawAll: true)
                .GetAwaiter().GetResult();

            if (capture.RawWav != null)
                File.WriteAllBytes(Path.Combine(directory, "raw.wav"), capture.RawWav);
            if (capture.ProcessedWav != null)
                File.WriteAllBytes(Path.Combine(directory, "processed.wav"), capture.ProcessedWav);

            Log($"Capture error: {capture.Error ?? "none"}");
            Log($"Frames: total={capture.TotalFrames} ({capture.TotalFrames * 64} ms), speech={capture.SpeechFrames} ({capture.SpeechFrames * 64} ms)");
            Log(string.Format(CultureInfo.InvariantCulture,
                "Levels: noiseFloor={0:0.0} RMS, trigger={1:0.0} RMS, peakRms={2:0.0} RMS, peakSample={3}/32767, autoGain={4:0.00}x",
                capture.NoiseFloorRms, capture.TriggerThresholdRms, capture.PeakRms, capture.PeakSample, capture.AppliedGain));
            Log($"SpeechDetected: {capture.SpeechDetected}");
            Log($"Saved WAVs: raw={capture.RawWav?.Length ?? 0} bytes, processed={capture.ProcessedWav?.Length ?? 0} bytes");

            if (capture.ProcessedWav == null)
            {
                Log("NOTE: No speech triggered above threshold. Play raw.wav to check microphone input and gain.");
                File.WriteAllText(logPath, sb.ToString());
                return 0;
            }

            var wres = whisper.TranscribeDetailedAsync(capture.ProcessedWav, CancellationToken.None)
                .GetAwaiter().GetResult();
            Log($"Whisper elapsed: {wres.ElapsedMs} ms, error: {wres.Error ?? "none"}");
            Log($"Whisper raw JSON: {wres.RawJson ?? "(null)"}");
            Log($"Cleaned transcript: {wres.Text ?? "(empty)"}");

            if (!string.IsNullOrWhiteSpace(wres.Text))
            {
                var lexical = Search.FindScored(wres.Text);
                var finalHits = lexical;
                if (Search.NeedsModel(wres.Text, lexical))
                {
                    using var ml = new LocalModel();
                    var preds = ml.Predict(wres.Text, CancellationToken.None).GetAwaiter().GetResult();
                    if (preds.Length > 0)
                    {
                        var merged = Search.Merge(lexical, preds);
                        if (merged.Length > 0) finalHits = merged;
                    }
                }
                string hitSummary = finalHits.Length == 0
                    ? "(no match)"
                    : string.Join(", ", finalHits.Select(h => $"{h.Item.Id}({h.Score:0.00})"));
                Log($"Matched actions: {hitSummary}");
            }

            File.WriteAllText(logPath, sb.ToString());
            return 0;
        }
        catch (Exception ex)
        {
            Log("EXCEPTION: " + ex);
            File.WriteAllText(logPath, sb.ToString());
            return 1;
        }
    }
}
