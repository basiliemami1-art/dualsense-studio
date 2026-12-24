using System.Numerics;
using System.Runtime.CompilerServices;

namespace DualSenseStudio.App.Controls.Pad;

/// <summary>One number per control: right, down, left, up, ○ ✕ □ △, sticks, triggers, bumpers, touchpad, PS, Create, Options, microphone.</summary>
[InlineArray(Count)]
internal struct PerKey
{
    internal const int Count = 19;
    internal const int LeftStick = 8, RightStick = 9, LeftTrigger = 10, RightTrigger = 11, LeftBumper = 12, RightBumper = 13, Touch = 14, Home = 15, Create = 16, Options = 17, Mic = 18;
    private float _first;
}

/// <summary>Everything one picture of the controller depends on. Angles in degrees, colours linear.</summary>
internal struct PadPose
{
    internal float Roll, Lean, Yaw, Pitch, Zoom;
    /// <summary>How brightly each control glows, and how far it is pressed in.</summary>
    internal PerKey Glow, Press;
    internal Vector2 Left, Right;
    internal float LeftPull, RightPull;
    internal Vector3 Light;
    internal float Muted;
    /// <summary>What the two actuators do now, and how far their rings have run.</summary>
    internal Vector2 Hum, Phase;

    internal static PadPose Rest => new() { Zoom = 1, Light = Linear(56, 123, 255) };

    internal static Vector3 Linear(byte r, byte g, byte b)
    {
        static float One(byte v) { var c = v / 255f; return c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f); }
        return new(One(r), One(g), One(b));
    }

    // ---- The camera stands 62 degrees above the horizon.
    internal static readonly Vector3 Forward = new(0, -.883f, -.469f), Up = new(0, .469f, -.883f), Target = new(0, -.06f, .13f);
    internal const float FieldOfView = 26;

    internal readonly Matrix4x4 Turned
    {
        get
        {
            const float d = MathF.PI / 180;
            return Matrix4x4.CreateRotationZ(Roll * d) * Matrix4x4.CreateRotationX(Lean * d) * Matrix4x4.CreateRotationY(Yaw * d) * Matrix4x4.CreateRotationX(Pitch * d);
        }
    }

    /// <summary>The nearest the camera may stand so that every corner of the controller stays in the picture, and how
    /// far above the middle of the controller it looks to have the same room over and under it.</summary>
    internal readonly (float Distance, float Middle) Frame(double width, double height, double fill = .90)
    {
        double tan = Math.Tan(FieldOfView * Math.PI / 360) * fill, tall = tan * height / width, distance = 0, middle = 0;
        var turned = Turned;
        Span<Vector3> seen = stackalloc Vector3[PadModel.Known.Hull.Length * 2];
        for (var i = 0; i < seen.Length; i++)
        {
            var p = PadModel.Known.Hull[i / 2];
            if (i % 2 == 1) p.X = -p.X;
            var from = Vector3.Transform(p, turned) - Target;
            seen[i] = new(Math.Abs(from.X), Vector3.Dot(from, Up), Vector3.Dot(from, Forward));
        }
        for (var pass = 0; pass < 4; pass++)
        {
            distance = 0;
            foreach (var p in seen) distance = Math.Max(distance, Math.Max(p.X / tan, Math.Abs(p.Y - middle) / tall) - p.Z);
            double high = double.MinValue, low = double.MaxValue;
            foreach (var p in seen)
            {
                var y = (p.Y - middle) / (distance + p.Z);
                high = Math.Max(high, y); low = Math.Min(low, y);
            }
            middle += (high + low) / 2 * distance;
        }
        return ((float)(distance * Zoom), (float)middle);
    }

    // Right, down, left, up, then ○ ✕ □ △ in PlayStation's own colours.
    private static readonly Vector3 Mint = Linear(49, 230, 210), Violet = Linear(160, 130, 255);
    internal static readonly Vector3[] Colours = [Mint, Mint, Mint, Mint, Linear(255, 60, 78), Linear(70, 140, 255), Linear(255, 84, 200), Linear(40, 235, 150),
        Mint, Violet, Mint, Violet, Mint, Violet, Mint, Linear(120, 170, 255), Mint, Violet, Linear(255, 140, 0)];
}
