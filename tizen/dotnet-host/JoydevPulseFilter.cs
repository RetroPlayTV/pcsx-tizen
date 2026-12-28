namespace PcsxTizenTv;

// One instance per physical axis, driven by the joydev reader's monotonic clock.
internal struct JoydevPulseFilter
{
    // QN90B trace: ~70 ms neutral between pulses, occasionally ~230 ms.
    private const int FirstGapMs = 95;
    private const int RepeatingGapMs = 250;
    private int _held;
    private long _releaseAt;
    private bool _repeating;
    private bool _fullPressure;

    internal bool ObserveTrigger(int value, bool down, long now, bool initial = false)
    {
        // The TV can jump directly from full pressure to rest for 174 ms
        // even on the very first pulse. A normal gradual release stays fast.
        if (!initial && _fullPressure && value <= -32000)
            _repeating = true;
        _fullPressure = value >= 32000;
        return Observe(down ? 1 : 0, now, initial);
    }

    // Return true only when the reader should publish the sample.
    internal bool Observe(int direction, long now, bool initial = false)
    {
        if (initial || (direction != _held && direction != 0))
        {
            _held = direction;
            _releaseAt = 0;
            _repeating = false;
            return true;
        }
        if (direction != 0)
        {
            if (_releaseAt != 0)
                _repeating = true;
            _releaseAt = 0;
        }
        else if (_held != 0 && _releaseAt == 0)
        {
            // Repeated neutral trigger samples must never extend the deadline.
            _releaseAt = now + (_repeating ? RepeatingGapMs : FirstGapMs);
        }
        return false;
    }

    internal bool ReleaseDue(long now)
    {
        if (_releaseAt == 0 || now < _releaseAt)
            return false;
        this = default;
        return true;
    }
}
