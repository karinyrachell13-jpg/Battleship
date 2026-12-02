using System.Runtime.InteropServices;
using SDL3;

namespace Battleship.App;

/// <summary>Procedurally synthesised sound effects mixed on the main thread into an SDL3 audio stream (stereo float, 44.1 kHz).</summary>
public sealed class Audio : IDisposable
{
    const int Rate = 44100;
    sealed class Clip { public float[] S = []; public bool Loop; }
    sealed class Voice { public Clip C = null!; public double Pos; public float Gain, Pan, Pitch = 1f; public bool Done; }

    readonly Dictionary<string, Clip> clips = new();
    readonly List<Voice> voices = new();
    readonly Dictionary<string, Voice> loops = new();
    IntPtr stream; bool ok; int debugT;
    public float Master = 0.8f;
    readonly float[] mix = new float[1024];

    public Audio()
    {
        Synthesize();
        try
        {
            if (!SDL.InitSubSystem(SDL.InitFlags.Audio)) { Console.WriteLine("audio: init failed " + SDL.GetError()); return; }
            var spec = new SDL.AudioSpec { Format = SDL.AudioFormat.AudioF32LE, Channels = 2, Freq = Rate };
            stream = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in spec, null, IntPtr.Zero);
            if (stream == IntPtr.Zero) { Console.WriteLine("audio: open failed " + SDL.GetError()); return; }
            SDL.ResumeAudioStreamDevice(stream); ok = true; if (Environment.GetEnvironmentVariable("BATTLESHIP_AUDIO_DEBUG") != null) Console.WriteLine($"audio: stream open, device {SDL.GetAudioDeviceName(SDL.GetAudioStreamDevice(stream))}");
        }
        catch (Exception ex) { Console.WriteLine("audio disabled: " + ex.Message); }
    }

    // ── playback ──
    public void Play(string name, float gain = 1f, float pan = 0f, float pitch = 1f)
    {
        if (!ok || !clips.TryGetValue(name, out var c) || voices.Count > 40) return;
        voices.Add(new Voice { C = c, Gain = gain, Pan = Math.Clamp(pan, -1f, 1f), Pitch = pitch });
    }

    /// <summary>Starts (or retunes) a named looping bed; gain 0 silences it.</summary>
    public void Loop(string name, float gain, float pitch = 1f)
    {
        if (!ok || !clips.TryGetValue(name, out var c)) return;
        if (!loops.TryGetValue(name, out var v)) { v = new Voice { C = c }; loops[name] = v; voices.Add(v); }
        v.Gain = gain; v.Pitch = pitch;
    }

    public void Update()
    {
        if (!ok) return;
        int target = Rate * 2 * sizeof(float) / 8;   // ~125 ms queued
        int guard = 0;
        while (SDL.GetAudioStreamQueued(stream) < target && guard++ < 8)
        {
            Array.Clear(mix);
            int frames = mix.Length / 2;
            foreach (var v in voices)
            {
                if (v.Done) continue;
                float gl = v.Gain * Master * (v.Pan <= 0 ? 1f : 1f - v.Pan * 0.8f), gr = v.Gain * Master * (v.Pan >= 0 ? 1f : 1f + v.Pan * 0.8f);
                if (gl + gr < 0.0005f && !v.C.Loop) { v.Pos += frames * v.Pitch; if (v.Pos >= v.C.S.Length) v.Done = true; continue; }
                var s = v.C.S; int n = s.Length;
                for (int i = 0; i < frames; i++)
                {
                    int ip = (int)v.Pos;
                    if (ip >= n) { if (v.C.Loop) { v.Pos -= n; ip = (int)v.Pos; } else { v.Done = true; break; } }
                    float f = (float)(v.Pos - ip); int ip2 = ip + 1 >= n ? (v.C.Loop ? 0 : ip) : ip + 1;
                    float x = s[ip] + (s[ip2] - s[ip]) * f;
                    mix[i * 2] += x * gl; mix[i * 2 + 1] += x * gr;
                    v.Pos += v.Pitch;
                }
            }
            for (int i = 0; i < mix.Length; i++) { float x = mix[i]; mix[i] = x / (1f + MathF.Abs(x)) * 1.6f; }   // soft limiter
            var h = GCHandle.Alloc(mix, GCHandleType.Pinned);
            try { SDL.PutAudioStreamData(stream, h.AddrOfPinnedObject(), mix.Length * sizeof(float)); } finally { h.Free(); }
        }
        if (debugT++ % 120 == 0 && Environment.GetEnvironmentVariable("BATTLESHIP_AUDIO_DEBUG") != null) Console.WriteLine($"audio: queued {SDL.GetAudioStreamQueued(stream)} bytes, voices {voices.Count}");
        voices.RemoveAll(v => v.Done && !loops.ContainsValue(v));
    }

    public void Dispose() { if (stream != IntPtr.Zero) SDL.DestroyAudioStream(stream); }

    // ── synthesis ──
    static float[] Gen(float seconds, Func<float, int, float> f) { var a = new float[(int)(seconds * Rate)]; for (int i = 0; i < a.Length; i++) a[i] = f(i / (float)Rate, i); return a; }
    static float Env(float t, float attack, float decay) => MathF.Min(1f, t / MathF.Max(attack, 1e-4f)) * MathF.Exp(-t * decay);

    void Add(string name, float[] s, bool loop = false, float gain = 1f)
    {
        float peak = 1e-6f; foreach (var x in s) peak = MathF.Max(peak, MathF.Abs(x));
        for (int i = 0; i < s.Length; i++) s[i] *= gain / peak;
        if (loop) { int fade = Math.Min(4000, s.Length / 4); for (int i = 0; i < fade; i++) { float k = i / (float)fade; s[s.Length - fade + i] = s[s.Length - fade + i] * (1 - k) + s[i] * k; } Array.Resize(ref s, s.Length - fade); }
        clips[name] = new Clip { S = s, Loop = loop };
    }

    void Synthesize()
    {
        var rng = new Random(7);
        float Noise() => (float)(rng.NextDouble() * 2 - 1);
        float lp = 0, lp2 = 0;
        float LP(float x, float a) { lp += (x - lp) * a; return lp; }
        float LP2(float x, float a) { lp2 += (x - lp2) * a; return lp2; }

        lp = 0; Add("cannon", Gen(0.9f, (t, i) => LP(Noise(), 0.22f) * Env(t, 0.001f, 9f) * 1.3f + MathF.Sin(MathF.Tau * (70f - 35f * t) * t) * Env(t, 0.002f, 7f) + Noise() * Env(t, 0.0005f, 120f) * 0.8f), false, 0.95f);
        lp = 0; Add("explosion", Gen(2.4f, (t, i) => LP(Noise(), 0.05f + 0.1f * Env(t, 0.001f, 6f)) * Env(t, 0.004f, 1.7f) * 1.6f + MathF.Sin(MathF.Tau * (48f - 14f * t) * t) * Env(t, 0.005f, 2.2f) + Noise() * Env(t, 0.0005f, 60f) * 0.7f), false, 1f);
        lp = 0; lp2 = 0; Add("splash", Gen(0.9f, (t, i) => (Noise() - LP(Noise(), 0.03f)) * Env(t, 0.02f, 4.5f) * 0.9f + LP2(Noise(), 0.09f) * Env(t, 0.06f, 5f) * 0.7f), false, 0.85f);
        lp = 0; Add("torpedo", Gen(1.3f, (t, i) => LP(Noise(), 0.12f) * Env(t, 0.02f, 3.2f) * 0.9f + MathF.Sin(MathF.Tau * (230f * MathF.Exp(-t * 2.2f) + 40f) * t) * Env(t, 0.01f, 3f)), false, 0.9f);
        lp = 0; Add("missile", Gen(1.9f, (t, i) => LP(Noise(), 0.04f + 0.4f * MathF.Min(1f, t / 1.2f)) * Env(t, 0.08f, 1.1f) * (0.7f + 0.3f * MathF.Sin(t * 70f)) + MathF.Sin(MathF.Tau * (90f + 140f * t) * t) * 0.25f * Env(t, 0.1f, 1.4f)), false, 0.9f);
        lp = 0; Add("bomb", Gen(0.9f, (t, i) => MathF.Sin(MathF.Tau * (2100f - 1500f * t) * t) * Env(t, 0.03f, 2.6f) * 0.7f + LP(Noise(), 0.3f) * Env(t, 0.01f, 5f) * 0.3f), false, 0.55f);
        lp = 0; Add("gun", Gen(0.07f, (t, i) => LP(Noise(), 0.5f) * Env(t, 0.0005f, 55f) + MathF.Sin(MathF.Tau * 220f * t) * Env(t, 0.0005f, 70f) * 0.6f), false, 0.5f);
        Add("click", Gen(0.07f, (t, i) => MathF.Sin(MathF.Tau * 1100f * t) * Env(t, 0.001f, 55f)), false, 0.5f);
        Add("confirm", Gen(0.28f, (t, i) => (MathF.Sin(MathF.Tau * 660f * t) + (t > 0.09f ? MathF.Sin(MathF.Tau * 990f * (t - 0.09f)) : 0f)) * Env(t, 0.002f, 11f)), false, 0.55f);
        Add("launch", Gen(0.55f, (t, i) => MathF.Sin(MathF.Tau * (300f + 900f * t) * t) * Env(t, 0.01f, 6f) * 0.7f + Noise() * Env(t, 0.01f, 12f) * 0.2f), false, 0.55f);
        Add("win", Gen(2f, (t, i) => { float s = 0; float[] f = { 523.25f, 659.25f, 783.99f, 1046.5f }; for (int k = 0; k < 4; k++) { float tt = t - k * 0.22f; if (tt > 0) s += MathF.Sin(MathF.Tau * f[k] * tt) * Env(tt, 0.01f, 2.2f) * 0.5f; } return s; }), false, 0.7f);
        Add("lose", Gen(2.2f, (t, i) => { float s = 0; float[] f = { 392f, 349.2f, 311.1f, 261.6f }; for (int k = 0; k < 4; k++) { float tt = t - k * 0.35f; if (tt > 0) s += (MathF.Sin(MathF.Tau * f[k] * tt) + 0.4f * MathF.Sin(MathF.Tau * f[k] * 2 * tt)) * Env(tt, 0.02f, 1.8f) * 0.5f; } return s; }), false, 0.7f);
        // loops
        lp = 0; lp2 = 0; Add("ocean", Gen(6f, (t, i) => LP(Noise(), 0.02f) * (0.55f + 0.45f * MathF.Sin(MathF.Tau * t / 6f * 1f + 0.7f)) * 2f + LP2(Noise(), 0.12f) * 0.08f * (0.5f + 0.5f * MathF.Sin(MathF.Tau * t / 3f))), true, 0.6f);
        lp = 0; Add("jet", Gen(2f, (t, i) => { float s = LP(Noise(), 0.18f) * 0.9f; for (int h = 1; h <= 6; h++) s += MathF.Sin(MathF.Tau * 62f * h * t) / h * 0.35f; return s * (0.85f + 0.15f * MathF.Sin(MathF.Tau * 6f * t)); }), true, 0.6f);
        lp = 0; Add("engine", Gen(2f, (t, i) => { float s = LP(Noise(), 0.03f) * 0.8f; for (int h = 1; h <= 4; h++) s += MathF.Sin(MathF.Tau * 34f * h * t) / h * 0.5f; return s; }), true, 0.5f);
    }
}
