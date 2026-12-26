namespace PcsxTizenTv;

/// <summary>Ring-buffer occupancy thresholds shared by PCM output and libretro auto-frameskip.</summary>
internal static class AudioBufferPolicy
{
    internal const int DefaultLatencyMs = 80;
    internal const int MaxLatencyMs = 160;

    /// <summary>~5 s a 60 fps. O arranque esvazia o buffer e, se o skip entrar aí, a imagem inicial nunca é desenhada.</summary>
    internal const int FrameskipGraceFrames = 300;

    /// <summary>Ocupação ≤ este valor pede frameskip ao core (modo auto) e catch-up no loop.</summary>
    private const int LowReservePercent = 20;

    internal static int NormalizeSampleRate(int rate) =>
        rate is > 0 and < 96000 ? rate : 44100;

    internal static int StereoBytesForMs(int sampleRate, double ms) =>
        (int)(sampleRate * (ms / 1000.0) * 4.0);

    /// <summary>2× a latência alvo — 50% de ocupação ≈ buffer nominal cheio.</summary>
    internal static int RingCapacityBytes(int sampleRate, int latencyMs) =>
        StereoBytesForMs(sampleRate, latencyMs * 2.0);

    internal static int RingOccupancyPercent(int filled, int capacity) =>
        capacity <= 0 ? 0 : (int)(100L * filled / capacity);

    internal static bool ShouldSignalUnderrun(
        int filled,
        int capacity,
        int sampleRate,
        int latencyMs,
        double contentFps)
    {
        _ = sampleRate;
        _ = latencyMs;
        _ = contentFps;
        if (capacity <= 0)
            return false;

        // Só com a reserva realmente baixa. Sinalizar cedo (frame lento ou ~30%)
        // faz o core pular o desenho dos primeiros frames e a tela fica preta.
        return RingOccupancyPercent(filled, capacity) <= LowReservePercent;
    }

    internal static bool WantsCatchUp(int filled, int capacity)
    {
        if (capacity <= 0)
            return true;
        return RingOccupancyPercent(filled, capacity) <= LowReservePercent;
    }
}