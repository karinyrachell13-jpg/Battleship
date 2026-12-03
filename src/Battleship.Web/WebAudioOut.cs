using Battleship.App;

namespace Battleship.Web;

sealed class WebAudioOut : IAudioOut
{
    public string Name => "WebAudio";
    public int QueuedBytes => Gpu.AudioQueued();
    public WebAudioOut() { Gpu.AudioOpen(); }
    public void Put(float[] d) => Gpu.AudioPut(System.Runtime.InteropServices.MemoryMarshal.AsBytes(d.AsSpan()));
    public void Dispose() { }
}
