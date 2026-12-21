using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Actions;

/// <summary>
/// Developer window that records a phrase list through the app's own microphone path.
/// It keeps everything the microphone delivers, so speech detection can be judged separately.
/// A second raw stream of the same utterance shows what Windows audio effects change.
/// </summary>
internal sealed class VoiceRecorder : Window
{
    readonly string directory;
    readonly VoicePhrase[] phrases;
    readonly TextBlock counter = Text(14, "SecondaryText");
    readonly TextBlock phrase = Text(30, "PrimaryText");
    readonly TextBlock status = Text(15, "PrimaryText");
    readonly ProgressBar level = new() { Height = 6, Maximum = 1, Margin = new(0, 18, 0, 18) };
    readonly bool rawSupported = RawVoiceCapture.IsSupported();
    int index;
    CancellationTokenSource? recording;

    public VoiceRecorder(string directory, VoicePhrase[] phrases)
    {
        this.directory = directory;
        this.phrases = phrases;
        Directory.CreateDirectory(directory);

        Title = "Actions voice recorder";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "WindowBackdrop");
        AutomationProperties.SetAutomationId(status, "Status");

        var help = Text(13, "SecondaryText");
        help.Text = "Enter: start and stop.  ← →: move between phrases. Recording again keeps the old file in \"replaced\".\n"
            + "Speak as you normally would. Pause for about a second at each …  Wait two seconds before you press Enter to stop."
            + (rawSupported ? "" : "\nThis microphone does not report raw mode. Only the current stream is recorded.");
        var panel = new StackPanel { Margin = new(28, 24, 28, 24) };
        phrase.MinHeight = 90;
        phrase.Margin = new(0, 10, 0, 0);
        help.Margin = new(0, 18, 0, 0);
        foreach (var element in new UIElement[] { counter, phrase, level, status, help }) panel.Children.Add(element);
        Content = panel;

        index = Math.Max(0, Array.FindIndex(phrases, p => !File.Exists(PathOf(p))));
        PreviewKeyDown += OnKey;
        Closing += (_, _) => recording?.Cancel();
        ShowPhrase();
    }

    static TextBlock Text(double size, string brush)
    {
        var block = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    string PathOf(VoicePhrase item) => Path.Combine(directory, item.Id + ".wav");

    void ShowPhrase(string? message = null)
    {
        int done = phrases.Count(p => File.Exists(PathOf(p)));
        counter.Text = $"{index + 1} of {phrases.Length}  ·  {done} recorded\n{Condition(phrases[index].Condition)}";
        phrase.Text = phrases[index].Say;
        level.Value = 0;
        var next = done == phrases.Length ? "All phrases are recorded. Close this window."
            : File.Exists(PathOf(phrases[index])) ? "Already recorded. Enter records it again." : "Press Enter to record.";
        status.Text = message == null ? next : $"{message}\n{next}";
    }

    static string Condition(string name) => name switch
    {
        "noise" => "NOISE: turn on a fan or play street noise",
        "voices" => "VOICES: play a talk on your phone nearby",
        _ => "QUIET: normal room"
    };

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || e.Key is not (Key.Enter or Key.Left or Key.Right)) return;
        e.Handled = true;
        if (e.Key == Key.Enter)
        {
            if (recording == null) _ = RecordAsync(phrases[index]);
            else recording.Cancel();
        }
        else if (recording == null)
        {
            index = Math.Clamp(index + (e.Key == Key.Left ? -1 : 1), 0, phrases.Length - 1);
            ShowPhrase();
        }
    }

    async Task RecordAsync(VoicePhrase item)
    {
        using var cancel = recording = new CancellationTokenSource();
        try
        {
            status.Text = "Wait...";
            await Task.Delay(350); // Keep the Enter key out of the recording.
            status.Text = item.Silent ? "Stay silent for five seconds, then press Enter." : "Speak now. Enter stops.";
            var rawTask = rawSupported ? RawVoiceCapture.RecordAsync(cancel.Token) : Task.FromResult<(byte[]?, string?)>((null, null));
            var (wav, error) = await VoiceCapture.RecordRawAsync(cancel.Token,
                value => Dispatcher.BeginInvoke(() => level.Value = value));
            cancel.Cancel(); // The current stream can end by itself at its length limit or on an error.
            var (raw, rawError) = await rawTask;
            error ??= rawError;
            if (error != null || wav == null)
            {
                ShowPhrase(error ?? "Nothing was recorded.");
                return;
            }
            var levels = VoiceCapture.FrameLevels(wav);
            if (!item.Silent && levels.Count(x => x >= 160) < 3)
            {
                ShowPhrase("Too quiet, not saved. Check the microphone in Actions settings.");
                return;
            }
            if (raw != null) Save(Path.ChangeExtension(PathOf(item), ".raw.wav"), raw);
            Save(PathOf(item), wav);
            if (index < phrases.Length - 1) index++;
            ShowPhrase($"Saved {item.Id}, {levels.Length * .064:0.0} s.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { ShowPhrase(ex.Message); }
        finally { recording = null; }
    }

    void Save(string path, byte[] wav)
    {
        if (File.Exists(path))
        {
            var replaced = Directory.CreateDirectory(Path.Combine(directory, "replaced")).FullName;
            File.Move(path, Path.Combine(replaced, $"{Path.GetFileNameWithoutExtension(path)}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.wav"));
        }
        File.WriteAllBytes(path, wav);
    }
}
