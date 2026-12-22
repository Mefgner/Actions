using System;
using System.ComponentModel;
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

internal sealed class Row(Suggestion item, bool selected, string verb) : INotifyPropertyChanged
{
    public Suggestion Item { get; private set; } = item;
    public Geometry Glyph => GraphiteIcons.For(Item.Icon);
    public ImageSource? AppIcon => Item.Id == Command.LaunchApp && !string.IsNullOrEmpty(Item.Payload)
        ? RecentFiles.TryShellIcon(Item.Payload)
        : null;
    public bool CanPin => UsageHistory.CanPin(Item);
    public bool IsPinned => CanPin && UsageHistory.IsPinned(Item.Id);
    public string PinHint => (IsPinned ? Localization.Ui.Unpin : Localization.Ui.Pin) + "  ·  Ctrl+P";
    public bool Selected { get; private set; } = selected;
    public string Verb { get; private set; } = verb;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(Suggestion next, bool isSelected, string nextVerb)
    {
        Item = next;
        Selected = isSelected;
        Verb = nextVerb;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}

internal enum VoiceState { Idle, Listening, Recognizing }

/// <summary>The palette window: input, debounced search, adjustment, voice states and confirmation.</summary>
public partial class Palette : Window
{
    static readonly Brush CaretBrushActive = new SolidColorBrush(Color.FromRgb(0xFE, 0x57, 0x22));

    readonly DispatcherTimer timer = new();
    long lastSearch;
    string? answeredQuery; // The query whose results are painted now
    Suggestion[] items = [];
    // Rows painted while the model runs. They keep the layout still and can never execute.
    Suggestion[] preview = [];
    Suggestion[] Shown => items.Length > 0 ? items : preview;
    int selected;
    (Command, string?)? pinned;
    static (Command, string?) Identity(Suggestion item) =>
        (item.Id, item.Id == Command.LaunchApp ? item.Payload : null);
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
    CaptureControl? capture;
    const int HoldMs = 350; // A longer press records until release, a shorter one toggles
    bool talkPressed;
    bool talkStarted;
    bool talkKeyDown;
    long talkPressedAt;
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
    internal Func<CancellationToken, CaptureControl, Action<double>, Task<byte[]?>> Record = VoiceCapture.RecordUtteranceAsync;
    internal Func<bool>? IsAutoListenEnabled;
    internal Action? WarmUpVoice;
    internal Action? OnPresent;
    internal bool EnableWebFallback = true;
    string? copiedVerbOverride;
    int copyGeneration;
    nint previous;
    EventHandler? reveal;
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
        Lens.ToolTip = registered
            ? Localization.FormatTemplate(ui.ShortcutHint, activeShortcut.FormatLabel(ui))
            : ui.TrayOnlyHint;
        EscapeButton.ToolTip = ui.HideTooltip;
        AutomationProperties.SetName(EscapeButton, ui.HideTooltip);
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
            file = null;
            showRecent = false;
            FocusTile(-1);
            ResetRailScroll();
            Query.Clear();
            pinned = null;
            historyIndex = -1;
            Refresh();
            // Move to the destination monitor before using its DPI.
            SetWindowPos(hwnd, 0, area.Left + area.Width / 2, area.Top + area.Height / 4, 0, 0, 0x15);
            var scale = GetDpiForWindow(hwnd) / 96.0;
            Width = Math.Min(596, area.Width / scale);
            int top = Math.Clamp(area.Height - (int)(450 * scale), 0, area.Height / 4);
            SetWindowPos(hwnd, 0, area.Left + (area.Width - (int)(Width * scale)) / 2,
                area.Top + top, 0, 0, 0x15);
            bool animate = ShowActivated && Opacity > 0 && SystemParameters.ClientAreaAnimation;
            if (animate)
            {
                // The finished fade still holds the property, so a plain assignment has no effect.
                BeginAnimation(OpacityProperty, null);
                Opacity = 0.01;
            }
            Cloak(hwnd, true);
            Show();
            RevealWhenPainted(hwnd, animate);
            if (ShowActivated) _ = LoadFilesAsync();
            if (ShowActivated) SetForegroundWindow(hwnd);
        }
        if (ShowActivated)
        {
            Activate();
            Keyboard.Focus(Query);
        }
        if (voiceAvailable && Transcribe != null && IsAutoListenEnabled?.Invoke() == true && Query.Text == "")
            StartListening(manual: false);
    }

    /// <summary>
    /// Windows shows the picture from the last session until WPF paints a new one.
    /// Keep the window cloaked until then. It already has focus and receives typing.
    /// </summary>
    void RevealWhenPainted(nint hwnd, bool animate)
    {
        CancelReveal();
        int frames = 0;
        reveal = (_, _) =>
        {
            // The render thread presents a frame after this event, so wait for the ones that follow.
            if (++frames < 3) return;
            CancelReveal();
            Cloak(hwnd, false);
            if (!animate) return;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.01, 1.0, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        };
        CompositionTarget.Rendering += reveal;
    }

    void CancelReveal()
    {
        if (reveal != null) CompositionTarget.Rendering -= reveal;
        reveal = null;
    }

    static void Cloak(nint hwnd, bool on)
    {
        int value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 13, ref value, sizeof(int));
    }

    internal void Dismiss(bool restore = true)
    {
        copyGeneration++;
        loadingFiles?.Cancel();
        loadingFiles = null;
        timer.Stop();
        CancelPrediction();
        StopListening();
        talkPressed = talkKeyDown = false;
        if (!IsVisible) return;
        CancelReveal();
        Hide();
        if (restore && previous != 0) SetForegroundWindow(previous);
    }

    void OnDeactivated(object sender, EventArgs e) => Dismiss(false);
    void EscapeClick(object sender, RoutedEventArgs e) => Dismiss();

    void MicPressed(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        MicButton.CaptureMouse();
        PressTalk(Environment.TickCount64);
    }

    void MicReleased(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        MicButton.ReleaseMouseCapture();
    }

    void MicCaptureLost(object sender, MouseEventArgs e) => ReleaseTalk(Environment.TickCount64);

    /// <summary>Handles keyboard and accessibility activation. Mouse presses are handled above.</summary>
    void MicClick(object sender, RoutedEventArgs e)
    {
        PressTalk(0);
        ReleaseTalk(0);
    }

    /// <summary>Starts a manual recording, or takes over the current one so that release finishes it.</summary>
    internal void PressTalk(long now)
    {
        if (talkPressed || !voiceAvailable) return;
        talkPressed = true;
        talkPressedAt = now;
        talkStarted = voiceState != VoiceState.Listening;
        if (talkStarted) StartListening(manual: true);
        else
        {
            capture?.TakeOver();
            UpdateVoiceVisuals();
        }
    }

    internal void ReleaseTalk(long now)
    {
        if (!talkPressed) return;
        talkPressed = false;
        if (!talkStarted || now - talkPressedAt >= HoldMs) FinishListening();
    }

    void FinishListening()
    {
        if (voiceState != VoiceState.Listening) return;
        capture?.Finish();
        SetVoiceState(VoiceState.Recognizing);
    }

    void StartListening(bool manual)
    {
        if (!voiceAvailable || Transcribe == null) return;
        StopListening();
        var cts = new CancellationTokenSource();
        voiceCts = cts;
        capture = new CaptureControl(manual);
        SetVoiceState(VoiceState.Listening);
        WarmUpVoice?.Invoke();
        _ = ListenLoopAsync(cts, capture);
    }

    internal void StopListening()
    {
        if (voiceCts != null)
        {
            voiceCts.Cancel();
            voiceCts.Dispose();
            voiceCts = null;
            capture = null;
        }
        if (voiceState != VoiceState.Idle)
            SetVoiceState(VoiceState.Idle);
    }

    internal void SetVoiceState(VoiceState state)
    {
        voiceState = state;
        UpdateVoiceVisuals();
    }

    void UpdateVoiceVisuals()
    {
        var ui = Localization.Ui;
        Hint.Text = voiceState switch
        {
            VoiceState.Listening => capture?.Manual == true ? ui.ManualListeningHint : ui.ListeningHint,
            VoiceState.Recognizing => ui.RecognizingHint,
            _ => file == null ? ui.Hint : ui.ActionHint
        };
        MicButton.ToolTip = voiceState == VoiceState.Idle ? ui.MicTooltip : ui.MicStopTooltip;
        AutomationProperties.SetName(MicButton, (string)MicButton.ToolTip);
        bool active = voiceState != VoiceState.Idle;
        MicLabel.Text = ui.VoiceLabel;
        MicLabel.Visibility = MicGlyph.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        Wave.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        MicButton.SetResourceReference(BackgroundProperty, active ? "MicListenBg" : "QuietControl");
        bool animate = SystemParameters.ClientAreaAnimation && IsVisible;
        WaveScale.ScaleY = active && animate ? .6 : 1;
    }

    async Task ListenLoopAsync(CancellationTokenSource cts, CaptureControl control)
    {
        try
        {
            var wav = await Record(cts.Token, control, level =>
                Dispatcher.BeginInvoke(() =>
                {
                    if (voiceCts == cts && voiceState == VoiceState.Listening)
                        WaveScale.ScaleY = SystemParameters.ClientAreaAnimation ? .35 + Math.Min(.8, level * 2) : 1;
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
                    FocusTile(-1);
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
        if (Query.Text.Length != 0) FocusTile(-1);
        CancelPrediction();
        Adjusting = false;
        Error.Visibility = Visibility.Collapsed;
        pending = true;
        Results.IsHitTestVisible = Editor.IsHitTestVisible = false;
        if (Shelf.IsVisible || Query.Text.Length <= 1 || Environment.TickCount64 - lastSearch >= 200)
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
        copyGeneration++;
        timer.Stop();
        CancelPrediction();
        Adjusting = false;
        lastSearch = Environment.TickCount64;
        bool recent = Home && showRecent;
        var hits = file == null && !recent ? Search.FindScored(Query.Text) : Array.Empty<SearchHit>();
        items = recent ? UsageHistory.RecentCommands() :
            file != null ? ActionCatalog.ForFile(file.FilePath, Query.Text) : hits.Select(x => x.Item).ToArray();
        copiedVerbOverride = null;
        pending = false;
        var painted = Results.Items.Cast<Row>().Select(x => x.Item).ToArray();
        preview = [];
        Results.IsHitTestVisible = Editor.IsHitTestVisible = true;
        Error.Visibility = Visibility.Collapsed;
        UpdateSelection();
        UpdateHome();
        if (recent || file != null)
        {
            answeredQuery = null;
            RenderRows();
            if (file != null && items.Length == 0) ShowError(Localization.Ui.NoFileMatch);
            return;
        }

        bool waitingForModel = Predict != null && Search.NeedsModel(Query.Text, hits);
        if (items.Length == 0 && waitingForModel)
        {
            // Keep the last answer through nearby edits, otherwise show the search row.
            // The model answers in place, without an empty frame in between.
            if (answeredQuery != null && painted is not [{ Id: Command.WebSearch }] &&
                (Query.Text.StartsWith(answeredQuery, StringComparison.OrdinalIgnoreCase) ||
                 answeredQuery.StartsWith(Query.Text, StringComparison.OrdinalIgnoreCase)))
                preview = painted;
            else
            {
                answeredQuery = null;
                if (EnableWebFallback && Search.BuildWebFallback(Query.Text) is { } web) preview = [web];
            }
            Results.IsHitTestVisible = Editor.IsHitTestVisible = false;
        }
        else
        {
            if (items.Length == 0 && EnableWebFallback)
                ApplyWebFallback();
            answeredQuery = items.Length > 0 && !Home ? Query.Text : null;
        }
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
        items = [fallback];
        selected = 0;
        pinned = null;
    }

    void UpdateSelection()
    {
        selected = Array.FindIndex(items, x => Identity(x) == pinned);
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
        Results.IsHitTestVisible = Editor.IsHitTestVisible = true;
        preview = [];
        var merged = ml.Length > 0 ? Search.Merge(lexical, ml) : lexical;
        if (merged.Length > 0 && (Adjusting || merged.SequenceEqual(lexical))) return;
        items = merged.Select(x => x.Item).ToArray();
        UpdateSelection();
        if (items.Length == 0 && EnableWebFallback)
            ApplyWebFallback();
        answeredQuery = items.Length > 0 ? text : null;
        RenderRows();
    }

    void RenderRows()
    {
        var shown = Shown;
        Rule.Visibility = shown.Length == 0 && file == null && !Home ? Visibility.Collapsed : Visibility.Visible;
        MoveSelection();
        while (Results.Items.Count > shown.Length)
            Results.Items.RemoveAt(Results.Items.Count - 1);
        for (int index = 0; index < shown.Length; index++)
        {
            var item = shown[index];
            bool isSelected = index == selected && tileIndex < 0;
            string verb = isSelected && copiedVerbOverride != null
                ? copiedVerbOverride
                : isSelected && Adjusting && item.SupportsPercent
                    ? item.ApplyVerb
                    : item.Verb;
            if (index < Results.Items.Count && Results.Items[index] is Row existing &&
                Identity(existing.Item) == Identity(item))
            {
                existing.Update(item, isSelected, verb);
                continue;
            }
            var row = new Row(item, isSelected, verb);
            if (index == Results.Items.Count) Results.Items.Add(row);
            else Results.Items[index] = row;
        }
        Editor.Visibility = Visibility.Collapsed;
        if (shown.Length > 0)
        {
            var current = shown[selected];
            if (current.IsRelativePercent && current.Percent == null)
            {
                try
                {
                    current = current with { Percent = current.ResolveRelativePercent(ReadVolume()) };
                    shown[selected] = current;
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
        UpdateFooter();
    }

    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int percent = (int)e.NewValue;
        Level.Text = $"{percent} %";
        if (!Adjusting || Editor.Visibility != Visibility.Visible) return;
        items[selected] = items[selected] with { Percent = percent };
        UpdateFooter();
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
        // Enter ends a manual recording. It must not run the highlighted command before the words arrive.
        if (e.Key == Key.Enter && voiceState != VoiceState.Idle && capture?.Manual == true)
        {
            e.Handled = true;
            if (!e.IsRepeat) FinishListening();
            return;
        }
        // Releasing Ctrl before M leaves a repeating M that must not be typed.
        if (e.Key == Key.M && e.IsRepeat && (talkKeyDown || Keyboard.Modifiers == ModifierKeys.Control)) { e.Handled = true; return; }
        if (HandleHomeKey(e)) { StopListening(); e.Handled = true; return; }
        if (e.Key == Key.Escape) { Dismiss(); e.Handled = true; return; }
        if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.Control && voiceAvailable)
        {
            e.Handled = true;
            talkKeyDown = true;
            PressTalk(Environment.TickCount64);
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
                if (pending) Refresh();
                if (items.Length == 0 || Editor.Visibility != Visibility.Visible) return;
                Adjust();
                Navigate(Key.Right, e.IsRepeat);
            }
            return;
        }
        e.Handled = true;
        Navigate(e.Key, e.IsRepeat);
    }

    void KeyReleased(object sender, KeyEventArgs e)
    {
        if (!talkKeyDown) return;
        if (e.Key is Key.M or Key.LeftCtrl or Key.RightCtrl) ReleaseTalk(Environment.TickCount64);
        if (e.Key == Key.M) talkKeyDown = false;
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
            pinned = Identity(items[selected]);
            Error.Visibility = Visibility.Collapsed;
            RenderRows();
        }
    }

    void RowClick(object sender, RoutedEventArgs e)
    {
        FocusTile(-1);
        var row = (Row)((Button)sender).DataContext;
        int index = Array.FindIndex(items, x => Identity(x) == Identity(row.Item));
        if (pending || index < 0) return;
        if (index != selected) Adjusting = false;
        selected = index;
        pinned = Identity(row.Item);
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
            if (file != null && !RecentFiles.Available(file.FilePath))
            {
                ShowError(Localization.Ui.MissingFile);
                return;
            }
            Execute(item);
            if (file == null && RecordUsageHistory)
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
        int generation = ++copyGeneration;
        await Task.Delay(300);
        if (generation != copyGeneration) return;
        copiedVerbOverride = null;
        Dismiss(restore);
    }

    internal void ShowError(string message)
    {
        Error.Text = message;
        Error.Visibility = Visibility.Visible;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
