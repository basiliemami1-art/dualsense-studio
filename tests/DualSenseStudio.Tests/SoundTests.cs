using System.Diagnostics;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;
using Xunit;

/// <summary>
/// How often smart haptics is right, on the evaluation half of <see cref="SoundCorpus"/>, beside what version 2.3.0 did
/// with exactly the same sounds. Its numbers were taken by running this file's measurements in a copy of that version.
/// </summary>
public sealed class SoundTests
{
    private static (SoundCorpus.Clip Clip, List<SoundCorpus.Said> Said)[] Heard(string group) =>
        [.. SoundCorpus.Evaluation.Where(c => c.Group == group).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(c => (c, SoundCorpus.Play(c)))];

    /// <summary>What the sound alone is enough for. Beats and gears have proved themselves by their rhythm and their glide.</summary>
    internal static bool Counts(SoundHit hit) => hit.Kind is SoundHitKind.Beat or SoundHitKind.Gear || hit.Sure >= SoundHit.Enough;

    private static void Note(string text) { if (Environment.GetEnvironmentVariable("SOUND_OUT") is { Length: > 0 } file) lock (typeof(SoundTests)) File.AppendAllText(file, text + "\n"); }

    // 2.3.0: hits it did not mark as music, and cues it found.
    [Theory]
    [InlineData("silence", 0, 0)]
    [InlineData("noise", 0, 0)]
    [InlineData("rain", 0, 0)]
    [InlineData("engine", 0, 26)]
    [InlineData("speech", 59, 0)]
    [InlineData("steady beat", 18, 0)]
    [InlineData("music", 662, 0)]
    [InlineData("single shots", 0, 68)]
    [InlineData("shots, speech and noise", 18, 108)]
    [InlineData("shots in music", 293, 261)]
    [InlineData("automatic", 0, 388)]
    [InlineData("automatic in music", 47, 315)]
    [InlineData("explosions", 3, 17)]
    [InlineData("explosions in music", 283, 76)]
    public void Fewer_mistakes_than_2_3_0_and_no_fewer_shots(string group, int mistakes, int found)
    {
        var score = SoundCorpus.Judge(Heard(group), Counts).Single();
        Note(SoundCorpus.Table([score]));
        // Music, alone and under everything else: at most half as many.
        Assert.InRange(score.False, 0, group.Contains("music") || group == "steady beat" ? mistakes / 2 : mistakes);
        // Not bought with shots: one in a hundred may differ.
        Assert.True(score.Found >= found - Math.Ceiling(found * .01), $"{score.Found} of {score.Cues}, 2.3.0 found {found}");
        // Fast enough to belong to the shot; only an explosion that is looked at twice may take longer.
        if (score.Cues > 0 && group != "engine") Assert.InRange(score.P95, 0, group == "explosions in music" ? 90 : 25);
    }

    [Fact]
    public void The_two_halves_of_the_set_are_different_and_each_is_always_the_same()
    {
        // Listening to one half could otherwise set the rules for the other.
        var (tuning, evaluation) = (SoundCorpus.Tuning, SoundCorpus.Evaluation);
        Assert.Empty(tuning.Select(c => c.Stereo.Take(48000).Sum()).Intersect(evaluation.Where(c => c.Group != "silence").Select(c => c.Stereo.Take(48000).Sum())));
        Assert.Contains(evaluation, c => c.Name.StartsWith("Metal")); Assert.DoesNotContain(tuning, c => c.Name.StartsWith("Metal"));
        var again = SoundCorpus.Again(7);
        for (var i = 0; i < again.Length; i += 7) { Assert.Equal(evaluation[i].Cues, again[i]!.Cues); Assert.True(evaluation[i].Stereo.AsSpan().SequenceEqual(again[i]!.Stereo)); }
    }

    // ---- With the player's finger ----------------------------------------------------------------------------

    private static long Ticks(double seconds) => (long)(seconds * Stopwatch.Frequency);

    /// <summary>
    /// Plays a clip to the detector while a finger pulls the trigger, and returns when the player's own shots were
    /// felt. A pull lasts from Item1 to Item2.
    /// </summary>
    private static List<double> Felt(SoundCorpus.Clip clip, IReadOnlyList<(double From, double To)> pulls, RecoilClock? known = null)
    {
        var clock = known ?? new RecoilClock(); var gun = new WeaponSense(); var felt = new List<double>(); var pull = 0; double now = 0;
        var sense = new SoundSense(hit =>
        {
            if (hit.Kind != SoundHitKind.Shot) return;
            var round = clock.Heard(hit.At, new(hit.Balance, hit.Strength, hit.Sure), gun.Pace, out var skipped);
            if (round == Round.Other) return;
            if (skipped != 0) gun.Shot(hit.Weight, skipped, true);
            gun.Shot(hit.Weight, hit.At, clock.Rounds > 1);
            if (round == Round.Now) felt.Add(hit.At / (double)Stopwatch.Frequency);
        });
        const int Step = SoundSense.HopFrames * 2;
        for (var at = 0; at + Step <= clip.Stereo.Length; at += Step)
        {
            now = (at + Step) / 2d / SoundCorpus.Rate;
            while (pull < pulls.Count && now > pulls[pull].To) pull++;
            var down = pull < pulls.Count && now >= pulls[pull].From;
            clock.Hold(down, Ticks(now));
            sense.Sensitivity = down ? .7f : 0;
            sense.Write(clip.Stereo.AsSpan(at, Step), Ticks(now));
            if (clock.Due(Ticks(now), gun.Period, out var due, out _)) felt.Add(due / (double)Stopwatch.Frequency);
        }
        return felt;
    }

    private static SoundCorpus.Clip Made(string name, double seconds, int seed, Action<SoundCorpus.Mix, List<SoundCorpus.Cue>> fill)
    {
        var mix = new SoundCorpus.Mix(seconds, seed); var cues = new List<SoundCorpus.Cue>(); mix.Hiss(.0006); fill(mix, cues);
        return new(name, name, mix.Done(), [.. cues.OrderBy(c => c.At)]);
    }

    [Fact]
    public void A_trigger_pulled_to_music_fires_nothing_most_of_the_time()
    {
        // A menu, a cut scene, an empty magazine: the trigger is tapped twice a second, and only a band plays.
        int knocks = 0, taps = 0;
        Parallel.ForEach(SoundCorpus.Evaluation.Where(c => c.Group is "music" or "steady beat"), new ParallelOptions { MaxDegreeOfParallelism = 4 }, clip =>
        {
            var random = new Random(clip.Name.Length + clip.Stereo.Length); var pulls = new List<(double, double)>();
            for (var t = 2.0; t < clip.Seconds - 1; t += .3 + .4 * random.NextDouble()) pulls.Add((t, t + .12));
            Interlocked.Add(ref knocks, Felt(clip, pulls).Count); Interlocked.Add(ref taps, pulls.Count);
        });
        Note($"trigger tapped to music: {knocks} knocks for {taps} taps");
        Assert.True(knocks <= KnocksToMusicIn230 / 2, $"{knocks} knocks for {taps} taps, 2.3.0: {KnocksToMusicIn230}");
    }
    private const int KnocksToMusicIn230 = 534;

    [Theory]
    [InlineData("tapped")]
    [InlineData("automatic")]
    public void Own_shots_in_music_are_felt_once_each_even_on_the_beat(string how)
    {
        int shots = 0, missed = 0, doubled = 0, extra = 0;
        for (var n = 0; n < 6; n++)
        {
            var pulls = new List<(double From, double To)>(); var random = new Random(77 + n);
            var clip = Made("own", 40, 9000 + n * 31, (m, cues) =>
            {
                var bpm = m.Between(70, 180); m.Music((SoundCorpus.Style)n, bpm, .16);
                // Every other shot falls exactly on an eighth of the music.
                var eighth = 30 / bpm;
                for (double t = 2.5, i = 0; t < 38; t += .5 + random.NextDouble(), i++)
                {
                    var at = i % 2 == 0 ? 1 + Math.Round((t - 1) / eighth) * eighth : t; var rounds = how == "tapped" ? 1 : 3 + random.Next(8);
                    if (pulls.Count > 0 && at - .06 < pulls[^1].To + .1) continue;
                    m.Round(cues, at, rounds, .092, .5, .35);
                    pulls.Add((at - .03, how == "tapped" ? at + .1 : at + (rounds - 1) * .092 + .03));
                }
            });
            var felt = Felt(clip, pulls);
            foreach (var cue in clip.Cues)
            {
                var near = felt.Where(f => f - cue.At is > -.03 and < .045).ToList();
                shots++; if (near.Count == 0) missed++; if (near.Count > 1) doubled++;
                felt.RemoveAll(near.Contains);
            }
            extra += felt.Count;
        }
        Note($"own shots in music, {how}: {shots} shots, {missed} missed, {doubled} felt twice, {extra} knocks without a shot");
        Assert.Equal(0, doubled);
        Assert.InRange(missed, 0, shots / 20);
        Assert.InRange(extra, 0, shots / 20);
    }

    [Fact]
    public void The_moment_of_a_sound_decides_how_much_it_has_to_prove()
    {
        const float Drum = .1f; // less than enough, more than a quarter of it
        long Ms(double ms) => 100L * Stopwatch.Frequency + Ticks(ms / 1000);
        RecoilClock Taught()
        {
            var clock = new RecoilClock();
            for (var n = 0; n < 6; n++) { clock.Hold(true, Ms(n * 1000)); Assert.Equal(Round.Now, clock.Heard(Ms(n * 1000 + 40), Tone.Own, 0, out _)); clock.Hold(false, Ms(n * 1000 + 100)); }
            return clock;
        }
        // At the gun's usual moment the same faint sound is a shot; at any other, and before the gun is known, it is not.
        var known = Taught(); known.Hold(true, Ms(7000));
        Assert.Equal(Round.Other, known.Heard(Ms(7120), Tone.Own with { Sure = Drum }, 0, out _));
        known.Hold(false, Ms(7200)); known.Hold(true, Ms(8000));
        Assert.Equal(Round.Now, known.Heard(Ms(8045), Tone.Own with { Sure = Drum }, 0, out _));
        var fresh = new RecoilClock(); fresh.Hold(true, Ms(0));
        Assert.Equal(Round.Other, fresh.Heard(Ms(40), Tone.Own with { Sure = Drum }, 0, out _));
        // What the game vibrates with needs no proof at all, and a drum never takes the place of the shot that follows.
        var shaken = new RecoilClock(); shaken.Hold(true, Ms(0)); shaken.Vibration(.8f, Ms(30), 0);
        Assert.Equal(Round.Known, shaken.Heard(Ms(45), Tone.Own with { Sure = 0 }, 0, out _));
        var late = Taught(); late.Hold(true, Ms(9000));
        Assert.Equal(Round.Other, late.Heard(Ms(9005), Tone.Own with { Sure = 0 }, 0, out _));
        Assert.Equal(Round.Now, late.Heard(Ms(9040), Tone.Own, 0, out _));
        // The player's own limit for a game.
        var strict = new RecoilClock(); strict.Hold(true, Ms(0));
        Assert.Equal(Round.Other, strict.Heard(Ms(40), Tone.Own with { Sure = .4f }, 0, out _, .45f));
        Assert.Equal(Round.Now, strict.Heard(Ms(60), Tone.Own with { Sure = .5f }, 0, out _, .45f));
    }

    // ---- What is kept -----------------------------------------------------------------------------------------

    [Fact]
    public void What_was_learned_about_a_game_saves_the_first_shots_the_next_time()
    {
        long Ms(double ms) => 100L * Stopwatch.Frequency + Ticks(ms / 1000);
        var clock = new RecoilClock(); Assert.Null(clock.Learned());
        bool Pull(double at)
        {
            clock.Hold(true, Ms(at)); var felt = clock.Vibration(.7f, Ms(at + 30), 0);
            clock.Heard(Ms(at + 45), Tone.Own, 0, out _); clock.Hold(false, Ms(at + 120)); clock.Vibration(0, Ms(at + 130), 0);
            return felt;
        }
        for (var n = 0; n < 8; n++) Assert.Equal(n >= 2, Pull(n * 900)); // the first two are the game's own
        var learned = clock.Learned()!;
        Assert.True(learned is { Lag: 45, Trust: 4, Level: 70, Care: 0 }, learned.ToString());
        clock.Reset(); Assert.Null(clock.Learned());
        clock.Restore(learned);
        Assert.True(Pull(20000)); // from the very first shot on
        // A game that has changed its mind since is learned anew: no vibration, so the sound gives the moment.
        clock.Reset(); clock.Restore(learned);
        clock.Hold(true, Ms(30000)); Assert.Equal(Round.Now, clock.Heard(Ms(30045), Tone.Own, 0, out _));
        Assert.Equal(new SmartCalibration(400, 4, 100, 50), new SmartCalibration(9000, 99, 700, 80).Safe());
        Assert.Equal(new SmartCalibration(0, 0, 0, -50), new SmartCalibration(-1, -5, -3, -80).Safe());
    }

    [Fact]
    public void A_games_calibration_survives_a_restart_and_older_libraries_still_load()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dss-fit-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(file, """[{"Exe":"old.exe","Mode":2,"Profile":1,"Learned":2,"LastPlayed":"2026-01-02T03:04:05","Evidence":"x","CoverPath":"","NoSmart":true}]""");
            using (var library = new GameLibrary(file))
            {
                Assert.True(library.Get("old.exe") is { Mode: 2, Profile: 1, NoSmart: true, Fit: null });
                library.Update("old.exe", g => g with { Fit = new(42, 3, 60, -10) });
            }
            using var again = new GameLibrary(file);
            Assert.True(again.Get("old.exe") is { Mode: 2, Profile: 1, NoSmart: true } game && game.Fit == new SmartCalibration(42, 3, 60, -10));
        }
        finally { foreach (var f in Directory.GetFiles(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file) + "*")) File.Delete(f); }
    }

    [Fact]
    public void Profiles_shared_before_the_two_new_values_still_open()
    {
        // As 2.3.0 wrote it.
        const string Old = """
            { "Format": "DualSenseStudio/smart/1", "Profile": { "Name": "Mine", "Strength": 90, "Sensitivity": 40, "Shots": 120, "Blasts": 100, "Heartbeat": 0, "Rain": 0, "Road": 0,
              "Engine": 0, "Gear": 0, "OtherShots": 10, "FireButton": 0, "Trigger": 1, "TriggerForce": 6, "Click": true, "Wind": 0, "Texture": 100, "Tremble": false } }
            """;
        SmartProfile Read(string text) => SmartProfileFile.Decode(System.Text.Encoding.UTF8.GetBytes(text));
        var profile = Read(Old);
        Assert.True(profile is { Name: "Mine", Shots: 120, Pitch: 100, Length: 100 });
        // Nor does 2.3.0 stumble over a file that does not use them; one that does comes back whole.
        string Written(SmartProfile p) => System.Text.Encoding.UTF8.GetString(SmartProfileFile.Encode(p));
        Assert.DoesNotContain("Pitch", Written(profile)); Assert.DoesNotContain("Length", Written(profile));
        var own = profile with { Pitch = 90, Length = 140 };
        Assert.Equal(own, Read(Written(own)));
        Assert.True((profile with { Pitch = 10, Length = 900 }).Safe() is { Pitch: 80, Length: 150 });
        foreach (var broken in new[] { Old.Replace("\"Shots\": 120, ", ""), Old.Replace("\"Tremble\": false", "\"Tremble\": false, \"Pitch\": 300"), Old.Replace("\"Tremble\": false", "\"Tremble\": false, \"Speed\": 1"), Old[..200] })
        { Assert.NotEqual(Old, broken); Assert.ThrowsAny<Exception>(() => Read(broken)); }
    }

    [Fact]
    public void Pitch_and_length_change_a_shot_and_nothing_else()
    {
        (double Hz, double Ms) One(SmartEffect effect, SmartProfile profile, float room = 1)
        {
            var voice = new SmartVoice(); voice.Configure(profile); float[] left = new float[4800], right = new float[4800]; var all = new List<float>();
            var now = 100L * Stopwatch.Frequency;
            voice.Push(new(effect, 1, .3f, .5f, now, true, room));
            for (var n = 1; n <= 6; n++) { Array.Clear(left); Array.Clear(right); voice.Render(left, right, now + n * Ticks(.1), Stopwatch.Frequency / 48000d); all.AddRange(left); }
            var crossings = 0; var first = -1; var last = 0; var peak = all.Max(Math.Abs);
            for (var i = 1; i < all.Count; i++) if (all[i - 1] < 0 && all[i] >= 0 && Math.Abs(peak) > 0) { if (first < 0) first = i; else if (crossings < 3) { crossings++; last = i; } }
            var end = all.FindLastIndex(v => Math.Abs(v) > peak * .1f);
            return (48000d * crossings / Math.Max(1, last - first), end / 48d);
        }
        var plain = One(SmartEffect.Shot, new());
        Assert.InRange(One(SmartEffect.Shot, new(Pitch: 80)).Hz / plain.Hz, .76, .84);
        Assert.InRange(One(SmartEffect.Shot, new(Pitch: 125)).Hz / plain.Hz, 1.2, 1.3);
        Assert.True(One(SmartEffect.Shot, new(Length: 150)).Ms > plain.Ms * 1.25 && One(SmartEffect.Shot, new(Length: 60)).Ms < plain.Ms * .8);
        // The next round is 90 ms away: however long the push may be, it has ended by then.
        Assert.InRange(One(SmartEffect.Shot, new(Length: 150), .09f).Ms, 1, 60);
        Assert.Equal(One(SmartEffect.Blast, new()), One(SmartEffect.Blast, new(Pitch: 80, Length: 150)));
    }

    [Fact]
    public void What_was_heard_and_what_was_played_are_counted_apart()
    {
        using var smart = new SmartHaptics(_ => { });
        smart.Configure(new(true, SmartProfile.Shooter, false, 0, 0));
        void Hear(SoundHitKind kind, float sure, long at = 0) => smart.OnHit(new(kind, .9f, .5f, .5f, at == 0 ? Stopwatch.GetTimestamp() - Ticks(.012) : at, false, sure));
        SmartMeter Meter() => smart.Status().Meter!;
        void Play() { float[] left = new float[1024], right = new float[1024]; Thread.Sleep(25); smart.Voice.Render(left, right, Stopwatch.GetTimestamp(), Stopwatch.Frequency / 48000d); }
        Assert.True(Meter() is { Heard: 0, Knocks: 0, SoundAge: -1, Found: (0, 0), Sent: (0, 0) });
        // Two drums, someone else's shot (they are at zero in this profile) and a blast: four sounds, one knock.
        Hear(SoundHitKind.Shot, .1f); Hear(SoundHitKind.Blast, .1f); Hear(SoundHitKind.Shot, .9f); Hear(SoundHitKind.Blast, .9f); Play();
        Assert.True(Meter() is { Heard: 4, Unsure: 2, Others: 1, Own: 0, Knocks: 1 }, Meter().ToString());
        // An own shot, and the second look at the very same sound: one knock.
        var clock = smart.Clock; var pulled = Stopwatch.GetTimestamp(); clock.Hold(true, pulled - Ticks(.05));
        var bang = pulled - Ticks(.01); Hear(SoundHitKind.Shot, .9f, bang); Hear(SoundHitKind.Blast, .5f, bang); Play();
        Assert.True(Meter() is { Heard: 6, Own: 1, Knocks: 2 }, Meter().ToString());
        Assert.InRange(Meter().Found.Usual, 5, 80); Assert.InRange(Meter().Sent.Slow, 5, 300);
        // Stricter for one game: what was enough before is not any more.
        smart.Care = 50; Hear(SoundHitKind.Blast, .4f); smart.Care = 0; Hear(SoundHitKind.Blast, .4f); Play();
        Assert.True(Meter() is { Heard: 8, Unsure: 3, Knocks: 3 }, Meter().ToString());
    }
}
