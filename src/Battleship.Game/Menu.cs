using System.Numerics;
using Battleship.Platform;

namespace Battleship.Game;

public enum MenuAction { None, Play, Resume, Restart, ToMenu, OpenSettings, Back, Quit, Bought, Denied }
public enum MenuScreen { Title, Levels, Armory, Pause, Settings }

/// <summary>Title / level select / armoury / pause / settings screens: pixel-font buttons, a volume slider and a bloom toggle. Pointer driven (mouse or touch).</summary>
public sealed class Menu
{
    public bool Open = true; public MenuScreen Screen = MenuScreen.Title; MenuScreen settingsFrom = MenuScreen.Title;
    public float Volume = 0.8f; public bool Bloom = true;
    public int SelectedLevel = 1;
    int tab, sel, scroll; string toast = ""; float toastT;
    float W, H, u, dragY; bool dragged; long downId = long.MinValue; int downBtn = -1; bool sliding; int hover = -1;

    enum Kind { Plain, Level, Card, Tab, Buy }
    enum Op { Action, Level, Tab, Card, Buy, Screen, Scroll }
    record struct Btn(string Label, MenuAction Action, Vector2 C, Vector2 Half, Kind Kind = Kind.Plain, Op Op = Op.Action, int Arg = 0, bool Disabled = false);

    List<Btn> Layout()
    {
        var l = new List<Btn>(); float cx = W * 0.5f, bh = 24 * u, bw = 150 * u, y = H * 0.50f, gap = 58 * u;
        switch (Screen)
        {
            case MenuScreen.Title:
                y = H * 0.46f; gap = 54 * u;
                l.Add(new(Loc.T("JUGAR"), MenuAction.None, new(cx, y), new(bw, bh), Op: Op.Screen, Arg: (int)MenuScreen.Levels));
                l.Add(new(Loc.T("ARMAMENTO"), MenuAction.None, new(cx, y + gap), new(bw, bh), Op: Op.Screen, Arg: (int)MenuScreen.Armory));
                l.Add(new(Loc.T("AJUSTES"), MenuAction.OpenSettings, new(cx, y + gap * 2), new(bw, bh)));
                l.Add(new(Loc.T("SALIR"), MenuAction.Quit, new(cx, y + gap * 3), new(bw, bh))); break;
            case MenuScreen.Pause:
                y = H * 0.40f;
                l.Add(new(Loc.T("REANUDAR"), MenuAction.Resume, new(cx, y), new(bw, bh))); l.Add(new(Loc.T("REINICIAR"), MenuAction.Restart, new(cx, y + gap), new(bw, bh)));
                l.Add(new(Loc.T("AJUSTES"), MenuAction.OpenSettings, new(cx, y + gap * 2), new(bw, bh))); l.Add(new(Loc.T("MENU PRINCIPAL"), MenuAction.ToMenu, new(cx, y + gap * 3), new(bw, bh))); break;
            case MenuScreen.Levels:
            {
                float cw = 112 * u, ch = 74 * u, g = 12 * u, x0 = cx - (5 * cw + 4 * g) * 0.5f + cw * 0.5f, y0 = H * 0.335f;
                for (int i = 0; i < Profile.Levels; i++)
                    l.Add(new((i + 1).ToString(), MenuAction.None, new(x0 + (i % 5) * (cw + g), y0 + (i / 5) * (ch + g)), new(cw * 0.5f, ch * 0.5f), Kind.Level, Op.Level, i + 1, i + 1 > Profile.Unlocked));
                l.Add(new(Loc.T("ATRAS"), MenuAction.Back, new(cx, H * 0.935f), new(bw * 0.8f, bh * 0.8f), Op: Op.Screen, Arg: (int)MenuScreen.Title)); break;
            }
            case MenuScreen.Armory:
            {
                string[] names = [Loc.T("TORPEDOS"), Loc.T("MISILES"), Loc.T("AVIONES")];
                for (int t = 0; t < 3; t++) l.Add(new(names[t], MenuAction.None, new(cx + (t - 1) * 142 * u, H * 0.205f), new(66 * u, 16 * u), Kind.Tab, Op.Tab, t));
                var (cw, ch, gx, gy, x0, y0, vis) = ArmoryGrid();
                for (int r = 0; r < vis; r++)
                    for (int c = 0; c < 3; c++)
                    {
                        int i = (scroll + r) * 3 + c; if (i >= Armory.PerKind) continue;
                        var center = new Vector2(x0 + c * (cw + gx), y0 + r * (ch + gy)); bool owned = Profile.Owned[tab][i], eq = Profile.Equipped[tab] == i;
                        var d = Armory.Catalog[tab][i];
                        l.Add(new(eq ? Loc.T("EQUIPADO") : owned ? Loc.T("EQUIPAR") : Loc.T("COMPRAR $ {0}", d.Price), MenuAction.None, center + new Vector2(0, ch * 0.5f - 15 * u), new(cw * 0.5f - 8 * u, 12 * u), Kind.Buy, Op.Buy, i, eq));
                    }
                int rows = (Armory.PerKind + 2) / 3;
                l.Add(new(Loc.T("SUBIR"), MenuAction.None, new(cx + 70 * u, H * 0.94f), new(44 * u, 16 * u), Kind.Plain, Op.Scroll, -1, scroll <= 0));
                l.Add(new(Loc.T("BAJAR"), MenuAction.None, new(cx + 170 * u, H * 0.94f), new(44 * u, 16 * u), Kind.Plain, Op.Scroll, 1, scroll >= rows - vis));
                l.Add(new(Loc.T("ATRAS"), MenuAction.Back, new(cx - 250 * u, H * 0.94f), new(80 * u, 16 * u), Op: Op.Screen, Arg: (int)MenuScreen.Title)); break;
            }
            default:
                l.Add(new(Loc.T("ATRAS"), MenuAction.Back, new(cx, H * 0.83f), new(bw, bh))); break;
        }
        return l;
    }

    /// <summary>Armoury grid: 3 cards per row, as many rows as fit between the tabs and the bottom bar.</summary>
    (float cw, float ch, float gx, float gy, float x0, float y0, int vis) ArmoryGrid()
    {
        float cw = MathF.Min(272 * u, (W - 150 * u) / 3f), ch = 160 * u, gx = 10 * u, gy = 10 * u, top = H * 0.265f, bottom = H * 0.905f;
        int vis = Math.Max(1, (int)((bottom - top + gy) / (ch + gy)));
        float x0 = W * 0.5f - (cw + gx) - 0f, y0 = top + ch * 0.5f;
        return (cw, ch, gx, gy, x0 - 0f + 0f, y0, vis);
    }

    // settings widgets
    Vector2 SliderC => new(W * 0.5f + 40 * u, H * 0.40f); float SliderHalf => 130 * u;
    Vector2 QualityC => new(W * 0.5f, H * 0.505f);
    Vector2 ToggleC => new(W * 0.5f, H * 0.615f);
    Vector2 LangC => new(W * 0.5f, H * 0.725f);

    public void OpenPause() { Open = true; Screen = MenuScreen.Pause; }
    public void OpenLevels() { Open = true; Screen = MenuScreen.Levels; }
    public void OpenTitle() { Open = true; Screen = MenuScreen.Title; }

    public MenuAction Update(IReadOnlyList<PointerEvent> events, int w, int h, float wheel = 0f)
    {
        W = w; H = h; u = h / 540f; toastT = MathF.Max(0f, toastT - 1f / 60f); var btns = Layout(); var act = MenuAction.None;
        if (Screen == MenuScreen.Armory && wheel != 0f) { scroll -= MathF.Sign(wheel) > 0 ? 1 : -1; ClampScroll(); btns = Layout(); }
        foreach (var e in events)
        {
            var p = new Vector2(e.X, e.Y);
            if (e.Kind == PointerKind.Down)
            {
                downId = e.Id; downBtn = HitBtn(btns, p); dragY = p.Y; dragged = false;
                if (Screen == MenuScreen.Settings)
                {
                    if (MathF.Abs(p.X - SliderC.X) <= SliderHalf + 12 * u && MathF.Abs(p.Y - SliderC.Y) <= 22 * u) { sliding = true; Volume = Math.Clamp((p.X - (SliderC.X - SliderHalf)) / (SliderHalf * 2), 0, 1); }
                    else if (MathF.Abs(p.X - QualityC.X) <= 150 * u && MathF.Abs(p.Y - QualityC.Y) <= 24 * u) { Quality.Cycle(); Bloom = Quality.DefaultBloom; }
                    else if (MathF.Abs(p.X - ToggleC.X) <= 150 * u && MathF.Abs(p.Y - ToggleC.Y) <= 24 * u) Bloom = !Bloom;
                    else if (MathF.Abs(p.X - LangC.X) <= 150 * u && MathF.Abs(p.Y - LangC.Y) <= 24 * u) Loc.Toggle();
                }
            }
            else if (e.Kind == PointerKind.Move && e.Id == downId && Screen == MenuScreen.Armory && MathF.Abs(p.Y - dragY) > 34 * u)
            { scroll += p.Y < dragY ? 1 : -1; ClampScroll(); dragY = p.Y; dragged = true; btns = Layout(); }
            else if (e.Kind == PointerKind.Move && e.Id == downId && sliding) Volume = Math.Clamp((p.X - (SliderC.X - SliderHalf)) / (SliderHalf * 2), 0, 1);
            else if (e.Kind == PointerKind.Move) hover = HitBtn(btns, p);
            else if (e.Kind == PointerKind.Up && e.Id == downId)
            {
                sliding = false;
                int up = HitBtn(btns, p);
                if (up >= 0 && up == downBtn && !dragged) act = Activate(btns[up]);
                downId = long.MinValue; downBtn = -1;
            }
        }
        switch (act)
        {
            case MenuAction.OpenSettings: settingsFrom = Screen; Screen = MenuScreen.Settings; break;
            case MenuAction.Back: if (Screen == MenuScreen.Settings) Screen = settingsFrom; break;
            case MenuAction.Play: case MenuAction.Resume: case MenuAction.Restart: Open = false; break;
            case MenuAction.ToMenu: Screen = MenuScreen.Title; break;
        }
        return act;
    }

    void ClampScroll() { int rows = (Armory.PerKind + 2) / 3; var g = ArmoryGrid(); scroll = Math.Clamp(scroll, 0, Math.Max(0, rows - g.vis)); }

    MenuAction Activate(Btn b)
    {
        if (b.Disabled) return MenuAction.None;
        switch (b.Op)
        {
            case Op.Screen: Screen = (MenuScreen)b.Arg; if (Screen == MenuScreen.Armory) sel = Profile.Equipped[tab]; return MenuAction.Back;
            case Op.Level: SelectedLevel = b.Arg; return MenuAction.Play;
            case Op.Tab: tab = b.Arg; sel = Profile.Equipped[tab]; scroll = 0; return MenuAction.Back;
            case Op.Scroll: scroll += b.Arg; ClampScroll(); return MenuAction.Back;
            case Op.Card: sel = b.Arg; return MenuAction.Back;
            case Op.Buy:
            {
                sel = b.Arg; var d = Armory.Catalog[tab][sel];
                if (Profile.Owned[tab][sel]) { Profile.Equip(d); toast = Loc.T("EQUIPADO"); toastT = 1.6f; return MenuAction.Bought; }
                if (Profile.Buy(d)) { toast = Loc.T("COMPRADO"); toastT = 1.6f; return MenuAction.Bought; }
                toast = Loc.T("DINERO INSUFICIENTE"); toastT = 1.8f; return MenuAction.Denied;
            }
        }
        return b.Action;
    }

    int HitBtn(List<Btn> l, Vector2 p) { for (int i = 0; i < l.Count; i++) if (MathF.Abs(p.X - l[i].C.X) <= l[i].Half.X && MathF.Abs(p.Y - l[i].C.Y) <= l[i].Half.Y) return i; return -1; }

    public void Build(List<float> o, float time)
    {
        var cyan = new Vector3(0.35f, 0.85f, 1f); var gold = new Vector3(1f, 0.8f, 0.3f);
        // veil: strong on pause/settings, lighter on the title so the sea shows through
        Hud.Add(o, W * 0.5f, H * 0.5f, W * 0.5f, H * 0.5f, 2, 0, new(0.01f, 0.03f, 0.07f), Screen == MenuScreen.Title ? 0.45f : 0.62f, 0);
        if (Screen == MenuScreen.Title)
        {
            float ty = H * 0.24f;
            BitmapFont.DrawShadow(o, "BATTLESHIP", W * 0.5f, ty, 10 * u, new(1f, 1f, 1f), 1f);
            Hud.Add(o, W * 0.5f, ty + 46 * u, 190 * u, 1.5f * u, 2, 0, gold, 0.9f, 0);
            BitmapFont.DrawShadow(o, Loc.T("COMANDA TU FLOTA"), W * 0.5f, ty + 66 * u, 3.4f * u, gold, 0.9f);
        }
        else BitmapFont.DrawShadow(o, Screen switch { MenuScreen.Pause => Loc.T("PAUSA"), MenuScreen.Levels => Loc.T("SELECCIONA NIVEL"), MenuScreen.Armory => Loc.T("ARMAMENTO"), _ => Loc.T("AJUSTES") }, W * 0.5f, H * (Screen == MenuScreen.Armory ? 0.1f : Screen == MenuScreen.Levels ? 0.14f : 0.2f), (Screen is MenuScreen.Levels or MenuScreen.Armory ? 5f : 8f) * u, new(1, 1, 1), 1f);
        if (Screen is MenuScreen.Title or MenuScreen.Levels or MenuScreen.Armory)
        {
            string money = $"$ {Profile.Money}"; float mp = 3.6f * u;
            Hud.Add(o, W - 24 * u - (BitmapFont.Width(money, mp) + 20 * u) * 0.5f, 26 * u, (BitmapFont.Width(money, mp) + 20 * u) * 0.5f, 14 * u, 2, 0, new(0.02f, 0.06f, 0.1f), 0.8f, 8 * u);
            BitmapFont.DrawShadow(o, money, W - 34 * u - BitmapFont.Width(money, mp) * 0.5f, 26 * u, mp, new(0.5f, 1f, 0.55f), 1f);
        }

        if (Screen == MenuScreen.Settings)
        {
            BitmapFont.DrawShadow(o, Loc.T("VOLUMEN"), W * 0.5f - 190 * u, SliderC.Y, 3.6f * u, new(1, 1, 1), 0.95f);
            Hud.Add(o, SliderC.X, SliderC.Y, SliderHalf + 3 * u, 7 * u, 2, 0, new(0, 0, 0), 0.5f, 7 * u);
            Hud.Add(o, SliderC.X, SliderC.Y, SliderHalf, 5 * u, 4, Volume, cyan, 0.95f, 5 * u);
            var k = new Vector2(SliderC.X - SliderHalf + Volume * SliderHalf * 2, SliderC.Y);
            Hud.Add(o, k.X, k.Y, 13 * u, 13 * u, 0, 0, cyan, 0.2f); Hud.Add(o, k.X, k.Y, 9 * u, 9 * u, 0, 0, new(1, 1, 1), 1f);
            BitmapFont.DrawShadow(o, ((int)MathF.Round(Volume * 100)) + "%", SliderC.X + SliderHalf + 44 * u, SliderC.Y, 3.2f * u, new(1, 1, 1), 0.8f);
            Hud.Add(o, QualityC.X, QualityC.Y, 150 * u, 22 * u, 2, 0, new(0.04f, 0.1f, 0.18f), 0.8f, 10 * u);
            BitmapFont.DrawShadow(o, Loc.T("CALIDAD: {0}", Loc.T(Quality.Label)), QualityC.X, QualityC.Y, 3.4f * u, gold, 1f);
            Hud.Add(o, ToggleC.X, ToggleC.Y, 150 * u, 22 * u, 2, 0, new(0.04f, 0.1f, 0.18f), 0.8f, 10 * u);
            Hud.Add(o, ToggleC.X, ToggleC.Y, 150 * u, 22 * u, 2, 0, Bloom ? cyan : new(0.4f, 0.4f, 0.45f), 0.0f, 10 * u);
            BitmapFont.DrawShadow(o, Loc.T("BLOOM: {0}", Loc.T(Bloom ? "SI" : "NO")), ToggleC.X, ToggleC.Y, 3.4f * u, Bloom ? cyan : new(0.7f, 0.7f, 0.75f), 1f);
            Hud.Add(o, LangC.X, LangC.Y, 150 * u, 22 * u, 2, 0, new(0.04f, 0.1f, 0.18f), 0.8f, 10 * u);
            BitmapFont.DrawShadow(o, Loc.T("IDIOMA: {0}", Loc.Label), LangC.X, LangC.Y, 3.4f * u, new(0.4f, 0.9f, 1f), 1f);
        }

        var btns = Layout();
        if (Screen == MenuScreen.Armory) DrawArmoryCards(o, time, gold);
        if (toastT > 0f) BitmapFont.DrawShadow(o, toast, W * 0.5f, H * 0.955f, 3.4f * u, toast == Loc.T("DINERO INSUFICIENTE") ? new(1f, 0.4f, 0.4f) : new(0.5f, 1f, 0.55f), MathF.Min(1f, toastT * 2f));
        for (int i = 0; i < btns.Count; i++)
        {
            var b = btns[i]; bool pressed = i == downBtn && !b.Disabled, hot = (i == hover || pressed) && !b.Disabled;
            switch (b.Kind)
            {
                case Kind.Level: DrawLevel(o, b, hot, pressed, gold, cyan); continue;
                case Kind.Tab:
                {
                    bool active = b.Arg == tab;
                    Hud.Add(o, b.C.X, b.C.Y, b.Half.X, b.Half.Y, 2, 0, active ? cyan * 0.75f : new(0.2f, 0.3f, 0.4f), active ? 0.95f : 0.7f, 8 * u);
                    Hud.Add(o, b.C.X, b.C.Y, b.Half.X - 2 * u, b.Half.Y - 2 * u, 2, 0, active ? new(0.06f, 0.18f, 0.3f) : new(0.03f, 0.07f, 0.12f), 0.95f, 7 * u);
                    BitmapFont.DrawShadow(o, b.Label, b.C.X, b.C.Y, 2.6f * u, active ? gold : new(0.8f, 0.85f, 0.9f), 1f); continue;
                }
            }
            Hud.Add(o, b.C.X, b.C.Y + 4 * u, b.Half.X + 2 * u, b.Half.Y + 2 * u, 2, 0, new(0, 0, 0), 0.35f, 12 * u);
            Hud.Add(o, b.C.X, b.C.Y, b.Half.X, b.Half.Y, 2, 0, (b.Disabled ? new Vector3(0.3f, 0.35f, 0.4f) : cyan) * (hot ? 0.8f : 0.5f), 0.95f, 12 * u);
            Hud.Add(o, b.C.X, b.C.Y, b.Half.X - 2.5f * u, b.Half.Y - 2.5f * u, 2, 0, pressed ? new(0.1f, 0.25f, 0.38f) : new(0.03f, 0.08f, 0.15f), 0.93f, 10 * u);
            Hud.Add(o, b.C.X, b.C.Y - b.Half.Y * 0.45f, b.Half.X - 10 * u, b.Half.Y * 0.4f, 2, 0, new(1, 1, 1), 0.06f, 8 * u);
            BitmapFont.DrawShadow(o, b.Label, b.C.X, b.C.Y, (b.Kind == Kind.Buy ? 2.8f : b.Op == Op.Scroll ? 2.4f : 3.4f) * u, hot ? gold : b.Disabled ? new(0.6f, 0.65f, 0.7f) : new(1, 1, 1), 1f);
        }
    }

    void DrawLevel(List<float> o, Btn b, bool hot, bool pressed, Vector3 gold, Vector3 cyan)
    {
        bool locked = b.Disabled, done = b.Arg < Profile.Unlocked, cur = b.Arg == Profile.Unlocked;
        var edge = locked ? new Vector3(0.25f, 0.3f, 0.36f) : done ? gold : cyan;
        Hud.Add(o, b.C.X, b.C.Y + 3 * u, b.Half.X + 1.5f * u, b.Half.Y + 1.5f * u, 2, 0, new(0, 0, 0), 0.35f, 10 * u);
        Hud.Add(o, b.C.X, b.C.Y, b.Half.X, b.Half.Y, 2, 0, edge * (hot ? 0.95f : cur ? 0.85f : 0.55f), 0.95f, 10 * u);
        Hud.Add(o, b.C.X, b.C.Y, b.Half.X - 2.2f * u, b.Half.Y - 2.2f * u, 2, 0, pressed ? new(0.1f, 0.25f, 0.38f) : new(0.03f, 0.08f, 0.15f), 0.94f, 8 * u);
        BitmapFont.DrawShadow(o, b.Label, b.C.X, b.C.Y - 10 * u, 6f * u, locked ? new(0.45f, 0.5f, 0.55f) : hot ? gold : new(1, 1, 1), 1f);
        string sub = locked ? Loc.T("BLOQUEADO") : Profile.BestScore[b.Arg] > 0 ? Loc.T("REC {0}", Profile.BestScore[b.Arg]) : Loc.T("{0} OLEADAS", b.Arg + 1);
        BitmapFont.DrawShadow(o, sub, b.C.X, b.C.Y + 22 * u, 1.6f * u, locked ? new(0.4f, 0.45f, 0.5f) : new(0.7f, 0.85f, 0.95f), 0.9f);
    }

    static readonly string[] KindTitle = ["TORPEDO", "MISIL", "AVION"];

    void DrawArmoryCards(List<float> o, float time, Vector3 gold)
    {
        var (cw, ch, gx, gy, x0, y0, vis) = ArmoryGrid(); var cat = Armory.Catalog[tab];
        for (int r = 0; r < vis; r++)
            for (int c = 0; c < 3; c++)
            {
                int i = (scroll + r) * 3 + c; if (i >= Armory.PerKind) continue;
                var d = cat[i]; bool owned = Profile.Owned[tab][i], eq = Profile.Equipped[tab] == i; var t = d.Tint;
                float cx = x0 + c * (cw + gx), cy = y0 + r * (ch + gy), hw = cw * 0.5f, hh = ch * 0.5f, pulse = 0.5f + 0.5f * MathF.Sin(time * 2.4f + i * 0.8f);
                float tierK = i / 19f;
                // frame: tier-coloured rim (gold when equipped), dark glass body, header band
                Hud.Add(o, cx, cy + 4 * u, hw + 2 * u, hh + 2 * u, 2, 0, new(0, 0, 0), 0.4f, 14 * u);
                Hud.Add(o, cx, cy, hw + 1.5f * u, hh + 1.5f * u, 2, 0, eq ? new Vector3(1f, 0.85f, 0.35f) : t * (0.55f + 0.35f * tierK), 0.95f, 14 * u);
                Hud.Add(o, cx, cy, hw - 1.5f * u, hh - 1.5f * u, 2, 0, new(0.025f, 0.06f, 0.11f), 0.97f, 12 * u);
                Hud.Add(o, cx, cy - hh + 24 * u, hw - 3 * u, 22 * u, 2, 0, t * 0.22f, 0.9f, 10 * u);
                if (i >= 15) Hud.Add(o, cx, cy, hw + 7 * u, hh + 7 * u, 1, 0, t, 0.12f + 0.16f * pulse, 5 * u);   // legendary aura
                // icon medallion
                float ix = cx - hw + 34 * u, iy = cy - hh + 36 * u;
                Hud.Add(o, ix, iy, 25 * u + 2 * pulse * u, 25 * u + 2 * pulse * u, 0, 0, t, (owned ? 0.20f : 0.08f) + 0.10f * tierK);
                Hud.Add(o, ix, iy, 22 * u, 22 * u, 1, 0, t, 0.85f, 2f * u);
                Hud.Add(o, ix, iy, 20 * u, 20 * u, 5, tab + 1, t * (owned ? 1f : 0.85f), owned ? 1f : 0.8f);
                // title, rank pips, lore
                float tx = cx - hw + 66 * u;
                BitmapFont.Draw(o, Loc.Name(tab, i, d.Name).ToUpperInvariant(), tx, cy - hh + 16 * u, 3f * u, t, 1f, BitmapFont.Align.Left);
                BitmapFont.Draw(o, Loc.T("{0} RANGO {1}", Loc.T(KindTitle[tab]), i + 1), tx, cy - hh + 33 * u, 1.5f * u, new(0.65f, 0.78f, 0.9f), 0.9f, BitmapFont.Align.Left);
                for (int pip = 0; pip < 5; pip++) Hud.Add(o, tx + 5 * u + pip * 9 * u, cy - hh + 49 * u, 3 * u, 3 * u, 0, 0, pip <= i / 4 ? t : new(0.2f, 0.28f, 0.36f), 0.95f);
                float lx = cx - hw + 10 * u, lw = hw * 2 - 20 * u; int ly = 0;
                foreach (var line in Wrap(Loc.Lore(tab, i, Armory.Lore[tab][i]), lw, 1.45f * u)) { BitmapFont.Draw(o, line, lx, cy - hh + 70 * u + ly++ * 12 * u, 1.45f * u, new(0.85f, 0.9f, 0.95f), 0.9f, BitmapFont.Align.Left); }
                // stat bars with numbers
                float baseDmg = Armory.BaseDamage[tab], dmg = baseDmg * d.DamageMul, cd = Armory.BaseCooldown[tab] * d.CooldownMul;
                float maxDmg = baseDmg * cat[^1].DamageMul, minCd = Armory.BaseCooldown[tab] * cat[^1].CooldownMul, baseCd = Armory.BaseCooldown[tab];
                float sx = cx - hw + 10 * u, sy = cy + 14 * u, bw = hw * 2 - 20 * u - 74 * u - 44 * u;
                StatBar(o, Loc.T("DANO"), sx, sy, bw, dmg / maxDmg, $"{dmg:0}", new(1f, 0.45f, 0.35f));
                StatBar(o, Loc.T("RECARGA"), sx, sy + 13 * u, bw, 1f - (cd - minCd) / (baseCd - minCd + 1e-3f) * 0.85f, $"{cd:0.0}S", new(0.4f, 0.9f, 1f));
                StatBar(o, Loc.T(tab == 0 ? "TORPEDOS" : tab == 1 ? "MISILES" : "BOMBAS"), sx, sy + 26 * u, bw, d.Count / (float)cat[^1].Count, $"{d.Count}", new(1f, 0.85f, 0.4f));
            }
        string pageText = $"{scroll * 3 + 1}-{Math.Min(Armory.PerKind, (scroll + vis) * 3)} / {Armory.PerKind}";
        BitmapFont.DrawShadow(o, pageText, W * 0.5f - 80 * u, H * 0.94f, 2.6f * u, new(0.7f, 0.85f, 0.95f), 0.9f);
    }

    static List<string> Wrap(string text, float width, float p)
    {
        var lines = new List<string>(); string cur = "";
        foreach (var word in text.ToUpperInvariant().Split(' '))
        {
            var next = cur.Length == 0 ? word : cur + " " + word;
            if (BitmapFont.Width(next, p) > width && cur.Length > 0) { lines.Add(cur); cur = word; } else cur = next;
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }

    void StatBar(List<float> o, string label, float x, float y, float bw, float frac, string value, Vector3 c)
    {
        BitmapFont.Draw(o, label, x, y, 1.5f * u, new(0.75f, 0.85f, 0.95f), 0.95f, BitmapFont.Align.Left);
        float bx = x + 74 * u; frac = Math.Clamp(frac, 0.04f, 1f);
        Hud.Add(o, bx + bw * 0.5f, y, bw * 0.5f + 1.5f * u, 4 * u, 2, 0, new(0, 0, 0), 0.55f, 4 * u);
        Hud.Add(o, bx + bw * 0.5f, y, bw * 0.5f, 3 * u, 4, frac, c, 0.95f, 3 * u);
        BitmapFont.Draw(o, value, bx + bw + 8 * u, y, 1.6f * u, new(1, 1, 1), 1f, BitmapFont.Align.Left);
    }
}
