using System.IO;
using Tizen.Applications;

namespace PcsxTizenTv;

/// <summary>Recursos em <c>shared/res</c> dentro do TPK.</summary>
internal static class LibraryAssets
{
    private const string ShellBackgroundFile = "retrotizen-shell-bg.png";
    private const string ShellBackgroundFallback = "library-hero-bg.jpg";

    internal static string? ShellBackgroundPath() => ResolveRes(ShellBackgroundFile) ?? ResolveRes(ShellBackgroundFallback);

    /// <summary>Alias histórico da biblioteca.</summary>
    internal static string? HeroBackgroundPath() => ShellBackgroundPath();

    internal static string? BrandPath() => ResolveRes("pcsx-brand.png");
    internal static string? WifiPath() => ResolveRes("network-wifi.png");
    internal static string? ChartPath() => ResolveRes("video-grid.png");

    private static string? ResolveRes(string fileName)
    {
        try
        {
            var exe = Application.Current.ApplicationInfo.ExecutablePath;
            var binDir = Path.GetDirectoryName(exe);
            if (string.IsNullOrEmpty(binDir))
                return null;
            var path = Path.GetFullPath(Path.Combine(binDir, "..", "shared", "res", fileName));
            return File.Exists(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }
}