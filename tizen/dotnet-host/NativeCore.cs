using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Tizen.Applications;

namespace PcsxTizenTv;

internal static class NativeCore
{
    private const int RTLD_NOW = 2;
    internal const string CoreSoname = "libpcsx_rearmed_libretro.so";
    internal const string StubSoname = "libpcsx_tv_stub.so";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate uint RetroApiVersionFn();

    [StructLayout(LayoutKind.Sequential)]
    internal struct RetroSystemInfoNative
    {
        public IntPtr library_name;
        public IntPtr library_version;
        public IntPtr valid_extensions;
        [MarshalAs(UnmanagedType.I1)] public bool need_fullpath;
        [MarshalAs(UnmanagedType.I1)] public bool block_extract;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void RetroGetSystemInfoFn(ref RetroSystemInfoNative info);

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr Dlopen(string path, int mode);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    private static extern IntPtr Dlerror();

    [DllImport("libdl.so.2", EntryPoint = "dlsym")]
    private static extern IntPtr Dlsym(IntPtr handle, string symbol);

    [DllImport("libdl.so.2", EntryPoint = "dlclose")]
    private static extern int Dlclose(IntPtr handle);

    internal static string? ResolveBundledGamesDir()
    {
        var exe = Application.Current.ApplicationInfo.ExecutablePath;
        var binDir = string.IsNullOrEmpty(exe) ? null : Path.GetDirectoryName(exe);
        if (binDir == null)
            return null;
        var dir = Path.GetFullPath(Path.Combine(binDir, "..", "shared", "games"));
        return Directory.Exists(dir) ? dir : null;
    }

    internal static string ResolveLibPath(string soname)
    {
        var exe = Application.Current.ApplicationInfo.ExecutablePath;
        var binDir = string.IsNullOrEmpty(exe) ? null : Path.GetDirectoryName(exe);
        if (binDir == null)
            return soname;
        return Path.GetFullPath(Path.Combine(binDir, "..", "lib", soname));
    }

    internal static string DescribeCoreFile() => DescribeOne(StubSoname) + "\n" + DescribeOne(CoreSoname);

    private static string DescribeOne(string soname)
    {
        var path = ResolveLibPath(soname);
        var name = Path.GetFileName(path);
        if (!File.Exists(path))
            return $"{name}: ausente";
        var len = new FileInfo(path).Length;
        return $"{name}: {len / 1024} KiB OK";
    }

    internal static IntPtr OpenHandle(string soname, string tag)
    {
        var path = ResolveLibPath(soname);
        HostDiag.Note($"{tag} dlopen begin");
        var handle = Dlopen(path, RTLD_NOW);
        if (handle == IntPtr.Zero)
        {
            HostDiag.Note($"{tag} dlopen fail: {PtrToString(Dlerror())}");
            return IntPtr.Zero;
        }

        HostDiag.Note($"{tag} dlopen ok");
        return handle;
    }

    internal static void CloseHandle(IntPtr handle, string tag)
    {
        if (handle == IntPtr.Zero)
            return;
        Dlclose(handle);
        HostDiag.Note($"{tag} dlclose");
    }

    /// <summary>API version only (no get_system_info — safer on TV).</summary>
    internal static string ProbeApiOnly(IntPtr handle, string tag)
    {
        if (handle == IntPtr.Zero)
            return "handle invalido";

        try
        {
            var api = GetCoreFn<RetroApiVersionFn>(handle, "retro_api_version");
            if (api == null)
            {
                HostDiag.Note($"{tag} sem retro_api_version");
                return "dlsym: retro_api_version ausente";
            }

            var ver = api();
            HostDiag.Note($"{tag} api {ver}");
            return $"libretro API {ver}";
        }
        catch (Exception ex)
        {
            HostDiag.Fail($"{tag}-api", ex);
            return ex.Message;
        }
    }

    internal static string ProbeSystemInfo(IntPtr handle, string tag)
    {
        if (handle == IntPtr.Zero)
            return "handle invalido";

        try
        {
            var infoFn = GetCoreFn<RetroGetSystemInfoFn>(handle, "retro_get_system_info");
            if (infoFn == null)
            {
                HostDiag.Note($"{tag} sem retro_get_system_info");
                return "(sem retro_get_system_info)";
            }

            var info = new RetroSystemInfoNative();
            infoFn(ref info);
            var name = PtrToString(info.library_name);
            var ver = PtrToString(info.library_version);
            HostDiag.Note($"{tag} info {name}");
            return $"{name} {ver}".Trim();
        }
        catch (Exception ex)
        {
            HostDiag.Fail($"{tag}-info", ex);
            return "get_system_info: " + ex.Message;
        }
    }

    internal static T? GetCoreFn<T>(IntPtr handle, string symbol) where T : Delegate
    {
        var p = Dlsym(handle, symbol);
        if (p == IntPtr.Zero)
            return null;
        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    internal static string PtrToStringAnsi(IntPtr p) =>
        p == IntPtr.Zero ? "?" : Marshal.PtrToStringAnsi(p) ?? "?";

    internal static IntPtr AllocCString(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s + "\0");
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return ptr;
    }

    internal static void FreeCString(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
            Marshal.FreeHGlobal(ptr);
    }

    private static string PtrToString(IntPtr p) => PtrToStringAnsi(p);
}