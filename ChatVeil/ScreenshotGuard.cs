using FFXIVClientStructs.FFXIV.Client.System.Photo;

namespace ChatVeil;

// Best effort only. Never reschedule a capture or change a game flag.
internal sealed class ScreenshotGuard
{
    private long resumeAfter;
    public unsafe bool Hide()
    {
        var shot = ScreenShot.StaticAddressPointers.ppInstance == null ? null : ScreenShot.Instance();
        return Hide(shot != null && shot->ScreenShotRequested, Environment.TickCount64);
    }

    internal bool Hide(bool requested, long now)
    {
        if (requested) resumeAfter = now + 500;
        return now < resumeAfter;
    }
}
