using System;
using System.IO;

namespace PcsxTizenTv;

/// <summary>Persiste todas as preferências em Data/ ao pausar/sair.</summary>
internal static class UserConfigStore
{
    internal static void LoadAll(string dataDir)
    {
        if (string.IsNullOrEmpty(dataDir))
            return;
        Directory.CreateDirectory(dataDir);
        SettingsFile.Recover(dataDir);
        RenderProfileStore.Load(dataDir);
        CoreSessionDefaults.Load(dataDir, RenderProfileStore.Current);
        VideoCoreSettingsStore.Load(dataDir);
        VideoOutputFpsStore.Load(dataDir);
        FastForwardStore.Load(dataDir);
        AspectModeStore.Load(dataDir);
        VideoGeometryStore.Load(dataDir);
        ControllerModes.Load(dataDir);
        GameVideoProfileStore.Load(dataDir);
        VideoUpscaleStore.Load(dataDir);
        RomNetworkSettings.Load(dataDir);
        RomCacheSettings.Load(dataDir);
        RomCacheSettings.WarmCacheRoot(dataDir);
        RomSmartCache.MaintainOnStartup(RomNetworkSettings.CacheRoot);
        ExternalStorageRoots.WarmMounts();
        LibraryUiStore.Load(dataDir);
        UiLocale.Load(dataDir);
        RomNetworkSettings.RepairMissingEndpoint();
        EnsureNetworkTemplate(dataDir);
    }

    internal static void SaveAll()
    {
        SaveVideoAndLibraryUi();
        RomNetworkSettings.Save();
        RomCacheSettings.Save();
        UiLocale.Save();
    }

    /// <summary>Perfil, opções de vídeo do core, apresentação, limite de imagem, fast-forward, HUD.</summary>
    internal static void SaveVideoAndLibraryUi()
    {
        RenderProfileStore.Save();
        VideoCoreSettingsStore.Save();
        VideoOutputFpsStore.Save();
        FastForwardStore.Save();
        AspectModeStore.Save();
        VideoUpscaleStore.Save();
        LibraryUiStore.Save();
    }

    private static void EnsureNetworkTemplate(string dataDir)
    {
        var path = Path.Combine(dataDir, "network-rom.txt");
        if (File.Exists(path))
            return;
        try
        {
            File.WriteAllText(path,
                "# mode: local | mixed | network\nmode=network\nurl=http://192.168.3.99:9090/\nmount=\n");
            HostDiag.Note("network-rom.txt criado");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("network-rom-template", ex);
        }
    }
}
