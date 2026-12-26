namespace Tizen.TV.Accessory;

internal enum ButtonState { Released, Pressed }
internal enum PlayerIndex { One, Two }

internal struct GamePadButtons
{
    internal ButtonState A { get; set; }
    internal ButtonState B { get; set; }
    internal ButtonState X { get; set; }
    internal ButtonState Y { get; set; }
    internal ButtonState Back { get; set; }
    internal ButtonState Start { get; set; }
    internal ButtonState LeftShoulder { get; set; }
    internal ButtonState RightShoulder { get; set; }
    internal ButtonState LeftStick { get; set; }
    internal ButtonState RightStick { get; set; }
    internal ButtonState BigButton { get; set; }
}

internal struct GamePadDPad
{
    internal ButtonState Up { get; set; }
    internal ButtonState Down { get; set; }
    internal ButtonState Left { get; set; }
    internal ButtonState Right { get; set; }
}

internal struct GamePadThumbStick { internal float X, Y; }
internal struct GamePadThumbSticks
{
    internal GamePadThumbStick Left { get; set; }
    internal GamePadThumbStick Right { get; set; }
}

internal struct GamePadTriggers
{
    internal float Left { get; set; }
    internal float Right { get; set; }
}

internal struct GamePadState
{
    internal bool IsConnected { get; set; }
    internal long PacketNumber { get; set; }
    internal GamePadButtons Buttons { get; set; }
    internal GamePadDPad DPad { get; set; }
    internal GamePadThumbSticks ThumbSticks { get; set; }
    internal GamePadTriggers Triggers { get; set; }
}

internal static class GamePad
{
    private static readonly GamePadState[] States = new GamePadState[2];
    private static readonly Exception?[] NextReadErrors = new Exception?[2];
    private static readonly int[] Calls = new int[2];
    private static Exception? _maximumCountError;
    private static int _maximumGamePadCount = 2;

    internal static int MaximumGamePadCount
    {
        get
        {
            if (_maximumCountError != null)
                throw _maximumCountError;
            return _maximumGamePadCount;
        }
        set => _maximumGamePadCount = value;
    }

    internal static GamePadState GetState(PlayerIndex player)
    {
        var index = (int)player;
        Calls[index]++;
        if (NextReadErrors[index] is { } error)
        {
            NextReadErrors[index] = null;
            throw error;
        }
        return States[index];
    }

    internal static int ReadCount(PlayerIndex player) => Calls[(int)player];

    internal static void SetState(PlayerIndex player, GamePadState state) => States[(int)player] = state;

    internal static void FailNextRead(PlayerIndex player, Exception? error = null) =>
        NextReadErrors[(int)player] = error ?? new InvalidOperationException("simulated API read failure");

    internal static void FailMaximumCount(Exception? error = null) =>
        _maximumCountError = error ?? new InvalidOperationException("simulated API count failure");

    internal static void Reset()
    {
        Array.Clear(States);
        Array.Clear(NextReadErrors);
        Array.Clear(Calls);
        _maximumCountError = null;
        _maximumGamePadCount = 2;
    }
}
