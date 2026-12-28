namespace PcsxTizenTv;

/// <summary>Textos da interface — pt / en / es via <see cref="UiLocale"/>.</summary>
internal static class UiStrings
{
    private static string L(string pt, string en, string es) => UiLocale.Pick(pt, en, es);

    internal static string On => L("Ligado", "On", "Activo");
    internal static string Off => L("Desligado", "Off", "Apagado");
    internal static string OnOff(bool on) => on ? On : Off;
    internal static string Yes => L("Sim", "Yes", "Si");
    internal static string No => L("Nao", "No", "No");
    internal static string Cancel => L("Cancelar", "Cancel", "Cancelar");
    internal static string Back => L("Voltar", "Back", "Volver");

    internal static string TabGames => L("JOGOS", "GAMES", "JUEGOS");
    internal static string TabNet => L("REDE", "NETWORK", "RED");
    internal static string TabVideo => "VIDEO";
    internal static string TabCovers => L("CAPAS", "COVERS", "CARÁTULAS");
    internal static string TabStorage => L("ARMAZ.", "STORAGE", "ALMAC.");
    internal static string TabMenu => L("SISTEMA", "SYSTEM", "SISTEMA");
    internal static string RowCacheLimit => L("Limite Smart Cache", "Smart Cache limit", "Límite Smart Cache");
    internal static string RowCacheDest => L("Destino", "Destination", "Destino");
    internal static string RowCacheLru => L("LRU automático", "Automatic LRU", "LRU automático");
    internal static string RowCacheResume => L("Retomar downloads", "Resume downloads", "Reanudar descargas");
    internal static string RowCacheEvictHalf => L("Libertar metade", "Free half", "Liberar mitad");
    internal static string RowCachePrunePartials => L("Limpar parciais antigos", "Clear old partials", "Limpiar parciales antiguos");
    internal static string RowCachePruneAllIncomplete => L("Apagar incompletos", "Delete incomplete", "Borrar incompletos");
    internal static string StoragePageHint => L(
        "PCSX TV Smart Cache guarda ROMs baixadas (inclui .part). OK altera. Uso à direita.",
        "PCSX TV Smart Cache stores ROMs (includes .part files). OK changes row. Usage on the right.",
        "Smart Cache guarda ROMs (incluye .part). OK cambia. Uso a la derecha.");
    internal static string StoragePartialTag => L(" (parcial)", " (partial)", " (parcial)");
    internal static string CoverLayoutFront => L("Capa frontal", "Front cover", "Portada");
    internal static string RowSelectedCover => L("Baixar capa selecionada", "Download selected cover", "Descargar carátula elegida");
    internal static string RowCancelCovers => L("Cancelar downloads", "Cancel downloads", "Cancelar descargas");
    internal static string CoverPageHint => L("Capas locais têm prioridade. Escolha o formato e baixe a capa selecionada ou todas as capas faltantes. Cancelar não apaga arquivos já gravados.", "Local covers take priority. Choose a format and download the selected cover or all missing covers. Cancel preserves completed files.", "Las carátulas locales tienen prioridad. Elige formato y descarga una o todas las faltantes. Cancelar conserva archivos guardados.");

    internal static string LibraryTitle => L("Biblioteca", "Library", "Biblioteca");
    internal static string PickGame => L("Escolha um jogo", "Pick a game", "Elige un juego");
    internal static string NoRoms => L("Sem ROMs", "No ROMs", "Sin ROMs");

    internal static string MissingBinOnServer(string? serverRoot) => L(
        "BIN em falta no PC para este jogo (só há .cue no servidor). "
        + "Copie o .bin/.img para a pasta no PC e REDE → Atualizar biblioteca."
        + (string.IsNullOrWhiteSpace(serverRoot) ? "" : "\nPasta: " + serverRoot),
        "Track file (.bin/.img) missing on the PC for this game (cue-only on server). "
        + "Copy the bin to the PC folder, then NETWORK → Refresh library."
        + (string.IsNullOrWhiteSpace(serverRoot) ? "" : "\nFolder: " + serverRoot),
        "Falta el .bin/.img en el PC (solo .cue en el servidor). "
        + "Copia el bin a la carpeta del PC y RED → Actualizar biblioteca."
        + (string.IsNullOrWhiteSpace(serverRoot) ? "" : "\nCarpeta: " + serverRoot));

    internal static string MissingBinShort => L(
        "BIN em falta no servidor (index: missing_bin).",
        "Track file missing on server (index: missing_bin).",
        "Falta .bin en el servidor (index: missing_bin).");

    internal static string GamesCount(int n) => L(
        $"PS1  ·  {n} jogos",
        $"PS1  ·  {n} games",
        $"PS1  ·  {n} juegos");

    internal static string FooterGames =>
        L("△▽ lista    ◁▷ aba    OK joga    Info: FPS",
            "△▽ list    ◁▷ tab    OK play    Info: FPS",
            "△▽ lista    ◁▷ pestaña    OK jugar    Info: FPS");

    internal const string AcceptKey = "A/×/OK";
    internal const string BackKey = "B/○";
    internal static string GoBack => BackKey + " " + Back;
    internal static string ConfirmKey => AcceptKey + L(" Confirmar", " Confirm", " Confirmar");
    internal static string CancelKey => BackKey + " " + Cancel;
    internal static string Choose => L("↑↓ Escolher", "↑↓ Choose", "↑↓ Elegir");
    internal static string Pages => L("←→ ou LB/RB Páginas", "←→ or LB/RB Pages", "←→ o LB/RB Páginas");
    internal static string FooterSettingsRow =>
        Choose + L("    ←→ ou LB/RB Abas", "    ←→ or LB/RB Tabs", "    ←→ o LB/RB Pestañas") +
        "    " + ConfirmKey + "    " + GoBack;
    internal static string FooterChoice =>
        Choose + "    " + AcceptKey + L(" Aplicar", " Apply", " Aplicar") + "    " + CancelKey;
    internal static string FooterNetEdit(bool port) =>
        (port ? "↑↓ ±1    ←→ ±10    LB/RB ±100    LT/RT ±1000"
              : "↑↓ ±1    ←→ IP    LB/RB ±10    LT/RT ±50") +
        "    " + AcceptKey + L(" Salvar", " Save", " Guardar") + "    " + CancelKey;
    internal static string FooterAbout => AcceptKey + " · " + GoBack;
    internal static string PauseShortcut => "Select + Start   " + L("Pausar jogo", "Pause game", "Pausar juego");

    internal static string HeroHintPlay =>
        L("Cima/Baixo: mudar  ·  OK: jogar",
            "Up/Down: change  ·  OK: play",
            "Arriba/Abajo: cambiar  ·  OK: jugar");

    internal static string MetaGenre => L("Género", "Genre", "Género");
    internal static string MetaDeveloper => L("Desenvolvedor", "Developer", "Desarrollador");
    internal static string MetaPublisher => L("Editora", "Publisher", "Editor");
    internal static string MetaReleased => L("Lançamento", "Released", "Lanzamiento");
    internal static string MetaScreenshots(int n) => L(
        $"{n} captura(s) no catálogo",
        $"{n} screenshot(s) in catalog",
        $"{n} captura(s) en el catálogo");
    internal static string CatalogLoading => L(
        "A carregar ficha do jogo",
        "Loading game info",
        "Cargando ficha del juego");

    internal static string RowCovers => L("Capas", "Covers", "Caratulas");
    internal static string RowCoverLayout => L("Exibir capa", "Cover display", "Mostrar caratula");
    internal static string CoverLayoutDisc => L("Disco", "Disc", "Disco");
    internal static string CoverLayoutJewel => L("Capa + contracapa", "Front + back", "Caratula + contraportada");
    internal static string CoverLoading => L("A carregar capa", "Loading cover", "Cargando caratula");
    internal static string RowAutoRefresh => L("Atualização automática da biblioteca", "Auto-refresh library", "Actualizar biblioteca automáticamente");
    internal static string RowRefreshCovers => L("Baixar todas as capas faltantes", "Download all missing covers", "Descargar carátulas faltantes");
    internal static string RowClearCoverCache => L("Limpar cache capas", "Clear cover cache", "Borrar cache capas");
    internal static string RowNetSource => L("Fonte", "Source", "Fuente");
    internal static string RowNetIp => L("IP", "IP", "IP");
    internal static string RowNetPort => L("Porta", "Port", "Puerto");
    internal static string RowNetRefresh => L("Atualizar biblioteca", "Refresh library", "Actualizar biblioteca");
    internal static string RowNetTest => L("Testar servidor", "Test server", "Probar servidor");
    internal static string RowVideoProfile => L("Perfil", "Profile", "Perfil");
    internal static string RowVideoSampling => L("Filtro de imagem", "Image filter", "Filtro de imagen");
    internal static string RowVideoAspect => L("Proporcao", "Aspect", "Proporcion");
    internal static string RowVideoScanlines => L("Scanlines", "Scanlines", "Scanlines");
    internal static string RowVideoScanlineStrength => L("Intensidade scanlines", "Scanline intensity", "Intensidad de scanlines");
    internal static string RowVideoScanlineThickness => L("Espessura scanlines", "Scanline thickness", "Grosor de scanlines");
    internal static string RowVideoFpsLimit => L("Limite de FPS da imagem", "Image FPS limit", "Límite de FPS de imagen");
    internal static string RowVideoFast => L("Avanco", "Fast forward", "Avance");
    internal static string RowVideoHud => L("Metricas no jogo (Info)", "In-game metrics (Info)", "Metricas en juego (Info)");
    internal static string RowVideoAdvanced => L("Opcoes avancadas do core", "Core advanced options", "Opciones avanzadas del core");
    internal static string RowVideoEnhancedResolution => L("Resolução interna", "Internal resolution", "Resolución interna");
    internal static string RowVideoHiResDownscaling => L("Reduzir modos de alta resolucao", "Downscale high-resolution modes", "Reducir modos de alta resolucion");
    internal static string RowVideoTextureFixup => L("Correção de textura em 2x", "2x texture fixup", "Correccion de textura en 2x");
    internal static string RowVideoDithering => L("Dithering do PS1", "PS1 dithering", "Dithering de PS1");
    internal static string RowVideoThreadedRendering => L("Renderizacao em thread", "Threaded rendering", "Renderizado en hilo");
    internal static string RowVideoInterlaced => L("Video entrelacado", "Interlaced video", "Video entrelazado");
    internal static string RowVideoFrameSkip => L("Pular quadros", "Frame skip", "Saltar cuadros");
    internal static string RowVideoRgb32 => L("Saida de cor RGB32", "RGB32 color output", "Salida de color RGB32");
    internal static string RowVideoOverscan => L("Bordas horizontais (overscan)", "Horizontal borders (overscan)", "Bordes horizontales (overscan)");
    internal static string RowVideoCentering => L("Centralizacao de tela", "Screen centering", "Centrado de pantalla");
    internal static string RowVideoCenteringX => L("Ajuste manual X", "Manual X adjustment", "Ajuste manual X");
    internal static string RowVideoCenteringY => L("Ajuste manual Y", "Manual Y adjustment", "Ajuste manual Y");
    internal static string RowVideoCenteringHeight => L("Ajuste manual de altura", "Manual height adjustment", "Ajuste manual de altura");

    internal static string MenuLanguage => L("Idioma", "Language", "Idioma");
    internal static string MenuSaveChanges => L("Salvar alteracoes", "Save settings", "Guardar cambios");
    internal static string MenuPageHint => L(
        "OK em Atualizar capas ou Limpar cache.",
        "OK on Refresh covers or Clear cover cache.",
        "OK en Actualizar o Borrar cache.");
    internal static string CoverCacheCleared => L(
        "Cache de capas limpo. Atualize capas.",
        "Cover cache cleared. Refresh covers.",
        "Cache borrado. Actualice caratulas.");
    internal static string MenuAbout => L("Sobre", "About", "Acerca de");

    internal static string SettingsSaved =>
        L("Alteracoes gravadas.", "Settings saved.", "Cambios guardados.");

    internal static string MenuHint =>
        L("Grava rede, video, capas e idioma.", "Saves network, video, covers and language.",
            "Guarda red, video, caratulas e idioma.");

    internal static string VideoPageHint =>
        L("Global. O limite reduz atualizações da imagem; o jogo mantém a cadência original.",
            "Global. The limit reduces image updates; the game keeps its original cadence.",
            "Global. El límite reduce actualizaciones; el juego mantiene su cadencia original.");

    internal static string VideoAdvancedPageHint => L(
        "Auto respeita o perfil (Qualidade usa core Equilibrado na TV). Ajustes aplicam ao retomar; RGB32 vale no próximo jogo. X/Y/altura só valem em Centralização Manual.",
        "Auto follows the profile (TV core uses Balanced for Quality). Changes apply after resuming; RGB32 takes effect next game. X/Y/height only apply in Manual centering.",
        "Auto sigue el perfil (el core del TV usa Equilibrado con Calidad). Se aplica al reanudar; RGB32 entra en vigor en el próximo juego. X/Y/altura solo se usan en centrado Manual.");

    internal static string BootBrand => L(
        "Classic gaming · Native performance",
        "Classic gaming · Native performance",
        "Juegos clásicos · Rendimiento nativo");
    internal static string BootMark => HostEdition.ProductName;
    internal static string BootPreparing => L("A preparar", "Preparing", "Preparando");
    internal static string BootFirstRun =>
        L("Primeira vez pode demorar", "First launch may take a while", "La primera vez puede tardar");
    internal static string BootWait =>
        L("Por favor aguarde", "Please wait", "Por favor espere");

    internal static string LoadingPleaseWait => BootWait;
    internal static string LoadingDisc =>
        L("A ler disco", "Reading disc", "Leyendo disco");
    internal static string LoadingOpen => L("A abrir", "Opening", "Abriendo");
    internal static string LoadingSelected => L("Jogo selecionado", "Selected game", "Juego seleccionado");
    internal static string LoadingPrep => L("A preparar leitura", "Preparing load", "Preparando lectura");
    internal static string LoadingVideo =>
        L("A iniciar video", "Starting video", "Iniciando video");
    internal static string PadSymbols => "△   ○   ×   □";

    internal static string PauseMenuTitle => L("Menu", "Menu", "Menu");
    internal static string PauseMenuHint => L("Select + Start abre este menu.", "Select + Start opens this menu.",
        "Select + Start abre este menú.");

    internal static string PauseResume => L("Continuar", "Resume", "Continuar");
    internal static string PauseSaveSlot => L("Gravar em slot", "Save to slot", "Guardar en ranura");
    internal static string PauseSaveSlotNo => L("Gravar em slot (indisponivel)", "Save to slot (unavailable)",
        "Guardar en ranura (no disponible)");
    internal static string PauseLoadSlot => L("Carregar slot", "Load slot", "Cargar ranura");
    internal static string PauseLoadSlotEmpty => L("Carregar slot (nenhum)", "Load slot (empty)",
        "Cargar ranura (ninguna)");
    internal static string PauseDeleteSlot => L("Apagar slot", "Delete slot", "Borrar ranura");
    internal static string PauseDeleteSlotEmpty => L("Apagar slot (nenhum)", "Delete slot (empty)",
        "Borrar ranura (ninguna)");
    internal static string PauseFastForwardPrefix => L("Avanco rapido", "Fast forward", "Avance rapido");
    internal static string PauseVideoOpts => L("Opcoes de video", "Video options", "Opciones de video");
    internal static string PauseSaveVideoSettings =>
        L("Salvar alteracoes", "Save settings", "Guardar ajustes");
    internal static string PauseVideoInGameHint =>
        L(
            "Aplicado na hora. O limite reduz atualizações da imagem, sem mudar a velocidade do jogo.",
            "Applied live. The limit reduces image updates without changing game speed.",
            "Se aplica al instante. El límite reduce actualizaciones de imagen sin cambiar la velocidad del juego.");
    internal static string PauseLibrary => L("Biblioteca", "Library", "Biblioteca");
    internal static string PauseExit => L("Sair", "Quit", "Salir");
    internal static string SlotEmpty(int n) => L($"Slot {n} — vazio", $"Slot {n} — empty", $"Ranura {n} — vacia");
    internal static string SlotBusy(int n) => L($"Slot {n} — ocupado", $"Slot {n} — in use", $"Ranura {n} — en uso");
    internal static string SlotFilled(int n, string when, long kb) =>
        L($"Slot {n} — {when} ({kb} KiB)", $"Slot {n} — {when} ({kb} KiB)", $"Ranura {n} — {when} ({kb} KiB)");

    internal static string PaneVideo => L("Video", "Video", "Video");
    internal static string PaneVideoAdvanced => L("Video avançado", "Advanced video", "Video avanzado");
    internal static string PaneLibrary => L("Definicoes", "Settings", "Ajustes");
    internal static string PaneMenu => L("Menu", "Menu", "Menu");

    internal static string AboutBody() => L(
        HostEdition.ProductName + " — Samsung Tizen TV\n"
        + "Pacote: org.luziberto.pcsxtizen\n"
        + "Versao: 5.0.2\n\n"
        + "Core: PCSX ReARMed (Libretro)\n"
        + "ROMs: local/USB, rede ou ambos\n"
        + "Capas: locais e do servidor\n\n"
        + "Abas estilo consola:\n"
        + "  REDE — servidor de ROMs\n"
        + "  VIDEO — imagem e metricas\n"
        + "  MENU — capas, idioma, gravar",
        HostEdition.ProductName + " — Samsung Tizen TV\n"
        + "Package: org.luziberto.pcsxtizen\n"
        + "Version: 5.0.2\n\n"
        + "Core: PCSX ReARMed (Libretro)\n"
        + "ROMs: local/USB, network, or both\n"
        + "Covers: local and server-provided\n\n"
        + "Console-style tabs:\n"
        + "  NETWORK — ROM server\n"
        + "  VIDEO — display and metrics\n"
        + "  MENU — covers, language, save",
        HostEdition.ProductName + " — Samsung Tizen TV\n"
        + "Paquete: org.luziberto.pcsxtizen\n"
        + "Version: 5.0.2\n\n"
        + "Core: PCSX ReARMed (Libretro)\n"
        + "ROMs: local/USB, red o ambos\n"
        + "Caratulas: locales y del servidor\n\n"
        + "Pestanas estilo consola:\n"
        + "  RED — servidor de ROMs\n"
        + "  VIDEO — imagen y metricas\n"
        + "  MENU — caratulas, idioma, guardar");
}
