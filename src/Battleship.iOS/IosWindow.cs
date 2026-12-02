using System.Runtime.InteropServices;
using Battleship.Platform;
using Silk.NET.Core.Contexts;
using Silk.NET.Core.Loader;
using Silk.NET.Vulkan;

namespace Battleship.IOS;

/// <summary>Vulkan on iOS: MoltenVK is statically linked, so every entry point is resolved through its vkGetInstanceProcAddr.</summary>
static unsafe class IosVulkan
{
    [DllImport("__Internal")] static extern IntPtr vkGetInstanceProcAddr(IntPtr instance, byte* name);

    static IntPtr instance;

    public static IntPtr Resolve(IntPtr inst, string name)
    {
        if (name == "vkCreateInstance") return (IntPtr)(delegate* unmanaged<void*, void*, IntPtr*, int>)&CreateInstanceHook;
        if (inst == IntPtr.Zero) inst = instance;
        var p = Marshal.StringToCoTaskMemUTF8(name);
        try { return vkGetInstanceProcAddr(inst, (byte*)p); } finally { Marshal.FreeCoTaskMem(p); }
    }

    // MoltenVK hands out instance/device entry points only for a live VkInstance, so remember the one the renderer creates.
    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    static int CreateInstanceHook(void* createInfo, void* allocator, IntPtr* pInstance)
    {
        var p = Marshal.StringToCoTaskMemUTF8("vkCreateInstance");
        IntPtr fn;
        try { fn = vkGetInstanceProcAddr(IntPtr.Zero, (byte*)p); } finally { Marshal.FreeCoTaskMem(p); }
        int r = ((delegate* unmanaged<void*, void*, IntPtr*, int>)fn)(createInfo, allocator, pInstance);
        if (r == 0) instance = *pInstance;
        return r;
    }

    sealed class Ctx : INativeContext
    {
        public IntPtr GetProcAddress(string proc, int? slot = default) { var a = Resolve(IntPtr.Zero, proc); if (a == IntPtr.Zero) throw new SymbolLoadingException(proc); return a; }
        public bool TryGetProcAddress(string proc, out IntPtr addr, int? slot = default) { addr = Resolve(IntPtr.Zero, proc); return addr != IntPtr.Zero; }
        public void Dispose() { }
    }

    public static Vk CreateApi() => new Vk(new Ctx());
}

/// <summary>GameWindow over the UIKit Metal view: touches come from the main thread through a queue, the game loop runs on its own thread.</summary>
public sealed unsafe class IosWindow : GameWindow
{
    readonly MetalView view;
    int lastW, lastH;
    public IosWindow(MetalView v) { view = v; lastW = v.DrawableWidth; lastH = v.DrawableHeight; }
    public override IntPtr Handle => view.Handle.Handle;

    public override string[] GetVulkanInstanceExtensions() => ["VK_KHR_surface", "VK_EXT_metal_surface"];

    struct MetalSurfaceCreateInfo { public int SType; public IntPtr PNext; public uint Flags; public IntPtr PLayer; }

    public override IntPtr CreateSurface(IntPtr vkInstance)
    {
        var fn = (delegate* unmanaged<IntPtr, MetalSurfaceCreateInfo*, IntPtr, ulong*, int>)IosVulkan.Resolve(vkInstance, "vkCreateMetalSurfaceEXT");
        if (fn == null) throw new InvalidOperationException("vkCreateMetalSurfaceEXT not found in MoltenVK");
        var ci = new MetalSurfaceCreateInfo { SType = 1000217000, PLayer = view.Layer.Handle };
        ulong surface; int r = fn(vkInstance, &ci, IntPtr.Zero, &surface);
        if (r != 0) throw new InvalidOperationException("vkCreateMetalSurfaceEXT failed: " + r);
        return (IntPtr)(long)surface;
    }

    public override void DestroySurface(IntPtr vkInstance, IntPtr surface)
    {
        var fn = (delegate* unmanaged<IntPtr, ulong, IntPtr, void>)IosVulkan.Resolve(vkInstance, "vkDestroySurfaceKHR");
        if (fn != null) fn(vkInstance, (ulong)(long)surface, IntPtr.Zero);
    }

    public override (int w, int h) PixelSize => (view.DrawableWidth, view.DrawableHeight);

    public override void Pump()
    {
        PointerEvents.Clear(); KeyPressed.Clear();
        while (view.Touches.TryDequeue(out var e)) PointerEvents.Add(e);
        if (view.DrawableWidth != lastW || view.DrawableHeight != lastH) { lastW = view.DrawableWidth; lastH = view.DrawableHeight; Resized = true; }
    }

    public override void Dispose() { }
}
