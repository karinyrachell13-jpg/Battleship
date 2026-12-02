using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Battleship.App;
using Battleship.Game;
using Battleship.Platform;
using Battleship.Render;
using Battleship.Shaders;
using SDL3;
using YotsubaShader;

if (Environment.GetEnvironmentVariable("BATTLESHIP_SELFTEST") is { } dumpDir)
{
    Directory.CreateDirectory(dumpDir);
    int bad = 0;
    foreach (var (name, set) in new[] { ("torpedo", UltimateRegistry.Torpedo()), ("missile", UltimateRegistry.Missile()), ("aircraft", UltimateRegistry.Aircraft()) })
    {
        int distinct = set.Select(Convert.ToHexString).Distinct().Count();
        Console.WriteLine($"{name}: {set.Count} layers, {distinct} distinct");
        if (set.Count < 10 || distinct != set.Count) bad++;
        File.WriteAllBytes(Path.Combine(dumpDir, "ultvertex.spv"), UltimateRegistry.Vertex());
        for (int i = 0; i < set.Count; i++) File.WriteAllBytes(Path.Combine(dumpDir, $"{name}{i}.spv"), set[i]);
    }
    return bad;
}
using var window = new GameWindow("Battleship", 1170, 540);
using var renderer = new Renderer(window.GetVulkanInstanceExtensions(), window.CreateSurface, window.DestroySurface, () => window.PixelSize,
    new Ocean().ToSpirV(), new ShipToon().ToSpirV(), new UiSdf().ToSpirV(), new ShipPbr().ToSpirV());

// Mobile tiers load reduced copies (assets/models/mobile, made with gltfpack from the full-HD originals) and smaller textures.
Quality.Load(new Menu());
static string? ModelPath(string name)
{
    if (Quality.Level != QualityLevel.High && FindAsset($"models/mobile/{name}.glb") is { } m) return m;
    if (Environment.GetEnvironmentVariable("BATTLESHIP_FULLHD") == null && FindAsset($"models/high/{name}.glb") is { } h) return h;   // High tier: ~12% of the triangles, full textures (the 150 MB originals run at ~30 fps)
    return FindAsset($"models/{name}.glb");
}
static ModelLoadOptions Opts(ModelLoadOptions o) => Quality.Level == QualityLevel.Low ? o with { MaxAlbedo = 1024, MaxDataMap = 512 } : Quality.Level == QualityLevel.Medium ? o with { MaxAlbedo = 2048, MaxDataMap = 1024 } : o;
// Tripo models (GLB). Ships without a model fall back to the procedural placeholder.
static string? FindAsset(string rel)
{
    var env = Environment.GetEnvironmentVariable("BATTLESHIP_ASSETS");
    if (!string.IsNullOrEmpty(env)) { var e = Path.Combine(env, rel); if (File.Exists(e)) return e; }
    foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
        { var p = Path.Combine(d.FullName, "assets", rel); if (File.Exists(p)) return p; }
    return null;
}
GpuModel? jetModel = null;
if (ModelPath("jet") is { } jetPath)
{
    jetModel = renderer.UploadModel(GlbLoader.LoadCached(jetPath, Opts(new ModelLoadOptions { TargetLength = 9f, NarrowEndForward = true, DraftFraction = 0.5f })));
    Fx.PlaneHasModel = true;
}
GpuModel? torpedoModel = null;
if (ModelPath("torpedo") is { } torpPath)
{
    torpedoModel = renderer.UploadModel(GlbLoader.LoadCached(torpPath, Opts(new ModelLoadOptions { TargetLength = 5.5f, NarrowEndForward = false, DraftFraction = 0.5f })));
    Fx.TorpedoHasModel = true;
}
GpuModel? missileModel = null;
if (ModelPath("missile") is { } missPath)
{
    missileModel = renderer.UploadModel(GlbLoader.LoadCached(missPath, Opts(new ModelLoadOptions { TargetLength = 4.2f, NarrowEndForward = true, DraftFraction = 0.5f })));
    Fx.MissileHasModel = true;
}
var ultIds = new Dictionary<AbilityKind, int>
{
    [AbilityKind.Torpedo] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Torpedo()),
    [AbilityKind.Missile] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Missile()),
    [AbilityKind.Aircraft] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Aircraft()),
};
AbilityKind ultKind = AbilityKind.Cannon; float ultT = -1, ultSeed = 0; Vector3 ultWorld = Vector3.Zero;
GpuModel? cruiserModel = null;
if (ModelPath("cruiser") is { } cruiserPath)
{
    var sw0 = Stopwatch.StartNew();
    cruiserModel = renderer.UploadModel(GlbLoader.LoadCached(cruiserPath, Opts(new ModelLoadOptions { TargetLength = 14f })));
    Console.WriteLine($"cruiser.glb loaded in {sw0.ElapsedMilliseconds} ms: {cruiserModel.Source.VertexCount} verts, {cruiserModel.Source.Indices.Length / 3} tris");
}
GpuModel? carrierModel = null;
if (ModelPath("carrier") is { } carrierPath)
{
    carrierModel = renderer.UploadModel(GlbLoader.LoadCached(carrierPath, Opts(new ModelLoadOptions { TargetLength = 28f, NarrowEndForward = true })));
    Console.WriteLine($"carrier.glb loaded: {carrierModel.Source.VertexCount} verts, {carrierModel.Source.Indices.Length / 3} tris");
}
using var audio = new Audio();
var menu = new Menu();
bool menuStartOpen = Environment.GetEnvironmentVariable("BATTLESHIP_DEMO") == null && Environment.GetEnvironmentVariable("BATTLESHIP_LINEUP") == null && Environment.GetEnvironmentVariable("BATTLESHIP_ICON") == null;
Quality.Load(menu);
Profile.Persist = menuStartOpen && Environment.GetEnvironmentVariable("BATTLESHIP_SELFTEST") == null;   // demos / icon renders never touch the save file
Profile.Load();
if (int.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_LEVEL"), out var envLevel)) menu.SelectedLevel = Math.Clamp(envLevel, 1, Profile.Levels);
menu.Open = menuStartOpen;
var perfOn = Environment.GetEnvironmentVariable("BATTLESHIP_PERF") != null; float perfSum = 0, perfMax = 0; int perfN = 0, perfT = 0;
if (Environment.GetEnvironmentVariable("BATTLESHIP_MENU") is { } mm) { menu.Open = true; if (mm == "levels") menu.Screen = MenuScreen.Levels; else if (mm == "armory") menu.Screen = MenuScreen.Armory; else if (mm == "pause") menu.OpenPause(); else if (mm == "settings") { menu.OpenPause(); menu.Screen = MenuScreen.Settings; } }
int lastPickups = 0, lastWave = 1;
var seenProj = new HashSet<Projectile>(ReferenceEqualityComparer.Instance); var seenFx = new HashSet<Effect>(ReferenceEqualityComparer.Instance); float gunCool = 0, lastResultSfx = 0; bool resultPlayed = false;
var fxDir = Path.GetDirectoryName(FindAsset("fx/KENNEY_LICENSE.txt") ?? "") ?? "";
renderer.InitParticles(UltimateRegistry.SpriteVertex(), UltimateRegistry.SpriteFragments(), ParticleAtlas.Build(fxDir, ParticleBatch.Tiles));
// Ability icons: cannon (flagship render), torpedo, missile (torpedo render until its own model exists), aircraft
renderer.InitBloom(UltimateRegistry.Vertex(), new Battleship.Shaders.BloomBright().ToSpirV(), new Battleship.Shaders.BloomBlurV().ToSpirV(), new Battleship.Shaders.BloomComposite().ToSpirV());
renderer.InitUiAtlas(ParticleAtlas.BuildIcons([FindAsset("ui/icon_cruiser.png"), FindAsset("ui/icon_torpedo.png"), FindAsset("ui/icon_missile.png"), FindAsset("ui/icon_jet.png")]));
var particles = new ParticleBatch(); var particleData = new List<float>(); var particleCounts = new int[10];
var instances = new List<float>();
var batches = new List<ModelBatch>();

var world = World.CreateDefault(1, menu.SelectedLevel);
var cam = new Camera();
var mesh = new MeshBuilder();
var hud = new Hud();
var ui = new List<float>();
var sw = Stopwatch.StartNew();
float last = 0, zoom = Environment.GetEnvironmentVariable("BATTLESHIP_LINEUP") != null ? 26f : 78f, resultTime = 0, chaseTimer = 0;
Projectile? chase = null;
int lineupKind = int.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_LINEUP"), out var lk) ? lk : -1;
var demoMode = Environment.GetEnvironmentVariable("BATTLESHIP_DEMO") ?? "";
bool demo = demoMode != "", demoAir = demoMode == "2";
float demoBomb = 0;
float demoFire = 0;

static float WrapPi(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }

while (!window.ShouldClose)
{
    window.Pump();
    if (Environment.GetEnvironmentVariable("BATTLESHIP_ICON") is { } iconName)
    {
        // Icon capture mode: one model on a chroma-key background, framed for a square crop
        renderer.IconMode = true;
        var (iw, ih) = window.PixelSize;
        (GpuModel? im, float idist, float ipitch, float iyaw, float myaw) = iconName switch
        {
            "jet" => (jetModel, 15f, 50f, 25f, 0.5f),
            "torpedo" => (torpedoModel, 10f, 40f, 20f, 0.7f),
            "missile" => (missileModel, 9f, 40f, 20f, 0.7f),
            _ => (cruiserModel, 24f, 55f, 20f, 0.45f),
        };
        cam.Target = Vector3.Zero; cam.Distance = idist; cam.PitchDeg = ipitch; cam.YawDeg = iyaw;
        instances.Clear(); batches.Clear();
        if (im != null) { instances.AddRange([0f, 0f, 0f, myaw, 1f, 0f, 0f, 0f]); batches.Add(new ModelBatch(im, 0, 1)); }
        renderer.SetParticles(default, new int[10]);
        renderer.Draw(cam.Build(0f, ih == 0 ? 1f : (float)iw / ih), default, default, CollectionsMarshal.AsSpan(batches), CollectionsMarshal.AsSpan(instances));
        continue;
    }
    float t = (float)sw.Elapsed.TotalSeconds, dt = Math.Min(t - last, 0.05f); last = t;
    var (w, h) = window.PixelSize;
    var player = world.Player;
    hud.Layout(w, h);
    audio.Master = menu.Volume; renderer.BloomEnabled = menu.Bloom; renderer.RenderScale = Quality.RenderScale;
    if (perfOn) { perfSum += dt; perfMax = Math.Max(perfMax, dt); perfN++; if ((int)t / 2 != perfT) { perfT = (int)t / 2; Console.WriteLine($"perf: {perfN / Math.Max(perfSum, 1e-3f):0.0} fps avg, worst {perfMax * 1000f:0.0} ms, quality {Quality.Label} scale {Quality.RenderScale:0.00} bloom {menu.Bloom}"); perfSum = perfMax = 0; perfN = 0; } }
    if (window.KeyPressed.Contains(SDL.Keycode.Escape))
    { if (!menu.Open) { menu.OpenPause(); audio.Play("click"); } else if (menu.Screen == MenuScreen.Pause) { menu.Open = false; audio.Play("click"); } }
    if (menu.Open)
    {
        var act = menu.Update(window.PointerEvents, w, h, window.WheelDelta);
        if (act is MenuAction.Back or MenuAction.Play or MenuAction.Resume or MenuAction.Restart) Quality.Save(menu);
        if (act != MenuAction.None) audio.Play(act is MenuAction.Play or MenuAction.Bought ? "confirm" : act == MenuAction.Denied ? "lose" : "click", act == MenuAction.Denied ? 0.35f : 1f);
        if (act is MenuAction.Play or MenuAction.Restart) { world = World.CreateDefault(Environment.TickCount, menu.SelectedLevel); resultTime = 0; chase = null; resultPlayed = false; lastWave = 1; lastPickups = 0; seenProj.Clear(); seenFx.Clear(); window.SetTitle("Battleship"); window.PointerEvents.Clear(); window.KeyPressed.Clear(); continue; }
        if (act == MenuAction.Quit) window.ShouldClose = true;
        window.PointerEvents.Clear(); window.KeyPressed.Clear(); window.Down.Clear();
    }
    bool paused = menu.Open;
    { int gain = world.TakeMoney(); if (gain != 0) Profile.Money += gain; }
    if (demo) player.Hp = player.MaxHp;   // demo only: keep the flagship alive to exercise other systems
    if (demo)   // scripted input: hold the stick to the north-east and fire everything on a loop
    {
        float uu = h / 540f;
        if (t > 0.5f && demoFire == 0) { demoFire = 1; window.PointerEvents.Add(new(PointerKind.Down, 7, 150 * uu, h - 150 * uu)); window.PointerEvents.Add(new(PointerKind.Move, 7, 150 * uu, h - 150 * uu + (demoAir ? 70 : -70) * uu)); }
    }
    if (demoMode == "3" && t > demoBomb)
    {
        demoBomb = t + 3.2f; var o = new Vector3(player.Pos.X + 9f, 1.5f, player.Pos.Y + 4f);
        world.Effects.Add(new Effect { Kind = FxKind.Explosion, Pos = o, Life = 2.4f, Size = 6f });
        world.Effects.Add(new Effect { Kind = FxKind.Splash, Pos = new Vector3(player.Pos.X - 9f, 0f, player.Pos.Y + 4f), Life = 2.2f, Size = 5f });
    }
    hud.PilotMode = world.Plane is { Dead: false };
    hud.Update(window.PointerEvents, player.Loadout);
    if (hud.PausePressed && !paused) { menu.OpenPause(); audio.Play("click"); paused = true; }
    if (demo && !demoAir && demoMode != "3" && demoFire > 0 && t > demoFire * 3f + 0.5f) { var k = (AbilityKind)((int)(demoFire - 1) % 3); demoFire++; hud.Pressed(k, player.Loadout); }

    var key = window.Down;
    var kb = new Vector2((key.Contains(SDL.Keycode.D) ? 1 : 0) - (key.Contains(SDL.Keycode.A) ? 1 : 0), (key.Contains(SDL.Keycode.W) ? 1 : 0) - (key.Contains(SDL.Keycode.S) ? 1 : 0));
    var stick = hud.StickActive ? hud.Stick : (kb.LengthSquared() > 0 ? Vector2.Normalize(kb) : Vector2.Zero);
    bool piloting = world.Plane is { Dead: false };
    if (demoAir)
    {
        if (!piloting && world.Plane == null && t > 1f && demoFire == 1) { demoFire = 2; hud.Pressed(AbilityKind.Aircraft, player.Loadout); }
        if (piloting) { if (t > demoBomb + 0.9f && world.Plane!.Age > 2f) { demoBomb = t; world.PlaneBomb(); if (world.Plane.Age > 6f) world.PlaneMissile(); } world.PlaneGun = world.Plane!.Age > 3f; }
    }
    if (piloting)
    {
        var plane = world.Plane!;
        world.PlaneStick = stick;
        world.PlaneGun |= hud.GunHeld || key.Contains(SDL.Keycode.K);
        if (window.KeyPressed.Contains(SDL.Keycode.J)) world.PlaneBomb();
        if (window.KeyPressed.Contains(SDL.Keycode.L)) world.PlaneMissile();
        foreach (var pr in hud.PilotPresses) { if (pr == 0) world.PlaneBomb(); else if (pr == 2) world.PlaneMissile(); else if (pr == 3) plane.TimeLeft = 0; }
        if (window.KeyPressed.Contains(SDL.Keycode.U)) plane.TimeLeft = 0;
        stick = Vector2.Zero;   // the flagship holds course while you fly
    }
    else if (world.Plane == null) { world.PlaneGun = false; world.PlaneStick = Vector2.Zero; }
    if (!piloting && window.KeyPressed.Contains(SDL.Keycode.J)) hud.Pressed(AbilityKind.Cannon, player.Loadout);
    if (!piloting && window.KeyPressed.Contains(SDL.Keycode.K)) hud.Pressed(AbilityKind.Torpedo, player.Loadout);
    if (!piloting && window.KeyPressed.Contains(SDL.Keycode.L)) hud.Pressed(AbilityKind.Missile, player.Loadout);
    if (!piloting && window.KeyPressed.Contains(SDL.Keycode.U)) hud.Pressed(AbilityKind.Aircraft, player.Loadout);

    bool over = world.Victory || world.Defeat;
    if (paused) { }
    else if (!over)
    {
        foreach (var f in hud.Fired)
        {
            if (f != AbilityKind.Cannon) { ultKind = f; ultT = 0; ultSeed = Random.Shared.NextSingle() * 100f; ultWorld = new Vector3(player.Pos.X + player.Forward.X * 6f, 0.5f, player.Pos.Y + player.Forward.Y * 6f); }
            if (f == AbilityKind.Aircraft) { world.LaunchAircraft(player); continue; }
            var lead = world.Fire(player, f);
            if (lead != null && f != AbilityKind.Cannon) { chase = lead; chaseTimer = f == AbilityKind.Missile ? 2.6f : 2.2f; }
        }
        float mag = stick.Length(), targetSpeed = piloting ? player.MaxSpeed * player.SpeedFactor * 0.5f : 0f;
        if (!player.Dead && mag > 0.12f && !piloting)
        {
            float diff = WrapPi(MathF.Atan2(stick.X, -stick.Y) - player.Heading);
            player.Heading += Math.Clamp(diff, -0.9f * dt, 0.9f * dt);
            targetSpeed = Math.Min(mag, 1f) * player.MaxSpeed * player.SpeedFactor * Math.Clamp(MathF.Cos(diff) * 0.7f + 0.5f, 0.25f, 1f);
        }
        player.Speed += Math.Clamp(targetSpeed - player.Speed, -6f * dt, 4f * dt);
        player.Pos += player.Forward * player.Speed * dt;
        world.Update(dt);
    }
    else
    {
        resultTime += dt; world.Update(dt);
        if (resultTime > 1.5f && (window.KeyPressed.Contains(SDL.Keycode.R) || window.PointerEvents.Any(e => e.Kind == PointerKind.Down)))
        { menu.OpenLevels(); window.PointerEvents.Clear(); window.KeyPressed.Clear(); resultTime = 0; continue; }
        if (resultTime < dt * 2) window.SetTitle(world.Victory ? "Battleship - VICTORIA (toca para continuar)" : "Battleship - DERROTA (toca para continuar)");
    }

    // Camera: tactical top-down, or a low chase view behind the player's torpedo / missile
    zoom = Math.Clamp(zoom * hud.PinchZoom - window.WheelDelta * 3f, lineupKind >= 0 ? 20f : 30f, 160f); window.WheelDelta = 0;
    float k2 = 1f - MathF.Exp(-7f * dt);
    bool chasing = chase != null && !chase.Dead && chaseTimer > 0 && !over;
    chaseTimer -= dt;
    Vector3 wantTarget; float wantDist, wantPitch, wantYaw;
    if (world.Plane is { } pl && !over)
    {
        var f = pl.Forward;
        wantTarget = pl.Pos + f * 6f - new Vector3(0, 6f, 0); wantDist = 24f; wantPitch = 30f;
        wantYaw = MathF.Atan2(-f.X, -f.Z) * 180f / MathF.PI;
        cam.Target = Vector3.Lerp(cam.Target, wantTarget, MathF.Min(1f, k2 * 1.6f));
        cam.Distance += (wantDist - cam.Distance) * k2; cam.PitchDeg += (wantPitch - cam.PitchDeg) * k2;
        cam.YawDeg += WrapPi((wantYaw - cam.YawDeg) * MathF.PI / 180f) * 180f / MathF.PI * MathF.Min(1f, 3.2f * dt);
    }
    else if (chasing)
    {
        var d = chase!.Dir; bool tor = chase.Kind == ProjKind.Torpedo;
        wantTarget = chase.Pos + new Vector3(0, tor ? 1.5f : 0.5f, 0);
        wantDist = tor ? 15f : 13f; wantPitch = tor ? 24f : 18f;
        wantYaw = MathF.Atan2(-d.X, -d.Z) * 180f / MathF.PI;
    }
    else
    {
        // Tactical view: frame the player's flagship and the enemy flagship together so you can always see what you are shooting at
        var focus = player.Pos; float fit = 0f;
        if (world.EnemyFlagship is { Dead: false } en) { var dv = en.Pos - player.Pos; focus = player.Pos + dv * 0.5f; fit = dv.Length() * 1.05f + 24f; }
        wantTarget = new Vector3(focus.X, 0, focus.Y); wantDist = Math.Clamp(Math.Max(zoom, fit), 30f, 190f); wantPitch = 62f; wantYaw = 0f;
    }
    if (!(world.Plane != null && !over))
    {
        float rate = chasing ? k2 : k2 * 0.6f;
        cam.Target = Vector3.Lerp(cam.Target, wantTarget, chasing ? MathF.Min(1f, k2 * 2f) : rate);
        cam.Distance += (wantDist - cam.Distance) * rate;
        cam.PitchDeg += (wantPitch - cam.PitchDeg) * rate;
        cam.YawDeg += WrapPi((wantYaw - cam.YawDeg) * MathF.PI / 180f) * 180f / MathF.PI * rate;
    }

    mesh.Data.Clear();
    instances.Clear(); batches.Clear();
    foreach (var s in world.Ships)
    {
        var shipModel = s == world.EnemyFlagship && carrierModel != null ? carrierModel : cruiserModel;
        float baseLen = shipModel == carrierModel ? 28f : 14f;
        if (shipModel != null)
        {
            int first = instances.Count / Renderer.InstanceFloats;
            float bob = MathF.Sin(t * 1.3f + s.Bob) * 0.08f, roll = MathF.Sin(t * 0.9f + s.Bob * 2f) * 0.03f;
            instances.AddRange([s.Pos.X, bob - s.Sink * 5f, s.Pos.Y, s.Heading, s.Length / baseLen, MathF.Min(1f, s.Flash * 6f) * 0.5f, -s.Sink * 0.35f, roll + s.Sink * 0.7f]);
            batches.Add(new ModelBatch(shipModel, first, 1));
        }
        else ShipModels.Build(mesh, s, t);
    }
    var sg0 = cam.Build(t, h == 0 ? 1f : (float)w / h);
    particles.Clear(); particles.CamRight = new Vector3(sg0.CamRight.X, sg0.CamRight.Y, sg0.CamRight.Z); particles.CamUp = new Vector3(sg0.CamUp.X, sg0.CamUp.Y, sg0.CamUp.Z);
    if (jetModel != null && world.Plane is { } jp)
    {
        int first = instances.Count / Renderer.InstanceFloats;
        instances.AddRange([jp.Pos.X, jp.Pos.Y, jp.Pos.Z, jp.Heading, 1f, 40f + jp.Style, 0f, jp.Roll]);   // slot 5 = munition code (kind*20 + style) for the shader variants
        batches.Add(new ModelBatch(jetModel, first, 1));
    }
    if (torpedoModel != null)
    {
        int first = instances.Count / Renderer.InstanceFloats, n = 0;
        foreach (var pr in world.Projectiles)
            if (pr.Kind == ProjKind.Torpedo && !pr.Dead) { instances.AddRange([pr.Pos.X, pr.Pos.Y, pr.Pos.Z, MathF.Atan2(pr.Dir.X, pr.Dir.Z), 1f, (float)pr.Style, 0f, t * 6f]); n++; }
        if (n > 0) batches.Add(new ModelBatch(torpedoModel, first, n));
    }
    if (missileModel != null)
    {
        int first = instances.Count / Renderer.InstanceFloats, n = 0;
        foreach (var pr in world.Projectiles)
            if (pr.Kind == ProjKind.Missile && !pr.Dead) { instances.AddRange([pr.Pos.X, pr.Pos.Y, pr.Pos.Z, MathF.Atan2(pr.Dir.X, pr.Dir.Z), 1f, 20f + pr.Style, 0f, t * 8f]); n++; }
        if (n > 0) batches.Add(new ModelBatch(missileModel, first, n));
    }
    if (lineupKind >= 0)   // debug: a 5x4 grid of the 20 shader looks of one munition kind, hovering over the flagship (BATTLESHIP_LINEUP=0 torpedo, 1 missile, 2 jet)
    {
        var lm = lineupKind == 0 ? torpedoModel : lineupKind == 1 ? missileModel : jetModel;
        if (lm != null)
        {
            int first = instances.Count / Renderer.InstanceFloats;
            for (int i = 0; i < 20; i++) instances.AddRange([player.Pos.X + (i % 5 - 2) * 9f, 4f, player.Pos.Y + (i / 5 - 1.5f) * 8f, 0.6f, lineupKind == 2 ? 0.8f : 3.2f, lineupKind * 20f + i, 0f, t * 0.8f]);
            batches.Add(new ModelBatch(lm, first, 20));
        }
    }
    Fx.Build(mesh, world, t, particles);
    particles.Flatten(particleData, particleCounts);
    renderer.SetParticles(CollectionsMarshal.AsSpan(particleData), particleCounts);
    // audio: react to new projectiles / effects, then keep the beds running
    {
        var right = new Vector3(sg0.CamRight.X, sg0.CamRight.Y, sg0.CamRight.Z); var pp = new Vector3(player.Pos.X, 0, player.Pos.Y);
        float Gain(Vector3 at) => Math.Clamp(1.25f - Vector3.Distance(at, pp) / 230f, 0.12f, 1f);
        float Pan(Vector3 at) => Math.Clamp(Vector3.Dot(at - cam.Target, right) / 70f, -1f, 1f);
        gunCool -= dt;
        foreach (var pr in world.Projectiles)
        {
            if (!seenProj.Add(pr) || pr.Dead) continue;
            float g = Gain(pr.Pos), pn = Pan(pr.Pos), rp = 0.92f + Random.Shared.NextSingle() * 0.16f;
            switch (pr.Kind)
            {
                case ProjKind.Shell: audio.Play("cannon", g, pn, rp); break;
                case ProjKind.Torpedo: audio.Play("torpedo", g, pn, rp); break;
                case ProjKind.Missile: audio.Play("missile", g, pn, rp); break;
                case ProjKind.Bomb: audio.Play("bomb", g, pn, rp); break;
                case ProjKind.Bullet: if (gunCool <= 0) { audio.Play("gun", g * 0.8f, pn, rp); gunCool = 0.06f; } break;
            }
        }
        foreach (var ef in world.Effects)
        {
            if (!seenFx.Add(ef)) continue;
            float g = Gain(ef.Pos) * Math.Clamp(ef.Size / 6f, 0.5f, 1.2f), pn = Pan(ef.Pos), rp = 0.9f + Random.Shared.NextSingle() * 0.2f;
            audio.Play(ef.Kind == FxKind.Explosion ? "explosion" : "splash", g, pn, rp);
        }
        if (seenProj.Count > 600) seenProj.IntersectWith(world.Projectiles);
        if (seenFx.Count > 600) seenFx.IntersectWith(world.Effects);
        foreach (var f in hud.Fired) if (f == AbilityKind.Aircraft) audio.Play("launch");
        if (over && !resultPlayed) { resultPlayed = true; audio.Play(world.Victory ? "win" : "lose"); if (world.Score > Quality.Best) { Quality.Best = world.Score; Quality.Save(menu); }
            if (world.Victory) { Profile.Unlocked = Math.Max(Profile.Unlocked, Math.Min(Profile.Levels, world.Level + 1)); Profile.BestScore[world.Level] = Math.Max(Profile.BestScore[world.Level], world.Score); }
            Profile.Save(); }
        if (world.PickupCount != lastPickups) { lastPickups = world.PickupCount; audio.Play("confirm"); }
        if (world.Wave != lastWave) { lastWave = world.Wave; if (world.Wave > 1) audio.Play("win", 0.5f); }
        audio.Loop("ocean", 0.5f);
        audio.Loop("engine", paused ? 0.1f : Math.Clamp(MathF.Abs(player.Speed) / player.MaxSpeed, 0.1f, 1f) * 0.45f, 0.8f + MathF.Abs(player.Speed) / player.MaxSpeed * 0.4f);
        audio.Loop("jet", piloting && !paused ? 0.55f : 0f, 0.9f + stick.Length() * 0.2f);
        audio.Update();
    }
    ui.Clear();
    if (!(menu.Open && menu.Screen is MenuScreen.Title or MenuScreen.Levels or MenuScreen.Armory))
    {
        hud.Build(ui, player.Loadout, player.Hp / player.MaxHp, world.EnemyFlagship is { } ef ? ef.Hp / ef.MaxHp : 0f, t, world.Plane);
        hud.BuildMinimap(ui, world);
        hud.BuildStatus(ui, world, t);
        if (over) hud.BuildResult(ui, world.Victory, t, world.Score, Quality.Best, world.MoneyEarned, world.Level);
    }
    if (menu.Open) menu.Build(ui, t);
    var sg = cam.Build(t, h == 0 ? 1f : (float)w / h);
    if (ultT >= 0)
    {
        float dur = UltimateRegistry.Duration(ultKind);
        ultT += dt;
        if (ultT >= dur) { ultT = -1; renderer.ActiveUltimate = -1; }
        else
        {
            if (chase != null && !chase.Dead && ultKind != AbilityKind.Aircraft) ultWorld = chase.Pos;
            var rel = ultWorld - new Vector3(sg.CamPos.X, sg.CamPos.Y, sg.CamPos.Z);
            float zf = Vector3.Dot(rel, new Vector3(sg.CamFwd.X, sg.CamFwd.Y, sg.CamFwd.Z));
            float asp = sg.Proj.Y, th = sg.Proj.X;
            float sx = zf > 0.1f ? Vector3.Dot(rel, new Vector3(sg.CamRight.X, sg.CamRight.Y, sg.CamRight.Z)) / (zf * th * asp) : 0f;
            float sy = zf > 0.1f ? Vector3.Dot(rel, new Vector3(sg.CamUp.X, sg.CamUp.Y, sg.CamUp.Z)) / (zf * th) : 0f;
            var acc = UltimateRegistry.Accent(ultKind);
            sg.Ult0 = new Vector4(ultT / dur, 1f, ultSeed, ultT);
            sg.Ult1 = new Vector4(Math.Clamp(0.5f + 0.5f * sx, 0.05f, 0.95f), Math.Clamp(0.5f - 0.5f * sy, 0.05f, 0.95f), 0.8f, 0.6f);
            sg.Ult2 = new Vector4(acc.X, acc.Y, acc.Z, (float)ultKind);
            renderer.ActiveUltimate = ultIds[ultKind];
        }
    }
    {
        int si = 0; Array.Clear(renderer.Shadows);
        foreach (var sh in world.Ships)
        {
            if (si >= 7 || sh.Dead) continue;
            float k = 1f - sh.Sink, hh = sh.Length * 0.12f;
            renderer.Shadows[si * 2] = new Vector4(sh.Pos.X + 0.45f * hh, sh.Pos.Y + 0.5f * hh, MathF.Sin(sh.Heading), MathF.Cos(sh.Heading));
            renderer.Shadows[si * 2 + 1] = new Vector4(sh.Length * 0.55f, sh.Beam * 0.8f, 0.9f * k, 0);
            si++;
        }
        if (world.Plane is { Dead: false } shPl)
        {
            float hgt = MathF.Max(0.5f, shPl.Pos.Y);
            renderer.Shadows[si * 2] = new Vector4(shPl.Pos.X + 0.45f * hgt, shPl.Pos.Z + 0.5f * hgt, MathF.Sin(shPl.Heading), MathF.Cos(shPl.Heading));
            renderer.Shadows[si * 2 + 1] = new Vector4(3.2f, 3.8f, MathF.Max(0.2f, 0.8f - hgt * 0.012f), 0);
        }
    }
    renderer.Draw(sg, CollectionsMarshal.AsSpan(mesh.Data), CollectionsMarshal.AsSpan(ui), CollectionsMarshal.AsSpan(batches), CollectionsMarshal.AsSpan(instances));
}

Quality.Save(menu); Profile.Save();
return 0;
