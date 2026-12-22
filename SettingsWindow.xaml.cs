using System;
using System.Windows;
using System.Windows.Controls;

namespace Actions;

/// <summary>The settings dialog.</summary>
public partial class SettingsWindow : Window
{
    readonly Action<ShortcutPreset> switchPrimary;
    readonly Action<DoubleTap> switchSecondary;
    readonly Action refreshTray;
    bool loading = true;

    internal SettingsWindow(ShortcutPreset primary, Action<ShortcutPreset> switchPrimary,
        DoubleTap secondary, Action<DoubleTap> switchSecondary, Action refreshTray)
    {
        this.switchPrimary = switchPrimary;
        this.switchSecondary = switchSecondary;
        this.refreshTray = refreshTray;
        InitializeComponent();
        DisplayShortcuts(primary, secondary);
        LoadValues();
        loading = false;
    }

    void ShowFilesChanged(object sender, RoutedEventArgs e)
    {
        if (!loading) UserSettings.SaveShowFiles(ShowFilesBox.IsChecked == true);
    }

    internal void DisplayShortcuts(ShortcutPreset primary, DoubleTap secondary)
    {
        bool wasLoading = loading;
        loading = true;
        var ui = Localization.Ui;
        PrimaryLabel.Text = ui.PrimaryShortcut;
        SecondaryLabel.Text = ui.SecondaryShortcut;
        Fill(PrimaryBox, ShortcutPresets.All, p => p.FormatLabel(ui), primary);
        Fill(SecondaryBox, ShortcutPresets.DoubleTaps, p => p.FormatLabel(ui), secondary);
        loading = wasLoading;

        static void Fill<T>(ComboBox box, T[] choices, Func<T, string> format, T current) where T : class
        {
            box.Items.Clear();
            foreach (var choice in choices)
                box.Items.Add(new ComboBoxItem { Tag = choice, Content = format(choice), IsSelected = choice == current });
        }
    }

    void LoadValues()
    {
        ShowFilesText.Text = Localization.Ui.ShowFiles;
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

    void PrimaryChanged(object sender, SelectionChangedEventArgs e)
    {
        // Choosing refreshes this list, which must not happen while it reports the choice.
        if (!loading && PrimaryBox.SelectedItem is ComboBoxItem { Tag: ShortcutPreset preset })
            Dispatcher.BeginInvoke(() => switchPrimary(preset));
    }

    void SecondaryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && SecondaryBox.SelectedItem is ComboBoxItem { Tag: DoubleTap tap })
            Dispatcher.BeginInvoke(() => switchSecondary(tap));
    }

    void LanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        if (LanguageBox.SelectedItem is ComboBoxItem { Tag: string code })
        {
            Localization.SetLanguage(code);
            if (PrimaryBox.SelectedItem is ComboBoxItem { Tag: ShortcutPreset primary } && SecondaryBox.SelectedItem is ComboBoxItem { Tag: DoubleTap secondary })
                DisplayShortcuts(primary, secondary);
            ShowFilesText.Text = Localization.Ui.ShowFiles;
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
