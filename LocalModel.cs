using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Actions;

/// <summary>Runs the Python intent worker over stdio JSON and unloads it when idle.</summary>
internal sealed class LocalModel : IDisposable
{
    readonly SemaphoreSlim gate = new(1);
    readonly TimeSpan idleTimeout;
    readonly Timer idleTimer;
    Process? worker;
    bool stopped;

    public LocalModel(TimeSpan? idleTimeout = null)
    {
        this.idleTimeout = idleTimeout ?? TimeSpan.FromMinutes(3);
        idleTimer = new Timer(_ => UnloadIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    static string? FindPython()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var relative = Path.Combine("Python", "pythoncore-3.14-64", "python.exe");
        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "python", "python.exe"), // Setup installs its own
            Path.Combine(local, relative),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "Local", relative),
            Path.Combine(local, "Microsoft", "WindowsApps", "python.exe")
        ];
        foreach (var path in candidates)
            if (File.Exists(path)) return path;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), "python.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    static string? FindWorkerDirectory()
    {
        // Installed mode: suggest.py sits right next to Actions.exe.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "suggest.py")))
            return AppContext.BaseDirectory;

        // Dev mode: walk up to Actions.csproj.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Actions.csproj")))
            dir = dir.Parent;
        return dir != null && File.Exists(Path.Combine(dir.FullName, "suggest.py")) ? dir.FullName : null;
    }

    static Process Start()
    {
        var python = FindPython();
        var workDir = FindWorkerDirectory();
        if (workDir == null || python == null) throw new FileNotFoundException();

        var info = new ProcessStartInfo(python)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "-B", "-X", "utf8", Path.Combine(workDir, "suggest.py") }
        };
        return Process.Start(info) ?? throw new IOException();
    }

    internal void WarmUp()
    {
        if (stopped || worker is { HasExited: false }) return;
        _ = Task.Run(() => Predict("", CancellationToken.None));
    }

    internal async Task<ModelPrediction[]> Predict(string text, CancellationToken token)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (stopped || token.IsCancellationRequested) return [];
            if (worker == null || worker.HasExited)
            {
                StopWorker();
                worker = Start();
            }
            TouchIdleTimer();
            await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(text)).ConfigureAwait(false);
            // Drain the reply even when the user has typed ahead, to preserve request order.
            var line = await worker.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (line == null) throw new EndOfStreamException();
            TouchIdleTimer();
            if (token.IsCancellationRequested) return [];
            return JsonSerializer.Deserialize<ModelPrediction[]>(line) ?? [];
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or TimeoutException or JsonException or UnauthorizedAccessException)
        {
            StopWorker();
            return [];
        }
        finally { gate.Release(); }
    }

    void TouchIdleTimer()
    {
        if (!stopped && idleTimeout > TimeSpan.Zero)
            idleTimer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
    }

    void UnloadIfIdle()
    {
        if (stopped || !gate.Wait(0)) return;
        try { StopWorker(); }
        finally { gate.Release(); }
    }

    void StopWorker()
    {
        if (worker == null) return;
        try { worker.StandardInput.Close(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        try
        {
            if (!worker.WaitForExit(300))
                worker.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        worker.Dispose();
        worker = null;
    }

    public void Dispose()
    {
        stopped = true;
        idleTimer.Dispose();
        if (!gate.Wait(0)) return;
        try { StopWorker(); }
        finally { gate.Release(); }
    }
}
