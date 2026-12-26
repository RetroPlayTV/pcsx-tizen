using System;
using System.Text;

namespace PcsxTizenTv;

internal static class PsxCatalogText
{
    internal static string FormatFacts(PsxCatalogMeta meta)
    {
        if (meta.IsEmpty)
            return "";
        var sb = new StringBuilder();
        AppendLine(sb, meta.Serial, " • ", meta.Region);
        AppendLine(sb, JoinPair(UiStrings.MetaGenre, meta.Genre));
        AppendLine(sb, JoinPair(UiStrings.MetaDeveloper, meta.Developer));
        AppendLine(sb, JoinPair(UiStrings.MetaPublisher, meta.Publisher));
        AppendLine(sb, JoinPair(UiStrings.MetaReleased, meta.ReleaseDate));
        var hw = JoinBits(meta.Players, meta.MemoryBlocks, meta.TrackCount, meta.ImageSize);
        if (!string.IsNullOrEmpty(hw))
            sb.AppendLine(hw);
        if (meta.Screenshots.Count > 0)
            sb.Append(UiStrings.MetaScreenshots(meta.Screenshots.Count));
        return sb.ToString().TrimEnd();
    }

    internal static string FormatBlurb(PsxCatalogMeta meta)
    {
        if (!string.IsNullOrWhiteSpace(meta.Description))
            return meta.Description!;
        if (!string.IsNullOrWhiteSpace(meta.Features))
            return meta.Features!;
        return "";
    }

    private static void AppendLine(StringBuilder sb, string? a, string sep, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b))
            return;
        if (sb.Length > 0)
            sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b))
            sb.Append(a).Append(sep).Append(b);
        else
            sb.Append(a ?? b);
    }

    private static void AppendLine(StringBuilder sb, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;
        if (sb.Length > 0)
            sb.AppendLine();
        sb.Append(line);
    }

    private static string? JoinPair(string label, string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : label + ": " + value.Trim();

    private static string JoinBits(params string?[] parts)
    {
        var sb = new StringBuilder();
        foreach (var p in parts)
        {
            if (string.IsNullOrWhiteSpace(p))
                continue;
            if (sb.Length > 0)
                sb.Append("   •   ");
            sb.Append(p.Trim());
        }
        return sb.ToString();
    }
}