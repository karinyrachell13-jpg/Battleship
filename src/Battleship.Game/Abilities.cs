namespace Battleship.Game;

public enum AbilityKind { Cannon, Torpedo, Missile, Aircraft }

public sealed class Ability
{
    public AbilityKind Kind;
    public string Name = "";
    public float Cooldown;      // seconds to reload
    public float Remaining;     // 0 = ready
    public bool Ready => Remaining <= 0f;
    public float RemainingFraction => Cooldown <= 0 ? 0 : Math.Clamp(Remaining / Cooldown, 0f, 1f);

    public bool TryFire()
    {
        if (!Ready) return false;
        Remaining = Cooldown;
        return true;
    }
}

/// <summary>Ammo is deliberately the slowest to reload; torpedoes/missiles/aircraft are the "ultimate" abilities.</summary>
public sealed class Loadout
{
    public readonly Ability[] All =
    {
        new() { Kind = AbilityKind.Cannon,   Name = "Municion", Cooldown = 10f },
        new() { Kind = AbilityKind.Torpedo,  Name = "Torpedo",  Cooldown = 5f },
        new() { Kind = AbilityKind.Missile,  Name = "Misil",    Cooldown = 6f },
        new() { Kind = AbilityKind.Aircraft, Name = "Avion",    Cooldown = 8f },
    };

    public void ReadyAll() { foreach (var a in All) a.Remaining = 0f; }

    public void Scale(float f) { foreach (var a in All) a.Cooldown *= f; }

    /// <summary>Applies the equipped munitions' reload multipliers.</summary>
    public void Apply(WeaponDef t, WeaponDef m, WeaponDef a) { All[1].Cooldown *= t.CooldownMul; All[2].Cooldown *= m.CooldownMul; All[3].Cooldown *= a.CooldownMul; }

    public Ability this[AbilityKind k] => All[(int)k];

    public void Tick(float dt) { foreach (var a in All) a.Remaining = Math.Max(0f, a.Remaining - dt); }
}
