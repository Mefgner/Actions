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
internal static class Checks
{
    static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
    }

    static void CheckDoubleAlt()
    {
        const ushort alt = 0x12;
        var gesture = new DoubleAltGesture();
        bool Down(long ms) => gesture.Process(alt, false, false, false, ms);
        bool Up(long ms) => gesture.Process(alt, false, true, false, ms);
        bool Tap(long ms) => Down(ms) || Up(ms + 50);

        Check(!Tap(0) && !Down(140) && Up(190), "double Alt triggers on second release");
        Check(!Tap(240) && !Tap(900), "triple Alt and late second tap");
        gesture.Reset();
        Check(!Down(0) && !Up(500) && !Tap(550), "long Alt press");
        gesture.Reset();
        Check(!Down(0) && !Down(50) && !Down(100) && !Up(150) && !Tap(200), "repeated Alt downs");
        foreach (ushort key in new ushort[] { 0x09, 0x20, 0x41 })
        {
            gesture.Reset();
            Check(!Tap(0) && !Down(100) && !gesture.Process(key, false, false, false, 120)
                && !Up(150) && !Tap(200), "Alt chord cancels the gesture");
        }
        gesture.Reset();
        Check(!Tap(0) && !gesture.Process(alt, true, false, false, 100)
            && !gesture.Process(alt, true, true, false, 150) && !Tap(200), "right Alt / AltGr");
        gesture.Reset();
        Check(!Tap(0) && !gesture.Process(alt, false, false, true, 100)
            && !Up(150) && !Tap(200), "held modifier cancels double Alt");
        gesture.Reset();
        Check(!Tap(0) && !gesture.Process(0x41, false, false, false, 100)
            && !Tap(200), "typing between taps");
    }

    public static int Run(string directory, bool integration = false)
    {
        Directory.CreateDirectory(directory);
        string log = Path.Combine(directory, "check.txt");
        try
        {
            UsageHistory.ClearInMemoryForTest();
            CheckDoubleAlt();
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
            var altOnly = ShortcutPresets.Find(ShortcutPresets.DoubleAltId);
            Check(altOnly.IsDoubleAltOnly && ShortcutPresets.FallbackOrder(altOnly).All(p => !p.IsDoubleAltOnly),
                "double Alt is not a RegisterHotKey fallback");
            Check(ShortcutPresets.FallbackOrder(ShortcutPresets.Default)[1].Id == "ctrl+alt+space", "fallback to ctrl+alt+space");
            Check(Localization.FormatTemplate(Localization.Ui.ShortcutHint, ShortcutPresets.Default.FormatLabel(Localization.Ui)) == "Open  Alt + Space", "en shortcut label");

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

            // Voice transcript cleaning, WAV header & auto-gain normalization check
            Check(LocalWhisper.CleanTranscript("  [BLANK_AUDIO]  ") == null, "whisper ignore blank");
            Check(LocalWhisper.CleanTranscript(" (music) Volume 35. ") == "Volume 35", "whisper clean transcript");
            Check(VoiceCapture.BuildWav(new byte[3200]).Length == 3244, "wav header length");
            Check(VoiceCapture.ReadPcm(VoiceCapture.BuildWav(new byte[3200])).Length == 3200, "wav round trip");
            static byte[] Tone(double seconds, short level) => Enumerable.Range(0, (int)(seconds * 16000))
                .SelectMany(i => BitConverter.GetBytes((short)(i / 20 % 2 == 0 ? level : -level))).ToArray();
            byte[] pausedSpeech = [.. Tone(.6, 5), .. Tone(1, 4000), .. Tone(1.2, 5), .. Tone(1, 4000), .. Tone(1, 5)];
            var cut = VoiceCapture.Replay(VoiceCapture.BuildWav(pausedSpeech));
            Check(cut.SpeechDetected && cut.TotalFrames is >= 36 and <= 39, "capture stops after a long pause");
            Check(!VoiceCapture.Replay(VoiceCapture.BuildWav(Tone(7, 5))).SpeechDetected, "capture ignores silence");

            // Manual recordings keep pauses, drop quiet edges and ignore silence
            byte[] Manual(byte[] pcm) => VoiceCapture.ReadPcm(VoiceCapture.FinishManual(VoiceCapture.BuildWav(pcm))!);
            Check(Manual(pausedSpeech).Length >= 3.2 * 32000, "manual recording keeps a long pause");
            Check(Manual([.. Tone(5, 5), .. Tone(1, 4000), .. Tone(5, 5)]).Length is >= 32000 and < 3 * 32000, "manual recording drops quiet edges");
            Check(VoiceCapture.FinishManual(VoiceCapture.BuildWav(Tone(2, 5))) == null, "manual recording ignores silence");

            var quietPcm = new byte[4];
            quietPcm[0] = 0xD0; quietPcm[1] = 0x07; // +2000 sample
            var (normPcm, peakIn, gain) = VoiceCapture.NormalizePcm(quietPcm);
            short peakOut = (short)(normPcm[0] | (normPcm[1] << 8));
            Check(peakIn == 2000 && gain > 10.0 && peakOut >= 22000, "voice auto-gain normalization");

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
            Snapshot("home");
            palette.VoiceAvailable = true;
            var sample = Path.Combine(directory, "home.png");
            var example = RecentFiles.CreateTile(sample);
            Check(RecentFiles.Available(sample) && !RecentFiles.Supported(Path.ChangeExtension(sample, ".exe")), "document targets only");
            FileTile[] samples = [RecentFiles.CreateTile("Forma.pdf"), example, RecentFiles.CreateTile("Report.xlsx"), RecentFiles.CreateTile("Signal.wav"), RecentFiles.CreateTile("Graphic.svg")];
            Check(samples[0].Icon != null, "associated program icon for pdf");
            palette.SetShelf(new(samples, false));
            Snapshot("graphite");
            Check(palette.Tiles.Items.Count == 5 && palette.RailScrollableWidth > 0, "five scrolling files");
            Localization.SetLanguage("ru", persist: false);
            palette.ApplyLanguage(true);
            Snapshot("graphite-ru");
            Check(palette.MicLabel.Text == Localization.Ui.VoiceLabel && palette.MicLabel.Visibility == Visibility.Visible,
                "localized microphone label");
            ShortcutPreset? chosen = null;
            var settings = new SettingsWindow(ShortcutPresets.Default, p => chosen = p, null, () => { }, true, value => value);
            settings.ShortcutBox.SelectedItem = settings.ShortcutBox.Items.Cast<ComboBoxItem>().Single(x => Equals(x.Tag, altOnly));
            Check(chosen == altOnly, "double Alt in settings picker");
            settings.DisplayShortcut(altOnly, true);
            Check(settings.DoubleAltBox.Visibility == Visibility.Collapsed, "no redundant gesture in gesture-only mode");
            settings.DisplayShortcut(ShortcutPresets.Default, false);
            Check(settings.DoubleAltBox.Visibility == Visibility.Visible && settings.DoubleAltBox.IsChecked == false,
                "optional gesture alongside a chord");
            settings.Close();
            Check(palette.EffectText.Text == Localization.GetActiveActionLocale(nameof(Command.Downloads))?.Effect,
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
            palette.RecentTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            palette.Confirm();
            Check(palette.EmptyRecent.Visibility == Visibility.Visible && palette.Results.Items.Count == 0 &&
                confirmed == null, "empty recent tab never executes a previous row");
            foreach (var id in new[] { Command.Calculator, Command.Notepad, Command.Volume, Command.Calculator })
                UsageHistory.Record(ActionCatalog.All.First(spec => spec.Id == id).ToSuggestion(), "");
            palette.SelectCategory(true);
            Check(palette.Results.Items.Cast<Row>().Select(row => row.Item.Id).SequenceEqual(
                new[] { Command.Calculator, Command.Volume, Command.Notepad }), "recent commands in last-used order");
            Snapshot("recent-ru");
            foreach (var id in new[] { Command.Calculator, Command.Volume, Command.Notepad })
                Check(UsageHistory.TogglePin(id), "pin recent commands");
            palette.SelectCategory(false);
            Check(palette.Results.Items.Count == 3, "pinned tab populated");
            palette.RecentTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            palette.Confirm();
            Check(palette.Results.Visibility == Visibility.Collapsed && palette.Results.Items.Count == 0 &&
                palette.SelectionBar.Visibility == Visibility.Collapsed && palette.Footer.Visibility == Visibility.Collapsed &&
                palette.EmptyRecent.Visibility == Visibility.Visible && confirmed == null, "no pins in empty recent list");
            Snapshot("empty-recent-ru");
            foreach (var id in new[] { Command.Calculator, Command.Volume, Command.Notepad })
                UsageHistory.TogglePin(id);
            palette.SelectCategory(true);
            Check(palette.Results.Visibility == Visibility.Visible && ((Row)palette.Results.Items[0]).Item.Subtitle != null,
                "recent commands have timestamps");
            palette.Query.Text = "notepad";
            palette.Refresh();
            Check(palette.Categories.Visibility == Visibility.Collapsed && ((Row)palette.Results.Items[0]).Item.Id == Command.Notepad,
                "typing searches outside recent commands");
            palette.Query.Clear();
            Check(palette.Categories.Visibility == Visibility.Visible && ((Row)palette.Results.Items[0]).Item.Id == Command.Calculator,
                "clearing returns to recent commands");
            UsageHistory.ClearInMemoryForTest();
            palette.SelectCategory(false);
            var fileMenu = palette.CreateFileMenu(example);
            Check(fileMenu.Items.Count == 3 && confirmed == null, "file menu is a preview");
            ((MenuItem)fileMenu.Items[1]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(confirmed?.Id == Command.RevealFile && confirmed.Payload == sample, "file menu uses correct target");
            confirmed = null;
            palette.ChooseFile(null);
            Localization.SetLanguage("en", persist: false);
            palette.ApplyLanguage(true);
            palette.ChooseFile(example);
            Snapshot("file");
            Check(palette.FileChip.Visibility == Visibility.Visible && palette.Shelf.Visibility == Visibility.Collapsed &&
                palette.Results.Items.Count == 3 && confirmed == null, "select without running a file");
            palette.Query.Text = "calculator";
            palette.Confirm();
            Check(confirmed == null && palette.Results.Items.Count == 0, "no global fallback for selected file");
            palette.Query.Text = "copy";
            palette.Confirm();
            Check(confirmed?.Id == Command.CopyFile && confirmed.Payload == sample, "copy selected file payload");
            confirmed = null;
            palette.ChooseFile(example);
            palette.Navigate(Key.Down);
            palette.Navigate(Key.Enter);
            Check(confirmed?.Id == Command.RevealFile, "reveal file");
            confirmed = null;
            palette.ChooseFile(samples[0]);
            palette.Confirm();
            Check(confirmed == null && palette.Error.Visibility == Visibility.Visible, "missing file rejected");
            palette.ChooseFile(null);
            palette.TogglePin(ActionCatalog.All.First(a => a.Id == Command.Notepad).ToSuggestion());
            Check(Search.Find("").First().Id == Command.Notepad, "pin home command");
            Check(UsageHistory.TogglePin(Command.Downloads) && UsageHistory.TogglePin(Command.Calculator) &&
                !UsageHistory.TogglePin(Command.Mute) && UsageHistory.TogglePin(Command.Notepad), "pin limit and unpin");
            UsageHistory.ClearInMemoryForTest();
            palette.Refresh();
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
            Check(confirmed == null && palette.Volume.Value == 35, "preview before commit");
            palette.Navigate(Key.Tab);
            palette.Navigate(Key.Right);
            Check(palette.Query.Text == "volume 36" && confirmed == null, "keyboard adjustment");
            Snapshot("adjust");
            palette.Volume.Value = 42;
            palette.Confirm();
            Check(confirmed?.Percent == 42, "adjusted level");
            palette.Query.Text = "notepad";
            palette.Confirm();
            Check(confirmed?.Id == Command.Notepad, "flush latest input");
            confirmed = null;
            palette.Query.Text = "volume";
            palette.Confirm();
            Check(confirmed == null && palette.Volume.Value == 40, "bare volume");
            // Relative volume: text -> Enter (enter adjust mode) -> arrows / digits -> Enter (apply)
            palette.Query.Text = "louder";
            palette.Refresh();
            Check(confirmed == null && palette.Volume.Value == 50, "relative volume preview +10");
            palette.Confirm();
            Check(confirmed == null && palette.Volume.Value == 50, "first enter enters adjust mode");
            palette.Navigate(Key.Right);
            Check(confirmed == null && palette.Volume.Value == 51, "arrows adjust after enter");
            palette.ApplyTypedDigits("75");
            Check(confirmed == null && palette.Volume.Value == 75, "digits adjust directly");
            palette.BackspaceDigit();
            Check(confirmed == null && palette.Volume.Value == 7, "backspace drops digit");
            palette.BackspaceDigit();
            Check(confirmed == null && palette.Volume.Value == 0, "second backspace clears to zero");
            palette.ApplyTypedDigits("50");
            palette.Confirm();
            Check(confirmed?.Percent == 50, "second enter commits relative volume");
            confirmed = null;
            palette.Query.Text = "decrease volume by 15";
            palette.Refresh();
            Check(confirmed == null && palette.Volume.Value == 25, "relative volume preview -15");
            palette.Confirm();
            Check(confirmed == null, "first enter enters adjust mode on delta");
            palette.Confirm();
            Check(confirmed?.Percent == 25, "second enter commits -15");
            confirmed = null;
            palette.Query.Text = "volume -1";
            palette.Confirm();
            Check(confirmed == null && palette.Results.Items.Count == 0, "ignore stale action");
            Snapshot("empty");
            palette.Query.Text = "450 + 15%";
            palette.Refresh();
            Snapshot("calc");
            ThemeManager.Apply("dark");
            palette.Query.Text = "";
            palette.Refresh();
            Snapshot("dark");
            // Exercise the last row against the rounded edge with a verb, Return and pin visible.
            palette.SetShelf(new([], false));
            Localization.SetLanguage("ru", persist: false);
            foreach (var id in new[] { Command.Downloads, Command.Volume, Command.LockScreen })
                Check(UsageHistory.TogglePin(id), "pin preview command");
            palette.ApplyLanguage(true);
            palette.Navigate(Key.Down);
            palette.Navigate(Key.Down);
            Snapshot("selection-dark", transparent: true);
            palette.SetShelf(new(samples, false));
            Check(palette.SelectionBar.Height == 44 && palette.EffectText.Text == Localization.GetActiveActionLocale(nameof(Command.LockScreen))?.Effect,
                "constant-height highlight and current command description");
            Snapshot("graphite-dark-ru");
            var report = samples[0] with { FilePath = @"C:\Documents\Итоги проекта за декабрь.pdf", LastWriteUtcSeconds = 1782864000 };
            var sheet = samples[2] with { FilePath = @"C:\Downloads\Итоги проекта за декабрь.xlsx", LastWriteUtcSeconds = 1782864000 };
            palette.SetShelf(new([report, sheet, example, samples[3], samples[4]], false));
            Snapshot("long-files-ru");
            var card = (ContentPresenter)palette.Tiles.ItemContainerGenerator.ContainerFromIndex(1);
            var more = (Button)palette.Tiles.ItemTemplate.FindName("More", card);
            var meta = (TextBlock)palette.Tiles.ItemTemplate.FindName("MetaText", card);
            var textWidth = meta.ActualWidth;
            more.Visibility = Visibility.Visible;
            Snapshot("file-menu-button-ru");
            double gap = more.TranslatePoint(new Point(), meta).X - meta.ActualWidth;
            Check(textWidth > 0 && meta.ActualWidth == textWidth && gap >= 0,
                $"menu fits beside file metadata (width {textWidth} -> {meta.ActualWidth}, gap {gap})");
            palette.ScrollNext.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            palette.ScrollNext.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Snapshot("last-files-ru");
            Check(!palette.ScrollNext.IsEnabled && palette.ScrollBack.IsEnabled, "file rail stops at last file");
            palette.ChooseFile(sheet);
            Snapshot("long-file-ru");
            Check(Equals(palette.ChipTitle.Content, sheet) && sheet.Stem + sheet.Suffix == sheet.Name, "keep selected filename intact");
            palette.ChooseFile(null);
            palette.Navigate(Key.Down);
            palette.Navigate(Key.Down);
            palette.SetShelf(new([], false));
            ThemeManager.Apply("light");
            Snapshot("selection-light", transparent: true);
            UsageHistory.ClearInMemoryForTest();
            Localization.SetLanguage("en", persist: false);
            palette.ApplyLanguage(true);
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

    public static int WindowCycle(Palette palette, bool registered, HwndSourceHook handler, nint hwnd,
        bool doubleAltEnabled, Action<ushort, ushort, long> processKey, ShortcutPreset active,
        Func<ShortcutPreset, bool> tryShortcut, string log)
    {
        try
        {
            Check(registered, "Global shortcut unavailable");
            Check(doubleAltEnabled == (active.IsDoubleAltOnly || UserSettings.LoadDoubleAltEnabled()), "Double Alt registration failed");
            long time = 0;
            void DoubleTap(ushort flags = 0)
            {
                for (int i = 0; i < 2; i++)
                {
                    processKey(0x12, flags, time);
                    processKey(0x12, (ushort)(flags | 1), time + 50);
                    time += 120;
                }
                time += 500;
            }
            void Toggle()
            {
                if (active.IsDoubleAltOnly) { DoubleTap(); return; }
                bool handled = false;
                handler(hwnd, 0x0312, 512, 0, ref handled);
                Check(handled, "shortcut handler");
            }
            int calls = 0;
            palette.Execute = _ => calls++;
            Toggle();
            Check(palette.IsVisible, "first show");
            int fileCount = palette.Tiles.Items.Count;
            if (fileCount > 0)
            {
                palette.UpdateLayout();
                Check(fileCount <= 5 && palette.Shelf.IsVisible, "home file shelf");
                var menu = palette.CreateFileMenu((FileTile)palette.Tiles.Items[0]);
                menu.PlacementTarget = palette.Tiles;
                menu.IsOpen = true;
                menu.UpdateLayout();
                Check(menu.IsOpen && menu.ActualHeight > 40 && calls == 0, "file menu renders without executing");
                menu.IsOpen = false;
                palette.ChooseFile((FileTile)palette.Tiles.Items[0]);
                Check(palette.FileChip.IsVisible && !palette.Shelf.IsVisible && calls == 0, "selected file chip");
                palette.ChooseFile(null);
                Check(palette.Shelf.IsVisible, "back to file shelf");
            }
            palette.Query.Text = "calculator";
            Check(!palette.Shelf.IsVisible, "hide shelf on search");
            palette.Navigate(Key.Enter);
            Check(calls == 1 && !palette.IsVisible, "dismiss after command");
            Toggle();
            Check(palette.IsVisible && palette.Query.Text == "" && palette.Results.Items.Count == 3, "reopen");
            Toggle();
            Check(!palette.IsVisible && calls == 1, "hide without repeating action");
            var gesture = ShortcutPresets.Find(ShortcutPresets.DoubleAltId);
            Check(tryShortcut(gesture), "enable double Alt only");
            bool stale = false;
            handler(hwnd, 0x0312, 512, 0, ref stale);
            Check(!stale && !palette.IsVisible, "gesture-only mode ignores chord");
            DoubleTap(2);
            Check(!palette.IsVisible, "right Alt does not open the palette");
            DoubleTap();
            Check(palette.IsVisible, "double left Alt opens the palette");
            DoubleTap();
            Check(!palette.IsVisible && calls == 1, "double left Alt hides without executing");
            if (!active.IsDoubleAltOnly)
            {
                Check(tryShortcut(active), "return to chord only");
                DoubleTap();
                Check(!palette.IsVisible, "chord alone ignores double tap");
                Toggle();
                Check(palette.IsVisible, "re-registered chord");
                Toggle();
            }
            File.WriteAllText(log, $"OK - {active.Id}, files: {fileCount}, double Alt only and shortcut isolation. Simulated input.");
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
        palette.Query.Text = "volume 4";
        palette.Refresh();
        palette.Query.Text = "volume 45";
        Check(palette.Editor.Visibility == Visibility.Visible, "slider stays between keystrokes");
        palette.Refresh();
        Check(palette.Editor.IsHitTestVisible && palette.Volume.Value == 45, "slider follows the query");
        AppIndex.SetForTest("Steam", "SteamVR");
        palette.Query.Text = "steam";
        palette.Refresh();
        palette.Navigate(Key.Down);
        palette.Refresh();
        palette.Confirm();
        Check(executed()?.Payload == "SteamVR.lnk", "selected shortcut survives refresh");
        AppIndex.SetForTest();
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
