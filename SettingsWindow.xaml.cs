using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Actions;

public partial class SettingsWindow : Window
{
    readonly Action<ShortcutPreset> switchShortcut;
    readonly LocalVoiceInput? voice;
    readonly Action refreshTray;
    CancellationTokenSource? micTestCts;
    bool loading = true;

    readonly Func<bool, bool> setDoubleAltEnabled;

    internal SettingsWindow(ShortcutPreset currentShortcut, Action<ShortcutPreset> switchShortcut, LocalVoiceInput? voice,
        Action refreshTray, bool doubleAltEnabled, Func<bool, bool> setDoubleAltEnabled)
    {
        this.switchShortcut = switchShortcut;
        this.voice = voice;
        this.refreshTray = refreshTray;
        this.setDoubleAltEnabled = setDoubleAltEnabled;
        InitializeComponent();
        DisplayShortcut(currentShortcut, doubleAltEnabled);
        ApplySpeechLabels();
        LoadValues();
        Localization.LanguageChanged += ApplySpeechLabels;
        Closed += (_, _) =>
        {
            Localization.LanguageChanged -= ApplySpeechLabels;
            StopMicTest();
        };
        loading = false;
    }

    void DoubleAltChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        bool actual = setDoubleAltEnabled(DoubleAltBox.IsChecked == true);
        if (DoubleAltBox.IsChecked == actual) return;
        loading = true;
        DoubleAltBox.IsChecked = actual;
        loading = false;
    }

    void ShowFilesChanged(object sender, RoutedEventArgs e)
    {
        if (!loading) Localization.SaveShowFiles(ShowFilesBox.IsChecked == true);
    }

    internal void DisplayShortcut(ShortcutPreset currentShortcut, bool doubleAltEnabled)
    {
        bool wasLoading = loading;
        loading = true;
        var ui = Localization.Ui;
        ShortcutLabel.Text = ui.TrayShortcut;
        DoubleAltBox.IsChecked = doubleAltEnabled;
        DoubleAltBox.Visibility = currentShortcut.IsDoubleAltOnly ? Visibility.Collapsed : Visibility.Visible;
        DoubleAltBox.Content = ui.DoubleAlt;
        if (ShortcutBox.Items.Count == 0)
            foreach (var preset in ShortcutPresets.All)
                ShortcutBox.Items.Add(new ComboBoxItem { Tag = preset });
        foreach (ComboBoxItem item in ShortcutBox.Items)
        {
            var preset = (ShortcutPreset)item.Tag;
            item.Content = preset.FormatLabel(ui);
            if (preset.Id == currentShortcut.Id) ShortcutBox.SelectedItem = item;
        }
        loading = wasLoading;
    }

    void LoadValues()
    {
        ShowFilesBox.Content = Localization.Ui.ShowFiles;
        ShowFilesBox.IsChecked = Localization.ShowFiles;

        LanguageBox.Items.Clear();
        var enItem = new ComboBoxItem { Content = "English", Tag = "en" };
        LanguageBox.Items.Add(enItem);
        if (Localization.ActiveCode == "en") LanguageBox.SelectedItem = enItem;
        foreach (var pack in Localization.Overlays)
        {
            var item = new ComboBoxItem { Content = pack.Name, Tag = pack.Code };
            LanguageBox.Items.Add(item);
            if (Localization.ActiveCode.Equals(pack.Code, StringComparison.OrdinalIgnoreCase))
                LanguageBox.SelectedItem = item;
        }

        var activeTheme = Localization.LoadTheme();
        for (int i = 0; i < ThemeBox.Items.Count; i++)
        {
            if (ThemeBox.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, activeTheme, StringComparison.OrdinalIgnoreCase))
            {
                ThemeBox.SelectedIndex = i;
                break;
            }
        }
        if (ThemeBox.SelectedIndex < 0) ThemeBox.SelectedIndex = 0;

        SearchEngineBox.Items.Clear();
        var activeEngine = WebTools.ActiveEngine.Id;
        foreach (var engine in WebTools.Engines)
        {
            var item = new ComboBoxItem { Content = engine.Name, Tag = engine.Id };
            SearchEngineBox.Items.Add(item);
            if (engine.Id == activeEngine) SearchEngineBox.SelectedItem = item;
        }

        StartupBox.IsChecked = StartupManager.IsStartupEnabled();

        if (voice is { IsAvailable: true })
        {
            VoiceCard.Visibility = Visibility.Visible;
            AutoListenBox.IsChecked = Localization.LoadAutoListen();

            MicBox.Items.Clear();
            int savedMic = Localization.LoadMicDeviceIndex();
            var defItem = new ComboBoxItem { Content = "System default microphone", Tag = -1 };
            MicBox.Items.Add(defItem);
            if (savedMic == -1) MicBox.SelectedItem = defItem;
            var devices = VoiceCapture.ListInputDevices();
            for (int i = 0; i < devices.Length; i++)
            {
                var item = new ComboBoxItem { Content = devices[i], Tag = i };
                MicBox.Items.Add(item);
                if (savedMic == i) MicBox.SelectedItem = item;
            }
            if (MicBox.SelectedItem == null) MicBox.SelectedItem = defItem;

            VoiceModelBox.Items.Clear();
            var whisper = voice.Whisper;
            foreach (var m in whisper.AvailableModels)
            {
                var item = new ComboBoxItem { Content = m.Label, Tag = m.Id };
                VoiceModelBox.Items.Add(item);
                if (whisper.ActiveModel?.Id.Equals(m.Id, StringComparison.OrdinalIgnoreCase) == true)
                    VoiceModelBox.SelectedItem = item;
            }
            DisplaySpeechEngine();
        }
    }

    void ShortcutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (ShortcutBox.SelectedItem is ComboBoxItem { Tag: ShortcutPreset preset })
            switchShortcut(preset);
    }

    void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (LanguageBox.SelectedItem is ComboBoxItem { Tag: string code })
        {
            Localization.SetLanguage(code);
            if (ShortcutBox.SelectedItem is ComboBoxItem { Tag: ShortcutPreset preset })
                DisplayShortcut(preset, DoubleAltBox.IsChecked == true);
            ShowFilesBox.Content = Localization.Ui.ShowFiles;
        }
    }

    void ThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string mode })
        {
            Localization.SaveTheme(mode);
            ThemeManager.Apply(mode);
        }
    }

    void SearchEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (SearchEngineBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            Localization.SaveSearchEngine(id);
            refreshTray();
        }
    }

    void StartupChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        StartupManager.SetStartupEnabled(StartupBox.IsChecked == true);
        refreshTray();
    }

    void AutoListenChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        Localization.SaveAutoListen(AutoListenBox.IsChecked == true);
        refreshTray();
    }

    void ApplySpeechLabels()
    {
        var ui = Localization.Ui;
        SpeechEngineLabel.Text = ui.SpeechEngine;
        SpeechLanguageLabel.Text = ui.SpeechLanguage;
        AutoSpeechLanguage.Content = ui.SpeechLanguageAuto;
        RussianSpeechLanguage.Content = ui.SpeechLanguageRussian;
        EnglishSpeechLanguage.Content = ui.SpeechLanguageEnglish;
    }

    void DisplaySpeechEngine()
    {
        if (voice == null) return;
        WhisperSpeechEngine.IsEnabled = voice.Whisper.IsAvailable;
        ParakeetSpeechEngine.IsEnabled = voice.ParakeetAvailable;
        SpeechEngineBox.SelectedValue = voice.Engine;
        VoiceModelBox.IsEnabled = !voice.UsesParakeet && voice.Whisper.AvailableModels.Count > 1;
        SpeechLanguageBox.IsEnabled = !voice.UsesParakeet;
        SpeechLanguageBox.SelectedValue = voice.UsesParakeet ? "auto" : Localization.LoadSpeechLanguage();
    }

    void SpeechEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || voice == null || SpeechEngineBox.SelectedItem is not ComboBoxItem { Tag: string engine })
            return;
        voice.SetEngine(engine);
        loading = true;
        DisplaySpeechEngine();
        loading = false;
        refreshTray();
    }

    void SpeechLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && SpeechLanguageBox.SelectedItem is ComboBoxItem { Tag: string language })
            Localization.SaveSpeechLanguage(language);
    }

    void MicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (MicBox.SelectedItem is ComboBoxItem { Tag: int id })
        {
            Localization.SaveMicDeviceIndex(id);
            if (micTestCts != null)
            {
                StopMicTest();
                StartMicTest();
            }
        }
    }

    void TestMicClick(object sender, RoutedEventArgs e)
    {
        if (micTestCts != null) StopMicTest();
        else StartMicTest();
    }

    void StartMicTest()
    {
        StopMicTest();
        int deviceId = MicBox.SelectedItem is ComboBoxItem { Tag: int id } ? id : -1;
        var cts = new CancellationTokenSource();
        micTestCts = cts;
        TestMicBtn.Content = "Stop Test";
        _ = VoiceCapture.MonitorLevelAsync(deviceId, level =>
            Dispatcher.BeginInvoke(() =>
            {
                if (micTestCts == cts)
                    MicMeterFill.Width = Math.Max(4, MicMeterHost.ActualWidth * level);
            }), cts.Token);
    }

    void StopMicTest()
    {
        if (micTestCts != null)
        {
            micTestCts.Cancel();
            micTestCts.Dispose();
            micTestCts = null;
        }
        TestMicBtn.Content = "Test Mic";
        MicMeterFill.Width = 0;
    }

    void VoiceModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || voice == null) return;
        if (VoiceModelBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            voice.Whisper.SetModel(id);
            refreshTray();
        }
    }

    void DoneClick(object sender, RoutedEventArgs e) => Close();
}
