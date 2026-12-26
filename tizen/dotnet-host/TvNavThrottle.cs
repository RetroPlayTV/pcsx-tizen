using System;

namespace PcsxTizenTv;

/// <summary>Evita saltos duplos (Ecore+NUI) e repetição IR demasiado rápida nas setas.</summary>
internal static class TvNavThrottle
{
    private static readonly InputEchoFilter Echo = new();
    internal static bool Duplicate(TvRemoteNav.PickerAction action, bool pad) =>
        Echo.Skip(action, pad, Environment.TickCount64);

    internal static bool DuplicateDirection(UiNavDir dir) => Duplicate(dir switch
    {
        UiNavDir.Up => TvRemoteNav.PickerAction.Up,
        UiNavDir.Down => TvRemoteNav.PickerAction.Down,
        UiNavDir.Left => TvRemoteNav.PickerAction.Left,
        UiNavDir.Right => TvRemoteNav.PickerAction.Right,
        _ => TvRemoteNav.PickerAction.None,
    }, true);

    private static long _lastNavMs;
    private static long _lastConfirmMs;

    internal static bool ShouldSkipNavStep() => ShouldSkip(ref _lastNavMs, 340);

    internal static bool ShouldSkipEditStep() => ShouldSkip(ref _lastNavMs, 70);

    /// <summary>Ecore + NUI disparam o mesmo OK; evita ciclar opção duas vezes.</summary>
    internal static bool ShouldSkipConfirm() => ShouldSkip(ref _lastConfirmMs, 520);

    private static bool ShouldSkip(ref long lastMs, int gapMs)
    {
        var now = Environment.TickCount64;
        if (now - lastMs < gapMs)
            return true;
        lastMs = now;
        return false;
    }
}
// A single physical press may arrive through the key callback and the pad poll.
// Never apply the remote's long throttle to deliberate gamepad taps.
internal sealed class InputEchoFilter
{
    private readonly long[] _at = new long[(int)TvRemoteNav.PickerAction.Menu + 1];
    private readonly bool[] _seen = new bool[(int)TvRemoteNav.PickerAction.Menu + 1];
    private readonly bool[] _pad = new bool[(int)TvRemoteNav.PickerAction.Menu + 1];
    internal bool Skip(TvRemoteNav.PickerAction action, bool pad, long now)
    {
        if (action == TvRemoteNav.PickerAction.None) return false;
        var i = (int)action;
        var elapsed = now - _at[i];
        if (_seen[i] && elapsed >= 0 && elapsed < 90 &&
            (pad != _pad[i] || !pad && action == TvRemoteNav.PickerAction.Back))
            return true;
        _seen[i] = true;
        _at[i] = now;
        _pad[i] = pad;
        return false;
    }
}
