using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PcsxTizenTv;

internal static class NativeCore
{
    internal static string? ResolveBundledGamesDir() => null;
    internal static IntPtr AllocCString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value + "\0");
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return pointer;
    }

    internal static void FreeCString(IntPtr pointer) => Marshal.FreeHGlobal(pointer);
}
