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


namespace Battleship.App;

/// <summary>The whole game: platform entry points (desktop Entry.cs, the iOS app) call <see cref="Run"/> with their own window.</summary>
public static class GameMain
{
    public static int Run(Func<GameWindow> makeWindow, Func<GameWindow, IGpuRenderer>? makeRenderer = null, Action<Func<bool>, Func<bool>, Action>? frameDriver = null)
    {
    if (Environment.GetEnvironmentVariable("BATTLESHIP_BAKE") != null) return BakeSeaAndExit();
    if (Environment.GetEnvironmentVariable("BATTLESHIP_SELFTEST") is { } dumpDir)
    {
        Directory.CreateDirectory(dumpDir);
        int bad = 0;
        foreach (var (name, set) in new[] { ("torpedo", UltimateRegistry.Torpedo()), ("missile", UltimateRegistry.Missile()), ("aircraft", UltimateRegistry.Aircraft()), ("icbm", UltimateRegistry.Icbm()) })
        {
            int distinct = set.Select(Convert.ToHexString).Distinct().Count();
            Console.WriteLine($"{name}: {set.Count} layers, {distinct} distinct");
            if (set.Count < 10 || distinct != set.Count) bad++;
            File.WriteAllBytes(Path.Combine(dumpDir, "ultvertex.spv"), UltimateRegistry.Vertex());
            for (int i = 0; i < set.Count; i++) File.WriteAllBytes(Path.Combine(dumpDir, $"{name}{i}.spv"), set[i]);
        }
        return bad;
    }
    var window = makeWindow();
    IGpuRenderer renderer = makeRenderer?.Invoke(window) ?? new Renderer(window.GetVulkanInstanceExtensions(), window.CreateSurface, window.DestroySurface, () => window.PixelSize,
        new Ocean().ToSpirV(), new ShipToon().ToSpirV(), new UiSdf().ToSpirV(), new ShipPbr().ToSpirV());

    // Mobile tiers load reduced copies (assets/models/mobile, made with gltfpack from the full-HD originals) and smaller textures.
    Quality.Load(new Menu());
    static string? ModelPath(string name)
    {
        if ((Quality.Level != QualityLevel.High || OperatingSystem.IsIOS() || OperatingSystem.IsAndroid()) && FindAsset($"models/mobile/{name}.glb") is { } m) return m;   // phones only ship the reduced models, whatever the tier
        if (Environment.GetEnvironmentVariable("BATTLESHIP_FULLHD") == null && FindAsset($"models/high/{name}.glb") is { } h) return h;   // High tier: ~12% of the triangles, full textures (the 150 MB originals run at ~30 fps)
        return FindAsset($"models/{name}.glb");
    }
    static ModelLoadOptions Opts(ModelLoadOptions o) => Quality.Level == QualityLevel.Low ? o with { MaxAlbedo = 1024, MaxDataMap = 512 } : Quality.Level == QualityLevel.Medium || OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() ? o with { MaxAlbedo = 2048, MaxDataMap = 1024 } : o;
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
    // Kept out of the (huge) main method on purpose: Mono's arm64 AOT cannot encode some SIMD stack offsets once a method has too many locals.
    static int BakeSeaAndExit()
    {
        var path = Environment.GetEnvironmentVariable("BATTLESHIP_BAKE")!; var sw = Stopwatch.StartNew();
        SeaBake.Bake().Save(path); Console.WriteLine($"sea bake written to {path} in {sw.ElapsedMilliseconds} ms"); return 0;
    }
    static void InitSea(IGpuRenderer r)
    {
        // precomputed sea lighting: load the baked tiles + probe (or bake once if the asset is missing)
        var path = FindAsset("fx/sea_bake.bin");
        var bake = (path != null ? SeaBake.Load(path) : null) ?? SeaBake.Bake();
        r.InitBakedSea(bake, new Battleship.Shaders.OceanBakedC().ToSpirV());
    }
    static void SetStrikeUniforms(ref Battleship.Render.SceneGlobals sg, in IcbmFrame cf, IcbmRun run)
    {
        // the sea's reaction to the strike: incoming warhead position, time to/since impact, sea-phase flag, ground zero
        sg.Cin2 = new Vector4(cf.MissilePos.X, cf.MissilePos.Y, cf.MissilePos.Z, run.T - IcbmRun.ImpactT);
        sg.Cin3 = new Vector4(cf.MissileDir.X, cf.MissileDir.Y, cf.MissileDir.Z, cf.Space ? 0f : 1f);
        sg.Ult2 = new Vector4(run.Target.X, run.Target.Y, 0f, 0f);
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
    // Tiers 16-19 of every munition kind have their own Tripo model (assets/models/<base>_<tier>.glb); other tiers re-use the base model with a shader look.
    var tierModels = new Dictionary<(int, int), GpuModel?>();
    GpuModel? TierModel(int kind, int style)
    {
        var baseModel = kind == 0 ? torpedoModel : kind == 1 ? missileModel : jetModel;
        if (style < 16) return baseModel;
        if (tierModels.TryGetValue((kind, style), out var cached)) return cached ?? baseModel;
        string name = (kind == 0 ? "torpedo" : kind == 1 ? "missile" : "jet") + "_" + style; GpuModel? m = null;
        if (ModelPath(name) is { } path)
        {
            var o = kind == 0 ? new ModelLoadOptions { TargetLength = 5.5f, NarrowEndForward = false, DraftFraction = 0.5f } : kind == 1 ? new ModelLoadOptions { TargetLength = 4.2f, NarrowEndForward = true, DraftFraction = 0.5f } : new ModelLoadOptions { TargetLength = 9f, NarrowEndForward = true, DraftFraction = 0.5f };
            if (kind == 0 && style == 19) o = o with { ExtraYaw = MathF.PI };   // Apocalipsis exports tail-first; the headless check (tests/Battleship.ModelCheck) shows its fins at +Z
            try { m = renderer.UploadModel(GlbLoader.LoadCached(path, Opts(o))); } catch (Exception e) { Console.WriteLine($"{name}: {e.Message}"); }
        }
        tierModels[(kind, style)] = m; return m ?? baseModel;
    }
    // warm the models this run will need (equipped tiers + the enemy tier of the selected level) so the first shot does not hitch
    void PreloadTierModels(int level) { for (int k = 0; k < 3; k++) { TierModel(k, Profile.Equipped[k]); TierModel(k, Math.Min(19, level - 1)); } }
    var ultIds = new Dictionary<AbilityKind, int>
    {
        [AbilityKind.Torpedo] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Torpedo()),
        [AbilityKind.Missile] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Missile()),
        [AbilityKind.Aircraft] = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.Aircraft()),
    };
    bool icbmLight = Quality.Level == QualityLevel.Low || OperatingSystem.IsIOS() || OperatingSystem.IsAndroid();
    int icbmId = renderer.AddUltimate(UltimateRegistry.Vertex(), Quality.Level == QualityLevel.Low || OperatingSystem.IsIOS() || OperatingSystem.IsAndroid() ? UltimateRegistry.IcbmLight() : UltimateRegistry.Icbm()), icbmBackdropId = renderer.AddUltimate(UltimateRegistry.Vertex(), UltimateRegistry.IcbmBackdrop());
    GpuModel? icbmModel = null, satModel = null;
    if (ModelPath("icbm") is { } icbmPath) icbmModel = renderer.UploadModel(GlbLoader.LoadCached(icbmPath, Opts(new ModelLoadOptions { TargetLength = 10f, NarrowEndForward = true, DraftFraction = 0.5f })));
    if (ModelPath("satellite") is { } satPath) satModel = renderer.UploadModel(GlbLoader.LoadCached(satPath, Opts(new ModelLoadOptions { TargetLength = 26f, NarrowEndForward = false, AlignLongAxisToZ = false, DraftFraction = 0.5f })));
    int icbmSfx = 0; float choirG = 0; bool choirOn = false; float icbmAutoAt = float.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_ICBM"), out var ia) ? ia : -1f; float icbmStartT = float.TryParse(Environment.GetEnvironmentVariable("BATTLESHIP_ICBM_T"), out var ist) ? ist : 0f;
    var snapAt = (Environment.GetEnvironmentVariable("BATTLESHIP_SNAP") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToList(); int snapN = 0;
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
    var swAudio = System.Diagnostics.Stopwatch.StartNew();
    var audio = new Audio();
    if (Environment.GetEnvironmentVariable("BATTLESHIP_PERF") != null) Console.WriteLine($"startup: audio synthesis {swAudio.ElapsedMilliseconds} ms");
    if (FindAsset("audio/cinematic_bg.wav") is { } bgMusic) audio.LoadMusic(bgMusic); else audio.SynthChoir();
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
    renderer.InitBloomCompute(new Battleship.Shaders.BloomDownC().ToSpirV(), new Battleship.Shaders.BloomBlurHC().ToSpirV(), new Battleship.Shaders.BloomBlurVC().ToSpirV(), new Battleship.Shaders.BloomCompositeC().ToSpirV());
    renderer.InitOceanCompute(new Battleship.Shaders.OceanC().ToSpirV(), new Battleship.Shaders.OceanBlit().ToSpirV());
    renderer.InitBackdropCompute(new Battleship.Shaders.Ultimates.IcbmBackdropC().ToSpirV(), new Battleship.Shaders.Ultimates.IcbmBackdropBlit().ToSpirV());
    InitSea(renderer);
    renderer.InitUiAtlas(ParticleAtlas.BuildIcons([FindAsset("ui/icon_cruiser.png"), FindAsset("ui/icon_torpedo.png"), FindAsset("ui/icon_missile.png"), FindAsset("ui/icon_jet.png")]));
    var particles = new ParticleBatch(); var particleData = new List<float>(); var particleCounts = new int[10];
    var instances = new List<float>();
    var batches = new List<ModelBatch>();

    var world = World.CreateDefault(1, menu.SelectedLevel);
    PreloadTierModels(menu.SelectedLevel);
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

    static Vector3 V3(Vector4 v) => new(v.X, v.Y, v.Z);
    static float WrapPi(float a) { while (a > MathF.PI) a -= MathF.Tau; while (a < -MathF.PI) a += MathF.Tau; return a; }

    long pfLoop = 0, pfAudio = 0, pfDraw = 0, pfCpu = 0; int pfN = 0;
    bool FrameStep()
    {
        pfLoop = System.Diagnostics.Stopwatch.GetTimestamp();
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
            return true;
        }
        float t = (float)sw.Elapsed.TotalSeconds, rawDt = t - last, dt = Math.Min(rawDt, 0.05f); last = t;
        var (w, h) = window.PixelSize;
        var player = world.Player;
        hud.Layout(w, h);
        audio.Master = menu.Volume; renderer.BloomEnabled = menu.Bloom; Quality.Tick(rawDt); renderer.RenderScale = Quality.RenderScale;
        if (perfOn) { perfSum += dt; perfMax = Math.Max(perfMax, rawDt); perfN++; if ((int)t / 2 != perfT) { perfT = (int)t / 2; { double k = 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(pfN, 1); Console.WriteLine($"perf-ms: cpu {pfCpu * k:0.0} (audio {pfAudio * k:0.0}) draw {pfDraw * k:0.0}"); pfCpu = pfAudio = pfDraw = 0; pfN = 0; } Console.WriteLine($"perf: {perfN / Math.Max(perfSum, 1e-3f):0.0} fps avg, worst {perfMax * 1000f:0.0} ms, quality {Quality.Label} scale {Quality.RenderScale:0.00} bloom {menu.Bloom}"); perfSum = perfMax = 0; perfN = 0; } }
        if (window.KeyPressed.Contains(SDL.Keycode.Escape))
        { if (!menu.Open) { menu.OpenPause(); audio.Play("click"); } else if (menu.Screen == MenuScreen.Pause) { menu.Open = false; audio.Play("click"); } }
        if (menu.Open)
        {
            var act = menu.Update(window.PointerEvents, w, h, window.WheelDelta);
            if (act is MenuAction.Back or MenuAction.Play or MenuAction.Resume or MenuAction.Restart) Quality.Save(menu);
            if (act != MenuAction.None) audio.Play(act is MenuAction.Play or MenuAction.Bought ? "confirm" : act == MenuAction.Denied ? "lose" : "click", act == MenuAction.Denied ? 0.35f : 1f);
            if (act is MenuAction.Play or MenuAction.Restart) { world = World.CreateDefault(Environment.TickCount, menu.SelectedLevel); PreloadTierModels(menu.SelectedLevel); resultTime = 0; chase = null; resultPlayed = false; lastWave = 1; lastPickups = 0; seenProj.Clear(); seenFx.Clear(); window.SetTitle("Battleship"); window.PointerEvents.Clear(); window.KeyPressed.Clear(); return true; }
            if (act == MenuAction.Quit) window.ShouldClose = true;
            window.PointerEvents.Clear(); window.KeyPressed.Clear(); window.Down.Clear();
        }
        bool paused = menu.Open;
        Profile.Bank(world);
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

        if (!paused && !piloting && (hud.IcbmPressed || window.KeyPressed.Contains(SDL.Keycode.I) || (icbmAutoAt >= 0 && t > icbmAutoAt))) { icbmAutoAt = -1f; if (world.LaunchIcbm(!world.IcbmReady)) { world.Icbm!.T = icbmStartT; icbmSfx = 0; ultT = -1; renderer.ActiveUltimate = -1; chase = null; } }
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
            { menu.OpenLevels(); window.PointerEvents.Clear(); window.KeyPressed.Clear(); resultTime = 0; return true; }
            if (resultTime < dt * 2) window.SetTitle(Loc.T(world.Victory ? "Battleship - VICTORIA (toca para continuar)" : "Battleship - DERROTA (toca para continuar)"));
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

        IcbmFrame? cin = world.Icbm is { Done: false } run0 ? run0.Frame(run0.T) : null;
        float aspect = h == 0 ? 1f : (float)w / h;
        Battleship.Render.SceneGlobals BuildCam()
        {
            if (cin is not { } cf) return cam.Build(t, aspect);
            var sh = new Vector3(MathF.Sin(t * 53f), MathF.Sin(t * 67f + 1f), MathF.Sin(t * 41f + 2f)) * cf.Shake * 0.6f;
            return Camera.BuildLookAt(cf.CamPos + sh, cf.CamLook + sh * 0.5f, cf.Fov, cf.Roll, t, aspect, cf.Space ? 4000f : 600f);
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
        var sg0 = BuildCam();
        particles.Clear(); particles.CamRight = new Vector3(sg0.CamRight.X, sg0.CamRight.Y, sg0.CamRight.Z); particles.CamUp = new Vector3(sg0.CamUp.X, sg0.CamUp.Y, sg0.CamUp.Z);
        if (jetModel != null && world.Plane is { } jp)
        {
            int first = instances.Count / Renderer.InstanceFloats;
            instances.AddRange([jp.Pos.X, jp.Pos.Y, jp.Pos.Z, jp.Heading, 1f, 40f + jp.Style, 0f, jp.Roll]);   // slot 5 = munition code (kind*20 + style) for the shader variants
            batches.Add(new ModelBatch(TierModel(2, jp.Style) ?? jetModel, first, 1));
        }
        // projectiles are batched per model (tiers 16-19 each have their own mesh)
        void AddProjectiles(ProjKind pk, int kind, float spin)
        {
            var baseM = kind == 0 ? torpedoModel : missileModel; if (baseM == null) return;
            var seen = new List<GpuModel>();
            foreach (var pr in world.Projectiles)
            {
                if (pr.Kind != pk || pr.Dead) continue;
                var m = TierModel(kind, pr.Style) ?? baseM; if (seen.Contains(m)) continue; seen.Add(m);
                int first = instances.Count / Renderer.InstanceFloats, n = 0;
                foreach (var q in world.Projectiles)
                    if (q.Kind == pk && !q.Dead && (TierModel(kind, q.Style) ?? baseM) == m) { instances.AddRange([q.Pos.X, q.Pos.Y, q.Pos.Z, MathF.Atan2(q.Dir.X, q.Dir.Z), 1f, kind * 20f + q.Style, 0f, t * spin]); n++; }
                if (n > 0) batches.Add(new ModelBatch(m, first, n));
            }
        }
        AddProjectiles(ProjKind.Torpedo, 0, 6f); AddProjectiles(ProjKind.Missile, 1, 8f);
        if (lineupKind >= 0)   // debug: a 5x4 grid of the 20 looks of one munition kind, hovering over the flagship (BATTLESHIP_LINEUP=0 torpedo, 1 missile, 2 jet)
        {
            for (int i = 0; i < 20; i++)
            {
                var lm = TierModel(lineupKind, i);
                if (lm == null) continue;
                int first = instances.Count / Renderer.InstanceFloats;
                instances.AddRange([player.Pos.X + (i % 5 - 2) * 9f, 4f, player.Pos.Y + (i / 5 - 1.5f) * 8f, 0.6f, lineupKind == 2 ? 0.8f : 3.2f, lineupKind * 20f + i, 0f, t * 0.8f]);
                batches.Add(new ModelBatch(lm, first, 1));
            }
        }
        if (cin is { } cf2)
        {
            var run = world.Icbm!;
            if (cf2.Space) { instances.Clear(); batches.Clear(); mesh.Data.Clear(); }
            else Fx.Build(mesh, world, t, particles);
            if (cf2.Space && satModel != null) { int first = instances.Count / Renderer.InstanceFloats; instances.AddRange([cf2.SatPos.X, cf2.SatPos.Y, cf2.SatPos.Z, cf2.SatYaw, 1f, 100f, 0f, 0f]); batches.Add(new ModelBatch(satModel, first, 1)); }
            if (cf2.MissileVisible)
            {
                float myaw = MathF.Atan2(cf2.MissileDir.X, cf2.MissileDir.Z), mpitch = -MathF.Asin(Math.Clamp(cf2.MissileDir.Y, -1f, 1f));
                if (icbmModel != null) { int first = instances.Count / Renderer.InstanceFloats; instances.AddRange([cf2.MissilePos.X, cf2.MissilePos.Y, cf2.MissilePos.Z, myaw, cf2.MissileScale, 80f + Math.Clamp(cf2.Heat, 0f, 0.98f), mpitch, t * 1.2f]); batches.Add(new ModelBatch(icbmModel, first, 1)); }
                else { mesh.Transform = Matrix4x4.CreateScale(cf2.MissileScale) * Matrix4x4.CreateWorld(cf2.MissilePos, -cf2.MissileDir, Vector3.UnitY); mesh.Box(Vector3.Zero, new(1.2f, 1.2f, 10f), new(0.8f, 0.8f, 0.82f)); mesh.Box(new(0, 0, 5.5f), new(0.9f, 0.9f, 1.6f), new(1f, 0.3f, 0.2f)); mesh.Transform = Matrix4x4.Identity; }
            }
            if (cf2.Space && satModel == null) { mesh.Transform = Matrix4x4.CreateRotationY(cf2.SatYaw); mesh.Box(Vector3.Zero, new(5f, 5f, 24f), new(0.75f, 0.75f, 0.8f)); mesh.Box(Vector3.Zero, new(40f, 0.3f, 8f), new(0.1f, 0.2f, 0.5f)); mesh.Transform = Matrix4x4.Identity; }
            IcbmFx.Cinematic(particles, run, cf2, t);
            void Sfx(int bit, float at, string name, float g = 1f, float pitch = 1f) { if ((icbmSfx & bit) == 0 && run.T >= at) { icbmSfx |= bit; audio.Play(name, g, 0f, pitch); } }
            Sfx(1, 5.0f, "icbm_alarm"); Sfx(2, 6.3f, "icbm_cold"); Sfx(4, IcbmRun.Ignition, "icbm_roar"); Sfx(8, IcbmRun.Boost - 0.2f, "icbm_reentry"); Sfx(16, IcbmRun.ImpactT - 3.55f, "icbm_riser", 0.9f); if ((icbmSfx & 32) == 0 && run.T >= IcbmRun.ImpactT) { icbmSfx |= 32; audio.Play("nuke", 1f, 0f, 1f, true); }
        }
        else Fx.Build(mesh, world, t, particles);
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
                Profile.CompleteLevel(world); }
            if (world.PickupCount != lastPickups) { lastPickups = world.PickupCount; audio.Play("confirm"); }
            if (world.Wave != lastWave) { lastWave = world.Wave; if (world.Wave > 1) audio.Play("win", 0.5f); }
            {
                var ir = world.IcbmActive ? world.Icbm : null; float rt = ir?.T ?? -1f;
                choirG += ((ir != null ? 0.9f : 0f) - choirG) * Math.Min(1f, dt * (ir != null ? 0.7f : 0.9f));
                if (choirG > 0.01f && !choirOn) { audio.Restart("choir"); choirOn = true; } else if (choirG <= 0.01f) choirOn = false;
                audio.Loop("choir", choirG);
                // the world falls dead silent for half a second before the blast, then rings back in after it
                float duck = 1f; float si = IcbmRun.ImpactT;
                if (ir != null) { if (rt >= si - 0.55f && rt < si) duck = 0f; else if (rt >= si) duck = 0.2f + 0.8f * Math.Clamp((rt - si) / 6f, 0f, 1f); }
                audio.Duck = duck; audio.Cinematic = ir != null;
            }
            audio.Loop("ocean", 0.5f);
            audio.Loop("engine", paused ? 0.1f : Math.Clamp(MathF.Abs(player.Speed) / player.MaxSpeed, 0.1f, 1f) * 0.45f, 0.8f + MathF.Abs(player.Speed) / player.MaxSpeed * 0.4f);
            audio.Loop("jet", piloting && !paused ? 0.55f : 0f, 0.9f + stick.Length() * 0.2f);
            { long a0 = System.Diagnostics.Stopwatch.GetTimestamp(); audio.Update(); pfAudio += System.Diagnostics.Stopwatch.GetTimestamp() - a0; }
        }
        ui.Clear();
        if (!(menu.Open && menu.Screen is MenuScreen.Title or MenuScreen.Levels or MenuScreen.Armory))
        {
            if (cin is { } cf3) hud.BuildTelemetry(ui, cf3, world.Icbm!.T, t);
            else {
            hud.Build(ui, player.Loadout, player.Hp / player.MaxHp, world.EnemyFlagship is { } ef ? ef.Hp / ef.MaxHp : 0f, t, world.Plane);
            hud.BuildMinimap(ui, world);
            hud.BuildStatus(ui, world, t);
            hud.BuildIcbm(ui, world, t);
            }
            if (over) hud.BuildResult(ui, world.Victory, t, world.Score, Quality.Best, world.MoneyEarned, world.Level);
        }
        if (menu.Open) menu.Build(ui, t);
        var sg = BuildCam();
        if (ultT >= 0)
        {
            float dur = UltimateRegistry.Duration(ultKind);
            ultT += dt;
            if (ultT >= dur) { ultT = -1; renderer.ActiveUltimate = -1; }
            else
            {
                if (chase != null && !chase.Dead && ultKind != AbilityKind.Aircraft) ultWorld = chase.Pos;
                var rel = ultWorld - V3(sg.CamPos);
                float zf = Vector3.Dot(rel, V3(sg.CamFwd));
                float asp = sg.Proj.Y, th = sg.Proj.X;
                float sx = zf > 0.1f ? Vector3.Dot(rel, V3(sg.CamRight)) / (zf * th * asp) : 0f;
                float sy = zf > 0.1f ? Vector3.Dot(rel, V3(sg.CamUp)) / (zf * th) : 0f;
                var acc = UltimateRegistry.Accent(ultKind);
                sg.Ult0 = new Vector4(ultT / dur, 1f, ultSeed, ultT);
                sg.Ult1 = new Vector4(Math.Clamp(0.5f + 0.5f * sx, 0.05f, 0.95f), Math.Clamp(0.5f - 0.5f * sy, 0.05f, 0.95f), 0.8f, 0.6f);
                sg.Ult2 = new Vector4(acc.X, acc.Y, acc.Z, (float)ultKind);
                renderer.ActiveUltimate = ultIds[ultKind];
            }
        }
        if (cin is { } cf4)
        {
            var run = world.Icbm!; ultT = -1;
            var cp = V3(sg.CamPos); var cr = V3(sg.CamRight); var cu = V3(sg.CamUp); var cfw = V3(sg.CamFwd);
            Vector2 Proj(Vector3 wp) { var rel = wp - cp; float zf = Vector3.Dot(rel, cfw); if (zf < 0.1f) return new(-9f, -9f); return new(0.5f + 0.5f * Vector3.Dot(rel, cr) / (zf * sg.Proj.X * sg.Proj.Y), 0.5f - 0.5f * Vector3.Dot(rel, cu) / (zf * sg.Proj.X)); }
            var mpos = Proj(cf4.MissilePos); var mnext = Proj(cf4.MissilePos + cf4.MissileDir); var dv = (mnext - mpos) * new Vector2(sg.Proj.Y, 1f);
            dv = dv.LengthSquared() > 1e-8f ? Vector2.Normalize(dv) : new(0, 1);
            var ip = cf4.Space ? mpos : Proj(new Vector3(run.Target.X, 2f, run.Target.Y));
            sg.Ult0 = new Vector4(run.T / IcbmRun.Total, 1f, run.Seed % 97, run.T);
            sg.Ult1 = new Vector4(mpos.X, mpos.Y, dv.X, dv.Y);
            sg.Cin0 = new Vector4(cf4.Space ? 1f : 0f, cf4.Thrust, cf4.Plasma, cf4.Flash);
            sg.Cin1 = new Vector4(IcbmRun.Sun, cf4.BayGlow);
            SetStrikeUniforms(ref sg, cf4, run);
            sg.Cin4 = new Vector4(cf4.Letterbox, cf4.Wipe, cf4.Reticle, cf4.Shock);
            sg.Cin5 = new Vector4(IcbmRun.EarthC, IcbmRun.SpaceR);
            sg.Cin6 = new Vector4(ip.X, ip.Y, cf4.Speed, 0f);
            renderer.ActiveUltimate = icbmId; renderer.ActiveBackdrop = cf4.Space ? icbmBackdropId : -1;
            // The director knows which overlays have anything to show right now; the GPU is not asked to evaluate (noise-heavy) layers whose strength is zero.
            bool thr = cf4.Thrust > 0.002f, plas = cf4.Plasma > 0.002f, bay = cf4.BayGlow > 0.002f, shk = cf4.Shock > 0.001f && cf4.Shock < 1f, wp = cf4.Wipe > 0.002f || cf4.Flash > 0.002f, ret = cf4.Reticle > 0.002f, lbx = cf4.Letterbox > 0.002f, spd = cf4.Speed > 0.002f;
            bool[] on = icbmLight ? [thr, plas, bay, shk, shk, wp, ret, lbx] : [true, thr, plas, spd, bay, shk, spd, shk, wp, ret, true, lbx];
            ulong lm = 0; for (int i = 0; i < on.Length; i++) if (on[i]) lm |= 1UL << i;
            renderer.LayerMask = lm;
        }
        else { renderer.ActiveBackdrop = -1; renderer.LayerMask = ulong.MaxValue; }
        renderer.BakedSea = cin is null;   // baked sea lighting everywhere except the strike cinematic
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
        if (snapAt.Count > 0 && t >= snapAt[0]) { snapAt.RemoveAt(0); renderer.SnapshotPath = $"/tmp/snap_{snapN++}_T{(world.Icbm?.T ?? 0f):0.0}.raw"; }
        { long d0 = System.Diagnostics.Stopwatch.GetTimestamp(); pfCpu += d0 - pfLoop; renderer.Draw(sg, CollectionsMarshal.AsSpan(mesh.Data), CollectionsMarshal.AsSpan(ui), CollectionsMarshal.AsSpan(batches), CollectionsMarshal.AsSpan(instances)); pfDraw += System.Diagnostics.Stopwatch.GetTimestamp() - d0; pfN++; }
        return true;
    }

    void Shutdown() { Quality.Save(menu); Profile.Save(); audio.Dispose(); renderer.Dispose(); window.Dispose(); }
    if (frameDriver != null) { frameDriver(FrameStep, () => window.ShouldClose, Shutdown); return 0; }   // browser: the page calls FrameStep from requestAnimationFrame, nothing may be disposed here
    while (!window.ShouldClose) FrameStep();
    Shutdown();


    return 0;

    }
}
