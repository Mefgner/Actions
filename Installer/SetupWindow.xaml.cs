using System;
using System.Windows;
using System.Windows.Controls;

namespace ActionsSetup;

public partial class SetupWindow : Window
{
    readonly string installDir = InstallerEngine.DefaultInstallDir;
    readonly bool offersVoice = InstallerEngine.PayloadHasVoice();

    public SetupWindow()
    {
        InitializeComponent();
        InstallPathText.Text = installDir;
        VoiceCard.Visibility = offersVoice ? Visibility.Visible : Visibility.Collapsed;
        RefreshState();
    }

    VoiceModelChoice SelectedVoiceModel()
    {
        if (!offersVoice) return VoiceModelChoice.None;
        if (VoiceModelBox.SelectedItem is ComboBoxItem item && item.Tag is string tag &&
            Enum.TryParse<VoiceModelChoice>(tag, out var choice))
            return choice;
        return VoiceModelChoice.Base;
    }

    void SelectVoiceModel(VoiceModelChoice choice)
    {
        for (int i = 0; i < VoiceModelBox.Items.Count; i++)
        {
            if (VoiceModelBox.Items[i] is ComboBoxItem item &&
                string.Equals(item.Tag as string, choice.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                VoiceModelBox.SelectedIndex = i;
                break;
            }
        }
        UpdateAutoListenEnabled();
    }

    void VoiceModelChanged(object sender, SelectionChangedEventArgs e) => UpdateAutoListenEnabled();

    void UpdateAutoListenEnabled()
    {
        if (AutoListenBox == null) return;
        AutoListenBox.IsEnabled = SelectedVoiceModel() != VoiceModelChoice.None;
    }

    void RefreshState()
    {
        bool installed = InstallerEngine.IsInstalled();
        InstallBtn.Content = installed ? "Update / Reinstall" : "Install";
        UninstallBtn.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        StartupBox.IsChecked = installed ? InstallerEngine.IsStartupEnabled() : true;
        if (installed)
            SelectVoiceModel(InstallerEngine.DetectInstalledVoiceModel(installDir));
        else
            SelectVoiceModel(VoiceModelChoice.Base);
        StatusText.Text = installed
            ? "Actions is currently installed. You can update it, change startup settings or uninstall."
            : "Ready to install Actions for your Windows user account.";
    }

    void SetBusy(bool busy)
    {
        InstallBtn.IsEnabled = !busy;
        UninstallBtn.IsEnabled = !busy;
        CloseBtn.IsEnabled = !busy;
        VoiceModelBox.IsEnabled = !busy;
        AutoListenBox.IsEnabled = !busy && SelectedVoiceModel() != VoiceModelChoice.None;
        StartupBox.IsEnabled = !busy;
        ShortcutBox.IsEnabled = !busy;
        LaunchBox.IsEnabled = !busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    async void InstallClick(object sender, RoutedEventArgs e)
    {
        var options = new InstallOptions(
            InstallDir: installDir,
            StartWithWindows: StartupBox.IsChecked == true,
            CreateStartMenuShortcut: ShortcutBox.IsChecked == true,
            LaunchAfterInstall: LaunchBox.IsChecked == true,
            VoiceModel: SelectedVoiceModel(),
            AutoListen: AutoListenBox.IsChecked == true);

        SetBusy(true);
        try
        {
            await InstallerEngine.InstallAsync(options, msg => Dispatcher.Invoke(() => StatusText.Text = msg));
            RefreshState();
            StatusText.Text = options.StartWithWindows
                ? "Installed successfully. Actions will start automatically with Windows (press Alt + Space anytime)."
                : "Installed successfully. Press Alt + Space or open Actions from the Start Menu.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Installation failed: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    async void UninstallClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Uninstall Actions and remove its Windows Startup entry and Start Menu shortcut?",
            "Actions Setup", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        SetBusy(true);
        try
        {
            await System.Threading.Tasks.Task.Run(() =>
                InstallerEngine.Uninstall(installDir, msg => Dispatcher.Invoke(() => StatusText.Text = msg)));
            RefreshState();
            StatusText.Text = "Actions has been uninstalled.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Uninstall failed: {ex.Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    void CloseClick(object sender, RoutedEventArgs e) => Close();
}
