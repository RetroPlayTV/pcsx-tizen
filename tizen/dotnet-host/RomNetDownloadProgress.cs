namespace PcsxTizenTv;

/// <summary>Progresso do download de ROM (thread de transferência → UI).</summary>
internal static class RomNetDownloadProgress
{
    internal static volatile string Label = "";
    internal static long Bytes;
    internal static long? TotalBytes;

    internal static void Reset()
    {
        Label = "";
        Bytes = 0;
        TotalBytes = null;
    }

    internal static void BeginFile(string label, long? total)
    {
        Label = label;
        Bytes = 0;
        TotalBytes = total;
    }

    internal static void AddBytes(long n) => Bytes += n;
}