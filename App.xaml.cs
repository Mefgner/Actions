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
    bool doubleAltEnabled;
    readonly DoubleAltGesture doubleAlt = new();
    ShortcutPreset activeShortcut = ShortcutPresets.Default;
    HwndSourceHook? shortcutHook;
    LocalModel? model;
    LocalVoiceInput? voice;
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
        if (e.Args is ["--check-voice", var replayDir, var wavFile])
        {
            Shutdown(VoiceDiagnostics.Run(Path.GetFullPath(replayDir), Path.GetFullPath(wavFile)));
            return;
        }
        if (e.Args is ["--check-voice-set", var setDir, ..] && e.Args.Length <= 3)
        {
            Shutdown(VoiceComparison.Run(Path.GetFullPath(setDir), e.Args.ElementAtOrDefault(2)));
            return;
        }
        if (e.Args is ["--check-voice-engines", var engineDir, var engineWav])
        {
            Shutdown(VoiceComparison.CheckEngines(Path.GetFullPath(engineDir), Path.GetFullPath(engineWav)));
            return;
        }
        if (e.Args is ["--check-voice-streams", var streamDir])
        {
            Shutdown(VoiceComparison.CheckStreams(Path.GetFullPath(streamDir)));
            return;
        }
        if (e.Args is ["--record-voice", var recordDir, ..] && e.Args.Length <= 3)
        {
            MainWindow = new VoiceRecorder(Path.GetFullPath(recordDir), VoiceComparison.LoadPhrases(e.Args.ElementAtOrDefault(2)));
            MainWindow.Closed += (_, _) => Shutdown();
            MainWindow.Show();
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
        voice = new LocalVoiceInput();
        AppIndex.RefreshAsync();
        WindowsActions.OnOpenSettings = () => Dispatcher.BeginInvoke(ShowSettings);
        palette = new Palette
        {
            Predict = model.Predict,
            OnPresent = model.WarmUp,
            Transcribe = voice.TranscribeAsync,
            WarmUpVoice = voice.WarmUp,
            IsAutoListenEnabled = Localization.LoadAutoListen,
            VoiceAvailable = voice.IsAvailable
        };
        MainWindow = palette;
        palette.Closed += (_, _) => Shutdown();
        handle = new WindowInteropHelper(palette).EnsureHandle();
        shortcutHook = (nint hwnd, int message, nint w, nint l, ref bool handled) =>
        {
            if (message == 0x00FF && doubleAltEnabled)
            {
                ProcessRawKeyboard(l);
                return 0;
            }
            if (message == 0x0312 && w == Shortcut && registered && !activeShortcut.IsDoubleAltOnly)
            {
                handled = true;
                TogglePalette();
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
            Dispatcher.BeginInvoke(async () =>
            {
                await palette.LoadFilesAsync();
                Shutdown(Checks.WindowCycle(palette, registered, shortcutHook, handle, doubleAltEnabled, ProcessKey, activeShortcut, TryShortcut, log));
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

    void RegisterInitialShortcut()
    {
        var preferred = ShortcutPresets.Find(Localization.LoadSavedShortcut());
        if (preferred.IsDoubleAltOnly && TryShortcut(preferred)) return;
        foreach (var preset in ShortcutPresets.FallbackOrder(preferred))
            if (TryShortcut(preset)) break;
        if (Localization.LoadDoubleAltEnabled()) ConfigureDoubleAlt(true);
    }

    bool ConfigureDoubleAlt(bool enabled)
    {
        if (enabled == doubleAltEnabled) return true;
        if (!RegisterRawKeyboard(enabled ? handle : 0)) return false;
        doubleAltEnabled = enabled;
        doubleAlt.Reset();
        return true;
    }

    // Only chord presets own a WM_HOTKEY registration. Raw Input handles the gesture.
    bool TryShortcut(ShortcutPreset next)
    {
        if (registered && activeShortcut == next) return true;
        if (next.IsDoubleAltOnly)
        {
            bool hadGesture = doubleAltEnabled;
            if (!ConfigureDoubleAlt(true)) return false;
            if (registered && !UnregisterHotKey(handle, Shortcut))
            {
                ConfigureDoubleAlt(hadGesture);
                return false;
            }
        }
        else
        {
            bool hadChord = registered && !activeShortcut.IsDoubleAltOnly;
            if (hadChord && !UnregisterHotKey(handle, Shortcut)) return false;
            if (!RegisterHotKey(handle, Shortcut, next.Modifiers, next.Key))
            {
                if (hadChord) registered = RegisterHotKey(handle, Shortcut, activeShortcut.Modifiers, activeShortcut.Key);
                return false;
            }
            if (activeShortcut.IsDoubleAltOnly && !ConfigureDoubleAlt(false))
            {
                UnregisterHotKey(handle, Shortcut);
                return false;
            }
        }
        activeShortcut = next;
        registered = true;
        doubleAlt.Reset();
        return true;
    }

    void SwitchShortcut(ShortcutPreset next)
    {
        bool success = TryShortcut(next);
        if (success)
        {
            Localization.SaveShortcut(next.Id);
            Localization.SaveDoubleAltEnabled(doubleAltEnabled);
        }
        palette?.ApplyLanguage(registered, activeShortcut);
        settingsWindow?.DisplayShortcut(activeShortcut, doubleAltEnabled);
        RebuildTray();
        if (success) return;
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
        if (doubleAltEnabled && !activeShortcut.IsDoubleAltOnly) label += "  /  Alt × 2";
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

        if (voice is { IsAvailable: true } input)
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

            var whisper = input.Whisper;
            if (!input.UsesParakeet && whisper.AvailableModels.Count > 1)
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
        if (!activeShortcut.IsDoubleAltOnly)
        {
            shortcutMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
            var extra = new Forms.ToolStripMenuItem(ui.DoubleAlt) { Checked = doubleAltEnabled };
            extra.Click += (_, _) => SetDoubleAltEnabled(!doubleAltEnabled);
            shortcutMenu.DropDownItems.Add(extra);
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
        settingsWindow = new SettingsWindow(activeShortcut, SwitchShortcut, voice, RebuildTray, doubleAltEnabled, SetDoubleAltEnabled);
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    void TogglePalette()
    {
        if (palette?.IsVisible == true) palette.Dismiss();
        else palette?.Present();
    }

    bool SetDoubleAltEnabled(bool enabled)
    {
        if (activeShortcut.IsDoubleAltOnly || !ConfigureDoubleAlt(enabled)) return doubleAltEnabled;
        Localization.SaveDoubleAltEnabled(enabled);
        settingsWindow?.DisplayShortcut(activeShortcut, enabled);
        RebuildTray();
        return enabled;
    }

    void ProcessRawKeyboard(nint rawInput)
    {
        const uint ridInput = 0x10000003;
        uint size = RawKeyboardSize;
        if (GetRawInputData(rawInput, ridInput, out var input, ref size, RawHeaderSize) != RawKeyboardSize
            || input.Header.Type != 1) return;
        ProcessKey(input.Key.VirtualKey, input.Key.Flags, GetMessageTime());
    }

    void ProcessKey(ushort key, ushort flags, long timestamp)
    {
        if (!doubleAltEnabled) return;
        const ushort keyBreak = 1, extended = 2;
        bool modifiers = key is 0x12 or 0xA4 &&
            (IsDown(0x11) || IsDown(0x10) || IsDown(0x5B) || IsDown(0x5C) || IsDown(0xA5));
        if (doubleAlt.Process(key, (flags & extended) != 0, (flags & keyBreak) != 0, modifiers, timestamp))
            TogglePalette();
    }

    static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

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
        if (registered && !activeShortcut.IsDoubleAltOnly) UnregisterHotKey(handle, Shortcut);
        if (doubleAltEnabled) RegisterRawKeyboard(0);
        voice?.Dispose();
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
    [StructLayout(LayoutKind.Sequential)] struct RawInputHeader { public uint Type, Size; public nint Device, WParam; }
    [StructLayout(LayoutKind.Sequential)] struct RawKeyboard { public ushort MakeCode, Flags, Reserved, VirtualKey; public uint Message, ExtraInformation; }
    [StructLayout(LayoutKind.Sequential)] struct RawKeyboardInput { public RawInputHeader Header; public RawKeyboard Key; }
    static readonly uint RawKeyboardSize = (uint)Marshal.SizeOf<RawKeyboardInput>();
    static readonly uint RawHeaderSize = (uint)Marshal.SizeOf<RawInputHeader>();
    [StructLayout(LayoutKind.Sequential)] struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public nint Target; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);
    [DllImport("user32.dll", SetLastError = true)] static extern uint GetRawInputData(nint rawInput, uint command, out RawKeyboardInput data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] static extern uint GetMessageTime();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    static bool RegisterRawKeyboard(nint target)
    {
        var device = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = target == 0 ? 1u : 0x100u, Target = target };
        return RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>());
    }
}
