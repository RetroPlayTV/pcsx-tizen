using System;
using System.IO;

namespace PcsxTizenTv;

// All integer fields are deltas from the neutral picture, except the 2x scaling mode.
internal record struct PictureEffects(int Sharp, int Gamma, int Contrast, int Brightness,
    int Saturation, int Dither, int Scale, int Beam, int Gpu, bool Compare);

internal static class PictureStore
{
    private static string? _file;
    internal static PictureEffects Current { get; private set; }
    internal static PictureEffects Default(RenderProfile p) => p switch
    {
        RenderProfile.Tv4K => new PictureEffects { Sharp = 40 },
        RenderProfile.Retro => new PictureEffects { Beam = 1 },
        _ => default
    };

    internal static readonly (VideoOptionId Id, string Name, string Info, int Min, int Max, int Step)[] Items =
    {
        (VideoOptionId.Compare, "Comparar filtros", "Esquerda original, direita filtrada. Só nesta sessão. Não muda a resolução do núcleo.", 0, 1, 1),
        (VideoOptionId.Sharp, "Nitidez adaptativa", "Realça detalhes com limite de contraste local.", 0, 100, 10),
        (VideoOptionId.Scale, "Scale2x / Bilinear", "Scale2x preserva diagonais 2D. Bilinear mistura pixels a 2×. Apenas até 512 × 288 para limitar o custo.", 0, 5, 1),
        (VideoOptionId.Dedither, "Reduzir dithering", "Suaviza padrões alternados de baixo contraste.", 0, 100, 25),
        (VideoOptionId.Gamma, "Gama", "Ajusta os tons médios.", -30, 40, 5),
        (VideoOptionId.Contrast, "Contraste", "Altera a distância entre tons claros e escuros.", -50, 50, 5),
        (VideoOptionId.Brightness, "Brilho", "Desloca a luminosidade.", -30, 30, 5),
        (VideoOptionId.Saturation, "Saturação", "Controla a intensidade das cores.", -100, 50, 10),
        (VideoOptionId.Beam, "Scanlines por luminância", "Preserva os destaques claros com as scanlines ligadas.", 0, 1, 1),
        (VideoOptionId.Gpu, "GPU experimental", "Teste NUI. Se a imagem falhar, use Recuperar vídeo na pausa. Desliga ao fechar o app.", 0, 4, 1)
    };

    internal static int Get(VideoOptionId id) => id switch
    {
        VideoOptionId.Sharp => Current.Sharp, VideoOptionId.Gamma => Current.Gamma,
        VideoOptionId.Contrast => Current.Contrast, VideoOptionId.Brightness => Current.Brightness,
        VideoOptionId.Saturation => Current.Saturation, VideoOptionId.Dedither => Current.Dither,
        VideoOptionId.Beam => Current.Beam, VideoOptionId.Scale => Current.Scale,
        VideoOptionId.Gpu => Current.Gpu, VideoOptionId.Compare => Current.Compare ? 1 : 0,
        _ => 0
    };
    internal static string Format(VideoOptionId id, int n) => id switch
    {
        VideoOptionId.Scale => n == 0 ? "Desligada" : n == 1 ? "Scale2x" : $"Bilinear {(n - 1) * 25}%",
        VideoOptionId.Gamma => (1 + n / 100.0).ToString("0.00"),
        VideoOptionId.Compare => n == 0 ? "Depois" : "Antes | Depois",
        VideoOptionId.Beam => n == 0 ? "Não" : "Sim",
        VideoOptionId.Gpu => n switch { 1 => "FXAA leve", 2 => "CAS leve", 3 => "CRT leve", 4 => "Lanczos 2", _ => "Desligada" },
        VideoOptionId.Contrast or VideoOptionId.Saturation => (100 + n) + "%",
        _ => n + "%"
    };
    internal static int[] Choices(VideoOptionId id)
    {
        foreach (var item in Items)
        {
            if (item.Id != id) continue;
            var a = new int[(item.Max - item.Min) / item.Step + 1];
            for (int i = 0; i < a.Length; i++) a[i] = item.Min + i * item.Step;
            return a;
        }
        return Array.Empty<int>();
    }
    internal static void Cycle(VideoOptionId id)
    {
        var a = Choices(id);
        if (a.Length > 0) Set(id, a[(Array.IndexOf(a, Get(id)) + 1) % a.Length]);
    }
    internal static void Set(VideoOptionId id, int n, bool save = true)
    {
        if (Array.IndexOf(Choices(id), n) < 0) return;
        Current = id switch
        {
            VideoOptionId.Sharp => Current with { Sharp = n },
            VideoOptionId.Gamma => Current with { Gamma = n },
            VideoOptionId.Brightness => Current with { Brightness = n },
            VideoOptionId.Saturation => Current with { Saturation = n },
            VideoOptionId.Contrast => Current with { Contrast = n },
            VideoOptionId.Dedither => Current with { Dither = n },
            VideoOptionId.Beam => Current with { Beam = n },
            VideoOptionId.Scale => Current with { Scale = n },
            VideoOptionId.Compare => Current with { Compare = n != 0 },
            VideoOptionId.Gpu => Current with { Gpu = n },
            _ => Current
        };
        if (save) Save();
    }
    private static bool Persistent(VideoOptionId id) => id is not (VideoOptionId.Compare or VideoOptionId.Gpu);
    private static void Save()
    {
        if (_file == null) return;
        try
        {
            var data = "";
            foreach (var item in Items)
                if (Persistent(item.Id)) data += item.Id + "=" + Get(item.Id) + "\n";
            SettingsFile.Write(_file, data);
        }
        catch (Exception ex) { HostDiag.Fail("picture-save", ex); }
    }
    internal static void Reset(RenderProfile profile)
    {
        Current = Default(profile);
        Save();
    }
    internal static void Load(string? dir, RenderProfile profile)
    {
        Current = Default(profile);
        _file = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "picture-v5.txt");
        if (_file == null || !File.Exists(_file)) return;
        try
        {
            foreach (var line in File.ReadLines(_file))
            {
                var p = line.Split('=');
                if (p.Length == 2 && Enum.TryParse<VideoOptionId>(p[0], out var id) &&
                    Persistent(id) && int.TryParse(p[1], out int n)) Set(id, n, false);
            }
        }
        catch (Exception ex) { HostDiag.Fail("picture-load", ex); }
    }
}
