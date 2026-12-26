using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

internal sealed class VideoOption
{
    internal VideoOption(VideoOptionId id, VideoCategory category, VideoOptionPolicy policy,
        Func<string> name, Func<string> value, string description, string allowed,
        bool libraryOnly = false, Func<bool>? available = null)
    {
        Id = id; Category = category; Policy = policy; Name = name; Value = value;
        Description = description; Allowed = allowed; LibraryOnly = libraryOnly; Available = available;
    }

    internal VideoOptionId Id { get; }
    internal VideoCategory Category { get; }
    internal VideoOptionPolicy Policy { get; }
    internal Func<string> Name { get; }
    internal Func<string> Value { get; }
    internal string Description { get; }
    internal string Allowed { get; }
    internal bool LibraryOnly { get; }
    internal Func<bool>? Available { get; }
    internal string Label
    {
        get
        {
            var value = GameVideoProfileStore.DisplayValue(Id, Value());
            return string.IsNullOrEmpty(value) ? Name() : Name() + " — " + value;
        }
    }
}

internal static class VideoOptionCatalog
{
    private static string L(string pt, string en) => UiLocale.Pick(pt, en, pt);
    private static readonly VideoOption[] Options = Build();

    private static VideoOption[] Build()
    {
        var list = new List<VideoOption>();
        void Add(VideoOptionId id, VideoCategory cat, VideoOptionPolicy policy, Func<string> name,
            Func<string> value, string description, string allowed, bool library = false, Func<bool>? available = null)
            => list.Add(new VideoOption(id, cat, policy, name, value, description, allowed, library, available));
        void Geometry(VideoOptionId id, VideoGeometryOption setting, Func<string> name, string description)
            => Add(id, VideoCategory.Image, VideoOptionPolicy.Immediate, name,
                () => VideoGeometryStore.Value(setting) + "%", description, "Passos de 5%");
        void Core(VideoOptionId id, VideoOptionPolicy policy, Func<string> name, Func<string> value,
            string description, string allowed)
            => Add(id, VideoCategory.Graphics, policy, name, value, description, allowed, true);

        Add(VideoOptionId.Profile, VideoCategory.Graphics, VideoOptionPolicy.Reload,
            () => UiStrings.RowVideoProfile, () => RenderProfileStore.Label,
            "Os perfis redefinem filtros e opções do núcleo. Pixel Perfect usa 4:3 inteiro. TV 4K usa 2× e nitidez, conforme o modo do jogo.", "Original PS1, Desempenho, Equilibrado, HD 3D, Pixel Perfect, CRT Clássico, TV 4K, Personalizado", true);
        Add(VideoOptionId.Aspect, VideoCategory.Image, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoAspect, () => AspectModeStore.Label,
            "Proporção de exibição. O zoom proporcional corta as bordas para preencher a tela.", "4:3, 4:3 inteiro, 16:9 esticado, 16:9 zoom");
        Geometry(VideoOptionId.Zoom, VideoGeometryOption.Zoom, () => L("Zoom", "Zoom"), "80–95% deixa margens para TVs que cortam bordas. 100% mantém o quadro. Acima disso há recorte.");
        Geometry(VideoOptionId.Left, VideoGeometryOption.Left, () => L("Recorte esquerdo", "Left crop"), "Recorte independente do core.");
        Geometry(VideoOptionId.Right, VideoGeometryOption.Right, () => L("Recorte direito", "Right crop"), "Recorte independente do core.");
        Geometry(VideoOptionId.Top, VideoGeometryOption.Top, () => L("Recorte superior", "Top crop"), "Recorte independente do core.");
        Geometry(VideoOptionId.Bottom, VideoGeometryOption.Bottom, () => L("Recorte inferior", "Bottom crop"), "Recorte independente do core.");
        Geometry(VideoOptionId.X, VideoGeometryOption.X, () => L("Posição horizontal", "Horizontal position"), "Desloca a área visível.");
        Geometry(VideoOptionId.Y, VideoGeometryOption.Y, () => L("Posição vertical", "Vertical position"), "Desloca a área visível.");
        Add(VideoOptionId.ResetGeometry, VideoCategory.Image, VideoOptionPolicy.Immediate,
            () => L("Centralizar e restaurar", "Center and reset"), () => "", "Restaura zoom, posição e recorte.", "");
        Core(VideoOptionId.Resolution, VideoOptionPolicy.Reload, () => UiStrings.RowVideoEnhancedResolution,
            () => VideoCoreSettingsStore.EnhancedResolutionLabel(RenderProfileStore.Current), "2× melhora o 3D em modos compatíveis e exige mais da CPU. Use 1× se houver lentidão.", "Perfil, 1× nativa, 2× aprimorada");
        Add(VideoOptionId.TextureFixup, VideoCategory.Graphics, VideoOptionPolicy.Reload,
            () => UiStrings.RowVideoTextureFixup, () => VideoCoreSettingsStore.TextureFixupLabel,
            "Ajuste de textura para resolução aprimorada.", "Perfil, desligado, ligado", true,
            () => VideoCoreSettingsStore.EnhancedEnabled(RenderProfileStore.Current));
        Add(VideoOptionId.HiResDownscaling, VideoCategory.Graphics, VideoOptionPolicy.Reload, () => UiStrings.RowVideoHiResDownscaling,
            () => VideoCoreSettingsStore.HiResDownscalingLabel, "Só para 1×. A 2× fica desativada.", "Perfil, desligado, ligado", true,
            () => !VideoCoreSettingsStore.EnhancedEnabled(RenderProfileStore.Current));
        Core(VideoOptionId.Dithering, VideoOptionPolicy.Reload, () => UiStrings.RowVideoDithering,
            () => VideoCoreSettingsStore.DitheringLabel, "Simula o dithering do PS1.", "Perfil, desligado, ligado, forçar");
        Core(VideoOptionId.Interlace, VideoOptionPolicy.Reload, () => UiStrings.RowVideoInterlaced,
            () => VideoCoreSettingsStore.InterlacedVideoLabel, "Controla a saída entrelaçada do GPU NEON.", "Auto, desligado, ligado");
        Core(VideoOptionId.Overscan, VideoOptionPolicy.Reload, () => UiStrings.RowVideoOverscan,
            () => VideoCoreSettingsStore.HorizontalOverscanLabel, "Margens horizontais do core.", "Desligado, auto, hack");
        Core(VideoOptionId.Centering, VideoOptionPolicy.Reload, () => UiStrings.RowVideoCentering,
            () => VideoCoreSettingsStore.ScreenCenteringLabel, "Centralização pelo core.", "Auto, jogo, borderless, manual");
        Core(VideoOptionId.CenterX, VideoOptionPolicy.Reload, () => UiStrings.RowVideoCenteringX,
            () => VideoCoreSettingsStore.CenteringXLabel, "Usado na centralização manual.", "-16 a 16");
        Core(VideoOptionId.CenterY, VideoOptionPolicy.Reload, () => UiStrings.RowVideoCenteringY,
            () => VideoCoreSettingsStore.CenteringYLabel, "Usado na centralização manual.", "-16 a 16");
        Core(VideoOptionId.CenterHeight, VideoOptionPolicy.Reload, () => UiStrings.RowVideoCenteringHeight,
            () => VideoCoreSettingsStore.CenteringHeightLabel, "Altura na centralização manual.", "-64 a 0");
        Core(VideoOptionId.Threaded, VideoOptionPolicy.Reload, () => UiStrings.RowVideoThreadedRendering,
            () => VideoCoreSettingsStore.ThreadedRenderingLabel, "Aplicado ao carregar o jogo.", "Perfil, auto, desligado, ligado");
        Core(VideoOptionId.Rgb32, VideoOptionPolicy.Reload, () => UiStrings.RowVideoRgb32,
            () => VideoCoreSettingsStore.Rgb32OutputLabel, "RGB32 pode beneficiar conteúdo de cor verdadeira e usa mais memória.", "Desligado, ligado");
        Add(VideoOptionId.Sampling, VideoCategory.Effects, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoSampling, () => VideoUpscaleStore.Label, "Pixels preserva contornos. Bilinear suaviza. Bilinear nítido realça detalhes antes de ampliar e exige mais da CPU.", "Perfil, Pixels, Bilinear, Bilinear nítido");
        foreach (var item in PictureStore.Items)
        {
            Add(item.Id, VideoCategory.Effects, VideoOptionPolicy.Immediate, () => item.Name,
                () => PictureStore.Format(item.Id, PictureStore.Get(item.Id)), item.Info, "",
                available: () => item.Id != VideoOptionId.Beam || RenderProfileStore.PresentSettings.Scanlines);
        }
        Add(VideoOptionId.Recover, VideoCategory.Image, VideoOptionPolicy.Immediate,
            () => L("Recuperar vídeo", "Recover video"), () => "", "Recria a textura sem reiniciar a partida.", "");
        Add(VideoOptionId.Scanlines, VideoCategory.Effects, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoScanlines, () => RenderProfileStore.ScanlineLabel, "Ativa linhas de varredura.", "On, off");
        Add(VideoOptionId.Strength, VideoCategory.Effects, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoScanlineStrength, () => RenderProfileStore.ScanlineStrengthLabel,
            "Intensidade das linhas de varredura.", "10–100%", available: () => RenderProfileStore.PresentSettings.Scanlines);
        Add(VideoOptionId.Thickness, VideoCategory.Effects, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoScanlineThickness, () => RenderProfileStore.ScanlineThicknessLabel,
            "Espessura das linhas de varredura.", "1–4", available: () => RenderProfileStore.PresentSettings.Scanlines);
        Add(VideoOptionId.FpsLimit, VideoCategory.Performance, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoFpsLimit, () => VideoOutputFpsStore.Label, "Limita a apresentação sem alterar a velocidade do core.", "20–60 FPS");
        Add(VideoOptionId.FrameSkip, VideoCategory.Performance, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoFrameSkip, () => VideoCoreSettingsStore.FrameSkipLabel,
            "Automático: o núcleo deixa de desenhar até 2 quadros seguidos só quando o áudio está para faltar. Liga alguns segundos após o jogo exibir imagem e desliga sozinho se a imagem parar.",
            "Automático, desligado");
        Add(VideoOptionId.Hud, VideoCategory.Performance, VideoOptionPolicy.Immediate,
            () => UiStrings.RowVideoHud, () => LibraryUiStore.HudLabel, "Exibe diagnóstico de desempenho.", "On, off");
        Add(VideoOptionId.Reset, VideoCategory.Graphics, VideoOptionPolicy.Reload,
            () => L("Restaurar vídeo", "Reset video"), () => "", "Restaura somente as preferências gráficas.", "", true);
        Add(VideoOptionId.Preview, VideoCategory.Image, VideoOptionPolicy.Immediate,
            () => L("Visualizar sem painel", "Preview without panel"), () => "", "Oculta o painel com o jogo pausado.", "");
        // Reuse the game-specific selector. Global defaults live on the Menu tab.
        foreach (var index in new[] { 0, 1 })
            Add(index == 0 ? VideoOptionId.PadOne : VideoOptionId.PadTwo, VideoCategory.Performance,
                VideoOptionPolicy.Reload, () => ControllerModes.Name(index), () => ControllerModes.GlobalLabel(index),
                ControllerModes.Hint, "Digital, DualShock, Analog Joystick", true, () => false);
        return list.ToArray();
    }

    internal static VideoOption Get(VideoOptionId id)
    {
        foreach (var option in Options)
            if (option.Id == id) return option;
        throw new ArgumentOutOfRangeException(nameof(id));
    }

    internal static List<VideoOption> List(VideoCategory? category, bool inGame)
    {
        var result = new List<VideoOption>();
        foreach (var o in Options)
        {
            if (inGame && (o.LibraryOnly || o.Policy != VideoOptionPolicy.Immediate)) continue;
            if (!inGame && o.Id is (VideoOptionId.Preview or VideoOptionId.Recover)) continue;
            if (category.HasValue && o.Category != category.Value) continue;
            if (o.Available != null && !o.Available()) continue;
            result.Add(o);
        }
        return result;
    }

    internal static void Cycle(VideoOptionId id)
    {
        if (GameVideoProfileStore.CycleActive(id)) return;
        switch (id)
        {
            default: PictureStore.Cycle(id); break;
            case VideoOptionId.Profile: RenderProfileStore.CycleNext(); break;
            case VideoOptionId.Reset: RenderProfileStore.ResetTo(RenderProfile.Balanced, resetOutputLimit: true); break;
            case VideoOptionId.Aspect: AspectModeStore.Cycle(); break;
            case VideoOptionId.Zoom: VideoGeometryStore.Cycle(VideoGeometryOption.Zoom); break;
            case VideoOptionId.Left: VideoGeometryStore.Cycle(VideoGeometryOption.Left); break;
            case VideoOptionId.Right: VideoGeometryStore.Cycle(VideoGeometryOption.Right); break;
            case VideoOptionId.Top: VideoGeometryStore.Cycle(VideoGeometryOption.Top); break;
            case VideoOptionId.Bottom: VideoGeometryStore.Cycle(VideoGeometryOption.Bottom); break;
            case VideoOptionId.X: VideoGeometryStore.Cycle(VideoGeometryOption.X); break;
            case VideoOptionId.Y: VideoGeometryStore.Cycle(VideoGeometryOption.Y); break;
            case VideoOptionId.ResetGeometry: VideoGeometryStore.Cycle(VideoGeometryOption.Reset); break;
            case VideoOptionId.Sampling: VideoUpscaleStore.Cycle(); break;
            case VideoOptionId.Scanlines: RenderProfileStore.CycleScanlines(); break;
            case VideoOptionId.Strength: RenderProfileStore.CycleScanlineStrength(); break;
            case VideoOptionId.Thickness: RenderProfileStore.CycleScanlineThickness(); break;
            case VideoOptionId.FpsLimit: VideoOutputFpsStore.Cycle(); break;
            case VideoOptionId.Hud: LibraryUiStore.CycleHudMetrics(); break;
            case VideoOptionId.Resolution: VideoCoreSettingsStore.Cycle(VideoCoreSetting.EnhancedResolution); break;
            case VideoOptionId.TextureFixup: VideoCoreSettingsStore.Cycle(VideoCoreSetting.TextureFixup); break;
            case VideoOptionId.HiResDownscaling: VideoCoreSettingsStore.Cycle(VideoCoreSetting.HiResDownscaling); break;
            case VideoOptionId.Dithering: VideoCoreSettingsStore.Cycle(VideoCoreSetting.Dithering); break;
            case VideoOptionId.Interlace: VideoCoreSettingsStore.Cycle(VideoCoreSetting.InterlacedVideo); break;
            case VideoOptionId.Overscan: VideoCoreSettingsStore.Cycle(VideoCoreSetting.HorizontalOverscan); break;
            case VideoOptionId.Centering: VideoCoreSettingsStore.Cycle(VideoCoreSetting.ScreenCentering); break;
            case VideoOptionId.CenterX: VideoCoreSettingsStore.Cycle(VideoCoreSetting.CenteringX); break;
            case VideoOptionId.CenterY: VideoCoreSettingsStore.Cycle(VideoCoreSetting.CenteringY); break;
            case VideoOptionId.CenterHeight: VideoCoreSettingsStore.Cycle(VideoCoreSetting.CenteringHeight); break;
            case VideoOptionId.Threaded: VideoCoreSettingsStore.Cycle(VideoCoreSetting.ThreadedRendering); break;
            case VideoOptionId.Rgb32: VideoCoreSettingsStore.Cycle(VideoCoreSetting.Rgb32Output); break;
            case VideoOptionId.FrameSkip: VideoCoreSettingsStore.CycleFrameSkip(); break;
        }
    }
}
