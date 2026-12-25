using System.Security.Cryptography;
using System.Text;
using DualSenseStudio.App.Controls.Pad;
using DualSenseStudio.App.Services;
using Xunit;

namespace DualSenseStudio.Tests;

/// <summary>The drawn controller: its model, its shaders, where the camera stands, and one real picture.</summary>
public sealed unsafe class PadTests
{
    [Fact]
    public void Compiled_shaders_belong_to_the_source()
    {
        using var file = typeof(PadTests).Assembly.GetManifestResourceStream("pad.hlsl")!;
        using var text = new StreamReader(file);
        var source = SHA256.HashData(Encoding.UTF8.GetBytes(text.ReadToEnd().Replace("\r\n", "\n")));
        var (built, code) = PadModel.Shaders();
        Assert.True(source.AsSpan().SequenceEqual(built), "pad.hlsl changed: run scripts/build-pad-shaders.py");
        Assert.All(code, c => Assert.Equal("DXBC", Encoding.ASCII.GetString(c, 0, 4)));
    }

    [Fact]
    public void Model_is_whole()
    {
        using var model = PadModel.Load();
        var plan = PadModel.Known;
        Assert.Equal(0, plan.Indices % 3);
        var highest = 0;
        foreach (var i in model.Indices) highest = Math.Max(highest, i);
        Assert.Equal(plan.Vertices - 1, highest);
        Assert.All(plan.Pieces, p => Assert.True(p.Count > 0 && p.Count % 3 == 0 && p.First >= 0 && p.First + p.Count <= plan.Indices));
        Assert.All(plan.Hull, p => Assert.InRange(p.Length(), .1f, 3f));
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(90, 0)] [InlineData(180, 20)] [InlineData(-35, -60)]
    public void Camera_keeps_the_controller_in_the_picture(float yaw, float pitch)
    {
        var pose = PadPose.Rest with { Yaw = yaw, Pitch = pitch };
        foreach (var (width, height) in new[] { (800d, 600d), (400d, 900d), (1600d, 500d) })
        {
            var (distance, middle) = pose.Frame(width, height);
            Assert.InRange(distance, 1f, 40f);
            Assert.InRange(middle, -1f, 1f);
            // Less room means standing further away, and twice the zoom twice the distance.
            Assert.True(pose.Frame(width, height, .6).Distance > distance);
            Assert.Equal(distance * 2, (pose with { Zoom = 2 }).Frame(width, height).Distance, 3);
        }
    }

    [Fact]
    public void Draws_the_controller_and_shows_a_pressed_key()
    {
        // Windows' own software renderer: the same on every computer, also without a graphics card.
        using var renderer = new PadRenderer(true);
        Assert.True(renderer.Software);
        var canvas = renderer.MakeCanvas(320, 240);
        try
        {
            renderer.Draw(canvas, PadPose.Rest, true, false);
            var rest = Copy(canvas);
            int full = 0, empty = 0;
            for (var i = 3; i < rest.Length; i += 4) { if (rest[i] > 250) full++; else if (rest[i] == 0) empty++; }
            Assert.InRange(full, 320 * 240 / 8, 320 * 240 * 3 / 4);
            Assert.True(empty > 320 * 240 / 50, $"{empty} empty of {320 * 240}");
            // Nothing reaches the edge, or the frame of the picture would show on the stage behind it.
            for (var x = 0; x < 320; x++) Assert.True(rest[x * 4 + 3] <= 1 && rest[(239 * 320 + x) * 4 + 3] <= 1, $"column {x}");
            for (var y = 0; y < 240; y++) Assert.True(rest[y * 320 * 4 + 3] <= 1 && rest[(y * 320 + 319) * 4 + 3] <= 1, $"row {y}");
            // White shell and dark middle: colours never exceed their alpha.
            Assert.Contains(rest, b => b > 200);
            for (var i = 0; i < rest.Length; i += 4) Assert.True(Math.Max(rest[i], Math.Max(rest[i + 1], rest[i + 2])) <= rest[i + 3]);

            renderer.Draw(canvas, PadPose.Rest, true, false);
            Assert.Equal(rest, Copy(canvas));

            var pressed = PadPose.Rest;
            pressed.Glow[4] = pressed.Press[4] = 1;
            renderer.Draw(canvas, pressed, true, false);
            var lit = Copy(canvas);
            var changed = 0;
            for (var i = 0; i < lit.Length; i += 4) if (Math.Abs(lit[i + 2] - rest[i + 2]) > 12) changed++;
            Assert.InRange(changed, 20, 320 * 240 / 4);

            // Everything at once, on the light theme: still a controller, still inside its frame.
            var busy = pressed with { Roll = 12, Lean = -9, Yaw = 30, Left = new(-1, .5f), Right = new(.7f, -1), LeftPull = 1, RightPull = .4f, Muted = 1, Hum = new(1, .5f), Phase = new(.3f, 2) };
            renderer.Draw(canvas, busy, false, true);
            var moved = Copy(canvas);
            Assert.InRange(Enumerable.Range(0, 320 * 240).Count(i => moved[i * 4 + 3] > 250), 320 * 240 / 8, 320 * 240 * 3 / 4);
            Assert.All(Enumerable.Range(0, 320), x => Assert.True(moved[x * 4 + 3] <= 1));
        }
        finally { renderer.Drop(canvas); }
    }

    [Fact]
    public void Shadows_can_change_their_size_and_change_back()
    {
        using var renderer = new PadRenderer(true);
        var canvas = renderer.MakeCanvas(320, 240);
        try
        {
            byte[] With(int size) { renderer.Shadows(size); renderer.Draw(canvas, PadPose.Rest, true, false); return Copy(canvas); }
            byte[] usual = With(1024), small = With(512), large = With(2048), again = With(1024);
            Assert.True(usual.AsSpan().SequenceEqual(again));
            foreach (var other in new[] { small, large })
            {
                Assert.False(usual.AsSpan().SequenceEqual(other));
                // A softer or finer edge here and there, never another picture.
                Assert.InRange(usual.Zip(other, (a, b) => Math.Abs(a - b)).Average(), 0, 1.5);
            }
        }
        finally { renderer.Drop(canvas); }
    }

    // ---- How much of it is drawn, and how often. ----

    /// <summary>A graphics chip for which a picture costs so much; returns when the number of pixels changed, and to what.</summary>
    private static List<(double At, int Pixels)> Runs(PadQuality quality, double seconds, Func<double, int, double> cost, double from = 0, bool calm = false, int view = 1_900_000)
    {
        var changes = new List<(double, int)>(); var now = from * 1000;
        while (now < (from + seconds) * 1000)
        {
            var plan = quality.Plan(PadLevel.Auto, 0, calm, false);
            var pixels = Math.Min(view, plan.Pixels); var took = cost(now / 1000, pixels);
            if (quality.Drew(took, pixels, plan.Every, calm, now)) changes.Add((now / 1000, quality.Plan(PadLevel.Auto, 0, calm, false).Pixels));
            now += Math.Max(plan.Every, took * PadQuality.Share);
        }
        return changes;
    }
    // As measured on integrated graphics of 2024: 17.7 ms for 1.2 million pixels, 5 ms for 0.13 million.
    private static double Integrated(int pixels) => 3.4 + 11.9 * pixels / 1e6;

    [Fact]
    public void A_slow_chip_gives_up_pixels_once_and_then_the_picture_stays_as_it_is()
    {
        var quality = new PadQuality();
        var changes = Runs(quality, 600, (_, p) => Integrated(p));
        var (at, pixels) = Assert.Single(changes);
        Assert.InRange(at, 1, 3); // not at the first slow picture, but soon
        Assert.True(Integrated(pixels) * PadQuality.Share <= PadQuality.Fast * 1.05, $"{pixels} pixels still take too long");
        Assert.True(pixels >= 550_000, $"{pixels}: more was given up than needed");
        // A chip that keeps up is left alone, and so is one that is slow for a moment only.
        Assert.Empty(Runs(new(), 60, (_, p) => Integrated(p) / 2));
        Assert.Empty(Runs(new(), 60, (t, p) => t is > 10 and < 10.8 ? 40 : Integrated(p) / 2));
    }

    [Fact]
    public void Pixels_come_back_slowly_and_one_step_at_a_time()
    {
        // Something else keeps the chip busy for a while.
        var quality = new PadQuality();
        double Cost(double t, int p) => Integrated(p) * (t is > 5 and < 40 ? 1.4 : .6);
        var changes = Runs(quality, 200, Cost);
        Assert.True(changes[0].At is > 6 and < 9 && changes[0].Pixels < 700_000, changes[0].ToString());
        var up = changes.Where(c => c.At > 40).ToList();
        Assert.Equal(1_200_000, up[^1].Pixels);
        Assert.All(up.Zip(up.Skip(1)), c => { Assert.True(c.Second.At - c.First.At > 7.9); Assert.True(c.Second.Pixels > c.First.Pixels); });
    }

    [Fact]
    public void A_picture_never_swings_between_sharp_and_soft()
    {
        // The worst case: a step more always looks affordable, and never is.
        var quality = new PadQuality();
        var changes = Runs(quality, 3600, (_, p) => p > 800_000 ? 15 : 6);
        Assert.InRange(changes.Count, 1, 28); // an hour of play; without the longer and longer waits it would be some 700
        Assert.True(changes.Where(c => c.At > 1800).Count() <= 12);
        // In the background there is time for more, but nothing is raised only to be lowered again in front.
        quality = new(); Runs(quality, 20, (_, p) => Integrated(p)); var step = quality.Step;
        Assert.Empty(Runs(quality, 120, (_, p) => Integrated(p) * .7, 20, calm: true)); Assert.Equal(step, quality.Step);
        quality.Forget(); Assert.Equal(0, quality.Step);
    }

    [Fact]
    public void What_the_user_chose_is_what_is_drawn()
    {
        var quality = new PadQuality();
        Assert.Equal((1_200_000, PadQuality.Fast, 1024), quality.Plan(PadLevel.Auto, 0, false, false));
        Assert.Equal(PadQuality.Slow, quality.Plan(PadLevel.Auto, 0, false, true).Every);   // on battery
        Assert.Equal(PadQuality.Fast, quality.Plan(PadLevel.Auto, 60, false, true).Every);  // also on battery, if asked for
        Assert.Equal(PadQuality.Slow, quality.Plan(PadLevel.High, 30, false, false).Every);
        foreach (var cap in new[] { 0, 30, 60 }) Assert.Equal((420_000, PadQuality.Slow, 512), quality.Plan(PadLevel.Saving, cap, false, false));
        Assert.Equal((2_400_000, PadQuality.Fast, 2048), quality.Plan(PadLevel.High, 0, false, true));
        foreach (var level in Enum.GetValues<PadLevel>()) Assert.Equal(PadQuality.Slow, quality.Plan(level, 60, true, false).Every); // in the background
        Assert.Equal((800, 500), PadQuality.Fit(800, 500, 420_000)); // small pictures stay as they are
        var (width, height) = PadQuality.Fit(2000, 1000, 420_000);
        Assert.InRange(width * height, 415_000, 420_000); Assert.InRange(width / (double)height, 1.99, 2.01);
    }

    private static byte[] Copy(PadRenderer.Canvas canvas)
    {
        var picture = new byte[canvas.Width * canvas.Height * 4];
        for (var y = 0; y < canvas.Height; y++)
            new ReadOnlySpan<byte>(canvas.Pixels + (long)y * canvas.Row, canvas.Width * 4).CopyTo(picture.AsSpan(y * canvas.Width * 4));
        return picture;
    }

    [Theory]
    [InlineData(0x100, false)]       // an ordinary window
    [InlineData(0x200000, false)]    // a browser or a game with its own surface
    [InlineData(0x8, false)]         // a full-screen game that stays on top
    [InlineData(0x200008, true)]     // an overlay on top with its own surface
    [InlineData(0x80020, true)]      // a click-through overlay
    [InlineData(0x80, true)]         // a tool window
    [InlineData(0x8000000, true)]    // never active
    public void Only_solid_windows_hide_the_preview(int style, bool seeThrough) => Assert.Equal(seeThrough, OnScreen.SeeThrough(style));

    [Fact]
    public void Areas_cover_only_what_they_contain()
    {
        var screen = new OnScreen.Area(0, 0, 1920, 1080);
        var half = new OnScreen.Area(1800, 100, 2400, 700);
        Assert.False(screen.Holds(half));
        Assert.Equal(new(1800, 100, 1920, 700), half.Within(screen));
        Assert.True(screen.Holds(half.Within(screen)));
        Assert.True(new OnScreen.Area(2000, 0, 2400, 700).Within(screen).Empty);
        Assert.False(OnScreen.Covered(0));
    }
}
