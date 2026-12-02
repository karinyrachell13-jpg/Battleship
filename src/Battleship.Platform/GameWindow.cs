using SDL3;

namespace Battleship.Platform;

/// <summary>SDL3 window with a Vulkan surface; mouse events are mapped to touch-like pointers.</summary>
public enum PointerKind { Down, Move, Up }
public readonly record struct PointerEvent(PointerKind Kind, long Id, float X, float Y);

public sealed class GameWindow : IDisposable
{
    public IntPtr Handle { get; }
    public bool ShouldClose { get; set; }
    public bool Resized { get; set; }
    public readonly HashSet<SDL.Keycode> Down = new();
    public float WheelDelta;
    /// <summary>Touch fingers and the mouse (id -1, left button) as unified pointers, in pixels. Cleared at each Pump.</summary>
    public readonly List<PointerEvent> PointerEvents = new();
    public readonly HashSet<SDL.Keycode> KeyPressed = new();
    bool mouseDown;

    public GameWindow(string title, int width, int height)
    {
        SDL.SetHint("SDL_TOUCH_MOUSE_EVENTS", "0");
        SDL.SetHint("SDL_MOUSE_TOUCH_EVENTS", "0");
        if (!SDL.Init(SDL.InitFlags.Video | SDL.InitFlags.Events))
            throw new InvalidOperationException("SDL_Init failed: " + SDL.GetError());
        string?[] candidates = [Environment.GetEnvironmentVariable("SDL_VULKAN_LIBRARY"),
            "/usr/local/lib/libMoltenVK.dylib", "/opt/local/lib/libMoltenVK.dylib", null];
        if (!candidates.Any(c => (c is null || File.Exists(c)) && SDL.VulkanLoadLibrary(c)))
            throw new InvalidOperationException("SDL_Vulkan_LoadLibrary failed: " + SDL.GetError());
        Handle = SDL.CreateWindow(title, width, height, SDL.WindowFlags.Vulkan | SDL.WindowFlags.Resizable | SDL.WindowFlags.HighPixelDensity);
        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException("SDL_CreateWindow failed: " + SDL.GetError());
    }

    public string[] GetVulkanInstanceExtensions() => SDL.VulkanGetInstanceExtensions(out _);

    public IntPtr CreateSurface(IntPtr vkInstance)
    {
        if (!SDL.VulkanCreateSurface(Handle, vkInstance, IntPtr.Zero, out var surface))
            throw new InvalidOperationException("SDL_Vulkan_CreateSurface failed: " + SDL.GetError());
        return surface;
    }

    public void DestroySurface(IntPtr vkInstance, IntPtr surface) => SDL.VulkanDestroySurface(vkInstance, surface, IntPtr.Zero);

    public (int w, int h) PixelSize
    {
        get { SDL.GetWindowSizeInPixels(Handle, out int w, out int h); return (w, h); }
    }

    public void SetTitle(string t) => SDL.SetWindowTitle(Handle, t);

    public void Pump()
    {
        PointerEvents.Clear(); KeyPressed.Clear();
        var (pw, ph) = PixelSize;
        SDL.GetWindowSize(Handle, out int ww, out int wh);
        float sx = ww > 0 ? (float)pw / ww : 1f, sy = wh > 0 ? (float)ph / wh : 1f;
        while (SDL.PollEvent(out SDL.Event e))
        {
            var t = (SDL.EventType)e.Type;
            if (t == SDL.EventType.Quit || t == SDL.EventType.WindowCloseRequested) ShouldClose = true;
            else if (t == SDL.EventType.WindowPixelSizeChanged) Resized = true;
            else if (t == SDL.EventType.FingerDown) PointerEvents.Add(new(PointerKind.Down, (long)e.TFinger.FingerID, e.TFinger.X * pw, e.TFinger.Y * ph));
            else if (t == SDL.EventType.FingerMotion) PointerEvents.Add(new(PointerKind.Move, (long)e.TFinger.FingerID, e.TFinger.X * pw, e.TFinger.Y * ph));
            else if (t == SDL.EventType.FingerUp || t == SDL.EventType.FingerCanceled) PointerEvents.Add(new(PointerKind.Up, (long)e.TFinger.FingerID, e.TFinger.X * pw, e.TFinger.Y * ph));
            else if (t == SDL.EventType.MouseButtonDown && e.Button.Button == 1) { mouseDown = true; PointerEvents.Add(new(PointerKind.Down, -1, e.Button.X * sx, e.Button.Y * sy)); }
            else if (t == SDL.EventType.MouseButtonUp && e.Button.Button == 1) { mouseDown = false; PointerEvents.Add(new(PointerKind.Up, -1, e.Button.X * sx, e.Button.Y * sy)); }
            else if (t == SDL.EventType.MouseMotion && mouseDown) PointerEvents.Add(new(PointerKind.Move, -1, e.Motion.X * sx, e.Motion.Y * sy));
            else if (t == SDL.EventType.KeyDown) { if (!e.Key.Repeat) KeyPressed.Add(e.Key.Key); Down.Add(e.Key.Key); }
            else if (t == SDL.EventType.KeyUp) Down.Remove(e.Key.Key);
            else if (t == SDL.EventType.MouseWheel) WheelDelta += e.Wheel.Y;
        }
    }

    public void Dispose()
    {
        SDL.DestroyWindow(Handle);
        SDL.VulkanUnloadLibrary();
        SDL.Quit();
    }
}
