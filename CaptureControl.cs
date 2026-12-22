namespace Actions;

/// <summary>Lets the user decide when a live capture ends. One instance serves one capture.</summary>
internal sealed class CaptureControl(bool manual)
{
    volatile bool manual = manual;
    volatile bool finishing;

    /// <summary>Speech detection no longer ends the capture. Audio recorded so far is kept.</summary>
    public bool Manual => manual;
    public bool Finishing => finishing;
    public void TakeOver() => manual = true;

    /// <summary>Ends the capture and keeps the audio, unlike cancellation.</summary>
    public void Finish()
    {
        manual = true;
        finishing = true;
    }
}
