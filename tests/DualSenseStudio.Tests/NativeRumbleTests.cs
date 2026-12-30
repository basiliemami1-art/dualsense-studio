using System.Diagnostics;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

namespace DualSenseStudio.Tests;

/// <summary>Native mode: a game that only sends plain rumble, played as the player set it up.</summary>
public class NativeRumbleTests
{
    private static readonly long Packet = Stopwatch.Frequency * OpusSpeaker.InputFrames / 48000;

    /// <summary>Holds the two motors at a level and measures what the actuators get, 0-1, once it has settled.</summary>
    private static (double Left, double Right) Felt(RumbleFeel? feel, byte low, byte high, StudioPatch? patch = null)
    {
        var rumble = new BridgeRumble();
        var now = Stopwatch.GetTimestamp();
        rumble.Push(low, high, now);
        double l = 0, r = 0; var n = 0;
        var output = new byte[Ds5Bluetooth.HapticBytes];
        for (var i = 1; i <= 60; i++)
        {
            Array.Clear(output);
            rumble.Render(now + i * Packet, false, patch, output, feel);
            if (i > 12) for (var k = 0; k < output.Length; k += 2, n++) { l += Math.Pow((sbyte)output[k] / 127d, 2); r += Math.Pow((sbyte)output[k + 1] / 127d, 2); }
        }
        return (Math.Sqrt(l / n), Math.Sqrt(r / n));
    }

    [Fact]
    public void The_players_grain_pitch_and_strength_reach_the_bridge()
    {
        var feel = ControllerEngine.FeelFor(new AppSettings(HapticStyle: 0, HapticLowHz: 50, HapticHighHz: 200, LowRumblePercent: 150, HighRumblePercent: 120, RumbleTexture: 2));
        Assert.Equal(new RumbleFeel(HapticStyle.Classic, 50, 200, 150, 120, 2), feel);
        // A damaged settings file brings no unknown grain.
        Assert.Equal(HapticStyle.Rich, ControllerEngine.FeelFor(new AppSettings(HapticStyle: 9)).Style);
    }

    [Theory, InlineData(0), InlineData(1), InlineData(2)]
    public void A_level_is_shaped_as_in_compatibility_mode(int texture)
    {
        foreach (var level in new byte[] { 0, 1, 7, 33, 79, 200, 255 })
            foreach (var strength in new[] { 0, 60, 100, 150 })
                Assert.InRange(RumbleMixer.Scale(level / 255f, 100, strength, texture) * 65535d - RumbleMixer.Scale(level, 100, strength, texture), -.6, .6);
    }

    [Fact]
    public void Weak_rumble_becomes_stronger_when_the_player_asks_for_it()
    {
        // What a game that rumbles all the time sends for most of it: a few percent of full strength.
        var plain = Felt(new RumbleFeel(), 18, 10);
        var strong = Felt(new RumbleFeel(LowPercent: 150, HighPercent: 150, Texture: 2), 18, 10);
        Assert.InRange(strong.Left / plain.Left, 2, 5);
        Assert.InRange(strong.Right / plain.Right, 2, 5);
        Assert.True(Felt(new RumbleFeel(LowPercent: 150, HighPercent: 150, Texture: 2), 255, 255).Left < 1, "full rumble stays within the actuators");
        Assert.Equal((0, 0), Felt(new RumbleFeel(LowPercent: 0, HighPercent: 0), 255, 255));
    }

    [Fact]
    public void What_a_game_leaves_on_after_an_effect_does_not_become_a_hum()
    {
        var most = new RumbleFeel(LowPercent: 150, HighPercent: 150, Texture: 2);
        Assert.Equal((0, 0), Felt(most, 1, 0));
        Assert.Equal((0, 0), Felt(most, 2, 2));
        Assert.True(Felt(most, 4, 4) is { Left: > .01, Right: > .01 }, "but quiet effects are still there");
        // After a real effect as well, not only from silence.
        var rumble = new BridgeRumble();
        var now = Stopwatch.GetTimestamp();
        var output = new byte[Ds5Bluetooth.HapticBytes];
        rumble.Push(120, 60, now);
        for (var i = 1; i <= 10; i++) rumble.Render(now + i * Packet, false, null, output, most);
        rumble.Push(1, 0, now + 10 * Packet);
        var playing = true;
        for (var i = 11; i <= 40; i++) playing = rumble.Render(now + i * Packet, false, null, output, most);
        Assert.False(playing);
    }

    [Fact]
    public void Someone_who_changed_nothing_does_not_get_weaker_rumble()
    {
        var before = Felt(null, 60, 40);
        var now = Felt(ControllerEngine.FeelFor(new AppSettings()), 60, 40);
        Assert.InRange(now.Left / before.Left, .9, 1.3);
        Assert.InRange(now.Right / before.Right, .9, 1.3);
    }

    [Fact]
    public void Each_motor_has_its_own_strength()
    {
        var both = Felt(new RumbleFeel(), 120, 0);
        var quiet = Felt(new RumbleFeel(LowPercent: 50), 120, 0);
        var other = Felt(new RumbleFeel(HighPercent: 50), 120, 0);
        Assert.InRange(quiet.Left / both.Left, .4, .6);
        Assert.InRange(other.Left / both.Left, .99, 1.01);
    }

    [Fact]
    public void A_change_is_felt_at_once_even_when_the_game_holds_its_level()
    {
        var rumble = new BridgeRumble();
        var now = Stopwatch.GetTimestamp();
        rumble.Push(80, 0, now);
        var output = new byte[Ds5Bluetooth.HapticBytes];
        int Peak(int from, int to, RumbleFeel feel)
        {
            var peak = 0;
            for (var i = from; i <= to; i++) { rumble.Render(now + i * Packet, false, null, output, feel); if (i > from + 3) foreach (var b in output) peak = Math.Max(peak, Math.Abs((int)(sbyte)b)); }
            return peak;
        }
        var first = Peak(1, 12, new RumbleFeel());
        Assert.True(Peak(13, 24, new RumbleFeel(LowPercent: 150)) > first * 1.3);
        Assert.True(Peak(25, 40, new RumbleFeel(LowPercent: 0)) <= 1);
        Assert.True(Peak(41, 52, new RumbleFeel()) > first * .8, "and it comes back without a new command");
    }

    [Fact]
    public void A_studio_patch_follows_the_motor_strength_too()
    {
        var patch = new StudioPatch(true);
        Assert.True(Felt(new RumbleFeel(LowPercent: 150, HighPercent: 150), 60, 60, patch).Left > Felt(new RumbleFeel(), 60, 60, patch).Left * 1.2);
    }
}
