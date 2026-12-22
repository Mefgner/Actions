using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Actions;

/// <summary>Automated checks behind --check, --check-model and --check-window, with rendered snapshots.</summary>
internal static partial class Checks
{
    static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
    }

    // Checks.Voice.cs fills this in, and only a build with -p:Voice=true contains it.
    static partial void CheckVoice();

    static void CheckDoubleTap()
    {
        var gesture = new DoubleTapGesture();
        bool Down(long ms) => gesture.Process(true, false, false, ms);
        bool Up(long ms) => gesture.Process(true, true, false, ms);
        bool Tap(long ms) => Down(ms) || Up(ms + 50);

        Check(!Tap(0) && !Down(140) && Up(190), "a double tap triggers on the second release");
        Check(!Tap(240) && !Tap(900), "third tap and late second tap");
        gesture.Reset();
        Check(!Down(0) && !Up(500) && !Tap(550), "long press");
        gesture.Reset();
        Check(!Down(0) && !Down(50) && !Down(100) && !Up(150) && !Tap(200), "repeated downs");
        gesture.Reset();
        Check(!Tap(0) && !Down(100) && !gesture.Process(false, false, false, 120) && !Up(150) && !Tap(200), "a chord cancels the gesture");
        gesture.Reset();
        Check(!Tap(0) && !gesture.Process(true, false, true, 100) && !Up(150) && !Tap(200), "another modifier or a click cancels");
        gesture.Reset();
        Check(!Tap(0) && !gesture.Process(false, false, false, 100) && !Tap(200), "typing between taps");

        DoubleTap Find(string id) => ShortcutPresets.FindDoubleTap(id);
        Check(Find("alt").Matches(0x12, false) && !Find("alt").Matches(0x12, true), "left Alt only");
        Check(Find("altgr").Matches(0x12, true) && !Find("altgr").Matches(0x12, false), "AltGr is the right Alt");
        Check(Find("ctrl").Matches(0x11, false) && Find("ctrl").Matches(0x11, true) && !Find("ctrl").Matches(0x10, false), "either Ctrl");
        Check(Find("shift").Matches(0x10, false) && !Find("off").Matches(0x12, false), "Shift and off");
    }

    public static int Run(string directory, bool integration = false)
    {
        Directory.CreateDirectory(directory);
        string log = Path.Combine(directory, "check.txt");
        try
        {
            UsageHistory.ClearInMemoryForTest();
            CheckDoubleTap();
            ThemeManager.Apply("light");
            // 1. Verify English core works standalone with zero language overlays.
            Localization.SetOverlaysForTest([], "en");
            Check(Localization.Ui.Hint == "What to do?", "english core ui");
            Check(ActionCatalog.Home[0].Title == "Downloads", "english core catalog");
            Check(Search.Find("sound").Length == 3, "en limit");
            Check(Search.Find("mute sound").First().Id == Command.Mute, "en mute");
            Check(Search.Find("no audio").First().Id == Command.Mute, "en no audio");
            Check(Search.Find("off audio").First().Id == Command.Mute, "en cross-alias off audio");
            Check(Search.Find("without audio").First().Id == Command.Mute, "en cross-alias without audio");
            Check(Search.Find("louder").First() is { Id: Command.Volume, Delta: 10 }, "en volume up");
            Check(Search.Find("decrease volume by 20").First() is { Id: Command.Volume, Delta: -20 }, "en volume down delta");
            Check(Search.Find("open downloads").First().Id == Command.Downloads, "en downloads");
            Check(Search.Find("SET VOLUME TO 0%").Single().Percent == 0, "en zero");
            Check(Search.Find("volume 100").Single().Percent == 100, "en maximum");
            Check(Search.Find("volume 101").Length == 0, "en invalid volume");
            Check(Search.Find("calclator").First().Id == Command.Calculator, "en fuzzy typo");
            Check(Search.Find("notpad").First().Id == Command.Notepad, "en fuzzy notepad");
            Check(Search.Find("35 volume").Single().Percent == 35, "en reversed percent");
            Check(Search.Find("close notepad").Length == 0, "en blocking verb");
            Check(Search.Find("don't unmute").Length == 0, "en blocking negation");
            Check(Search.Find("weather tomorrow").Length == 0, "en irrelevant");
            Check(Search.Find("calculate 2+2").Single() is { Id: Command.InlineResult, Payload: "4" }, "en words before a formula");
            Check(Search.Find("computer").Length == 0 && Search.Find("unlock pc").Length == 0, "en lock needs its verb");
            Check(Search.Find("t3").Length == 0, "en letter with a digit is not a level");
            AppIndex.SetForTest("T3 Code (Beta)", "Python 3.12", "Python 3.13");
            Check(Search.Find("open t3").Single() is { Id: Command.LaunchApp, Title: "T3 Code (Beta)" }, "en app name with a digit");
            Check(Search.Find("python 3.12").Single().Title == "Python 3.12", "en exact app version");
            Check(Search.Find("т3 код").Length == 0, "transliteration comes from an overlay");
            AppIndex.SetForTest();

            // 2. Verify overlays (locales/*.json) layer cleanly on top of English core.
            Localization.Reload();
            Localization.SetLanguage("en", persist: false);
            Check(Localization.Overlays.Any(p => p.Code == "ru"), "ru overlay discovered");
            CheckPartialPack(directory);
            Check(ActionCatalog.Home[0].Title == "Downloads", "en ui with overlay active");
            Check(Search.Find("звук").Length == 3, "overlay limit");
            Check(Search.Find("выключи звук").First().Id == Command.Mute, "overlay mute");
            Check(Search.Find("открой папку загрузок").First().Id == Command.Downloads, "overlay folder");
            Check(Search.Find("громкость 100").Single().Percent == 100, "overlay maximum");
            Check(Search.Find("громкость 101").Length == 0, "overlay invalid volume");
            Check(Search.Find("погода на завтра").Length == 0, "overlay irrelevant");
            Check(Search.Find("калкулятор").First().Id == Command.Calculator, "overlay fuzzy typo");
            Check(Search.Find("блокнто").First().Id == Command.Notepad, "overlay fuzzy transposition");
            Check(Search.Find("громксть 35").Single().Percent == 35, "overlay fuzzy percent");
            Check(Search.Find("35 громкость").Single().Percent == 35, "overlay reversed percent");
            Check(Search.Find("uhjvrjcnm 35").Single().Percent == 35, "overlay layout swap volume");
            Check(Search.Find("rfkmrekznjh").First().Id == Command.Calculator, "overlay layout swap app");
            Check(Search.Find("настр звк").First().Id == Command.Sound, "overlay multi-token prefix");
            Check(Search.Find("добавить громкости").First() is { Id: Command.Volume, Delta: 10 }, "overlay volume up");
            Check(Search.Find("убавь громкость на 15").First() is { Id: Command.Volume, Delta: -15 }, "overlay volume down delta");
            Check(Search.Find("закрой блокнот").Length == 0, "overlay blocking verb");
            Check(Search.Find("не включай звук").Length == 0, "overlay blocking negation");

            // Hybrid fuzzy + ML fusion
            var weakLex = Search.FindScored("volum");
            var fused = Search.Merge(weakLex, [new ModelPrediction("SET_AUDIO", 45, 0.72)]);
            Check(fused.First().Item.Id == Command.Volume && fused.First().Item.Percent == 45, "hybrid boost with percent");
            Check(Search.Merge([], [new ModelPrediction("OPEN_EDITOR", null, 0.70)]).Length == 0, "standalone threshold");
            Check(Search.Merge([], [new ModelPrediction("OPEN_EDITOR", null, 0.85)]).Single().Item.Id == Command.Notepad, "standalone accept");
            AppIndex.SetForTest("Steam", "SteamVR");
            var shortcuts = Search.FindScored("steam");
            Check(shortcuts.Length == 2 && Search.Merge(shortcuts, [new ModelPrediction("OPEN_BROWSER", null, 0.85)])
                .Count(hit => hit.Item.Id == Command.LaunchApp) == 2, "keep distinct shortcuts during fusion");
            AppIndex.SetForTest();

            // Shortcut presets & fallback order check
            Check(ShortcutPresets.Default.Id == "alt+space", "default shortcut alt+space");
            var off = ShortcutPresets.Find("off");
            Check(off.IsOff && ShortcutPresets.Find(UserSettings.LegacyDoubleAlt) == off && ShortcutPresets.FallbackOrder(off).All(p => !p.IsOff),
                "no chord after an update from double Alt only");
            Check(ShortcutPresets.FallbackOrder(ShortcutPresets.Default)[1].Id == "ctrl+alt+space", "fallback to ctrl+alt+space");
            Check(Localization.FormatTemplate(Localization.Ui.ShortcutHint, ShortcutPresets.Default.FormatLabel(Localization.Ui)) == "Open  Alt + Space", "en shortcut label");

            Check(Search.Find("hotkeys").First().Id == Command.ActionsSettings, "shortcut settings are found by name");

            // Inline calculator, converters, URLs, web search prefixes, and new actions
            Check(Search.Find("2 + 2 * 5").Single() is { Id: Command.InlineResult, Payload: "12" }, "calc precedence");
            Check(Search.Find("(10,5 + 4,5) / 3").Single() is { Id: Command.InlineResult, Payload: "5" }, "calc comma decimals");
            Check(Search.Find("20% of 3200").Single() is { Id: Command.InlineResult, Payload: "640" }, "calc percent of");
            Check(Search.Find("450 + 15%").Single() is { Id: Command.InlineResult, Payload: "517.5" }, "calc add percent");
            Check(Search.Find("sqrt(144)").Single() is { Id: Command.InlineResult, Payload: "12" }, "calc sqrt");
            Check(Search.Find("0xff").Single() is { Id: Command.InlineResult, Payload: "255" }, "hex to dec");
            Check(Search.Find("255 to hex").Single() is { Id: Command.InlineResult, Payload: "0xFF" }, "dec to hex");
            Check(Search.Find("2.5 gb to mb").Single() is { Id: Command.InlineResult, Payload: "2560" }, "unit gb to mb");
            Check(Search.Find("#6744EB").Single() is { Id: Command.InlineResult, Payload: "rgb(103, 68, 235)" }, "hex color");
            Check(Search.Find("uuid").Single().Id == Command.InlineResult, "uuid generator");
            Check(Search.Find("github.com/Mefgner/Actions").Single() is { Id: Command.OpenUrl, Payload: "https://github.com/Mefgner/Actions" }, "bare domain url");
            Check(Search.Find("localhost:3000").Single() is { Id: Command.OpenUrl, Payload: "http://localhost:3000" }, "localhost url");
            Check(Search.Find("? how to rebase git").Single() is { Id: Command.WebSearch, Subtitle: "how to rebase git" }, "explicit web search");
            Check(Search.Find("yt lofi beats").Single() is { Id: Command.WebSearch, Kind: "YouTube" }, "youtube prefix search");
            Check(Search.BuildWebFallback("weather tomorrow") is { Id: Command.WebSearch, Subtitle: "weather tomorrow" }, "web fallback");
            Check(Search.BuildWebFallback("volume 101") == null, "no web fallback for invalid volume");
            Check(Search.BuildWebFallback("close notepad") == null, "no web fallback for blocking intent");
            Check(Search.Find("browser").First().Id == Command.Browser, "en browser");
            Check(Search.Find("task manager").First().Id == Command.TaskManager, "en task manager");
            Check(Search.Find("lock pc").First().Id == Command.LockScreen, "en lock pc");
            Check(Search.Find("clean clipboard").First().Id == Command.CleanClipboard, "en clean clipboard");
            Check(Search.Find("dark mode").First().Id == Command.ToggleTheme, "en toggle theme");

            CheckVoice();
            CheckDesktopCalls();
            Check(UsageHistory.ParsePins("lockscreen,volume,unknown,volume").SequenceEqual([Command.LockScreen, Command.Volume]), "pins survive a restart");

            // UI switching check (en -> ru -> en)
            Localization.SetLanguage("ru", persist: false);
            Check(ActionCatalog.Home[0].Title == "Загрузки" && Localization.Ui.Hint == "Что сделать?", "ru ui overlay");
            Check(ActionCatalog.ForFile("a.pdf", "копировать").Single().Id == Command.CopyFile, "localized file actions");
            Localization.SetLanguage("en", persist: false);
            Check(ActionCatalog.Home[0].Title == "Downloads" && Localization.Ui.Hint == "What to do?", "back to en ui");

            Suggestion? confirmed = null;
            var palette = new Palette { Execute = item => confirmed = item, ReadVolume = () => 40, RecordUsageHistory = false };
            void Snapshot(string name, bool transparent = false)
            {
                var root = (FrameworkElement)palette.Content;
                root.Width = palette.Width - root.Margin.Left - root.Margin.Right;
                // A theme change leaves work for the dispatcher. Without it the old sizes stay in the picture.
                palette.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
                root.Measure(new Size(palette.Width, double.PositiveInfinity));
                root.Arrange(new Rect(0, 0, palette.Width, root.DesiredSize.Height));
                root.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)palette.Width, (int)Math.Ceiling(root.DesiredSize.Height), 96, 96, PixelFormats.Pbgra32);
                var drawing = new DrawingVisual();
                using (var context = drawing.RenderOpen())
                {
                    context.DrawRectangle(new SolidColorBrush(Color.FromRgb(228, 233, 242)), null,
                        new Rect(0, 0, bitmap.PixelWidth, bitmap.PixelHeight));
                }
                if (!transparent) bitmap.Render(drawing);
                bitmap.Render(root);
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), Encode(bitmap));
            }
            palette.SelectCategory(HomeTab.Frequent);
            Snapshot("home");
            palette.VoiceAvailable = true;
            var sample = Path.Combine(directory, "home.png");
            Check(RecentFiles.Available(sample) && !RecentFiles.Supported(Path.ChangeExtension(sample, ".exe")), "document targets only");
            var folder = Directory.CreateDirectory(Path.Combine(directory, "Downloads")).FullName;
            string Sample(string name)
            {
                var path = Path.Combine(folder, name);
                if (!File.Exists(path)) File.WriteAllText(path, "sample");
                return path;
            }
            var lease = Sample("Договор аренды.pdf");
            var paths = new[] { lease, sample, Sample("Отчёт за декабрь.xlsx"), Sample("Signal.wav"),
                Sample("Договор аренды с очень длинными уточнениями от собственника квартиры.docx"), Sample("Graphic.svg") };
            Task.WaitAll(paths.Select(RecentFiles.LoadTile).ToArray());
            Check(paths.All(path => RecentFiles.Tile(path) is { Icon: not null } or { Thumbnail: not null }), "artwork for files loaded together");
            Check(RecentFiles.Tile(lease).Icon != null, "associated program icon for pdf");
            Check(RecentFiles.Tile(sample).Thumbnail != null, "thumbnail for an image");
            FileIndex.SetForTest(paths);
            palette.SelectCategory(HomeTab.Recent);
            Snapshot("graphite");
            Check(palette.Results.Items.Count == UsageHistory.HomeRows && palette.Results.Items.Cast<Row>().All(row => row.Tile != null),
                "newest files fill Recent on the first launch");
            Localization.SetLanguage("ru", persist: false);
            palette.ApplyLanguage();
            Snapshot("graphite-ru");
            Check(palette.MicLabel.Text == Localization.Ui.VoiceLabel && palette.MicLabel.Visibility == Visibility.Visible,
                "localized microphone label");
            ShortcutPreset? chord = null;
            DoubleTap? tap = null;
            var settings = new SettingsWindow(ShortcutPresets.Default, p => chord = p, ShortcutPresets.DoubleTaps[0], p => tap = p, () => { });
            void Idle() => palette.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
            static object? Chosen(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag;
            Idle();
            Check(chord == null && tap == null && Equals(Chosen(settings.PrimaryBox), ShortcutPresets.Default), "opening settings changes nothing");
            settings.PrimaryBox.SelectedIndex = 1;
            settings.SecondaryBox.SelectedIndex = 2;
            Idle();
            Check(chord?.Id == "ctrl+space" && tap?.Id == "altgr", "both shortcuts can be chosen");
            settings.DisplayShortcuts(off, ShortcutPresets.DoubleTaps[1]);
            Check(Equals(Chosen(settings.PrimaryBox), off) && Equals(Chosen(settings.SecondaryBox), ShortcutPresets.DoubleTaps[1]), "settings show what is active");
            settings.UpdateLayout();
            settings.Close();
            Check(palette.EffectText.Text == Localization.GetActiveActionLocale(nameof(Command.File))?.Effect,
                "localized action effect");
            palette.FooterButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(palette.KeyHints.Visibility == Visibility.Visible && palette.KeyHints.Text.Contains("Ctrl + P"),
                "keyboard footer");
            Snapshot("keys-ru");
            palette.FooterButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CaptureControl? control = null;
            bool cancelled = false;
            palette.Transcribe = (_, _) => Task.FromResult<string?>(null);
            palette.Record = (token, current, _) =>
            {
                control = current;
                cancelled = false;
                token.Register(() => cancelled = true);
                return new TaskCompletionSource<byte[]?>().Task;
            };
            palette.PressTalk(1000);
            var held = control!;
            Check(held.Manual && !held.Finishing && palette.Hint.Text == Localization.Ui.ManualListeningHint, "press starts a manual recording");
            Snapshot("listening-manual-ru");
            palette.PressTalk(1200);
            palette.ReleaseTalk(1600);
            Check(control == held && held.Finishing && !cancelled && palette.Hint.Text == Localization.Ui.RecognizingHint, "release after a hold finishes");
            palette.PressTalk(5000);
            palette.ReleaseTalk(5100);
            var toggled = control!;
            Check(toggled != held && !toggled.Finishing, "short press keeps recording");
            palette.PressTalk(9000);
            Check(control == toggled && !toggled.Finishing, "second press waits for release");
            palette.ReleaseTalk(9050);
            Check(toggled.Finishing && !cancelled, "second short press finishes without cancelling");
            palette.PressTalk(12000);
            palette.StopListening();
            palette.ReleaseTalk(13000);
            Check(cancelled && !control!.Finishing && palette.Hint.Text == Localization.Ui.Hint, "cancelled recording stays cancelled");
            palette.SetVoiceState(VoiceState.Listening);
            Check(palette.Wave.Visibility == Visibility.Visible && palette.MicGlyph.Visibility == Visibility.Collapsed,
                "waveform replaces microphone");
            Snapshot("listening-ru");
            palette.SetVoiceState(VoiceState.Idle);
            Check(palette.MicGlyph.Visibility == Visibility.Visible, "restore microphone");
            palette.PinnedTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            palette.Confirm();
            Check(palette.EmptyHome.Visibility == Visibility.Visible && palette.Results.Items.Count == 0 &&
                palette.SelectionBar.Visibility == Visibility.Collapsed && confirmed == null, "empty section never executes a previous row");
            Snapshot("empty-pinned-ru");
            double Height() { palette.RowsHost.UpdateLayout(); return palette.RowsHost.ActualHeight; }
            double empty = Height();
            palette.SelectCategory(HomeTab.Recent);
            Snapshot("recent-ru");
            Check(empty == Height() && empty == UsageHistory.HomeRows * Palette.RowHeight, "sections keep one height");

            FileIndex.Set([]);
            foreach (var id in new[] { Command.Calculator, Command.Notepad, Command.Volume, Command.Calculator })
                UsageHistory.Record(ActionCatalog.All.First(spec => spec.Id == id).ToSuggestion(), "");
            Command[] Shown() => palette.Results.Items.Cast<Row>().Select(row => row.Item.Id).ToArray();
            palette.SelectCategory(HomeTab.Frequent);
            palette.SelectCategory(HomeTab.Recent);
            Check(Shown().SequenceEqual([Command.Calculator, Command.Volume, Command.Notepad]), "recent commands in last-used order");
            palette.SelectCategory(HomeTab.Frequent);
            Check(Shown()[0] == Command.Calculator && Shown().Length == UsageHistory.HomeRows, "most used first, defaults fill the rest");
            var file = UsageHistory.ToSuggestion(new IndexedFile(lease, 1_700_000_000));
            AppIndex.SetForTest("Steam");
            var program = Search.Find("steam").Single();
            foreach (var item in new[] { file, program, ActionCatalog.All.First(spec => spec.Id == Command.Notepad).ToSuggestion() })
                Check(UsageHistory.TogglePin(item) && UsageHistory.IsPinned(item), "pin a file, a program and a command");
            palette.SelectCategory(HomeTab.Pinned);
            Check(Shown().SequenceEqual([Command.File, Command.LaunchApp, Command.Notepad]), "pins of every kind in order");
            Snapshot("pinned-ru");
            UsageHistory.Record(ActionCatalog.ForFile(lease, "").First(), "");
            palette.SelectCategory(HomeTab.Recent);
            Check(((Row)palette.Results.Items[0]).Item.Payload == lease, "a used file joins Recent");
            File.Move(lease, lease + ".gone");
            palette.SelectCategory(HomeTab.Pinned);
            Check(Shown().SequenceEqual([Command.LaunchApp, Command.Notepad]), "a removed file is not offered");
            File.Move(lease + ".gone", lease);
            AppIndex.SetForTest();
            palette.SelectCategory(HomeTab.Recent);
            palette.Query.Text = "notepad";
            palette.Refresh();
            Check(palette.Categories.Visibility == Visibility.Collapsed && Shown()[0] == Command.Notepad, "typing searches outside the section");
            palette.Query.Clear();
            Check(palette.Categories.Visibility == Visibility.Visible && ((Row)palette.Results.Items[0]).Item.Payload == lease,
                "clearing returns to the section");
            UsageHistory.ClearInMemoryForTest();

            CheckFiles();
            FileIndex.SetForTest(paths);
            palette.Query.Text = "догов";
            palette.Refresh();
            Snapshot("files-ru");
            Check(Shown().SequenceEqual([Command.File, Command.File]), "files by part of a name");
            var menu = palette.CreateRowMenu(((Row)palette.Results.Items[0]).Item);
            Check(menu.Items.Count == 4 && confirmed == null, "row menu is a preview");
            ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(confirmed?.Id == Command.RevealFile && confirmed.Payload == lease, "row menu uses the right target");
            confirmed = null;
            palette.Confirm();
            Snapshot("file-ru");
            Check(palette.Hero.Visibility == Visibility.Visible && palette.Query.Text == "" && confirmed == null &&
                Shown().SequenceEqual([Command.CopyFile, Command.OpenFile, Command.RevealFile]), "Enter opens the card without running anything");
            palette.PinButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(UsageHistory.IsPinned(file) && ((Row)palette.Hero.DataContext).IsPinned && palette.Hero.Visibility == Visibility.Visible, "pin from the card");
            Snapshot("file-pinned-ru");
            palette.Query.Text = "калькулятор";
            palette.Confirm();
            Check(confirmed == null && palette.Results.Items.Count == 0, "no global fallback inside a file card");
            palette.Query.Text = "скоп";
            palette.Confirm();
            Check(confirmed?.Id == Command.CopyFile && confirmed.Payload == lease, "copy selected file payload");
            confirmed = null;
            palette.CloseCard();
            Check(palette.Query.Text == "догов" && Shown()[0] == Command.File && palette.Hero.Visibility == Visibility.Collapsed, "back returns to the search");
            palette.Navigate(Key.Down);
            palette.Navigate(Key.Enter);
            Snapshot("long-file-ru");
            palette.CloseCard();
            Check(palette.SelectionBar.Height == Palette.RowHeight && ((Row)palette.Results.Items[1]).Selected, "back keeps the chosen row");
            palette.Navigate(Key.Up);
            File.Move(lease, lease + ".gone");
            palette.Confirm();
            Check(confirmed == null && palette.Hero.Visibility == Visibility.Collapsed && palette.Error.Visibility == Visibility.Visible, "missing file rejected");
            File.Move(lease + ".gone", lease);
            Localization.SetLanguage("en", persist: false);
            palette.ApplyLanguage();
            UsageHistory.ClearInMemoryForTest();
            FileIndex.Set([]);
            palette.Query.Clear();
            palette.SelectCategory(HomeTab.Frequent);
            CheckStableResults(palette, () => confirmed);
            confirmed = null;
            palette.Query.Text = "sound";
            palette.Refresh();
            Snapshot("sound");
            palette.Navigate(Key.Down);
            palette.Navigate(Key.Enter);
            Check(confirmed?.Id == Command.Sound, "choose second result");
            confirmed = null;
            palette.Query.Text = "volume 35";
            palette.Refresh();
            Snapshot("volume");
            Check(confirmed == null && ((Row)palette.Results.Items[0]).Detail!.EndsWith("40 → 35 %"), "preview before commit");
            palette.Navigate(Key.Tab);
            Check(palette.Hero.Visibility == Visibility.Visible && palette.Volume.Value == 35 && confirmed == null, "a typed level waits in the card");
            palette.Confirm();
            Check(confirmed?.Percent == 35, "Enter applies the typed level");
            palette.CloseCard();
            confirmed = null;
            palette.Query.Text = "notepad";
            palette.Confirm();
            Check(confirmed?.Id == Command.Notepad, "flush latest input");
            confirmed = null;
            palette.Query.Text = "volume";
            palette.Confirm();
            Check(confirmed == null && palette.Volume.Value == 40, "bare volume opens the slider");
            palette.Navigate(Key.Right);
            Check(confirmed?.Percent == 41, "a move of the slider applies at once");
            Snapshot("adjust");
            palette.Volume.Value = 55;
            Check(confirmed?.Percent == 55, "dragging applies at once");
            palette.ApplyTypedDigits("75");
            Check(confirmed?.Percent == 55 && palette.Volume.Value == 75, "digits wait for Enter");
            palette.BackspaceDigit();
            Check(palette.Volume.Value == 7, "backspace drops digit");
            palette.BackspaceDigit();
            Check(palette.Volume.Value == 0 && confirmed?.Percent == 55, "second backspace clears to zero");
            palette.ApplyTypedDigits("50");
            palette.CloseCard();
            Check(confirmed?.Percent == 55 && palette.Query.Text == "", "back drops an unconfirmed number");
            confirmed = null;
            palette.Query.Text = "louder";
            palette.Refresh();
            Check(confirmed == null && ((Row)palette.Results.Items[0]).Detail!.EndsWith("40 → 50 %"), "relative volume preview +10");
            palette.Navigate(Key.Tab);
            Check(confirmed == null && palette.Volume.Value == 50, "Tab never applies");
            palette.CloseCard();
            palette.Query.Text = "decrease volume by 15";
            palette.Confirm();
            Check(confirmed?.Percent == 25 && palette.Hero.Visibility == Visibility.Visible, "one Enter applies a relative level and keeps the slider");
            palette.Query.Text = "sound";
            Check(palette.Hero.Visibility == Visibility.Collapsed && palette.Results.Items.Count == 3, "typing leaves the volume card");
            confirmed = null;
            palette.Query.Text = "volume -1";
            palette.Confirm();
            Check(confirmed == null && palette.Results.Items.Count == 0, "ignore stale action");
            Snapshot("empty");
            palette.Query.Text = "450 + 15%";
            palette.Refresh();
            Snapshot("calc");
            ThemeManager.Apply("dark");
            Localization.SetLanguage("ru", persist: false);
            FileIndex.SetForTest(paths);
            palette.ApplyLanguage();
            palette.Query.Text = "";
            palette.SelectCategory(HomeTab.Recent);
            Snapshot("recent-dark-ru");
            palette.Query.Text = "громкость";
            palette.Confirm();
            Snapshot("adjust-dark-ru");
            palette.CloseCard();
            palette.SelectCategory(HomeTab.Frequent);
            // Exercise the last row against the rounded edge.
            for (int i = 1; i < UsageHistory.HomeRows; i++) palette.Navigate(Key.Down);
            Snapshot("selection-dark", transparent: true);
            Check(palette.SelectionBar.Height == Palette.RowHeight && ((Row)palette.Results.Items[^1]).Selected, "highlight reaches the last row");
            ThemeManager.Apply("light");
            Snapshot("selection-light", transparent: true);
            FileIndex.Set([]);
            UsageHistory.ClearInMemoryForTest();
            Localization.SetLanguage("en", persist: false);
            palette.ApplyLanguage();
            Check(Search.FromModel("CLOSE_EDITOR", null) == null, "unsupported command");
            Check(Search.FromModel("SET_AUDIO", 150) == null, "out of range");
            if (integration) CheckModel(palette);
            MakeIcon(Path.Combine(directory, "Actions.ico"));
            string audio;
            try { WindowsActions.ReadVolume(); audio = "Core Audio read OK"; }
            catch (Exception ex) { audio = "Core Audio read unavailable: " + ex.Message; }
            File.WriteAllText(log, "OK - English core, language overlays, fuzzy search, preview, keyboard, confirm, stale input, rendering. " +
                (integration ? "MiniLM CPU integration OK. " : "") + audio);
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(log, ex.ToString());
            return 1;
        }
    }

    public static int WindowCycle(Palette palette, Hotkeys hotkeys, nint hwnd, string log)
    {
        try
        {
            var active = hotkeys.Primary;
            var savedTap = hotkeys.Secondary;
            Check(!active.IsOff || !savedTap.IsOff, "No global shortcut available");
            if (active.IsOff) Check(hotkeys.SetPrimary(active = ShortcutPresets.Find("ctrl+alt+space")), "chord for the check");
            long time = 0;
            void Tap(ushort key, ushort flags = 0)
            {
                for (int i = 0; i < 2; i++)
                {
                    hotkeys.ProcessKey(key, flags, time);
                    hotkeys.ProcessKey(key, (ushort)(flags | 1), time + 50);
                    time += 120;
                }
                time += 500;
            }
            bool Chord()
            {
                bool handled = false;
                hotkeys.Hook(hwnd, 0x0312, 512, 0, ref handled);
                return handled;
            }
            void Toggle() => Check(Chord(), "shortcut handler");
            int calls = 0;
            palette.Execute = _ => calls++;
            Toggle();
            Check(palette.IsVisible, "first show");
            int fileCount = FileIndex.All.Length;
            palette.UpdateLayout();
            if (palette.Results.Items.Cast<Row>().FirstOrDefault(row => row.Tile != null) is { } recent)
            {
                var menu = palette.CreateRowMenu(recent.Item);
                menu.PlacementTarget = palette.Results;
                menu.IsOpen = true;
                menu.UpdateLayout();
                Check(menu.IsOpen && menu.ActualHeight > 40 && calls == 0, "file menu renders without executing");
                menu.IsOpen = false;
                palette.OpenFileCard(recent.Item);
                Check(palette.Hero.IsVisible && !palette.Categories.IsVisible && calls == 0, "file card");
                palette.CloseCard();
                Check(palette.Categories.IsVisible && !palette.Hero.IsVisible, "back to the sections");
            }
            palette.Query.Text = "calculator";
            Check(!palette.Categories.IsVisible, "hide the sections on search");
            palette.Navigate(Key.Enter);
            Check(calls == 1 && !palette.IsVisible, "dismiss after command");
            Toggle();
            palette.Query.Text = "toggle theme";
            palette.Navigate(Key.Enter);
            palette.Navigate(Key.Enter);
            Check(calls == 3 && palette.IsVisible, "the theme switches back without reopening");
            calls = 1;
            Toggle();
            Toggle();
            Check(palette.IsVisible && palette.Query.Text == "" && palette.Categories.IsVisible, "reopen");
            Toggle();
            Check(!palette.IsVisible && calls == 1, "hide without repeating action");
            Check(hotkeys.SetPrimary(ShortcutPresets.Off) && !Chord() && !palette.IsVisible, "no chord when it is off");
            foreach (var (id, key, flags, other) in new (string, ushort, ushort, ushort)[]
                { ("alt", 0x12, 0, 2), ("ctrl", 0x11, 0, 0), ("altgr", 0x12, 2, 0), ("shift", 0x10, 0, 0) })
            {
                Check(hotkeys.SetSecondary(ShortcutPresets.FindDoubleTap(id)), "enable double " + id);
                if (key == 0x12) Tap(0x12, other);
                Check(!palette.IsVisible, "the other Alt does not open the palette");
                Tap(key, flags);
                Check(palette.IsVisible, $"double {id} opens the palette");
                Tap(key, flags);
                Check(!palette.IsVisible && calls == 1, $"double {id} hides without executing");
            }
            // Layouts with AltGr report a left Ctrl around it.
            Check(hotkeys.SetSecondary(ShortcutPresets.FindDoubleTap("altgr")), "AltGr");
            for (int i = 0; i < 2; i++, time += 120)
            {
                hotkeys.ProcessKey(0x11, 0, time);
                hotkeys.ProcessKey(0x12, 2, time + 1);
                hotkeys.ProcessKey(0x11, 1, time + 50);
                hotkeys.ProcessKey(0x12, 3, time + 51);
            }
            Check(palette.IsVisible, "AltGr with its own Ctrl");
            palette.Dismiss();
            Check(hotkeys.SetSecondary(ShortcutPresets.FindDoubleTap("off")) && hotkeys.SetPrimary(active), "return to chord only");
            Tap(0x12);
            Check(!palette.IsVisible, "chord alone ignores double tap");
            Toggle();
            Check(palette.IsVisible, "re-registered chord");
            Toggle();
            File.WriteAllText(log, $"OK - {active.Id}, files: {fileCount}, every double tap and shortcut isolation. Simulated input.");
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(log, ex.ToString());
            return 1;
        }
    }

    static void CheckStableResults(Palette palette, Func<Suggestion?> executed)
    {
        palette.Predict = (_, _) => Task.FromResult(Array.Empty<ModelPrediction>());
        palette.Query.Text = "weather tomorrow";
        palette.Refresh();
        palette.Results.UpdateLayout();
        var row = (Row)palette.Results.Items[0];
        var container = palette.Results.ItemContainerGenerator.ContainerFromIndex(0);
        Check(row.Item.Id == Command.WebSearch && container != null, "web result visible");

        var delayed = new TaskCompletionSource<ModelPrediction[]>();
        palette.Predict = (_, _) => delayed.Task;
        palette.Query.Text = "weather tomorrow morning";
        palette.Refresh();
        Check(palette.Results.Items.Count == 1 && row.Item.Subtitle == palette.Query.Text &&
            !palette.Results.IsHitTestVisible, "retain web preview while waiting");
        palette.Confirm();
        Check(executed() == null, "pending web preview cannot run");
        delayed.SetResult([]);
        palette.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        Check(palette.Results.IsHitTestVisible && ReferenceEquals(row, palette.Results.Items[0]) &&
            ReferenceEquals(container, palette.Results.ItemContainerGenerator.ContainerFromIndex(0)), "reuse web container");
        palette.Confirm();
        Check(executed()?.Subtitle == "weather tomorrow morning", "only latest search runs");

        palette.Predict = (_, _) => Task.FromResult<ModelPrediction[]>([new("OPEN_CALCULATOR", null, 0.95)]);
        palette.Query.Text = "I need to add some numbers";
        palette.Refresh();
        Check(((Row)palette.Results.Items[0]).Item.Id == Command.Calculator, "model replaces web preview");
        var calculator = palette.Results.Items[0];
        var next = new TaskCompletionSource<ModelPrediction[]>();
        palette.Predict = (_, _) => next.Task;
        palette.Query.Text += " together";
        palette.Refresh();
        Check(ReferenceEquals(calculator, palette.Results.Items[0]) && !palette.Results.IsHitTestVisible,
            "retain prediction during continued typing");
        next.SetResult([new("OPEN_CALCULATOR", null, 0.94)]);
        palette.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
        Check(ReferenceEquals(calculator, palette.Results.Items[0]) && palette.Results.IsHitTestVisible,
            "reuse predicted row after refresh");

        palette.Query.Text = "calculator";
        palette.Refresh();
        palette.Predict = (_, _) => new TaskCompletionSource<ModelPrediction[]>().Task;
        palette.Query.Text = "weather tomorrow";
        palette.Refresh();
        Check(palette.Results.Items.Count == 1 && ((Row)palette.Results.Items[0]).Item.Id == Command.WebSearch &&
            palette.Footer.Visibility == Visibility.Visible && palette.SelectionBar.Visibility == Visibility.Visible &&
            !palette.Results.IsHitTestVisible, "no empty frame between a match and the model answer");
        var before = executed();
        palette.Navigate(Key.Down);
        palette.Navigate(Key.Tab);
        palette.Confirm();
        Check(ReferenceEquals(before, executed()), "first web preview cannot run");
        palette.Predict = null;
        AppIndex.SetForTest("Steam", "SteamVR");
        palette.Query.Text = "steam";
        palette.Refresh();
        palette.Navigate(Key.Down);
        palette.Refresh();
        palette.Confirm();
        Check(executed()?.Payload == "SteamVR.lnk", "selected shortcut survives refresh");
        AppIndex.SetForTest();
    }

    /// <summary>Which queries find a file, in which order, and which must not.</summary>
    static void CheckFiles()
    {
        string[] Names(string query) => Search.Find(query).Where(item => item.Id == Command.File).Select(item => item.Title).ToArray();
        FileIndex.SetForTest(@"C:\D\Договор аренды.pdf", @"C:\D\Dogovor_2023.pdf", @"C:\D\Договор аренды 2024.docx", @"C:\D\ProjectReport-final.xlsx",
            @"C:\D\Счёт за декабрь.pdf", @"C:\D\volume.txt", @"C:\D\акт не подписан.pdf", @"C:\D\IMG_20240512.jpg");
        Check(Names("договор аренды")[0] == "Договор аренды.pdf", "exact name first");
        Check(Names("аренды договор").Length == 2 && Names("открой договор").Length == 3, "any word order, verbs aside");
        Check(Names("договора").Length >= 2 && Names("догвор аренды").Length == 2, "another ending or a typo");
        Check(Names("договор 2024").SequenceEqual(["Договор аренды 2024.docx"]), "a number must match");
        Check(Names("договор 2025").Length == 0, "no guess for another year");
        Check(Names("договор pdf").All(name => name.EndsWith(".pdf")) && Names("договор pdf").Length == 2, "extension narrows the search");
        Check(Names("ljujdjh").Length > 0, "wrong keyboard layout");
        Check(Names("report")[0] == "ProjectReport-final.xlsx", "part of a joined word");
        Check(Names("счет").Length == 1 && Names("20240512").Length == 1, "folded letters and digits");
        Check(Names("не подписан").Length == 1 && Names("не открывай договор").Length == 0, "a blocking word only as part of a name");
        Check(Names("погода на завтра").Length == 0 && Names("д").Length == 0, "no files for other requests");
        var mixed = Search.Find("volume");
        Check(mixed[0].Id == Command.Volume && mixed[^1].Title == "volume.txt", "a command stays above a file");
        var hits = Search.FindScored("volume");
        Check(Search.Merge(hits, [new("OPEN_CALCULATOR", null, 0.9)]).Any(hit => hit.Item.Id == Command.File), "the model keeps files");
        FileIndex.SetForTest(Enumerable.Range(1, 30).Select(i => $@"C:\D\отчет {i}.pdf").ToArray());
        Check(Names("отчет").Length == Search.MaxFiles && Names("отчет")[0] == "отчет 1.pdf", "file limit, newest first");
        FileIndex.Set([]);
    }

    /// <summary>Records what actions ask the desktop to do, so checks can run them without side effects.</summary>
    class RecordingDesktop : DispatchProxy
    {
        public readonly List<string> Calls = [];

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Calls.Add($"{method!.Name}({string.Join(", ", args ?? [])})");
            return null;
        }
    }

    static void CheckPartialPack(string directory)
    {
        var packs = Directory.CreateDirectory(Path.Combine(directory, "partial-pack")).FullName;
        File.WriteAllText(Path.Combine(packs, "xx.json"),
            """{ "code": "xx", "name": "Partial", "ui": { "hint": "Custom", "closeLabel": null }, "search": { "leadingVerbs": ["zzopen"] } }""");
        try
        {
            Localization.Reload(packs);
            Localization.SetLanguage("xx", persist: false);
            Check(Localization.Ui is { Hint: "Custom", CloseLabel: "Close", BackLabel: "Back" }, "missing and null strings fall back to English");
            Check(Search.Find("zzopen notepad").First().Id == Command.Notepad, "search rebuilds its rules when packs change");
        }
        finally
        {
            Localization.Reload();
            Localization.SetLanguage("en", persist: false);
        }
    }

    static void CheckDesktopCalls()
    {
        static string Calls(Suggestion item)
        {
            var desktop = DispatchProxy.Create<IDesktop, RecordingDesktop>();
            item.Spec.Run(desktop, item);
            return string.Join("; ", ((RecordingDesktop)(object)desktop).Calls);
        }
        Check(Calls(Search.Find("volume 35").Single()) == "SetVolume(35)", "volume sets the requested level");
        Check(Calls(Search.Find("mute sound").First()) == "SetMute(True)", "mute mutes");
        Check(Calls(Search.Find("unmute sound").First()) == "SetMute(False)", "unmute unmutes");
        Check(Calls(Search.Find("2 + 2 * 5").Single()) == "CopyToClipboard(12)", "result is copied");
        Check(Calls(ActionCatalog.ForFile("a.pdf", "copy").Single()) == "CopyFile(a.pdf)", "file is copied");
        foreach (var spec in ActionCatalog.All)
            Check(Calls(spec.ToSuggestion(spec.SupportsPercent ? 0 : null)).Split("; ") is [{ Length: > 0 }], spec.Id + " makes one desktop call");
    }

    static void CheckModel(Palette palette)
    {
        using var model = new LocalModel();
        Suggestion? PredictTop(string text)
        {
            var preds = model.Predict(text, CancellationToken.None).GetAwaiter().GetResult();
            return Search.Merge([], preds).FirstOrDefault()?.Item;
        }
        // English core ML queries
        var enDownloads = PredictTop("show my downloaded files");
        Check(enDownloads?.Id == Command.Downloads, "en semantic downloads");
        Check(PredictTop("without sound")?.Id == Command.Mute, "en semantic without sound");
        Check(PredictTop("no audio")?.Id == Command.Mute, "en semantic no audio");
        Check(PredictTop("тишина")?.Id == Command.Mute, "multilingual semantic silence");
        Check(PredictTop("добавить громкости") is { Id: Command.Volume, Delta: 10 }, "ru semantic increase volume");
        Check(PredictTop("убавь громкость") is { Id: Command.Volume, Delta: -10 }, "ru semantic decrease volume");
        Check(PredictTop("decrease volume by 20") is { Id: Command.Volume, Delta: -20 }, "en semantic decrease volume delta");
        Check(PredictTop("set speaker volume to 45 percent")?.Percent == 45, "en semantic volume");
        Check(PredictTop("do not unmute sound") == null, "en reject negation");
        Check(PredictTop("weather forecast tomorrow") == null, "en reject weather");
        Check(PredictTop("close notepad") == null, "en unsupported");

        // Overlay (RU) ML queries
        var editor = PredictTop("хочу что-нибудь записать");
        Check(editor?.Id == Command.Notepad, "ru semantic editor");
        Check(PredictTop("хочу посмотреть что скачал")?.Id == Command.Downloads, "ru semantic downloads");
        Check(PredictTop("поставь громкость на 45 процентов")?.Percent == 45, "ru semantic volume");
        Check(PredictTop("сделай звук 30")?.Percent == 30, "ru semantic volume without percent sign");
        Check(PredictTop("не включай звук") == null, "ru reject negation");
        Check(PredictTop("погода на завтра") == null, "ru reject weather");
        Check(PredictTop("закрой блокнот") == null, "ru unsupported");

        var delayed = new TaskCompletionSource<ModelPrediction[]>();
        CancellationToken request = default;
        palette.Predict = (_, token) => { request = token; return delayed.Task; };
        palette.Query.Text = "I want to write a quick note";
        palette.Refresh();
        palette.Query.Text = "calculator";
        Check(request.IsCancellationRequested, "cancel pending request on typing");
        delayed.SetResult([new ModelPrediction("OPEN_EDITOR", null, 0.90)]);
        palette.Refresh();
        Check(((Row)palette.Results.Items[0]).Item.Id == Command.Calculator, "no stale suggestion");
        palette.Predict = (_, _) => Task.FromResult<ModelPrediction[]>([new ModelPrediction("OPEN_EDITOR", null, 0.90)]);
        palette.Query.Text = "I want to write a quick note";
        palette.Refresh();
        Check(((Row)palette.Results.Items[0]).Item.Id == Command.Notepad, "render model result");
    }

    static byte[] Encode(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    static void MakeIcon(string path)
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
            context.DrawImage((ImageSource)Application.Current.FindResource("Mark"), new Rect(0, 0, 64, 64));
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        byte[] png = Encode(bitmap);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(new byte[] { 0, 0, 1, 0, 1, 0, 64, 64, 0, 0, 1, 0, 32, 0 });
        writer.Write(png.Length);
        writer.Write(22);
        writer.Write(png);
    }
}
