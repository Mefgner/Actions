using System;
using System.Windows;
using System.Windows.Controls;

namespace Actions;

/// <summary>The settings dialog.</summary>
public partial class SettingsWindow : Window
{
    readonly Action<ShortcutPreset> switchShortcut;
    readonly Action refreshTray;
    bool loading = true;

    readonly Func<bool, bool> setDoubleAltEnabled;

    internal SettingsWindow(ShortcutPreset currentShortcut, Action<ShortcutPreset> switchShortcut,
        Action refreshTray, bool doubleAltEnabled, Func<bool, bool> setDoubleAltEnabled)
    {
        this.switchShortcut = switchShortcut;
        this.refreshTray = refreshTray;
        this.setDoubleAltEnabled = setDoubleAltEnabled;
        InitializeComponent();
        DisplayShortcut(currentShortcut, doubleAltEnabled);
        LoadValues();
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
        if (!loading) UserSettings.SaveShowFiles(ShowFilesBox.IsChecked == true);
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
        ShowFilesBox.IsChecked = UserSettings.ShowFiles;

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

        var activeTheme = UserSettings.LoadTheme() ?? ThemeManager.DefaultMode;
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
            UserSettings.SaveTheme(mode);
            ThemeManager.Apply(mode);
        }
    }

    void SearchEngineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (SearchEngineBox.SelectedItem is ComboBoxItem { Tag: string id })
        {
            UserSettings.SaveSearchEngine(id);
            refreshTray();
        }
    }

    void StartupChanged(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        StartupManager.SetStartupEnabled(StartupBox.IsChecked == true);
        refreshTray();
    }

    void DoneClick(object sender, RoutedEventArgs e) => Close();
}
