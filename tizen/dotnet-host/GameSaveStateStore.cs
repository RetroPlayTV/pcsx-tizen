using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PcsxTizenTv;

/// <summary>Quatro slots de save state por ROM (ficheiros em Data/savestates).</summary>
internal static class GameSaveStateStore
{
    internal const int SlotCount = 4;

    private static string? _dataDir;

    internal static void Init(string? dataDir)
    {
        _dataDir = dataDir;
        if (string.IsNullOrEmpty(dataDir))
            return;
        try
        {
            Directory.CreateDirectory(Path.Combine(dataDir, "savestates"));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("savestates-dir", ex);
        }
    }

    internal static bool AnyHasSave(string? gamePath)
    {
        if (string.IsNullOrEmpty(gamePath))
            return false;
        MigrateLegacyIfNeeded(gamePath);
        for (var i = 0; i < SlotCount; i++)
        {
            if (SlotExists(gamePath, i))
                return true;
        }

        return false;
    }

    internal static bool SlotExists(string? gamePath, int slot) =>
        !string.IsNullOrEmpty(gamePath) && File.Exists(StateFilePath(gamePath, slot));

    internal static string StateFilePath(string? gamePath, int slot)
    {
        if (string.IsNullOrEmpty(_dataDir) || string.IsNullOrEmpty(gamePath) || slot is < 0 or >= SlotCount)
            return "";
        return Path.Combine(_dataDir, "savestates", $"{Key(gamePath)}.s{slot}.state");
    }

    internal static string RowLabel(string? gamePath, int slot)
    {
        var n = slot + 1;
        if (!SlotExists(gamePath, slot))
            return UiStrings.SlotEmpty(n);
        try
        {
            var path = StateFilePath(gamePath, slot);
            var when = File.GetLastWriteTime(path).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
            var kb = new FileInfo(path).Length / 1024;
            return UiStrings.SlotFilled(n, when, kb);
        }
        catch
        {
            return UiStrings.SlotBusy(n);
        }
    }

    internal static void RecordLastSlot(string? gamePath, int slot)
    {
        if (string.IsNullOrEmpty(_dataDir) || string.IsNullOrEmpty(gamePath) || slot is < 0 or >= SlotCount)
            return;
        try
        {
            File.WriteAllText(LastSlotPath(gamePath), slot.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            HostDiag.Fail("savestate-last", ex);
        }
    }

    internal static int GetResumeSlot(string? gamePath)
    {
        if (string.IsNullOrEmpty(gamePath))
            return -1;
        MigrateLegacyIfNeeded(gamePath);

        if (!string.IsNullOrEmpty(_dataDir))
        {
            var lastPath = LastSlotPath(gamePath);
            if (File.Exists(lastPath))
            {
                var t = File.ReadAllText(lastPath).Trim();
                if (int.TryParse(t, out var last) && last is >= 0 and < SlotCount && SlotExists(gamePath, last))
                    return last;
            }
        }

        var best = -1;
        var bestTime = DateTime.MinValue;
        for (var i = 0; i < SlotCount; i++)
        {
            var path = StateFilePath(gamePath, i);
            if (!File.Exists(path))
                continue;
            var w = File.GetLastWriteTimeUtc(path);
            if (w > bestTime)
            {
                bestTime = w;
                best = i;
            }
        }

        return best;
    }

    internal static string ResumeHeadline(string? gamePath)
    {
        var slot = GetResumeSlot(gamePath);
        return slot < 0 ? "Save encontrado" : $"Continuar slot {slot + 1}?";
    }

    internal static bool TryDeleteSlot(string? gamePath, int slot)
    {
        var path = StateFilePath(gamePath, slot);
        if (path.Length == 0 || !File.Exists(path))
            return true;
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex)
        {
            HostDiag.Fail("savestate-delete", ex);
            return false;
        }
    }

    private static void MigrateLegacyIfNeeded(string gamePath)
    {
        if (string.IsNullOrEmpty(_dataDir))
            return;
        var legacy = Path.Combine(_dataDir, "savestates", Key(gamePath) + ".state");
        if (!File.Exists(legacy))
            return;
        if (SlotExists(gamePath, 0))
        {
            try
            {
                File.Delete(legacy);
            }
            catch { /* best-effort */ }

            return;
        }

        try
        {
            File.Move(legacy, StateFilePath(gamePath, 0));
            RecordLastSlot(gamePath, 0);
            HostDiag.Note("savestate legado -> slot 1");
        }
        catch (Exception ex)
        {
            HostDiag.Fail("savestate-migrate", ex);
        }
    }

    private static string LastSlotPath(string gamePath) =>
        Path.Combine(_dataDir!, "savestates", Key(gamePath) + ".last");

    private static string Key(string gamePath)
    {
        var norm = gamePath.Replace('\\', '/').Trim();
        byte[] hash;
        using (var sha = SHA256.Create())
            hash = sha.ComputeHash(Encoding.UTF8.GetBytes(norm));
        var hex = BitConverter.ToString(hash).Replace("-", "", StringComparison.Ordinal);
        return hex.ToLowerInvariant();
    }
}