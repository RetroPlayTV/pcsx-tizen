using System;
using System.Collections.Generic;

namespace PcsxTizenTv;

/// <summary>Parse minimal de .cue — primeiro .bin de dados (não AUDIO).</summary>
internal static class RomCueSheet
{
    internal static string? FirstDataBinFile(string cueText)
    {
        string? currentFile = null;
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                currentFile = ReadQuoted(t);
                continue;
            }

            if (string.IsNullOrEmpty(currentFile))
                continue;
            if (!t.StartsWith("TRACK ", StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsAudioTrack(t))
                continue;
            if (IsDataTrack(t))
                return currentFile;
        }

        return FirstFileName(cueText);
    }

    internal static IEnumerable<string> AllFileNames(string cueText)
    {
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (!t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                continue;
            var name = ReadQuoted(t);
            if (!string.IsNullOrEmpty(name))
                yield return name;
        }
    }

    /// <summary>Faixas necessárias para jogar (ignora FILE só com TRACK AUDIO).</summary>
    internal static IEnumerable<string> DataBinFileNames(string cueText)
    {
        var data = new List<string>();
        string? file = null;
        var audioOnly = true;
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                if (file != null && !audioOnly)
                    data.Add(file);
                file = ReadQuoted(t);
                audioOnly = true;
                continue;
            }

            if (file != null && t.StartsWith("TRACK ", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsAudioTrack(t))
                    audioOnly = false;
            }
        }

        if (file != null && !audioOnly)
            data.Add(file);

        if (data.Count > 0)
        {
            foreach (var n in data)
                yield return n;
            yield break;
        }

        var fallback = FirstDataBinFile(cueText) ?? FirstFileName(cueText);
        if (!string.IsNullOrEmpty(fallback))
            yield return fallback!;
    }

    /// <summary>CUE sem blocos FILE/TRACK que são só AUDIO (evita procurar .wav na rede).</summary>
    internal static string OmitAudioOnlyFiles(string cueText)
    {
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (!t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                continue;
            var name = ReadQuoted(t);
            if (string.IsNullOrEmpty(name))
                continue;
            var block = ExtractFileBlock(cueText, name);
            if (block != null && IsAudioOnlyBlock(block))
                skip.Add(name);
        }

        if (skip.Count == 0)
            return cueText;

        var outLines = new List<string>();
        string? curFile = null;
        var omit = false;
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                curFile = ReadQuoted(t);
                omit = curFile != null && skip.Contains(curFile);
                if (!omit)
                    outLines.Add(raw);
                continue;
            }

            if (!omit)
                outLines.Add(raw);
        }

        return string.Join('\n', outLines);
    }

    private static string? ExtractFileBlock(string cueText, string fileName)
    {
        var lines = cueText.Split('\n');
        var start = -1;
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].Trim();
            if (!t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.Equals(ReadQuoted(t), fileName, StringComparison.OrdinalIgnoreCase))
            {
                start = i;
                break;
            }
        }

        if (start < 0)
            return null;

        var end = lines.Length;
        for (var i = start + 1; i < lines.Length; i++)
        {
            if (lines[i].Trim().StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
            {
                end = i;
                break;
            }
        }

        return string.Join('\n', lines, start, end - start);
    }

    private static bool IsAudioOnlyBlock(string block)
    {
        var hasTrack = false;
        foreach (var raw in block.Split('\n'))
        {
            var t = raw.Trim();
            if (!t.StartsWith("TRACK ", StringComparison.OrdinalIgnoreCase))
                continue;
            hasTrack = true;
            if (!IsAudioTrack(t))
                return false;
        }

        return hasTrack;
    }

    private static string? FirstFileName(string cueText)
    {
        foreach (var raw in cueText.Split('\n'))
        {
            var t = raw.Trim();
            if (!t.StartsWith("FILE ", StringComparison.OrdinalIgnoreCase))
                continue;
            return ReadQuoted(t);
        }

        return null;
    }

    private static string? ReadQuoted(string fileLine)
    {
        var q1 = fileLine.IndexOf('"');
        var q2 = fileLine.LastIndexOf('"');
        if (q1 < 0 || q2 <= q1)
            return null;
        return fileLine.Substring(q1 + 1, q2 - q1 - 1);
    }

    private static bool IsAudioTrack(string trackLine) =>
        trackLine.IndexOf(" AUDIO", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool IsDataTrack(string trackLine) =>
        trackLine.IndexOf("MODE1", StringComparison.OrdinalIgnoreCase) >= 0
        || trackLine.IndexOf("MODE2", StringComparison.OrdinalIgnoreCase) >= 0
        || trackLine.IndexOf("CDG", StringComparison.OrdinalIgnoreCase) >= 0
        || trackLine.IndexOf(" CDROM", StringComparison.OrdinalIgnoreCase) >= 0;
}