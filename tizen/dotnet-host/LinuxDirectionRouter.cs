using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

// Called only by the Linux reader. Keep the selected device through neutral
// samples, and never combine directions from different devices.
internal sealed class LinuxDirectionRouter
{
    private readonly Dictionary<string, int> _directions = new(StringComparer.Ordinal);
    private string? _selected;

    internal void ObserveHat(string device, bool horizontal, short value, bool initial)
    {
        const int horizontalMask = (1 << PadState.Left) | (1 << PadState.Right);
        const int verticalMask = (1 << PadState.Up) | (1 << PadState.Down);
        _directions.TryGetValue(device, out var bits);
        bits &= ~(horizontal ? horizontalMask : verticalMask);
        if (value < -11000) bits |= 1 << (horizontal ? PadState.Left : PadState.Up);
        if (value > 11000) bits |= 1 << (horizontal ? PadState.Right : PadState.Down);
        _directions[device] = bits;

        // Initial snapshots can contain stale or unrelated devices. Only a
        // physical, non-neutral HAT event establishes a new source.
        if (_selected == null && !initial && Math.Abs((int)value) > 11000)
            _selected = device;
        if (_selected == device)
            PadState.SetLinuxDirections(device, bits);
    }

    internal void Forget(string device)
    {
        _directions.Remove(device);
        if (_selected != device) return;
        _selected = null;
        PadState.SetLinuxDirections(null, 0);
    }

    // Reopening joydev replays its initial state. Preserve the association only
    // if the same device is present after reopening.
    internal void BeginResync()
    {
        _directions.Clear();
        if (_selected != null) PadState.SetLinuxDirections(_selected, 0);
    }

    internal void EndResync(IEnumerable<string> devices)
    {
        if (_selected == null) return;
        foreach (var device in devices)
            if (device == _selected) return;
        Forget(_selected);
    }
}
