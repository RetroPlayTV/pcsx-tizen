namespace PcsxTizenTv;

/// <summary>Comando TV: cima/baixo na lista, esquerda/direita mudam de pagina (estilo OPL).</summary>
internal static class TvRemoteNav
{
    internal enum PickerAction
    {
        None,
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        Menu,
    }

    internal static bool IsHome(string? name) =>
        name is "Home" or "XF86Home" or "XF86HomePage" or "XF86HomeScreen";

    internal static bool IsBlue(string? name, int code) =>
        name is "XF86Blue" or "ColorF3Blue" || code == 406;

    internal static bool IsGreen(string? name, int code) =>
        name is "XF86Green" or "ColorF1Green" || code == 404;

    internal static bool IsYellow(string? name, int code) =>
        name is "XF86Yellow" or "ColorF2Yellow" || code == 405;

    internal static bool IsInfo(string? name, int keyCode) =>
        name is "Info" or "XF86Info" or "ButtonInfo" or "XF86Display" or "XF86ChannelList"
        || keyCode is 457 or 65367 or 10135;

    internal static PickerAction MapLibrary(string? name, int keyCode) =>
        name is "ButtonB" or "XF86Red" or "ColorF0Red" || keyCode == 403
            ? PickerAction.Back : MapPicker(name, keyCode);

    internal static PickerAction MapPicker(string? name, int keyCode)
    {
        if (IsBack(name, keyCode))
            return PickerAction.Back;
        if (IsMenu(name, keyCode))
            return PickerAction.Menu;
        if (IsConfirm(name, keyCode))
            return PickerAction.Confirm;
        if (IsUp(name, keyCode))
            return PickerAction.Up;
        if (IsDown(name, keyCode))
            return PickerAction.Down;
        if (IsLeft(name, keyCode))
            return PickerAction.Left;
        if (IsRight(name, keyCode))
            return PickerAction.Right;
        return PickerAction.None;
    }

    internal static int LibraryPageDirection(string? name, int code) => name switch
    {
        "Prior" or "Page_Up" or "PageUp" or "KP_Prior" or "XF86LowerChannel" or "ChannelDown" or "XF86ChannelDown" => -1,
        "Next" or "Page_Down" or "PageDown" or "KP_Next" or "XF86RaiseChannel" or "ChannelUp" or "XF86ChannelUp" => 1,
        _ when code is 65365 or 428 => -1,
        _ when code is 65366 or 427 => 1,
        _ => 0,
    };

    internal static bool IsMenu(string? name, int keyCode) =>
        name is "Menu" or "XF86Menu";

    private static bool IsBack(string? name, int code) =>
        name is "XF86Back" or "XF86Exit" or "Escape" or "Back" or "XF86BackSpace"
            or "BackSpace" or "Backspace" or "XF86GoBack" or "XF86Return"
        || code is 10009 or 65438 or 65385;

    private static bool IsConfirm(string? name, int code) =>
        name is "Return" or "KP_Enter" or "Select" or "OK" or "space"
               or "ButtonA" or "XF86OK" or "Enter" or "Launch0"
        || code is 13 or 65293 or 65379 or 0xff0d or 23 or 66 or 16777221;

    private static bool IsUp(string? name, int code) =>
        name is "Up" or "KP_Up" or "Prior" or "Arrow_Up"
        || code is 38 or 65362 or 0xff52 or 103;

    private static bool IsDown(string? name, int code) =>
        name is "Down" or "KP_Down" or "Arrow_Down"
        || code is 40 or 65364 or 0xff54 or 108;

    private static bool IsLeft(string? name, int code) =>
        name is "Left" or "KP_Left" or "XF86Prev" or "Arrow_Left"
        || code is 37 or 65361 or 0xff51 or 105;

    private static bool IsRight(string? name, int code) =>
        name is "Right" or "KP_Right" or "XF86Next" or "Arrow_Right"
        || code is 39 or 65363 or 0xff53 or 106;
}
