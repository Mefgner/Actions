using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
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
    HwndSourceHook? shortcutHook;
    LocalModel? model;
    Palette? palette;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--check" or "--check-model", var directory])
        {
            Shutdown(Checks.Run(Path.GetFullPath(directory), e.Args[0] == "--check-model"));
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
        palette = new Palette { Predict = model.Predict, OnPresent = model.WarmUp };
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
        registered = RegisterHotKey(handle, Shortcut, 0x4003, 0x20);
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
        palette.ApplyLanguage(registered);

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

    void RebuildTray()
    {
        if (tray == null || palette == null) return;
        var ui = Localization.Ui;
        var oldMenu = tray.ContextMenuStrip;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(registered ? ui.TrayShowShortcut : ui.TrayShow, null, (_, _) => palette.Present());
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

        if (Localization.Overlays.Count > 0)
        {
            var langMenu = new Forms.ToolStripMenuItem(ui.TrayLanguage);
            AddLanguageItem(langMenu, "English", "en");
            foreach (var pack in Localization.Overlays)
                AddLanguageItem(langMenu, pack.Name, pack.Code);
            menu.Items.Add(langMenu);
        }

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(ui.TrayExit, null, (_, _) => Shutdown());
        tray.ContextMenuStrip = menu;
        tray.Text = registered ? ui.TrayTooltip : "Actions";
        oldMenu?.Dispose();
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

    protected override void OnExit(ExitEventArgs e)
    {
        Localization.LanguageChanged -= RebuildTray;
        if (registered) UnregisterHotKey(handle, Shortcut);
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
