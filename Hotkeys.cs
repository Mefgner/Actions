using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace Actions;

/// <summary>Global shortcuts that open the palette: a primary chord and a secondary double tap.</summary>
/// <remarks>
/// Windows registers the chord. Raw input watches for the double tap, because Windows cannot register a single modifier.
/// Settings are saved by the caller, so that a fallback chord never replaces the one the user chose.
/// </remarks>
internal sealed class Hotkeys(nint handle, Action toggle) : IDisposable
{
    const int HotkeyId = 512;
    readonly DoubleTapGesture gesture = new();
    bool watching;

    public ShortcutPreset Primary { get; private set; } = ShortcutPresets.Off;
    public DoubleTap Secondary { get; private set; } = ShortcutPresets.FindDoubleTap("off");

    /// <summary>What opens the palette, or null when only the tray does.</summary>
    public string? Label
    {
        get
        {
            var ui = Localization.Ui;
            string[] active = [.. Primary.IsOff ? [] : new[] { Primary.FormatLabel(ui) }, .. Secondary.IsOff ? [] : new[] { Secondary.FormatLabel(ui) }];
            return active.Length == 0 ? null : string.Join("  /  ", active);
        }
    }

    public void Start(ShortcutPreset primary, DoubleTap secondary)
    {
        if (!primary.IsOff)
            foreach (var preset in ShortcutPresets.FallbackOrder(primary))
                if (SetPrimary(preset)) break;
        SetSecondary(secondary);
    }

    /// <summary>Returns false and keeps the current chord when another app owns the new one.</summary>
    public bool SetPrimary(ShortcutPreset next)
    {
        if (next == Primary) return true;
        var old = Primary;
        if (!old.IsOff && !UnregisterHotKey(handle, HotkeyId)) return false;
        Primary = ShortcutPresets.Off;
        if (next.IsOff) return true;
        if (RegisterHotKey(handle, HotkeyId, next.Modifiers, next.Key))
        {
            Primary = next;
            return true;
        }
        if (!old.IsOff && RegisterHotKey(handle, HotkeyId, old.Modifiers, old.Key)) Primary = old;
        return false;
    }

    public bool SetSecondary(DoubleTap next)
    {
        if (watching == next.IsOff)
        {
            if (!RegisterRawKeyboard(next.IsOff ? 0 : handle)) return false;
            watching = !next.IsOff;
        }
        Secondary = next;
        gesture.Reset();
        return true;
    }

    public nint Hook(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message == 0x00FF && watching) ReadRawKeyboard(l);
        else if (message == 0x0312 && w == HotkeyId && !Primary.IsOff)
        {
            handled = true;
            toggle();
        }
        return 0;
    }

    void ReadRawKeyboard(nint rawInput)
    {
        const uint ridInput = 0x10000003;
        uint size = RawKeyboardSize;
        if (GetRawInputData(rawInput, ridInput, out var input, ref size, RawHeaderSize) != RawKeyboardSize
            || input.Header.Type != 1) return;
        ProcessKey(input.Key.VirtualKey, input.Key.Flags, GetMessageTime());
    }

    internal void ProcessKey(ushort key, ushort flags, long timestamp)
    {
        if (Secondary.IsOff) return;
        const ushort keyBreak = 1, extended = 2;
        bool keyUp = (flags & keyBreak) != 0, target = Secondary.Matches(key, (flags & extended) != 0);
        // The Ctrl that comes with AltGr is not a separate key press.
        if (!target && key is 0x11 or 0xA2 && Secondary.OwnKeys.Contains((ushort)0xA2)) return;
        if (gesture.Process(target, keyUp, target && Interrupted(keyUp), timestamp)) toggle();
    }

    // Ctrl + click twice in a row is not a double tap.
    bool Interrupted(bool keyUp)
    {
        bool result = false;
        foreach (ushort button in new ushort[] { 0x01, 0x02, 0x04 })
        {
            int state = GetAsyncKeyState(button); // The low bit means a press since the last call, so always read all three.
            result |= (state & 0x8000) != 0 || (state & 1) != 0 && (keyUp || gesture.Pending);
        }
        foreach (ushort modifier in new ushort[] { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
            result |= !Secondary.OwnKeys.Contains(modifier) && (GetAsyncKeyState(modifier) & 0x8000) != 0;
        return result;
    }

    public void Dispose()
    {
        SetPrimary(ShortcutPresets.Off);
        SetSecondary(ShortcutPresets.FindDoubleTap("off"));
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
