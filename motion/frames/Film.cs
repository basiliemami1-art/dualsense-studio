using System.Numerics;
using DualSenseStudio.App.Controls.Pad;

namespace DualSenseStudio.Film;

/// <summary>A stretch of the film with the controller in it. The camera always looks at its middle, so a close-up of
/// something else is a larger picture of which only a part is kept.</summary>
internal sealed record Shot(string Name, double From, double To, int Width, int Height, int CropX, int CropY, int CropWidth, int CropHeight)
{
    internal Shot(string name, double from, double to, int width, int height) : this(name, from, to, width, height, 0, 0, width, height) { }
}

/// <summary>What the controller does at every moment of the film. Seconds; the music has a beat every 0.6 of them.</summary>
internal static class Film
{
    internal const int Rate = 60;
    internal const double Length = 60;

    internal static readonly Shot[] Shots =
    [
        new("hook", 0, 3.1, 2560, 1440),
        new("rumble", 3.0, 12.1, 1920, 1200),
        new("keys", 12.0, 14.4, 3520, 1880, 1560, 180, 1920, 1080),
        new("live", 14.4, 17.9, 2200, 1300),
        new("hands", 17.8, 23.5, 1920, 1200),
        new("smart", 23.4, 26.5, 2200, 1300),
        new("trigger", 26.4, 31.2, 3520, 2360, 890, 50, 1920, 1080),
        new("shots", 31.2, 37.9, 1920, 1200),
        new("native", 37.8, 45.7, 1920, 1200),
        new("extras", 45.6, 50.8, 1920, 1200),
        new("end", 54.9, 60, 1920, 1200),
    ];

    // ---- Curves.
    internal static double Part(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);
    /// <summary>Starts and ends gently.</summary>
    internal static double Ease(double t, double from, double to) { var x = Part(t, from, to); return x * x * x * (x * (x * 6 - 15) + 10); }
    /// <summary>Starts at once and settles.</summary>
    internal static double Settle(double t, double from, double to) => 1 - Math.Pow(1 - Part(t, from, to), 4);
    internal static double Mix(double a, double b, double x) => a + (b - a) * x;
    /// <summary>Up at once, held, then fading.</summary>
    internal static double Hit(double t, double at, double hold = .05, double fade = .18) =>
        t < at ? 0 : t < at + .03 ? (t - at) / .03 : t < at + hold ? 1 : Math.Exp(-(t - at - hold) / fade);
    private static double Wave(double t, double period, double phase = 0) => Math.Sin((t / period + phase) * Math.Tau);

    // ---- The light bar, which lights the whole film.
    private static readonly (double At, double Glide, byte R, byte G, byte B)[] Colours =
    [
        (0, 0, 56, 123, 255), (17.8, .8, 92, 104, 255), (23.4, 1.2, 255, 120, 36), (28.8, 2.2, 255, 64, 30), (31.2, .05, 255, 104, 40),
        (37.8, .7, 150, 96, 255), (43.0, .8, 96, 110, 255), (45.6, .4, 32, 200, 255),
        (47.4, .08, 56, 123, 255), (47.9, .08, 30, 225, 150), (48.4, .08, 255, 66, 74), (48.9, .08, 255, 96, 205), (49.5, .5, 32, 200, 255),
        (54.9, .2, 56, 123, 255),
    ];
    internal static Vector3 Colour(double t)
    {
        var now = new Vector3(56, 123, 255);
        foreach (var (at, glide, r, g, b) in Colours)
            if (t >= at) now = Vector3.Lerp(now, new(r, g, b), glide == 0 ? 1 : (float)Ease(t, at, at + glide));
        return now;
    }

    internal static readonly double[] Heart = [1.05, 1.32, 2.25, 2.52];
    internal static readonly double[] Fired = [31.2, 32.4, 33.0, 33.6, 34.8, 36.0, 36.6, 37.2];
    internal static readonly double[] Ticks = [47.4, 47.9, 48.4, 48.9];

    /// <summary>How strongly the light bar shines; 1 is what the app shows.</summary>
    internal static double Shine(double t)
    {
        var shine = 1d;
        if (t < 3.1) shine = .45 * Settle(t, .1, 1) + Heart.Sum(h => .9 * Hit(t, h, .06, .16));
        else if (t < 7.2) shine = 0;
        else if (t < 12) shine = 1 + 1.7 * Hit(t, 7.2, .08, .45);
        else if (t is >= 28.6 and < 31.2) shine = 1 + .7 * Ease(t, 28.8, 31.1);
        else if (t is >= 31.2 and < 37.8) shine = .85 + Fired.Sum(f => 1.9 * Hit(t, f, .05, .14));
        else if (t >= 54.9) shine = 1 + 1.4 * Hit(t, 55.2, .08, .5);
        if (t < 3.4 && t > 2.85) shine *= 1 - Ease(t, 2.85, 3.1);
        return shine;
    }

    /// <summary>How bright the studio around the controller is.</summary>
    internal static double Studio(double t) => t switch
    {
        < 3.05 => Mix(.04, .16, Ease(t, 0, 2.8)),
        < 7.2 => Mix(.12, .62, Ease(t, 3.05, 3.9)) * (1 - .82 * Ease(t, 6.3, 7.15)),
        < 12 => Mix(.12, 1, Settle(t, 7.2, 7.9)),
        < 23.4 => 1,
        < 26.4 => Mix(1, .5, Ease(t, 23.4, 25.6)),
        < 31.2 => Mix(.5, .30, Ease(t, 28.4, 31)),
        < 37.8 => .72 + .28 * Math.Min(1, Fired.Sum(f => Hit(t, f, .05, .16))),
        < 45.6 => Mix(.8, 1, Ease(t, 37.8, 38.6)),
        _ => 1,
    };

    /// <summary>What the two actuators do.</summary>
    internal static (double Left, double Right) Hum(double t)
    {
        if (t < 3.1) { var beat = Heart.Sum(h => Hit(t, h, .07, .12)); return (beat, beat); }
        if (t is >= 17.8 and < 23.5)
        {
            // Left hand, right hand, then both.
            double left = Ease(t, 18.2, 18.6) * (1 - Ease(t, 20.0, 20.4)), right = Ease(t, 20.2, 20.6) * (1 - Ease(t, 22.2, 22.6)), both = Ease(t, 22.3, 22.6) * (1 - Ease(t, 23.1, 23.5));
            return (Math.Max(left * (.75 + .25 * Wave(t, 1.2)), both), Math.Max(right * (.75 + .25 * Wave(t, .6)), both));
        }
        if (t is >= 31.2 and < 37.9) { var shot = Fired.Sum(f => Hit(t, f, .06, .10)); return (shot, shot); }
        if (t is >= 41 and < 45.7) return (.5 * Ease(t, 41.6, 42.4) * (.6 + .4 * Wave(t, 1.2)), .5 * Ease(t, 41.6, 42.4) * (.6 + .4 * Wave(t, 1.2, .5)));
        return default;
    }

    /// <summary>How far R2 is pulled in the trigger scene: free travel, the stiff stretch, and the break.</summary>
    internal static double Pull(double t) =>
        .40 * Ease(t, 27.0, 28.5) + .22 * Part(t, 28.7, 31.14) + .012 * Ease(t, 29, 30.5) * Wave(t, .083) * (t < 31.14 ? 1 : 0) + .38 * Settle(t, 31.14, 31.2);

    internal static Take At(string shot, double t, float phase)
    {
        var take = new Take { Studio = (float)Studio(t) };
        ref var pose = ref take.Pose;
        var colour = Colour(t);
        pose.Light = PadPose.Linear((byte)colour.X, (byte)colour.Y, (byte)colour.Z) * (float)Shine(t);
        var (left, right) = Hum(t);
        pose.Hum = new((float)Math.Min(1, left), (float)Math.Min(1, right));
        pose.Phase = new(phase);
        double yaw = 0, pitch = 0, roll = 0, lean = 0, size = 175;
        if (shot == "hook")
        {
            (yaw, pitch, roll) = (Mix(-34, -24, Part(t, 0, 3.1)), Mix(20, 14, Part(t, 0, 3.1)), 5);
            size = Mix(400, 360, Part(t, 0, 3.1));
        }
        else if (shot == "rumble")
        {
            // One long turn: slow while it is dull, and thrown round when the light comes on.
            yaw = Mix(26, 15, Part(t, 3, 7.2)) + Mix(0, -37, Settle(t, 7.2, 9.4)) + Mix(0, 9, Ease(t, 8.4, 12.2));
            pitch = Mix(2, 5, Part(t, 3, 7.2)) + 4 * Settle(t, 7.2, 9);
            roll = -3 * Settle(t, 7.2, 9);
            size = Mix(150, 156, Part(t, 3, 7.2)) + 22 * Settle(t, 7.2, 8.4);
        }
        else if (shot == "keys")
        {
            (yaw, pitch) = (Mix(-9, 1, Part(t, 12, 14.4)), Mix(14, 6, Part(t, 12, 14.4)));
            size = Mix(400, 420, Part(t, 12, 14.4));
        }
        else if (shot == "live")
        {
            yaw = Mix(-20, 16, Ease(t, 14.2, 17.6));
            pitch = 8 + 60 * Ease(t, 15.0, 16.3) - 50 * Ease(t, 16.8, 17.9);
            size = Mix(208, 196, Part(t, 14.4, 17.8));
        }
        else if (shot == "hands")
        {
            (yaw, pitch) = (Mix(-15, 13, Ease(t, 17.4, 23.6)), Mix(18, 9, Part(t, 17.8, 23.4)));
            size = 172;
        }
        else if (shot == "smart")
        {
            (yaw, pitch) = (Mix(-6, 24, Ease(t, 23, 27)), Mix(24, 66, Ease(t, 23.4, 26.6)));
            size = Mix(180, 262, Ease(t, 23.6, 26.6));
        }
        else if (shot == "trigger")
        {
            (yaw, pitch) = (Mix(22, 15, Part(t, 26.4, 31.2)), Mix(66, 70, Part(t, 26.4, 31.2)));
            size = Mix(400, 440, Part(t, 26.4, 31.2));
        }
        else if (shot == "shots")
        {
            var kick = Fired.Sum(f => Hit(t, f, .02, .11));
            (yaw, pitch) = (Mix(-20, 4, Ease(t, 31.2, 36)), Mix(26, 14, Part(t, 31.2, 37.8)) - 7 * kick);
            size = 170 - 7 * kick;
            roll = -2 * kick;
        }
        else if (shot == "native")
        {
            // Leaning towards us for the cable, then smaller, to leave room for its twin.
            var top = Ease(t, 39.6, 41.3) * (1 - Ease(t, 42.4, 43.6));
            (yaw, pitch) = (Mix(18, 0, Ease(t, 38.4, 41)) - 16 * Ease(t, 42.5, 45), 8 + 34 * top);
            size = Mix(172, 186, top) - 44 * Ease(t, 42.4, 43.5) - 5 * Hit(t, 41.82, .02, .10);
        }
        else if (shot == "extras")
        {
            var aim = 1 - Ease(t, 47.0, 47.5);
            roll = aim * (17 * Wave(t, 1.9, .1)) + 11 * Ease(t, 49.2, 49.6) * Wave(t, 1.3);
            lean = aim * (9 * Wave(t, 1.3, .3)) + 8 * Ease(t, 49.2, 49.6) * Wave(t, 1.0, .2);
            (yaw, pitch) = (aim * 9 * Wave(t, 1.9, .1) + Mix(0, -10, Ease(t, 47.2, 49)), 10);
            size = 170 + Ticks.Sum(k => 5 * Hit(t, k, .03, .12));
        }
        else
        {
            (yaw, pitch) = (-48 + 34 * Settle(t, 54.9, 57) - 7 * Ease(t, 56, 61.5), Mix(34, 11, Settle(t, 54.9, 57)));
            size = 176;
        }
        (pose.Yaw, pose.Pitch, pose.Roll, pose.Lean, take.Size) = ((float)yaw, (float)pitch, (float)roll, (float)lean, size);
        // The trigger that stiffens glows like the light bar beside it.
        PadPose.Colours[PerKey.RightTrigger] = shot is "trigger" or "shots" ? PadPose.Linear(255, 92, 30) : PadPose.Linear(160, 130, 255);
        Play(shot, t, ref pose);
        return take;
    }

    // ---- Fingers.
    private static void Play(string shot, double t, ref PadPose pose)
    {
        void Key(ref PadPose p, int id, double at, double hold = .16)
        {
            p.Glow[id] = Math.Max(p.Glow[id], (float)Hit(t, at, hold, .13));
            p.Press[id] = Math.Max(p.Press[id], (float)Hit(t, at, hold, .04));
        }
        void Pulls(ref PadPose p, double left, double right)
        {
            (p.LeftPull, p.RightPull) = ((float)left, (float)right);
            (p.Glow[PerKey.LeftTrigger], p.Glow[PerKey.RightTrigger]) = ((float)(left * .8), (float)(right * .8));
        }
        void Sticks(ref PadPose p, Vector2 left, Vector2 right)
        {
            (p.Left, p.Right) = (left, right);
            (p.Glow[PerKey.LeftStick], p.Glow[PerKey.RightStick]) = (Math.Min(1, left.Length()) * .8f, Math.Min(1, right.Length()) * .8f);
        }
        static Vector2 Round(double angle, double far) => new((float)(Math.Cos(angle) * far), (float)(Math.Sin(angle) * far));

        if (shot == "keys")
        {
            // ✕ ○ △ □ on the beat, then twice as fast.
            int[] order = [5, 4, 7, 6, 5, 4, 7, 6];
            double[] at = [12.0, 12.6, 13.2, 13.5, 13.8, 13.95, 14.1, 14.25];
            for (var i = 0; i < order.Length; i++) Key(ref pose, order[i], at[i], i < 2 ? .22 : .10);
            Sticks(ref pose, default, Round(t * 3.2, .75 * Ease(t, 12.4, 13.2)));
        }
        else if (shot == "live")
        {
            foreach (var (id, at) in new[] { (3, 14.4), (0, 14.7), (1, 15.0), (2, 15.3), (12, 15.6), (13, 15.9), (12, 16.8), (13, 17.1), (5, 17.1), (7, 17.4) }) Key(ref pose, id, at);
            var turn = Ease(t, 14.4, 15) * (1 - Ease(t, 17.2, 17.8));
            Sticks(ref pose, Round(t * 5, .9 * turn), Round(-t * 5 + 1, .9 * turn));
            Pulls(ref pose, Math.Max(0, Wave(t, 1.2, -.15)) * Ease(t, 15, 15.6) * (1 - Ease(t, 17, 17.6)), Math.Max(0, Wave(t, 1.2, .35)) * Ease(t, 15, 15.6) * (1 - Ease(t, 17, 17.6)));
        }
        else if (shot == "trigger")
        {
            var pull = Pull(t);
            Pulls(ref pose, .45, pull);
            pose.Glow[PerKey.LeftTrigger] = .1f;
            pose.Glow[PerKey.RightTrigger] = (float)(.03 + .40 * Ease(t, 28.7, 31.1));
        }
        else if (shot == "shots") Pulls(ref pose, .55, Math.Min(1, .25 + .75 * Fired.Sum(f => Hit(t, f - .04, .08, .10))));
        else if (shot == "native") Sticks(ref pose, Round(t * 2, .5 * Ease(t, 43.6, 44.4)), Round(t * 2.6, .6 * Ease(t, 43.6, 44.4)));
        else if (shot == "extras")
        {
            Pulls(ref pose, .9 * (1 - Ease(t, 46.9, 47.3)), 0);
            for (var i = 0; i < 4; i++) Key(ref pose, new[] { 3, 0, 1, 2 }[i], Ticks[i], .22);
        }
        else if (shot == "end") foreach (var (id, at) in new[] { (6, 56.4), (7, 56.7), (4, 57.0), (5, 57.3) }) Key(ref pose, id, at, .12);
    }
}
