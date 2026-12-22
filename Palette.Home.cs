using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Actions;

internal enum HomeTab { Recent, Frequent, Pinned }

/// <summary>The palette's sections, the opened card of a file or the volume, pins, dragging and the footer.</summary>
/// <remarks>
/// An opened file limits suggestions to its own actions. Its path is never sent to the model.
/// Rows and the input stay in place. Motion only shows where a selected thing went.
/// </remarks>
public partial class Palette
{
    internal const double RowHeight = 56;
    internal const double ActionHeight = 46;

    HomeTab tab;
    FileTile? file;
    Suggestion? card; // The opened file or volume
    string returnQuery = ""; // What Esc brings back after a card
    bool typedLevel; // Digits wait for Enter, because 100 passes through 1 and 10
    bool levelRecorded;
    bool showKeys;
    CancellationTokenSource? loadingFiles;
    long filesLoaded;

    bool Adjusting => card != null && file == null;
    bool Home => card == null && string.IsNullOrWhiteSpace(Query.Text);
    double LineHeight => file == null ? RowHeight : ActionHeight;

    internal async Task LoadFilesAsync()
    {
        if (!UserSettings.ShowFiles)
        {
            filesLoaded = 0;
            ApplyFiles([]);
            return;
        }
        if (loadingFiles != null || (filesLoaded != 0 && Environment.TickCount64 - filesLoaded < 2500)) return;
        using var cts = new CancellationTokenSource();
        loadingFiles = cts;
        try
        {
            var found = await Task.Run(() => RecentFiles.Scan(cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            filesLoaded = Environment.TickCount64;
            ApplyFiles(found);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { }
        finally { if (loadingFiles == cts) loadingFiles = null; }
    }

    internal void ApplyFiles(IndexedFile[] found)
    {
        if (found.SequenceEqual(FileIndex.All)) return;
        FileIndex.Set(found);
        if (card != null || pending) return;
        // Keep the rows still while someone is choosing among them.
        if (Home && (selected > 0 || Results.IsMouseOver)) return;
        Refresh();
    }

    void UpdateHome()
    {
        var ui = Localization.Ui;
        Categories.Visibility = Home ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (button, section, text) in new[]
        {
            (RecentTab, HomeTab.Recent, ui.RecentActions), (FrequentTab, HomeTab.Frequent, ui.FrequentActions),
            (PinnedTab, HomeTab.Pinned, ui.PinnedActions)
        })
        {
            button.Content = text;
            button.Tag = tab == section ? "Active" : null;
        }
        bool empty = Home && items.Length == 0;
        EmptyHome.Text = tab == HomeTab.Pinned ? ui.NoPins : ui.NoRecent;
        EmptyHome.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RowsScroll.Visibility = empty || Adjusting ? Visibility.Collapsed : Visibility.Visible;
        // The same height in every section, so that the footer does not jump.
        RowsHost.MinHeight = Home ? UsageHistory.HomeRows * RowHeight : 0;
        RowsHost.Margin = new Thickness(0, Home || Adjusting ? 0 : 6, 0, file != null ? 6 : 0);
        Lens.Visibility = card == null ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = Hero.Visibility = card == null ? Visibility.Collapsed : Visibility.Visible;
        BackButton.ToolTip = ui.BackLabel;
        AutomationProperties.SetName(BackButton, ui.BackLabel);
        Editor.Visibility = Adjusting ? Visibility.Visible : Visibility.Collapsed;
        Query.CaretBrush = Adjusting ? Brushes.Transparent : CaretBrushActive;
        if (voiceState == VoiceState.Idle) Hint.Text = IdleHint;
        UpdateHero();
    }

    string IdleHint => file != null ? Localization.Ui.FileHint : Adjusting ? Localization.Ui.VolumeHint : Localization.Ui.Hint;

    void UpdateHero()
    {
        if (card == null) { Hero.DataContext = null; return; }
        if (Hero.DataContext is Row row && Identity(row.Item) == Identity(card)) row.Update(card, false, "", RowHeight);
        else Hero.DataContext = row = new Row(card, false, "", RowHeight);
        LoadArt(row);
    }

    void CategoryClick(object sender, RoutedEventArgs e) =>
        SelectCategory(sender == PinnedTab ? HomeTab.Pinned : sender == FrequentTab ? HomeTab.Frequent : HomeTab.Recent);

    internal void SelectCategory(HomeTab next)
    {
        if (!Home) return;
        StopListening();
        tab = next;
        pinned = null;
        Refresh();
        Query.Focus();
    }

    void ToggleFooter(object sender, RoutedEventArgs e)
    {
        showKeys = !showKeys;
        UpdateFooter();
    }

    void UpdateFooter()
    {
        var ui = Localization.Ui;
        Footer.Visibility = Adjusting || Home || Shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Footer.Visibility != Visibility.Visible) return;
        string hint = "", keys;
        if (Adjusting)
        {
            hint = typedLevel ? Localization.FormatTemplate(ui.VolumeEffect, ((int)Volume.Value).ToString()) : ui.VolumeLive;
            keys = $"← →  {ui.AdjustLabel}       Enter  {(typedLevel ? card!.ApplyVerb : ui.DoneLabel)}       Esc  {ui.BackLabel}";
        }
        else if (Shown.Length == 0)
            keys = $"Tab  {ui.SectionsLabel}       Esc  {ui.CloseLabel}";
        else
        {
            var item = Shown[selected];
            hint = item.Percent is int percent && item.SupportsPercent
                ? Localization.FormatTemplate(ui.VolumeEffect, percent.ToString()) : item.Effect;
            string pin = UsageHistory.CanPin(item) && file == null
                ? $"       Ctrl + P  {(UsageHistory.IsPinned(item) ? ui.Unpin : ui.Pin)}" : "";
            keys = Home
                ? $"↑ ↓  {ui.SelectLabel}       Tab  {ui.SectionsLabel}{pin}"
                : $"↑ ↓  {ui.SelectLabel}       Enter  {item.Verb}{pin}       Esc  {(file == null ? ui.CloseLabel : ui.BackLabel)}";
        }
        bool keyboard = showKeys || string.IsNullOrEmpty(hint);
        EffectText.Text = hint;
        KeyHints.Text = keys;
        KeyHints.Visibility = InfoGlyph.Visibility = keyboard ? Visibility.Visible : Visibility.Collapsed;
        EffectPanel.Visibility = KeyboardGlyph.Visibility = keyboard ? Visibility.Collapsed : Visibility.Visible;
        FooterButton.Visibility = string.IsNullOrEmpty(hint) ? Visibility.Collapsed : Visibility.Visible;
        FooterButton.ToolTip = keyboard ? ui.ShowEffect : ui.ShowKeys;
        AutomationProperties.SetName(FooterButton, (string)FooterButton.ToolTip);
    }

    // Cards

    /// <summary>Shows a file with its own actions.</summary>
    internal void OpenFileCard(Suggestion item)
    {
        if (!RecentFiles.Available(item.Payload!)) { ShowError(Localization.Ui.MissingFile); return; }
        var from = RowPosition();
        OpenCard(item, RecentFiles.Tile(item.Payload!));
        Travel(from);
    }

    /// <summary>Shows the volume. A move of the slider applies at once, a typed number waits for Enter.</summary>
    void OpenVolumeCard(Suggestion item, int level, bool typed)
    {
        var from = RowPosition();
        SetLevel(level);
        typedLevel = typed;
        levelRecorded = false;
        OpenCard(item with { Percent = null, Delta = null, Subtitle = null }, null);
        Travel(from);
    }

    void OpenCard(Suggestion item, FileTile? opened)
    {
        StopListening();
        returnQuery = Adjusting || item.SupportsPercent ? "" : Query.Text;
        card = item;
        file = opened;
        digitBuffer = "";
        pinned = null;
        SetQuery("");
        Refresh();
        Query.Focus();
    }

    internal void CloseCard(bool restoreQuery = true)
    {
        if (card == null) return;
        StopListening();
        var opened = Identity(card);
        card = null;
        file = null;
        SetQuery(restoreQuery ? returnQuery : "");
        pinned = opened;
        Refresh();
        int index = Array.FindIndex(items, item => Identity(item) == opened);
        if (index > 0) { selected = index; RenderRows(); }
        Query.Focus();
    }

    void BackClick(object sender, RoutedEventArgs e) => CloseCard();

    double? RowPosition() =>
        IsVisible && RowsScroll.IsVisible && Results.ItemContainerGenerator.ContainerFromIndex(selected) is FrameworkElement row
            ? row.TranslatePoint(new Point(), Frame).Y : null;

    // The chosen row travels to the top of the card.
    void Travel(double? from)
    {
        if (from is not double start || !SystemParameters.ClientAreaAnimation) return;
        Frame.UpdateLayout();
        double distance = start - Hero.TranslatePoint(new Point(), Frame).Y;
        if (Math.Abs(distance) < 1) return;
        HeroOffset.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
    }

    // Volume

    void SetLevel(int level)
    {
        settingLevel = true;
        try { Volume.Value = level; }
        finally { settingLevel = false; }
        Level.Text = $"{(int)Volume.Value} %";
    }

    bool settingLevel;

    void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (settingLevel || !Adjusting) return;
        typedLevel = false;
        digitBuffer = "";
        Level.Text = $"{(int)e.NewValue} %";
        ApplyLevel();
        UpdateHero();
        UpdateFooter();
    }

    bool ApplyLevel()
    {
        try
        {
            Execute(card! with { Percent = (int)Volume.Value });
            if (!levelRecorded && RecordUsageHistory) UsageHistory.Record(card!, "");
            levelRecorded = true;
            typedLevel = false;
            Error.Visibility = Visibility.Collapsed;
            return true;
        }
        catch (Exception)
        {
            ShowError(Localization.Ui.ErrorExecute);
            return false;
        }
    }

    internal void ApplyTypedDigits(string digits)
    {
        if (!Adjusting) return;
        foreach (char ch in digits)
        {
            if (!char.IsDigit(ch)) continue;
            string next = digitBuffer + ch;
            digitBuffer = int.TryParse(next, out int level) && level <= 100 ? next : ch.ToString();
        }
        ShowTypedLevel();
    }

    internal void BackspaceDigit()
    {
        if (!Adjusting) return;
        if (digitBuffer.Length == 0) digitBuffer = ((int)Volume.Value).ToString();
        digitBuffer = digitBuffer[..^1];
        ShowTypedLevel();
    }

    void ShowTypedLevel()
    {
        SetLevel(int.TryParse(digitBuffer, out int level) ? level : 0);
        typedLevel = true;
        UpdateHero();
        UpdateFooter();
    }

    // Keyboard

    bool HandleHomeKey(KeyEventArgs e)
    {
        bool plain = Keyboard.Modifiers == ModifierKeys.None;
        if (e.Key == Key.Tab && Home && (Keyboard.Modifiers & (ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
        {
            int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 2 : 1;
            if (!e.IsRepeat) SelectCategory((HomeTab)(((int)tab + step) % 3));
            return true;
        }
        if (e.Key == Key.F1 && Footer.Visibility == Visibility.Visible)
        {
            if (!e.IsRepeat) ToggleFooter(this, e);
            return true;
        }
        if ((e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) && card == null &&
            items.Length > 0 && Results.ItemContainerGenerator.ContainerFromIndex(selected) is FrameworkElement row)
        {
            OpenRowMenu(items[selected], row, false);
            return true;
        }
        if (card != null && (e.Key == Key.Escape || e.Key == Key.Back && file != null && Query.Text.Length == 0))
        {
            if (!e.IsRepeat || e.Key == Key.Escape) CloseCard();
            return true;
        }
        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (pending) Refresh();
            if (!e.IsRepeat && (card ?? items.ElementAtOrDefault(selected)) is { } item) TogglePin(item);
            return true;
        }
        // At the end of the text the right arrow opens the selected file or volume.
        if (e.Key == Key.Right && plain && card == null && Query.CaretIndex == Query.Text.Length && Query.SelectionLength == 0)
        {
            if (pending) Refresh();
            if (items.ElementAtOrDefault(selected) is not { } item || !item.OpensCard && !item.SupportsPercent) return false;
            if (!e.IsRepeat) OpenItem(item, adjust: true);
            return true;
        }
        return false;
    }

    // Pins, menus and dragging

    void PinClick(object sender, RoutedEventArgs e) => TogglePin(card!);

    internal void TogglePin(Suggestion item)
    {
        if (!UsageHistory.CanPin(item)) return;
        if (!UsageHistory.TogglePin(item)) { ShowError(Localization.Ui.PinFull); return; }
        if (card != null) { UpdateHero(); UpdateFooter(); }
        else if (Home) Refresh();
        else UpdateFooter();
    }

    void RowRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (card == null && !pending && ((FrameworkElement)sender).DataContext is Row row && Array.IndexOf(items, row.Item) >= 0)
            OpenRowMenu(row.Item, (FrameworkElement)sender, true);
    }

    void OpenRowMenu(Suggestion item, FrameworkElement source, bool atPointer)
    {
        StopListening();
        var menu = CreateRowMenu(item);
        menu.PlacementTarget = source;
        menu.Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint :
            System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal ContextMenu CreateRowMenu(Suggestion item)
    {
        var menu = new ContextMenu { FontFamily = FontFamily, FontSize = 13, Style = (Style)FindResource("FilePopup") };
        menu.SetResourceReference(BackgroundProperty, "SurfaceBg");
        menu.SetResourceReference(ForegroundProperty, "PrimaryText");
        menu.SetResourceReference(BorderBrushProperty, "RuleColor");
        void Add(string title, string icon, string? effect, Action run)
        {
            var entry = new MenuItem
            {
                Header = title, ToolTip = string.IsNullOrEmpty(effect) ? null : effect, Tag = GraphiteIcons.For(icon),
                Style = (Style)FindResource("FileOption")
            };
            entry.Click += (_, _) => run();
            menu.Items.Add(entry);
        }
        if (item.OpensCard)
            foreach (var action in ActionCatalog.ForFile(item.Payload!, ""))
                Add(action.Title, action.Icon, action.Effect, () => Run(action));
        else
            Add(item.Verb, item.Icon, item.Effect, () => OpenItem(item));
        if (UsageHistory.CanPin(item))
            Add(UsageHistory.IsPinned(item) ? Localization.Ui.Unpin : Localization.Ui.Pin, "Pin", null, () => TogglePin(item));
        return menu;
    }

    Point dragStart;

    void FilePress(object sender, MouseButtonEventArgs e) => dragStart = e.GetPosition(Frame);

    void FileDrag(object sender, MouseEventArgs e)
    {
        if (sender is not Button { IsMouseCaptured: true, DataContext: Row { Tile: { } tile } row } button ||
            e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(Frame) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        button.ReleaseMouseCapture();
        StopListening();
        if (!RecentFiles.Available(tile.FilePath)) { ShowError(Localization.Ui.MissingFile); return; }
        var data = new DataObject(DataFormats.FileDrop, new[] { tile.FilePath });
        if (DragDrop.DoDragDrop(button, data, DragDropEffects.Copy) == DragDropEffects.None) return;
        if (RecordUsageHistory) UsageHistory.Record(row.Item, "");
        Dismiss(false);
    }

    void FrameMove(object sender, MouseEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || Frame.ActualWidth == 0 || Frame.ActualHeight == 0) return;
        if (Sheen.Background is not RadialGradientBrush brush) return;
        if (brush.IsFrozen) Sheen.Background = brush = brush.Clone();
        var p = e.GetPosition(Frame);
        brush.Center = brush.GradientOrigin = new Point(p.X / Frame.ActualWidth, p.Y / Frame.ActualHeight);
    }

    void RowMove(object sender, MouseEventArgs e)
    {
        if (pending || e.LeftButton != MouseButtonState.Released || sender is not Button { DataContext: Row row }) return;
        var point = e.GetPosition(Frame);
        if (point == lastPointer) return;
        lastPointer = point;
        int i = Results.Items.IndexOf(row);
        if (i < 0 || i >= items.Length || selected == i) return;
        selected = i;
        pinned = Identity(items[i]);
        RenderRows();
    }

    Point lastPointer;

    void MoveSelection()
    {
        SelectionBar.Visibility = Shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        double height = LineHeight, target = height * selected;
        bool resized = SelectionBar.Height != height;
        SelectionBar.Height = height;
        if (target < RowsScroll.VerticalOffset) RowsScroll.ScrollToVerticalOffset(target);
        else if (target + height > RowsScroll.VerticalOffset + RowsScroll.MaxHeight)
            RowsScroll.ScrollToVerticalOffset(target + height - RowsScroll.MaxHeight);
        if (target == (double)SelectionOffset.GetAnimationBaseValue(TranslateTransform.YProperty)) return;
        double from = SelectionOffset.Y;
        SelectionOffset.BeginAnimation(TranslateTransform.YProperty, null);
        SelectionOffset.Y = target;
        if (IsVisible && !resized && SystemParameters.ClientAreaAnimation && items.Length > 1)
            SelectionOffset.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(140))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
                });
    }

    async void LoadArt(Row row)
    {
        if (row.Item.Id != Command.File || row.Item.Payload is not { } path) return;
        var loading = RecentFiles.LoadTile(path);
        if (loading.IsCompleted) return;
        try { await loading; }
        catch (Exception) { return; } // The icon of the file's type stays
        if (row.Item.Payload == path) row.ArtLoaded();
    }
}
