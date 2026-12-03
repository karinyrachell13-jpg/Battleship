using System.Reflection;

namespace Battleship.Web;

/// <summary>Maps each shader's SPIR-V (what the shared game code passes around) to its WGSL twin. Both come from the same Yotsuba compilation.</summary>
static class ShaderTable
{
    static readonly Dictionary<ulong, string> names = new();

    static ulong Hash(byte[] b) { ulong h = 1469598103934665603UL ^ (ulong)b.Length; foreach (var x in b) { h ^= x; h *= 1099511628211UL; } return h; }

    public static string NameOf(byte[] spirv) => names.TryGetValue(Hash(spirv), out var n) ? n : throw new InvalidOperationException("shader not in table");

    /// <summary>Registers every shader class (SPIR-V hash -> name) and hands the WGSL text to JavaScript.</summary>
    public static void Register()
    {
        var asm = typeof(Battleship.Shaders.Ocean).Assembly;
        var comp = asm.GetType("YotsubaShader.YotsubaShader_ShadersCompilations") ?? throw new InvalidOperationException("no compiled shaders");
        var spv = new Dictionary<Type, MethodInfo>(); var wgsl = new Dictionary<Type, MethodInfo>();
        foreach (var m in comp.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            var ps = m.GetParameters(); if (ps.Length != 1) continue;
            if (m.Name == "ToSpirV") spv[ps[0].ParameterType] = m;
            else if (m.Name == "ToWgsl") wgsl[ps[0].ParameterType] = m;
        }
        var nl = new List<string>(); var tx = new List<string>();
        foreach (var (t, ms) in spv)
        {
            if (t.IsAbstract || !wgsl.TryGetValue(t, out var mw)) continue;
            try
            {
                var inst = Activator.CreateInstance(t)!;
                var name = t.FullName!["Battleship.Shaders.".Length..].Replace('.', '_').Replace('+', '_');
                names[Hash((byte[])ms.Invoke(null, [inst])!)] = name;
                nl.Add(name); tx.Add((string)mw.Invoke(null, [inst])!);
            }
            catch (TargetInvocationException) { }
        }
        Gpu.RegisterShaders(nl.ToArray(), tx.ToArray());
        Console.WriteLine($"webgpu: {nl.Count} shaders registered");
    }
}
