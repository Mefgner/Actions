using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Actions;

/// <summary>Starts the single instance and wires the palette, hotkeys, tray and model together.</summary>
public partial class App : Application
{
    const string ShowSignalName = @"Local\Actions.Palette.1";
    const string QuitSignalName = @"Local\Actions.Palette.Quit.1";

    EventWaitHandle? signal;
    EventWaitHandle? quitSignal;
    RegisteredWaitHandle? subscription;
    RegisteredWaitHandle? quitSubscription;
    Forms.NotifyIcon? tray;
    Hotkeys? hotkeys;
    LocalModel? model;
    Palette? palette;
    SettingsWindow? settingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Apply();
        if (e.Args is ["--check" or "--check-model", var directory])
        {
            Shutdown(Checks.Run(Path.GetFullPath(directory), e.Args[0] == "--check-model"));
            return;
        }
        if (e.Args is ["--check-scenarios", var scenarioDir])
        {
            Shutdown(ScenarioChecks.Run(Path.GetFullPath(scenarioDir)));
            return;
        }
        if (e.Args is ["--check-scenarios", var scenarioDir2, var scenarioFile])
        {
            Shutdown(ScenarioChecks.Run(Path.GetFullPath(scenarioDir2), scenarioFile));
            return;
        }
        if (e.Args is ["--check-voice", var voiceDir])
        {
            int result = 1; // Stays when this build has no voice input
            DiagnoseVoice(Path.GetFullPath(voiceDir), ref result);
            Shutdown(result);
            return;
        }
        if (e.Args.Contains("--quit", StringComparer.OrdinalIgnoreCase))
        {
            SignalRunningInstanceToQuit();
            Shutdown(0);
            return;
        }
        if (e.Args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase))
        {
            bool quiet = e.Args.Contains("--quiet", StringComparer.OrdinalIgnoreCase);
            if (!quiet && MessageBox.Show(Localization.Ui.UninstallConfirm, "Actions",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                Shutdown(0);
                return;
            }
            SignalRunningInstanceToQuit();
            Thread.Sleep(250);
            Shutdown(StartupManager.UninstallSelf(quiet));
            return;
        }

        bool background = e.Args.Contains("--background", StringComparer.OrdinalIgnoreCase);

        signal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName, out bool first);
        if (!first)
        {
            if (!background) signal.Set();
            Shutdown();
            return;
        }
        quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, QuitSignalName);

        model = new LocalModel();
        StartMenu.RefreshAsync();
        WindowsActions.OnOpenSettings = () => Dispatcher.BeginInvoke(ShowSettings);
        palette = new Palette
        {
            Predict = model.Predict,
            OnPresent = model.WarmUp,
            VoiceAvailable = false
        };
        StartVoice(palette);
        MainWindow = palette;
        palette.Closed += (_, _) => Shutdown();
        var handle = new WindowInteropHelper(palette).EnsureHandle();
        hotkeys = new Hotkeys(handle, TogglePalette);
        palette.OpenWith = () => hotkeys.Label;
        HwndSource.FromHwnd(handle)!.AddHook(hotkeys.Hook);
        hotkeys.Start(ShortcutPresets.Find(UserSettings.LoadSavedShortcut()), ShortcutPresets.FindDoubleTap(UserSettings.LoadDoubleTap()));
        subscription = ThreadPool.RegisterWaitForSingleObject(signal,
            (_, _) => Dispatcher.BeginInvoke(palette.Present), null, Timeout.Infinite, false);
        quitSubscription = ThreadPool.RegisterWaitForSingleObject(quitSignal,
            (_, _) => Dispatcher.BeginInvoke(() => Shutdown(0)), null, Timeout.Infinite, false);

        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Visible = true
        };
        tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left) palette.Present();
        };
        RebuildTray();
        Localization.LanguageChanged += RebuildTray;
        SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
        palette.ApplyLanguage();

        if (e.Args is ["--check-window", var log])
        {
            palette.Opacity = 0;
            palette.ShowActivated = false;
            Dispatcher.BeginInvoke(async () =>
            {
                await palette.LoadFilesAsync();
                Shutdown(Checks.WindowCycle(palette, hotkeys, handle, log));
            });
            return;
        }

        if (background) _ = palette.LoadFilesAsync();
        if (!background)
        {
            palette.Present();
            model.WarmUp();
        }
    }

    static void SignalRunningInstanceToQuit()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(QuitSignalName, out var existing))
            {
                using (existing) existing.Set();
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException) { }
    }

    void SwitchPrimary(ShortcutPreset next)
    {
        bool success = hotkeys!.SetPrimary(next);
        if (success) UserSettings.SaveShortcut(next.Id);
        ShortcutsChanged();
        if (success) return;
        var ui = Localization.Ui;
        tray?.ShowBalloonTip(3000, "Actions",
            Localization.FormatTemplate(ui.ShortcutBusy, next.FormatLabel(ui)),
            Forms.ToolTipIcon.Warning);
    }

    void SwitchSecondary(DoubleTap next)
    {
        if (hotkeys!.SetSecondary(next)) UserSettings.SaveDoubleTap(next.Id);
        ShortcutsChanged();
    }

    void ShortcutsChanged()
    {
        palette?.ApplyLanguage();
        settingsWindow?.DisplayShortcuts(hotkeys!.Primary, hotkeys.Secondary);
        RebuildTray();
    }

    void RebuildTray()
    {
        if (tray == null || palette == null) return;
        var ui = Localization.Ui;
        var label = hotkeys?.Label;
        var oldMenu = tray.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(label != null ? Localization.FormatTemplate(ui.TrayShowShortcut, label) : ui.TrayShow,
            null, (_, _) => palette.Present());
        menu.Items.Add(new Forms.ToolStripSeparator());

        var startupItem = new Forms.ToolStripMenuItem(ui.TrayStartWithWindows)
        {
            Checked = StartupManager.IsStartupEnabled()
        };
        startupItem.Click += (_, _) =>
        {
            bool next = !StartupManager.IsStartupEnabled();
            if (StartupManager.SetStartupEnabled(next))
                startupItem.Checked = next;
        };
        menu.Items.Add(startupItem);

        AddVoiceToTray(menu);

        AddChoices(ui.PrimaryShortcut, ShortcutPresets.All, p => p.FormatLabel(ui), hotkeys?.Primary, SwitchPrimary);
        AddChoices(ui.SecondaryShortcut, ShortcutPresets.DoubleTaps, p => p.FormatLabel(ui), hotkeys?.Secondary, SwitchSecondary);
        void AddChoices<T>(string title, T[] choices, Func<T, string> format, T? current, Action<T> choose) where T : class
        {
            var submenu = new Forms.ToolStripMenuItem(title);
            foreach (var choice in choices)
            {
                var item = new Forms.ToolStripMenuItem(format(choice)) { Checked = choice == current };
                item.Click += (_, _) => choose(choice);
                submenu.DropDownItems.Add(item);
            }
            menu.Items.Add(submenu);
        }

        if (Localization.Overlays.Count > 0)
        {
            var langMenu = new Forms.ToolStripMenuItem(ui.TrayLanguage);
            AddLanguageItem(langMenu, "English", "en");
            foreach (var pack in Localization.Overlays)
                AddLanguageItem(langMenu, pack.Name, pack.Code);
            menu.Items.Add(langMenu);
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(ui.TraySettings, null, (_, _) => ShowSettings());
        menu.Items.Add(ui.TrayExit, null, (_, _) => Shutdown());
        tray.ContextMenuStrip = menu;
        tray.Text = label != null ? Localization.FormatTemplate(ui.TrayTooltip, label) : "Actions";
        oldMenu?.Dispose();
    }

    // Voice input. App.Voice.cs fills these in, and only a build with -p:Voice=true contains it.
    partial void StartVoice(Palette target);
    partial void AddVoiceToTray(Forms.ContextMenuStrip menu);
    partial void ShowVoiceSettings(SettingsWindow window);
    partial void DiagnoseVoice(string directory, ref int result);
    partial void StopVoice();

    void ShowSettings()
    {
        palette?.Dismiss(restore: false);
        if (settingsWindow is { IsVisible: true })
        {
            settingsWindow.Activate();
            return;
        }
        settingsWindow = new SettingsWindow(hotkeys!.Primary, SwitchPrimary, hotkeys.Secondary, SwitchSecondary, RebuildTray);
        ShowVoiceSettings(settingsWindow);
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    void TogglePalette()
    {
        if (palette?.IsVisible == true) palette.Dismiss();
        else palette?.Present();
    }

    static void AddLanguageItem(Forms.ToolStripMenuItem parent, string label, string code)
    {
        var item = new Forms.ToolStripMenuItem(label)
        {
            Checked = Localization.ActiveCode.Equals(code, StringComparison.OrdinalIgnoreCase)
        };
        item.Click += (_, _) => Localization.SetLanguage(code);
        parent.DropDownItems.Add(item);
    }

    void OnSystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General)
            Dispatcher.BeginInvoke(() => ThemeManager.Apply());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnSystemThemeChanged;
        Localization.LanguageChanged -= RebuildTray;
        hotkeys?.Dispose();
        StopVoice();
        model?.Dispose();
        subscription?.Unregister(null);
        quitSubscription?.Unregister(null);
        signal?.Dispose();
        quitSignal?.Dispose();
        if (tray != null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Icon?.Dispose();
            tray.Dispose();
        }
        base.OnExit(e);
    }
}
