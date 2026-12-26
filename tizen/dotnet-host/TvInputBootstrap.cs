using System;
using System.Reflection;
using Tizen.NUI;

namespace PcsxTizenTv;

/// <summary>Regista teclas extra do comando TV (precisa de tv.inputdevice).</summary>
internal static class TvInputBootstrap
{
    internal static void RegisterExtraKeys(Window window)
    {
        _ = window;
        try
        {
            var reg = FindInputDeviceType();
            var mi = reg?.GetMethod("RegisterKey", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (mi == null)
            {
                HostDiag.Note("tv.inputdevice: RegisterKey indisponivel");
                return;
            }

            foreach (var key in new[]
                     {
                         "Left", "Right", "Up", "Down",
                         "XF86Back", "XF86Exit", "XF86Red", "XF86Green", "XF86Yellow", "XF86Blue",
                         "ColorF0Red", "ColorF1Green", "ColorF2Yellow", "ColorF3Blue",
                         "XF86Info", "Info", "XF86AudioPlay", "XF86AudioPause", "XF86PlayBack",
                         "MediaPlay", "MediaPause", "MediaPlayPause",
                         "XF86ChannelGuide", "ChannelUp", "ChannelDown", "XF86RaiseChannel", "XF86LowerChannel",
                     })
            {
                try { mi.Invoke(null, new object[] { key }); } catch { /* tecla opcional */ }
            }

            HostDiag.Note("tv.inputdevice RegisterKey ok");
        }
        catch (Exception ex)
        {
            HostDiag.Note("tv.inputdevice skip: " + ex.Message);
        }
    }

    private static Type? FindInputDeviceType()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type?[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }

            if (types == null)
                continue;
            foreach (var t in types)
            {
                if (t is { Name: "InputDevice", IsClass: true } &&
                    t.GetMethod("RegisterKey", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null) != null)
                    return t;
            }
        }

        return null;
    }
}
