using System.Runtime.InteropServices.JavaScript;
using Battleship.Platform;
using SDL3;

namespace Battleship.Web;

/// <summary>The browser canvas as a <see cref="GameWindow"/>: pointer events and keys are pushed by main.js between frames.</summary>
public sealed partial class WebWindow : GameWindow
{
    public static WebWindow? Instance;
    public WebWindow() { Instance = this; }
    public override IntPtr Handle => IntPtr.Zero;
    public override string[] GetVulkanInstanceExtensions() => [];
    public override IntPtr CreateSurface(IntPtr vkInstance) => IntPtr.Zero;
    public override void DestroySurface(IntPtr vkInstance, IntPtr surface) { }
    public override (int w, int h) PixelSize { get { int p = Gpu.FitCanvas(); return (p >> 16, p & 0xFFFF); } }
    public override void SetTitle(string t) => JsSetTitle(t);
    readonly List<PointerEvent> pendingPtr = new(); readonly List<(int, bool)> pendingKeys = new(); float pendingWheel;
    public override void Pump()
    {
        PointerEvents.Clear(); KeyPressed.Clear();
        PointerEvents.AddRange(pendingPtr); pendingPtr.Clear();
        foreach (var (c, d) in pendingKeys) { var k = (SDL.Keycode)c; if (d) { if (Down.Add(k)) KeyPressed.Add(k); } else Down.Remove(k); }
        pendingKeys.Clear(); WheelDelta += pendingWheel; pendingWheel = 0;
    }
    public override void Dispose() { }

    public void OnPointer(int kind, int id, float x, float y) => pendingPtr.Add(new PointerEvent((PointerKind)kind, id, x, y));
    public void OnKey(int code, bool down) => pendingKeys.Add((code, down));
    public void OnWheel(float dy) => pendingWheel += dy;

    [JSImport("setTitle", "bs")] static partial void JsSetTitle(string t);
}
