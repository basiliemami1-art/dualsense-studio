using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

/// <summary>
/// Smart haptics without a game: sounds made here with known events, packets built by hand, and pictures drawn
/// point by point. They show that each rule does what it says, not how well real games are recognised.
/// </summary>
public sealed class SmartTests
{
    private const int Rate = SoundSense.Rate;
    private static readonly double Tick = Stopwatch.Frequency / (double)Rate;

    /// <summary>A mono track that sounds can be placed on, played to the detector 10 ms at a time as Windows does.</summary>
    private sealed class Track(double seconds, int seed = 5)
    {
        public readonly float[] Samples = new float[(int)(seconds * Rate)];
        private readonly Random _random = new(seed);
        public float Noise() => (float)(_random.NextDouble() * 2 - 1);

        public Track Add(double at, double seconds, Func<double, double> sound)
        {
            var from = (int)(at * Rate);
            for (var i = 0; i < seconds * Rate && from + i < Samples.Length; i++) Samples[from + i] += (float)sound(i / (double)Rate);
            return this;
        }
        // A pressure wave, a crack of noise and a low thud.
        public Track Shot(double at, double level = .5)
        {
            double low = 0, air = 0;
            return Add(at, .3, t => { air += (Noise() - air) * .3; low += (Noise() - low) * .04; return level * ((1 - t / .0016) * Math.Exp(-t / .0016) * .8 + air * Math.Exp(-t / .02) * 1.1 + low * 5 * Math.Exp(-t / .05)); });
        }
        public Track Blast(double at, double level = .6)
        {
            double a = 0, b = 0;
            return Add(at, 1.6, t => { a += (Noise() - a) * .012; b += (Noise() - b) * .06; return level * (1 - Math.Exp(-t / .008)) * Math.Exp(-t / .4) * (a * 11 + b * 1.6); });
        }
        public Track Thump(double at, double level = .4) => Add(at, .16, t => level * Math.Sin(2 * Math.PI * 52 * t) * Math.Exp(-t / .035) * Math.Min(1, t / .006));
        public Track Hiss(double at, double seconds, double level) => Add(at, seconds, _ => Noise() * level);
        // Noise without its bright part, as tyres make; rough: its strength changes a dozen times a second.
        public Track Tyres(double at, double seconds, double level, bool rough)
        {
            double a = 0, b = 0, strength = 1, target = 1; var next = 0d;
            return Add(at, seconds, t =>
            {
                if (rough && t >= next) { target = .25 + 1.6 * _random.NextDouble(); next += .07; }
                strength += (target - strength) * .001;
                a += (Noise() - a) * .1; b += (a - b) * .1;
                return level * 4 * b * strength;
            });
        }

        public (List<SoundHit> Hits, SoundScene Scene, List<(double At, SoundScene Scene)> Scenes) Listen(float sensitivity = 0)
        {
            var hits = new List<SoundHit>(); var scenes = new List<(double, SoundScene)>();
            var sense = new SoundSense(hits.Add, (s, at) => scenes.Add((at / (double)Stopwatch.Frequency, s))) { Sensitivity = sensitivity };
            var stereo = new float[960];
            for (var at = 0; at + 480 <= Samples.Length; at += 480)
            {
                for (var i = 0; i < 480; i++) stereo[i * 2] = stereo[i * 2 + 1] = Samples[at + i];
                sense.Write(stereo, (long)((at + 480) * Tick));
            }
            return (hits, sense.Scene, scenes);
        }
    }

    private static int Found(IEnumerable<double> wanted, IEnumerable<SoundHit> hits, double late = .04) =>
        wanted.Count(w => hits.Any(h => h.At / (double)Stopwatch.Frequency - w is > -.012 and var d && d < late));

    [Fact]
    public void Shots_are_heard_once_each_and_in_time()
    {
        var track = new Track(12).Hiss(0, 12, .002);
        double[] at = [1, 1.8, 2.7, 4, 4.1, 4.2, 4.3, 4.4, 6, 7.3, 9, 10.1];
        for (var i = 0; i < at.Length; i++) track.Shot(at[i], i < 3 ? .3 : i < 8 ? .5 : .35);
        var (hits, _, _) = track.Listen();
        Assert.All(hits, h => Assert.Equal(SoundHitKind.Shot, h.Kind));
        Assert.Equal(at.Length, hits.Count);
        Assert.Equal(at.Length, Found(at, hits));
        Assert.All(hits, h => Assert.InRange(h.Strength, .3f, 1));
        Assert.DoesNotContain(hits, h => h.Musical);
    }

    [Fact]
    public void A_shot_is_felt_on_the_side_it_came_from()
    {
        var track = new Track(2).Shot(1);
        var hits = new List<SoundHit>();
        var sense = new SoundSense(hits.Add);
        var stereo = new float[track.Samples.Length * 2];
        for (var i = 0; i < track.Samples.Length; i++) { stereo[i * 2] = track.Samples[i]; stereo[i * 2 + 1] = track.Samples[i] * .2f; }
        sense.Write(stereo, (long)(track.Samples.Length * Tick));
        Assert.InRange(Assert.Single(hits).Balance, 0, .25f);
    }

    [Fact]
    public void A_blast_is_deep_and_its_boom_dies_away()
    {
        var (hits, _, scenes) = new Track(8).Hiss(0, 8, .002).Blast(2).Blast(5).Listen();
        Assert.Equal(2, Found([2, 5], hits, .06));
        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.True(h.Kind is SoundHitKind.Blast or SoundHitKind.Shot && h.Weight > .45f, h.ToString()));
        float Boom(double from, double to) => scenes.Where(s => s.At >= from && s.At < to).Average(s => s.Scene.Boom);
        Assert.True(Boom(2.05, 2.2) > .7f && Boom(2.05, 2.2) > Boom(2.7, 2.9) && Boom(4, 4.9) < .05f, $"{Boom(2.05, 2.2)} {Boom(2.7, 2.9)} {Boom(4, 4.9)}");
    }

    [Theory]
    [InlineData(65, .3)]
    [InlineData(110, .2)]
    public void A_heart_is_felt_once_its_rhythm_is_known(int perMinute, double second)
    {
        var track = new Track(14).Hiss(0, 14, .001);
        var beats = new List<double>();
        for (var t = .5; t < 13; t += 60d / perMinute) { beats.Add(t); beats.Add(t + second); track.Thump(t).Thump(t + second, .28); }
        var (hits, _, _) = track.Listen();
        Assert.All(hits, h => Assert.Equal(SoundHitKind.Beat, h.Kind));
        Assert.True(Found(beats.Skip(6), hits) >= beats.Skip(6).Count() * .85, $"{hits.Count} of {beats.Count}");
        // A few thumps without a rhythm are no heart.
        Assert.Empty(new Track(8).Hiss(0, 8, .001).Thump(1).Thump(1.9).Thump(4.3).Thump(4.9).Thump(6.8).Listen().Hits);
    }

    [Fact]
    public void Rain_and_road_are_told_apart()
    {
        var rain = new Track(6).Hiss(0, 6, .04).Listen();
        Assert.Empty(rain.Hits);
        Assert.True(rain.Scene is { Rain: > .5f, Road: < .1f, Engine: 0 }, rain.Scene.ToString());
        var asphalt = new Track(6).Tyres(0, 6, .25, false).Listen();
        Assert.Empty(asphalt.Hits);
        Assert.True(asphalt.Scene is { Road: > .5f, Rain: < .1f, Rough: < .2f }, asphalt.Scene.ToString());
        var dirt = new Track(6).Tyres(0, 6, .25, true).Listen();
        Assert.True(dirt.Scene.Rough > .6f && dirt.Scenes.Where(s => s.At > 3).Average(s => s.Scene.Road) > .2f, dirt.Scene.ToString());
        // It stops when the sound does.
        Assert.True(new Track(9).Hiss(1, 4, .04).Listen().Scene.Rain < .02f);
    }

    private static Track Drive(double seconds, List<double> gears)
    {
        double hz = 60, phase = 0, shift = 0, from = 0;
        return new Track(seconds).Add(0, seconds, t =>
        {
            if (shift > 0) { shift -= 1d / Rate; hz = from * (.68 + .32 * shift / .1); }
            else if ((hz += 45d / Rate) >= 160) { gears.Add(t); from = hz; shift = .1; }
            phase += 2 * Math.PI * hz / Rate;
            return .12 * (Math.Sin(phase) + .5 * Math.Sin(2 * phase + 1) + .35 * Math.Sin(phase / 2 + 2) + .2 * Math.Sin(3 * phase));
        });
    }

    [Fact]
    public void Wind_is_known_by_its_gusts()
    {
        double a = 0, b = 0;
        var track = new Track(24, 6);
        track.Add(0, 24, t => { a += (track.Noise() - a) * .12; b += (a - b) * .12; return .9 * b * Math.Pow(10, 7 * Math.Sin(2 * Math.PI * t / 5.3) * Math.Sin(2 * Math.PI * t / 3.1) / 20); });
        var gusty = track.Listen().Scenes.Where(s => s.At > 12).Select(s => s.Scene.Wind).ToArray();
        Assert.True(gusty.Average() > .3 && gusty.Max() - gusty.Min() > .15, $"{gusty.Average()} {gusty.Min()} {gusty.Max()}");
        foreach (var other in new[] { new Track(16).Tyres(0, 16, .3, false), new Track(16).Hiss(0, 16, .05), new Track(16).Add(0, 16, t => .2 * Math.Sin(2 * Math.PI * 220 * t) * (1 + .7 * Math.Sin(2 * Math.PI * t / 4))) })
            Assert.All(other.Listen().Scenes, s => Assert.True(s.Scene.Wind < .1f, $"{s.At}: {s.Scene.Wind}"));
    }

    [Theory]
    [InlineData(500)]
    [InlineData(750)]
    public void Automatic_fire_is_heard_round_by_round(int perMinute)
    {
        var times = Enumerable.Range(0, 24).Select(i => 1 + i * 60d / perMinute).ToArray();
        var track = new Track(5); foreach (var t in times) track.Shot(t);
        var hits = track.Listen().Hits;
        Assert.True(Found(times, hits) >= 21, $"{Found(times, hits)} of 24");
        Assert.True(hits.Count <= 25);
    }

    [Fact]
    public void An_engine_is_followed_through_its_gears()
    {
        var gears = new List<double>();
        var (hits, _, scenes) = Drive(12, gears).Listen();
        Assert.True(gears.Count >= 5);
        Assert.All(hits, h => Assert.Equal(SoundHitKind.Gear, h.Kind));
        Assert.True(Found(gears.Where(g => g < 11.6), hits, .4) >= gears.Count(g => g < 11.6) - 1 && hits.Count <= gears.Count, $"{string.Join(' ', gears.Select(g => g.ToString("0.0")))} heard {string.Join(' ', hits.Select(h => (h.At / (double)Stopwatch.Frequency).ToString("0.0")))}");
        Assert.True(scenes.Where(s => s.At > 2).Average(s => s.Scene.Engine) > .7f);
        Assert.All(scenes.Where(s => s.At > 2 && s.At < gears[0] - .1), s => Assert.InRange(s.Scene.EngineHz, 60, 170));
    }

    [Fact]
    public void Music_beeps_and_silence_are_not_events()
    {
        Assert.Empty(new Track(4).Listen().Hits);
        var beeps = new Track(10).Hiss(0, 10, .001);
        for (var i = 0; i < 8; i++) beeps.Add(1 + i * 1.1, .12, t => .5 * Math.Sin(2 * Math.PI * (600 + 200 * (i % 4)) * t) * Math.Exp(-t / .04));
        Assert.Empty(beeps.Listen().Hits);
        // A steady drum is as sudden as a shot, but it keeps time.
        var drums = new Track(12).Hiss(0, 12, .001);
        for (var t = .5; t < 11.5; t += .5) drums.Shot(t, .4);
        var hits = drums.Listen().Hits;
        Assert.All(hits.Skip(7), h => Assert.True(h.Musical));
        // A tune in the bass jumps from note to note as no engine does.
        double[] notes = [41, 41, 49, 55, 62, 55, 49, 37]; double phase = 0;
        var tune = new Track(12).Add(0, 12, t => { phase += 2 * Math.PI * notes[(int)(t / .3) % 8] / Rate; return .2 * (Math.Sin(phase) + .5 * Math.Sin(2 * phase) + .3 * Math.Sin(3 * phase)); }).Listen();
        var engine = tune.Scenes.Where(s => s.At > 4).Average(s => s.Scene.Engine); var gears = tune.Hits.Count(h => h.At > 4 * Stopwatch.Frequency);
        Assert.True(engine < .3f && gears <= 2, $"engine {engine}, gears {gears}");
    }

    [Fact]
    public void Bad_samples_do_not_stay_in_the_filters()
    {
        var hits = new List<SoundHit>();
        var sense = new SoundSense(hits.Add);
        var bad = new float[960];
        for (var i = 0; i < bad.Length; i++) bad[i] = i % 3 == 0 ? float.NaN : i % 3 == 1 ? float.PositiveInfinity : 1e30f;
        sense.Write(bad, 1);
        var track = new Track(4).Shot(3);
        var stereo = track.Samples.SelectMany(v => new[] { v, v }).ToArray();
        hits.Clear();
        sense.Write(stereo, (long)(4 * (double)Stopwatch.Frequency));
        Assert.Contains(hits, h => h.Kind == SoundHitKind.Shot && Math.Abs(h.At / (double)Stopwatch.Frequency - 3) < .03);
        Assert.True(float.IsFinite(sense.Scene.Rain + sense.Scene.Road + sense.Scene.Engine));
    }

    // ---- Effects ---------------------------------------------------------------------------------------

    private static double Rms(ReadOnlySpan<float> x) { double s = 0; foreach (var v in x) s += v * v; return Math.Sqrt(s / Math.Max(1, x.Length)); }

    /// <summary>The share of a waveform's power above 250 Hz.</summary>
    private static double Rattle(ReadOnlySpan<float> x)
    {
        Biquad a = Biquad.HighPass(250, Rate), b = Biquad.HighPass(250, Rate); double all = 0, high = 0;
        foreach (var v in x) { var h = b.Next(a.Next(v)); all += v * v; high += h * h; }
        return high / Math.Max(1e-9, all);
    }

    [Fact]
    public void Every_effect_can_be_felt_and_none_overloads_the_actuators()
    {
        foreach (var effect in Enum.GetValues<SmartEffect>())
            foreach (var profile in SmartProfile.Presets.Append(new SmartProfile(Strength: 150, Shots: 150, Blasts: 150, Heartbeat: 150, Rain: 150, Road: 150, Engine: 150, Gear: 150, Wind: 150, Texture: 150)))
            {
                var clip = SmartVoice.Sample(effect, profile);
                var peak = Math.Max(clip.Left.Take(clip.Length).Max(Math.Abs), clip.Right.Take(clip.Length).Max(Math.Abs));
                Assert.True(peak is > .08f and <= 1, $"{effect}: {peak}");
                // Felt, not heard: hardly anything where an actuator rattles.
                if (profile.Strength <= 100) Assert.True(Rattle(clip.Left.AsSpan(0, clip.Length)) < .06, $"{effect} rattles: {Rattle(clip.Left.AsSpan(0, clip.Length))}");
                Assert.True(clip.Length is > 48000 and <= 48000 * 5);
                // It ends in rest, not in a click.
                Assert.True(Math.Abs(clip.Left[clip.Length - 1]) < .05f, $"{effect} ends at {clip.Left[clip.Length - 1]}");
            }
    }

    [Fact]
    public void Hits_keep_their_own_moment_and_side_and_old_ones_are_dropped()
    {
        var voice = new SmartVoice();
        voice.Configure(new());
        float[] left = new float[1024], right = new float[1024];
        var now = 100L * Stopwatch.Frequency;
        voice.Push(new(SmartEffect.Shot, 1, .3f, 0, now - (long)(600 * Tick)));
        voice.Render(left, right, now, Tick);
        Assert.True(left.Take(420).All(v => v == 0));
        Assert.True(left.Skip(424).Take(200).Max(Math.Abs) > .3f);
        Assert.True(Rms(left) > 2 * Rms(right) && Rms(right) > 0);
        // One for later waits; one from a second ago is over.
        voice.Reset();
        Array.Clear(left); Array.Clear(right);
        voice.Push(new(SmartEffect.Shot, 1, .3f, .5f, now - Stopwatch.Frequency));
        voice.Push(new(SmartEffect.Shot, 1, .3f, .5f, now + (long)(1500 * Tick)));
        voice.Render(left, right, now, Tick);
        Assert.True(left.All(v => v == 0) && !voice.Active);
        voice.Render(left, right, now + (long)(1024 * Tick), Tick);
        Assert.True(left.All(v => v == 0));
        voice.Render(left, right, now + (long)(2048 * Tick), Tick);
        Assert.True(left.Take(470).All(v => v == 0) && Rms(left) > .05);
    }

    [Fact]
    public void Lasting_effects_fade_when_the_game_falls_silent_and_yield_to_its_own_vibration()
    {
        var voice = new SmartVoice();
        voice.Configure(new SmartProfile(Rain: 100));
        float[] left = new float[4800], right = new float[4800];
        var now = 100L * Stopwatch.Frequency;
        double Play(float rumble, bool heard)
        {
            Array.Clear(left); Array.Clear(right);
            now += (long)(4800 * Tick);
            if (heard) voice.Hear(new(Rain: 1), now);
            voice.Render(left, right, now, Tick, rumble);
            return Rms(left);
        }
        double Mean(int blocks, float rumble) => Enumerable.Range(0, blocks).Select(_ => Play(rumble, true)).Average();
        Play(0, true); Play(0, true);
        var free = Mean(20, 0); Play(1, true); Play(1, true);
        var beside = Mean(20, 1);
        Assert.True(free > .03 && beside < free * .6, $"{free} {beside}");
        for (var i = 0; i < 12; i++) Play(0, false);
        Assert.True(Play(0, false) == 0 && !voice.Active);
    }

    [Fact]
    public void Strength_scales_an_effect_and_zero_switches_it_off()
    {
        double Shot(SmartProfile p)
        {
            var voice = new SmartVoice(); voice.Configure(p);
            float[] left = new float[2400], right = new float[2400];
            voice.Push(new(SmartEffect.Shot, .5f, .3f, .5f, 100L * Stopwatch.Frequency - (long)(2400 * Tick)));
            voice.Render(left, right, 100L * Stopwatch.Frequency, Tick);
            return Rms(left);
        }
        var full = Shot(new());
        Assert.InRange(Shot(new(Shots: 50)) / full, .48, .52);
        Assert.InRange(Shot(new(Strength: 50)) / full, .48, .52);
        Assert.Equal(0, Shot(new(Shots: 0)));
        Assert.Equal(0, Shot(new(Strength: 0)));
    }

    [Fact]
    public void A_blast_ends_in_the_games_own_sound_and_a_shot_has_none_of_it()
    {
        double[] Played(SmartEffect effect, int texture)
        {
            var voice = new SmartVoice { FeltDelay = 0 };
            voice.Configure(new(Texture: texture));
            float[] left = new float[480], right = new float[480], hum = new float[480], none = new float[480];
            var loud = new double[60];
            for (var n = 0; n < loud.Length; n++)
            {
                var now = 100L * Stopwatch.Frequency + (long)((n + 1) * 480 * Tick);
                // The game hums at 300 Hz on the left all the time; the event is in the 20th hundredth of a second.
                for (var i = 0; i < 480; i++) hum[i] = .5f * MathF.Sin(2 * MathF.PI * 300 * (n * 480 + i) / Rate);
                voice.Felt.Write(hum, none, now);
                if (n == 20) voice.Push(new(effect, 1, .3f, .5f, now - (long)(480 * Tick)));
                Array.Clear(left); Array.Clear(right);
                voice.Render(left, right, now, Tick);
                double s = 0, c = 0;
                for (var i = 0; i < 480; i++) { s += left[i] * Math.Sin(2 * Math.PI * 300 * i / Rate); c += left[i] * Math.Cos(2 * Math.PI * 300 * i / Rate); }
                loud[n] = Math.Sqrt(s * s + c * c) / 240;
            }
            return loud;
        }
        var felt = Played(SmartEffect.Blast, 100);
        Assert.All(felt.Take(20), v => Assert.Equal(0, v));
        Assert.True(felt.Skip(24).Take(6).Average() > .3, string.Join(' ', felt.Skip(20).Take(12)));
        Assert.True(felt[^1] < felt[26] * .75);
        Assert.True(Played(SmartEffect.Blast, 0).Skip(26).Max() < .1);
        Assert.True(Played(SmartEffect.Shot, 100).Skip(24).Max() < .05);
    }

    [Fact]
    public void Felt_sound_is_read_at_its_own_time_and_without_gaps()
    {
        var felt = new FeltSound(); float[] l = new float[100], r = new float[100], left = new float[70], right = new float[70];
        Assert.False(felt.Read(left, right, 0, 1, false));
        for (var n = 0; n < 40; n++)
        {
            for (var i = 0; i < 100; i++) { l[i] = n * 100 + i; r[i] = -l[i]; }
            felt.Write(l, r, 1000 + (n + 1) * 100);
        }
        Assert.True(felt.Read(left, right, 1000 + 2500, 1, true));
        Assert.Equal(2500, left[0]); Assert.Equal(-2569, right[69]);
        // The clock may be off by a little: the sound goes on where it was.
        Assert.True(felt.Read(left, right, 1000 + 2590, 1, false));
        Assert.Equal(2570, left[0]);
        Assert.True(felt.Read(left, right, 1000 + 3990, 1, true));
        Assert.Equal(3999, left[9]); Assert.Equal(0, left[10]);
        Assert.False(felt.Read(left, right, 1000 + 9000, 1, true));
    }

    // ---- Profiles --------------------------------------------------------------------------------------

    [Fact]
    public void Shared_profiles_come_back_unchanged_and_anything_else_is_refused()
    {
        foreach (var profile in SmartProfile.Presets.Append(SmartProfile.Driving with { Name = "رالی · Rally №1", FireButton = 1 }))
        {
            Assert.Equal(profile, profile.Safe());
            Assert.Equal(profile, SmartProfileFile.Decode(SmartProfileFile.Encode(profile)));
        }
        var text = Encoding.UTF8.GetString(SmartProfileFile.Encode(SmartProfile.Shooter with { Name = "Mine" }));
        void Refused(string changed) { Assert.NotEqual(text, changed); Assert.ThrowsAny<Exception>(() => SmartProfileFile.Decode(Encoding.UTF8.GetBytes(changed))); }
        Refused(text.Replace("smart/1", "smart/2"));
        Refused(text.Replace("\"Shots\": 100", "\"Shots\": 900"));
        Refused(text.Replace("\"Shots\": 100", "\"Shots\": \"100\""));
        Refused(text.Replace("\"Shots\": 100,", ""));
        Refused(text.Replace("\"Shots\": 100", "\"Shots\": 100, \"Shots\": 100"));
        Refused(text.Replace("\"Shots\": 100", "\"Shots\": 100, \"Run\": \"calc.exe\""));
        Refused(text.Replace("\"Trigger\": 1", "\"Trigger\": 9"));
        Refused(text.Replace("Mine", new string('a', 60)));
        Refused(text.Replace("Mine", "a\\u202Eb"));
        Refused(text.Replace("\"Mine\"", "null"));
        Refused("{}"); Refused("");
        Assert.ThrowsAny<Exception>(() => SmartProfileFile.Decode(new byte[20000]));
    }

    [Fact]
    public void A_controller_profile_carries_its_smart_profile_but_not_the_switch()
    {
        var settings = new AppSettings(SmartHaptics: true, Smart: SmartProfile.Adventure, SmartScreen: true, SmartTelemetry: true);
        var other = ProfileSlot.From(settings).ApplyTo(new AppSettings());
        Assert.Equal(SmartProfile.Adventure, other.Smart);
        Assert.False(other.SmartHaptics || other.SmartScreen || other.SmartTelemetry);
        Assert.False(new AppSettings().SmartHaptics);
    }

    // ---- Triggers --------------------------------------------------------------------------------------

    private static int[] Forces(ReadOnlySpan<byte> effect)
    {
        var active = effect[1] | effect[2] << 8; var bits = BinaryPrimitives.ReadUInt32LittleEndian(effect[3..]);
        return [.. Enumerable.Range(0, 10).Select(i => (active >> i & 1) == 0 ? 0 : (int)(bits >> 3 * i & 7) + 1)];
    }

    [Fact]
    public void A_bow_grows_heavier_and_a_gun_breaks()
    {
        var bow = DualSenseEffects.Feel(new(TriggerFeel.Bow, 8, false, 0, 0));
        Assert.Equal(0x0c, bow[0]);
        Assert.Equal(0x21, bow[10]);
        var forces = Forces(bow.AsSpan(10, 11));
        Assert.Equal(0, forces[0]);
        Assert.Equal(1, forces[1]);
        Assert.Equal(8, forces[9]);
        for (var i = 1; i < 9; i++) Assert.True(forces[i] <= forces[i + 1]);
        var gun = DualSenseEffects.Feel(new(TriggerFeel.Gun, 5, false, 0, 0));
        Assert.Equal(0x25, gun[10]); Assert.Equal(0x21, gun[21]);
        // Swapped triggers: the effect moves to the trigger the finger is on.
        var swapped = DualSenseEffects.Feel(new(TriggerFeel.Gun, 5, true, 0, 0));
        Assert.Equal(0x25, swapped[21]); Assert.Equal(0x21, swapped[10]);
        var pedals = DualSenseEffects.Feel(new(TriggerFeel.Pedals, 4, false, 5, 0));
        Assert.Equal(0x26, pedals[21]); Assert.Equal(0x21, pedals[10]);
        for (var force = 1; force <= 8; force++)
            foreach (var feel in Enum.GetValues<TriggerFeel>())
                Assert.True(DualSenseEffects.Feel(new(feel, force, false, 0, 0)).Skip(1).Take(9).All(b => b == 0), "only the triggers may be touched");
    }

    [Fact]
    public void The_trigger_fits_the_weapon()
    {
        TriggerFeelState With(WeaponKind weapon, int rate = 0, int force = 5) => new(TriggerFeel.Gun, force, false, 0, 0, weapon, weapon, rate);
        (int Start, int End, int Force) Wall(WeaponKind weapon) => DualSenseEffects.GunWall(weapon, 5) is var z ? (z.Start, z.End, z.Force) : default;
        var (light, automatic, heavy, unknown) = (Wall(WeaponKind.Light), Wall(WeaponKind.Automatic), Wall(WeaponKind.Heavy), Wall(WeaponKind.Unknown));
        Assert.True(light.Force < unknown.Force && unknown.Force < heavy.Force);
        Assert.True(automatic.End <= light.End && light.End < heavy.End);
        // Free travel first, then a short stiff stretch: a break, not a spring.
        foreach (var wall in new[] { light, automatic, heavy, unknown }) Assert.True(wall.Start >= 2 && wall.End - wall.Start <= 2);
        // The aiming trigger is as heavy as the weapon.
        int Aim(WeaponKind weapon) => Forces(DualSenseEffects.Feel(With(weapon)).AsSpan(21, 11))[5];
        Assert.True(Aim(WeaponKind.Light) < Aim(WeaponKind.Automatic) && Aim(WeaponKind.Automatic) < Aim(WeaponKind.Heavy));
        // Four walls that differ on the controller too, and stay within what it accepts.
        Assert.Equal(4, Enum.GetValues<WeaponKind>().Select(w => Convert.ToHexString(DualSenseEffects.Feel(With(w)), 10, 11)).Distinct().Count());
        foreach (var weapon in Enum.GetValues<WeaponKind>())
            for (var force = 1; force <= 8; force++)
                Assert.Equal(0x25, DualSenseEffects.Feel(With(weapon, force: force))[10]);
        // Asked to, it trembles as often as the gun fires, and softly; the frequency is the effect's tenth byte.
        var tremble = DualSenseEffects.Feel(With(WeaponKind.Automatic, 12, 8));
        Assert.Equal((0x26, 12), (tremble[10], tremble[10 + 9]));
        Assert.True(Forces(tremble.AsSpan(10, 11)).Max() <= 2);
    }

    private static long Msec(double ms) => (long)((100_000 + ms) * Stopwatch.Frequency / 1000);

    [Fact]
    public void A_weapon_is_known_by_the_depth_and_rhythm_of_its_shots()
    {
        var gun = new WeaponSense(); var t = 0d;
        void Single(float depth, int times) { for (var i = 0; i < times; i++) gun.Shot(depth, Msec(t += 600), false); }
        Assert.Equal(WeaponKind.Unknown, gun.Kind);
        Single(.25f, 3); Assert.Equal(WeaponKind.Light, gun.Kind);
        Assert.Equal(0, gun.Firing(Msec(t + 10), true));
        Single(.9f, 1); Assert.Equal(WeaponKind.Heavy, gun.Kind);
        Single(.52f, 5); Assert.Equal(WeaponKind.Unknown, gun.Kind);
        // 600 rounds a minute, one of them not heard.
        gun.Shot(.5f, Msec(t += 600), false);
        for (var i = 1; i < 8; i++) { t += 100; if (i != 5) gun.Shot(.5f, Msec(t), true); }
        Assert.Equal((WeaponKind.Automatic, 10), (gun.Kind, gun.Rate));
        Assert.Equal(10, gun.Firing(Msec(t + 60), true));
        Assert.Equal(0, gun.Firing(Msec(t + 60), false));
        Assert.Equal(0, gun.Firing(Msec(t + 400), true));
        // A short burst does not make it forget; one shot for each pull does.
        gun.Shot(.5f, Msec(t += 900), false); gun.Shot(.5f, Msec(t += 100), true);
        Assert.Equal(WeaponKind.Automatic, gun.Kind);
        Single(.25f, 5); Assert.Equal(WeaponKind.Light, gun.Kind);
    }

    [Fact]
    public void The_shot_falls_on_the_click_and_the_trigger_must_come_forward_for_the_next()
    {
        foreach (var weapon in Enum.GetValues<WeaponKind>())
        {
            var sear = new TriggerSear(); var wall = DualSenseEffects.GunWall(weapon, 5); var click = 0d;
            for (var pull = 0d; pull <= 1; pull += .01)
            {
                var seen = sear.Apply(pull, wall);
                if (seen > 0 && click == 0) click = pull;
                Assert.True(seen == 0 || seen >= .4, "a game must see it as pulled at once");
            }
            Assert.InRange(click, wall.End / 10d, .95);
            Assert.Equal(1, sear.Apply(1, wall), 6);
            // Easing off within the wall keeps firing; an automatic must not stutter.
            Assert.True(sear.Apply(wall.Start / 10d + .1, wall) > 0);
            Assert.Equal(0, sear.Apply(wall.Start / 10d, wall));
            Assert.Equal(0, sear.Apply(wall.End / 10d - .05, wall));
            Assert.True(sear.Apply(1, wall) > 0);
        }
        using var smart = new SmartHaptics(_ => { });
        double Seen(SmartProfile profile, double pull) { smart.Configure(new(true, profile, false, 0, 0)); return smart.Click(pull, .123); }
        // Nothing is held back until two shots of the player's were heard, and never from the middle of a pull.
        Assert.Equal(.123, Seen(SmartProfile.Shooter, 0)); Assert.Equal(.123, Seen(SmartProfile.Shooter, .3));
        var clock = smart.Clock; var t = 0d;
        void Pull(double held, bool shot)
        {
            for (double at = 0; at < held + 300; at += 4)
            {
                clock.Hold(at < held, Msec(t + at));
                if (shot && at == 60) Assert.Equal(Round.Now, clock.Heard(Msec(t + at), Tone.Own, 0, out _));
            }
            t += held + 300;
        }
        Pull(150, true); Assert.False(clock.Gun);
        Pull(150, true); Assert.True(clock.Gun);
        Assert.Equal(.123, Seen(SmartProfile.Shooter, .3));
        Seen(SmartProfile.Shooter, 0);
        Assert.Equal(0, Seen(SmartProfile.Shooter, .3));
        Assert.True(Seen(SmartProfile.Shooter, 1) > .9);
        foreach (var other in new[] { SmartProfile.Shooter with { Click = false }, SmartProfile.Shooter with { FireButton = 1 }, SmartProfile.Adventure }) Assert.Equal(.123, Seen(other, .3));
        // Into a car: held for long, and nothing goes off.
        Pull(3000, false); Assert.False(clock.Gun || clock.Pedal);
        Seen(SmartProfile.Shooter, 0); Assert.Equal(.123, Seen(SmartProfile.Shooter, .3));
        Pull(3000, false); Assert.True(clock.Pedal);
        // And out of it again.
        Pull(150, true); Pull(150, true); Assert.True(clock.Gun && !clock.Pedal);
    }

    [Fact]
    public void A_busy_port_for_driving_data_is_tried_again()
    {
        var log = new List<string>();
        var other = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var port = ((System.Net.IPEndPoint)other.Client.LocalEndPoint!).Port;
        using var smart = new SmartHaptics(log.Add) { RetryMs = 50 };
        smart.Configure(new(true, SmartProfile.Driving, false, port, 0));
        void Wait(int ms) { for (var end = Environment.TickCount64 + ms; Environment.TickCount64 < end; Thread.Sleep(10)) smart.Update(SmartState.NoGame, 0, "", new(), Environment.TickCount64); }
        Wait(300);
        Assert.Single(log);
        other.Dispose();
        Wait(300);
        Assert.Equal(2, log.Count);
        using var game = new System.Net.Sockets.UdpClient();
        for (var n = 0; n < 50 && !smart.Status().Driving; n++) { game.Send(Packet(324), new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port)); Thread.Sleep(20); }
        Assert.True(smart.Status().Driving);
    }

    // ---- One recoil for one round -----------------------------------------------------------------------

    /// <summary>
    /// Plays a pull of the trigger to the clock, 4 ms at a time, and returns when a round was felt.
    /// <paramref name="late"/>: ms from the shot until its sound has been recognised; the game's vibration comes at once.
    /// </summary>
    private static List<double> Felt(RecoilClock clock, WeaponSense gun, ref double t, double[] shots, double held, Func<int, bool> vibrates, Func<int, bool> heard, double late = 55)
    {
        var felt = new List<double>(); var start = t;
        for (double at = 0; at < held + 400; at += 4)
        {
            var now = Msec(start + at);
            clock.Hold(at < held, now);
            for (var i = 0; i < shots.Length; i++)
            {
                if (vibrates(i) && shots[i] >= at && shots[i] < at + 4 && clock.Vibration(.8f, Msec(start + shots[i]), gun.Pace)) felt.Add(shots[i]);
                if (vibrates(i) && shots[i] + 40 >= at && shots[i] + 40 < at + 4) clock.Vibration(0, Msec(start + shots[i] + 40), gun.Pace);
                if (!heard(i) || shots[i] + late < at || shots[i] + late >= at + 4) continue;
                var sound = Msec(start + shots[i] + 30);
                var round = clock.Heard(sound, Tone.Own, gun.Pace, out var skipped);
                if (skipped != 0) gun.Shot(.5f, skipped, true);
                if (round != Round.Other) { gun.Shot(.5f, sound, clock.Rounds > 1); }
                if (round == Round.Now) felt.Add(shots[i] + 30);
            }
            if (clock.Due(now, gun.Period, out var due, out _)) felt.Add((due - Msec(start)) * 1000d / Stopwatch.Frequency);
        }
        t = start + held + 1500;
        return felt;
    }

    public enum Gun { Tapped, Held, Automatic, Rumbling }

    /// <summary>
    /// Three minutes of play with made-up shots: the player's own in the middle, others' at random moments, and hits
    /// the player takes, which the game vibrates with. Returns knocks without a shot of the player's and own shots
    /// without a knock, both per 100 own shots, and how many hits were taken for shots.
    /// </summary>
    /// <param name="gun">Tapped and held pistol, automatic, and an automatic whose vibration does not pause between rounds.</param>
    /// <param name="around">Others' shots come from anywhere and any distance, not from the very place of the player's gun.</param>
    private static (double Extra, double Missed, int Taken, int Hits, int Shots) Fight(Gun gun, bool vibrates, double others, bool around, double hits)
    {
        var random = new Random(3); var clock = new RecoilClock(); var weapon = new WeaponSense();
        var own = new List<double>(); var felt = new List<double>(); int hurt = 0, taken = 0;
        double nextOther = 300, nextHit = 700, pull = 500, held = 0, shot = -1, quiet = -1; bool down = false, shaking = false;
        var sounds = new PriorityQueue<(double At, Tone Tone), double>();
        double After(double least, double perSecond) => least - Math.Log(1 - random.NextDouble()) * 1000 / perSecond;
        float Between(double low, double high) => (float)(low + (high - low) * random.NextDouble());
        bool Shake(float level, double at) => clock.Vibration(level, Msec(at), weapon.Pace);
        for (double at = 0; at < 180_000; at++)
        {
            if (!down && at >= pull) { down = true; pull = at; shot = at + 25; held = gun switch { Gun.Tapped => 90 + random.Next(60), Gun.Held => 250 + random.Next(400), _ => 300 + random.Next(1500) }; }
            if (down && at >= pull + held) { down = false; pull = at + 250 + random.Next(500); }
            if (at % 4 == 0) clock.Hold(down, Msec(at));
            if (shot >= 0 && at >= shot)
            {
                if (down || shot < pull + 40)
                {
                    own.Add(at);
                    sounds.Enqueue((at + 30, new(Between(.44, .56), Between(.8, 1))), at + 45);
                    if (vibrates && (gun != Gun.Rumbling || !shaking)) { shaking = true; if (Shake(.6f, at)) felt.Add(at); }
                    if (vibrates) quiet = at + 55;
                }
                shot = gun >= Gun.Automatic && down ? at + 92 : -1;
            }
            if (quiet > 0 && at >= quiet && (gun != Gun.Rumbling || !down)) { shaking = false; Shake(0, at); quiet = -1; }
            if (hits > 0 && at >= nextHit)
            {
                hurt++; Shake(0, at); if (Shake(1, at)) { taken++; felt.Add(at); }
                shaking = true; quiet = at + 160; nextHit = at + After(400, hits);
            }
            if (others > 0 && at >= nextOther)
            {
                sounds.Enqueue((at, around ? new(Between(.1, .9), Between(.35, 1)) : new(.5f, Between(.65, 1))), at + 15);
                nextOther = at + After(40, others);
            }
            while (sounds.TryPeek(out var sound, out var due) && due <= at)
            {
                sounds.Dequeue();
                var round = clock.Heard(Msec(sound.At), sound.Tone, weapon.Pace, out var skipped);
                if (round == Round.Other) continue;
                if (skipped != 0) weapon.Shot(.4f, skipped, true);
                weapon.Shot(.4f, Msec(sound.At), clock.Rounds > 1);
                if (round == Round.Now) felt.Add(sound.At);
            }
            if (at % 4 == 0 && clock.Due(Msec(at), weapon.Period, out _, out _)) felt.Add(at);
        }
        // Each shot takes the nearest knock; what is left over belongs to nothing the player did.
        var missed = 0;
        foreach (var o in own)
        {
            var near = felt.Where(f => f - o is > -45 and < 75).OrderBy(f => Math.Abs(f - o - 15)).Cast<double?>().FirstOrDefault();
            if (near is { } knock) felt.Remove(knock); else missed++;
        }
        return (100d * felt.Count / own.Count, 100d * missed / own.Count, taken, hurt, own.Count);
    }

    [Theory]
    // Nobody else: exactly one knock for each shot. The first two that vibrate are left to the game while it is not known.
    [InlineData(Gun.Tapped, false, 0, true, 0, 0, 0)]
    [InlineData(Gun.Tapped, true, 0, true, 0, 0, 1.5)]
    [InlineData(Gun.Held, false, 0, true, 0, 0, 0)]
    [InlineData(Gun.Held, true, 0, true, 0, 0, 1.5)]
    [InlineData(Gun.Automatic, false, 0, true, 0, 0, 0)]
    [InlineData(Gun.Automatic, true, 0, true, 0, 0, .5)]
    [InlineData(Gun.Rumbling, true, 0, true, 0, 0, .5)]
    // Three other shots a second from all around.
    [InlineData(Gun.Tapped, false, 3, true, 0, 5, 1)]
    [InlineData(Gun.Tapped, true, 3, true, 0, 1, 1.5)]
    [InlineData(Gun.Held, false, 3, true, 0, 1, 1)]
    [InlineData(Gun.Held, true, 3, true, 0, 1, 2)]
    [InlineData(Gun.Automatic, false, 3, true, 0, 1, 1)]
    [InlineData(Gun.Automatic, true, 3, true, 0, 1, 1)]
    [InlineData(Gun.Rumbling, true, 3, true, 0, 1, 2)]
    // The worst case: from the very place of the player's gun, and as loud. Only the moment tells them apart.
    [InlineData(Gun.Tapped, false, 3, false, 0, 25, 1)]
    [InlineData(Gun.Tapped, true, 3, false, 0, 1, 1.5)]
    [InlineData(Gun.Held, false, 3, false, 0, 8, 1)]
    [InlineData(Gun.Automatic, false, 3, false, 0, 2, 2)]
    [InlineData(Gun.Automatic, true, 3, false, 0, 2, 1)]
    // The player is hit while firing, in games that vibrate with shots too and in games that do not.
    [InlineData(Gun.Tapped, false, 3, true, .7, 5, 6)]
    [InlineData(Gun.Tapped, true, 3, true, .7, 1, 2)]
    [InlineData(Gun.Held, false, 3, true, .7, 1, 6)]
    [InlineData(Gun.Held, true, 3, true, .7, 1, 3)]
    [InlineData(Gun.Automatic, false, 3, true, .7, 2, 2)]
    [InlineData(Gun.Automatic, true, 3, true, .7, 1, 1)]
    [InlineData(Gun.Rumbling, true, 3, true, .7, 1, 2)]
    public void In_a_fight_only_the_players_own_shots_knock(Gun gun, bool vibrates, double others, bool around, double hits, double extra, double missed)
    {
        var fight = Fight(gun, vibrates, others, around, hits);
        Assert.True(fight.Shots > 150);
        Assert.InRange(fight.Extra, 0, extra);
        Assert.InRange(fight.Missed, 0, missed);
        // A hit right between the pull and the bang cannot be told from the shot; any other is left to the game.
        Assert.InRange(fight.Taken, 0, fight.Hits / 15);
    }

    [Fact]
    public void A_shot_that_the_game_vibrates_with_is_felt_once_and_at_once()
    {
        var clock = new RecoilClock(); var gun = new WeaponSense(); var t = 0d;
        // Two shots to see that vibration and sound belong together; from then on the vibration gives the moment.
        for (var n = 0; n < 8; n++)
        {
            var felt = Felt(clock, gun, ref t, [60], 150, _ => true, _ => true);
            // The first two are felt as the game's own vibration, and nothing is added to it.
            if (n < 2) Assert.Empty(felt); else Assert.Equal(60, Assert.Single(felt), 1);
        }
        Assert.True(clock.Led && clock.GameVibrates);
        // Nothing the player did: a hit they take is left to the game, a shot nearby is someone else's.
        Assert.False(clock.Vibration(.9f, Msec(t + 10), 0));
        Assert.Equal(Round.Other, clock.Heard(Msec(t + 50), Tone.Own, 0, out _));
        // Without the vibration the sound gives the moment.
        Assert.Equal([90], Felt(clock, gun, ref t, [60], 150, _ => false, _ => true).Select(x => Math.Round(x)));
        // And in a game that vibrates while the trigger is held but never fires, it stops being taken for a shot.
        for (var n = 0; n < 6; n++) Felt(clock, gun, ref t, [60], 150, _ => true, _ => false);
        Assert.False(clock.Led);
        clock.Reset();
        Assert.False(clock.GameVibrates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Automatic_fire_keeps_its_rhythm_when_rounds_are_not_heard_and_ends_with_the_trigger(bool vibrates)
    {
        foreach (var gap in new[] { 66d, 86, 100, 120 })
        {
            var clock = new RecoilClock(); var gun = new WeaponSense(); var t = 0d;
            var shots = Enumerable.Range(0, 14).Select(i => 50 + i * gap).ToArray();
            var held = shots[^1] + 20;
            Felt(clock, gun, ref t, shots, held, _ => vibrates, _ => true);
            Felt(clock, gun, ref t, shots, held, _ => vibrates, _ => true);
            // The third burst is in a noisy place: every fourth round is not heard.
            var felt = Felt(clock, gun, ref t, shots, held, _ => vibrates, i => i % 4 != 2);
            var gaps = felt.Zip(felt.Skip(1), (a, b) => b - a).ToArray();
            Assert.InRange(felt.Count, 13, 15);
            Assert.True(gaps.All(g => Math.Abs(g - gap) < 9), $"{gap}: {string.Join(' ', gaps.Select(g => g.ToString("0")))}");
            Assert.True(felt[^1] <= held + 35, "a round after the trigger was let go");
            // An empty magazine: the trigger is still down, the gun is silent.
            var empty = Felt(clock, gun, ref t, shots, held + 1500, _ => vibrates, _ => true);
            Assert.True(empty.Count <= shots.Length + 2 && empty[^1] < shots[^1] + 30 + 2.2 * gap, $"{empty.Count} rounds, last {empty[^1] - shots[^1]} ms after the end");
        }
    }

    [Fact]
    public void A_trigger_that_is_held_like_an_accelerator_fires_nothing()
    {
        var clock = new RecoilClock();
        clock.Hold(true, Msec(0));
        Assert.Equal(Round.Other, clock.Heard(Msec(4000), Tone.Own, 0, out _));
        // A gun that needs a second to spin up is still one.
        clock.Hold(false, Msec(5000)); clock.Hold(true, Msec(6000));
        Assert.Equal(Round.Now, clock.Heard(Msec(7000), Tone.Own, 0, out _));
        Assert.Equal(Round.Now, clock.Heard(Msec(7080), Tone.Own, 0, out _));
    }

    /// <summary>What reaches the actuators, from the first shot on: the game's vibration and the recoil together.</summary>
    [Theory]
    [InlineData("pistol", .25f, 400, 6, false)]
    [InlineData("pistol", .25f, 400, 6, true)]
    [InlineData("automatic", .5f, 100, 16, false)]
    [InlineData("automatic", .5f, 100, 16, true)]
    [InlineData("shotgun", .9f, 900, 4, false)]
    [InlineData("shotgun", .9f, 900, 4, true)]
    public void Every_shot_is_one_knock_without_a_rattle(string name, float weight, int gap, int rounds, bool vibrates)
    {
        var clock = new RecoilClock(); var gun = new WeaponSense(); var voice = new SmartVoice(); voice.Configure(SmartProfile.Shooter);
        var synth = new RumbleSynth { Style = HapticStyle.Rich }; var line = new RumbleTimeline(); var all = new List<float>();
        float[] left = new float[1024], right = new float[1024];
        void Recoil(double at, float strength) => voice.Push(new(SmartEffect.Shot, strength, gun.Depth, .5f, Msec(at), true, gun.Period > 0 ? gun.Period / 1000 : 1));
        var next = 1024 / 48d;
        for (double at = 0; at < rounds * gap + 400; at += 1)
        {
            var now = Msec(at); var since = (at - 50) % gap; var on = at >= 50 && at < 50 + rounds * gap - gap / 2d;
            // An automatic is held down; the others are fired one pull at a time.
            clock.Hold(gap > 200 ? at >= 20 && (at + gap - 20) % gap < 120 : at >= 20 && at < 50 + (rounds - 1) * gap + 10, now);
            if (on && vibrates && since == 0) { line.Push(.6f, .45f, Msec(at + 300), now); if (clock.Vibration(.6f, now, gun.Pace)) Recoil(at, 1); }
            if (on && vibrates && since == 60) { line.Push(0, 0, 0, now); clock.Vibration(0, now, gun.Pace); }
            if (on && since == 45)
            {
                var sound = Msec(at - 15); var round = clock.Heard(sound, Tone.Own, gun.Pace, out var skipped);
                if (skipped != 0) gun.Shot(weight, skipped, true);
                if (round != Round.Other) gun.Shot(weight, sound, clock.Rounds > 1);
                if (round == Round.Now) Recoil(at, 1);
            }
            if (at % 4 == 0 && clock.Due(now, gun.Period, out var due, out var sure)) Recoil((due - Msec(0)) * 1000d / Stopwatch.Frequency + 15, .85f * sure);
            if (at < next) continue;
            Array.Clear(left); Array.Clear(right);
            line.Render(synth, left, right, Msec(next), Tick);
            voice.Render(left, right, Msec(next), Tick, line.Level);
            foreach (var v in left) all.Add(ControllerAudio.SoftClip(v));
            next += 1024 / 48d;
        }
        float[] x = [.. all]; var knocks = 0; double low = 0, peak = 0; var up = false;
        // Knocks: separate rises of the 8 ms envelope.
        for (var i = 0; i + 384 <= x.Length; i += 96)
        {
            var e = Rms(x.AsSpan(i, 384).ToArray());
            if (!up) { low = Math.Min(low, e); if (e > low + .12) { knocks++; up = true; peak = e; } }
            else { peak = Math.Max(peak, e); if (e < peak - .12 && e < peak * .7) { up = false; low = e; } }
        }
        var says = $"{name}, vibrates {vibrates}: {knocks} knocks for {rounds} shots, rattle {Rattle(x):0.000}, peak {x.Max(Math.Abs):0.00}";
        if (Environment.GetEnvironmentVariable("ZOUT") is { } file) lock (typeof(SmartTests)) File.AppendAllText(file, says + "\n");
        Assert.True(knocks == rounds && Rattle(x) < .04 && x.Max(Math.Abs) is > .4f and < 1, says);
    }

    [Fact]
    public void A_recoil_takes_the_place_of_the_games_own_vibration()
    {
        double[] Envelope(bool smart, double hitAt = 9)
        {
            var voice = new SmartVoice(); voice.Configure(SmartProfile.Shooter);
            float[] left = new float[1024], right = new float[1024]; var all = new List<float>(); var t0 = 100L * Stopwatch.Frequency;
            if (smart) voice.Push(new(SmartEffect.Shot, 1, .3f, .5f, t0 + (long)(4800 * Tick), true));
            for (var n = 0; n < 44; n++)
            {
                // The game vibrates evenly; then, maybe, the player is hit.
                var level = n * 1024 / (double)Rate >= hitAt ? .9f : .5f;
                for (var i = 0; i < 1024; i++) left[i] = right[i] = level * MathF.Sin(2 * MathF.PI * 170 * (n * 1024 + i) / Rate);
                voice.Render(left, right, t0 + (long)((n + 1) * 1024 * Tick), Tick, level);
                all.AddRange(left);
            }
            return [.. Enumerable.Range(0, all.Count / 480).Select(k => Rms(all.Skip(k * 480).Take(480).ToArray()))];
        }
        var alone = Envelope(false); var both = Envelope(true);
        Assert.All(Enumerable.Range(0, 9), k => Assert.Equal(alone[k], both[k], 3));
        Assert.True(both[11] > alone[11] * .7, "the push itself");
        Assert.True(both.Skip(16).Take(3).Max() < alone[16] * .35, $"after the push it should be quiet: {both[16]:0.00} {both[17]:0.00}");
        // What is left of that vibration returns without a jolt.
        Assert.True(both.Skip(16).Zip(both.Skip(20), (a, b) => b - a).Max() < .1, string.Join(' ', both.Select(v => v.ToString("0.00"))));
        Assert.True(both[^1] > alone[^1] * .85, "then the game goes on");
        // A hit soon after the shot is not swallowed.
        var struck = Envelope(true, .25); var free = Envelope(false, .25);
        Assert.True(struck[36] > free[36] * .75, $"{struck[36]} of {free[36]}");
    }

    // ---- Driving data ----------------------------------------------------------------------------------

    private static byte[] Packet(int length, float rpm = 6000, int gear = 3, float speed = 40, byte gas = 255, byte brake = 0, float rough = .1f, int kerb = 0, float puddle = 0, float slip = .2f, float accel = 3, float smash = 0, int cylinders = 6, int race = 1)
    {
        var p = new byte[length];
        void F(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(p.AsSpan(at), v);
        void I(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(at), v);
        I(0, race); F(8, 8000); F(12, 900); F(16, rpm); F(20, accel);
        I(116, kerb);
        for (var w = 0; w < 4; w++) { F(132 + 4 * w, puddle); F(148 + 4 * w, rough); F(180 + 4 * w, slip); }
        I(228, cylinders);
        if (length == 232) return p;
        var dash = length == 324 ? 244 : 232;
        if (length == 324) F(236, smash);
        F(dash + 12, speed); p[dash + 71] = gas; p[dash + 72] = brake; p[dash + 75] = (byte)gear;
        return p;
    }

    [Theory]
    [InlineData(311)]
    [InlineData(324)]
    [InlineData(331)]
    public void Forza_packets_of_every_length_are_read(int length)
    {
        Assert.True(ForzaPacket.TryRead(Packet(length, gear: 4, speed: 25, gas: 51, brake: 255, rough: .5f, kerb: 1, puddle: .25f, slip: 1.5f), out var f));
        Assert.Equal((6000, 6, 4, 25, true), (f.Rpm, f.Cylinders, f.Gear, f.Speed, f.Kerb));
        Assert.Equal((.2f, 1f, .5f, .25f, 1.5f), (f.Throttle, f.Brake, f.Rough, f.Puddle, f.Slip));
        Assert.Equal(0, ForzaPacket.TryRead(Packet(length, gear: 11), out f) ? f.Gear : -1);
        Assert.Equal(0, ForzaPacket.TryRead(Packet(length, gear: 0), out f) ? f.Gear : -1);
    }

    [Theory]
    [InlineData(232)]
    [InlineData(311)]
    [InlineData(324)]
    [InlineData(331)]
    public void A_packet_from_a_menu_is_not_driving_whatever_the_engine_does(int length)
    {
        // The engine still turns in the pause menu; only the first four bytes say that nobody is driving.
        Assert.True(ForzaPacket.TryRead(Packet(length, rpm: 4500, gear: 4, speed: 33), out _));
        Assert.False(ForzaPacket.TryRead(Packet(length, rpm: 4500, gear: 4, speed: 33, race: 0), out var f));
        Assert.Equal(default, f);
        // Neither of the two values the game documents: not taken for driving either.
        foreach (var odd in new[] { 2, -1, 256, int.MaxValue }) Assert.False(ForzaPacket.TryRead(Packet(length, race: odd), out _));
    }

    [Fact]
    public void Anything_that_is_not_a_packet_is_ignored()
    {
        Assert.True(ForzaPacket.TryRead(Packet(232), out var sled) && sled is { Gear: 0, Speed: 0 });
        foreach (var length in new[] { 0, 4, 231, 233, 310, 323, 325, 1500 }) Assert.False(ForzaPacket.TryRead(new byte[length], out _));
        foreach (var length in new[] { 0, 3, 4, 231, 233, 1500 }) Assert.False(ForzaPacket.Parked(new byte[length]));
        // A menu before the first race: every number is still zero.
        Assert.True(!ForzaPacket.TryRead(new byte[324], out _) && ForzaPacket.Parked(new byte[324]));
        Assert.False(ForzaPacket.Parked(Packet(324)) || ForzaPacket.Parked(Packet(324, race: 2)));
        Assert.False(ForzaPacket.TryRead(Packet(324, rpm: float.NaN), out _));
        Assert.True(ForzaPacket.TryRead(Packet(324, speed: float.NaN, rough: float.PositiveInfinity, slip: float.NaN, accel: float.NaN), out var f));
        Assert.True(float.IsFinite(f.Speed + f.Rough + f.Slip + f.Impact));
    }

    // ---- The rim of the picture ------------------------------------------------------------------------

    private static byte[] Picture(Func<int, int, (int R, int G, int B)> colour)
    {
        var p = new byte[ScreenSense.Width * ScreenSense.Height * 4];
        for (var y = 0; y < ScreenSense.Height; y++)
            for (var x = 0; x < ScreenSense.Width; x++)
            {
                var (r, g, b) = colour(x, y); var i = (y * ScreenSense.Width + x) * 4;
                (p[i], p[i + 1], p[i + 2]) = ((byte)b, (byte)g, (byte)r);
            }
        return p;
    }

    [Fact]
    public void The_heartbeat_for_a_red_edge_is_felt_although_heard_ones_are_off()
    {
        double Felt(bool own)
        {
            var voice = new SmartVoice(); voice.Configure(SmartProfile.Shooter);
            float[] left = new float[4800], right = new float[4800]; var now = 100L * Stopwatch.Frequency;
            voice.Push(new(SmartEffect.Heartbeat, .95f, 1, .5f, now - (long)(4000 * Tick), own));
            voice.Render(left, right, now, Tick);
            return Rms(left);
        }
        Assert.Equal(0, Felt(false));
        Assert.True(Felt(true) > .1);
    }

    [Fact]
    public void Only_a_rim_that_stays_red_is_danger()
    {
        static bool Edge(int x, int y) => x < 5 || y < 3 || x >= ScreenSense.Width - 5 || y >= ScreenSense.Height - 3;
        var calm = Picture((x, y) => (90, 100, 110));
        var hurt = Picture((x, y) => Edge(x, y) ? (170, 40, 40) : (90, 100, 110));
        var sunset = Picture((_, _) => (200, 70, 50));
        var wall = Picture((x, _) => x < 12 ? (200, 30, 30) : (90, 100, 110));
        var rim = new RedRim();
        for (var i = 0; i < 20; i++) Assert.Equal(0, rim.Next(calm));
        // One flash of a hit does not count, a rim that stays does.
        Assert.Equal(0, rim.Next(hurt)); Assert.Equal(0, rim.Next(calm)); Assert.Equal(0, rim.Next(calm));
        rim.Next(hurt); rim.Next(hurt);
        Assert.InRange(rim.Next(hurt), .3f, 1);
        for (var i = 0; i < 4; i++) rim.Next(calm);
        Assert.Equal(0, rim.Next(calm));
        for (var i = 0; i < 12; i++) { Assert.Equal(0, rim.Next(sunset)); }
        for (var i = 0; i < 12; i++) { Assert.Equal(0, rim.Next(wall)); }
    }

    // ---- All together ----------------------------------------------------------------------------------

    private sealed class PlayedGame(SoundTap tap) : IGameCapture
    {
        private readonly AutoResetEvent _signal = new(false);
        public WaitHandle Available => _signal;
        private readonly Queue<float[]> _packets = new();
        public void Send(float[] stereo) { lock (_packets) _packets.Enqueue(stereo); _signal.Set(); }
        public void Pull(BassBuffer buffer) { lock (_packets) while (_packets.TryDequeue(out var p)) tap(p); }
        public volatile bool Closed;
        public void Dispose() { Closed = true; _signal.Dispose(); }
    }

    private static void Until(Func<bool> done, string what)
    {
        for (var end = Environment.TickCount64 + 5000; !done(); Thread.Sleep(2)) Assert.True(Environment.TickCount64 < end, "Timed out: " + what);
    }

    [Fact]
    public void Only_the_players_own_shots_are_felt_and_the_trigger_stays_a_trigger()
    {
        PlayedGame? game = null; var messages = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var smart = new SmartHaptics(messages.Enqueue, (_, tap) => { var opened = new PlayedGame(tap); Volatile.Write(ref game, opened); return opened; });
        smart.Configure(new(true, SmartProfile.Shooter, false, 0, 0));
        var pad = new PadState();
        var still = smart.Triggers(false);
        void Update() => smart.Update(SmartState.Listening, 42, "Game", pad, Environment.TickCount64);
        Until(() => { Update(); return Volatile.Read(ref game) != null && smart.Status().State == SmartState.Listening; }, "listening");
        float Fire(bool own)
        {
            pad.RightTrigger = own ? 1 : 0;
            var track = new Track(.6, 9).Shot(.4);
            for (var at = 0; at + 480 <= track.Samples.Length; at += 480)
            {
                Update();
                game!.Send(track.Samples.AsSpan(at, 480).ToArray().SelectMany(v => new[] { v, v }).ToArray());
                Thread.Sleep(9);
                if (at > .42 * Rate && smart.Status().Levels![(int)SmartEffect.Shot] is > 0 and var level)
                {
                    // Its motor does not knock beside the recoil.
                    if (own) Assert.Equal(still, smart.Triggers(false)!.Value with { Aim = still!.Value.Aim });
                    return level;
                }
            }
            return 0;
        }
        Assert.Equal(0, Fire(false));
        var mine = Fire(true);
        Assert.True(mine > .9f, $"own {mine}");
        Thread.Sleep(700);
        // Someone else's are there for those who want them, and weaker.
        smart.Configure(new(true, SmartProfile.Shooter with { OtherShots = 40 }, false, 0, 0));
        Assert.InRange(Fire(false), .1f, .5f);
        // Switched off: nothing is listened to any more.
        smart.Update(SmartState.Off, 0, "", pad, Environment.TickCount64);
        Assert.Equal(SmartState.Off, smart.Status().State);
        Assert.Contains(messages, m => m.Contains("گوش می‌دهد"));
    }

    [Fact]
    public void A_driving_games_own_data_gives_gears_kerbs_and_crashes()
    {
        using var probe = new UdpClient(0); var port = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint!).Port; probe.Close();
        using var smart = new SmartHaptics(_ => { });
        smart.Configure(new(true, SmartProfile.Driving, false, port, 0));
        using var game = new UdpClient("127.0.0.1", port);
        float Level(SmartEffect e) => smart.Status().Levels![(int)e];
        void Send(byte[] p) => game.Send(p);
        Until(() => { Send(Packet(324)); return smart.Status().Driving; }, "data");
        Until(() => { Send(Packet(324)); return Level(SmartEffect.Engine) > .9f; }, "engine");
        Assert.Equal(0, Level(SmartEffect.Gear));
        Until(() => { Send(Packet(324, gear: 4)); return Level(SmartEffect.Gear) > .5f; }, "gear");
        Assert.Equal(0, Level(SmartEffect.Blast));
        Until(() => { Send(Packet(324, gear: 4, accel: 120)); return Level(SmartEffect.Blast) > .5f; }, "crash");
        Until(() => { Send(Packet(324, gear: 4, brake: 255, gas: 0, slip: 1.6f)); return smart.Triggers(false)!.Value.BrakeBuzz > 0; }, "locked wheels");
        Until(() => !smart.Status().Driving, "data ended");
        Assert.Equal(0, smart.Triggers(false)!.Value.BrakeBuzz);
        // A port that is taken is reported, not thrown.
        var said = new List<string>();
        using var second = new SmartHaptics(said.Add);
        second.Configure(new(true, SmartProfile.Driving, false, port, 0));
        Assert.Contains(said, m => m.Contains(port.ToString()));
    }

    /// <summary>A driving game on this PC, and what the two actuators would be given.</summary>
    private sealed class Road : IDisposable
    {
        private readonly UdpClient _game;
        public SmartHaptics Smart { get; }
        public Road(SmartProfile profile, int delay = 0, int dataMs = 60000, Func<uint, SoundTap, IGameCapture>? listen = null)
        {
            using var probe = new UdpClient(0); var port = ((System.Net.IPEndPoint)probe.Client.LocalEndPoint!).Port; probe.Close();
            Smart = new SmartHaptics(_ => { }, listen) { DataMs = dataMs };
            Smart.Configure(new(true, profile, false, port, delay));
            _game = new UdpClient("127.0.0.1", port);
        }
        public void Send(byte[] packet) => _game.Send(packet);
        /// <summary>The strongest moment of the next <paramref name="ms"/> milliseconds.</summary>
        public float Felt(int ms)
        {
            var most = 0f;
            for (var end = Stopwatch.GetTimestamp() + ms * Stopwatch.Frequency / 1000; Stopwatch.GetTimestamp() < end; Thread.Sleep(5))
            {
                float[] left = new float[480], right = new float[480];
                Smart.Voice.Render(left, right, Stopwatch.GetTimestamp(), Stopwatch.Frequency / 48000d);
                foreach (var v in left.Concat(right)) most = Math.Max(most, Math.Abs(v));
            }
            return most;
        }
        public void Dispose() { Smart.Dispose(); _game.Dispose(); }
    }

    [Theory]
    [InlineData(232)]
    [InlineData(311)]
    [InlineData(324)]
    [InlineData(331)]
    public void The_pause_menu_ends_everything_the_car_does_and_driving_on_brings_no_knock(int length)
    {
        // The data would stay fresh for a minute here: only the game's own word can end it.
        using var drive = new Road(SmartProfile.Driving);
        var smart = drive.Smart;
        float Level(SmartEffect e) => smart.Status().Levels![(int)e];
        byte[] Car(int race = 1, int gear = 4, float accel = 3) => Packet(length, rpm: 4500, gear: gear, speed: 33, brake: 255, slip: 1.6f, accel: accel, smash: length == 324 && accel > 50 ? 9 : 0, race: race);
        Until(() => { drive.Send(Car()); return smart.Status().Driving; }, "driving");
        Assert.True(Level(SmartEffect.Engine) > .5f);
        if (length != 232) Assert.True(smart.Triggers(false)!.Value.BrakeBuzz > 0);
        Until(() => { drive.Send(Car()); return drive.Felt(20) > .05f; }, "engine in the hands");

        for (var again = 0; again < 2; again++)
        {
            drive.Send(Car(race: 0));
            Until(() => !smart.Status().Driving, "menu");
            Assert.Equal((0, 0), (Level(SmartEffect.Engine), Level(SmartEffect.Road)));
            Assert.Equal(0, smart.Triggers(false)!.Value.BrakeBuzz);
            // The last of it fades within the smoothing time, counted in what was played: the wind takes longest.
            for (var blocks = 0; drive.Felt(1) > 0; blocks++) Assert.True(blocks < 80, "still felt after 0.8 s");
            Assert.Equal(0, drive.Felt(60));
        }
        // Back on the road in another gear, against a wall: that is where the car is, not what just happened.
        Until(() => { drive.Send(Car(gear: 2, accel: 120)); return smart.Status().Driving; }, "driving again");
        Assert.Equal((0, 0, 0), (Level(SmartEffect.Gear), Level(SmartEffect.Blast), Level(SmartEffect.Shot)));
        if (length == 232) return;
        Until(() => { drive.Send(Car(gear: 3)); return Level(SmartEffect.Gear) > .5f; }, "a real gear change");
        Assert.Equal(0, Level(SmartEffect.Blast));
        Until(() => { drive.Send(Car(gear: 3, accel: 120)); return Level(SmartEffect.Blast) > .5f; }, "a real crash");
    }

    [Fact]
    public void A_knock_that_still_waits_for_its_delay_is_dropped_by_the_menu()
    {
        var quiet = SmartProfile.Driving with { Engine = 0, Road = 0, Wind = 0, Rain = 0 };
        foreach (var menu in new[] { false, true })
        {
            using var drive = new Road(quiet, delay: 250);
            Until(() => { drive.Send(Packet(324, gear: 3)); return drive.Smart.Status().Driving; }, "driving");
            Until(() => { drive.Send(Packet(324, gear: 4)); return drive.Smart.Status().Levels![(int)SmartEffect.Gear] > .5f; }, "gear");
            if (menu) { drive.Send(Packet(324, gear: 4, race: 0)); Until(() => !drive.Smart.Status().Driving, "menu"); }
            var felt = drive.Felt(450);
            Assert.True(menu ? felt == 0 : felt > .2f, $"menu {menu}: {felt}");
        }
    }

    [Fact]
    public void Data_that_stops_without_a_word_still_runs_out_and_odd_packets_keep_nothing_alive()
    {
        using var drive = new Road(SmartProfile.Driving, dataMs: 300);
        Until(() => { drive.Send(Packet(324)); return drive.Smart.Status().Driving; }, "driving");
        byte[][] odd = [new byte[3], new byte[323], Packet(324, race: 7), Packet(324, rpm: float.NaN), Packet(311, rpm: -5)];
        var since = Environment.TickCount64;
        Until(() => { foreach (var p in odd) drive.Send(p); return !drive.Smart.Status().Driving; }, "ran out");
        Assert.True(Environment.TickCount64 - since >= 200, "ended before the data had run out");
        // The gap ended the drive: the next packet does not compare gears with the one before it.
        Until(() => { drive.Send(Packet(324, gear: 6, accel: 150)); return drive.Smart.Status().Driving; }, "driving again");
        Assert.Equal((0, 0), (drive.Smart.Status().Levels![(int)SmartEffect.Gear], drive.Smart.Status().Levels![(int)SmartEffect.Blast]));
    }

    [Fact]
    public async Task A_menu_is_never_undone_by_the_sound_that_arrives_beside_it()
    {
        PlayedGame? game = null;
        using var drive = new Road(SmartProfile.Driving, listen: (_, tap) => { var opened = new PlayedGame(tap); Volatile.Write(ref game, opened); return opened; });
        Until(() => { drive.Smart.Update(SmartState.Listening, 42, "MockGame", new PadState(), Environment.TickCount64); return Volatile.Read(ref game) != null; }, "sound");
        using var stop = new CancellationTokenSource();
        var sound = Task.Run(() => { while (!stop.IsCancellationRequested) { Volatile.Read(ref game)!.Send(new float[960]); Thread.Sleep(1); } });
        for (var round = 0; round < 60; round++)
        {
            Until(() => { drive.Send(Packet(324)); return drive.Smart.Status().Driving; }, "driving");
            drive.Send(Packet(324, race: 0));
            Until(() => !drive.Smart.Status().Driving, "menu");
        }
        drive.Felt(300);
        Assert.Equal(0, drive.Felt(200));
        stop.Cancel(); await sound;
    }

    [Fact]
    public void Drawing_a_bow_creaks_and_letting_go_snaps()
    {
        using var smart = new SmartHaptics(_ => { });
        smart.Configure(new(true, SmartProfile.Adventure, false, 0, 0));
        var pad = new PadState(); var now = 1000L;
        float Bow() => smart.Status().Levels![(int)SmartEffect.Bow];
        void Pull(double to) { pad.RightTrigger = to; smart.Update(SmartState.NoGame, 0, "", pad, now += 8); }
        Pull(0); Assert.Equal(0, Bow());
        for (var p = 0d; p <= 1; p += .05) Pull(p);
        Assert.InRange(Bow(), .1f, .35f);
        Pull(.6); Pull(.1);
        Assert.True(Bow() > .8f);
        // Lowering the bow slowly does not shoot.
        Thread.Sleep(600);
        for (var p = 0d; p <= 1; p += .05) Pull(p);
        Thread.Sleep(600);
        for (var p = 1d; p >= 0; p -= .02) Pull(p);
        Assert.True(Bow() < .4f);
    }

    [Fact]
    public void A_game_that_went_to_the_background_keeps_its_name_and_loses_its_listener()
    {
        PlayedGame? game = null; var opened = 0;
        using var smart = new SmartHaptics(_ => { }, (_, tap) => { opened++; var played = new PlayedGame(tap); Volatile.Write(ref game, played); return played; });
        smart.Configure(new(true, SmartProfile.Shooter, false, 0, 0));
        void See(SmartState state, uint pid, string exe) => smart.Update(state, pid, exe, new PadState(), Environment.TickCount64);
        Until(() => { See(SmartState.Listening, 42, "GameA"); return smart.Status().State == SmartState.Listening; }, "listening");
        // Alt+Tab: the process is still there, and nobody listens to it.
        See(SmartState.NoGame, 42, "GameA");
        Assert.Equal((SmartState.NoGame, "GameA"), (smart.Status().State, smart.Status().Game));
        Until(() => Volatile.Read(ref game)!.Closed, "capture released");
        for (var i = 0; i < 20; i++) { See(SmartState.NoGame, 42, "GameA"); Thread.Sleep(5); }
        Assert.Equal(1, opened);
        See(SmartState.NoGame, 0, "");
        Assert.Equal("", smart.Status().Game);
    }

    [Fact]
    public void The_tracker_follows_the_game_in_front_and_remembers_the_last_one_while_it_is_open()
    {
        using var tracker = new GameTracker(exe => exe.StartsWith("Game"));
        var open = new HashSet<string> { "GameA", "GameB" };
        bool Running(int pid, string exe) => open.Contains(exe);
        GameTracker.Tracked See(GameTracker.Tracked before, string? path, int pid = 7, bool full = false) => tracker.Next(before, pid, path, () => full, Running);
        var a = See(new(), @"D:\Games\GameA.exe");
        Assert.Equal(new("GameA", 7, true), a);
        // The Studio window, the desktop, a browser in full screen, Windows itself: none of them is a game.
        var studio = See(a, @"D:\Studio\DualSenseStudio.exe", Environment.ProcessId, true);
        for (var look = 0; look < 5; look++) studio = See(studio, @"D:\Studio\DualSenseStudio.exe", Environment.ProcessId, true);
        Assert.Equal(new("GameA", 7, false), studio);
        Assert.Equal(studio, See(a, null, 0));
        Assert.Equal(studio, See(a, @"C:\Apps\chrome.exe", 9, true));
        Assert.Equal(studio, See(a, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), 9, true));
        // Unknown and in a window: not a game. In full screen: one.
        Assert.Equal(studio, See(a, @"C:\Apps\Unknown.exe", 9));
        Assert.Equal(new("Unknown", 9, true), See(a, @"C:\Apps\Unknown.exe", 9, true));
        var b = See(studio, @"D:\Games\GameB.exe", 8);
        Assert.Equal(new("GameB", 8, true), b);
        // B is closed while Studio is in front: which game is meant is no longer clear, so none is named.
        open.Remove("GameB");
        Assert.Equal(new(), See(b, null, 0));
        open.Remove("GameA");
        Assert.Equal(new(), See(studio, null, 0));
    }

    [Fact]
    public void Leaving_a_game_out_is_kept_and_an_older_library_still_opens()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dss-games-" + Guid.NewGuid().ToString("N")); var path = Path.Combine(folder, "games.json");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, "[{\"Exe\":\"Old\",\"Mode\":2,\"Profile\":1,\"Learned\":1}]");
            using (var library = new GameLibrary(path))
            {
                Assert.True(library.Get("Old") is { NoSmart: false, Mode: 2, Profile: 1, Learned: 1 });
                library.Update("old", g => g with { NoSmart = true });
                library.Update("Other", g => g with { Mode = 1 });
                // What is learned later does not undo it.
                library.Update("Old", g => g with { Learned = 2, LastPlayed = DateTime.Now });
            }
            using (var again = new GameLibrary(path))
            {
                Assert.True(again.Get("Old") is { NoSmart: true, Mode: 2, Profile: 1, Learned: 2 } && again.Get("Other") is { NoSmart: false });
                again.Update("Old", g => g with { NoSmart = false });
            }
            using var last = new GameLibrary(path);
            Assert.True(last.Get("Old") is { NoSmart: false, Mode: 2 });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void TheStateNamesTheFirstThingInTheWay()
    {
        var on = new AppSettings(SmartHaptics: true, HdHaptics: true);
        var game = new GameTracker.Tracked("MockGame", 42, true);
        SmartState Of(AppSettings s, bool paused = false, bool connected = true, bool ready = true, bool excluded = false, GameTracker.Tracked? tracked = null) =>
            ControllerEngine.SmartStateFor(s, paused, connected, ready, tracked ?? game, excluded);
        Assert.Equal(SmartState.Listening, Of(on));
        Assert.Equal(SmartState.Off, Of(on with { SmartHaptics = false }, paused: true));
        Assert.Equal(SmartState.Paused, Of(on, paused: true, connected: false));
        Assert.Equal(SmartState.Paused, Of(on with { MuteGameRumble = true }));
        Assert.Equal(SmartState.Native, Of(on with { NativeHapticsPassthrough = true }));
        Assert.Equal(SmartState.NoPad, Of(on, connected: false, ready: false));
        Assert.Equal(SmartState.Excluded, Of(on, excluded: true));
        Assert.Equal(SmartState.NoHd, Of(on, ready: false));
        Assert.Equal(SmartState.NoHd, Of(on with { HdHaptics = false }));
        Assert.Equal(SmartState.NoGame, Of(on, tracked: game with { Foreground = false }));
        Assert.Equal(SmartState.NoGame, Of(on, tracked: new()));
    }
}
