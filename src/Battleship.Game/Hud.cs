using System.Numerics;

namespace Battleship.Game;

/// <summary>Mobile-first touch HUD: floating left joystick, four ability buttons (right thumb arc), pinch-to-zoom, HP bars.
/// Consumes pointer events (touch or mouse) and emits UI quads (12 floats each) for the UiSdf shader.</summary>
public sealed class Hud
{
    enum Role { None, Stick, Button, Camera }
    sealed class Ptr { public Role Role; public int Button; public Vector2 Pos, Origin; }

    readonly Dictionary<long, Ptr> ptrs = new();
    public Vector2 Stick;                 // x right, y up, |v| <= 1
    public bool StickActive;
    public float PinchZoom;               // multiplicative zoom delta this frame (1 = none)
    public readonly List<AbilityKind> Fired = new();
    /// <summary>While piloting: buttons 0 bomb, 1 gun (hold), 2 missile, 3 recall.</summary>
    public bool PausePressed; public bool PilotMode; public readonly List<int> PilotPresses = new(); public bool GunHeld;
    float u = 1f; int W, H;
    Vector2 stickOrigin;
    Vector2[] btnPos = new Vector2[4]; float[] btnR = new float[4];
    Vector2 icbmPos; float icbmR;
    /// <summary>The ICBM button was tapped this frame.</summary>
    public bool IcbmPressed;
    static readonly Vector3[] BtnColor = { new(1f, 0.75f, 0.25f), new(0.25f, 0.85f, 1f), new(1f, 0.42f, 0.28f), new(0.75f, 0.72f, 1f) };

    public void Layout(int w, int h)
    {
        W = w; H = h; u = h / 540f;
        var c = new Vector2(w - 118 * u, h - 118 * u);
        btnPos[(int)AbilityKind.Cannon] = c;      btnR[0] = 64 * u;
        btnPos[(int)AbilityKind.Torpedo] = c + new Vector2(-132, 6) * u;    btnR[1] = 44 * u;
        btnPos[(int)AbilityKind.Missile] = c + new Vector2(-96, -96) * u;   btnR[2] = 44 * u;
        btnPos[(int)AbilityKind.Aircraft] = c + new Vector2(6, -132) * u;   btnR[3] = 44 * u;
        icbmPos = c + new Vector2(-2, -236) * u; icbmR = 40 * u;
    }

    public void Update(IReadOnlyList<Battleship.Platform.PointerEvent> events, Loadout loadout)
    {
        Fired.Clear(); PilotPresses.Clear(); PinchZoom = 1f; PausePressed = false; IcbmPressed = false;
        float pinchBefore = CameraSpan();
        foreach (var e in events)
        {
            var p = new Vector2(e.X, e.Y);
            switch (e.Kind)
            {
                case Battleship.Platform.PointerKind.Down:
                {
                    var ptr = new Ptr { Pos = p, Origin = p };
                    if (Vector2.Distance(p, PausePos) <= 24 * u) { PausePressed = true; break; }
                    int hit = -1;
                    for (int i = 0; i < 4; i++) if (Vector2.Distance(p, btnPos[i]) <= btnR[i] + 10 * u) hit = i;
                    if (hit < 0 && !PilotMode && Vector2.Distance(p, icbmPos) <= icbmR + 10 * u) { ptr.Role = Role.Button; ptr.Button = 4; IcbmPressed = true; ptrs[e.Id] = ptr; break; }
                    if (hit >= 0) { ptr.Role = Role.Button; ptr.Button = hit; if (PilotMode) PilotPresses.Add(hit); else if (loadout.All[hit].TryFire()) Fired.Add((AbilityKind)hit); }
                    else if (p.X < W * 0.5f && p.Y > H * 0.2f && !StickActive) { ptr.Role = Role.Stick; StickActive = true; stickOrigin = p; Stick = Vector2.Zero; }
                    else ptr.Role = Role.Camera;
                    ptrs[e.Id] = ptr;
                    pinchBefore = CameraSpan();
                    break;
                }
                case Battleship.Platform.PointerKind.Move:
                    if (ptrs.TryGetValue(e.Id, out var m))
                    {
                        m.Pos = p;
                        if (m.Role == Role.Stick)
                        {
                            var v = (p - stickOrigin) / (80 * u);
                            if (v.Length() > 1f) v = Vector2.Normalize(v);
                            Stick = new Vector2(v.X, -v.Y);
                        }
                    }
                    break;
                case Battleship.Platform.PointerKind.Up:
                    if (ptrs.Remove(e.Id, out var r) && r.Role == Role.Stick) { StickActive = false; Stick = Vector2.Zero; }
                    pinchBefore = CameraSpan();
                    break;
            }
        }
        GunHeld = false; if (PilotMode) foreach (var q in ptrs.Values) if (q.Role == Role.Button && q.Button == 1) GunHeld = true;
        float after = CameraSpan();
        if (pinchBefore > 1f && after > 1f && events.Count > 0) PinchZoom = pinchBefore / after;
    }

    float CameraSpan()
    {
        Vector2? a = null, b = null;
        foreach (var p in ptrs.Values) if (p.Role == Role.Camera) { if (a == null) a = p.Pos; else { b = p.Pos; break; } }
        return a != null && b != null ? Vector2.Distance(a.Value, b.Value) : 0f;
    }

    Vector2 PausePos => new(W * 0.5f + 175 * u, 36 * u);

    public void Pressed(AbilityKind k, Loadout l) { if (l[k].TryFire()) Fired.Add(k); }

    internal static void Add(List<float> o, float cx, float cy, float hw, float hh, int type, float fill, Vector3 c, float a, float extra = 0f)
    {
        o.Add(cx); o.Add(cy); o.Add(hw); o.Add(hh); o.Add(type); o.Add(fill); o.Add(c.X); o.Add(c.Y); o.Add(c.Z); o.Add(a); o.Add(extra); o.Add(0);
    }

    public void Build(List<float> o, Loadout loadout, float playerHp, float enemyHp, float time, Aircraft? plane = null)
    {
        // Joystick: glass base, compass ticks, glowing thumb that tethers to the touch
        var idle = new Vector2(150 * u, H - 150 * u);
        var origin = StickActive ? stickOrigin : idle;
        float sr = 80 * u, act = StickActive ? 1f : 0f;
        var sc = new Vector3(0.45f, 0.85f, 1f);
        Add(o, origin.X, origin.Y, sr * 1.25f, sr * 1.25f, 0, 0, sc, 0.05f + 0.07f * act);
        Add(o, origin.X, origin.Y + 3 * u, sr + 2 * u, sr + 2 * u, 0, 0, new(0, 0, 0), 0.3f);
        Add(o, origin.X, origin.Y, sr, sr, 0, 0, new(0.03f, 0.07f, 0.13f), 0.55f);
        Add(o, origin.X, origin.Y - sr * 0.4f, sr * 0.75f, sr * 0.4f, 0, 0, new(1, 1, 1), 0.05f);
        Add(o, origin.X, origin.Y, sr, sr, 1, 0, sc, 0.45f + 0.35f * act, 3 * u);
        Add(o, origin.X, origin.Y, sr * 0.55f, sr * 0.55f, 1, 0, sc, 0.18f, 1.2f * u);
        for (int k = 0; k < 4; k++)
        {
            float ang = k * MathF.PI * 0.5f; var dir = new Vector2(MathF.Sin(ang), -MathF.Cos(ang));
            var tp = origin + dir * sr * 0.8f;
            Add(o, tp.X, tp.Y, 4 * u, 4 * u, 0, 0, sc, 0.55f + 0.3f * act);
        }
        var thumb = origin + (StickActive ? new Vector2(Stick.X, -Stick.Y) * sr : Vector2.Zero);
        if (StickActive) for (int k = 1; k <= 4; k++) { var q = Vector2.Lerp(origin, thumb, k / 5f); Add(o, q.X, q.Y, 3 * u, 3 * u, 0, 0, sc, 0.25f); }
        Add(o, thumb.X, thumb.Y, 46 * u, 46 * u, 0, 0, sc, 0.10f + 0.14f * act);
        Add(o, thumb.X, thumb.Y, 32 * u, 32 * u, 0, 0, new(0.75f, 0.93f, 1f), 0.45f + 0.4f * act);
        Add(o, thumb.X, thumb.Y - 8 * u, 20 * u, 11 * u, 0, 0, new(1, 1, 1), 0.3f);
        Add(o, thumb.X, thumb.Y, 32 * u, 32 * u, 1, 0, new(1, 1, 1), 0.7f, 1.5f * u);

        // Ability buttons (or the pilot controls while flying)
        if (PilotMode && plane != null) BuildPilot(o, plane, time);
        else for (int i = 0; i < 4; i++)
        {
            var a = loadout.All[i]; var c = BtnColor[i]; var p = btnPos[i]; float r = btnR[i];
            float beat = 0.5f + 0.5f * MathF.Sin(time * 4f + i * 1.3f);
            float vis = a.Ready ? 1f : 0.55f;
            // soft coloured halo, glass body, rim light, icon, cooldown veil
            if (a.Ready) { Add(o, p.X, p.Y, r * (1.28f + 0.06f * beat), r * (1.28f + 0.06f * beat), 0, 0, c, 0.10f + 0.10f * beat); Add(o, p.X, p.Y, r * 1.14f, r * 1.14f, 1, 0, c, 0.35f + 0.3f * beat, 5f * u); }
            Add(o, p.X, p.Y + 3 * u, r + 2 * u, r + 2 * u, 0, 0, new(0f, 0f, 0f), 0.35f);
            Add(o, p.X, p.Y, r, r, 0, 0, Vector3.Lerp(new(0.03f, 0.06f, 0.12f), c * 0.35f, 0.35f), 0.86f);
            Add(o, p.X, p.Y - r * 0.38f, r * 0.78f, r * 0.42f, 0, 0, new(1f, 1f, 1f), 0.07f);
            Add(o, p.X, p.Y, r, r, 1, 0, c * vis, 0.95f, 4.5f * u);
            Add(o, p.X, p.Y, r * 0.88f, r * 0.88f, 1, 0, new(1f, 1f, 1f), a.Ready ? 0.22f : 0.08f, 1.2f * u);
            Add(o, p.X, p.Y, r * 0.86f, r * 0.86f, 5, i, new Vector3(1f, 1f, 1f) * (a.Ready ? 1f : 0.45f) + c * 0.0f, a.Ready ? 1f : 0.7f);
            if (!a.Ready) Add(o, p.X, p.Y, r, r, 3, a.RemainingFraction, new(0, 0, 0), 0.62f);
        }

        // pause button
        { var pp = PausePos; Add(o, pp.X, pp.Y + 2 * u, 19 * u, 19 * u, 0, 0, new(0, 0, 0), 0.3f); Add(o, pp.X, pp.Y, 18 * u, 18 * u, 0, 0, new(0.04f, 0.08f, 0.14f), 0.75f); Add(o, pp.X, pp.Y, 18 * u, 18 * u, 1, 0, new(0.7f, 0.9f, 1f), 0.8f, 2 * u);
          Add(o, pp.X - 4.5f * u, pp.Y, 2.2f * u, 7 * u, 2, 0, new(1, 1, 1), 0.95f, u); Add(o, pp.X + 4.5f * u, pp.Y, 2.2f * u, 7 * u, 2, 0, new(1, 1, 1), 0.95f, u); }

        // HP bars (top-left player, top-right enemy flagship)
        float bw = 170 * u, bh = 9 * u;
        Add(o, 24 * u + bw, 30 * u, bw + 3 * u, bh + 3 * u, 2, 0, new(0, 0, 0), 0.5f, bh);
        Add(o, 24 * u + bw, 30 * u, bw, bh, 4, Math.Clamp(playerHp, 0, 1), new(0.25f, 0.85f, 1f), 0.95f, bh);
        Add(o, W - 24 * u - bw, 30 * u, bw + 3 * u, bh + 3 * u, 2, 0, new(0, 0, 0), 0.5f, bh);
        Add(o, W - 24 * u - bw, 30 * u, bw, bh, 4, Math.Clamp(enemyHp, 0, 1), new(1f, 0.3f, 0.32f), 0.95f, bh);
    }

    /// <summary>Fifth button: the intercontinental missile. Charges with authorisations (5) or missile kills (10); in this build it also fires on demand for testing.</summary>
    public void BuildIcbm(List<float> o, World w, float time)
    {
        if (PilotMode) return;
        var p = icbmPos; float r = icbmR; bool ready = w.IcbmReady; float ch = w.IcbmCharge;
        var c = ready ? new Vector3(1f, 0.28f, 0.2f) : new Vector3(0.95f, 0.55f, 0.3f);
        float beat = 0.5f + 0.5f * MathF.Sin(time * (ready ? 7f : 3f));
        if (ready) { Add(o, p.X, p.Y, r * (1.4f + 0.08f * beat), r * (1.4f + 0.08f * beat), 0, 0, c, 0.14f + 0.16f * beat); Add(o, p.X, p.Y, r * 1.18f, r * 1.18f, 1, 0, c, 0.5f + 0.4f * beat, 5f * u); }
        Add(o, p.X, p.Y + 3 * u, r + 2 * u, r + 2 * u, 0, 0, new(0, 0, 0), 0.4f);
        Add(o, p.X, p.Y, r, r, 0, 0, Vector3.Lerp(new(0.06f, 0.03f, 0.05f), c * 0.4f, 0.4f), 0.9f);
        Add(o, p.X, p.Y, r, r, 1, 0, c * (ready ? 1f : 0.7f), 0.95f, 4f * u);
        // warhead silhouette: body, ogive, fins
        var ic = ready ? new Vector3(1f, 0.95f, 0.9f) : new Vector3(0.7f, 0.65f, 0.6f);
        Add(o, p.X, p.Y + r * 0.04f, r * 0.13f, r * 0.42f, 2, 0, ic, 0.98f, r * 0.13f);
        Add(o, p.X, p.Y - r * 0.5f, r * 0.08f, r * 0.12f, 2, 0, new Vector3(1f, 0.3f, 0.2f), 0.98f, r * 0.08f);
        Add(o, p.X, p.Y + r * 0.42f, r * 0.34f, r * 0.07f, 2, 0, ic, 0.98f, r * 0.03f);
        Add(o, p.X, p.Y, r * 0.88f, r * 0.88f, 3, 1f - ch, new(0, 0, 0), 0.6f);
        string t = ready ? Loc.T("LISTO") : w.Auths >= 0 ? $"{w.Auths}/{World.AuthNeeded}  {w.MissileKills}/{World.KillsNeeded}" : "";
        BitmapFont.DrawShadow(o, t, p.X, p.Y + r + 13 * u, 1.9f * u, ready ? new(1f, 0.6f, 0.45f) : new(1f, 0.85f, 0.7f), 0.95f);
        BitmapFont.DrawShadow(o, "ICBM", p.X, p.Y - r - 11 * u, 2f * u, new(1f, 0.9f, 0.8f), 0.9f);
    }

    /// <summary>Cinematic telemetry readout (phase, altitude, speed) in the letterbox.</summary>
    public void BuildTelemetry(List<float> o, in IcbmFrame f, float t, float time)
    {
        float lb = H * 0.115f * f.Letterbox;
        if (f.Letterbox < 0.5f) return;
        float pa = 2.6f * u; var col = new Vector3(1f, 0.82f, 0.6f);
        BitmapFont.DrawShadow(o, f.Phase, W * 0.5f, H - lb * 0.5f, pa, col, 0.95f);
        string a = $"ALT {f.AltitudeKm:0} KM", m = $"MACH {f.Mach:0.0}", tt = $"T+{MathF.Max(0f, t - 6.4f):0.0} S";
        BitmapFont.DrawShadow(o, a, 24 * u + BitmapFont.Width(a, pa) * 0.5f, lb * 0.5f, pa, new(0.5f, 0.9f, 1f), 0.9f);
        BitmapFont.DrawShadow(o, m, W * 0.5f, lb * 0.5f, pa, new(0.5f, 0.9f, 1f), 0.9f);
        BitmapFont.DrawShadow(o, tt, W - 24 * u - BitmapFont.Width(tt, pa) * 0.5f, lb * 0.5f, pa, new(0.5f, 0.9f, 1f), 0.9f);
        BitmapFont.DrawShadow(o, Loc.T("INMUNE HASTA EL IMPACTO"), W * 0.5f, H - lb - 14 * u, 2.2f * u, new(0.6f, 1f, 0.7f), 0.5f + 0.4f * MathF.Sin(time * 5f));
    }

    /// <summary>Circular radar at the top-left, north up, centred on the flagship. Off-range ships pin to the rim.</summary>
    public void BuildMinimap(List<float> o, World world)
    {
        var plane = world.Plane is { Dead: false } pl ? pl : null;
        float Range = plane != null ? 75f : 110f;
        float r = 62 * u, cx = 24 * u + r, cy = 64 * u + r;
        Add(o, cx, cy, r + 3 * u, r + 3 * u, 0, 0, new(0, 0, 0), 0.35f);
        Add(o, cx, cy, r, r, 0, 0, new(0.03f, 0.12f, 0.2f), 0.72f);
        Add(o, cx, cy, r * 0.5f, r * 0.5f, 1, 0, new(0.4f, 0.8f, 1f), 0.18f, 1.2f * u);
        Add(o, cx, cy, r, r, 1, 0, new(0.5f, 0.85f, 1f), 0.75f, 2.5f * u);
        Add(o, cx, cy, r * 0.96f, 0.6f * u, 2, 0, new(0.4f, 0.8f, 1f), 0.15f, 0.5f * u);
        Add(o, cx, cy, 0.6f * u, r * 0.96f, 2, 0, new(0.4f, 0.8f, 1f), 0.15f, 0.5f * u);
        var pp = plane != null ? new Vector2(plane.Pos.X, plane.Pos.Z) : world.Player.Pos;
        foreach (var sh in world.Ships)
        {
            if (sh.Dead || (sh == world.Player && plane == null)) continue;
            var d = (sh.Pos - pp) / Range * r; float len = d.Length(); bool edge = len > r * 0.92f;
            if (edge) d *= r * 0.92f / len;
            var c = sh.Team == Team.Player ? new Vector3(0.7f, 0.95f, 1f) : sh.Team == Team.Enemy ? new Vector3(1f, 0.3f, 0.32f) : new Vector3(0.3f, 0.95f, 0.6f);
            float dot = (sh.Flagship ? 5.5f : 3.5f) * u;
            Add(o, cx + d.X, cy + d.Y, dot, dot, 0, 0, c, edge ? 0.55f : 0.95f);
            if (sh.Flagship) Add(o, cx + d.X, cy + d.Y, dot + 2.5f * u, dot + 2.5f * u, 1, 0, c, 0.9f, 1.5f * u);
            if (!edge) { var f = sh.Forward * 6f * u; Add(o, cx + d.X + f.X, cy + d.Y + f.Y, 1.6f * u, 1.6f * u, 0, 0, c, 0.9f); }
        }
        if (plane != null)
        {
            var af = new Vector2(plane.Forward.X, plane.Forward.Z);
            // heading cone so you can see where the aircraft is going
            for (int k = 1; k <= 4; k++) { var q = af * (k * 7f * u); Add(o, cx + q.X, cy + q.Y, (2.6f - k * 0.4f) * u, (2.6f - k * 0.4f) * u, 0, 0, new(1f, 0.85f, 0.3f), 0.85f - k * 0.15f); }
            Add(o, cx, cy, 5.5f * u, 5.5f * u, 0, 0, new(1f, 0.85f, 0.3f), 1f);
            Add(o, cx, cy, 8.5f * u, 8.5f * u, 1, 0, new(1f, 0.85f, 0.3f), 0.8f, 1.5f * u);
        }
        else
        {
            var pf = world.Player.Forward * 8f * u;
            Add(o, cx, cy, 5f * u, 5f * u, 0, 0, new(0.7f, 0.95f, 1f), 1f);
            Add(o, cx + pf.X, cy + pf.Y, 2.2f * u, 2.2f * u, 0, 0, new(1f, 1f, 1f), 1f);
        }
    }

    void BuildPilot(List<float> o, Aircraft a, float time)
    {
        for (int i = 0; i < 4; i++)
        {
            var c = i == 3 ? new Vector3(0.75f, 0.85f, 1f) : BtnColor[i == 0 ? 0 : i == 1 ? 3 : 2]; var p = btnPos[i]; float r = btnR[i];
            bool ammoOut = (i == 0 && a.Bombs == 0) || (i == 2 && a.Missiles == 0);
            float cd = i == 0 ? a.BombCd / 0.7f : i == 2 ? a.MissileCd / 1.6f : 0f;
            bool ready = !ammoOut && cd <= 0.001f;
            float beat = 0.5f + 0.5f * MathF.Sin(time * 4f + i * 1.3f);
            if (ready) { Add(o, p.X, p.Y, r * (1.28f + 0.06f * beat), r * (1.28f + 0.06f * beat), 0, 0, c, 0.10f + 0.10f * beat); Add(o, p.X, p.Y, r * 1.14f, r * 1.14f, 1, 0, c, 0.35f + 0.3f * beat, 5f * u); }
            Add(o, p.X, p.Y + 3 * u, r + 2 * u, r + 2 * u, 0, 0, new(0, 0, 0), 0.35f);
            Add(o, p.X, p.Y, r, r, 0, 0, Vector3.Lerp(new(0.03f, 0.06f, 0.12f), c * 0.35f, 0.35f), 0.86f);
            Add(o, p.X, p.Y - r * 0.38f, r * 0.78f, r * 0.42f, 0, 0, new(1f, 1f, 1f), 0.07f);
            Add(o, p.X, p.Y, r, r, 1, 0, c * (ready ? 1f : 0.55f), 0.95f, 4.5f * u);
            Add(o, p.X, p.Y, r * 0.88f, r * 0.88f, 1, 0, new(1f, 1f, 1f), ready ? 0.22f : 0.08f, 1.2f * u);
            var ic = (ready ? new Vector3(1f, 1f, 1f) : new Vector3(0.45f, 0.45f, 0.45f));
            switch (i)
            {
                case 0: // bomb: teardrop body, tail fins, nose band
                    Add(o, p.X, p.Y + r * 0.05f, r * 0.2f, r * 0.34f, 2, 0, ic * new Vector3(0.85f, 0.9f, 0.85f), 0.98f, r * 0.2f);
                    Add(o, p.X, p.Y - r * 0.3f, r * 0.2f, r * 0.05f, 2, 0, new Vector3(1f, 0.8f, 0.2f) * (ready ? 1f : 0.45f), 0.98f, r * 0.02f);
                    Add(o, p.X, p.Y + r * 0.45f, r * 0.3f, r * 0.07f, 2, 0, ic, 0.98f, r * 0.03f);
                    Add(o, p.X, p.Y + r * 0.5f, r * 0.05f, r * 0.14f, 2, 0, ic, 0.98f, r * 0.02f);
                    break;
                case 1: // guns: tracer rounds
                    for (int k = -1; k <= 1; k++) { Add(o, p.X + k * r * 0.3f, p.Y + (k == 0 ? -r * 0.06f : r * 0.08f), r * 0.07f, r * 0.34f, 2, 0, new Vector3(1f, 0.85f, 0.35f) * (ready ? 1f : 0.45f), 0.98f, r * 0.07f); Add(o, p.X + k * r * 0.3f, p.Y + r * 0.5f + (k == 0 ? -r * 0.06f : r * 0.08f), r * 0.03f, r * 0.14f, 2, 0, ic, 0.5f, r * 0.03f); }
                    break;
                case 2: Add(o, p.X, p.Y, r * 0.86f, r * 0.86f, 5, 2, ic, ready ? 1f : 0.7f); break;
                default: Add(o, p.X, p.Y, r * 0.86f, r * 0.86f, 5, 3, ic, 1f); Add(o, p.X + r * 0.45f, p.Y + r * 0.45f, r * 0.26f, r * 0.26f, 0, 0, new(0.05f, 0.1f, 0.18f), 0.9f); Add(o, p.X + r * 0.45f, p.Y + r * 0.45f, r * 0.2f, r * 0.05f, 2, 0, c, 1f, r * 0.02f); Add(o, p.X + r * 0.36f, p.Y + r * 0.45f, r * 0.06f, r * 0.06f, 0, 0, c, 1f); break;
            }
            if (ammoOut) Add(o, p.X, p.Y, r, r, 3, 1f, new(0, 0, 0), 0.6f);
            else if (cd > 0.001f) Add(o, p.X, p.Y, r, r, 3, Math.Clamp(cd, 0, 1), new(0, 0, 0), 0.6f);
            int n = i == 0 ? a.Bombs : i == 2 ? a.Missiles : 0;
            for (int k = 0; k < n; k++) Add(o, p.X + (k - (n - 1) * 0.5f) * 11 * u, p.Y - r - 12 * u, 3.5f * u, 3.5f * u, 0, 0, c, 0.95f);
        }
        float bw = 130 * u;
        Add(o, W * 0.5f, 30 * u, bw + 3 * u, 8 * u + 3 * u, 2, 0, new(0, 0, 0), 0.5f, 8 * u);
        Add(o, W * 0.5f, 30 * u, bw, 8 * u, 4, Math.Clamp(a.TimeLeft / Aircraft.FlightTime, 0, 1), a.TimeLeft < 8f && (int)(time * 4) % 2 == 0 ? new(1f, 0.3f, 0.3f) : new(1f, 0.82f, 0.3f), 0.95f, 8 * u);
        Add(o, W * 0.5f, 48 * u, bw * 0.7f + 3 * u, 4 * u + 2 * u, 2, 0, new(0, 0, 0), 0.5f, 3 * u);
        Add(o, W * 0.5f, 48 * u, bw * 0.7f, 4 * u, 4, Math.Clamp(a.Hp / a.MaxHp, 0, 1), new(0.35f, 0.9f, 0.5f), 0.95f, 3 * u);
    }

    void DrawIcon(List<float> o, AbilityKind k, Vector2 p, float r, Vector3 c)
    {
        switch (k)
        {
            case AbilityKind.Cannon:   // shell
                Add(o, p.X, p.Y + r * 0.1f, r * 0.2f, r * 0.42f, 2, 0, c, 0.95f, r * 0.2f);
                Add(o, p.X, p.Y - r * 0.32f, r * 0.2f, r * 0.2f, 0, 0, c, 0.95f);
                break;
            case AbilityKind.Torpedo:  // horizontal torpedo
                Add(o, p.X, p.Y, r * 0.5f, r * 0.17f, 2, 0, c, 0.95f, r * 0.17f);
                Add(o, p.X - r * 0.5f, p.Y, r * 0.1f, r * 0.3f, 2, 0, c, 0.95f, r * 0.05f);
                break;
            case AbilityKind.Missile:  // diagonal-ish missile (vertical body + fins)
                Add(o, p.X, p.Y, r * 0.15f, r * 0.5f, 2, 0, c, 0.95f, r * 0.15f);
                Add(o, p.X, p.Y + r * 0.35f, r * 0.34f, r * 0.08f, 2, 0, c, 0.95f, r * 0.04f);
                break;
            default:                   // aircraft cross
                Add(o, p.X, p.Y, r * 0.1f, r * 0.5f, 2, 0, c, 0.95f, r * 0.1f);
                Add(o, p.X, p.Y - r * 0.05f, r * 0.5f, r * 0.12f, 2, 0, c, 0.95f, r * 0.1f);
                Add(o, p.X, p.Y + r * 0.38f, r * 0.24f, r * 0.07f, 2, 0, c, 0.95f, r * 0.04f);
                break;
        }
    }

    /// <summary>Full-screen result tint with a pulsing emblem (victory gold / defeat red); text arrives with the font system.</summary>
    /// <summary>Wave counter, score and the centre-screen banner (wave start, pickups).</summary>
    public void BuildStatus(List<float> o, World w, float time)
    {
        float p = 2.7f * u; string a = Loc.T("NIVEL {0}  OLEADA {1}/{2}", w.Level, w.Wave, w.MaxWaves), b = Loc.T("PUNTOS {0}", w.Score), m = $"$ {w.MoneyEarned}";
        BitmapFont.DrawShadow(o, a, 24 * u + BitmapFont.Width(a, p) * 0.5f, 206 * u, p, new(1f, 0.85f, 0.4f), 0.95f);
        BitmapFont.DrawShadow(o, b, 24 * u + BitmapFont.Width(b, p) * 0.5f, 228 * u, p, new(1, 1, 1), 0.9f);
        BitmapFont.DrawShadow(o, m, 24 * u + BitmapFont.Width(m, p) * 0.5f, 250 * u, p, new(0.5f, 1f, 0.55f), 0.95f);
        float sy = 276 * u;
        if (w.Player.Shield > 0) { string t = Loc.T("ANTIMISILES x{0}", w.Player.Shield); BitmapFont.DrawShadow(o, t, 24 * u + BitmapFont.Width(t, p) * 0.5f, sy, p, new(0.4f, 0.9f, 1f), 0.95f); sy += 22 * u; }
        if (w.Player.ArmorTime > 0) { string t = Loc.T("BLINDAJE {0}s", w.Player.ArmorTime.ToString("0")); BitmapFont.DrawShadow(o, t, 24 * u + BitmapFont.Width(t, p) * 0.5f, sy, p, new(0.85f, 0.6f, 1f), 0.95f); }
        if (w.BannerTime > 0f && w.Banner.Length > 0)
        {
            float k = MathF.Min(1f, w.BannerTime / 0.6f), grow = 1f + 0.12f * (1f - MathF.Min(1f, (3f - w.BannerTime) * 4f));
            BitmapFont.DrawShadow(o, w.Banner, W * 0.5f, H * 0.27f, 6.5f * u * grow, new(1f, 0.9f, 0.5f), k);
        }
    }

    public void BuildResult(List<float> o, bool victory, float time, int score = 0, int best = 0, int money = 0, int level = 1)
    {
        BitmapFont.DrawShadow(o, Loc.T(victory ? "VICTORIA" : "DERROTA"), W * 0.5f, H * 0.36f, 9 * u, victory ? new(1f, 0.85f, 0.3f) : new(1f, 0.35f, 0.35f), 1f);
        BitmapFont.DrawShadow(o, Loc.T("PUNTOS {0}", score), W * 0.5f, H * 0.36f + 100 * u, 4f * u, new(1, 1, 1), 0.95f);
        BitmapFont.DrawShadow(o, score >= best && score > 0 ? Loc.T("NUEVO RECORD!") : Loc.T("RECORD {0}", best), W * 0.5f, H * 0.36f + 128 * u, 3f * u, new(1f, 0.85f, 0.3f), 0.9f);
        BitmapFont.DrawShadow(o, Loc.T("TOCA PARA CONTINUAR"), W * 0.5f, H * 0.36f + 62 * u, 3.2f * u, new(1, 1, 1), 0.5f + 0.4f * MathF.Sin(time * 3f));
        BitmapFont.DrawShadow(o, Loc.T("DINERO GANADO $ {0}", money), W * 0.5f, H * 0.36f + 156 * u, 3.4f * u, new(0.5f, 1f, 0.55f), 0.95f);
        if (victory) BitmapFont.DrawShadow(o, level < Profile.Levels ? Loc.T("NIVEL {0} DESBLOQUEADO", level + 1) : Loc.T("CAMPANA COMPLETADA"), W * 0.5f, H * 0.36f + 182 * u, 3f * u, new(0.4f, 0.9f, 1f), 0.95f);
        var c = victory ? new Vector3(1f, 0.82f, 0.25f) : new Vector3(0.9f, 0.15f, 0.18f);
        Add(o, W * 0.5f, H * 0.5f, W * 0.5f, H * 0.5f, 2, 0, c * 0.3f, 0.35f, 0);
        float pulse = 1f + 0.06f * MathF.Sin(time * 4f);
        Add(o, W * 0.5f, H * 0.5f, 90 * u * pulse, 90 * u * pulse, 1, 0, c, 0.95f, 8 * u);
        Add(o, W * 0.5f, H * 0.5f, 60 * u * pulse, 60 * u * pulse, 0, 0, c, 0.35f);
        if (victory) { Add(o, W * 0.5f - 12 * u, H * 0.5f + 8 * u, 6 * u, 24 * u, 2, 0, c, 1f, 3 * u); Add(o, W * 0.5f + 14 * u, H * 0.5f - 2 * u, 6 * u, 42 * u, 2, 0, c, 1f, 3 * u); }
        else { Add(o, W * 0.5f, H * 0.5f, 6 * u, 46 * u, 2, 0, c, 1f, 3 * u); Add(o, W * 0.5f, H * 0.5f, 46 * u, 6 * u, 2, 0, c, 1f, 3 * u); }
    }
}
