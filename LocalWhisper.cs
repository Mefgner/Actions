using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

internal sealed record WhisperModelInfo(string Id, string Label, string Path);
internal sealed record WhisperResult(string? Text, string? RawJson, long ElapsedMs, string? Error = null);

/// <summary>
/// Manages local CPU whisper-server.exe (multilingual, auto language detect) with 3-min idle unload (0 MB idle RAM).
/// Gracefully stays inactive when voice input is not installed.
/// </summary>
internal sealed class LocalWhisper : IDisposable
{
    static readonly Regex NonSpeechTags = new(
        @"\[[^\]]*\]|\([^)]*\)|♪+",
        RegexOptions.Compiled);

    readonly SemaphoreSlim gate = new(1);
    readonly TimeSpan idleTimeout;
    readonly Timer idleTimer;
    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    Process? server;
    int port;
    string? loadedModelPath;
    bool stopped;
    WhisperModelInfo? activeModel;

    public LocalWhisper(TimeSpan? idleTimeout = null)
    {
        this.idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(3);
        idleTimer = new Timer(_ => UnloadIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        RefreshModels();
    }

    public string? VoiceDirectory { get; private set; }
    public string? ServerExePath { get; private set; }
    public IReadOnlyList<WhisperModelInfo> AvailableModels { get; private set; } = [];
    public WhisperModelInfo? ActiveModel => activeModel;
    public bool IsAvailable => ServerExePath != null && activeModel != null;

    public void RefreshModels()
    {
        VoiceDirectory = FindVoiceDirectory();
        ServerExePath = VoiceDirectory != null
            ? Path.Combine(VoiceDirectory, "whisper-server.exe")
            : null;
        if (ServerExePath != null && !File.Exists(ServerExePath))
            ServerExePath = null;

        var found = new List<WhisperModelInfo>();
        if (VoiceDirectory != null && Directory.Exists(VoiceDirectory))
        {
            foreach (var file in Directory.GetFiles(VoiceDirectory, "ggml-*.bin").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var id = ParseModelId(name);
                var label = id switch
                {
                    "tiny" => "Tiny (~32 MB)",
                    "base" => "Base (~60 MB)",
                    "small" => "Small (~190 MB)",
                    _ => name
                };
                found.Add(new WhisperModelInfo(id, label, file));
            }
        }
        AvailableModels = found;

        var preferred = Localization.LoadVoiceModel();
        activeModel = found.FirstOrDefault(m => m.Id.Equals(preferred, StringComparison.OrdinalIgnoreCase))
            ?? found.FirstOrDefault(m => m.Id == "tiny")
            ?? found.FirstOrDefault();
    }

    public void SetModel(string modelId)
    {
        var chosen = AvailableModels.FirstOrDefault(m => m.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase));
        if (chosen == null || chosen.Path == activeModel?.Path) return;
        activeModel = chosen;
        Localization.SaveVoiceModel(chosen.Id);
        _ = Task.Run(() =>
        {
            gate.Wait();
            try { StopServer(); }
            finally { gate.Release(); }
        });
    }

    public void WarmUp()
    {
        if (stopped || !IsAvailable) return;
        if (server is { HasExited: false } && loadedModelPath == activeModel?.Path)
        {
            TouchIdleTimer();
            return;
        }
        _ = Task.Run(async () =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try { await EnsureServerAsync(CancellationToken.None).ConfigureAwait(false); }
            catch { }
            finally { gate.Release(); }
        });
    }

    public async Task<string?> TranscribeAsync(byte[] wavBytes, CancellationToken token)
    {
        var result = await TranscribeDetailedAsync(wavBytes, token).ConfigureAwait(false);
        return result.Text;
    }

    public async Task<WhisperResult> TranscribeDetailedAsync(byte[] wavBytes, CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        if (stopped || !IsAvailable)
            return new WhisperResult(null, null, 0, "Whisper engine or model not installed.");
        if (wavBytes.Length < 100)
            return new WhisperResult(null, null, 0, "Audio buffer too short.");

        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (stopped || token.IsCancellationRequested || !IsAvailable)
                return new WhisperResult(null, null, sw.ElapsedMilliseconds, "Cancelled.");
            if (!await EnsureServerAsync(token).ConfigureAwait(false))
                return new WhisperResult(null, null, sw.ElapsedMilliseconds, "whisper-server.exe failed to start.");

            TouchIdleTimer();
            using var form = new MultipartFormDataContent();
            var audio = new ByteArrayContent(wavBytes);
            audio.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
            form.Add(audio, "file", "audio.wav");
            form.Add(new StringContent("json"), "response_format");
            form.Add(new StringContent("0.0"), "temperature");

            using var resp = await http.PostAsync($"http://127.0.0.1:{port}/inference", form, token).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            TouchIdleTimer();
            if (!resp.IsSuccessStatusCode)
                return new WhisperResult(null, body, sw.ElapsedMilliseconds, $"HTTP {(int)resp.StatusCode}");

            using var doc = JsonDocument.Parse(body);
            string? cleaned = doc.RootElement.TryGetProperty("text", out var textProp) && textProp.GetString() is string raw
                ? CleanTranscript(raw)
                : null;
            return new WhisperResult(cleaned, body, sw.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException or JsonException)
        {
            if (ex is not OperationCanceledException)
                StopServer();
            return new WhisperResult(null, null, sw.ElapsedMilliseconds, ex.Message);
        }
        finally
        {
            gate.Release();
        }
    }

    internal static string? CleanTranscript(string raw)
    {
        var text = NonSpeechTags.Replace(raw, " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        text = text.Trim('.', ',', '!', '?', ';', ':', '-', '—', '"', '\'');
        return text.Length >= 2 ? text : null;
    }

    async Task<bool> EnsureServerAsync(CancellationToken token)
    {
        var model = activeModel;
        if (ServerExePath == null || model == null || !File.Exists(model.Path)) return false;

        if (server is { HasExited: false } && loadedModelPath == model.Path)
        {
            TouchIdleTimer();
            return true;
        }

        StopServer();
        port = PickFreePort();
        var info = new ProcessStartInfo(ServerExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = VoiceDirectory!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-m", model.Path,
                "-t", "2",
                "-bo", "1",
                "-l", "auto",
                "-nt",
                "-sns",
                "-nf",
                "-nth", "0.80",
                "-ng",
                "--host", "127.0.0.1",
                "--port", port.ToString()
            }
        };

        server = Process.Start(info);
        if (server == null) return false;
        loadedModelPath = model.Path;

        // Drain stdout/stderr asynchronously so whisper-server never blocks on full pipe buffers.
        server.OutputDataReceived += (_, _) => { };
        server.ErrorDataReceived += (_, _) => { };
        server.BeginOutputReadLine();
        server.BeginErrorReadLine();

        for (int i = 0; i < 60 && !token.IsCancellationRequested; i++)
        {
            if (server.HasExited) { StopServer(); return false; }
            try
            {
                using var resp = await http.GetAsync($"http://127.0.0.1:{port}/health", token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    TouchIdleTimer();
                    return true;
                }
            }
            catch (HttpRequestException) { }
            await Task.Delay(100, token).ConfigureAwait(false);
        }

        StopServer();
        return false;
    }

    static string ParseModelId(string fileNameWithoutExt)
    {
        var lower = fileNameWithoutExt.ToLowerInvariant();
        if (lower.Contains("tiny")) return "tiny";
        if (lower.Contains("base")) return "base";
        if (lower.Contains("small")) return "small";
        if (lower.Contains("medium")) return "medium";
        return lower;
    }

    static string? FindVoiceDirectory()
    {
        // Installed mode: voice/ sits next to Actions.exe.
        var installed = Path.Combine(AppContext.BaseDirectory, "voice");
        if (Directory.Exists(installed) && File.Exists(Path.Combine(installed, "whisper-server.exe")))
            return installed;

        // Dev mode: .voice/ next to Actions.csproj.
        var root = Localization.ProjectRoot();
        if (root != null)
        {
            foreach (var name in new[] { ".voice", "voice" })
            {
                var dev = Path.Combine(root, name);
                if (Directory.Exists(dev) && File.Exists(Path.Combine(dev, "whisper-server.exe")))
                    return dev;
            }
        }
        return null;
    }

    static int PickFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int freePort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return freePort;
    }

    void TouchIdleTimer()
    {
        if (!stopped && idleTimeout > TimeSpan.Zero)
            idleTimer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
    }

    void UnloadIfIdle()
    {
        if (stopped || !gate.Wait(0)) return;
        try { StopServer(); }
        finally { gate.Release(); }
    }

    void StopServer()
    {
        if (server == null) return;
        try
        {
            if (!server.HasExited)
            {
                server.Kill(entireProcessTree: true);
                server.WaitForExit(500);
            }
        }
        catch { }
        server.Dispose();
        server = null;
        loadedModelPath = null;
    }

    public void Dispose()
    {
        stopped = true;
        idleTimer.Dispose();
        http.Dispose();
        if (!gate.Wait(0)) return;
        try { StopServer(); }
        finally { gate.Release(); }
    }
}
