using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;
using Battleship.App;
using Battleship.Platform;
using Battleship.Render;

namespace Battleship.IOS;

public static class Entry
{
    static void Main(string[] args)
    {
        // Vulkan comes from the statically linked MoltenVK, audio from AVAudioEngine, caches live in Library/Caches
        Renderer.VkApiFactory = IosVulkan.CreateApi;
        Audio.OutFactory = () => new IosAudioOut();
        ModelCacheDir();
        if (Environment.GetEnvironmentVariable("BATTLESHIP_QUALITY") == null) Environment.SetEnvironmentVariable("BATTLESHIP_QUALITY", "High");
        UIApplication.Main(args, null, typeof(AppDelegate));
    }

    static void ModelCacheDir()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "cache");
        Directory.CreateDirectory(dir); ModelAssetCache.Set(dir);
    }
}

static class ModelAssetCache { public static void Set(string dir) => Battleship.Render.GlbLoader.CacheDirOverride = dir; }

[Register("AppDelegate")]
public class AppDelegate : UIApplicationDelegate
{
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        UIApplication.SharedApplication.IdleTimerDisabled = true;
        return true;
    }
}

/// <summary>iOS 26+ requires the UIScene lifecycle: the window is created when the scene connects.</summary>
[Register("SceneDelegate")]
public class SceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    [Export("window")] public UIWindow? Window { get; set; }

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene ws) return;
        Window = new UIWindow(ws) { BackgroundColor = UIColor.Black, RootViewController = new MetalViewController() };
        Window.MakeKeyAndVisible();
    }
}

public sealed class MetalViewController : UIViewController
{
    IosWindow? win; bool started;
    public override void LoadView() { View = new MetalView(UIScreen.MainScreen.Bounds); }
    public override bool PrefersStatusBarHidden() => true;
    public override bool PrefersHomeIndicatorAutoHidden => true;
    public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        var v = (MetalView)View!;
        v.SyncDrawable();
        if (started || v.DrawableWidth < 2) return;
        started = true; win = new IosWindow(v);
        var t = new Thread(() =>
        {
            try { GameMain.Run(() => win); }
            catch (Exception e) { Console.WriteLine("FATAL: " + e); }
            Environment.Exit(0);
        }, 64 * 1024 * 1024) { IsBackground = true, Name = "game" };
        t.Start();
    }
}

/// <summary>UIView backed by a CAMetalLayer (MoltenVK renders into it); collects multitouch.</summary>
[Register("MetalView")]
public sealed class MetalView : UIView
{
    [Export("layerClass")] public static Class LayerClass() => new Class(typeof(CAMetalLayer));
    public volatile int DrawableWidth, DrawableHeight;
    public readonly System.Collections.Concurrent.ConcurrentQueue<PointerEvent> Touches = new();
    public MetalView(CGRect frame) : base(frame) { MultipleTouchEnabled = true; ContentScaleFactor = UIScreen.MainScreen.NativeScale; BackgroundColor = UIColor.Black; }
    public void SyncDrawable()
    {
        float s = (float)ContentScaleFactor; var ml = (CAMetalLayer)Layer;
        ml.ContentsScale = s; ml.DrawableSize = new CGSize(Bounds.Width * s, Bounds.Height * s);
        DrawableWidth = (int)(Bounds.Width * s); DrawableHeight = (int)(Bounds.Height * s);
    }
    void Emit(NSSet touches, PointerKind kind)
    {
        float s = (float)ContentScaleFactor;
        foreach (UITouch t in touches.Cast<UITouch>()) { var p = t.LocationInView(this); Touches.Enqueue(new PointerEvent(kind, (long)t.Handle, (float)p.X * s, (float)p.Y * s)); }
    }
    public override void TouchesBegan(NSSet touches, UIEvent? evt) => Emit(touches, PointerKind.Down);
    public override void TouchesMoved(NSSet touches, UIEvent? evt) => Emit(touches, PointerKind.Move);
    public override void TouchesEnded(NSSet touches, UIEvent? evt) => Emit(touches, PointerKind.Up);
    public override void TouchesCancelled(NSSet touches, UIEvent? evt) => Emit(touches, PointerKind.Up);
}
