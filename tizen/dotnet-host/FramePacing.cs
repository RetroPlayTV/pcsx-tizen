using System;

namespace PcsxTizenTv;

internal static class FramePacing
{
    internal static double PresentationIntervalMilliseconds(int maxPresentFps)
    {
        var fps = maxPresentFps <= 0 ? 60 : Math.Clamp(maxPresentFps, 1, 60);
        return 1000.0 / fps;
    }

    internal static bool TrySchedulePresentation(double nowMs, ref double nextPresentMs, int maxPresentFps)
    {
        var intervalMs = PresentationIntervalMilliseconds(maxPresentFps);
        if (nextPresentMs <= 0)
        {
            nextPresentMs = nowMs + intervalMs;
            return true;
        }

        if (nowMs < nextPresentMs)
            return false;

        do
        {
            nextPresentMs += intervalMs;
        } while (nextPresentMs <= nowMs);
        return true;
    }

    internal static int SleepMilliseconds(double framePeriodMs, double elapsedMs)
    {
        var remainingMs = framePeriodMs - elapsedMs;
        return remainingMs > 1.5
            ? Math.Max(1, (int)Math.Min(remainingMs, 50))
            : 1;
    }
}
