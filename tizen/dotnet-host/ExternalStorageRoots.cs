using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
namespace PcsxTizenTv;

/// <summary>Mounted USB / SD (storage C API, /proc/mounts, Samsung paths).</summary>
internal static class ExternalStorageRoots
{
    private const int RTLD_NOW = 2;

    private enum StorageTypeE
    {
        Internal = 0,
        External = 1,
        ExtendedInternal = 2,
    }

    private enum StorageStateE
    {
        Unmountable = -2,
        Removed = -1,
        Mounted = 0,
        MountedReadOnly = 1,
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate bool StorageDeviceCb(
        int storageId,
        StorageTypeE type,
        StorageStateE state,
        IntPtr path,
        IntPtr userData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int StorageForeachFn(StorageDeviceCb callback, IntPtr userData);

    [DllImport("libstorage.so.0", EntryPoint = "storage_foreach_device_supported",
        CallingConvention = CallingConvention.Cdecl, SetLastError = true)]
    private static extern int StorageForeachDirect(StorageDeviceCb callback, IntPtr userData);

    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr Dlopen(string path, int mode);

    [DllImport("libdl.so.2", EntryPoint = "dlsym")]
    private static extern IntPtr Dlsym(IntPtr handle, string symbol);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    private static extern IntPtr Dlerror();

    [DllImport("libdl.so.2", EntryPoint = "dlclose")]
    private static extern int Dlclose(IntPtr handle);

    private static readonly StorageDeviceCb DeviceCallback = OnDevice;
    private static readonly List<string> Scratch = new();
    private static HashSet<string> _roots = new(StringComparer.Ordinal);
    private static string _status = "usb ?";
    private static int _warmed;

    internal static string Status => _status;

    /// <summary>Chamar na main thread no arranque (ex. após LoadAll).</summary>
    internal static void WarmMounts() => EnsureFresh(force: true);

    internal static IReadOnlyCollection<string> MountRoots() => EnsureFresh(force: false);

    internal static bool IsMountRoot(string path) =>
        _roots.Contains(Normalize(path));

    private static IReadOnlyCollection<string> EnsureFresh(bool force)
    {
        if (force)
        {
            Refresh();
            Interlocked.Exchange(ref _warmed, 1);
            return _roots;
        }

        if (Interlocked.CompareExchange(ref _warmed, 0, 0) == 1
            && Thread.CurrentThread.IsBackground)
            return _roots;

        Refresh();
        Interlocked.Exchange(ref _warmed, 1);
        return _roots;
    }

    private static void Refresh()
    {
        Scratch.Clear();
        // QN90B: storage_foreach_device / libstorage em thread errada derruba o processo — só mounts Linux.
        ProbeProcMounts();
        if (Scratch.Count == 0)
            ProbeSamsungMediaDirs();

        _roots = new HashSet<string>(Scratch, StringComparer.Ordinal);
        _status = _roots.Count > 0 ? $"usb {_roots.Count}" : "usb 0";
    }

    private static string? ProbeStorageApi()
    {
        try
        {
            StorageForeachDirect(DeviceCallback, IntPtr.Zero);
            if (Scratch.Count > 0)
                return null;
        }
        catch (DllNotFoundException)
        {
            /* try dlopen paths */
        }
        catch (Exception ex)
        {
            HostDiag.Fail("storage-direct", ex);
        }

        foreach (var lib in StorageLibraries())
        {
            var handle = Dlopen(lib, RTLD_NOW);
            if (handle == IntPtr.Zero)
                continue;
            try
            {
                var sym = Dlsym(handle, "storage_foreach_device_supported");
                if (sym == IntPtr.Zero)
                    continue;
                var fn = Marshal.GetDelegateForFunctionPointer<StorageForeachFn>(sym);
                fn(DeviceCallback, IntPtr.Zero);
                if (Scratch.Count > 0)
                    return null;
            }
            catch (Exception ex)
            {
                HostDiag.Fail("storage-api", ex);
                return ex.GetType().Name;
            }
            finally
            {
                Dlclose(handle);
            }
        }

        var err = Marshal.PtrToStringAnsi(Dlerror());
        return string.IsNullOrEmpty(err) ? "api sem vol" : err;
    }

    private static IEnumerable<string> StorageLibraries()
    {
        yield return "libstorage.so.0";
        yield return "libstorage.so";
        yield return "/usr/lib/libstorage.so.0";
        yield return "/lib/libstorage.so.0";
        yield return "libcapi-storage.so.0";
    }

    private static void ProbeProcMounts()
    {
        try
        {
            if (!File.Exists("/proc/mounts"))
                return;
            foreach (var line in File.ReadLines("/proc/mounts"))
            {
                var span = line.AsSpan();
                var first = span.IndexOf(' ');
                if (first < 0)
                    continue;
                var rest = span[(first + 1)..];
                var second = rest.IndexOf(' ');
                if (second < 0)
                    continue;
                var mount = rest[..second].ToString();
                var third = rest[(second + 1)..];
                var fsEnd = third.IndexOf(' ');
                var fs = fsEnd < 0 ? third.ToString() : third[..fsEnd].ToString();
                if (!IsUsbFileSystem(fs))
                    continue;
                if (!LooksLikeUsbMount(mount))
                    continue;
                TryAdd(mount);
            }
        }
        catch (Exception ex)
        {
            HostDiag.Fail("proc-mounts", ex);
        }
    }

    private static void ProbeSamsungMediaDirs()
    {
        foreach (var guess in new[]
        {
            "/opt/media/USBDriveA",
            "/opt/media/USBDriveB",
            "/opt/media/USBDriveC",
            "/opt/storage/usb",
            "/opt/usr/media",
        })
            TryAdd(guess);

        try
        {
            if (!Directory.Exists("/opt/media"))
                return;
            foreach (var dir in Directory.EnumerateDirectories("/opt/media"))
                TryAdd(dir);
        }
        catch (Exception ex)
        {
            HostDiag.Fail("opt-media", ex);
        }
    }

    private static bool IsUsbFileSystem(string fs) => fs switch
    {
        "vfat" or "exfat" or "ntfs" or "fuseblk" or "msdos" => true,
        _ => fs.Contains("fat", StringComparison.OrdinalIgnoreCase),
    };

    private static bool LooksLikeUsbMount(string mount)
    {
        if (string.IsNullOrEmpty(mount))
            return false;
        if (mount.StartsWith("/proc", StringComparison.Ordinal) ||
            mount.StartsWith("/sys", StringComparison.Ordinal) ||
            mount.StartsWith("/dev", StringComparison.Ordinal))
            return false;
        return mount.Contains("usb", StringComparison.OrdinalIgnoreCase) ||
               mount.Contains("USB", StringComparison.Ordinal) ||
               mount.Contains("removable", StringComparison.OrdinalIgnoreCase) ||
               mount.Contains("media", StringComparison.OrdinalIgnoreCase) ||
               mount.StartsWith("/opt/media", StringComparison.Ordinal) ||
               mount.StartsWith("/run/media", StringComparison.Ordinal);
    }

    private static void TryAdd(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        var norm = Normalize(path);
        if (!Directory.Exists(norm))
            return;
        if (!Scratch.Contains(norm))
            Scratch.Add(norm);
    }

    private static bool OnDevice(
        int storageId,
        StorageTypeE type,
        StorageStateE state,
        IntPtr pathPtr,
        IntPtr userData)
    {
        _ = storageId;
        _ = userData;
        if (type != StorageTypeE.External)
            return true;
        if (state is not (StorageStateE.Mounted or StorageStateE.MountedReadOnly))
            return true;
        TryAdd(Marshal.PtrToStringAnsi(pathPtr));
        return true;
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
}