namespace Battleship.Game;

public enum Lang { Es, En }

/// <summary>Two-language UI. The game's source strings are Spanish and double as lookup keys: <c>Loc.T("JUGAR")</c> returns "PLAY" in English.
/// The language comes from the device (BATTLESHIP_LANG, then the OS culture) until the player picks one in Settings, which is then saved.</summary>
public static class Loc
{
    public static Lang Current = Detect();
    public static bool Chosen;
    /// <summary>Called when the player changes language so a host (e.g. the browser) can remember it.</summary>
    public static Action<Lang>? Changed;

    static Lang Detect()
    {
        var s = Environment.GetEnvironmentVariable("BATTLESHIP_LANG");
        if (string.IsNullOrEmpty(s)) { try { s = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; } catch { s = "es"; } }
        return s!.StartsWith("es", StringComparison.OrdinalIgnoreCase) ? Lang.Es : s.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? Lang.En : Lang.En;
    }

    public static void Set(Lang l, bool user = true) { Current = l; if (user) { Chosen = true; Changed?.Invoke(l); } }
    public static void Toggle() => Set(Current == Lang.Es ? Lang.En : Lang.Es);
    public static string Label => Current == Lang.Es ? "ESPANOL" : "ENGLISH";

    /// <summary>Translate a Spanish source string; <paramref name="args"/> fill {0}, {1}… (after translating, so word order may differ).</summary>
    public static string T(string es, params object[] args)
    {
        var s = Current == Lang.En && En.TryGetValue(es, out var e) ? e : es;
        return args.Length == 0 ? s : string.Format(s, args);
    }

    public static string Name(int kind, int i, string es) => Current == Lang.En ? NamesEn[kind][i] : es;
    public static string Lore(int kind, int i, string es) => Current == Lang.En ? LoreEn[kind][i] : es;

    static readonly Dictionary<string, string> En = new()
    {
        ["JUGAR"] = "PLAY", ["ARMAMENTO"] = "ARMOURY", ["AJUSTES"] = "SETTINGS", ["SALIR"] = "QUIT", ["REANUDAR"] = "RESUME", ["REINICIAR"] = "RESTART",
        ["MENU PRINCIPAL"] = "MAIN MENU", ["ATRAS"] = "BACK", ["SUBIR"] = "UP", ["BAJAR"] = "DOWN", ["EQUIPADO"] = "EQUIPPED", ["EQUIPAR"] = "EQUIP",
        ["COMPRAR $ {0}"] = "BUY $ {0}", ["COMPRADO"] = "BOUGHT", ["DINERO INSUFICIENTE"] = "NOT ENOUGH MONEY",
        ["TORPEDOS"] = "TORPEDOES", ["MISILES"] = "MISSILES", ["AVIONES"] = "AIRCRAFT", ["BOMBAS"] = "BOMBS",
        ["TORPEDO"] = "TORPEDO", ["MISIL"] = "MISSILE", ["AVION"] = "AIRCRAFT", ["Municion"] = "Ammo", ["Torpedo"] = "Torpedo", ["Misil"] = "Missile", ["Avion"] = "Aircraft",
        ["COMANDA TU FLOTA"] = "COMMAND YOUR FLEET", ["PAUSA"] = "PAUSED", ["SELECCIONA NIVEL"] = "SELECT LEVEL",
        ["VOLUMEN"] = "VOLUME", ["CALIDAD: {0}"] = "QUALITY: {0}", ["BLOOM: {0}"] = "BLOOM: {0}", ["SI"] = "ON", ["NO"] = "OFF", ["IDIOMA: {0}"] = "LANGUAGE: {0}",
        ["ALTA"] = "HIGH", ["MEDIA"] = "MEDIUM", ["BAJA"] = "LOW",
        ["BLOQUEADO"] = "LOCKED", ["REC {0}"] = "BEST {0}", ["{0} OLEADAS"] = "{0} WAVES", ["{0} RANGO {1}"] = "{0} RANK {1}",
        ["DANO"] = "DAMAGE", ["RECARGA"] = "RELOAD",
        ["LISTO"] = "READY", ["INMUNE HASTA EL IMPACTO"] = "IMMUNE UNTIL IMPACT", ["ALT {0} KM"] = "ALT {0} KM", ["MACH {0}"] = "MACH {0}",
        ["NIVEL {0}  OLEADA {1}/{2}"] = "LEVEL {0}  WAVE {1}/{2}", ["PUNTOS {0}"] = "SCORE {0}", ["ANTIMISILES x{0}"] = "ANTI-MISSILE x{0}", ["BLINDAJE {0}s"] = "ARMOUR {0}s",
        ["VICTORIA"] = "VICTORY", ["DERROTA"] = "DEFEAT", ["NUEVO RECORD!"] = "NEW RECORD!", ["RECORD {0}"] = "BEST {0}", ["TOCA PARA CONTINUAR"] = "TAP TO CONTINUE",
        ["DINERO GANADO $ {0}"] = "MONEY EARNED $ {0}", ["NIVEL {0} DESBLOQUEADO"] = "LEVEL {0} UNLOCKED", ["CAMPANA COMPLETADA"] = "CAMPAIGN COMPLETE",
        ["MISIL INTERCONTINENTAL"] = "INTERCONTINENTAL MISSILE", ["OLEADA SUPERADA"] = "WAVE CLEARED", ["FLOTA REPARADA"] = "FLEET REPAIRED", ["ANTIMISILES"] = "ANTI-MISSILE",
        ["BLINDAJE -30% DANO"] = "ARMOUR -30% DAMAGE", ["MUNICION LISTA"] = "AMMO READY", ["ICBM AUTORIZADO"] = "ICBM AUTHORISED", ["AUTORIZACION DE MISIL {0}/{1}"] = "MISSILE AUTHORISATION {0}/{1}",
        ["OLEADA {0}"] = "WAVE {0}",
        ["ORBITA  ENLACE SATELITAL"] = "ORBIT  SATELLITE LINK", ["COMPUERTA ABIERTA  LANZAMIENTO EN FRIO"] = "BAY OPEN  COLD LAUNCH", ["IGNICION  ASCENSO BALISTICO"] = "IGNITION  BALLISTIC ASCENT",
        ["REENTRADA"] = "REENTRY", ["FASE TERMINAL  OBJETIVO FIJADO"] = "TERMINAL PHASE  TARGET LOCKED", ["IMPACTO CONFIRMADO"] = "IMPACT CONFIRMED",
        ["Battleship - VICTORIA (toca para continuar)"] = "Battleship - VICTORY (tap to continue)", ["Battleship - DERROTA (toca para continuar)"] = "Battleship - DEFEAT (tap to continue)",
    };

    static readonly string[][] NamesEn =
    {
        ["Standard", "Copper", "Tide", "Coral", "Shark", "Jellyfish", "Kraken", "Abyssal", "Storm", "Thunder", "Phantom", "Plasma", "Comet", "Leviathan", "Cyclone", "Aurora", "Eclipse", "Nova", "Dragon", "Apocalypse"],
        ["Standard", "Falcon", "Arrow", "Lynx", "Cobra", "Eagle", "Phoenix", "Viper", "Lightning", "Pulsar", "Quasar", "Meteor", "Titan", "Valkyrie", "Spectre", "Horizon", "Supernova", "Red Comet", "Ragnarok", "Judgement Day"],
        ["Standard", "Squadron", "Seagull", "Cyclops", "Predator", "Flash", "Mantis", "Condor", "Hurricane", "Tempest", "Fury", "Orion", "Pegasus", "Sirius", "Andromeda", "Zenith", "Olympus", "Hyperion", "Valhalla", "Armageddon"],
    };

    static readonly string[][] LoreEn =
    {
        ["Service torpedo. Reliable and plain.", "Polished copper hull. Runs silent.", "Follows the currents to its prey.", "Coral spines split the enemy hull.", "Smells blood for miles.", "A discharge that paralyses the engine room.", "Surges from the deep without warning.", "Forged in the darkest trench of the ocean.", "Drags a front of lightning underwater.", "Its roar bursts the bulkheads.", "Almost invisible to enemy sonar.", "A plasma core that melts steel.", "Leaves a wake of underwater fire.", "A steel beast hungry for fleets.", "Spins in a whirlwind and tears armour.", "Northern light that blinds the crew.", "Darkens the sea before impact.", "Bursts like a star in the water.", "Dragon's breath beneath the waves.", "The end of every enemy fleet."],
        ["Standard cruise missile.", "Dives on its target without mercy.", "Fast and straight as an arrow.", "Stalks in silence, then pounces.", "Its venom corrodes armour.", "High flight, precise strike.", "Reborn from its ashes on impact.", "Coils and bites into the deck.", "Falls like thunder on the fleet.", "Energy pulses that tear the hull.", "Blinding glare, total destruction.", "Red-hot fragments under the sky.", "A titan's weight in a single charge.", "The valkyries choose who falls.", "A ghost that slips through defences.", "Fire dawns on the horizon.", "An explosion that lights the whole sea.", "A crimson comet that shows no mercy.", "The twilight of the gods as a missile.", "Final sentence for the enemy."],
        ["Light load of bombs and missiles.", "Coordinated squadron, low-level attack.", "Skimming passes over the waves.", "One glance and one strike.", "Hunter of big, slow prey.", "Chained lightning raids.", "Steel prayer over the deck.", "Claws that rip off command towers.", "They spin the sky into a cyclone.", "Thunder after thunder, no respite.", "Unchecked fury over the bridge.", "Hunter of stars and ships.", "Wings of legend over the sea.", "Guides the fleet with starfire.", "Meteor shower on the enemy.", "The highest point of bombardment.", "Divine fire from the clouds.", "A giant holding up the sky.", "Honour and ruin for the fallen.", "The last bombardment. Nothing is left standing."],
    };
}
