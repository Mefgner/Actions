using System;
using System.Threading.Tasks;
using System.Windows;

namespace ActionsSetup;

public partial class SetupWindow : Window
{
    readonly string installDir = InstallerEngine.DefaultInstallDir;

    public SetupWindow()
    {
        InitializeComponent();
        InstallPathText.Text = installDir;
        RefreshState();
    }

    void RefreshState()
    {
        bool installed = InstallerEngine.IsInstalled();
        InstallBtn.Content = installed ? "Update / Reinstall" : "Install";
        UninstallBtn.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        StartupBox.IsChecked = installed ? InstallerEngine.IsStartupEnabled() : true;
        StatusText.Text = installed
            ? "Actions is currently installed. You can update files, change startup settings, or uninstall."
            : "Ready to install Actions for your Windows user account.";
    }

    void SetBusy(bool busy)
    {
        InstallBtn.IsEnabled = !busy;
        UninstallBtn.IsEnabled = !busy;
        CloseBtn.IsEnabled = !busy;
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
            LaunchAfterInstall: LaunchBox.IsChecked == true);

        SetBusy(true);
        try
        {
            await Task.Run(() => InstallerEngine.Install(options, msg => Dispatcher.Invoke(() => StatusText.Text = msg)));
            RefreshState();
            StatusText.Text = options.StartWithWindows
                ? "Installed successfully. Actions will start automatically with Windows (press Ctrl + Alt + Space anytime)."
                : "Installed successfully. Press Ctrl + Alt + Space or open Actions from the Start Menu.";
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
            await Task.Run(() => InstallerEngine.Uninstall(installDir, msg => Dispatcher.Invoke(() => StatusText.Text = msg)));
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
