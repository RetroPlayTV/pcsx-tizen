namespace PcsxTizenTv;

/// <summary>Tracks which session, frame and settings were successfully bound.</summary>
internal sealed class VideoPresentationState
{
    internal long Session { get; private set; } = -1;
    private long _version = -1;
    private long _settingsRevision;
    private long _presentedRevision = -1;

    internal void BeginSession(long session)
    {
        Session = session;
        InvalidateFrame();
    }

    internal void InvalidateFrame() { _version = -1; _presentedRevision = -1; }
    internal void InvalidateSettings() => _settingsRevision++;
    internal bool IsCurrent(long version) => _version == version && _presentedRevision == _settingsRevision;

    // Call only after upload and resource binding both succeed.
    internal bool Commit(long version, long session)
    {
        if (session != Session) return false;
        _version = version;
        _presentedRevision = _settingsRevision;
        return true;
    }
}
