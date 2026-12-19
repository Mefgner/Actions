using System;
using System.Windows;
using System.Windows.Controls;

namespace Actions;

public partial class SettingsWindow : Window
{
    readonly Action<ShortcutPreset> switchShortcut;
    readonly LocalWhisper? whisper;
    readonly Action refreshTray;
    bool loading = true;

    internal SettingsWindow(ShortcutPreset currentShortcut, Action<ShortcutPreset> switchShortcut, LocalWhisper? whisper, Action refreshTray)
    {
        this.switchShortcut = switchShortcut;
        this.whisper = whisper;
        this.refreshTray = refreshTray;
        InitializeComponent();
        LoadValues(currentShortcut);
        loading = false;
    }

    void LoadValues(ShortcutPreset currentShortcut)
    {
        var ui = Localization.Ui;

        ShortcutBox.Items.Clear();
        foreach (var preset in ShortcutPresets.All)
        {
            var item = new ComboBoxItem { Content = preset.FormatLabel(ui), Tag = preset };
            ShortcutBox.Items.Add(item);
            if (preset.Id == currentShortcut.Id) ShortcutBox.SelectedItem = item;
        }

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

        SearchEngineBox.Items.Clear();
        var activeEngine = WebTools.ActiveEngine.Id;
        foreach (var engine in WebTools.Engines)
        {
            var item = new ComboBoxItem { Content = engine.Name, Tag = engine.Id };
            SearchEngineBox.Items.Add(item);
            if (engine.Id == activeEngine) SearchEngineBox.SelectedItem = item;
        }

        StartupBox.IsChecked = StartupManager.IsStartupEnabled();

        if (whisper is { IsAvailable: true })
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
            foreach (var m in whisper.AvailableModels)
            {
                var item = new ComboBoxItem { Content = m.Label, Tag = m.Id };
                VoiceModelBox.Items.Add(item);
                if (whisper.ActiveModel?.Id.Equals(m.Id, StringComparison.OrdinalIgnoreCase) == true)
                    VoiceModelBox.SelectedItem = item;
            }
            VoiceModelBox.IsEnabled = whisper.AvailableModels.Count > 1;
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
            Localization.SetLanguage(code);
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

    void MicChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (MicBox.SelectedItem is ComboBoxItem { Tag: int id })
            Localization.SaveMicDeviceIndex(id);
    }

    void VoiceModelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || whisper == null) return;
        if (VoiceModelBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            whisper.SetModel(id);
            refreshTray();
        }
    }

    void DoneClick(object sender, RoutedEventArgs e) => Close();
}
