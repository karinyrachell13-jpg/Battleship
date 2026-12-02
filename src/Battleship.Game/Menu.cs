using System.Numerics;
using Battleship.Platform;

namespace Battleship.Game;

public enum MenuAction { None, Play, Resume, Restart, ToMenu, OpenSettings, Back, Quit }
public enum MenuScreen { Title, Pause, Settings }

/// <summary>Title / pause / settings screens: pixel-font buttons, a volume slider and a bloom toggle. Pointer driven (mouse or touch).</summary>
public sealed class Menu
{
    public bool Open = true; public MenuScreen Screen = MenuScreen.Title; MenuScreen settingsFrom = MenuScreen.Title;
    public float Volume = 0.8f; public bool Bloom = true;
    float W, H, u; long downId = long.MinValue; int downBtn = -1; bool sliding; int hover = -1;

    record struct Btn(string Label, MenuAction Action, Vector2 C, Vector2 Half);

    List<Btn> Layout()
    {
        var l = new List<Btn>(); float cx = W * 0.5f, bh = 24 * u, bw = 150 * u, y = H * 0.50f, gap = 58 * u;
        switch (Screen)
        {
            case MenuScreen.Title:
                l.Add(new("JUGAR", MenuAction.Play, new(cx, y), new(bw, bh))); l.Add(new("AJUSTES", MenuAction.OpenSettings, new(cx, y + gap), new(bw, bh))); l.Add(new("SALIR", MenuAction.Quit, new(cx, y + gap * 2), new(bw, bh))); break;
            case MenuScreen.Pause:
                y = H * 0.40f;
                l.Add(new("REANUDAR", MenuAction.Resume, new(cx, y), new(bw, bh))); l.Add(new("REINICIAR", MenuAction.Restart, new(cx, y + gap), new(bw, bh)));
                l.Add(new("AJUSTES", MenuAction.OpenSettings, new(cx, y + gap * 2), new(bw, bh))); l.Add(new("MENU PRINCIPAL", MenuAction.ToMenu, new(cx, y + gap * 3), new(bw, bh))); break;
            default:
                l.Add(new("ATRAS", MenuAction.Back, new(cx, H * 0.83f), new(bw, bh))); break;
        }
        return l;
    }

    // settings widgets
    Vector2 SliderC => new(W * 0.5f + 40 * u, H * 0.40f); float SliderHalf => 130 * u;
    Vector2 QualityC => new(W * 0.5f, H * 0.53f);
    Vector2 ToggleC => new(W * 0.5f, H * 0.66f);

    public void OpenPause() { Open = true; Screen = MenuScreen.Pause; }
    public void OpenTitle() { Open = true; Screen = MenuScreen.Title; }

    public MenuAction Update(IReadOnlyList<PointerEvent> events, int w, int h)
    {
        W = w; H = h; u = h / 540f; var btns = Layout(); var act = MenuAction.None;
        foreach (var e in events)
        {
            var p = new Vector2(e.X, e.Y);
            if (e.Kind == PointerKind.Down)
            {
                downId = e.Id; downBtn = HitBtn(btns, p);
                if (Screen == MenuScreen.Settings)
                {
                    if (MathF.Abs(p.X - SliderC.X) <= SliderHalf + 12 * u && MathF.Abs(p.Y - SliderC.Y) <= 22 * u) { sliding = true; Volume = Math.Clamp((p.X - (SliderC.X - SliderHalf)) / (SliderHalf * 2), 0, 1); }
                    else if (MathF.Abs(p.X - QualityC.X) <= 150 * u && MathF.Abs(p.Y - QualityC.Y) <= 24 * u) { Quality.Cycle(); Bloom = Quality.DefaultBloom; }
                    else if (MathF.Abs(p.X - ToggleC.X) <= 150 * u && MathF.Abs(p.Y - ToggleC.Y) <= 24 * u) Bloom = !Bloom;
                }
            }
            else if (e.Kind == PointerKind.Move && e.Id == downId && sliding) Volume = Math.Clamp((p.X - (SliderC.X - SliderHalf)) / (SliderHalf * 2), 0, 1);
            else if (e.Kind == PointerKind.Move) hover = HitBtn(btns, p);
            else if (e.Kind == PointerKind.Up && e.Id == downId)
            {
                sliding = false;
                int up = HitBtn(btns, p);
                if (up >= 0 && up == downBtn) act = btns[up].Action;
                downId = long.MinValue; downBtn = -1;
            }
        }
        switch (act)
        {
            case MenuAction.OpenSettings: settingsFrom = Screen; Screen = MenuScreen.Settings; break;
            case MenuAction.Back: Screen = settingsFrom; break;
            case MenuAction.Play: case MenuAction.Resume: case MenuAction.Restart: Open = false; break;
            case MenuAction.ToMenu: Screen = MenuScreen.Title; break;
        }
        return act;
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
            BitmapFont.DrawShadow(o, "COMANDA TU FLOTA", W * 0.5f, ty + 66 * u, 3.4f * u, gold, 0.9f);
        }
        else BitmapFont.DrawShadow(o, Screen == MenuScreen.Pause ? "PAUSA" : "AJUSTES", W * 0.5f, H * (Screen == MenuScreen.Pause ? 0.2f : 0.2f), 8 * u, new(1, 1, 1), 1f);

        if (Screen == MenuScreen.Settings)
        {
            BitmapFont.DrawShadow(o, "VOLUMEN", W * 0.5f - 190 * u, SliderC.Y, 3.6f * u, new(1, 1, 1), 0.95f);
            Hud.Add(o, SliderC.X, SliderC.Y, SliderHalf + 3 * u, 7 * u, 2, 0, new(0, 0, 0), 0.5f, 7 * u);
            Hud.Add(o, SliderC.X, SliderC.Y, SliderHalf, 5 * u, 4, Volume, cyan, 0.95f, 5 * u);
            var k = new Vector2(SliderC.X - SliderHalf + Volume * SliderHalf * 2, SliderC.Y);
            Hud.Add(o, k.X, k.Y, 13 * u, 13 * u, 0, 0, cyan, 0.2f); Hud.Add(o, k.X, k.Y, 9 * u, 9 * u, 0, 0, new(1, 1, 1), 1f);
            BitmapFont.DrawShadow(o, ((int)MathF.Round(Volume * 100)) + "%", SliderC.X + SliderHalf + 44 * u, SliderC.Y, 3.2f * u, new(1, 1, 1), 0.8f);
            Hud.Add(o, QualityC.X, QualityC.Y, 150 * u, 22 * u, 2, 0, new(0.04f, 0.1f, 0.18f), 0.8f, 10 * u);
            BitmapFont.DrawShadow(o, "CALIDAD: " + Quality.Label, QualityC.X, QualityC.Y, 3.4f * u, gold, 1f);
            Hud.Add(o, ToggleC.X, ToggleC.Y, 150 * u, 22 * u, 2, 0, new(0.04f, 0.1f, 0.18f), 0.8f, 10 * u);
            Hud.Add(o, ToggleC.X, ToggleC.Y, 150 * u, 22 * u, 2, 0, Bloom ? cyan : new(0.4f, 0.4f, 0.45f), 0.0f, 10 * u);
            BitmapFont.DrawShadow(o, "BLOOM: " + (Bloom ? "SI" : "NO"), ToggleC.X, ToggleC.Y, 3.4f * u, Bloom ? cyan : new(0.7f, 0.7f, 0.75f), 1f);
        }

        var btns = Layout();
        for (int i = 0; i < btns.Count; i++)
        {
            var b = btns[i]; bool pressed = i == downBtn, hot = i == hover || pressed;
            Hud.Add(o, b.C.X, b.C.Y + 4 * u, b.Half.X + 2 * u, b.Half.Y + 2 * u, 2, 0, new(0, 0, 0), 0.35f, 12 * u);
            Hud.Add(o, b.C.X, b.C.Y, b.Half.X, b.Half.Y, 2, 0, cyan * (hot ? 0.8f : 0.5f), 0.95f, 12 * u);
            Hud.Add(o, b.C.X, b.C.Y, b.Half.X - 2.5f * u, b.Half.Y - 2.5f * u, 2, 0, pressed ? new(0.1f, 0.25f, 0.38f) : new(0.03f, 0.08f, 0.15f), 0.93f, 10 * u);
            Hud.Add(o, b.C.X, b.C.Y - b.Half.Y * 0.45f, b.Half.X - 10 * u, b.Half.Y * 0.4f, 2, 0, new(1, 1, 1), 0.06f, 8 * u);
            BitmapFont.DrawShadow(o, b.Label, b.C.X, b.C.Y, 3.4f * u, hot ? gold : new(1, 1, 1), 1f);
        }
    }
}
