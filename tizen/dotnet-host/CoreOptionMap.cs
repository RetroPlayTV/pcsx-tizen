using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

/// <summary>Pinned core option strings for retro_get_variable.</summary>
internal sealed class CoreOptionMap : IDisposable
{
    private readonly object _gate = new();
    private readonly Dictionary<string, IntPtr> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntPtr> _internedValues = new(StringComparer.Ordinal);
    private readonly List<IntPtr> _allocatedValues = new();
    private Dictionary<string, string> _requested = new(StringComparer.Ordinal);
    private Dictionary<string, string> _consumed = new(StringComparer.Ordinal);
    private bool _dirty;
    private bool _disposed;
    private bool _frameskipAuto; // owned by FrameskipGovernor (core thread)

    internal void ApplyProfile(RenderProfile profile)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Session defaults remain independent of graphics presets.
            ["pcsx_rearmed_bios"] = "HLE",
            ["pcsx_rearmed_drc"] = "enabled",
            ["pcsx_rearmed_memcard1"] = "serial",
            ["pcsx_rearmed_memcard2"] = "shared",
            ["pcsx_rearmed_multitap"] = "disabled",
            ["pcsx_rearmed_analog_combo"] = "disabled",
            ["pcsx_rearmed_spu_interpolation"] = CoreSessionDefaults.AudioInterpolation,
        };
        foreach (var option in VideoCoreSettingsStore.CoreOptions(profile))
            options[option.Key] = option.Value;
        GateEffectiveVideoOptions(options);
        lock (_gate)
        {
            ApplyFrameskip(options, _frameskipAuto);
            if (_disposed || SameOptions(_requested, options))
                return;
            var pointers = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
            foreach (var kv in options)
                pointers[kv.Key] = InternValue(kv.Value);
            _values.Clear();
            foreach (var kv in pointers)
                _values[kv.Key] = kv.Value;
            _requested = options;
            _dirty = !SameOptions(_consumed, _requested);
        }
        HostDiag.Note("core video opts " + RenderProfileDefs.Label(profile));
    }

    /// <summary>
    /// Resolves combinations the core cannot render correctly, after global and per-game
    /// overrides. Saved preferences stay untouched; only the value sent to the core changes.
    /// </summary>
    internal static void GateEffectiveVideoOptions(Dictionary<string, string> options)
    {
        var enhanced = options.TryGetValue("pcsx_rearmed_neon_enhancement_enable", out var e) && e == "enabled";
        if (!enhanced)
            options["pcsx_rearmed_neon_enhancement_tex_adj_v2"] = "disabled";
        // Hi-res downscaling (scale_hires) and 2x enhanced resolution are incompatible in
        // frontend/libretro.c: vout_set_mode() shrinks the output to 320 columns using the
        // native width (512), while vout_flip() still copies the 2x buffer without
        // downscaling. The TV then shows only the left 320 of 1024 columns (zoomed in,
        // anchored left) and 2x 320-wide modes come out as 640x240. Reproduced with
        // Toy Story 2 (SLUS-00893). Enhanced output already exceeds 240p, so drop the
        // downscale whenever 2x is effective.
        if (enhanced)
            options["pcsx_rearmed_scale_hires"] = "disabled";
    }

    /// <summary>
    /// Frameskip is never part of a preset: every game loads with it disabled and only
    /// FrameskipGovernor switches it to "auto" in flight (see FrameskipGovernor).
    /// </summary>
    internal static void ApplyFrameskip(Dictionary<string, string> options, bool auto)
    {
        options["pcsx_rearmed_frameskip_type"] = auto ? "auto" : "disabled";
        options["pcsx_rearmed_frameskip_interval"] = FrameskipGovernor.CoreInterval;
    }

    internal bool FrameskipAuto { get { lock (_gate) return _frameskipAuto; } }

    /// <summary>Requests frameskip auto/disabled; the core picks it up via GET_VARIABLE_UPDATE.</summary>
    internal bool SetFrameskipAuto(bool auto)
    {
        lock (_gate)
        {
            if (_disposed || _frameskipAuto == auto && _requested.Count > 0)
                return false;
            _frameskipAuto = auto;
            if (_requested.Count == 0)
                return false;   // no profile applied yet: ApplyProfile will include it
            var options = new Dictionary<string, string>(_requested, StringComparer.Ordinal);
            ApplyFrameskip(options, auto);
            if (SameOptions(_requested, options))
                return false;
            foreach (var key in new[] { "pcsx_rearmed_frameskip_type", "pcsx_rearmed_frameskip_interval" })
                _values[key] = InternValue(options[key]);
            _requested = options;
            _dirty = !SameOptions(_consumed, _requested);
            return true;
        }
    }

    private static bool SameOptions(Dictionary<string, string> previous, Dictionary<string, string> next)
    {
        if (previous.Count != next.Count)
            return false;
        foreach (var pair in next)
            if (!previous.TryGetValue(pair.Key, out var value) || value != pair.Value)
                return false;
        return true;
    }

    internal bool TryGetValuePointer(string key, out IntPtr cstr)
    {
        lock (_gate)
            return _values.TryGetValue(key, out cstr);
    }

    internal bool ConsumeDirty()
    {
        lock (_gate)
        {
            if (!_dirty)
                return false;
            _dirty = false;
            _consumed = new Dictionary<string, string>(_requested, StringComparer.Ordinal);
            return true;
        }
    }

    private IntPtr InternValue(string value)
    {
        if (_internedValues.TryGetValue(value, out var pointer))
            return pointer;
        pointer = NativeCore.AllocCString(value);
        _internedValues[value] = pointer;
        _allocatedValues.Add(pointer);
        return pointer;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _values.Clear();
            _requested.Clear();
            _consumed.Clear();
            _internedValues.Clear();
            foreach (var pointer in _allocatedValues)
                NativeCore.FreeCString(pointer);
            _allocatedValues.Clear();
            _dirty = false;
        }
    }
}
