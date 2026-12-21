using System;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

internal sealed record SpeechResult(string? Text, string? RawJson, long ElapsedMs, string? Error = null);

internal sealed class LocalVoiceInput : IDisposable
{
    readonly LocalParakeet parakeet;
    readonly bool persist;
    volatile bool preferParakeet;

    /// <summary>Overrides are for diagnostics. They leave the saved engine and model untouched.</summary>
    public LocalVoiceInput(string? engine = null, string? whisperModel = null, TimeSpan? idleTimeout = null)
    {
        persist = engine == null;
        preferParakeet = (engine ?? Localization.LoadSpeechEngine()) == "parakeet";
        parakeet = new LocalParakeet(idleTimeout);
        Whisper = new LocalWhisper(idleTimeout, whisperModel);
    }

    public LocalWhisper Whisper { get; }
    internal int? ParakeetProcessId => parakeet.ProcessId;
    public bool ParakeetAvailable => parakeet.IsAvailable;
    public bool IsAvailable => Whisper.IsAvailable || ParakeetAvailable;
    public bool UsesParakeet => ParakeetAvailable && (preferParakeet || !Whisper.IsAvailable);
    public string Engine => UsesParakeet ? "parakeet" : "whisper";
    public string? DirectoryPath => UsesParakeet ? parakeet.DirectoryPath : Whisper.VoiceDirectory;
    public string? ModelLabel => UsesParakeet ? "Parakeet TDT 0.6B v3 (INT8)" : Whisper.ActiveModel?.Label;

    public void SetEngine(string engine)
    {
        if (engine == Engine) return;
        if (engine == "parakeet" && ParakeetAvailable)
        {
            preferParakeet = true;
            Whisper.Unload();
        }
        else if (engine == "whisper" && Whisper.IsAvailable)
        {
            preferParakeet = false;
            parakeet.Unload();
        }
        else return;
        if (persist) Localization.SaveSpeechEngine(engine);
    }

    public void WarmUp()
    {
        if (UsesParakeet) parakeet.WarmUp();
        else Whisper.WarmUp();
    }

    public Task<SpeechResult> TranscribeDetailedAsync(byte[] wav, CancellationToken token) =>
        UsesParakeet ? parakeet.TranscribeDetailedAsync(wav, token) : Whisper.TranscribeDetailedAsync(wav, token);

    public async Task<string?> TranscribeAsync(byte[] wav, CancellationToken token) =>
        (await TranscribeDetailedAsync(wav, token).ConfigureAwait(false)).Text;

    public void Dispose()
    {
        parakeet.Dispose();
        Whisper.Dispose();
    }
}
