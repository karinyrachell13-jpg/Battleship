using AudioToolbox;
using AVFoundation;
using Battleship.App;

namespace Battleship.IOS;

/// <summary>Audio output: the game's mixer pushes interleaved stereo into a ring buffer that an AVAudioSourceNode drains on the audio thread.</summary>
sealed unsafe class IosAudioOut : IAudioOut
{
    const int Frames = 44100 * 2;            // 2 s ring
    readonly float[] ring = new float[Frames * 2];
    long w, r;                               // frames written / read
    readonly AVAudioEngine engine = new();
    readonly AVAudioSourceNode node;

    public string Name => "AVAudioEngine";
    public int QueuedBytes => (int)(Volatile.Read(ref w) - Volatile.Read(ref r)) * 8;

    public IosAudioOut()
    {
        var session = AVAudioSession.SharedInstance();
        session.SetCategory(AVAudioSession.CategoryPlayback, out _); session.SetActive(true, out _);
        var fmt = new AVAudioFormat(AVAudioCommonFormat.PCMFloat32, 44100, 2, false);
        node = new AVAudioSourceNode(fmt, Render);
        engine.AttachNode(node); engine.Connect(node, engine.MainMixerNode, fmt);
        engine.StartAndReturnError(out var err);
        if (err != null) throw new InvalidOperationException(err.LocalizedDescription);
    }

    int Render(ref bool isSilence, ref AudioTimeStamp timestamp, uint frameCount, ref AudioBuffers outputData)
    {
        float* l = (float*)outputData[0].Data, rr = outputData.Count > 1 ? (float*)outputData[1].Data : null;
        long rd = Volatile.Read(ref r), wr = Volatile.Read(ref w);
        for (int i = 0; i < frameCount; i++)
        {
            float a = 0, b = 0;
            if (rd < wr) { int k = (int)(rd % Frames) * 2; a = ring[k]; b = ring[k + 1]; rd++; }
            l[i] = a; if (rr != null) rr[i] = b;
        }
        Volatile.Write(ref r, rd); isSilence = false; return 0;
    }

    public void Put(float[] d)
    {
        long wr = Volatile.Read(ref w), rd = Volatile.Read(ref r); int n = d.Length / 2;
        if (wr - rd + n > Frames) return;                 // full: drop
        for (int i = 0; i < n; i++) { int k = (int)((wr + i) % Frames) * 2; ring[k] = d[i * 2]; ring[k + 1] = d[i * 2 + 1]; }
        Volatile.Write(ref w, wr + n);
    }

    public void Dispose() { engine.Stop(); }
}
