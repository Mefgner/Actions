using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

/// <summary>One command to say, or an instruction to stay silent. An ellipsis in <see cref="Say"/> marks a one second pause. A null expectation means no action.</summary>
internal sealed record VoicePhrase(string Id, string Say, string? Expect, string Group = "", int? Percent = null,
    int? Delta = null, string? Title = null, string Condition = "quiet", bool Silent = false)
{
    public string Typed => Silent ? "" : string.Join(' ', Say.Replace("…", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>Compares voice engines by the action they lead to, and checks how engines start and stop.</summary>
internal static class VoiceComparison
{
    static readonly string[] Engines = ["parakeet", "whisper"];
    static readonly string[] EngineNames = ["Parakeet", "Whisper Small"];
    // The current microphone path keeps Windows effects. The raw path bypasses them.
    static readonly (string Name, string Suffix)[] Streams = [("current", ".wav"), ("raw", ".raw.wav")];
    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    sealed record Outcome(VoicePhrase Phrase, string? Text, SearchHit[] Hits, bool Correct, long ElapsedMs, string? Error);
    sealed record Clip(VoicePhrase Phrase, string Stream, Outcome Typed, Outcome[] Whole, Outcome[] AutoStopped, string Capture, bool Gated);

    public static VoicePhrase[] LoadPhrases(string? file = null)
    {
        var path = file ?? Path.Combine(Localization.ProjectRoot() ?? AppContext.BaseDirectory, "tests", "voice-phrases.json");
        return JsonSerializer.Deserialize<VoicePhrase[]>(File.ReadAllText(path), JsonOptions) ?? [];
    }

    /// <summary>
    /// Replays every recorded phrase through both engines. Whole recordings, stopped by hand, measure the engines.
    /// The live speech detector is replayed separately, so lost speech is not blamed on an engine.
    /// </summary>
    public static int Run(string directory, string? phrasesFile)
    {
        Directory.CreateDirectory(directory);
        var report = Path.Combine(directory, "comparison.md");
        try
        {
            var phrases = LoadPhrases(phrasesFile);
            AppIndex.Refresh();
            using var model = new LocalModel();
            var voices = Engines.Select(engine => new LocalVoiceInput(engine, whisperModel: "small")).ToArray();
            try
            {
                foreach (var (voice, engine) in voices.Zip(Engines))
                    if (voice.Engine != engine) throw new InvalidOperationException($"{engine} is not installed.");
                var typed = phrases.ToDictionary(p => p.Id, p => Judge(p, p.Typed, model));
                var clips = (from phrase in phrases
                             from stream in Streams
                             let path = Path.Combine(directory, phrase.Id + stream.Suffix)
                             where File.Exists(path)
                             select Evaluate(phrase, stream.Name, File.ReadAllBytes(path), typed[phrase.Id], voices, model)).ToArray();
                File.WriteAllText(report, Format(phrases, typed, clips));
                return clips.Any(clip => clip.Whole.Concat(clip.AutoStopped).Any(x => x.Error != null)) ? 1 : 0;
            }
            finally { foreach (var voice in voices) voice.Dispose(); }
        }
        catch (Exception ex)
        {
            File.WriteAllText(report, "EXCEPTION: " + ex);
            return 1;
        }
    }

    static Outcome Judge(VoicePhrase phrase, string? text, LocalModel model, long elapsedMs = 0, string? error = null)
    {
        var hits = string.IsNullOrWhiteSpace(text) ? [] : VoiceDiagnostics.Suggest(text, model);
        return new(phrase, text, hits, error == null && Matches(phrase, hits), elapsedMs, error);
    }

    static Clip Evaluate(VoicePhrase phrase, string stream, byte[] recording, Outcome typed, LocalVoiceInput[] voices, LocalModel model)
    {
        Outcome[] Transcribe(byte[] wav) => voices.Select(voice =>
        {
            var speech = voice.TranscribeDetailedAsync(wav, CancellationToken.None).GetAwaiter().GetResult();
            return Judge(phrase, speech.Text, model, speech.ElapsedMs, speech.Error);
        }).ToArray();

        var whole = Transcribe(VoiceCapture.NormalizeWav(recording));
        var levels = VoiceCapture.FrameLevels(recording);
        var capture = VoiceCapture.Replay(recording);
        // Ignore the last 320 ms, where the key press that stops a recording can be heard.
        int later = levels.Skip(capture.TotalFrames).SkipLast(5).Count(level => level >= capture.TriggerThresholdRms);
        string seconds = $"{capture.TotalFrames * .064:0.0} s of {levels.Length * .064:0.0} s";
        string heard = !capture.SpeechDetected ? "no speech detected"
            : capture.Stop == CaptureStop.TooLong ? $"hit the length limit at {seconds}"
            : capture.Stop == CaptureStop.None ? "never stopped"
            : later >= 3 ? $"stopped early at {seconds}" : "complete";
        // The other cases hand the engines the same speech as the whole recording.
        var automatic = capture.ProcessedWav == null ? voices.Select(_ => Judge(phrase, null, model)).ToArray()
            : heard is "complete" or "never stopped" ? whole : Transcribe(capture.ProcessedWav);
        return new(phrase, stream, typed, whole, automatic, heard, levels.Order().ElementAtOrDefault(levels.Length / 10) < 3);
    }

    static string Format(VoicePhrase[] phrases, Dictionary<string, Outcome> typed, Clip[] clips)
    {
        static string Share(IEnumerable<bool> values)
        {
            var all = values.ToArray();
            return all.Length == 0 ? "-" : $"{all.Count(x => x)}/{all.Length}";
        }
        var text = new StringBuilder("# Voice engine comparison\n\n");
        text.AppendLine($"{clips.Select(c => c.Phrase.Id).Distinct().Count()} of {phrases.Length} phrases recorded. Whisper Small uses speech language " +
            $"`{Localization.LoadSpeechLanguage()}`. Parakeet uses {LocalParakeet.Hints().Length} vocabulary hints.\n");
        text.AppendLine("*Current* audio passes through Windows effects such as noise suppression. *Raw* audio bypasses them.\n");
        text.AppendLine("## Engines on whole recordings, stopped by hand\n");
        text.AppendLine("| Condition | Audio | Engine | Right action | Of phrases that work when typed | Wrong action offered | Median time |\n| --- | --- | --- | --- | --- | --- | --- |");
        var groups = clips.GroupBy(c => (c.Phrase.Condition, c.Stream)).ToArray();
        foreach (var group in groups)
            for (int i = 0; i < Engines.Length; i++)
            {
                var action = group.Where(c => c.Phrase.Expect != null).ToArray();
                text.AppendLine($"| {group.Key.Condition} | {group.Key.Stream} | {EngineNames[i]} | {Share(action.Select(c => c.Whole[i].Correct))} | " +
                    $"{Share(action.Where(c => c.Typed.Correct).Select(c => c.Whole[i].Correct))} | {Share(group.Select(c => Wrong(c.Whole[i])))} | " +
                    $"{group.Select(c => c.Whole[i].ElapsedMs).Order().ElementAt(group.Count() / 2)} ms |");
            }

        text.AppendLine("\n## Automatic stop\n");
        text.AppendLine("The live speech detector replayed on the same recordings. *Never stopped* means it was still listening when the recording was stopped by hand.\n");
        text.AppendLine("| Condition | Audio | Complete | Stopped early | Length limit | Never stopped | No speech detected | Right action, Parakeet | Right action, Whisper Small | Wrong action offered | Digital silence |\n| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var group in groups)
        {
            int Count(string prefix) => group.Count(c => c.Capture.StartsWith(prefix, StringComparison.Ordinal));
            var action = group.Where(c => c.Phrase.Expect != null).ToArray();
            text.AppendLine($"| {group.Key.Condition} | {group.Key.Stream} | {Count("complete")} | {Count("stopped early")} | {Count("hit")} | {Count("never")} | {Count("no speech")} | " +
                $"{Share(action.Select(c => c.AutoStopped[0].Correct))} | {Share(action.Select(c => c.AutoStopped[1].Correct))} | " +
                $"{Share(group.SelectMany(c => c.AutoStopped).Select(Wrong))} | {Share(group.Select(c => c.Gated))} |");
        }

        text.AppendLine("\n## Phrases\n\n*Typed* shows whether Actions finds the action from the exact text. A failure there is not a recognition error.\n");
        text.AppendLine("| # | Phrase | Expected | Typed | Audio | Parakeet | Whisper Small | Automatic stop |\n| --- | --- | --- | --- | --- | --- | --- | --- |");
        foreach (var phrase in phrases)
        {
            var start = $"| {phrase.Id} | {Cell(phrase.Say)} | {Expected(phrase)} | {Mark(typed[phrase.Id])} |";
            var own = clips.Where(c => c.Phrase.Id == phrase.Id).ToArray();
            if (own.Length == 0) text.AppendLine($"{start} not recorded | | | |");
            foreach (var clip in own)
                text.AppendLine($"{start} {clip.Stream} | {string.Join(" | ", clip.Whole.Select(Describe))} | {clip.Capture}" +
                    $"{(clip.AutoStopped == clip.Whole ? "" : ": " + string.Join(" / ", clip.AutoStopped.Select(Describe)))} |");
        }
        return text.ToString();
    }

    // An empty result only costs a repeat. A wrong first suggestion can be run by mistake.
    static bool Wrong(Outcome outcome) => outcome.Hits.Length > 0 && !outcome.Correct;

    internal static bool Matches(VoicePhrase phrase, SearchHit[] hits)
    {
        if (phrase.Expect == null) return hits.Length == 0;
        return hits.FirstOrDefault()?.Item is { } top && top.Id.ToString() == phrase.Expect
            && top.Percent == phrase.Percent && top.Delta == phrase.Delta
            && (phrase.Title == null || top.Title == phrase.Title);
    }

    static string Cell(string text) => text.Replace("|", "\\|").ReplaceLineEndings(" ");
    static string Mark(Outcome outcome) => outcome.Correct ? "✓" : $"✗ {Action(outcome.Hits)}";
    static string Describe(Outcome outcome) => outcome.Error != null ? $"✗ error: {Cell(outcome.Error)}"
        : $"{(outcome.Correct ? "✓" : "✗")} {Cell(outcome.Text ?? "(empty)")} → {Action(outcome.Hits)}";
    static string Action(SearchHit[] hits) => hits.FirstOrDefault()?.Item is { } top ? Name(top.Id.ToString(), top.Percent, top.Delta,
        top.Id is Command.LaunchApp or Command.InlineResult ? top.Title : null) : "none";
    static string Expected(VoicePhrase phrase) => phrase.Expect == null ? "none" : Name(phrase.Expect, phrase.Percent, phrase.Delta, phrase.Title);
    static string Name(string id, int? percent, int? delta, string? title) =>
        Cell(id + (percent is { } p ? $" {p}%" : "") + (delta is { } d ? $" {d:+0;-0}" : "") + (title is { } t ? $" {t}" : ""));

    /// <summary>Records three seconds through both microphone paths, reports their levels and keeps no audio.</summary>
    public static int CheckStreams(string directory)
    {
        Directory.CreateDirectory(directory);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var raw = RawVoiceCapture.RecordAsync(stop.Token);
        var current = VoiceCapture.RecordRawAsync(stop.Token);
        Task.WaitAll(raw, current);
        static string Levels((byte[]? Wav, string? Error) stream)
        {
            if (stream.Wav == null) return stream.Error ?? "no audio";
            var pcm = VoiceCapture.ReadPcm(stream.Wav);
            var samples = Enumerable.Range(0, pcm.Length / 2).Select(i => BitConverter.ToInt16(pcm, i * 2)).ToArray();
            var levels = VoiceCapture.FrameLevels(stream.Wav).Order().ToArray();
            static double Db(double rms) => 20 * Math.Log10(Math.Max(rms, .1) / 32768);
            return levels.Length == 0 ? "no audio" : $"{samples.Length / 16000.0:0.00} s, zero samples {100.0 * samples.Count(x => x == 0) / samples.Length:0}%, " +
                $"quiet {Db(levels[levels.Length / 10]):0} dBFS, median {Db(levels[levels.Length / 2]):0} dBFS, loud {Db(levels[^1]):0} dBFS";
        }
        // A manual stop must end the real capture soon after the release, with a short tail.
        var control = new CaptureControl(manual: true);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var manual = VoiceCapture.RecordUtteranceAsync(CancellationToken.None, control);
        Thread.Sleep(1500);
        control.Finish();
        double pressed = clock.Elapsed.TotalSeconds;
        bool ended = manual.Wait(TimeSpan.FromSeconds(3));
        File.WriteAllText(Path.Combine(directory, "voice-streams.txt"),
            $"Raw mode reported by the device: {RawVoiceCapture.IsSupported()}\nCurrent: {Levels(current.Result)}\nRaw: {Levels(raw.Result)}\n" +
            (ended ? $"Manual stop: ended {clock.Elapsed.TotalSeconds - pressed:0.00} s after release\n" : "Manual stop: FAILED\n"));
        return !ended || raw.Result.Wav == null || current.Result.Wav == null ? 1 : 0;
    }

    /// <summary>Checks switching, cancellation, idle unloading and shutdown with the real engines and one recording.</summary>
    public static int CheckEngines(string directory, string wavPath)
    {
        Directory.CreateDirectory(directory);
        var log = new StringBuilder();
        bool failed = false;
        void Check(bool ok, string name)
        {
            failed |= !ok;
            log.AppendLine($"{(ok ? "OK" : "FAIL")} - {name}");
        }
        static bool Gone(int? id)
        {
            for (int i = 0; i < 40; i++)
            {
                try { using var process = Process.GetProcessById(id ?? 0); if (id == null || process.HasExited) return true; }
                catch (ArgumentException) { return true; }
                Thread.Sleep(100);
            }
            return false;
        }

        try
        {
            var wav = File.ReadAllBytes(wavPath);
            var saved = Localization.LoadSpeechEngine();
            AppIndex.Refresh();
            var idle = TimeSpan.FromSeconds(4);
            foreach (var (first, second) in new[] { ("parakeet", "whisper"), ("whisper", "parakeet") })
            {
                var voice = new LocalVoiceInput(first, "small", idle);
                int? Id(string engine) => engine == "parakeet" ? voice.ParakeetProcessId : voice.Whisper.ProcessId;
                Task<SpeechResult> Start(CancellationToken token = default) => voice.TranscribeDetailedAsync(wav, token);
                SpeechResult Transcribe() => Start().GetAwaiter().GetResult();

                var expected = Transcribe().Text;
                Check(expected != null && Id(first) != null, $"{first}: transcribes \"{expected}\"");

                using (var cancel = new CancellationTokenSource())
                {
                    var running = Start(cancel.Token);
                    Thread.Sleep(100);
                    cancel.Cancel();
                    running.GetAwaiter().GetResult();
                    Check(running.Result.Text == null && Transcribe().Text == expected, $"{first}: closing the palette while recognizing leaves the next result correct");
                }

                var old = Id(first);
                var pending = Start();
                Thread.Sleep(100);
                voice.SetEngine(second);
                Check(pending.GetAwaiter().GetResult().Text == expected, $"{first} to {second}: switching while recognizing keeps the running result");
                Check(Transcribe().Text != null && Id(second) != null, $"{first} to {second}: new engine transcribes");
                Check(Gone(old), $"{first} to {second}: old process exits");

                old = Id(second);
                Thread.Sleep(idle);
                Check(Gone(old) && Id(second) == null, $"{second}: unloads when idle");
                Check(Transcribe().Text != null, $"{second}: reloads after unloading");

                old = Id(second);
                pending = Start();
                Thread.Sleep(100);
                voice.Dispose();
                Check(Gone(old), $"{second}: quitting while recognizing leaves no process");
            }
            Check(Localization.LoadSpeechEngine() == saved, "saved engine is unchanged");
        }
        catch (Exception ex) { Check(false, ex.ToString()); }
        File.WriteAllText(Path.Combine(directory, "voice-engines.txt"), log.ToString());
        return failed ? 1 : 0;
    }
}
