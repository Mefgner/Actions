using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Actions;

internal static class Checks
{
    static void Check(bool valid, string name)
    {
        if (!valid) throw new InvalidOperationException(name);
    }

    public static int Run(string directory, bool integration = false)
    {
        Directory.CreateDirectory(directory);
        string log = Path.Combine(directory, "check.txt");
        try
        {
            UsageHistory.ClearInMemoryForTest();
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

            // 2. Verify overlays (locales/*.json) layer cleanly on top of English core.
            Localization.Reload();
            Localization.SetLanguage("en", persist: false);
            Check(Localization.Overlays.Any(p => p.Code == "ru"), "ru overlay discovered");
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

            // Shortcut presets & fallback order check
            Check(ShortcutPresets.Default.Id == "alt+space", "default shortcut alt+space");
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
            var quietPcm = new byte[4];
            quietPcm[0] = 0xD0; quietPcm[1] = 0x07; // +2000 sample
            var (normPcm, peakIn, gain) = VoiceCapture.NormalizePcm(quietPcm);
            short peakOut = (short)(normPcm[0] | (normPcm[1] << 8));
            Check(peakIn == 2000 && gain > 10.0 && peakOut >= 22000, "voice auto-gain normalization");

            // UI switching check (en -> ru -> en)
            Localization.SetLanguage("ru", persist: false);
            Check(ActionCatalog.Home[0].Title == "Загрузки" && Localization.Ui.Hint == "Что сделать?", "ru ui overlay");
            Localization.SetLanguage("en", persist: false);
            Check(ActionCatalog.Home[0].Title == "Downloads" && Localization.Ui.Hint == "What to do?", "back to en ui");

            Suggestion? confirmed = null;
            var palette = new Palette { Execute = item => confirmed = item, ReadVolume = () => 40, RecordUsageHistory = false };
            void Snapshot(string name)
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
                bitmap.Render(drawing);
                bitmap.Render(root);
                File.WriteAllBytes(Path.Combine(directory, name + ".png"), Encode(bitmap));
            }
            Snapshot("home");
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
            ThemeManager.Apply("light");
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

    public static int WindowCycle(Palette palette, bool registered, HwndSourceHook handler, nint hwnd, string log)
    {
        try
        {
            Check(registered, "Global shortcut unavailable");
            void Toggle()
            {
                bool handled = false;
                handler(hwnd, 0x0312, 512, 0, ref handled);
                Check(handled, "shortcut handler");
            }
            int calls = 0;
            palette.Execute = _ => calls++;
            Toggle();
            Check(palette.IsVisible, "first show");
            palette.Query.Text = "calculator";
            palette.Navigate(Key.Enter);
            Check(calls == 1 && !palette.IsVisible, "dismiss after command");
            Toggle();
            Check(palette.IsVisible && palette.Query.Text == "" && palette.Results.Items.Count == 3, "reopen");
            Toggle();
            Check(!palette.IsVisible && calls == 1, "hide without repeating action");
            File.WriteAllText(log, "OK - hotkey registered, handler opened window, command dismissed, handler reopened and hid window.");
            return 0;
        }
        catch (Exception ex)
        {
            File.WriteAllText(log, ex.ToString());
            return 1;
        }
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
