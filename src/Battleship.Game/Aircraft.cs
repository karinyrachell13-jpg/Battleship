using System.Numerics;

namespace Battleship.Game;

/// <summary>Player-piloted aircraft: launched from the flagship, flies for a fixed time, drops bombs / fires missiles and a gun.</summary>
public sealed class Aircraft
{
    public const float FlightTime = 30f;
    public Vector3 Pos;
    public float Heading, Roll, Speed = 42f;
    public float Hp = 40f, MaxHp = 40f, TimeLeft = FlightTime, Age;
    public int Bombs = 6, Missiles = 4, Style; public float DmgMul = 1f;
    public float BombCd, MissileCd, GunCd;
    public bool Dead; public float DeadTimer;
    public Team Team; public Ship Owner = null!;
    public readonly List<Vector3> Trail = new();
    float trailAcc;
    public Vector3 Forward => new(MathF.Sin(Heading), 0, MathF.Cos(Heading));

    public void AddTrail(Vector3 p, float dt)
    {
        trailAcc += dt;
        if (trailAcc > 0.05f) { trailAcc = 0; Trail.Add(p); if (Trail.Count > 22) Trail.RemoveAt(0); }
    }
}
