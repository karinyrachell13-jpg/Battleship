// End-to-end flow test of menus + economy using synthetic pointer events (no window): title -> armoury (buy/equip/deny) -> levels -> play -> win -> unlock.
using System.Numerics;
using Battleship.Game;
using Battleship.Platform;

Profile.Persist = false; int fails = 0; const int W = 960, H = 540;   // u = 1
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {what}"); if (!ok) fails++; }
var menu = new Menu(); long id = 1;
MenuAction Click(float x, float y) { var ev = new List<PointerEvent> { new(PointerKind.Move, id, x, y), new(PointerKind.Down, id, x, y), new(PointerKind.Up, id, x, y) }; id++; var a = MenuAction.None; var r = menu.Update(ev, W, H); return r; }
void Frame() => menu.Update(Array.Empty<PointerEvent>(), W, H);
Frame();

// title -> armoury
Check(menu.Screen == MenuScreen.Title, "starts on title");
Click(480, 0.46f * H + 54);             // ARMAMENTO
Check(menu.Screen == MenuScreen.Armory, "ARMAMENTO opens the armoury");

// cards: 3 per row; layout from Menu.ArmoryGrid (cw=272, ch=160, gx=gy=10), first card centre x = 480-282, y0 = 0.265*540+80
float cw = 272, ch = 160, gx = 10, x0 = W * 0.5f - (cw + gx), y0 = H * 0.265f + ch * 0.5f;
float BuyX(int col) => x0 + col * (cw + gx); float BuyY(int row) => y0 + row * (ch + 10) + ch * 0.5f - 15;
Profile.Money = 100;
var act = Click(BuyX(1), BuyY(0));      // torpedo tier 1 costs 250 -> denied
Check(act == MenuAction.Denied && !Profile.Owned[0][1] && Profile.Money == 100, "poor: purchase denied, money untouched");
Profile.Money = 1000;
act = Click(BuyX(1), BuyY(0));
Check(act == MenuAction.Bought && Profile.Owned[0][1] && Profile.Equipped[0] == 1 && Profile.Money == 750, $"buy tier 1: owned, auto-equipped, money 1000 -> {Profile.Money}");
act = Click(BuyX(0), BuyY(0));          // equip stock again (owned, free)
Check(act == MenuAction.Bought && Profile.Equipped[0] == 0 && Profile.Money == 750, "re-equip stock torpedo costs nothing");
act = Click(BuyX(1), BuyY(0));
Check(Profile.Equipped[0] == 1 && Profile.Money == 750, "equip owned tier 1 again, no second charge");

// missiles tab
Click(480, 0.205f * H);                 // MISILES tab
Profile.Money = 5000;
act = Click(BuyX(2), BuyY(0));          // missile tier 2 (350)
Check(Profile.Owned[1][2] && Profile.Equipped[1] == 2 && Profile.Money == 4650, "missile tab: tier 2 bought");

// scroll down a page and buy from a lower row
Click(480 + 70, 0.94f * H);             // BAJAR? (SUBIR at +70, BAJAR at +170)
Click(480 + 170, 0.94f * H);
Profile.Money = 100000;
act = Click(BuyX(0), BuyY(0));          // BAJAR scrolls one row (3 cards): first visible card = index 3
Check(Profile.Owned[1][3] && Profile.Equipped[1] == 3, "scrolling one row shows tiers 3-5 and the first can be bought");

// back to title, then levels
Click(480 - 250, 0.94f * H);            // ATRAS
Check(menu.Screen == MenuScreen.Title, "ATRAS returns to the title");
Click(480, 0.46f * H);                  // JUGAR
Check(menu.Screen == MenuScreen.Levels, "JUGAR opens level select");

// level cards: cw=112, ch=74, g=12; first centre x = 480 - (5*112+4*12)/2 + 56, y0 = 0.335*540
float lx0 = W * 0.5f - (5 * 112 + 4 * 12) * 0.5f + 56, ly0 = H * 0.335f;
Profile.Unlocked = 1;
act = Click(lx0 + 2 * 124, ly0);        // level 3: locked
Check(act == MenuAction.None && menu.Open && menu.Screen == MenuScreen.Levels, "locked level cannot be started");
act = Click(lx0, ly0);                  // level 1
Check(act == MenuAction.Play && menu.SelectedLevel == 1 && !menu.Open, "level 1 starts");

// play level 1 with the equipped munitions and the sim bot logic (simplified), then check money + unlock rules
var w = World.CreateDefault(7, menu.SelectedLevel);
Check(w.Player.Torp!.Index == 1 && w.Player.Miss!.Index == 3, "world uses the equipped munitions");
Check(w.MaxWaves == 2, "level 1 has 2 waves");
Check(w.Crates.Count(c => c.Treasure && c.Kind != 5) == 3 && w.Crates.Count(c => c.Kind == 5) == 2, "3 treasures + 2 missile authorisations scattered on wave 1");
float dt = 1f / 60f; var p = w.Player; int safety = 0;
while (!w.Victory && !w.Defeat && safety++ < 60 * 60 * 10)
{
    var e = w.EnemyFlagship; if (e != null && !e.Dead)
    {
        var d = e.Pos - p.Pos; float dist = d.Length(); float want = MathF.Atan2(d.X, d.Y) + (dist < 45 ? 2.5f : dist < 75 ? 1.57f : 0);
        float diff = want - p.Heading; while (diff > MathF.PI) diff -= MathF.Tau; while (diff < -MathF.PI) diff += MathF.Tau;
        p.Heading += Math.Clamp(diff, -0.9f * dt, 0.9f * dt); p.Speed = 9f;
        foreach (var k in new[] { AbilityKind.Torpedo, AbilityKind.Missile, AbilityKind.Cannon }) if (p.Loadout[k].Ready && (k != AbilityKind.Torpedo || dist < 90)) { p.Loadout[k].TryFire(); w.Fire(p, k); break; }
    }
    p.Pos += p.Forward * p.Speed * dt; w.Update(dt);
}
int banked = w.MoneyEarned;
Console.WriteLine($"      played level 1: victory={w.Victory} defeat={w.Defeat} wave={w.Wave}/{w.MaxWaves} money earned={banked} kills={w.Kills} time={w.Time:0}s");
Check(w.Victory, "bot wins level 1 (with tier 1/2 gear)");
Check(banked > 1500, $"money earned from kills and bonus ({banked})");
// banking + unlock rules exactly as the app applies them
Profile.Money = 0; Profile.Unlocked = 1; Profile.Bank(w); Profile.CompleteLevel(w);
Check(Profile.Money == banked && Profile.Unlocked == 2 && Profile.BestScore[1] == w.Score && w.PendingMoney == 0, $"victory banks the money ({Profile.Money}), unlocks level 2, records best {Profile.BestScore[1]}");
Profile.Bank(w); Check(Profile.Money == banked, "banking twice never double-pays");
var lost = World.CreateDefault(9, 2); lost.Player.Hp = 0; lost.Player.Dead = true; lost.Update(dt * 2); Profile.Unlocked = 1; Profile.CompleteLevel(lost);
Check(lost.Defeat && Profile.Unlocked == 1, "defeat does not unlock the next level");
// treasure effects
var w2 = World.CreateDefault(3, 3); var pl = w2.Player; pl.Hp = 50;
foreach (var c in w2.Crates.Where(c => c.Treasure).ToList()) { pl.Pos = c.Pos; w2.Update(dt); }
Check(pl.Hp == pl.MaxHp && pl.Shield == 1 && pl.ArmorTime > 0, $"treasures: repair (hp {pl.Hp:0}/{pl.MaxHp:0}), shield {pl.Shield}, armour {pl.ArmorTime:0.0}s");
Check(w2.PendingMoney >= 120 * 3, "cash chest pays 120 x level");
// shield absorbs exactly one enemy missile; armour cuts damage 30%
var w3 = World.CreateDefault(5, 1); var q = w3.Player; q.Shield = 1; q.ArmorTime = 0;
var enemy = w3.Ships.First(s => s.Team == Team.Enemy); float hp0 = q.Hp;
w3.Projectiles.Add(new Projectile { Kind = ProjKind.Missile, Team = Team.Enemy, Owner = enemy, Target = q, Pos = new(q.Pos.X, 1f, q.Pos.Y), Vel = new(0, 0, 1), Life = 6f, Damage = 50f });
w3.Update(dt * 3);
Check(q.Shield == 0 && MathF.Abs(q.Hp - hp0) < 0.01f, "anti-missile shield absorbs the next missile");
w3.Projectiles.Add(new Projectile { Kind = ProjKind.Missile, Team = Team.Enemy, Owner = enemy, Target = q, Pos = new(q.Pos.X, 1f, q.Pos.Y), Vel = new(0, 0, 1), Life = 6f, Damage = 50f });
w3.Update(dt * 3);
Check(MathF.Abs((hp0 - q.Hp) - 50f) < 0.5f, "second missile hits for full damage");
q.Hp = q.MaxHp; q.ArmorTime = 10f; hp0 = q.Hp;
w3.Projectiles.Add(new Projectile { Kind = ProjKind.Missile, Team = Team.Enemy, Owner = enemy, Target = q, Pos = new(q.Pos.X, 1f, q.Pos.Y), Vel = new(0, 0, 1), Life = 6f, Damage = 50f });
w3.Update(dt * 3);
Check(MathF.Abs((hp0 - q.Hp) - 35f) < 0.5f, $"armour reduces damage by 30% (took {hp0 - q.Hp:0.0} of 50)");
// intercontinental missile: unlock routes, immunity until impact, blast damage
var w4 = World.CreateDefault(11, 1); var p4 = w4.Player;
Check(!w4.IcbmReady && !w4.LaunchIcbm(false), "ICBM locked at the start");
foreach (var c in w4.Crates.Where(c => c.Kind == 5).ToList()) { p4.Pos = c.Pos; w4.Update(dt); }
Check(w4.Auths == 2, $"two missile authorisations per wave collected (got {w4.Auths})");
w4.Auths = 5; Check(w4.IcbmReady, "5 authorisations unlock the ICBM");
w4.Auths = 0; w4.MissileKills = 10; Check(w4.IcbmReady, "10 missile kills unlock the ICBM");
w4.MissileKills = 0; Check(w4.LaunchIcbm(true) && w4.IcbmActive, "test button launches without authorisations");
float php = p4.Hp; var en4 = w4.Ships.First(s => s.Team == Team.Enemy);
for (int i = 0; i < 60 * 5; i++) { w4.Projectiles.Add(new Projectile { Kind = ProjKind.Missile, Team = Team.Enemy, Owner = en4, Target = p4, Pos = new(p4.Pos.X, 1f, p4.Pos.Y), Vel = new(0, 0, 1), Life = 6f, Damage = 50f }); w4.Update(dt); }
Check(MathF.Abs(p4.Hp - php) < 0.01f && !w4.Icbm!.Impacted, "flagship is immune while the ICBM is in flight");
int guard = 0; while (!w4.Icbm!.Impacted && guard++ < 60 * 30) w4.Update(dt);
Check(w4.Icbm.Impacted && w4.Ships.Where(s => s.Team == Team.Enemy).All(s => s.Dead || Vector2.Distance(s.Pos, w4.Icbm.Target) > World.IcbmRadius), "impact destroys enemy ships inside the blast radius");
guard = 0; while (w4.IcbmActive && guard++ < 60 * 10) w4.Update(dt);
Check(!w4.IcbmActive, "cinematic ends and play resumes");
var w5 = World.CreateDefault(12, 1); w5.Auths = 5; Check(w5.LaunchIcbm(false) && w5.Auths == 0, "a real launch spends the 5 authorisations");
// persistence round-trip (run with HOME pointing at a scratch dir so the real save is never touched)
if (Environment.GetEnvironmentVariable("FLOW_SAVE_TEST") == "1")
{
    Profile.Persist = true; Profile.Money = 4321; Profile.Unlocked = 5; Profile.Equipped[2] = 4; Profile.Owned[2][4] = true; Profile.BestScore[3] = 777; Profile.Save();
    Profile.Money = 0; Profile.Unlocked = 1; Profile.Equipped[2] = 0; Profile.Owned[2][4] = false; Profile.BestScore[3] = 0; Profile.Load();
    Check(Profile.Money == 4321 && Profile.Unlocked == 5 && Profile.Equipped[2] == 4 && Profile.Owned[2][4] && Profile.BestScore[3] == 777, "profile survives save/load (money, unlock, owned, equipped, best)");
}
Console.WriteLine(fails == 0 ? "\nALL FLOW CHECKS PASSED" : $"\n{fails} CHECK(S) FAILED");
return fails;
