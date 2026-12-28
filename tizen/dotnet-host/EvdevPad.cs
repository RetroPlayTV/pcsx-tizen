using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PcsxTizenTv;

/// <summary>Reads Linux joystick and gamepad event devices without window focus.</summary>
internal static class EvdevPad
{
    private const int O_RDONLY = 0;
    private const int O_NONBLOCK = 0x800;
    private const int EvKey = 1;
    private const int EvAbs = 3;
    private const int JsButton = 0x01;
    private const int JsAxis = 0x02;
    private const int JsInit = 0x80;
    private const int KeyMax = 0x2ff;
    private const int AbsMax = 0x3f;
    private const int JsButtonMapSize = 512; // KEY_MAX - BTN_MISC + 1, ushort entries.
    private const int JsAxisMapSize = 64;    // ABS_CNT.
    private const int Eagain = 11;
    private const int Eintr = 4;

    private sealed class Device
    {
        internal int Fd;
        internal bool IsJs;
        internal int Player;
        internal bool Virtual;
        internal bool Mapped, SwapXY;
        internal bool Live;
        internal int Order;
        internal string Identity = "";
        internal string Path = "";
        internal ushort[]? ButtonMap;
        internal byte[]? AxisMap;
        internal bool HasDigitalL2;
        internal bool HasDigitalR2;
        internal bool CompensatePulses;
        internal JoydevPulseFilter Vertical, RightTrigger;
        internal readonly Dictionary<int, AxisRange> AbsInfo = new();
        internal readonly Dictionary<int, short> JsTriggerNeutral = new();
    }

    private sealed class AxisRange
    {
        internal int Value;
        internal int Min;
        internal int Max;
        internal int Flat;
    }

    private static Thread? _thread;
    private static volatile bool _stop;
    private static int _resyncRequested;
    private static readonly LinuxDirectionRouter Directions = new();
    private static int _errno;
    private static int _connectedPorts;
    private static int _openOrder;
    internal static string Status { get; private set; } = "pad?";
    internal static int Devices { get; private set; }

    internal static bool HasDevice(int port) =>
        port is >= 0 and <= 1 && (Volatile.Read(ref _connectedPorts) & (1 << port)) != 0;

    internal static void Start()
    {
        if (_thread != null)
            return;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "evdev-pad" };
        _thread.Start();
        if (PadInputTrace.Enabled)
            new Thread(TraceEventDevices) { IsBackground = true, Name = "evdev-trace" }.Start();
    }

    internal static void Stop() => _stop = true;

    internal static void RequestResync() => Interlocked.Exchange(ref _resyncRequested, 1);

    private static void Loop()
    {
        var devices = new List<Device>();
        var buffer = new byte[64];
        var nextScan = Environment.TickCount64 + 1000;
        while (!_stop)
        {
            if (Interlocked.Exchange(ref _resyncRequested, 0) != 0)
            {
                Directions.BeginResync();
                foreach (var device in devices)
                {
                    CloseDevice(device);
                    PadState.ClearEvdevPort(device.Player);
                    PadState.SetEvdevConnected(device.Player, false);
                }
                devices = ScanDevices();
                Directions.EndResync(devices.Where(d => d.IsJs).Select(d => d.Identity));
                nextScan = Environment.TickCount64 + 1000;
                UpdateStatus(devices.Count);
            }
            if (devices.Count == 0)
            {
                Thread.Sleep(100);
                if (_stop)
                    break;
                if (Environment.TickCount64 < nextScan) continue;
                devices = ScanDevices();
                nextScan = Environment.TickCount64 + 1000;
                UpdateStatus(devices.Count);
                continue;
            }

            if (Environment.TickCount64 >= nextScan)
            {
                var previous = devices.Count;
                if (devices.All(d => d.IsJs))
                    for (var i = 0; i < 32 && devices.Count < 16; i++) TryOpenJs(devices, i);
                else if (devices.Count < 2)
                    for (var i = 0; i < 32 && devices.Count < 2; i++) TryOpenEvent(devices, i);
                if (previous != devices.Count) RebalanceJsPorts(devices);
                UpdateConnectedPorts(devices);
                Devices = devices.Count;
                if (previous != devices.Count) UpdateStatus(devices.Count);
                nextScan = Environment.TickCount64 + 1000;
            }

            var any = false;
            for (var i = devices.Count - 1; i >= 0; i--)
            {
                var device = devices[i];
                if (device.CompensatePulses)
                {
                    var now = Environment.TickCount64;
                    if (device.Vertical.ReleaseDue(now))
                        PublishVertical(device, 0, false);
                    if (device.RightTrigger.ReleaseDue(now))
                        PadState.SetButton(device.Player, PadState.R2, false);
                }
                int count;
                try
                {
                    count = Read(device.Fd, buffer, buffer.Length);
                }
                catch
                {
                    count = -1;
                }

                if (count == 0)
                {
                    RemoveDevice(devices, i);
                    continue;
                }
                if (count < 0)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != Eagain && error != Eintr)
                        RemoveDevice(devices, i);
                    continue;
                }

                any = true;
                try
                {
                    if (device.IsJs)
                        ParseJs(device, buffer, count, devices);
                    else
                        ParseEvent(device, buffer, count);
                }
                catch (Exception ex)
                {
                    HostDiag.FailOnce("pad-parse", ex);
                    RemoveDevice(devices, i);
                }
            }

            if (devices.Count == 0)
                UpdateStatus(0);
            // Keep idle input latency below a quarter of a 60 Hz frame before scheduling jitter.
            if (!any)
                Thread.Sleep(4);
        }

        foreach (var device in devices)
        {
            if (device.IsJs) Directions.Forget(device.Identity);
            CloseDevice(device);
            PadState.ClearEvdevPort(device.Player);
            PadState.SetEvdevConnected(device.Player, false);
        }
        PadState.ConfigurePhysicalPair(false);
        Devices = 0;
        Volatile.Write(ref _connectedPorts, 0);
        Status = "pad off";
    }

    private static List<Device> ScanDevices()
    {
        var devices = new List<Device>(2);
        for (var i = 0; i < 32 && devices.Count < 16; i++)
            TryOpenJs(devices, i);

        // Use event* only when no joydev interface exists; otherwise the same pad
        // would be read twice and its per-device button state could fight itself.
        if (devices.Count == 0)
        {
            for (var i = 0; i < 32 && devices.Count < 2; i++)
                TryOpenEvent(devices, i);
        }

        Devices = devices.Count;
        RebalanceJsPorts(devices);
        UpdateConnectedPorts(devices);
        if (devices.Count > 0)
            HostDiag.Note("pad interfaces " + devices.Count);
        return devices;
    }

    private static void UpdateStatus(int count)
    {
        var usb = ProbeUsb();
        var pad = count > 0 ? $"pad {count}" : ErrnoName(_errno);
        Status = usb + " " + pad;
        HostDiag.Note("pad " + Status);
    }

    private static string ErrnoName(int err) => err switch
    {
        0 => "pad ausente",
        1 or 13 => "pad bloqueado",
        2 => "pad ausente",
        _ => "pad err " + err,
    };

    private static string ProbeUsb()
    {
        try
        {
            using var usb = new Tizen.System.Usb.UsbManager();
            var list = usb.AvailableDevices;
            Tizen.System.Usb.UsbDevice? any = null;
            if (list != null)
            {
                foreach (var dev in list)
                {
                    any ??= dev;
                    var info = dev.DeviceInformation;
                    if (info != null && (info.Class == 3 || info.Class == 0))
                        return $"usb {info.VendorId:x4}:{info.ProductId:x4}";
                }
            }

            var first = any?.DeviceInformation;
            return first == null ? "usb 0" : $"usb {first.VendorId:x4}:{first.ProductId:x4}";
        }
        catch (UnauthorizedAccessException)
        {
            return "usb sem perm";
        }
        catch (NotSupportedException)
        {
            return "usb off";
        }
        catch (Exception ex)
        {
            return "usb " + ex.GetType().Name;
        }
    }

    private static void TryOpenJs(List<Device> devices, int jsIndex)
    {
        var path = $"/dev/input/js{jsIndex}";
        if (devices.Exists(d => d.Path == path)) return;
        var fd = Open(path, O_RDONLY | O_NONBLOCK);
        if (fd < 0)
        {
            _errno = Marshal.GetLastWin32Error();
            return;
        }

        ushort[]? buttonMap;
        byte[]? axisMap;
        try
        {
            buttonMap = ReadJsButtonMap(fd);
            axisMap = ReadJsAxisMap(fd);
        }
        catch (Exception ex)
        {
            Close(fd);
            HostDiag.FailOnce("pad-open-js", ex);
            return;
        }

        if (!ControllerInputMap.IsUsableJoydevMap(buttonMap, axisMap))
        {
            Close(fd);
            HostDiag.NoteOnce("pad-skip-js-" + jsIndex, "pad ignorado sem mapa reconhecido: " + path);
            return;
        }

        // More than two joydev nodes may exist. Keep additional HAT-capable
        // nodes as direction-only candidates without assigning a player port.
        var player = FreePort(devices);
        var hasHat = axisMap != null && Array.Exists(axisMap, code => code is >= 16 and <= 23);
        var jsName = ReadJsName(fd);
        var isVirtual = JoydevPortPlanner.IsVirtualName(jsName);
        // Keep unassigned physical nodes open: their first live event may promote them to P1.
        if (player < 0 && !hasHat && isVirtual)
        {
            Close(fd);
            return;
        }

        var device = new Device
        {
            Fd = fd,
            IsJs = true,
            Player = player,
            Path = path,
            Identity = path + "_" + jsName,
            Virtual = isVirtual,
            CompensatePulses = jsName == "Microsoft_X-Box_360_pad",
            Mapped = HasMappedButton(buttonMap, ControllerInputMap.BtnSouth) &&
                     HasMappedButton(buttonMap, ControllerInputMap.BtnEast),
            SwapXY = JoydevPortPlanner.SwapFaceButtons(jsName, buttonMap),
            Order = _openOrder++,
            ButtonMap = buttonMap,
            AxisMap = axisMap,
        };
        device.HasDigitalL2 = HasMappedButton(device.ButtonMap, ControllerInputMap.BtnTl2);
        device.HasDigitalR2 = HasMappedButton(device.ButtonMap, ControllerInputMap.BtnTr2);
        devices.Add(device);
        if (device.Player >= 0) PadState.SetEvdevConnected(device.Player, true);
        if (PadInputTrace.Enabled)
        {
            PadInputTrace.Write("joydev_device", $"p={device.Player + 1} path={path} name={device.Identity} hat={(hasHat ? 1 : 0)}");
            if (buttonMap != null)
                for (var i = 0; i < buttonMap.Length; i++)
                    if (buttonMap[i] != 0) PadInputTrace.Write("joydev_map", $"p={device.Player + 1} button={i} code={buttonMap[i]}");
            if (axisMap != null)
                for (var i = 0; i < axisMap.Length; i++)
                    if (axisMap[i] != 0) PadInputTrace.Write("joydev_map", $"p={device.Player + 1} axis={i} code={axisMap[i]}");
        }
        HostDiag.Note($"pad aberto P{device.Player + 1} {path} map:{(device.ButtonMap == null ? "indisponivel" : "kernel")}");
    }

    private static void TryOpenEvent(List<Device> devices, int eventIndex)
    {
        var path = $"/dev/input/event{eventIndex}";
        if (devices.Exists(d => d.Path == path)) return;
        var fd = Open(path, O_RDONLY | O_NONBLOCK);
        if (fd < 0)
        {
            _errno = Marshal.GetLastWin32Error();
            return;
        }

        if (!IsGamepadEventDevice(fd, out var supportedKeys))
        {
            Close(fd);
            return;
        }

        var identity = ReadEventIdentity(fd);
        if (!string.IsNullOrEmpty(identity)
            && devices.Exists(device => !device.IsJs && device.Identity == identity))
        {
            Close(fd);
            HostDiag.NoteOnce("pad-duplicate-event-" + identity,
                "interface evdev duplicada ignorada: " + path);
            return;
        }

        var device = new Device
        {
            Fd = fd,
            IsJs = false,
            Player = FreePort(devices),
            Path = path,
            Identity = identity,
            HasDigitalL2 = IsBitSet(supportedKeys, ControllerInputMap.BtnTl2),
            HasDigitalR2 = IsBitSet(supportedKeys, ControllerInputMap.BtnTr2),
        };
        ReadEventAbsInfo(device);
        InitializeEventDevice(device);
        devices.Add(device);
        PadState.SetEvdevConnected(device.Player, true);
        HostDiag.Note($"pad aberto P{device.Player + 1} {path}");
    }

    private static void RemoveDevice(List<Device> devices, int index)
    {
        var device = devices[index];
        devices.RemoveAt(index);
        if (device.IsJs) Directions.Forget(device.Identity);
        CloseDevice(device);
        PadState.ClearEvdevPort(device.Player);
        PadState.SetEvdevConnected(device.Player, false);
        Devices = devices.Count;
        RebalanceJsPorts(devices);
        UpdateConnectedPorts(devices);
        HostDiag.Note($"pad removido P{device.Player + 1}");
    }

    private static void UpdateConnectedPorts(List<Device> devices)
    {
        var mask = 0;
        foreach (var device in devices)
            if (device.Player >= 0) mask |= 1 << device.Player;
        Volatile.Write(ref _connectedPorts, mask);
    }

    // Moves a live physical joydev pad ahead of virtual/silent nodes (see JoydevPortPlanner).
    private static void RebalanceJsPorts(List<Device> devices)
    {
        var js = devices.Where(d => d.IsJs).ToList();
        if (js.Count == 0)
        {
            PadState.ConfigurePhysicalPair(false);
            return;
        }
        var plan = JoydevPortPlanner.Plan(js
            .Select(d => new JoydevPortPlanner.Candidate(d.Player, d.Virtual, d.Live, d.Order, d.Mapped))
            .ToList());
        var changed = false;
        for (var i = 0; i < js.Count; i++)
        {
            if (js[i].Player == plan[i])
                continue;
            changed = true;
            // A pending neutral belongs to the original device, not its next port.
            if (js[i].CompensatePulses)
            {
                PublishVertical(js[i], 0, true);
                js[i].Vertical = default;
                js[i].RightTrigger = default;
            }
            if (js[i].Player >= 0)
            {
                PadState.ClearEvdevPort(js[i].Player);
                PadState.SetEvdevConnected(js[i].Player, false);
            }
        }
        var pair = js.Count(d => !d.Virtual && d.Mapped) >= 2;
        PadState.ConfigurePhysicalPair(pair,
            pair && js[Array.IndexOf(plan, 0)].SwapXY,
            pair && js[Array.IndexOf(plan, 1)].SwapXY);
        if (!changed)
            return;
        for (var i = 0; i < js.Count; i++)
            js[i].Player = plan[i];
        foreach (var device in js)
        {
            if (device.Player >= 0)
                PadState.SetEvdevConnected(device.Player, true);
            if (PadInputTrace.Enabled)
                PadInputTrace.Write("joydev_port", $"p={device.Player + 1} path={device.Path} virtual={(device.Virtual ? 1 : 0)} live={(device.Live ? 1 : 0)}");
        }
        UpdateConnectedPorts(devices);
        HostDiag.Note("pad portas: " + string.Join(" ", js.Select(d => $"{d.Path}=P{d.Player + 1}")));
    }

    private static int FreePort(List<Device> devices)
    {
        if (!devices.Exists(d => d.Player == 0)) return 0;
        if (!devices.Exists(d => d.Player == 1)) return 1;
        return -1;
    }

    private static string ReadJsName(int fd)
    {
        var bytes = new byte[128];
        if (Ioctl(fd, ReadRequest((byte)'j', 0x13, bytes.Length), bytes) < 0) return "unknown";
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end).Replace(' ', '_');
    }

    private static void CloseDevice(Device device)
    {
        try { Close(device.Fd); } catch { /* already closed */ }
    }

    private static ushort[]? ReadJsButtonMap(int fd)
    {
        var map = new ushort[JsButtonMapSize];
        return Ioctl(fd, ReadRequest((byte)'j', 0x34, map.Length * sizeof(ushort)), map) >= 0
            ? map
            : null;
    }

    private static byte[]? ReadJsAxisMap(int fd)
    {
        var map = new byte[JsAxisMapSize];
        return Ioctl(fd, ReadRequest((byte)'j', 0x32, map.Length), map) >= 0
            ? map
            : null;
    }

    private static bool HasMappedButton(ushort[]? map, int keyCode)
    {
        if (map == null)
            return false;
        foreach (var mappedCode in map)
        {
            if (mappedCode == keyCode)
                return true;
        }
        return false;
    }

    private static bool IsGamepadEventDevice(int fd, out byte[] supportedKeys)
    {
        supportedKeys = new byte[(KeyMax + 8) / 8];
        if (Ioctl(fd, ReadRequest((byte)'E', 0x20 + EvKey, supportedKeys.Length), supportedKeys) < 0)
            return false;

        for (var code = 0x120; code <= 0x13e; code++)
        {
            if (IsBitSet(supportedKeys, code))
                return true;
        }
        for (var code = 0x220; code <= 0x223; code++)
        {
            if (IsBitSet(supportedKeys, code))
                return true;
        }

        // A few controllers expose only a name plus absolute axes.
        var absBits = new byte[(AbsMax + 8) / 8];
        var hasAbs = Ioctl(fd, ReadRequest((byte)'E', 0x20 + EvAbs, absBits.Length), absBits) >= 0
                     && IsBitSet(absBits, 0) && IsBitSet(absBits, 1);
        if (!hasAbs)
            return false;
        var name = ReadEventName(fd).ToLowerInvariant();
        return name.Contains("gamepad") || name.Contains("joystick") || name.Contains("controller")
               || name.Contains("xbox") || name.Contains("playstation") || name.Contains("dualshock")
               || name.Contains("dualsense");
    }

    private static string ReadEventName(int fd)
        => ReadEventString(fd, 0x06);

    private static string ReadEventIdentity(int fd)
    {
        var unique = ReadEventString(fd, 0x08);
        if (!string.IsNullOrWhiteSpace(unique))
            return "uniq:" + unique;
        var physical = ReadEventString(fd, 0x07);
        return string.IsNullOrWhiteSpace(physical) ? "" : "phys:" + physical;
    }

    private static string ReadEventString(int fd, int requestNumber)
    {
        var bytes = new byte[128];
        if (Ioctl(fd, ReadRequest((byte)'E', requestNumber, bytes.Length), bytes) < 0)
            return "";
        var end = Array.IndexOf(bytes, (byte)0);
        return Encoding.UTF8.GetString(bytes, 0, end < 0 ? bytes.Length : end);
    }

    private static void ReadEventAbsInfo(Device device)
    {
        var supported = new byte[(AbsMax + 8) / 8];
        if (Ioctl(device.Fd, ReadRequest((byte)'E', 0x20 + EvAbs, supported.Length), supported) < 0)
            return;

        for (var code = 0; code <= AbsMax; code++)
        {
            if (!IsBitSet(supported, code))
                continue;
            var raw = new byte[24]; // struct input_absinfo: six s32 values.
            if (Ioctl(device.Fd, ReadRequest((byte)'E', 0x40 + code, raw.Length), raw) < 0)
                continue;
            device.AbsInfo[code] = new AxisRange
            {
                Value = BitConverter.ToInt32(raw, 0),
                Min = BitConverter.ToInt32(raw, 4),
                Max = BitConverter.ToInt32(raw, 8),
                Flat = BitConverter.ToInt32(raw, 16),
            };
        }
    }

    private static void InitializeEventDevice(Device device)
    {
        var keys = new byte[(KeyMax + 8) / 8];
        if (Ioctl(device.Fd, ReadRequest((byte)'E', 0x18, keys.Length), keys) >= 0)
        {
            for (var code = 0; code <= KeyMax; code++)
            {
                if (!IsBitSet(keys, code))
                    continue;
                var id = ControllerInputMap.FromLinuxButtonCode(code);
                if (id >= 0)
                    PadState.SetButton(device.Player, id, true);
            }
        }

        foreach (var item in device.AbsInfo)
        {
            var axis = ControllerInputMap.FromLinuxAbsoluteAxis(item.Key);
            ApplyAxis(device, axis, item.Value.Value, fromJs: false, item.Key, isInitial: true);
        }
    }

    private static void ParseJs(Device device, byte[] buffer, int count, List<Device> devices)
    {
        for (var offset = 0; offset + 8 <= count; offset += 8)
        {
            var value = BitConverter.ToInt16(buffer, offset + 4);
            var type = buffer[offset + 6];
            var number = buffer[offset + 7];
            var initial = (type & JsInit) != 0;
            type = (byte)(type & ~JsInit);
            if (!initial && !device.Live)
            {
                device.Live = true;
                if (!device.Virtual)
                    RebalanceJsPorts(devices);
            }
            if (PadInputTrace.Enabled)
                PadInputTrace.Write("joydev_raw", $"p={device.Player + 1} type={type} number={number} value={value} init={(initial ? 1 : 0)}");

            if (type == JsButton)
            {
                if (initial && value == 0)
                    continue;
                var id = ControllerInputMap.FromJoystickButton(number, device.ButtonMap);
                if (id >= 0)
                    PadState.SetButton(device.Player, id, value != 0);
            }
            else if (type == JsAxis)
            {
                var code = device.AxisMap != null && number < device.AxisMap.Length
                    ? device.AxisMap[number]
                    : -1;
                var axis = ControllerInputMap.FromJoystickAxis(number, device.AxisMap);
                if (initial && (axis == ControllerInputMap.Axis.LeftTrigger || axis == ControllerInputMap.Axis.RightTrigger))
                {
                    // Standard signed joydev triggers rest below zero; positive values mean pressed.
                    device.JsTriggerNeutral[code] = value >= 16000 ? (short)0 : value;
                }
                ApplyAxis(device, axis, value, fromJs: true, code, initial);
            }
        }
    }

    private static void ParseEvent(Device device, byte[] buffer, int count)
    {
        var stride = IntPtr.Size == 8 ? 24 : 16;
        var typeOffset = IntPtr.Size == 8 ? 16 : 8;
        for (var offset = 0; offset + stride <= count; offset += stride)
        {
            var type = BitConverter.ToUInt16(buffer, offset + typeOffset);
            var code = BitConverter.ToUInt16(buffer, offset + typeOffset + 2);
            var value = BitConverter.ToInt32(buffer, offset + typeOffset + 4);
            if (type == EvKey && value != 2)
            {
                PadState.Note("k" + code);
                var id = ControllerInputMap.FromLinuxButtonCode(code);
                if (id >= 0)
                    PadState.SetButton(device.Player, id, value != 0);
            }
            else if (type == EvAbs)
            {
                var axis = ControllerInputMap.FromLinuxAbsoluteAxis(code);
                ApplyAxis(device, axis, value, fromJs: false, code, isInitial: false);
            }
        }
    }

    // A separate, non-grabbing reader observes event nodes even when joydev is present.
    // It never changes PadState or the existing controller mapping.
    private static void TraceEventDevices()
    {
        var devices = new List<(int Fd, int Index)>();
        var permissionDeniedLogged = new HashSet<int>();
        var buffer = new byte[384];
        while (!_stop)
        {
            if (devices.Count == 0)
            {
                for (var i = 0; i < 32; i++)
                {
                    var fd = Open($"/dev/input/event{i}", O_RDONLY | O_NONBLOCK);
                    if (fd < 0)
                    {
                        var error = Marshal.GetLastWin32Error();
                        if (error == 13)
                        {
                            if (permissionDeniedLogged.Add(i))
                                PadInputTrace.Write("event_device", $"index={i} open_errno={error}");
                        }
                        else if (error != 2)
                            PadInputTrace.Write("event_device", $"index={i} open_errno={error}");
                        continue;
                    }
                    var gamepad = IsGamepadEventDevice(fd, out _);
                    var name = ReadEventName(fd).Replace(' ', '_');
                    PadInputTrace.Write("event_device", $"index={i} name={name} gamepad={(gamepad ? 1 : 0)}");
                    devices.Add((fd, i));
                }
            }

            for (var i = devices.Count - 1; i >= 0; i--)
            {
                var device = devices[i];
                var count = Read(device.Fd, buffer, buffer.Length);
                if (count < 0)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == Eagain || error == Eintr) continue;
                    PadInputTrace.Write("event_device", $"index={device.Index} read_errno={error}");
                    Close(device.Fd);
                    devices.RemoveAt(i);
                    continue;
                }
                if (count == 0)
                {
                    Close(device.Fd);
                    devices.RemoveAt(i);
                    continue;
                }

                var stride = IntPtr.Size == 8 ? 24 : 16;
                var offsetType = IntPtr.Size == 8 ? 16 : 8;
                for (var offset = 0; offset + stride <= count; offset += stride)
                {
                    var type = BitConverter.ToUInt16(buffer, offset + offsetType);
                    var code = BitConverter.ToUInt16(buffer, offset + offsetType + 2);
                    var value = BitConverter.ToInt32(buffer, offset + offsetType + 4);
                    // Capture gamepad and navigation codes, excluding typed text.
                    if (type == EvAbs || (type == EvKey && (code >= 0x100 || code is 28 or 103 or 105 or 106 or 108)))
                        PadInputTrace.Write("event_raw", $"index={device.Index} type={type} code={code} value={value}");
                }
            }
            Thread.Sleep(devices.Count == 0 ? 1000 : 8);
        }
        foreach (var device in devices) Close(device.Fd);
    }

    private static void ApplyAxis(Device device, ControllerInputMap.Axis axis, int value, bool fromJs, int absCode, bool isInitial)
    {
        var range = !fromJs && device.AbsInfo.TryGetValue(absCode, out var info) ? info : null;
        switch (axis)
        {
            case ControllerInputMap.Axis.LeftX:
                ApplyStickAxis(device.Player, true, true, NormalizeCenteredAxis(value, range, fromJs));
                break;
            case ControllerInputMap.Axis.LeftY:
                // Linux ABS_Y/joydev Y increase downward; libretro Y is positive downward too.
                ApplyStickAxis(device.Player, true, false, NormalizeCenteredAxis(value, range, fromJs));
                break;
            case ControllerInputMap.Axis.RightX:
                PadState.EvdevSetStickAxis(device.Player, false, true, NormalizeCenteredAxis(value, range, fromJs));
                break;
            case ControllerInputMap.Axis.RightY:
                PadState.EvdevSetStickAxis(device.Player, false, false, NormalizeCenteredAxis(value, range, fromJs));
                break;
            case ControllerInputMap.Axis.DpadX:
            {
                var x = NormalizeHatAxis(value, range, fromJs);
                if (fromJs) Directions.ObserveHat(device.Identity, true, x, isInitial);
                PadState.SetAxisDirection(device.Player, PadState.Left, x < -11000);
                PadState.SetAxisDirection(device.Player, PadState.Right, x > 11000);
                break;
            }
            case ControllerInputMap.Axis.DpadY:
            {
                var y = NormalizeHatAxis(value, range, fromJs);
                var direction = y < -11000 ? -1 : y > 11000 ? 1 : 0;
                if (!device.CompensatePulses || device.Vertical.Observe(direction, Environment.TickCount64, isInitial))
                    PublishVertical(device, y, isInitial);
                break;
            }
            case ControllerInputMap.Axis.LeftTrigger:
                if (!device.HasDigitalL2)
                    PadState.SetButton(device.Player, PadState.L2, IsTriggerDown(value, range, fromJs, device, absCode, isInitial));
                break;
            case ControllerInputMap.Axis.RightTrigger:
                if (!device.HasDigitalR2)
                {
                    var down = IsTriggerDown(value, range, fromJs, device, absCode, isInitial);
                    if (!device.CompensatePulses || device.RightTrigger.ObserveTrigger(value, down, Environment.TickCount64, isInitial))
                        PadState.SetButton(device.Player, PadState.R2, down);
                }
                break;
        }
    }

    private static void PublishVertical(Device device, short y, bool initial)
    {
        if (device.IsJs) Directions.ObserveHat(device.Identity, false, y, initial);
        PadState.SetAxisDirection(device.Player, PadState.Up, y < -11000);
        PadState.SetAxisDirection(device.Player, PadState.Down, y > 11000);
    }

    private static void ApplyStickAxis(int player, bool leftStick, bool xAxis, short value)
    {
        PadState.EvdevSetStickAxis(player, leftStick, xAxis, value);
        if (!leftStick)
            return;
        if (xAxis)
        {
            PadState.SetStickDirection(player, PadState.Left, value < -11000);
            PadState.SetStickDirection(player, PadState.Right, value > 11000);
        }
        else
        {
            PadState.SetStickDirection(player, PadState.Up, value < -11000);
            PadState.SetStickDirection(player, PadState.Down, value > 11000);
        }
    }

    private static short NormalizeCenteredAxis(int value, AxisRange? range, bool fromJs)
    {
        if (fromJs)
            return (short)Math.Clamp(value, -32767, 32767);
        if (range == null || range.Max <= range.Min)
            return ScaleAxis(value);
        return ControllerInputMap.NormalizeCenteredAxis(value, range.Min, range.Max, range.Flat);
    }

    private static short NormalizeHatAxis(int value, AxisRange? range, bool fromJs)
    {
        if (fromJs && value is >= -1 and <= 1)
            return ControllerInputMap.NormalizeJoystickHat(value);
        return NormalizeCenteredAxis(value, range, fromJs);
    }

    private static bool IsTriggerDown(int value, AxisRange? range, bool fromJs, Device device, int axisCode, bool isInitial)
    {
        if (fromJs)
        {
            if (!device.JsTriggerNeutral.TryGetValue(axisCode, out var neutral))
                return value > 16000;
            if (neutral < -16000)
                return value > -8000;
            return Math.Abs(value - neutral) > 16000;
        }

        if (range == null || range.Max <= range.Min)
            return value > 16000;
        var fraction = (value - range.Min) / (double)(range.Max - range.Min);
        var initialFraction = (range.Value - range.Min) / (double)(range.Max - range.Min);
        if (isInitial && initialFraction >= 0.85)
            return fraction >= 0.85;
        if (initialFraction is >= 0.35 and <= 0.65)
            return fraction >= 0.75 || fraction <= 0.25;
        return fraction >= 0.55;
    }

    private static short ScaleAxis(int value)
    {
        if (value is -1 or 0 or 1)
            return (short)(value * 32767);
        if (value is >= -127 and <= 127)
        {
            if (Math.Abs(value) < 16)
                return 0;
            return (short)(value * 32767 / 127);
        }

        if (Math.Abs(value) < 4096)
            return 0;
        return (short)Math.Clamp(value, -32767, 32767);
    }

    private static bool IsBitSet(byte[] bits, int index) =>
        index >= 0 && index / 8 < bits.Length && (bits[index / 8] & (1 << (index & 7))) != 0;

    // ioctl takes a native unsigned long (32 bits on the TV).
    private static nuint ReadRequest(byte type, int number, int size) =>
        (2u << 30) | ((uint)size << 16) | ((uint)type << 8) | (uint)number;

    [DllImport("libc.so.6", EntryPoint = "open", SetLastError = true)]
    private static extern int Open(string path, int flags);

    [DllImport("libc.so.6", EntryPoint = "read", SetLastError = true)]
    private static extern int Read(int fd, byte[] buffer, int count);

    [DllImport("libc.so.6", EntryPoint = "close")]
    private static extern int Close(int fd);

    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, nuint request, [Out] byte[] data);

    [DllImport("libc.so.6", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, nuint request, [Out] ushort[] data);
}
