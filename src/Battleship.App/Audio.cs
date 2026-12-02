using System.Runtime.InteropServices;
using SDL3;

namespace Battleship.App;

/// <summary>Procedurally synthesised sound effects mixed on the main thread into an SDL3 audio stream (stereo float, 44.1 kHz).</summary>
public sealed class Audio : IDisposable
{
    const int Rate = 44100;
    sealed class Clip { public float[] S = []; public bool Loop, Cin; }
    sealed class Voice { public Clip C = null!; public double Pos; public float Gain, Pan, Pitch = 1f; public bool Done, NoDuck; }

    readonly Dictionary<string, Clip> clips = new();
    readonly List<Voice> voices = new();
    readonly Dictionary<string, Voice> loops = new();
    IAudioOut? sink; bool ok; int debugT;
    /// <summary>Platform output factory (iOS installs an AVAudioEngine one); null = SDL3 stream.</summary>
    public static Func<IAudioOut?>? OutFactory;
    public float Master = 0.8f;
    readonly float[] mix = new float[1024];

    public Audio()
    {
        var sw0 = System.Diagnostics.Stopwatch.StartNew(); Synthesize(); if (Environment.GetEnvironmentVariable("BATTLESHIP_PERF") != null) Console.WriteLine($"startup: synthesize {sw0.ElapsedMilliseconds} ms");
        try
        {
            sink = OutFactory != null ? OutFactory() : SdlAudioOut.Open();
            ok = sink != null;
            if (ok && Environment.GetEnvironmentVariable("BATTLESHIP_AUDIO_DEBUG") != null) Console.WriteLine($"audio: stream open, device {sink!.Name}");
        }
        catch (Exception ex) { Console.WriteLine("audio disabled: " + ex.Message); }
    }

    // ── playback ──
    public void Play(string name, float gain = 1f, float pan = 0f, float pitch = 1f, bool noDuck = false)
    {
        if (!ok || !clips.TryGetValue(name, out var c) || voices.Count > 40) return;
        voices.Add(new Voice { C = c, Gain = gain, Pan = Math.Clamp(pan, -1f, 1f), Pitch = pitch, NoDuck = noDuck });
    }

    /// <summary>Global attenuation of every voice except those started with noDuck (used for the silence before the nuke).</summary>
    public float Duck = 1f; float duckSm = 1f;
    /// <summary>While true only the ICBM cinematic sounds (icbm_*, nuke, choir) are audible; the rest of the battle is muted.</summary>
    public bool Cinematic;

    /// <summary>Replaces the synthesised cinematic bed ("choir") with a recorded 16-bit mono PCM WAV (44.1 kHz).</summary>
    public void LoadMusic(string path)
    {
        try
        {
            var b = File.ReadAllBytes(path); int p = 12, dataAt = -1, dataLen = 0;
            while (p + 8 <= b.Length) { int len = BitConverter.ToInt32(b, p + 4); if (b[p] == 'd' && b[p + 1] == 'a' && b[p + 2] == 't' && b[p + 3] == 'a') { dataAt = p + 8; dataLen = Math.Min(len, b.Length - dataAt); break; } p += 8 + len + (len & 1); }
            if (dataAt < 0) return;
            var s = new float[dataLen / 2]; for (int i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(b, dataAt + i * 2) / 32768f;
            Add("choir", s, true, 0.9f);
        }
        catch (Exception ex) { Console.WriteLine("music: " + ex.Message); }
    }

    /// <summary>Rewinds a looping bed so it starts from its beginning.</summary>
    public void Restart(string name) { if (loops.TryGetValue(name, out var v)) v.Pos = 0; }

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
        while (sink!.QueuedBytes < target && guard++ < 8)
        {
            Array.Clear(mix);
            int frames = mix.Length / 2;
            float duckFrom = duckSm, duckTo = Duck; duckSm = duckTo;
            foreach (var v in voices)
            {
                if (v.Done) continue;
                float cg = Cinematic && !v.C.Cin ? 0f : 1f; float gl = cg * v.Gain * Master * (v.Pan <= 0 ? 1f : 1f - v.Pan * 0.8f), gr = cg * v.Gain * Master * (v.Pan >= 0 ? 1f : 1f + v.Pan * 0.8f);
                if (gl + gr < 0.0005f && !v.C.Loop) { v.Pos += frames * v.Pitch; if (v.Pos >= v.C.S.Length) v.Done = true; continue; }
                var s = v.C.S; int n = s.Length;
                for (int i = 0; i < frames; i++)
                {
                    int ip = (int)v.Pos;
                    if (ip >= n) { if (v.C.Loop) { v.Pos -= n; ip = (int)v.Pos; } else { v.Done = true; break; } }
                    float f = (float)(v.Pos - ip); int ip2 = ip + 1 >= n ? (v.C.Loop ? 0 : ip) : ip + 1;
                    float x = s[ip] + (s[ip2] - s[ip]) * f;
                    float dk = v.NoDuck ? 1f : duckFrom + (duckTo - duckFrom) * (i / (float)frames);
                    mix[i * 2] += x * gl * dk; mix[i * 2 + 1] += x * gr * dk;
                    v.Pos += v.Pitch;
                }
            }
            for (int i = 0; i < mix.Length; i++) { float x = mix[i]; mix[i] = x / (1f + MathF.Abs(x)) * 1.6f; }   // soft limiter
            sink.Put(mix);
        }
        if (debugT++ % 120 == 0 && Environment.GetEnvironmentVariable("BATTLESHIP_AUDIO_DEBUG") != null) Console.WriteLine($"audio: queued {sink!.QueuedBytes} bytes, voices {voices.Count}");
        voices.RemoveAll(v => v.Done && !loops.ContainsValue(v));
    }

    public void Dispose() => sink?.Dispose();

    // ── synthesis ──
    static float[] Gen(float seconds, Func<float, int, float> f) { var a = new float[(int)(seconds * Rate)]; for (int i = 0; i < a.Length; i++) a[i] = f(i / (float)Rate, i); return a; }
    static float Env(float t, float attack, float decay) => MathF.Min(1f, t / MathF.Max(attack, 1e-4f)) * MathF.Exp(-t * decay);

    void Add(string name, float[] s, bool loop = false, float gain = 1f)
    {
        float peak = 1e-6f; foreach (var x in s) peak = MathF.Max(peak, MathF.Abs(x));
        for (int i = 0; i < s.Length; i++) s[i] *= gain / peak;
        if (loop) { int fade = Math.Min(4000, s.Length / 4); for (int i = 0; i < fade; i++) { float k = i / (float)fade; s[s.Length - fade + i] = s[s.Length - fade + i] * (1 - k) + s[i] * k; } Array.Resize(ref s, s.Length - fade); }
        clips[name] = new Clip { S = s, Loop = loop, Cin = name.StartsWith("icbm_") || name == "nuke" || name == "choir" };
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
        // intercontinental missile cinematic
        // silo bay opening: deep hydraulic groan, air hiss and slow sub thuds (no tonal beeps)
        lp = 0; lp2 = 0; Add("icbm_alarm", Gen(3.2f, (t, i) =>
        {
            float groan = LP(Noise(), 0.015f + 0.01f * MathF.Sin(t * 1.7f)) * (0.6f + 0.4f * MathF.Sin(MathF.Tau * 5f * t)) * Env(t, 0.5f, 0.5f) * 2.2f;
            float hiss = (Noise() - LP2(Noise(), 0.25f)) * Env(t, 0.9f, 1.1f) * 0.22f;
            float thud = 0f; for (int k = 0; k < 3; k++) { float tt = t - (0.15f + k * 0.9f); if (tt > 0) thud += MathF.Sin(MathF.Tau * (44f - 8f * tt) * tt) * MathF.Exp(-tt * 4.5f) * (1.1f - 0.2f * k); }
            return groan + hiss + thud;
        }), false, 0.7f);
        lp = 0; Add("icbm_cold", Gen(2.2f, (t, i) => LP(Noise(), 0.03f + 0.1f * Env(t, 0.05f, 1.2f)) * Env(t, 0.05f, 1.1f) * 1.3f + MathF.Sin(MathF.Tau * (46f - 10f * t) * t) * Env(t, 0.03f, 1.4f) * 0.8f), false, 0.8f);
        lp = 0; lp2 = 0; Add("icbm_roar", Gen(6f, (t, i) => { float up = MathF.Min(1f, t / 1.2f); float n = LP(Noise(), 0.05f + 0.35f * up) * 1.2f + LP2(Noise(), 0.4f) * 0.35f * up; float rum = MathF.Sin(MathF.Tau * (38f + 22f * up) * t) * 0.8f + MathF.Sin(MathF.Tau * 71f * t) * 0.3f; return (n * (0.7f + 0.3f * MathF.Sin(t * 90f)) + rum) * Env(t, 0.08f, 0.25f); }), false, 1f);
        lp = 0; lp2 = 0; Add("icbm_reentry", Gen(2.4f, (t, i) => (Noise() - LP(Noise(), 0.2f)) * Env(t, 0.4f, 0.9f) * 1.1f + LP2(Noise(), 0.1f) * Env(t, 0.5f, 0.8f) * 0.9f + MathF.Sin(MathF.Tau * (900f + 500f * t) * t) * 0.07f), false, 0.8f);
        Add("icbm_whistle", Gen(1.6f, (t, i) => MathF.Sin(MathF.Tau * (2600f - 1700f * t / 1.6f) * t) * 0.25f * Math.Min(1f, t * 2f) + (Noise() - LP(Noise(), 0.3f)) * 0.2f * Math.Min(1f, t)), false, 0.45f);
        // the nuke: a sub-bass punch, a crack, a falling "anime" drop and a long rolling tail
        lp = 0; lp2 = 0; Add("nuke", Gen(10f, (t, i) =>
        {
            float sub = MathF.Sin(MathF.Tau * (26f + 70f * MathF.Exp(-t * 7f)) * t) * Env(t, 0.004f, 0.55f) * 2.2f;
            float drop = MathF.Sin(MathF.Tau * (60f + 1500f * MathF.Exp(-t * 6f)) * t) * Env(t, 0.001f, 3.2f) * 1.1f;
            float crack = (Noise() - LP(Noise(), 0.35f)) * Env(t, 0.0004f, 14f) * 1.6f;
            float body = LP2(Noise(), 0.02f + 0.05f * Env(t, 0.001f, 3f)) * Env(t, 0.006f, 0.45f) * 2.6f;
            float roll = LP2(Noise(), 0.008f) * Env(t, 0.5f, 0.28f) * 2.2f * (0.75f + 0.25f * MathF.Sin(t * 9f));
            return sub + drop + crack + body + roll;
        }), false, 1f);
        // tension riser: climbing tone + noise + accelerating pulse, meant to be cut dead before the blast
        lp = 0; Add("icbm_riser", Gen(3.0f, (t, i) =>
        {
            float k = t / 3f; float f = 110f * MathF.Pow(2f, 4.2f * k * k);
            float tone = MathF.Sin(MathF.Tau * f * t) * 0.5f + MathF.Sin(MathF.Tau * f * 1.5f * t) * 0.25f + MathF.Sin(MathF.Tau * f * 2.01f * t) * 0.18f;
            float pulse = 0.55f + 0.45f * MathF.Sin(MathF.Tau * (3f + 14f * k * k) * t);
            float n = (Noise() - LP(Noise(), 0.15f)) * (0.1f + 0.8f * k * k);
            return (tone * pulse + n) * (0.15f + 0.85f * k);
        }), false, 0.7f);
        // loops
        lp = 0; lp2 = 0; Add("ocean", Gen(6f, (t, i) => LP(Noise(), 0.02f) * (0.55f + 0.45f * MathF.Sin(MathF.Tau * t / 6f * 1f + 0.7f)) * 2f + LP2(Noise(), 0.12f) * 0.08f * (0.5f + 0.5f * MathF.Sin(MathF.Tau * t / 3f))), true, 0.6f);
        lp = 0; Add("jet", Gen(2f, (t, i) => { float s = LP(Noise(), 0.18f) * 0.9f; for (int h = 1; h <= 6; h++) s += MathF.Sin(MathF.Tau * 62f * h * t) / h * 0.35f; return s * (0.85f + 0.15f * MathF.Sin(MathF.Tau * 6f * t)); }), true, 0.6f);
        lp = 0; Add("engine", Gen(2f, (t, i) => { float s = LP(Noise(), 0.03f) * 0.8f; for (int h = 1; h <= 4; h++) s += MathF.Sin(MathF.Tau * 34f * h * t) / h * 0.5f; return s; }), true, 0.5f);
    }

    /// <summary>Apocalyptic Byzantine-style chant: ison drone, Phrygian-dominant melody sung by formant voices, timpani, long reverb.</summary>
    /// <summary>Fallback bed when no recorded music is shipped (takes seconds to synthesise, so only on demand).</summary>
    public void SynthChoir()
    {
        // Dies irae (Gregorian sequence, 13th c., public domain): "Dies irae, dies illa" x2, then "Quantus tremor" approximated. Hz: C3 D3 E3 F3 G3 A3
        const float C = 130.81f, D = 146.83f, E = 164.81f, F = 174.61f, G = 196f, A = 220f;
        float[] mel = { F, E, F, D, E, C, D,   F, E, F, D, E, C, D,   A, G, F, E, D };
        float[] dur = { 1, 1, 1, 1, 1, 1, 3,   1, 1, 1, 1, 1, 1, 3,   1, 1, 1, 1, 4 };
        float beat = 1.6f, Len = 0; foreach (var d0 in dur) Len += d0 * beat;
        int n = (int)(Len * Rate); var o = new float[n];
        float[,] form = { { 700, 1100, 2600 }, { 500, 900, 2500 }, { 400, 800, 2600 } };   // a / o / u formants
        var rng = new Random(11);
        // 3 sung voices (octave and fifth layering) + ison drone
        for (int v = 0; v < 4; v++)
        {
            float oct = v switch { 0 => 1f, 1 => 0.5f, 2 => 1.5f, _ => 0.25f };   // bass voice, mid, fifth-ish, deep
            float ph = 0, ph2 = 0, vibPh = (float)rng.NextDouble() * 6f, curF = 146.83f * oct, tEnd = 0; int ni = 0; float nextT = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                if (v == 3) curF = 73.42f;       // ison: constant D2
                else if (t >= nextT) { float d = dur[ni % dur.Length] * beat; float tgt = mel[ni % mel.Length] * oct; nextT = t + d; tEnd = nextT; ni++; lastTarget[v] = tgt; }
                if (v != 3) curF += (lastTarget[v] - curF) * 0.0004f;           // portamento
                float vib = 1f + 0.006f * MathF.Sin(vibPh + MathF.Tau * 5.3f * t);
                ph += MathF.Tau * curF * vib / Rate; if (ph > MathF.Tau) ph -= MathF.Tau;
                float amp = 0f; int fi = (int)(t / 6f + v) % 3;
                for (int h = 1; h <= 14; h++)
                {
                    float fh = curF * h; float w = 0f;
                    for (int fk = 0; fk < 3; fk++) { float d = (fh - form[fi, fk]) / (180f + 60f * fk); w += MathF.Exp(-d * d) * (fk == 0 ? 1f : 0.5f); }
                    amp += MathF.Sin(ph * h) * (w + 0.04f) / h;
                }
                float swell = 0.6f + 0.4f * MathF.Sin(MathF.Tau * t / Len * 2f + v);
                float g = v == 3 ? 0.55f : 0.34f / (0.6f + v * 0.3f);
                // fade in at the start so the loop seam is soft
                o[i] += amp * g * swell * (0.7f + 0.3f * MathF.Sin(MathF.Tau * 0.13f * t + v));
            }
            _ = ph2; _ = tEnd;
        }
        // timpani / war drum doom: slow downbeats every 4 s, quicker triplets in the last quarter
        for (float tt = 2f; tt < Len - 1f; tt += (tt < Len * 0.75f ? 3.2f : 1.07f))
        {
            int s0 = (int)(tt * Rate);
            for (int k = 0; k < Rate * 2 && s0 + k < n; k++) { float t = k / (float)Rate; o[s0 + k] += MathF.Sin(MathF.Tau * (52f + 40f * MathF.Exp(-t * 14f)) * t) * MathF.Exp(-t * 3.2f) * 0.9f; }
        }
        // cathedral reverb (circular combs so the loop stays seamless)
        var tmp = new float[n]; int[] dl = { 2311, 3329, 4423, 5737, 7919, 10501 };
        Array.Clear(tmp);
        foreach (int d in dl)
        {
            var buf = new float[n]; Array.Copy(o, buf, n);
            for (int pass = 0; pass < 3; pass++) for (int i = 0; i < n; i++) { int src = (i - d + n) % n; buf[i] += buf[src] * 0.8f; }
            for (int i = 0; i < n; i++) tmp[i] += buf[i] * 0.07f;
        }
        for (int i = 0; i < n; i++) o[i] = o[i] * 0.5f + tmp[i];
        Add("choir", o, true, 0.8f);
    }
    readonly float[] lastTarget = new float[4];
}

/// <summary>Stereo float32 44.1 kHz output queue the mixer pushes into.</summary>
public interface IAudioOut : IDisposable
{
    string Name { get; }
    int QueuedBytes { get; }
    void Put(float[] interleavedStereo);
}

sealed class SdlAudioOut : IAudioOut
{
    IntPtr stream;
    public string Name => SDL.GetAudioDeviceName(SDL.GetAudioStreamDevice(stream)) ?? "";
    public int QueuedBytes => SDL.GetAudioStreamQueued(stream);
    public static SdlAudioOut? Open()
    {
        if (!SDL.InitSubSystem(SDL.InitFlags.Audio)) { Console.WriteLine("audio: init failed " + SDL.GetError()); return null; }
        var spec = new SDL.AudioSpec { Format = SDL.AudioFormat.AudioF32LE, Channels = 2, Freq = 44100 };
        var st = SDL.OpenAudioDeviceStream(SDL.AudioDeviceDefaultPlayback, in spec, null, IntPtr.Zero);
        if (st == IntPtr.Zero) { Console.WriteLine("audio: open failed " + SDL.GetError()); return null; }
        SDL.ResumeAudioStreamDevice(st); return new SdlAudioOut { stream = st };
    }
    public void Put(float[] d)
    {
        var h = GCHandle.Alloc(d, GCHandleType.Pinned);
        try { SDL.PutAudioStreamData(stream, h.AddrOfPinnedObject(), d.Length * sizeof(float)); } finally { h.Free(); }
    }
    public void Dispose() { if (stream != IntPtr.Zero) SDL.DestroyAudioStream(stream); }
}
