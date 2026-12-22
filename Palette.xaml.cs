using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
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

internal sealed class Row(Suggestion item, bool selected, string verb, double height) : INotifyPropertyChanged
{
    public Suggestion Item { get; private set; } = item;
    public string Art => Item.Id switch { Command.File => "File", Command.LaunchApp when AppIcon != null => "Program", _ => "Glyph" };
    public Geometry Glyph => GraphiteIcons.For(Item.Icon);
    public ImageSource? AppIcon => Item.Id == Command.LaunchApp && !string.IsNullOrEmpty(Item.Payload)
        ? RecentFiles.TryShellIcon(Item.Payload)
        : null;
    public FileTile? Tile => Item.Id == Command.File ? RecentFiles.Tile(Item.Payload!) : null;
    public string Stem => Item.Id == Command.File ? System.IO.Path.GetFileNameWithoutExtension(Item.Title) : Item.Title;
    public string Suffix => Item.Id == Command.File ? System.IO.Path.GetExtension(Item.Title) : "";
    /// <summary>Actions inside a file card are single lines.</summary>
    public string? Detail => Height < Palette.RowHeight ? null : Item.Subtitle ?? Item.Kind;
    public bool IsPinned => UsageHistory.IsPinned(Item);
    public string PinHint => (IsPinned ? Localization.Ui.Unpin : Localization.Ui.Pin) + "  ·  Ctrl + P";
    public bool Selected { get; private set; } = selected;
    public string Verb { get; private set; } = verb;
    public double Height { get; private set; } = height;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void Update(Suggestion next, bool isSelected, string nextVerb, double nextHeight)
    {
        Item = next;
        Selected = isSelected;
        Verb = nextVerb;
        Height = nextHeight;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }

    public void ArtLoaded() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Tile)));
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
        (item.Id, item.Id is Command.LaunchApp or Command.File ? item.Payload : null);
    bool syncingQuery;
    string digitBuffer = "";
    int historyIndex = -1;
    internal bool RecordUsageHistory = true;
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
    internal Func<CancellationToken, CaptureControl, Action<double>, Task<byte[]?>>? Record;
    internal Func<bool>? IsAutoListenEnabled { get; set; }
    internal Action? WarmUpVoice { get; set; }
    internal Action? OnPresent;
    internal bool EnableWebFallback = true;
    string? copiedVerbOverride;
    int copyGeneration;
    Command? repeated; // Switching back and forth in one opening counts as one use
    nint previous;
    EventHandler? reveal;
    internal Action<Suggestion> Execute = WindowsActions.Execute;
    internal Func<int> ReadVolume = WindowsActions.ReadVolume;
    internal Func<string?> OpenWith = () => ShortcutPresets.Default.FormatLabel(Localization.Ui); // Null means only the tray

    public Palette()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Refresh();
        Localization.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => Localization.LanguageChanged -= OnLanguageChanged;
        ApplyLanguage();
    }

    internal void ApplyLanguage()
    {
        var ui = Localization.Ui;
        UpdateVoiceVisuals();
        Lens.ToolTip = OpenWith() is { } label
            ? Localization.FormatTemplate(ui.ShortcutHint, label)
            : ui.TrayOnlyHint;
        EscapeButton.ToolTip = ui.HideTooltip;
        AutomationProperties.SetName(EscapeButton, ui.HideTooltip);
        AutomationProperties.SetName(Query, ui.QueryName);
        AutomationProperties.SetName(Volume, ui.VolumeName);
        Refresh();
    }

    void OnLanguageChanged() => Dispatcher.BeginInvoke(() => ApplyLanguage());

    internal void Present()
    {
        OnPresent?.Invoke();
        if (!IsVisible)
        {
            previous = GetForegroundWindow();
            var screen = System.Windows.Forms.Screen.FromHandle(previous);
            var area = screen.WorkingArea;
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            card = null;
            file = null;
            tab = HomeTab.Recent;
            repeated = null;
            SetQuery("");
            pinned = null;
            historyIndex = -1;
            RecentFiles.ForgetTiles();
            Refresh();
            RowsScroll.ScrollToTop();
            // Move to the destination monitor before using its DPI.
            SetWindowPos(hwnd, 0, area.Left + area.Width / 2, area.Top + area.Height / 4, 0, 0, 0x15);
            var scale = GetDpiForWindow(hwnd) / 96.0;
            Width = Math.Min(596, area.Width / scale);
            int top = Math.Clamp(area.Height - (int)(500 * scale), 0, area.Height / 4);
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
        if (!voiceAvailable || Transcribe == null || Record == null) return;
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
            _ => IdleHint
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
            var wav = await Record!(cts.Token, control, level =>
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
                if (Adjusting) card = null;
                SetQuery(text);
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

    /// <summary>Changes the text without starting a search. Call Refresh afterwards.</summary>
    void SetQuery(string text)
    {
        syncingQuery = true;
        try
        {
            Query.Text = text;
            Query.CaretIndex = text.Length;
            Hint.Visibility = text == "" ? Visibility.Visible : Visibility.Hidden;
        }
        finally { syncingQuery = false; }
    }

    void QueryChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingQuery) return;
        StopListening();
        Hint.Visibility = Query.Text == "" ? Visibility.Visible : Visibility.Hidden;
        CancelPrediction();
        bool leaving = Adjusting;
        if (leaving) card = null;
        Error.Visibility = Visibility.Collapsed;
        pending = true;
        Results.IsHitTestVisible = false;
        if (leaving || Categories.IsVisible || Query.Text.Length <= 1 || Environment.TickCount64 - lastSearch >= 200)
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
        lastSearch = Environment.TickCount64;
        bool search = card == null && !Home;
        var hits = search ? Search.FindScored(Query.Text) : [];
        items = file != null ? ActionCatalog.ForFile(file.FilePath, Query.Text)
            : Adjusting ? []
            : search ? hits.Select(x => x.Item).ToArray()
            : tab == HomeTab.Recent ? UsageHistory.Recent()
            : tab == HomeTab.Frequent ? UsageHistory.Frequent()
            : UsageHistory.Pinned();
        copiedVerbOverride = null;
        pending = false;
        var painted = Results.Items.Cast<Row>().Select(x => x.Item).ToArray();
        preview = [];
        Results.IsHitTestVisible = true;
        Error.Visibility = Visibility.Collapsed;
        UpdateSelection();
        UpdateHome();
        if (!search)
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
            Results.IsHitTestVisible = false;
        }
        else
        {
            if (items.Length == 0 && EnableWebFallback)
                ApplyWebFallback();
            answeredQuery = items.Length > 0 ? Query.Text : null;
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
        Results.IsHitTestVisible = true;
        preview = [];
        var merged = ml.Length > 0 ? Search.Merge(lexical, ml) : lexical;
        if (merged.Length > 0 && merged.SequenceEqual(lexical)) return;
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
        int volume = Array.FindIndex(shown, item => item.SupportsPercent);
        if (volume >= 0) shown[volume] = DescribeLevel(shown[volume]);
        Rule.Visibility = shown.Length == 0 && card == null && !Home ? Visibility.Collapsed : Visibility.Visible;
        while (Results.Items.Count > shown.Length)
            Results.Items.RemoveAt(Results.Items.Count - 1);
        for (int index = 0; index < shown.Length; index++)
        {
            var item = shown[index];
            bool isSelected = index == selected;
            string verb = isSelected && copiedVerbOverride != null ? copiedVerbOverride : file != null ? item.Kind : item.Verb;
            if (index < Results.Items.Count && Results.Items[index] is Row existing &&
                Identity(existing.Item) == Identity(item))
            {
                existing.Update(item, isSelected, verb, LineHeight);
                LoadArt(existing);
                continue;
            }
            var row = new Row(item, isSelected, verb, LineHeight);
            if (index == Results.Items.Count) Results.Items.Add(row);
            else Results.Items[index] = row;
            LoadArt(row);
        }
        MoveSelection();
        UpdateFooter();
    }

    // "Audio · 40 %", or "Audio · 40 → 50 %" when Enter changes the level.
    Suggestion DescribeLevel(Suggestion item)
    {
        try
        {
            int now = ReadVolume();
            if (item.IsRelativePercent) item = item with { Percent = item.ResolveRelativePercent(now) };
            return item with { Subtitle = $"{item.Kind} · {now}{(item.Percent is int next ? $" → {next}" : "")} %" };
        }
        catch (Exception) { return item; } // Confirm reports a device that cannot be read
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
        if (e.Key is not (Key.Enter or Key.Up or Key.Down or Key.Tab) && !(Adjusting && e.Key is (Key.Left or Key.Right))) return;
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
        if (!Adjusting || string.IsNullOrEmpty(e.Text)) return;
        if (e.Text.All(char.IsDigit))
        {
            e.Handled = true;
            ApplyTypedDigits(e.Text);
        }
        else
            CloseCard(restoreQuery: false); // Other text starts a new search
    }

    internal void Navigate(Key key, bool repeat = false)
    {
        if (pending) Refresh();
        if (Adjusting)
        {
            if (key == Key.Enter)
            {
                if (!repeat) Confirm();
            }
            else if (key != Key.Tab)
                Volume.Value += (key is Key.Right or Key.Up ? 1 : -1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1);
            return;
        }
        // Pressing Up on an empty query at row 0 recalls the last executed command.
        if (key == Key.Up && card == null && Query.Text == "" && selected == 0 && UsageHistory.RecentQueries.Count > 0)
        {
            historyIndex = Math.Min(historyIndex + 1, UsageHistory.RecentQueries.Count - 1);
            SetQuery(UsageHistory.RecentQueries[historyIndex]);
            Refresh();
            return;
        }
        if (items.Length == 0) return;

        if (key == Key.Enter)
        {
            if (!repeat) Confirm();
        }
        else if (key == Key.Tab)
        {
            if (!repeat && (items[selected].SupportsPercent || items[selected].OpensCard)) OpenItem(items[selected], adjust: true);
        }
        else if (key is Key.Down or Key.Up)
        {
            selected = (selected + (key == Key.Down ? 1 : -1) + items.Length) % items.Length;
            pinned = Identity(items[selected]);
            Error.Visibility = Visibility.Collapsed;
            RenderRows();
        }
    }

    void RowClick(object sender, RoutedEventArgs e)
    {
        var row = (Row)((Button)sender).DataContext;
        int index = Array.FindIndex(items, x => Identity(x) == Identity(row.Item));
        if (pending || index < 0) return;
        selected = index;
        pinned = Identity(row.Item);
        Confirm();
    }

    internal void Confirm()
    {
        if (pending) Refresh();
        if (Adjusting)
        {
            if (!typedLevel || ApplyLevel()) Dismiss();
        }
        else if (items.Length > 0) OpenItem(items[selected]);
    }

    /// <summary>Does what the row says: opens a card or runs the action. With adjust, a typed volume opens its card first.</summary>
    void OpenItem(Suggestion item, bool adjust = false)
    {
        if (item.OpensCard) { OpenFileCard(item); return; }
        if (!item.SupportsPercent || item is { IsRelativePercent: false, Percent: not null } && !adjust) { Run(item); return; }
        int now;
        try { now = ReadVolume(); }
        catch (Exception) { ShowError(Localization.Ui.ErrorReadVolume); return; }
        int level = item.IsRelativePercent ? item.ResolveRelativePercent(now) : item.Percent ?? now;
        OpenVolumeCard(item, level, typed: level != now);
        // Enter on "louder" applies it and leaves the slider open for more.
        if (item.IsRelativePercent && !adjust) ApplyLevel();
    }

    void Run(Suggestion item)
    {
        try
        {
            if (item.Id is Command.CopyFile or Command.OpenFile or Command.RevealFile && !RecentFiles.Available(item.Payload!))
            {
                ShowError(Localization.Ui.MissingFile);
                return;
            }
            Execute(item);
            if (RecordUsageHistory && !(item.StaysOpen && repeated == item.Id)) UsageHistory.Record(item, file == null ? Query.Text : "");
            if (item.StaysOpen)
            {
                repeated = item.Id;
                Error.Visibility = Visibility.Collapsed;
                return;
            }
            if (item.ShowsCopyFeedback && IsVisible)
            {
                copiedVerbOverride = Localization.Ui.CopiedLabel;
                RenderRows();
                _ = DismissAfterCopyFlashAsync(item.RestoreFocus);
            }
            else Dismiss(item.RestoreFocus);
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
