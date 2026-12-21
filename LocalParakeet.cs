using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

/// <summary>Runs Parakeet over standard input and output in an idle-unloading local worker.</summary>
internal sealed class LocalParakeet : IDisposable
{
    const string WorkerName = "Actions.ParakeetWorker.exe";
    static readonly string[] RequiredFiles =
    [
        WorkerName, "Actions.ParakeetWorker.dll", "Actions.ParakeetWorker.runtimeconfig.json",
        "sherpa-onnx.dll", "sherpa-onnx-c-api.dll", "onnxruntime.dll",
        "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx", "tokens.txt"
    ];
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    readonly SemaphoreSlim gate = new(1);
    readonly CancellationTokenSource shutdown = new();
    readonly TimeSpan idleTimeout;
    readonly Timer idleTimer;
    Process? worker;
    string? loadedHints;

    public LocalParakeet(TimeSpan? idleTimeout = null)
    {
        this.idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(3);
        DirectoryPath = FindDirectory();
        idleTimer = new Timer(_ => UnloadIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public string? DirectoryPath { get; }
    public bool IsAvailable => DirectoryPath != null;
    internal int? ProcessId => worker?.Id;

    /// <summary>Names the user may say: installed apps without versions or notes, and file types.</summary>
    internal static string[] Hints() => AppIndex.All
        .Select(app => Regex.Replace(app.Name, @"\([^)]*\)|\b\d+(?:\.\d+)*\b", " "))
        .Select(name => Regex.Replace(name, @"\s+", " ").Trim())
        .Where(name => name.Length > 2)
        .Concat(RecentFiles.FileTypes)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    static string? FindDirectory()
    {
        var installed = Path.Combine(AppContext.BaseDirectory, "voice", "parakeet");
        if (HasFiles(installed)) return installed;
        var root = Localization.ProjectRoot();
        var dev = root == null ? null : Path.Combine(root, ".voice", "parakeet");
        return dev != null && HasFiles(dev) ? dev : null;
    }

    static bool HasFiles(string directory) => RequiredFiles.All(file => File.Exists(Path.Combine(directory, file)));

    public void WarmUp()
    {
        if (!IsAvailable || shutdown.IsCancellationRequested) return;
        _ = Task.Run(async () =>
        {
            if (!gate.Wait(0)) return;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            timeout.CancelAfter(RequestTimeout);
            try { await EnsureWorkerAsync(timeout.Token).ConfigureAwait(false); }
            catch (Exception ex) when (IsWorkerFailure(ex)) { StopWorker(); }
            finally { EndOperation(); }
        });
    }

    public async Task<SpeechResult> TranscribeDetailedAsync(byte[] wav, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        if (!IsAvailable) return new(null, null, 0, "Parakeet is not installed.");
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token, shutdown.Token);
        request.CancelAfter(RequestTimeout);
        try { await gate.WaitAsync(request.Token).ConfigureAwait(false); }
        catch (OperationCanceledException ex) { return new(null, null, elapsed.ElapsedMilliseconds, ex.Message); }

        try
        {
            var process = await EnsureWorkerAsync(request.Token).ConfigureAwait(false);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(wav).AsMemory(), request.Token).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(request.Token).ConfigureAwait(false);
            var line = await process.StandardOutput.ReadLineAsync(request.Token).ConfigureAwait(false)
                ?? throw new IOException("Parakeet closed its output.");
            using var json = JsonDocument.Parse(line);
            var text = json.RootElement.TryGetProperty("text", out var value) && value.GetString() is string raw
                ? LocalWhisper.CleanTranscript(raw)
                : null;
            var error = json.RootElement.TryGetProperty("error", out var detail) ? detail.GetString() : null;
            return new(text, line, elapsed.ElapsedMilliseconds, error);
        }
        catch (Exception ex) when (IsWorkerFailure(ex))
        {
            StopWorker();
            return new(null, null, elapsed.ElapsedMilliseconds, ex.Message);
        }
        finally { EndOperation(); }
    }

    static bool IsWorkerFailure(Exception ex) =>
        ex is IOException or OperationCanceledException or Win32Exception or JsonException or InvalidOperationException;

    async Task<Process> EnsureWorkerAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Hints are fixed when the model loads, so a changed app list needs a new worker.
        var hints = JsonSerializer.Serialize(Hints());
        if (worker is { HasExited: false } running && hints == loadedHints) return running;
        StopWorker();

        var info = new ProcessStartInfo(Path.Combine(DirectoryPath!, WorkerName))
        {
            WorkingDirectory = DirectoryPath!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        var process = Process.Start(info) ?? throw new IOException("Could not start Parakeet.");
        worker = process;
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        await process.StandardInput.WriteLineAsync(hints.AsMemory(), token).ConfigureAwait(false);
        await process.StandardInput.FlushAsync(token).ConfigureAwait(false);
        if (await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) != "ready")
            throw new IOException("Parakeet failed to load its model.");
        loadedHints = hints;
        return process;
    }

    void EndOperation()
    {
        if (!shutdown.IsCancellationRequested)
            idleTimer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
        gate.Release();
    }

    void UnloadIfIdle()
    {
        if (!gate.Wait(0)) return;
        try { StopWorker(); }
        finally { gate.Release(); }
    }

    public void Unload() => _ = Task.Run(async () =>
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { StopWorker(); }
        finally { gate.Release(); }
    });

    void StopWorker()
    {
        if (worker == null) return;
        try { if (!worker.HasExited) worker.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        finally
        {
            worker.Dispose();
            worker = null;
        }
    }

    public void Dispose()
    {
        shutdown.Cancel();
        _ = Task.Run(async () =>
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                idleTimer.Dispose();
                StopWorker();
            }
            finally { gate.Release(); }
        });
    }
}
