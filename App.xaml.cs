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

public partial class App : Application
{
    const int Shortcut = 512;
    const string ShowSignalName = @"Local\Actions.Palette.1";
    const string QuitSignalName = @"Local\Actions.Palette.Quit.1";

    EventWaitHandle? signal;
    EventWaitHandle? quitSignal;
    RegisteredWaitHandle? subscription;
    RegisteredWaitHandle? quitSubscription;
    Forms.NotifyIcon? tray;
    nint handle;
    bool registered;
    ShortcutPreset activeShortcut = ShortcutPresets.Default;
    HwndSourceHook? shortcutHook;
    LocalModel? model;
    LocalWhisper? whisper;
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
            Shutdown(VoiceDiagnostics.Run(Path.GetFullPath(voiceDir)));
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
        whisper = new LocalWhisper();
        AppIndex.RefreshAsync();
        WindowsActions.OnOpenSettings = () => Dispatcher.BeginInvoke(ShowSettings);
        palette = new Palette
        {
            Predict = model.Predict,
            OnPresent = model.WarmUp,
            Transcribe = whisper.TranscribeAsync,
            WarmUpVoice = whisper.WarmUp,
            IsAutoListenEnabled = Localization.LoadAutoListen,
            VoiceAvailable = whisper.IsAvailable
        };
        MainWindow = palette;
        palette.Closed += (_, _) => Shutdown();
        handle = new WindowInteropHelper(palette).EnsureHandle();
        shortcutHook = (nint hwnd, int message, nint w, nint l, ref bool handled) =>
        {
            if (message == 0x0312 && w == Shortcut)
            {
                handled = true;
                if (palette.IsVisible) palette.Dismiss();
                else palette.Present();
            }
            return 0;
        };
        HwndSource.FromHwnd(handle)!.AddHook(shortcutHook);
        RegisterInitialShortcut();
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
        palette.ApplyLanguage(registered, activeShortcut);

        if (e.Args is ["--check-window", var log])
        {
            palette.Opacity = 0;
            palette.ShowActivated = false;
            Dispatcher.BeginInvoke(() => Shutdown(Checks.WindowCycle(palette, registered, shortcutHook, handle, log)));
            return;
        }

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

    void RegisterInitialShortcut()
    {
        var preferred = ShortcutPresets.Find(Localization.LoadSavedShortcut());
        foreach (var preset in ShortcutPresets.FallbackOrder(preferred))
        {
            if (RegisterHotKey(handle, Shortcut, preset.Modifiers, preset.Key))
            {
                activeShortcut = preset;
                registered = true;
                return;
            }
        }
        activeShortcut = preferred;
        registered = false;
    }

    void SwitchShortcut(ShortcutPreset next)
    {
        if (registered && activeShortcut.Id == next.Id) return;
        var previous = activeShortcut;
        bool wasRegistered = registered;
        if (wasRegistered)
        {
            UnregisterHotKey(handle, Shortcut);
            registered = false;
        }

        if (RegisterHotKey(handle, Shortcut, next.Modifiers, next.Key))
        {
            activeShortcut = next;
            registered = true;
            Localization.SaveShortcut(next.Id);
            palette?.ApplyLanguage(registered, activeShortcut);
            RebuildTray();
            return;
        }

        // Restore previous working shortcut if the chosen one is occupied by another app.
        if (wasRegistered && RegisterHotKey(handle, Shortcut, previous.Modifiers, previous.Key))
        {
            activeShortcut = previous;
            registered = true;
        }
        palette?.ApplyLanguage(registered, activeShortcut);
        RebuildTray();

        var ui = Localization.Ui;
        tray?.ShowBalloonTip(3000, "Actions",
            Localization.FormatTemplate(ui.ShortcutBusy, next.FormatLabel(ui)),
            Forms.ToolTipIcon.Warning);
    }

    void RebuildTray()
    {
        if (tray == null || palette == null) return;
        var ui = Localization.Ui;
        var label = activeShortcut.FormatLabel(ui);
        var oldMenu = tray.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(registered ? Localization.FormatTemplate(ui.TrayShowShortcut, label) : ui.TrayShow,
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

        if (whisper is { IsAvailable: true })
        {
            var autoListenItem = new Forms.ToolStripMenuItem(ui.TrayAutoListen)
            {
                Checked = Localization.LoadAutoListen()
            };
            autoListenItem.Click += (_, _) =>
            {
                bool next = !Localization.LoadAutoListen();
                Localization.SaveAutoListen(next);
                autoListenItem.Checked = next;
            };
            menu.Items.Add(autoListenItem);

            if (whisper.AvailableModels.Count > 1)
            {
                var voiceMenu = new Forms.ToolStripMenuItem(ui.TrayVoiceModel);
                foreach (var vm in whisper.AvailableModels)
                {
                    var vmItem = new Forms.ToolStripMenuItem(vm.Label)
                    {
                        Checked = whisper.ActiveModel?.Id.Equals(vm.Id, StringComparison.OrdinalIgnoreCase) == true
                    };
                    var modelId = vm.Id;
                    vmItem.Click += (_, _) =>
                    {
                        whisper.SetModel(modelId);
                        RebuildTray();
                    };
                    voiceMenu.DropDownItems.Add(vmItem);
                }
                menu.Items.Add(voiceMenu);
            }
        }

        var shortcutMenu = new Forms.ToolStripMenuItem(ui.TrayShortcut);
        foreach (var preset in ShortcutPresets.All)
        {
            var item = new Forms.ToolStripMenuItem(preset.FormatLabel(ui))
            {
                Checked = registered && activeShortcut.Id == preset.Id
            };
            var chosen = preset;
            item.Click += (_, _) => SwitchShortcut(chosen);
            shortcutMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(shortcutMenu);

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
        tray.Text = registered ? Localization.FormatTemplate(ui.TrayTooltip, label) : "Actions";
        oldMenu?.Dispose();
    }

    void ShowSettings()
    {
        palette?.Dismiss(restore: false);
        if (settingsWindow is { IsVisible: true })
        {
            settingsWindow.Activate();
            return;
        }
        settingsWindow = new SettingsWindow(activeShortcut, SwitchShortcut, whisper, RebuildTray);
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
        settingsWindow.Activate();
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
        if (registered) UnregisterHotKey(handle, Shortcut);
        whisper?.Dispose();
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

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint hwnd, int id);
}
