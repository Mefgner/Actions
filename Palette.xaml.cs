using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Actions;

internal record Row(Suggestion Item, ImageSource Image, bool Selected, string Verb);

internal enum VoiceState { Idle, Listening, Recognizing }

public partial class Palette : Window
{
    static readonly Brush CaretBrushActive = new SolidColorBrush(Color.FromRgb(0xF3, 0x57, 0x38));
    static readonly Brush MicListenGlyph = new SolidColorBrush(Color.FromRgb(0xE0, 0x47, 0x2D));
    static readonly Brush MicBusyGlyph = new SolidColorBrush(Color.FromRgb(0x67, 0x44, 0xEB));

    readonly DispatcherTimer timer = new();
    long lastSearch;
    SearchHit[] hits = [];
    Suggestion[] items = [];
    int selected;
    Command? pinned;
    bool editing;
    bool syncingQuery;
    string digitBuffer = "";
    int historyIndex = -1;
    internal bool RecordUsageHistory = true;
    bool Adjusting
    {
        get => editing;
        set
        {
            bool changed = editing != value;
            editing = value;
            digitBuffer = "";
            EditHint.Text = value ? "←  ±1  →  ·  0–9" : "Tab  ·  ← →";
            EditHint.SetResourceReference(TextBlock.ForegroundProperty, value ? "AccentText" : "MutedText");
            EditHint.FontWeight = value ? FontWeights.SemiBold : FontWeights.Normal;
            if (value)
            {
                Editor.SetResourceReference(Border.BackgroundProperty, "ActiveEditorBg");
                Editor.SetResourceReference(Border.BorderBrushProperty, "ActiveEditorBorder");
            }
            else
            {
                Editor.Background = Brushes.Transparent;
                Editor.BorderBrush = Brushes.Transparent;
            }
            Query.CaretBrush = value ? Brushes.Transparent : CaretBrushActive;
            if (changed && items.Length > 0) RenderRows();
        }
    }
    bool pending;
    CancellationTokenSource? prediction;
    CancellationTokenSource? voiceCts;
    VoiceState voiceState = VoiceState.Idle;
    bool voiceAvailable;
    internal bool VoiceAvailable
    {
        get => voiceAvailable;
        set
        {
            voiceAvailable = value;
            MicButton.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (!value) StopListening();
        }
    }
    internal Func<string, CancellationToken, Task<ModelPrediction[]>>? Predict;
    internal Func<byte[], CancellationToken, Task<string?>>? Transcribe;
    internal Func<bool>? IsAutoListenEnabled;
    internal Action? WarmUpVoice;
    internal Action? OnPresent;
    internal bool EnableWebFallback = true;
    string? copiedVerbOverride;
    nint previous;
    internal Action<Suggestion> Execute = WindowsActions.Execute;
    internal Func<int> ReadVolume = WindowsActions.ReadVolume;
    bool hotkeyRegistered = true;
    ShortcutPreset activeShortcut = ShortcutPresets.Default;

    public Palette()
    {
        InitializeComponent();
        Query.PreviewMouseDown += (_, _) => Adjusting = false;
        timer.Tick += (_, _) => Refresh();
        Localization.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Localization.LanguageChanged -= OnLanguageChanged;
        ApplyLanguage(hotkeyRegistered, activeShortcut);
    }

    internal void ApplyLanguage(bool registered, ShortcutPreset? shortcut = null)
    {
        hotkeyRegistered = registered;
        if (shortcut != null) activeShortcut = shortcut;
        var ui = Localization.Ui;
        UpdateVoiceVisuals();
        ShortcutHint.Text = registered
            ? Localization.FormatTemplate(ui.ShortcutHint, activeShortcut.FormatLabel(ui))
            : ui.TrayOnlyHint;
        EscapeButton.ToolTip = ui.HideTooltip;
        AutomationProperties.SetName(Query, ui.QueryName);
        AutomationProperties.SetName(Volume, ui.VolumeName);
        Refresh();
    }

    void OnLanguageChanged() => Dispatcher.BeginInvoke(() => ApplyLanguage(hotkeyRegistered, activeShortcut));

    internal void Present()
    {
        OnPresent?.Invoke();
        if (!IsVisible)
        {
            previous = GetForegroundWindow();
            var screen = System.Windows.Forms.Screen.FromHandle(previous);
            var area = screen.WorkingArea;
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            Query.Clear();
            pinned = null;
            historyIndex = -1;
            Refresh();
            // Move to the destination monitor before using its DPI.
            SetWindowPos(hwnd, 0, area.Left + area.Width / 2, area.Top + area.Height / 4, 0, 0, 0x15);
            var scale = GetDpiForWindow(hwnd) / 96.0;
            Width = Math.Min(628, area.Width / scale);
            SetWindowPos(hwnd, 0, area.Left + (area.Width - (int)(Width * scale)) / 2,
                area.Top + area.Height / 4, 0, 0, 0x15);
            bool animate = ShowActivated && Opacity > 0;
            if (animate) Opacity = 0.01;
            Show();
            if (animate)
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0.01, 1.0, TimeSpan.FromMilliseconds(110))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                });
            }
            if (ShowActivated) SetForegroundWindow(hwnd);
        }
        if (ShowActivated)
        {
            Activate();
            Keyboard.Focus(Query);
        }
        if (voiceAvailable && Transcribe != null && IsAutoListenEnabled?.Invoke() == true && Query.Text == "")
        {
            WarmUpVoice?.Invoke();
            StartListening();
        }
    }

    internal void Dismiss(bool restore = true)
    {
        timer.Stop();
        CancelPrediction();
        StopListening();
        if (!IsVisible) return;
        Hide();
        if (restore && previous != 0) SetForegroundWindow(previous);
    }

    void OnDeactivated(object sender, EventArgs e) => Dismiss(false);
    void EscapeClick(object sender, RoutedEventArgs e) => Dismiss();
    void MicClick(object sender, RoutedEventArgs e)
    {
        if (voiceState == VoiceState.Idle) StartListening();
        else StopListening();
    }

    void StartListening()
    {
        if (!voiceAvailable || Transcribe == null) return;
        StopListening();
        var cts = new CancellationTokenSource();
        voiceCts = cts;
        SetVoiceState(VoiceState.Listening);
        _ = ListenLoopAsync(cts);
    }

    internal void StopListening()
    {
        if (voiceCts != null)
        {
            voiceCts.Cancel();
            voiceCts.Dispose();
            voiceCts = null;
        }
        if (voiceState != VoiceState.Idle)
            SetVoiceState(VoiceState.Idle);
    }

    void SetVoiceState(VoiceState state)
    {
        voiceState = state;
        UpdateVoiceVisuals();
    }

    void UpdateVoiceVisuals()
    {
        var ui = Localization.Ui;
        Hint.Text = voiceState switch
        {
            VoiceState.Listening => ui.ListeningHint,
            VoiceState.Recognizing => ui.RecognizingHint,
            _ => ui.Hint
        };
        MicButton.ToolTip = voiceState == VoiceState.Idle ? ui.MicTooltip : ui.MicStopTooltip;
        switch (voiceState)
        {
            case VoiceState.Listening:
                MicChip.SetResourceReference(Border.BackgroundProperty, "MicListenBg");
                MicChip.SetResourceReference(Border.BorderBrushProperty, "MicListenBorder");
                MicGlyph.Stroke = MicListenGlyph;
                VoiceMeterHost.Visibility = Visibility.Visible;
                break;
            case VoiceState.Recognizing:
                MicChip.SetResourceReference(Border.BackgroundProperty, "ActiveEditorBg");
                MicChip.SetResourceReference(Border.BorderBrushProperty, "ActiveEditorBorder");
                MicGlyph.Stroke = MicBusyGlyph;
                VoiceMeterHost.Visibility = Visibility.Collapsed;
                VoiceMeterFill.Width = 0;
                break;
            default:
                MicChip.SetResourceReference(Border.BackgroundProperty, "KeycapBg");
                MicChip.SetResourceReference(Border.BorderBrushProperty, "KeycapBorder");
                MicGlyph.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "KeycapText");
                VoiceMeterHost.Visibility = Visibility.Collapsed;
                VoiceMeterFill.Width = 0;
                break;
        }
    }

    async Task ListenLoopAsync(CancellationTokenSource cts)
    {
        try
        {
            var wav = await VoiceCapture.RecordUtteranceAsync(cts.Token, level =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (voiceCts == cts && voiceState == VoiceState.Listening)
                        VoiceMeterFill.Width = Math.Max(4, VoiceMeterHost.ActualWidth * level);
                }));
            if (cts.IsCancellationRequested || wav == null || voiceCts != cts)
            {
                if (voiceCts == cts) StopListening();
                return;
            }
            SetVoiceState(VoiceState.Recognizing);
            var text = await Transcribe!(wav, cts.Token);
            if (cts.IsCancellationRequested || voiceCts != cts) return;
            StopListening();
            if (!string.IsNullOrWhiteSpace(text))
            {
                syncingQuery = true;
                try
                {
                    Query.Text = text;
                    Query.CaretIndex = text.Length;
                    Hint.Visibility = Visibility.Hidden;
                    ShortcutHint.Visibility = Visibility.Collapsed;
                }
                finally { syncingQuery = false; }
                Refresh();
            }
        }
        catch (OperationCanceledException)
        {
            if (voiceCts == cts) StopListening();
        }
        catch (Exception)
        {
            if (voiceCts == cts) StopListening();
        }
    }

    void QueryChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingQuery) return;
        StopListening();
        Hint.Visibility = Query.Text == "" ? Visibility.Visible : Visibility.Hidden;
        ShortcutHint.Visibility = Query.Text == "" ? Visibility.Visible : Visibility.Collapsed;
        CancelPrediction();
        Adjusting = false;
        Editor.Visibility = Error.Visibility = Visibility.Collapsed;
        pending = true;
        Results.IsHitTestVisible = false;
        if (Query.Text.Length <= 1 || Environment.TickCount64 - lastSearch >= 200)
        {
            Refresh();
            return;
        }
        timer.Stop();
        timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(200 - (Environment.TickCount64 - lastSearch), 1, 80));
        timer.Start();
    }

    internal void Refresh()
    {
        timer.Stop();
        CancelPrediction();
        lastSearch = Environment.TickCount64;
        hits = Search.FindScored(Query.Text);
        items = hits.Select(x => x.Item).ToArray();
        copiedVerbOverride = null;
        pending = false;
        Results.IsHitTestVisible = true;
        Error.Visibility = Visibility.Collapsed;
        Adjusting = false;
        UpdateSelection();

        bool waitingForModel = Predict != null && Search.NeedsModel(Query.Text, hits);
        if (items.Length == 0 && !waitingForModel && EnableWebFallback)
            ApplyWebFallback();

        RenderRows();

        if (waitingForModel)
        {
            prediction = new CancellationTokenSource();
            _ = SuggestAsync(Query.Text, hits, prediction.Token);
        }
    }

    void ApplyWebFallback()
    {
        var fallback = Search.BuildWebFallback(Query.Text);
        if (fallback == null) return;
        hits = [new SearchHit(fallback, 0.40)];
        items = [fallback];
        selected = 0;
        pinned = null;
    }

    void UpdateSelection()
    {
        selected = Array.FindIndex(items, x => x.Id == pinned);
        if (selected < 0 || Query.Text.Length == 0)
        {
            selected = 0;
            pinned = null;
        }
    }

    void CancelPrediction()
    {
        prediction?.Cancel();
        prediction?.Dispose();
        prediction = null;
    }

    async Task SuggestAsync(string text, SearchHit[] lexical, CancellationToken token)
    {
        var ml = await Predict!(text, token);
        if (token.IsCancellationRequested || Query.Text != text) return;
        var merged = ml.Length > 0 ? Search.Merge(lexical, ml) : lexical;
        if (merged.Length > 0)
        {
            hits = merged;
            items = merged.Select(x => x.Item).ToArray();
            UpdateSelection();
            RenderRows();
        }
        else if (EnableWebFallback)
        {
            ApplyWebFallback();
            RenderRows();
        }
    }

    void RenderRows()
    {
        Rule.Visibility = items.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Results.ItemsSource = items.Select((item, index) =>
        {
            bool isSelected = index == selected;
            string verb = isSelected && copiedVerbOverride != null
                ? copiedVerbOverride
                : isSelected && Adjusting && item.SupportsPercent
                    ? item.ApplyVerb
                    : item.Verb;
            return new Row(item, (ImageSource)FindResource(item.Icon), isSelected, verb);
        }).ToArray();
        Editor.Visibility = Visibility.Collapsed;
        if (items.Length > 0)
        {
            var current = items[selected];
            if (current.IsRelativePercent && current.Percent == null)
            {
                try
                {
                    current = current with { Percent = current.ResolveRelativePercent(ReadVolume()) };
                    items[selected] = current;
                }
                catch (Exception)
                {
                    ShowError(Localization.Ui.ErrorReadVolume);
                }
            }
            if (current.Percent is int level)
            {
                Volume.Value = level;
                Level.Text = $"{level} %";
                Editor.Visibility = Visibility.Visible;
            }
        }
    }

    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int percent = (int)e.NewValue;
        Level.Text = $"{percent} %";
        if (!Adjusting || Editor.Visibility != Visibility.Visible) return;
        items[selected] = items[selected] with { Percent = percent };
        if (items[selected].IsRelativePercent) return;
        syncingQuery = true;
        try
        {
            Query.Text = Regex.IsMatch(Query.Text, "[0-9]+")
                ? Regex.Replace(Query.Text, "[0-9]+", percent.ToString())
                : $"{Query.Text.Trim()} {percent}".Trim();
            Query.CaretIndex = Query.Text.Length;
        }
        finally { syncingQuery = false; }
    }

    void StartAdjusting(object sender, MouseButtonEventArgs e) => Adjusting = true;

    void Adjust()
    {
        if (items[selected].Percent == null)
        {
            try { items[selected] = items[selected] with { Percent = ReadVolume() }; }
            catch (Exception) { ShowError(Localization.Ui.ErrorReadVolume); return; }
            RenderRows();
        }
        Adjusting = true;
    }

    void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; return; }
        if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control && voiceAvailable)
        {
            e.Handled = true;
            if (voiceState == VoiceState.Idle) StartListening();
            else StopListening();
            return;
        }
        // Any intentional keystroke cancels auto-listening immediately so typing never clashes with voice.
        if (voiceState != VoiceState.Idle && e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.System))
            StopListening();
        if (Adjusting && e.Key == Key.Back)
        {
            e.Handled = true;
            BackspaceDigit();
            return;
        }
        if (e.Key is not (Key.Enter or Key.Up or Key.Down or Key.Tab or Key.Left or Key.Right)) return;
        if (e.Key is Key.Left or Key.Right && !Adjusting)
        {
            // When the slider is already visible and the caret is at the end of the query,
            // pressing Right enters adjustment mode immediately.
            if (e.Key == Key.Right && Editor.Visibility == Visibility.Visible && Query.CaretIndex == Query.Text.Length)
            {
                e.Handled = true;
                Adjust();
                Navigate(Key.Right, e.IsRepeat);
            }
            return;
        }
        e.Handled = true;
        Navigate(e.Key, e.IsRepeat);
    }

    void TextEntered(object sender, TextCompositionEventArgs e)
    {
        if (!Adjusting || Editor.Visibility != Visibility.Visible || string.IsNullOrEmpty(e.Text)) return;
        if (e.Text.All(char.IsDigit))
        {
            e.Handled = true;
            ApplyTypedDigits(e.Text);
        }
        else
        {
            // Typing non-digit text exits argument mode so the user can edit the query freely.
            Adjusting = false;
        }
    }

    internal void ApplyTypedDigits(string digits)
    {
        if (!Adjusting || Editor.Visibility != Visibility.Visible) return;
        foreach (char ch in digits)
        {
            if (!char.IsDigit(ch)) continue;
            string next = digitBuffer + ch;
            if (int.TryParse(next, out int val) && val <= 100)
            {
                digitBuffer = next;
                Volume.Value = val;
            }
            else
            {
                digitBuffer = ch.ToString();
                Volume.Value = ch - '0';
            }
        }
    }

    internal void BackspaceDigit()
    {
        if (!Adjusting || Editor.Visibility != Visibility.Visible) return;
        if (digitBuffer.Length == 0)
            digitBuffer = ((int)Volume.Value).ToString();
        digitBuffer = digitBuffer.Length > 1 ? digitBuffer[..^1] : "";
        Volume.Value = digitBuffer.Length > 0 && int.TryParse(digitBuffer, out int val) ? val : 0;
    }

    internal void Navigate(Key key, bool repeat = false)
    {
        if (pending) Refresh();
        if (items.Length == 0) return;

        if (key == Key.Enter)
        {
            if (!repeat) Confirm();
        }
        else if (key == Key.Tab && items[selected].SupportsPercent)
        {
            if (Adjusting) Adjusting = false;
            else Adjust();
        }
        else if (Adjusting)
        {
            digitBuffer = "";
            Volume.Value += (key is Key.Right or Key.Up ? 1 : -1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1);
        }
        else if (key is Key.Down or Key.Up)
        {
            // Pressing Up on an empty query at row 0 recalls the last executed command.
            if (key == Key.Up && Query.Text == "" && selected == 0 && UsageHistory.RecentQueries.Count > 0)
            {
                historyIndex = Math.Min(historyIndex + 1, UsageHistory.RecentQueries.Count - 1);
                var recalled = UsageHistory.RecentQueries[historyIndex];
                Query.Text = recalled;
                Query.CaretIndex = recalled.Length;
                Refresh();
                return;
            }
            if (items.Length == 1 && Editor.Visibility == Visibility.Visible)
            {
                Adjust();
                Volume.Value += (key == Key.Up ? 1 : -1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1);
                return;
            }
            selected = (selected + (key == Key.Down ? 1 : -1) + items.Length) % items.Length;
            pinned = items[selected].Id;
            Error.Visibility = Visibility.Collapsed;
            RenderRows();
        }
    }

    void RowClick(object sender, RoutedEventArgs e)
    {
        var row = (Row)((Button)sender).DataContext;
        int index = Array.FindIndex(items, x => x.Id == row.Item.Id);
        if (pending || index < 0) return;
        if (index != selected) Adjusting = false;
        selected = index;
        pinned = row.Item.Id;
        Confirm();
    }

    internal void Confirm()
    {
        if (pending) Refresh();
        if (items.Length == 0) return;
        var item = items[selected];
        if (item.SupportsPercent)
        {
            // Enter #1 enters argument adjustment mode when no explicit absolute value was typed.
            if (item.Percent == null || (item.IsRelativePercent && !Adjusting))
            {
                Adjust();
                return;
            }
            item = item with { Percent = (int)Volume.Value };
        }
        try
        {
            Execute(item);
            if (RecordUsageHistory)
                UsageHistory.Record(item, Query.Text);
            if (item.ShowsCopyFeedback && IsVisible)
            {
                copiedVerbOverride = Localization.Ui.CopiedLabel;
                RenderRows();
                bool restore = item.RestoreFocus;
                _ = DismissAfterCopyFlashAsync(restore);
            }
            else
            {
                Dismiss(item.RestoreFocus);
            }
        }
        catch (Exception)
        {
            ShowError(Localization.Ui.ErrorExecute);
        }
    }

    async Task DismissAfterCopyFlashAsync(bool restore)
    {
        await Task.Delay(300);
        copiedVerbOverride = null;
        Dismiss(restore);
    }

    internal void ShowError(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
