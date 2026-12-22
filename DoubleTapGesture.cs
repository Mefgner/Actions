namespace Actions;

/// <summary>Recognizes two quick taps of one key with no other input between them.</summary>
internal sealed class DoubleTapGesture
{
    const int WindowMs = 450;
    const int TapMs = 300;
    long firstRelease = -1;
    long downAt;
    bool down;
    bool invalidTap;

    /// <summary>The first tap is complete and the second may follow.</summary>
    public bool Pending => firstRelease >= 0;

    /// <param name="target">The event belongs to the key of the gesture.</param>
    /// <param name="interrupted">Another modifier is held or a mouse button was pressed.</param>
    public bool Process(bool target, bool keyUp, bool interrupted, long timestamp)
    {
        if (!target || interrupted)
        {
            Reset();
            return false;
        }
        if (!keyUp)
        {
            if (invalidTap) return false;
            if (down) { Reset(); invalidTap = true; return false; }
            if (firstRelease >= 0 && timestamp - firstRelease is < 0 or > WindowMs) firstRelease = -1;
            down = true;
            downAt = timestamp;
            return false;
        }
        if (!down || invalidTap || timestamp - downAt is < 0 or > TapMs) { Reset(); return false; }
        down = false;
        if (firstRelease < 0) { firstRelease = timestamp; return false; }
        bool matched = timestamp - firstRelease <= WindowMs;
        firstRelease = -1;
        return matched;
    }

    public void Reset() { firstRelease = -1; down = false; invalidTap = false; }
}
