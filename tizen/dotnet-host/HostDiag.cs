using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Tizen.Applications;

namespace PcsxTizenTv;

internal static class HostDiag
{
    private const string Tag = "PcsxTizen";
    private const int MaxUiLines = 12;
    private static readonly StringBuilder Ui = new();
    private static readonly HashSet<string> OnceKeys = new();
    private static int _uiLineCount;
    private static readonly object FileGate = new();

    internal static string RecentForUi()
    {
        lock (Ui)
            return Ui.Length == 0 ? "(sem log interno)" : Ui.ToString();
    }

    internal static void Note(string message)
    {
        Tizen.Log.Info(Tag, message);
        Append(message);
    }

    internal static void Fail(string stage, Exception ex)
    {
        var line = $"FAIL {stage}: {ex}";
        Tizen.Log.Error(Tag, line);
        Append(line);
    }

    internal static void FailOnce(string stage, Exception ex)
    {
        lock (OnceKeys)
        {
            if (!OnceKeys.Add("fail:" + stage))
                return;
        }

        Fail(stage, ex);
    }

    internal static void NoteOnce(string stage, string message)
    {
        lock (OnceKeys)
        {
            if (!OnceKeys.Add("note:" + stage))
                return;
        }

        Note(message);
    }

    internal static void ResetOnce(params string[] stages)
    {
        lock (OnceKeys)
        {
            foreach (var stage in stages)
            {
                OnceKeys.Remove("fail:" + stage);
                OnceKeys.Remove("note:" + stage);
            }
        }
    }

    private static void Append(string line)
    {
        var stamp = DateTime.UtcNow.ToString("HH:mm:ss");
        lock (Ui)
        {
            if (_uiLineCount >= MaxUiLines)
            {
                var idx = Ui.ToString().IndexOf('\n', StringComparison.Ordinal);
                if (idx >= 0)
                {
                    Ui.Remove(0, idx + 1);
                    _uiLineCount--;
                }
            }

            Ui.Append('[').Append(stamp).Append("] ").AppendLine(line);
            _uiLineCount++;
        }

        try
        {
            var dir = Application.Current?.DirectoryInfo?.Data;
            if (string.IsNullOrEmpty(dir))
                return;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "host.log");
            lock (FileGate)
            {
                if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024)
                    File.Move(path, path + ".1", true);
                File.AppendAllText(path, $"{DateTime.UtcNow:O} {line}\n");
            }
        }
        catch
        {
            // best-effort only
        }
    }
}