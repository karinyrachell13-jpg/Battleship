using System.Numerics;

namespace Battleship.Game;

public enum WeaponKind { Torpedo, Missile, Aircraft }

/// <summary>One purchasable munition. Style 0 is the stock model; 1..19 re-use that model with a different shader look.</summary>
public sealed record WeaponDef(WeaponKind Kind, int Index, string Name, int Price, float DamageMul, float CooldownMul, int Count, Vector3 Tint)
{
    public int Style => Index;
}

/// <summary>The 3 x 20 munition catalogue: stats and price climb with the index; each tier has its own shader look and colour.</summary>
public static class Armory
{
    public const int PerKind = 20;
    static readonly string[][] Names =
    {
        new[] { "Estandar", "Cobre", "Marea", "Coral", "Tiburon", "Medusa", "Kraken", "Abisal", "Tormenta", "Trueno", "Fantasma", "Plasma", "Cometa", "Leviatan", "Ciclon", "Aurora", "Eclipse", "Nova", "Dragon", "Apocalipsis" },
        new[] { "Estandar", "Halcon", "Saeta", "Lince", "Cobra", "Aguila", "Fenix", "Vibora", "Rayo", "Pulsar", "Quasar", "Meteoro", "Titan", "Valkiria", "Espectro", "Horizonte", "Supernova", "Cometa Rojo", "Ragnarok", "Juicio Final" },
        new[] { "Estandar", "Escuadra", "Gaviota", "Ciclope", "Depredador", "Centella", "Mantis", "Condor", "Huracan", "Tempestad", "Furia", "Orion", "Pegaso", "Sirio", "Andromeda", "Zenit", "Olimpo", "Hiperion", "Valhalla", "Armagedon" },
    };


    public static readonly string[][] Lore =
    {
        new[] { "Torpedo de servicio. Fiable y sin adornos.", "Casco de cobre pulido. Corre silencioso.", "Sigue las corrientes hasta su presa.", "Espinas de coral abren el casco enemigo.", "Olfatea la sangre a kilometros.", "Descarga que paraliza la sala de maquinas.", "Surge de las profundidades sin aviso.", "Forjado en la fosa mas oscura del oceano.", "Arrastra un frente de rayos bajo el agua.", "Su estruendo revienta los mamparos.", "Casi invisible para el sonar enemigo.", "Nucleo de plasma que funde el acero.", "Deja una estela de fuego submarino.", "Una bestia de acero con hambre de flotas.", "Gira en torbellino y rasga el blindaje.", "Luz boreal que ciega a la tripulacion.", "Oscurece el mar antes del impacto.", "Estalla como una estrella en el agua.", "Aliento de dragon bajo las olas.", "El fin de toda flota enemiga." },
        new[] { "Misil de crucero estandar.", "Pica sobre su objetivo sin piedad.", "Veloz y recto como una flecha.", "Acecha en silencio y salta.", "Su veneno corroe el blindaje.", "Vuelo alto, golpe certero.", "Renace de sus cenizas en el impacto.", "Se enrosca y muerde la cubierta.", "Cae como el trueno sobre la flota.", "Pulsos de energia que desgarran el casco.", "Brillo cegador, destruccion total.", "Fragmentos al rojo vivo bajo el cielo.", "Peso de titan en una sola carga.", "Las valkirias eligen a quien cae.", "Un fantasma que cruza las defensas.", "Amanece fuego en el horizonte.", "Explosion que ilumina todo el mar.", "Cometa carmesi que no perdona.", "El ocaso de los dioses hecho misil.", "Sentencia final para el enemigo." },
        new[] { "Carga ligera de bombas y misiles.", "Escuadra coordinada, ataque a baja cota.", "Pasadas rasantes sobre las olas.", "Una sola mirada y un solo golpe.", "Caza de presas grandes y lentas.", "Ataques relampago en cadena.", "Plegaria de acero sobre la cubierta.", "Garras que arrancan torres de mando.", "Hacen girar el cielo en un ciclon.", "Truenos tras truenos, sin respiro.", "Furia sin freno sobre el puente.", "Cazador de estrellas y buques.", "Alas de leyenda sobre el mar.", "Guia a la flota con fuego estelar.", "Lluvia de meteoros sobre el enemigo.", "El punto mas alto del bombardeo.", "Fuego divino desde las nubes.", "Gigante que sostiene el cielo.", "Honor y ruina para los caidos.", "El ultimo bombardeo. Nada queda en pie." },
    };
    public static readonly float[] BaseDamage = { 55f, 34f, 42f }, BaseCooldown = { 5f, 6f, 8f };

    public static readonly WeaponDef[][] Catalog = Build();

    static WeaponDef[][] Build()
    {
        var all = new WeaponDef[3][];
        for (int k = 0; k < 3; k++)
        {
            all[k] = new WeaponDef[PerKind];
            for (int i = 0; i < PerKind; i++)
            {
                int price = i == 0 ? 0 : (int)(MathF.Round(260f * MathF.Pow(1.34f, i - 1) / 50f) * 50f);
                float dmg = 1f + 0.18f * i, cd = MathF.Max(0.5f, 1f - 0.026f * i);
                int count = k switch { 0 => 3 + i / 8, 1 => 2 + i / 5, _ => 6 + i / 2 };   // torpedo spread / missile pairs / bombs
                all[k][i] = new WeaponDef((WeaponKind)k, i, Names[k][i], price, dmg, cd, count, TintFor(k, i));
            }
        }
        return all;
    }

    /// <summary>Colour identity of a tier: hue walks the wheel, saturation/brightness grow with the tier.</summary>
    public static Vector3 TintFor(int kind, int i)
    {
        if (i == 0) return new(0.75f, 0.85f, 0.95f);
        float h = ((i * 0.137f) + kind * 0.31f) % 1f, s = MathF.Min(1f, 0.8f + 0.01f * i), v = 0.95f;
        float r = MathF.Abs(h * 6f - 3f) - 1f, g = 2f - MathF.Abs(h * 6f - 2f), b = 2f - MathF.Abs(h * 6f - 4f);
        r = Math.Clamp(r, 0, 1); g = Math.Clamp(g, 0, 1); b = Math.Clamp(b, 0, 1);
        return new Vector3(1 - s + r * s, 1 - s + g * s, 1 - s + b * s) * v;
    }

    public static WeaponDef Get(WeaponKind k, int i) => Catalog[(int)k][Math.Clamp(i, 0, PerKind - 1)];
}
