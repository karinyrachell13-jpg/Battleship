using YotsubaShader.Compiler.Metadata;
using YotsubaShader.SpirvSyntax.Types;

// Every shader must be valid for all Vulkan versions and for WebGPU (the browser build uses the WGSL output).
[assembly: ShaderTargets(Target.AllVulkan | Target.WebGpu)]

namespace Battleship.Shaders;

/// <summary>Per-frame scene constants. Camera basis + projection are passed as vectors (no matrices needed).</summary>
public struct SceneGlobals
{
    public vec4 CamPos;
    public vec4 CamRight;
    public vec4 CamUp;
    public vec4 CamFwd;
    /// <summary>x = tan(fov/2), y = aspect, z = near, w = far</summary>
    public vec4 Proj;
    /// <summary>x = time, y = width px, z = height px</summary>
    public vec4 Misc;
    /// <summary>Ultimate state: x = progress 0..1, y = intensity, z = seed, w = seconds since start</summary>
    public vec4 Ult0;
    /// <summary>Ultimate focus: xy = point in screen uv (0..1), zw = screen-space direction (unit)</summary>
    public vec4 Ult1;
    /// <summary>Ultimate accent colour rgb, w = ability kind</summary>
    public vec4 Ult2;
    /// <summary>Drop shadows on the water: A = (x, z, sin heading, cos heading), B = (half length, half beam, strength, 0)</summary>
    public vec4 ShA0;
    public vec4 ShB0;
    public vec4 ShA1;
    public vec4 ShB1;
    public vec4 ShA2;
    public vec4 ShB2;
    public vec4 ShA3;
    public vec4 ShB3;
    public vec4 ShA4;
    public vec4 ShB4;
    public vec4 ShA5;
    public vec4 ShB5;
    public vec4 ShA6;
    public vec4 ShB6;
    public vec4 ShA7;
    public vec4 ShB7;
    /// <summary>Post chain: x = bloom strength, y = render scale (scene size / display size)</summary>
    public vec4 Post;
    /// <summary>Cinematic: x = space mode, y = thrust, z = plasma, w = flash</summary>
    public vec4 Cin0;
    /// <summary>xyz = sun dir (towards sun), w = bay glow</summary>
    public vec4 Cin1;
    /// <summary>xyz = missile pos, w = phase</summary>
    public vec4 Cin2;
    /// <summary>xyz = missile dir, w = spare</summary>
    public vec4 Cin3;
    /// <summary>x = letterbox, y = cloud wipe, z = reticle, w = shock progress</summary>
    public vec4 Cin4;
    /// <summary>xyz = planet centre, w = radius</summary>
    public vec4 Cin5;
    /// <summary>xy = impact uv, z = speed, w = spare</summary>
    public vec4 Cin6;
    // Per-frame ocean constants computed on the CPU: octave (cos*freq, sin*freq, wind offset x, y) x5, then sun direction + wave phase
    public vec4 Oc0;
    public vec4 Oc1;
    public vec4 Oc2;
    public vec4 Oc3;
    public vec4 Oc4;
    public vec4 Oc5;
    // Baked sky-irradiance probe (SH L2, basis constants folded in), xyz each
    public vec4 Sh0;
    public vec4 Sh1;
    public vec4 Sh2;
    public vec4 Sh3;
    public vec4 Sh4;
    public vec4 Sh5;
    public vec4 Sh6;
    public vec4 Sh7;
    public vec4 Sh8;
}
