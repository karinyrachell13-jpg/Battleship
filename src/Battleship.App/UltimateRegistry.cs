using System.Numerics;
using Battleship.Game;
using Battleship.Shaders.Ultimates;
using YotsubaShader;

namespace Battleship.App;

/// <summary>Maps every non-cannon ability to its stack of shader layers (at least ten each).</summary>
public static class UltimateRegistry
{
    public static byte[] SpriteVertex() => new Battleship.Shaders.Sprites.SpriteVertex().ToSpirV();
    /// <summary>Index = Battleship.Game.PK kind.</summary>
    public static IReadOnlyList<byte[]> SpriteFragments() => [
        new Battleship.Shaders.Sprites.SpriteFireball().ToSpirV(), new Battleship.Shaders.Sprites.SpriteSmoke().ToSpirV(), new Battleship.Shaders.Sprites.SpriteSpark().ToSpirV(),
        new Battleship.Shaders.Sprites.SpriteFlash().ToSpirV(), new Battleship.Shaders.Sprites.SpriteShockRing().ToSpirV(), new Battleship.Shaders.Sprites.SpriteEmber().ToSpirV(),
        new Battleship.Shaders.Sprites.SpriteHeatHaze().ToSpirV(), new Battleship.Shaders.Sprites.SpriteSplashFoam().ToSpirV(), new Battleship.Shaders.Sprites.SpriteWaterColumn().ToSpirV(),
        new Battleship.Shaders.Sprites.SpriteScorch().ToSpirV()];

    public static byte[] Vertex() => new UltVertexShader().ToSpirV();

    public static IReadOnlyList<byte[]> Torpedo() => [
        new TorpedoAbyssVignette().ToSpirV(), new TorpedoCausticWeb().ToSpirV(), new TorpedoBubbleStream().ToSpirV(), new TorpedoSonarPing().ToSpirV(),
        new TorpedoWaterColumn().ToSpirV(), new TorpedoRippleShock().ToSpirV(), new TorpedoDepthFlash().ToSpirV(), new TorpedoFoamStreaks().ToSpirV(),
        new TorpedoCutInBand().ToSpirV(), new TorpedoChromaFringe().ToSpirV()];

    public static IReadOnlyList<byte[]> Missile() => [
        new MissileHeatVignette().ToSpirV(), new MissileCoreFlare().ToSpirV(), new MissileShockRing().ToSpirV(), new MissileRadialSlash().ToSpirV(),
        new MissileSpeedLines().ToSpirV(), new MissileEmberSparks().ToSpirV(), new MissileHeatBands().ToSpirV(), new MissileChromaSplit().ToSpirV(),
        new MissileCutInBand().ToSpirV(), new MissileScorchGrade().ToSpirV()];

    public static IReadOnlyList<byte[]> Aircraft() => [
        new AircraftSkyVignette().ToSpirV(), new AircraftContrails().ToSpirV(), new AircraftCloudWisps().ToSpirV(), new AircraftWingChevron().ToSpirV(),
        new AircraftRadarGrid().ToSpirV(), new AircraftLensStreak().ToSpirV(), new AircraftStarBurst().ToSpirV(), new AircraftBlastRing().ToSpirV(),
        new AircraftCutInBand().ToSpirV(), new AircraftGoldGrade().ToSpirV()];

    public static byte[] IcbmBackdropVertex() => Vertex();
    public static IReadOnlyList<byte[]> IcbmBackdrop() => [new IcbmEarthBackdrop().ToSpirV()];
    /// <summary>Twelve overlay passes of the intercontinental-missile cinematic (back to front).</summary>
    /// <summary>Phone tier: only the layers that carry the strike (no god rays, chroma fringe, speed streaks or film grade): keeps each frame inside the mobile GPU's time budget.</summary>
    public static IReadOnlyList<byte[]> IcbmLight() => [
        new IcbmEngineFlare().ToSpirV(), new IcbmPlasma().ToSpirV(), new IcbmBayAlarm().ToSpirV(), new IcbmShockwave().ToSpirV(),
        new IcbmAftermath().ToSpirV(), new IcbmWhiteout().ToSpirV(), new IcbmReticle().ToSpirV(), new IcbmLetterbox().ToSpirV()];

    public static IReadOnlyList<byte[]> Icbm() => [
        new IcbmGodRays().ToSpirV(), new IcbmEngineFlare().ToSpirV(), new IcbmPlasma().ToSpirV(), new IcbmSpeedStreaks().ToSpirV(),
        new IcbmBayAlarm().ToSpirV(), new IcbmShockwave().ToSpirV(), new IcbmChromaFringe().ToSpirV(), new IcbmAftermath().ToSpirV(),
        new IcbmWhiteout().ToSpirV(), new IcbmReticle().ToSpirV(), new IcbmFilmGrade().ToSpirV(), new IcbmLetterbox().ToSpirV()];

    public static Vector3 Accent(AbilityKind k) => k switch
    {
        AbilityKind.Torpedo => new(0.2f, 0.85f, 1.0f),
        AbilityKind.Missile => new(1.0f, 0.4f, 0.1f),
        _ => new(0.5f, 0.8f, 1.0f),
    };
    public static float Duration(AbilityKind k) => k switch { AbilityKind.Torpedo => 1.8f, AbilityKind.Missile => 1.6f, _ => 2.0f };
}
