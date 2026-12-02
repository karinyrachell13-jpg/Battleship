using System.Numerics;

namespace Battleship.Render;

/// <summary>Tilted top-down chase camera. World: Y up, sea plane is XZ.</summary>
public sealed class Camera
{
    public Vector3 Target;
    public float Distance = 38f;
    public float PitchDeg = 62f;   // 90 = straight down
    public float YawDeg = 0f;
    public float FovDeg = 40f;

    public SceneGlobals Build(float time, float aspect)
    {
        float p = PitchDeg * MathF.PI / 180f, y = YawDeg * MathF.PI / 180f;
        var back = new Vector3(MathF.Sin(y) * MathF.Cos(p), MathF.Sin(p), MathF.Cos(y) * MathF.Cos(p));
        var pos = Target + back * Distance;
        var fwd = Vector3.Normalize(Target - pos);
        var right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY));
        var up = Vector3.Cross(right, fwd);
        return new SceneGlobals
        {
            CamPos = new Vector4(pos, 0), CamRight = new Vector4(right, 0), CamUp = new Vector4(up, 0), CamFwd = new Vector4(fwd, 0),
            Proj = new Vector4(MathF.Tan(FovDeg * MathF.PI / 360f), aspect, 0.5f, 400f), Misc = new Vector4(time, 0, 0, 0)
        };
    }

    /// <summary>Free camera for cinematics: position, look-at point, vertical fov, roll about the view axis, custom far plane.</summary>
    public static SceneGlobals BuildLookAt(Vector3 pos, Vector3 look, float fovDeg, float roll, float time, float aspect, float far)
    {
        var fwd = Vector3.Normalize(look - pos);
        var right = Vector3.Cross(fwd, Math.Abs(fwd.Y) > 0.995f ? Vector3.UnitZ : Vector3.UnitY); right = Vector3.Normalize(right);
        var up = Vector3.Cross(right, fwd);
        float c = MathF.Cos(roll), s = MathF.Sin(roll);
        var r2 = right * c + up * s; var u2 = up * c - right * s;
        return new SceneGlobals
        {
            CamPos = new Vector4(pos, 0), CamRight = new Vector4(r2, 0), CamUp = new Vector4(u2, 0), CamFwd = new Vector4(fwd, 0),
            Proj = new Vector4(MathF.Tan(fovDeg * MathF.PI / 360f), aspect, 0.5f, far), Misc = new Vector4(time, 0, 0, 0)
        };
    }
}
