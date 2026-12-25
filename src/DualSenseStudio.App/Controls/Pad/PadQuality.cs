namespace DualSenseStudio.App.Controls.Pad;

/// <summary>What the user chose for the three-dimensional view.</summary>
internal enum PadLevel { Auto, Saving, High }

/// <summary>
/// How many pixels a picture has and how often one is drawn. Left to itself it gives up pixels, not smoothness, when the
/// graphics chip cannot keep up, and takes them back only after a long while of ease, so the picture does not swing
/// between sharp and soft. Knows nothing of windows and drivers; belongs to the drawing thread.
/// </summary>
internal sealed class PadQuality
{
    /// <summary>The steps it may choose from. One is about a tenth less in width and height, which is hardly seen.</summary>
    internal static readonly int[] Steps = [1_200_000, 1_000_000, 850_000, 700_000, 550_000, 420_000];
    internal const int Most = 2_400_000;
    internal const double Fast = 1000 / 60d, Slow = 1000 / 30d;
    /// <summary>The chip is left a quarter of the time: something else is drawn with it too.</summary>
    internal const double Share = 1.35;
    private const double Patience = 8000, LongestPatience = 600_000;

    internal int Step { get; private set; }
    private double _cost, _slowAt = -1, _easyAt = -1, _patience = Patience, _raisedAt = double.NegativeInfinity;

    /// <summary>The most pixels of a picture, the time between two in milliseconds, and the size of the shadow map.</summary>
    internal (int Pixels, double Every, int Shadow) Plan(PadLevel level, int cap, bool calm, bool battery)
    {
        var every = calm || cap == 30 || level == PadLevel.Saving || battery && cap == 0 && level == PadLevel.Auto ? Slow : Fast;
        return level switch { PadLevel.Saving => (Steps[^1], every, 512), PadLevel.High => (Most, every, 2048), _ => (Steps[Step], every, 1024) };
    }

    /// <summary>One picture is done. True: from the next one on there are more or fewer pixels.</summary>
    internal bool Drew(double cost, int pixels, double every, bool calm, double now)
    {
        _cost = _cost == 0 ? cost : _cost + (cost - _cost) * .1;
        // Part of the work is the same for every size.
        double Needs(int size) => _cost * (.2 + .8 * size / Math.Max(1, pixels)) * Share / every;
        if (_cost * Share / every > 1.05 && Step < Steps.Length - 1)
        {
            _easyAt = -1;
            if (_slowAt < 0) _slowAt = now;
            if (now - _slowAt < 1200) return false;
            var next = Step + 1;
            while (next < Steps.Length - 1 && (Steps[next] >= pixels || Needs(Steps[next]) > 1)) next++;
            // It had just been raised: that was too early, so the next try waits twice as long.
            if (now - _raisedAt < 30_000) _patience = Math.Min(LongestPatience, _patience * 2);
            return Change(next);
        }
        _slowAt = -1;
        // In the background there is time for more pixels, but they would be gone again as soon as it comes forward.
        if (calm || Step == 0 || pixels < Steps[Step] * .98 || Needs(Steps[Step - 1]) > .9) { _easyAt = -1; return false; }
        if (_easyAt < 0) _easyAt = now;
        if (now - _easyAt < _patience) return false;
        _raisedAt = now;
        return Change(Step - 1);

        bool Change(int step) { _cost = Needs(Steps[step]) * every / Share; Step = step; _slowAt = _easyAt = -1; return true; }
    }

    /// <summary>Another choice, or another chip: what was learned no longer holds.</summary>
    internal void Forget() { Step = 0; _cost = 0; _slowAt = _easyAt = -1; _patience = Patience; _raisedAt = double.NegativeInfinity; }

    /// <summary>The size to draw in, with the same proportions.</summary>
    internal static (int Width, int Height) Fit(int width, int height, int pixels)
    {
        var much = Math.Sqrt(width * (double)height / pixels);
        return much > 1 ? (Math.Max(2, (int)(width / much)), Math.Max(2, (int)(height / much))) : (width, height);
    }
}
