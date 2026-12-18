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
using System.Windows.Threading;

namespace Actions;

internal record Row(Suggestion Item, ImageSource Image, bool Selected);

public partial class Palette : Window
{
    readonly DispatcherTimer timer = new();
    long lastSearch;
    SearchHit[] hits = [];
    Suggestion[] items = [];
    int selected;
    Command? pinned;
    bool editing;
    bool syncingQuery;
    bool Adjusting
    {
        get => editing;
        set
        {
            editing = value;
            EditHint.Text = value ? "←  ±1  →" : "Tab  ·  ← →";
            EditHint.Foreground = value ? Level.Foreground : Brushes.SlateGray;
            EditHint.FontWeight = value ? FontWeights.SemiBold : FontWeights.Normal;
            Query.CaretBrush = value ? Brushes.Transparent : Brushes.OrangeRed;
        }
    }
    bool pending;
    CancellationTokenSource? prediction;
    internal Func<string, CancellationToken, Task<ModelPrediction[]>>? Predict;
    internal Action? OnPresent;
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
        Hint.Text = ui.Hint;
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
            Refresh();
            // Move to the destination monitor before using its DPI.
            SetWindowPos(hwnd, 0, area.Left + area.Width / 2, area.Top + area.Height / 4, 0, 0, 0x15);
            var scale = GetDpiForWindow(hwnd) / 96.0;
            Width = Math.Min(628, area.Width / scale);
            SetWindowPos(hwnd, 0, area.Left + (area.Width - (int)(Width * scale)) / 2,
                area.Top + area.Height / 4, 0, 0, 0x15);
            Show();
            if (ShowActivated) SetForegroundWindow(hwnd);
        }
        if (ShowActivated)
        {
            Activate();
            Keyboard.Focus(Query);
        }
    }

    internal void Dismiss(bool restore = true)
    {
        timer.Stop();
        CancelPrediction();
        if (!IsVisible) return;
        Hide();
        if (restore && previous != 0) SetForegroundWindow(previous);
    }

    void OnDeactivated(object sender, EventArgs e) => Dismiss(false);
    void EscapeClick(object sender, RoutedEventArgs e) => Dismiss();

    void QueryChanged(object sender, TextChangedEventArgs e)
    {
        if (syncingQuery) return;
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
        pending = false;
        Results.IsHitTestVisible = true;
        Error.Visibility = Visibility.Collapsed;
        Adjusting = false;
        UpdateSelection();
        RenderRows();

        if (Predict != null && Search.NeedsModel(Query.Text, hits))
        {
            prediction = new CancellationTokenSource();
            _ = SuggestAsync(Query.Text, hits, prediction.Token);
        }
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
        if (token.IsCancellationRequested || ml.Length == 0 || Query.Text != text) return;
        var merged = Search.Merge(lexical, ml);
        if (merged.Length == 0) return;
        hits = merged;
        items = merged.Select(x => x.Item).ToArray();
        UpdateSelection();
        RenderRows();
    }

    void RenderRows()
    {
        Rule.Visibility = items.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Results.ItemsSource = items.Select((item, index) =>
            new Row(item, (ImageSource)FindResource(item.Icon), index == selected)).ToArray();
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
        if (e.Key is not (Key.Enter or Key.Up or Key.Down or Key.Tab or Key.Left or Key.Right)) return;
        if (e.Key is Key.Left or Key.Right && !Adjusting) return;
        e.Handled = true;
        Navigate(e.Key, e.IsRepeat);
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
            Volume.Value += (key is Key.Right or Key.Up ? 1 : -1) * (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 5 : 1);
        }
        else if (key is Key.Down or Key.Up)
        {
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
            if (item.Percent == null) { Adjust(); return; }
            item = item with { Percent = (int)Volume.Value };
        }
        try
        {
            Execute(item);
            Dismiss(item.RestoreFocus);
        }
        catch (Exception)
        {
            ShowError(Localization.Ui.ErrorExecute);
        }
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
