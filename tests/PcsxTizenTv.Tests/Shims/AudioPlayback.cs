namespace Tizen.Multimedia
{
    internal enum AudioStreamType { Media }
    internal enum AudioChannel { Stereo }
    internal enum AudioSampleType { S16Le }
    internal sealed class AudioStreamPolicy : IDisposable
    {
        public AudioStreamPolicy(AudioStreamType type) { }
        public void Dispose() { }
    }
    internal sealed class AudioPlayback : IDisposable
    {
        internal static readonly ManualResetEventSlim Writing = new(false);
        internal static readonly ManualResetEventSlim Release = new(false);
        public AudioPlayback(int rate, AudioChannel channel, AudioSampleType type) { }
        public void ApplyStreamPolicy(AudioStreamPolicy policy) { }
        public int GetBufferSize() => 8820;
        public void Prepare() { }
        public void Unprepare() { }
        public void Resume() { }
        public void Pause() { }
        public void Write(byte[] data)
        {
            Writing.Set();
            Release.Wait(TimeSpan.FromSeconds(5));
        }
        public void Dispose() { }
    }
}

namespace PcsxTizenTv
{
    internal static class PerfDiag
    {
        internal static void AudioEvent(string name, string message) { }
        internal static void AudioWrite(long start, int frames, bool ok) { }
        internal static void DeviceWrite(long start) { }
        internal static void CushionOverflow(int bytes) { }
        internal static void CushionDry(double duration, bool counted) { }
        internal static void CushionUnderrun() { }
        internal static void CushionFill(int bytes) { }
        internal static void CushionPartial() { }
    }
}
