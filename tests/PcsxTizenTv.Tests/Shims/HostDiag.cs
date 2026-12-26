using System;

namespace PcsxTizenTv;

/// <summary>Stub for host tests (no Tizen.Applications / dlog).</summary>
internal static class HostDiag
{
    internal static string RecentForUi() => "(test)";

    internal static void Note(string message)
    {
    }

    internal static void Fail(string stage, Exception ex)
    {
    }

    internal static void FailOnce(string stage, Exception ex) => Fail(stage, ex);

    internal static void NoteOnce(string stage, string message)
    {
    }
}
