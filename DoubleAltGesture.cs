namespace Actions;

/// <summary>Recognizes two released left Alt taps with no keyboard input between them.</summary>
internal sealed class DoubleAltGesture
{
    const int WindowMs = 450;
    const int TapMs = 300;
    long firstRelease = -1;
    long downAt;
    bool leftAltDown;
    bool invalidTap;

    public bool Process(ushort virtualKey, bool rightAlt, bool keyUp, bool modifierHeld, long timestamp)
    {
        const ushort Menu = 0x12, LeftMenu = 0xA4;
        if (virtualKey is not (Menu or LeftMenu) || rightAlt || modifierHeld)
        {
            Reset();
            return false;
        }
        if (!keyUp)
        {
            if (invalidTap) return false;
            if (leftAltDown) { Reset(); invalidTap = true; return false; }
            if (firstRelease >= 0 && timestamp - firstRelease is < 0 or > WindowMs) firstRelease = -1;
            leftAltDown = true;
            downAt = timestamp;
            return false;
        }
        if (!leftAltDown || invalidTap || timestamp - downAt is < 0 or > TapMs) { Reset(); return false; }
        leftAltDown = false;
        if (firstRelease < 0) { firstRelease = timestamp; return false; }
        bool matched = timestamp - firstRelease <= WindowMs;
        firstRelease = -1;
        return matched;
    }

    public void Reset() { firstRelease = -1; leftAltDown = false; invalidTap = false; }
}
