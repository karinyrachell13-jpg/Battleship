using System.Runtime.InteropServices.JavaScript;
using Battleship.App;
using Battleship.Game;

namespace Battleship.Web;

public static partial class WebEntry
{
    static Func<bool>? step;
    [JSImport("setLang", "bs")] static partial void JsSetLang(string l);

    public static void Main() { }   // the page drives everything (main.js)

    /// <summary>Called by main.js once WebGPU is up and the asset files are in the virtual file system.</summary>
    [JSExport] public static void Start()
    {
        Loc.Changed = l => JsSetLang(l == Lang.Es ? "es" : "en");   // remembered in localStorage, shared with the promo site
        ShaderTable.Register();
        Audio.OutFactory = () => new WebAudioOut();
        GameMain.Run(() => new WebWindow(), _ => new WebGpuRenderer(), (frame, closing, shutdown) => step = frame);
    }

    [JSExport] public static bool Frame() => step?.Invoke() ?? false;
    [JSExport] public static void Pointer(int kind, int id, double x, double y) => WebWindow.Instance?.OnPointer(kind, id, (float)x, (float)y);
    [JSExport] public static void Key(int code, bool down) => WebWindow.Instance?.OnKey(code, down);
    [JSExport] public static void Wheel(double dy) => WebWindow.Instance?.OnWheel((float)dy);
}
