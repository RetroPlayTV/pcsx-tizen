using System;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Session options independent of the graphics preset.</summary>
internal static class CoreSessionDefaults
{
    internal static string AudioInterpolation { get; private set; } = "simple";

    internal static void Load(string dataDir, RenderProfile legacyProfile)
    {
        // Earlier builds coupled this audio option to the graphics preset.
        // Preserve the prior effective value once, independently thereafter.
        AudioInterpolation = legacyProfile == RenderProfile.Performance ? "off" : "simple";
        try
        {
            var path = Path.Combine(dataDir, "audio-core-interpolation.txt");
            if (File.Exists(path))
            {
                var value = File.ReadAllText(path).Trim();
                if (value is "off" or "simple" or "gaussian" or "cubic")
                    AudioInterpolation = value;
                return;
            }
            SettingsFile.Write(path, AudioInterpolation);
        }
        catch (Exception ex) { HostDiag.Fail("audio-defaults-load", ex); }
    }
}
