namespace PcsxTizenTv;

/// <summary>User-facing strings (no libretro jargon on screen).</summary>
internal static class TvUiCopy
{
    internal static string BootDetail(CorePhase phase) => phase switch
    {
        CorePhase.Dlopen => UiLocale.Pick(
            "A localizar o nucleo PCSX",
            "Locating PCSX core",
            "Buscando nucleo PCSX"),
        CorePhase.Wiring => UiLocale.Pick(
            "Video, audio e comandos",
            "Video, audio and input",
            "Video, audio y mandos"),
        CorePhase.Initializing => UiLocale.Pick(
            "Isto pode demorar cerca de 30 segundos",
            "This can take about 30 seconds",
            "Puede tardar unos 30 segundos"),
        CorePhase.WaitingForRom => UiLocale.Pick(
            "Pronto para escolher um jogo",
            "Ready to pick a game",
            "Listo para elegir un juego"),
        CorePhase.Failed => UiLocale.Pick(
            "Verifique os logs de desenvolvimento",
            "Check development logs",
            "Revise los logs de desarrollo"),
        _ => UiLocale.Pick(
            "A preparar o ambiente",
            "Preparing environment",
            "Preparando entorno"),
    };

    internal static float BootProgress(CorePhase phase, int bootPhase) => phase switch
    {
        CorePhase.Dlopen => 0.38f,
        CorePhase.Wiring => 0.52f,
        CorePhase.Initializing => 0.78f,
        CorePhase.WaitingForRom => 1f,
        CorePhase.Failed => 0f,
        _ => bootPhase switch
        {
            0 => 0.12f,
            1 => 0.22f,
            2 => 0.28f,
            _ => 0.18f,
        },
    };

    internal static string LoadingStatus(CorePhase phase) => phase switch
    {
        CorePhase.WaitingForRom => UiLocale.Pick(
            "A ler ficheiros do jogo",
            "Reading game files",
            "Leyendo archivos del juego"),
        CorePhase.Running => UiStrings.LoadingVideo,
        CorePhase.Initializing => UiLocale.Pick(
            "A aguardar o emulador",
            "Waiting for emulator",
            "Esperando al emulador"),
        _ => UiLocale.Pick("Só mais um momento", "One moment", "Un momento"),
    };

    internal static string LibrarySubtitle(int gameCount, int usbGameCount)
    {
        if (gameCount == 0)
        {
            var mounts = ExternalStorageRoots.MountRoots().Count;
            return mounts > 0
                ? "Pendrive ligado · sem jogos na pasta"
                : "Copie ROMs para o USB ou Data/games";
        }

        if (usbGameCount > 0 && usbGameCount < gameCount)
            return $"{gameCount} jogos · {usbGameCount} no pendrive";
        if (usbGameCount == gameCount && usbGameCount > 0)
            return $"{gameCount} jogos no pendrive";
        return $"{gameCount} jogos no aparelho";
    }

    internal static string CoverHint() =>
        "Capa opcional: jogo.png ou covers/jogo.png";
}