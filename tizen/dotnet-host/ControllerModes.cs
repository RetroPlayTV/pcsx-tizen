using System;
using System.IO;

namespace PcsxTizenTv;

internal static class ControllerModes
{
    // libretro.h RETRO_DEVICE_SUBCLASS(base,id) = ((id+1)<<8)|base.
    // PCSX ReARMed frontend/libretro.c uses analog subclass 1 for DualShock.
    internal const uint Standard = 1, DualShock = (2u << 8) | 5u, FlightStick = (1u << 8) | 5u;
    private static readonly int[] Defaults = new int[2];
    private static string? _dir;
    internal static string Name(int port) => UiLocale.Pick("Controle ", "Controller ", "Mando ") + (port + 1);
    internal static string Label(int mode) => mode switch { 1 => "DualShock", 2 => "Analog Joystick", _ => "Digital" };
    internal static string GlobalLabel(int port) => Label(Defaults[port]);
    internal static string Hint => UiLocale.Pick("DualShock usa os dois analógicos. Digital usa o esquerdo como direcional. Reabra o jogo após alterar.",
        "DualShock uses both sticks. Digital maps the left stick to the D-pad. Reload the game to apply.",
        "DualShock usa ambas palancas. Digital usa la izquierda como cruceta. Vuelve a abrir el juego.");
    internal static uint Device(int port)
    {
        var id = port == 0 ? VideoOptionId.PadOne : VideoOptionId.PadTwo;
        return GameVideoProfileStore.Effective(id, Defaults[port]) switch { 1 => DualShock, 2 => FlightStick, _ => Standard };
    }
    internal static void Load(string? dir)
    {
        _dir = dir;
        for (int port = 0; port < 2; port++)
        {
            Defaults[port] = 0;
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                var path = Path.Combine(dir, $"controller-{port+1}.txt");
                if (File.Exists(path) && int.TryParse(File.ReadAllText(path), out int mode) && mode is >= 0 and <= 2)
                    Defaults[port] = mode;
            }
            catch (Exception ex) { HostDiag.Fail("controller-load", ex); }
        }
    }
    internal static void Cycle(int port)
    {
        Defaults[port] = (Defaults[port] + 1) % 3;
        if (string.IsNullOrEmpty(_dir)) return;
        try { SettingsFile.Write(Path.Combine(_dir, $"controller-{port+1}.txt"), Defaults[port].ToString()); }
        catch (Exception ex) { HostDiag.Fail("controller-save", ex); }
    }
}
