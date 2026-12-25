using System.Diagnostics;
using DualSenseStudio.App.Services;

/// <summary>
/// A fixed set of made-up sounds whose events are known to the sample, for measuring how often smart haptics is right.
/// Everything follows from the seeds below, so that two versions of the detector hear exactly the same.
/// The rules were set by listening to <see cref="Tuning"/> only. <see cref="Evaluation"/> has other seeds, wider
/// tempos and two styles of music that <see cref="Tuning"/> does not have. None of it is a recording of a game.
/// </summary>
internal static class SoundCorpus
{
    public const int Rate = SoundSense.Rate;

    /// <summary>One thing that happens in a clip, at this second and from this side.</summary>
    public readonly record struct Cue(double At, SoundHitKind Kind, double Side = .5);
    public sealed record Clip(string Group, string Name, float[] Stereo, Cue[] Cues) { public double Seconds => Stereo.Length / 2d / Rate; }

    public enum Style { Rock, FourOnTheFloor, HipHop, Breakbeat, DrumAndBass, Trailer, /* only for evaluation: */ Metal, Latin }

    public static Clip[] Tuning => _tuning.Value;
    public static Clip[] Evaluation => _evaluation.Value;
    private static readonly Lazy<Clip[]> _tuning = new(() => Build(1000, 6, 78, 168)), _evaluation = new(() => Build(5000, 8, 66, 182));
    /// <summary>A set nobody has listened to yet, for a last measurement when the rules are settled.</summary>
    public static Clip[] Unheard(int seed) => Build(seed, 8, 70, 176);
    /// <summary>Every n-th clip of the evaluation half, made anew; the others are null.</summary>
    public static Clip?[] Again(int every) => Build(5000, 8, 66, 182, every);

    private static Clip[] Build(int seed, int styles, double slow, double fast, int every = 1)
    {
        var make = new List<Func<Clip>>();
        void Add(string group, string name, double seconds, Action<Mix, List<Cue>> fill)
        {
            var own = seed + make.Count * 17;
            make.Add(() => { var mix = new Mix(seconds, own); var cues = new List<Cue>(); mix.Hiss(.0006); fill(mix, cues); return new(group, name, mix.Done(), [.. cues.OrderBy(c => c.At)]); });
        }
        Add("silence", "silence", 20, (_, _) => { });
        Add("noise", "steady", 25, (m, _) => m.Hiss(.05));
        Add("noise", "gusts", 25, (m, _) => m.Gusts(.25));
        Add("rain", "rain", 25, (m, _) => m.Rain(.05));
        Add("engine", "engine", 40, (m, c) => m.Engine(c, .16));
        for (var i = 0; i < 3; i++) { var at = i; Add("speech", $"voice {i + 1}", 40, (m, _) => m.Speech(.16, 95 + 55 * at)); }
        for (var i = 0; i < 3; i++) { var bpm = slow + (fast - slow) * (i + .5) / 3; Add("steady beat", $"{bpm:0} bpm", 30, (m, _) => m.Beat(bpm, .5)); }
        for (var i = 0; i < styles * 2; i++) { var style = (Style)(i % styles); var loud = i < styles ? .42 : .24; Add("music", $"{style} {(i < styles ? "loud" : "quiet")}", 45, (m, _) => m.Music(style, m.Between(slow, fast), loud)); }
        for (var i = 0; i < 2; i++) Add("single shots", $"alone {i + 1}", 40, (m, c) => m.Singles(c, 1.1, .45));
        for (var i = 0; i < 3; i++) Add("shots, speech and noise", $"{i + 1}", 40, (m, c) => { m.Speech(.1, m.Between(95, 210)); m.Hiss(.006); m.Singles(c, 1.1, .5); });
        for (var i = 0; i < styles; i++) { var style = (Style)i; Add("shots in music", $"{style}", 45, (m, c) => { m.Music(style, m.Between(slow, fast), .16); m.Singles(c, 1.2, .55); }); }
        for (var i = 0; i < 3; i++) { var rate = 500 + 200 * i; Add("automatic", $"{rate} a minute", 30, (m, c) => m.Bursts(c, rate, .5)); }
        for (var i = 0; i < 3; i++) { var rate = 500 + 200 * i; var style = (Style)(i * 2 % styles); Add("automatic in music", $"{rate} a minute", 30, (m, c) => { m.Music(style, m.Between(slow, fast), .16); m.Bursts(c, rate, .55); }); }
        for (var i = 0; i < 2; i++) Add("explosions", $"alone {i + 1}", 45, (m, c) => m.Blasts(c, .6));
        for (var i = 0; i < styles; i++) { var style = (Style)i; Add("explosions in music", $"{style}", 45, (m, c) => { m.Music(style, m.Between(slow, fast), .14); m.Blasts(c, .7); }); }
        var clips = new Clip[make.Count];
        Parallel.For(0, clips.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => { if (i % every == 0) clips[i] = make[i](); });
        return clips;
    }

    /// <summary>What the detector said, and when: Told is the moment of the call, in seconds of the clip.</summary>
    public readonly record struct Said(SoundHit Hit, double At, double Told);

    public static List<Said> Play(Clip clip, float sensitivity = 0)
    {
        var said = new List<Said>(); double told = 0;
        var sense = new SoundSense(h => said.Add(new(h, h.At / (double)Stopwatch.Frequency, told))) { Sensitivity = sensitivity };
        const int Step = SoundSense.HopFrames * 2;
        for (var at = 0; at + Step <= clip.Stereo.Length; at += Step)
        {
            told = (at + Step) / 2d / Rate;
            sense.Write(clip.Stereo.AsSpan(at, Step), (long)(told * Stopwatch.Frequency));
        }
        return said;
    }

    public sealed record Score(string Group, int Cues, int Found, int False, double Minutes, double Median, double P95);

    /// <summary>
    /// A cue is found by the first hit from 12 ms before it to 40 ms (a blast: 60 ms, a gear: 400 ms) after it; a hit belongs to one cue
    /// only. What is left over is false. <paramref name="counts"/> says which hits are acted on.
    /// </summary>
    public static List<Score> Judge(IEnumerable<(Clip Clip, List<Said> Said)> heard, Func<SoundHit, bool> counts)
    {
        var scores = new List<Score>();
        foreach (var group in heard.GroupBy(h => h.Clip.Group))
        {
            int cues = 0, found = 0, wrong = 0; double seconds = 0; var late = new List<double>();
            foreach (var (clip, all) in group)
            {
                var hits = all.Where(s => counts(s.Hit)).ToList();
                seconds += clip.Seconds; cues += clip.Cues.Length;
                foreach (var cue in clip.Cues)
                {
                    var i = hits.FindIndex(h => h.At - cue.At > -.012 && h.At - cue.At < cue.Kind switch { SoundHitKind.Shot => .04, SoundHitKind.Blast => .06, _ => .4 }
                        && (h.Hit.Kind == cue.Kind || cue.Kind == SoundHitKind.Blast && h.Hit is { Kind: SoundHitKind.Shot, Weight: > .45f }));
                    if (i < 0) continue;
                    found++; late.Add((hits[i].Told - cue.At) * 1000); hits.RemoveAt(i);
                }
                wrong += hits.Count;
            }
            late.Sort();
            double Part(double p) => late.Count == 0 ? 0 : late[Math.Min(late.Count - 1, (int)(p * late.Count))];
            scores.Add(new(group.Key, cues, found, wrong, seconds / 60, Part(.5), Part(.95)));
        }
        return scores;
    }

    public static string Table(IEnumerable<Score> scores) => string.Join('\n', scores.Select(s =>
        $"{s.Group,-24} {(s.Cues == 0 ? "-" : $"{s.Found}/{s.Cues} = {100d * s.Found / s.Cues:0.0}%"),-20} false {s.False,3} = {s.False / s.Minutes,5:0.0} a minute   delay {s.Median,5:0.0} ms, p95 {s.P95,5:0.0} ms"));

    /// <summary>The instruments. Noise and chance come from one generator per clip.</summary>
    internal sealed class Mix(double seconds, int seed)
    {
        private readonly float[] _left = new float[(int)(seconds * Rate)], _right = new float[(int)(seconds * Rate)];
        private readonly Random _random = new(seed);
        private double Seconds => _left.Length / (double)Rate;
        private double Noise() => _random.NextDouble() * 2 - 1;
        public double Between(double low, double high) => low + (high - low) * _random.NextDouble();
        private bool Chance(double p) => _random.NextDouble() < p;
        private double Gauss() => Math.Sqrt(-2 * Math.Log(1 - _random.NextDouble())) * Math.Cos(2 * Math.PI * _random.NextDouble());

        private void Add(double at, double length, double side, Func<double, double> sound)
        {
            var from = (int)(at * Rate); var count = (int)(length * Rate);
            float left = (float)Math.Min(1, 2 * (1 - side)), right = (float)Math.Min(1, 2 * side);
            for (var i = 0; i < count && from + i < _left.Length; i++)
            {
                var v = (float)sound(i / (double)Rate);
                if (from + i < 0) continue;
                _left[from + i] += v * left; _right[from + i] += v * right;
            }
        }

        public float[] Done()
        {
            var stereo = new float[_left.Length * 2];
            // As a game's mixer does: no hard edges at full scale.
            for (var i = 0; i < _left.Length; i++) { stereo[i * 2] = MathF.Tanh(_left[i]); stereo[i * 2 + 1] = MathF.Tanh(_right[i]); }
            return stereo;
        }

        // ---- Weapons -----------------------------------------------------------------------------------------

        /// <param name="body">0 a small pistol, 1 a shotgun.</param>
        private void Shot(double at, double level, double body, double side)
        {
            double low = 0, air = 0, tail = 0; double crack = Between(.0011, .0024), ring = .014 + .02 * body, thud = .035 + .06 * body;
            var from = _random.Next(); var noise = new Random(from); double N() => noise.NextDouble() * 2 - 1;
            Add(at, .45, side, t =>
            {
                air += (N() - air) * (.38 - .16 * body); low += (N() - low) * .04; tail += (N() - tail) * .12;
                return level * ((1 - t / crack) * Math.Exp(-t / crack) * .8 + air * Math.Exp(-t / ring) * (1.25 - .35 * body)
                    + low * (3 + 4.5 * body) * Math.Exp(-t / thud) + tail * .22 * Math.Exp(-t / .13));
            });
        }

        public void Singles(List<Cue> cues, double gap, double level)
        {
            var body = Between(0, 1);
            for (var t = Between(1.6, 2.4); t < Seconds - .6; t += gap * (.35 + Between(0, 1.3)))
            {
                if (Chance(.12)) body = Between(0, 1);
                // Every third shot is someone else's: from the side and further away.
                var own = !Chance(.33); var side = own ? Between(.45, .55) : Between(.1, .9);
                Shot(t, level * (own ? Between(.8, 1.1) : Between(.45, .9)), body, side);
                cues.Add(new(t, SoundHitKind.Shot, side));
            }
        }

        public void Bursts(List<Cue> cues, double perMinute, double level)
        {
            for (var t = Between(1.6, 2.2); t < Seconds - 1.5; t += Between(.7, 1.6))
            {
                var body = Between(.2, .6);
                for (var n = 4 + _random.Next(12); n > 0 && t < Seconds - .6; n--, t += 60 / perMinute * (1 + .01 * Gauss())) { Shot(t, level * Between(.88, 1.08), body, .5); cues.Add(new(t, SoundHitKind.Shot)); }
            }
        }

        /// <summary>One pull of the player's own gun: a round, or several at an even rate.</summary>
        public void Round(List<Cue> cues, double at, int rounds, double gap, double level, double body)
        {
            for (var n = 0; n < rounds; n++) { Shot(at + n * gap, level * Between(.9, 1.08), body, .5); cues.Add(new(at + n * gap, SoundHitKind.Shot)); }
        }

        public void Blasts(List<Cue> cues, double level)
        {
            for (var t = Between(2.2, 3); t < Seconds - 2; t += Between(2.6, 5.5))
            {
                // Every other one is further away: slower to rise, and without a crack.
                var far = cues.Count % 2 == 1; double a = 0, b = 0, c = 0, crack = far ? 0 : .5, rise = far ? Between(.012, .025) : Between(.004, .012), fall = Between(.25, .55), mid = Between(1.2, 2.2), loud = level * Between(.75, 1.1);
                Add(t, 2.2, Between(.3, .7), x => { a += (Noise() - a) * .012; b += (Noise() - b) * .06; c += (Noise() - c) * .3; return loud * (1 - Math.Exp(-x / rise)) * (Math.Exp(-x / fall) * (a * 11 + b * mid) + c * crack * Math.Exp(-x / .05)); });
                cues.Add(new(t, SoundHitKind.Blast));
            }
        }

        // ---- What goes on by itself ---------------------------------------------------------------------------

        public void Hiss(double level) { Add(0, Seconds, .5, _ => Noise() * level); }
        public void Gusts(double level)
        {
            double a = 0, b = 0, slow = Between(4, 7), fast = Between(2, 3.5);
            Add(0, Seconds, .5, t => { a += (Noise() - a) * .12; b += (a - b) * .12; return level * 3 * b * Math.Pow(10, 7 * Math.Sin(2 * Math.PI * t / slow) * Math.Sin(2 * Math.PI * t / fast) / 20); });
        }
        public void Rain(double level)
        {
            Hiss(level);
            for (var t = 0d; t < Seconds; t += -Math.Log(1 - _random.NextDouble()) / 25) { var loud = level * Between(.4, 2); var f = Between(900, 4000); Add(t, .02, Between(0, 1), x => loud * Math.Sin(2 * Math.PI * f * x) * Math.Exp(-x / .004)); }
        }
        public void Engine(List<Cue> cues, double level)
        {
            double hz = 60, phase = 0, shift = 0, from = 0;
            Add(0, Seconds, .5, t =>
            {
                if (shift > 0) { shift -= 1d / Rate; hz = from * (.68 + .32 * shift / .1); }
                else if ((hz += 42d / Rate) >= 165) { from = hz; shift = .1; cues.Add(new(t, SoundHitKind.Gear)); }
                phase += 2 * Math.PI * hz / Rate;
                return level * (Math.Sin(phase) + .5 * Math.Sin(2 * phase + 1) + .35 * Math.Sin(phase / 2 + 2) + .2 * Math.Sin(3 * phase) + .1 * Noise());
            });
        }

        /// <summary>Syllables of a buzzing voice through three formants, hissed and popped consonants, and pauses for breath.</summary>
        public void Speech(double level, double pitch)
        {
            double t = .4;
            while (t < Seconds - .5)
            {
                for (var word = 3 + _random.Next(8); word > 0 && t < Seconds - .5; word--)
                {
                    var kind = _random.Next(4);
                    if (kind == 0) { double y = 0, length = Between(.05, .12), loud = level * Between(.25, .6); Add(t, length, .5, x => { var n = Noise(); var h = n - y; y = n; return loud * h * Math.Sin(Math.PI * x / length); }); t += length * .8; }
                    else if (kind == 1)
                    {
                        t += Between(.03, .07); // the lips are closed
                        double low = 0, loud = level * Between(.6, 1.4), fall = Between(.006, .014); Add(t, .05, .5, x => { low += (Noise() - low) * .35; return loud * low * 1.6 * Math.Exp(-x / fall); }); t += .015;
                    }
                    double f0 = pitch * Between(.85, 1.25), f1 = Between(280, 800), f2 = Between(900, 2300), f3 = Between(2400, 3100), end = Between(.08, .26), gain = level * Between(.6, 1.1), phase = 0, last = 0;
                    var r = new double[6]; double Ring(int k, double f, double width, double v)
                    {
                        var decay = Math.Exp(-Math.PI * width / Rate); var y = v * (1 - decay) + 2 * decay * Math.Cos(2 * Math.PI * f / Rate) * r[k * 2] - decay * decay * r[k * 2 + 1];
                        r[k * 2 + 1] = r[k * 2]; r[k * 2] = y; return y;
                    }
                    Add(t, end, .5, x =>
                    {
                        phase += f0 * (1 - .15 * x / end) / Rate; phase -= Math.Floor(phase);
                        var pulse = phase < .6 ? .5 * (1 - Math.Cos(Math.PI * phase / .6)) : Math.Max(0, 1 - (phase - .6) / .06); var v = pulse - last; last = pulse;
                        var y = Ring(0, f1, 80, v) + .7 * Ring(1, f2, 110, v) + .4 * Ring(2, f3, 160, v);
                        return gain * 9 * y * Math.Min(1, x / .012) * Math.Min(1, (end - x) / .03);
                    });
                    t += end * .95;
                }
                t += Between(.25, .9);
            }
        }

        // ---- Music --------------------------------------------------------------------------------------------

        private sealed record Kit(double KickTop, double KickLow, double KickFall, double Click, double SnareTone, double SnareFall, double SnareHiss, double HatFall);
        private Kit NewKit() => new(Between(100, 180), Between(41, 60), Between(.06, .16), Between(.15, .6), Between(165, 240), Between(.06, .13), Between(.5, 1.1), Between(.012, .03));

        private void Kick(Kit k, double at, double loud)
        {
            double phase = 0;
            Add(at, .5, .5, t => { phase += 2 * Math.PI * (k.KickLow + (k.KickTop - k.KickLow) * Math.Exp(-t / .022)) / Rate; return loud * (Math.Sin(phase) * Math.Exp(-t / k.KickFall) * Math.Min(1, t / .0008) + k.Click * Noise() * Math.Exp(-t / .0025)); });
        }
        private void Snare(Kit k, double at, double loud)
        {
            double hiss = 0;
            Add(at, .4, .5, t => { hiss += (Noise() - hiss) * .55; return loud * (.55 * Math.Sin(2 * Math.PI * k.SnareTone * t) * Math.Exp(-t / .045) + .3 * Math.Sin(2 * Math.PI * k.SnareTone * 1.6 * t) * Math.Exp(-t / .03) + k.SnareHiss * hiss * Math.Exp(-t / k.SnareFall)); });
        }
        private void Hat(double at, double loud, double fall) { double y = 0; Add(at, fall * 6, .6, t => { var n = Noise(); var h = n - y; y = n; return loud * .35 * h * Math.Exp(-t / fall); }); }
        private void Tom(double at, double loud, double hz) { double phase = 0; Add(at, .5, Between(.35, .65), t => { phase += 2 * Math.PI * hz * (1 + .5 * Math.Exp(-t / .03)) / Rate; return loud * (Math.Sin(phase) * Math.Exp(-t / .12) + .2 * Noise() * Math.Exp(-t / .006)); }); }
        private void Drum(double at, double loud) { double phase = 0, low = 0; var hz = Between(48, 75); Add(at, 1.4, Between(.4, .6), t => { phase += 2 * Math.PI * hz * (1 + .4 * Math.Exp(-t / .04)) / Rate; low += (Noise() - low) * .1; return loud * (Math.Sin(phase) * Math.Exp(-t / .3) + 1.3 * low * Math.Exp(-t / .07) + .15 * Noise() * Math.Exp(-t / .01)); }); }

        /// <summary>A plain drum machine: the same beat over and over.</summary>
        public void Beat(double bpm, double loud)
        {
            var kit = NewKit(); var step = 60 / bpm / 2; var n = 0;
            for (var t = 1d; t < Seconds - .5; t += step, n++) { if (n % 4 == 0) Kick(kit, t, loud); if (n % 4 == 2) { Kick(kit, t, loud * .8); Snare(kit, t, loud * .8); } Hat(t, loud * .5, kit.HatFall); }
        }

        /// <summary>A band: drums that vary and fill in, played by hands, with a bass, chords and a tune.</summary>
        public void Music(Style style, double bpm, double loud)
        {
            if (style == Style.DrumAndBass) bpm = Math.Max(bpm, 160);
            if (style == Style.Trailer) bpm = Math.Min(bpm, 100);
            var kit = NewKit(); var step = 60 / bpm / 4; var human = Between(0, .006); var swing = style is Style.HipHop or Style.Latin ? Between(.1, .3) : 0;
            var (kicks, snares, hats) = style switch
            {
                Style.Rock => ("x.......x.x.....", "....x.......x...", "x.x.x.x.x.x.x.x."),
                Style.FourOnTheFloor => ("x...x...x...x...", "....x.......x...", "..x...x...x...x."),
                Style.HipHop => ("x..x...x..x.....", "....x.......x...", "x.x.x.x.x.x.x.xx"),
                Style.Breakbeat => ("x.x.......xx....", "....x..x.x..x..x", "x.x.x.x.x.x.x.x."),
                Style.DrumAndBass => ("x.........x.....", "....x.......x...", "x.x.x.x.x.x.x.x."),
                Style.Trailer => ("x.....x.x.......", "................", "................"),
                Style.Metal => ("xx.xx.xxx.xx.x.x", "....x.......x...", "x...x...x...x..."),
                _ => ("x..x..x...x..x..", "...x..x.x..x..x.", "x.xxx.xxx.xxx.xx"),
            };
            double When(double bar, int i) => bar + (i + (i % 2 == 1 ? swing : 0)) * step + human * Gauss();
            int[] scale = [0, 3, 5, 7, 10, 12]; var root = Between(41, 58); var bars = 0; var tonal = loud * Between(.18, .5);
            for (var bar = 1d; bar < Seconds - 16 * step - .3; bar += 16 * step, bars++)
            {
                var fill = bars % 4 == 3; var quiet = bars % 8 == 7 && Chance(.5);
                if (bars % 4 == 0 && bars > 0 && style != Style.Trailer) Hat(bar, loud * 1.6, .35); // a crash after each fill
                for (var i = 0; i < 16; i++)
                {
                    var t = When(bar, i); var velocity = loud * Between(.75, 1.1);
                    if (fill && i >= 10 && !quiet) { if (style == Style.Trailer) { if (i % 2 == 0) Drum(t, velocity * (.5 + .05 * i)); } else if (Chance(.8)) { if (Chance(.5)) Snare(kit, t, velocity * .9); else Tom(t, velocity, Between(80, 170)); } continue; }
                    if (quiet) continue;
                    if (kicks[i] == 'x' != Chance(.08)) { if (style == Style.Trailer) Drum(t, velocity * 1.1); else Kick(kit, t, velocity); }
                    if (snares[i] == 'x' != Chance(style == Style.Trailer ? 0 : .04)) Snare(kit, t, velocity * .85);
                    if (hats[i] == 'x') Hat(t, velocity * .5, i % 4 == 2 && style == Style.FourOnTheFloor ? .07 : kit.HatFall);
                }
                // The bass follows the kick; a chord a bar, a tune in eighths.
                var chord = scale[_random.Next(4)];
                for (var i = 0; i < 16; i++) if (kicks[i] == 'x' || Chance(.1)) { double hz = root * Math.Pow(2, (chord + (Chance(.2) ? 7 : 0)) / 12d), phase = 0, y = 0; Add(When(bar, i), step * 2.4, .5, t => { phase += hz / Rate; phase -= Math.Floor(phase); y += (phase * 2 - 1 - y) * .06; return tonal * 1.4 * y * Math.Min(1, t / .004) * Math.Exp(-t / .25); }); }
                foreach (var third in new[] { 0, 3, 7 }) { double hz = root * 4 * Math.Pow(2, (chord + third) / 12d), phase = 0, y = 0; var length = 16 * step; Add(bar, length, Between(.3, .7), t => { phase += hz / Rate; phase -= Math.Floor(phase); y += (phase * 2 - 1 - y) * .15; return tonal * .45 * y * Math.Min(1, t / .02) * Math.Min(1, (length - t) / .05); }); }
                for (var i = 0; i < 16; i += 2) if (Chance(.6)) { var hz = root * 8 * Math.Pow(2, scale[_random.Next(6)] / 12d); Add(When(bar, i), step * 3, .45, t => tonal * .5 * (Math.Sin(2 * Math.PI * hz * t) + .4 * Math.Sin(4 * Math.PI * hz * t)) * Math.Min(1, t / .006) * Math.Exp(-t / .2)); }
            }
        }
    }
}
