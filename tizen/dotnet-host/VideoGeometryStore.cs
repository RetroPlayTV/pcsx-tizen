using System;
using System.IO;
using System.Globalization;

namespace PcsxTizenTv;

internal readonly struct VideoGeometrySettings
{
    internal static VideoGeometrySettings Default => new(100, 0, 0, 0, 0, 0, 0);
    internal readonly int Zoom, Left, Right, Top, Bottom, X, Y;
    internal VideoGeometrySettings(int zoom, int left, int right, int top, int bottom, int x, int y)
    {
        Zoom = Math.Clamp(zoom, 80, 200);
        Left = Math.Clamp(left, 0, 20);
        Right = Math.Clamp(right, 0, 20);
        Top = Math.Clamp(top, 0, 20);
        Bottom = Math.Clamp(bottom, 0, 20);
        X = Math.Clamp(x, -20, 20);
        Y = Math.Clamp(y, -20, 20);
    }
}

internal enum VideoGeometryOption { Zoom, Left, Right, Top, Bottom, X, Y, Reset }

internal static class VideoGeometryStore
{
    internal static VideoGeometrySettings Current { get; private set; } = VideoGeometrySettings.Default;
    private static string? _dir;

    internal static void Load(string? dir)
    {
        _dir = dir;
        Current = VideoGeometrySettings.Default;
        if (string.IsNullOrEmpty(dir)) return;
        try
        {
            var path = Path.Combine(dir, "video-geometry.txt");
            if (!File.Exists(path)) return;
            var parts = File.ReadAllText(path).Trim().Split(',');
            var values = new[] { 100, 0, 0, 0, 0, 0, 0 };
            for (var i = 0; i < Math.Min(parts.Length, values.Length); i++)
                if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    values[i] = n;
            Current = new VideoGeometrySettings(values[0], values[1], values[2], values[3], values[4], values[5], values[6]);
        }
        catch (Exception ex) { HostDiag.Fail("video-geometry-load", ex); }
    }

    internal static int Value(VideoGeometryOption option) => option switch
    {
        VideoGeometryOption.Zoom => Current.Zoom,
        VideoGeometryOption.Left => Current.Left,
        VideoGeometryOption.Right => Current.Right,
        VideoGeometryOption.Top => Current.Top,
        VideoGeometryOption.Bottom => Current.Bottom,
        VideoGeometryOption.X => Current.X,
        VideoGeometryOption.Y => Current.Y,
        _ => 0,
    };

    internal static void Cycle(VideoGeometryOption option)
    {
        var g = Current;
        int Next(int value, int min, int max) => value >= max ? min : value + 5;
        Current = option == VideoGeometryOption.Reset ? VideoGeometrySettings.Default : new VideoGeometrySettings(
            option == VideoGeometryOption.Zoom ? Next(g.Zoom, 80, 200) : g.Zoom,
            option == VideoGeometryOption.Left ? Next(g.Left, 0, 20) : g.Left,
            option == VideoGeometryOption.Right ? Next(g.Right, 0, 20) : g.Right,
            option == VideoGeometryOption.Top ? Next(g.Top, 0, 20) : g.Top,
            option == VideoGeometryOption.Bottom ? Next(g.Bottom, 0, 20) : g.Bottom,
            option == VideoGeometryOption.X ? Next(g.X, -20, 20) : g.X,
            option == VideoGeometryOption.Y ? Next(g.Y, -20, 20) : g.Y);
        Save();
    }

    internal static void SelectZoom(int zoom)
    {
        var g = Current;
        Current = new VideoGeometrySettings(zoom, g.Left, g.Right, g.Top, g.Bottom, g.X, g.Y);
        Save();
    }

    private static void Save()
    {
        VideoGeometrySettings g;
        if (string.IsNullOrEmpty(_dir)) return;
        try
        {
            g = Current;
            SettingsFile.Write(Path.Combine(_dir, "video-geometry.txt"),
                string.Join(",", new[] { g.Zoom, g.Left, g.Right, g.Top, g.Bottom, g.X, g.Y }));
        }
        catch (Exception ex) { HostDiag.Fail("video-geometry-save", ex); }
    }
}
