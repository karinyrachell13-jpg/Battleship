using SDL3;

namespace Battleship.Platform;

public enum PointerKind { Down, Move, Up }
public readonly record struct PointerEvent(PointerKind Kind, long Id, float X, float Y);

/// <summary>Platform window with a Vulkan surface. Implementations: <see cref="SdlWindow"/> (desktop/Android) and the UIKit one in the iOS app.
/// Pointers are unified: touch fingers and the mouse (id -1) arrive as <see cref="PointerEvent"/> in pixels, cleared at each <see cref="Pump"/>.</summary>
public abstract class GameWindow : IDisposable
{
    public abstract IntPtr Handle { get; }
    public bool ShouldClose { get; set; }
    public bool Resized { get; set; }
    public readonly HashSet<SDL.Keycode> Down = new();
    public float WheelDelta;
    public readonly List<PointerEvent> PointerEvents = new();
    public readonly HashSet<SDL.Keycode> KeyPressed = new();

    public abstract string[] GetVulkanInstanceExtensions();
    public abstract IntPtr CreateSurface(IntPtr vkInstance);
    public abstract void DestroySurface(IntPtr vkInstance, IntPtr surface);
    public abstract (int w, int h) PixelSize { get; }
    public virtual void SetTitle(string t) { }
    public abstract void Pump();
    public abstract void Dispose();
}
