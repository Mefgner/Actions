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

/// <summary>The palette's file shelf, selection bar and pinned and recent commands.</summary>
/// <remarks>
/// A selected file limits suggestions to file actions. Its path is never sent to the model.
/// </remarks>
public partial class Palette
{
    const double TileStep = 208;
    const double TileInset = 17;
    const double TileWidth = 198;

    FileShelf shelf = new([], false);
    FileTile? file;
    CancellationTokenSource? loadingFiles;
    int tileIndex = -1;
    double railTargetOffset;
    long shelfLoaded;

    double RailViewportWidth => Rail.ActualWidth > 0 ? Rail.ActualWidth : Math.Max(0, Width - 60);
    double RailContentWidth => shelf.Entries.Length == 0 ? 0 : 15 + shelf.Entries.Length * TileStep + 9;
    internal double RailScrollableWidth => Math.Max(0, RailContentWidth - RailViewportWidth);
    bool Home => file == null && string.IsNullOrWhiteSpace(Query.Text);
    bool ShowingFiles => Home && shelf.Entries.Length > 0;
    bool showRecent;
    bool showKeys;

    internal async Task LoadFilesAsync()
    {
        if (!UserSettings.ShowFiles)
        {
            SetShelf(new([], false));
            shelfLoaded = 0;
            return;
        }
        if (loadingFiles != null || (shelfLoaded != 0 && Environment.TickCount64 - shelfLoaded < 2500)) return;
        using var cts = new CancellationTokenSource();
        loadingFiles = cts;
        try
        {
            var next = await Task.Run(() => RecentFiles.Load(cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;
            shelfLoaded = Environment.TickCount64;
            // Keep the targets stable while someone navigates the previous set.
            if (tileIndex < 0 && !Rail.IsMouseOver && (shelf.Downloads != next.Downloads ||
                !shelf.Entries.Select(x => x.FilePath).SequenceEqual(next.Entries.Select(x => x.FilePath))))
                SetShelf(next);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            if (!cts.IsCancellationRequested) SetShelf(new([], false));
        }
        finally { if (loadingFiles == cts) loadingFiles = null; }
    }

    internal void SetShelf(FileShelf next)
    {
        FocusTile(-1);
        shelf = next;
        Tiles.ItemsSource = next.Entries;
        ResetRailScroll();
        UpdateHome();
    }

    internal void ResetRailScroll()
    {
        RailTrackOffset.BeginAnimation(TranslateTransform.XProperty, null);
        railTargetOffset = 0;
        RailTrackOffset.X = 0;
        UpdateScrollButtons();
    }

    void AnimateRailTo(double target, int durationMs = 220)
    {
        double clamped = Math.Clamp(target, 0, RailScrollableWidth);
        double current = -RailTrackOffset.X;
        railTargetOffset = clamped;
        UpdateScrollButtons();
        if (!IsVisible || !SystemParameters.ClientAreaAnimation || Math.Abs(clamped - current) < 1)
        {
            RailTrackOffset.BeginAnimation(TranslateTransform.XProperty, null);
            RailTrackOffset.X = -clamped;
            return;
        }
        var anim = new DoubleAnimation(-current, -clamped, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Timeline.SetDesiredFrameRate(anim, 120);
        RailTrackOffset.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    void UpdateScrollButtons()
    {
        double max = RailScrollableWidth;
        ScrollButtons.Visibility = max > 0.5 ? Visibility.Visible : Visibility.Collapsed;
        ScrollBack.IsEnabled = railTargetOffset > 0.5;
        ScrollNext.IsEnabled = railTargetOffset < max - 0.5;
    }

    void RailSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (railTargetOffset > RailScrollableWidth)
            AnimateRailTo(RailScrollableWidth, 0);
        else
            UpdateScrollButtons();
    }

    void UpdateHome()
    {
        var ui = Localization.Ui;
        Shelf.Visibility = ShowingFiles ? Visibility.Visible : Visibility.Collapsed;
        ShelfLabel.Text = shelf.Downloads ? ui.RecentDownloads : ui.RecentFiles;
        Tiles.Tag = ui.FileMenu;
        ScrollBack.ToolTip = ui.PreviousFiles;
        ScrollNext.ToolTip = ui.NextFiles;
        Categories.Visibility = Home ? Visibility.Visible : Visibility.Collapsed;
        PrimaryTab.Content = UsageHistory.PinCount == 3 ? ui.PinnedActions : ui.QuickActions;
        RecentTab.Content = ui.RecentActions;
        PrimaryTab.Tag = showRecent ? null : "Active";
        RecentTab.Tag = showRecent ? "Active" : null;
        CommandsLabel.Visibility = file != null ? Visibility.Visible : Visibility.Collapsed;
        CommandsLabel.Text = ui.FileActions;
        EmptyRecent.Text = ui.NoRecent;
        bool empty = Home && showRecent && items.Length == 0;
        EmptyRecent.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        RowsHost.MinHeight = empty ? 54 : Home ? 132 : 0;
        RowsHost.Margin = new Thickness(0, Home || file != null ? 0 : 8, 0, 0);
        Lens.Visibility = file == null ? Visibility.Visible : Visibility.Collapsed;
        FileChip.Visibility = file == null ? Visibility.Collapsed : Visibility.Visible;
        ChipTitle.Content = file;
        FileChip.ToolTip = file == null ? ui.ClearFile : $"{file.Name} · {ui.ClearFile}";
        ChipArt.Content = file;
        if (voiceState == VoiceState.Idle) Hint.Text = file == null ? ui.Hint : ui.ActionHint;
        if (!ShowingFiles) FocusTile(-1);
    }

    void CategoryClick(object sender, RoutedEventArgs e) => SelectCategory(sender == RecentTab);

    internal void SelectCategory(bool recent)
    {
        if (!Home) return;
        StopListening();
        FocusTile(-1);
        showRecent = recent;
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
        bool tile = tileIndex >= 0;
        Footer.Visibility = tile || Shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Footer.Visibility != Visibility.Visible) return;
        string hint, keys;
        if (tile)
        {
            hint = ui.ChooseFileHint;
            keys = $"← →  {ui.SelectLabel}       Enter  {ui.FileActions}       Esc  {ui.BackLabel}";
        }
        else
        {
            var item = Shown[selected];
            hint = item.Effect;
            if (item.SupportsPercent && item.Percent is int percent && (!item.IsRelativePercent || Adjusting))
                hint = Localization.FormatTemplate(ui.VolumeEffect, percent.ToString());
            if (Adjusting)
                keys = $"← →  {ui.AdjustLabel}       Enter  {item.ApplyVerb}       Esc  {ui.CloseLabel}";
            else
            {
                string shortcut = UsageHistory.CanPin(item)
                    ? $"Ctrl + P  {(UsageHistory.IsPinned(item.Id) ? ui.Unpin : ui.Pin)}"
                    : $"Enter  {item.Verb}";
                keys = $"↑ ↓  {ui.SelectLabel}       {shortcut}       Esc  {(file == null ? ui.CloseLabel : ui.BackLabel)}";
            }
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

    void ScrollFiles(object sender, RoutedEventArgs e)
    {
        FocusTile(-1);
        AnimateRailTo(railTargetOffset + (sender == ScrollNext ? TileStep * 2 : -TileStep * 2), 240);
    }

    void RailWheel(object sender, MouseWheelEventArgs e)
    {
        FocusTile(-1);
        AnimateRailTo(railTargetOffset - Math.Sign(e.Delta) * TileStep, 190);
        e.Handled = true;
    }

    void FileClick(object sender, RoutedEventArgs e) => ChooseFile((FileTile)((Button)sender).DataContext);

    Point dragStart;

    void FilePress(object sender, MouseButtonEventArgs e) => dragStart = e.GetPosition(Frame);

    void FileDrag(object sender, MouseEventArgs e)
    {
        if (sender is not Button { IsMouseCaptured: true, DataContext: FileTile tile } button ||
            e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(Frame) - dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        button.ReleaseMouseCapture();
        StopListening();
        if (!RecentFiles.Available(tile.FilePath)) { ShowError(Localization.Ui.MissingFile); return; }
        var data = new DataObject(DataFormats.FileDrop, new[] { tile.FilePath });
        if (DragDrop.DoDragDrop(button, data, DragDropEffects.Copy) != DragDropEffects.None)
            Dismiss(false);
    }

    void FileRightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        OpenFileMenu((FrameworkElement)sender, true);
    }

    void FileMore(object sender, RoutedEventArgs e) => OpenFileMenu((FrameworkElement)sender, false);

    void OpenFileMenu(FrameworkElement source, bool atPointer)
    {
        if (source.DataContext is not FileTile tile || !ShowingFiles) return;
        StopListening();
        var menu = CreateFileMenu(tile);
        menu.PlacementTarget = source;
        menu.Placement = atPointer ? System.Windows.Controls.Primitives.PlacementMode.MousePoint :
            System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal ContextMenu CreateFileMenu(FileTile tile)
    {
        var menu = new ContextMenu { FontFamily = FontFamily, FontSize = 13, Style = (Style)FindResource("FilePopup") };
        menu.SetResourceReference(BackgroundProperty, "SurfaceBg");
        menu.SetResourceReference(ForegroundProperty, "PrimaryText");
        menu.SetResourceReference(BorderBrushProperty, "RuleColor");
        foreach (var item in ActionCatalog.ForFile(tile.FilePath, ""))
        {
            var entry = new MenuItem
            {
                Header = item.Title, ToolTip = item.Effect, Tag = GraphiteIcons.For(item.Icon),
                Style = (Style)FindResource("FileOption")
            };
            entry.Click += (_, _) =>
            {
                if (!Home) return;
                ChooseFile(tile);
                selected = Array.FindIndex(items, result => result.Id == item.Id);
                if (selected >= 0) Confirm();
                else Refresh();
            };
            menu.Items.Add(entry);
        }
        return menu;
    }

    internal void ChooseFile(FileTile? next)
    {
        StopListening();
        int index = next == null ? -1 : Array.IndexOf(shelf.Entries, next);
        Point? source = index >= 0 && IsVisible && Shelf.IsVisible && SystemParameters.ClientAreaAnimation &&
            Tiles.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement card
            ? card.TranslatePoint(new Point(26, 25), Frame) : null;
        file = next;
        pinned = null;
        FocusTile(-1);
        Query.Clear();
        Refresh();
        if (source is Point origin)
        {
            ChipImage.RenderTransform = Transform.Identity;
            Frame.UpdateLayout();
            Point end = ChipImage.TranslatePoint(new Point(12.5, 12.5), Frame);
            var offset = new TranslateTransform();
            var scale = new ScaleTransform();
            ChipImage.RenderTransformOrigin = new Point(.5, .5);
            ChipImage.RenderTransform = new TransformGroup { Children = { scale, offset } };
            static DoubleAnimation Settle(double from, double to) =>
                new(from, to, TimeSpan.FromMilliseconds(210))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                };
            offset.BeginAnimation(TranslateTransform.XProperty, Settle(origin.X - end.X, 0));
            offset.BeginAnimation(TranslateTransform.YProperty, Settle(origin.Y - end.Y, 0));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Settle(1.36, 1));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Settle(1.36, 1));
        }
        Query.Focus();
    }

    void ClearFileClick(object sender, RoutedEventArgs e) => ChooseFile(null);

    void FocusTile(int index)
    {
        if (index == tileIndex) return;
        int previousIndex = tileIndex;
        if (tileIndex >= 0 && Tiles.ItemContainerGenerator.ContainerFromIndex(tileIndex) is FrameworkElement old)
            old.ClearValue(FrameworkElement.TagProperty);
        tileIndex = index;
        if (index >= 0)
        {
            if (Tiles.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement next)
                next.Tag = "True";
            double targetX = TileInset + index * TileStep;
            double fromX = previousIndex >= 0 ? TileFocusOffset.X : targetX;
            TileFocusBar.Visibility = Visibility.Visible;
            TileFocusOffset.BeginAnimation(TranslateTransform.XProperty, null);
            TileFocusOffset.X = targetX;
            if (previousIndex >= 0 && IsVisible && SystemParameters.ClientAreaAnimation)
            {
                var focusAnim = new DoubleAnimation(fromX, targetX, TimeSpan.FromMilliseconds(155))
                {
                    EasingFunction = new BackEase { Amplitude = .45, EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                };
                Timeline.SetDesiredFrameRate(focusAnim, 120);
                TileFocusOffset.BeginAnimation(TranslateTransform.XProperty, focusAnim);
            }

            double viewWidth = RailViewportWidth;
            if (viewWidth > 0 && RailScrollableWidth > 0)
            {
                double tileLeft = targetX - TileInset;
                double tileRight = targetX + TileWidth + TileInset;
                if (tileLeft < railTargetOffset)
                    AnimateRailTo(tileLeft, 210);
                else if (tileRight > railTargetOffset + viewWidth)
                    AnimateRailTo(tileRight - viewWidth, 210);
            }
        }
        else
        {
            TileFocusBar.Visibility = Visibility.Collapsed;
            TileFocusOffset.BeginAnimation(TranslateTransform.XProperty, null);
        }
        SelectionBar.Visibility = index < 0 && Shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Shown.Length > 0 && Results.Items.Count > selected && Results.Items[selected] is Row row)
            row.Update(row.Item, index < 0, row.Verb);
        UpdateFooter();
    }

    bool HandleHomeKey(KeyEventArgs e)
    {
        if (tileIndex >= 0 && (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift) &&
            Tiles.ItemContainerGenerator.ContainerFromIndex(tileIndex) is FrameworkElement card)
        {
            OpenFileMenu(card, false);
            return true;
        }
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.Control && Home && !Adjusting)
        {
            if (!e.IsRepeat) SelectCategory(!showRecent);
            return true;
        }
        if (e.Key == Key.F1 && Footer.Visibility == Visibility.Visible)
        {
            if (!e.IsRepeat) ToggleFooter(this, e);
            return true;
        }
        if (e.Key == Key.Escape && tileIndex >= 0) { FocusTile(-1); return true; }
        if (file != null && (e.Key == Key.Escape || e.Key == Key.Back && Query.Text.Length == 0))
        {
            ChooseFile(null);
            return true;
        }
        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control && tileIndex < 0)
        {
            if (pending) Refresh();
            if (!e.IsRepeat && items.Length > 0) TogglePin(items[selected]);
            return true;
        }
        if (!ShowingFiles || Adjusting || Keyboard.Modifiers != ModifierKeys.None) return false;
        if (e.Key is Key.Left or Key.Right)
        {
            int length = shelf.Entries.Length;
            FocusTile(tileIndex < 0 ? (e.Key == Key.Right ? 0 : length - 1) :
                (tileIndex + (e.Key == Key.Right ? 1 : length - 1)) % length);
            return true;
        }
        if (tileIndex < 0) return false;
        if (e.Key == Key.Enter)
        {
            if (!e.IsRepeat) ChooseFile(shelf.Entries[tileIndex]);
            return true;
        }
        if (e.Key is Key.Down or Key.Up or Key.Tab) { FocusTile(-1); return true; }
        return false;
    }

    void PinClick(object sender, RoutedEventArgs e) => TogglePin(((Row)((Button)sender).DataContext).Item);

    internal void TogglePin(Suggestion item)
    {
        if (!UsageHistory.CanPin(item)) return;
        if (!UsageHistory.TogglePin(item.Id)) { ShowError(Localization.Ui.PinFull); return; }
        Refresh();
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
        if (pending || Adjusting || e.LeftButton != MouseButtonState.Released ||
            sender is not Button { DataContext: Row row }) return;
        var point = e.GetPosition(Frame);
        if (point == lastPointer) return;
        lastPointer = point;
        int i = Results.Items.IndexOf(row);
        if (i < 0 || i >= items.Length) return;
        FocusTile(-1);
        if (selected == i) return;
        selected = i;
        pinned = Identity(items[i]);
        RenderRows();
    }

    Point lastPointer;

    void MoveSelection()
    {
        SelectionBar.Visibility = tileIndex < 0 && Shown.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        double target = 44 * selected;
        if (target == (double)SelectionOffset.GetAnimationBaseValue(TranslateTransform.YProperty)) return;
        double from = SelectionOffset.Y;
        SelectionOffset.BeginAnimation(TranslateTransform.YProperty, null);
        SelectionOffset.Y = target;
        if (IsVisible && SystemParameters.ClientAreaAnimation && items.Length > 1)
        {
            var anim = new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(155))
            {
                EasingFunction = new BackEase { Amplitude = .45, EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            Timeline.SetDesiredFrameRate(anim, 120);
            SelectionOffset.BeginAnimation(TranslateTransform.YProperty, anim);
        }
    }
}
