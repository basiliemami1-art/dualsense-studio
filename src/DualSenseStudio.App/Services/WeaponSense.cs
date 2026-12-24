using System.Diagnostics;
using DualSenseStudio.App.Models;

namespace DualSenseStudio.App.Services;

/// <summary>What the player's gun seems to be, from the sound and rhythm of their own shots.</summary>
public enum WeaponKind { Unknown, Light, Automatic, Heavy }

/// <summary>
/// Learns the weapon in the player's hands: how deep its shots are, and whether they go on while the trigger is
/// held. Three shots are enough; a weapon that sounds quite different is taken as a new one at once.
/// </summary>
internal sealed class WeaponSense
{
    private const float LightBelow = .4f, HeavyAbove = .64f, Margin = .05f;
    private static readonly long Ms = Stopwatch.Frequency / 1000;
    private readonly float[] _gaps = new float[5];
    private int _gapCount, _run, _singles;
    private float _depth = -1;
    private long _last;
    private bool _automatic;

    public WeaponKind Kind { get; private set; }
    /// <summary>How deep its shots are, 0 (a small pistol) to 1 (a cannon); the middle until one was heard.</summary>
    public float Depth => _depth < 0 ? .5f : _depth;
    /// <summary>Rounds a second while it fires on its own.</summary>
    public int Rate => _period <= 0 ? 0 : Math.Clamp((int)MathF.Round(1000 / _period), 4, 20);
    /// <summary>ms from one round to the next while it is firing on its own, else 0.</summary>
    public float Period => _automatic && _run >= 2 ? _period : 0;
    /// <summary>The same for a weapon that is known to fire on its own, from its first round on.</summary>
    public float Pace => _automatic ? _period : 0;
    private float _period;

    /// <summary>One shot of the player's own; <paramref name="held"/>: it belongs to the same pull of the trigger as the last one.</summary>
    public void Shot(float weight, long at, bool held)
    {
        var gap = (at - _last) / (float)Ms;
        if (_last != 0 && gap < 40) return;
        _depth = _depth < 0 || gap > 8000 || Math.Abs(weight - _depth) > .45f ? weight : _depth + (weight - _depth) * .4f;
        if (_last != 0 && held && gap < 260)
        {
            _run++;
            _gaps[_gapCount++ % _gaps.Length] = gap;
            if (_run >= 3) { _automatic = true; _singles = 0; }
        }
        else
        {
            // Two pulls in a row with one shot each: not an automatic (any more).
            if (_run == 1 && ++_singles >= 2) _automatic = false;
            _run = 1; _gapCount = 0;
        }
        _last = at;
        if (_automatic && _gapCount >= 2)
        {
            // A round that was not heard makes a gap look twice as long, so the shorter ones tell the rate.
            var gaps = _gaps.Take(Math.Min(_gapCount, _gaps.Length)).Order().ToArray();
            _period = gaps[(gaps.Length - 1) / 3];
        }
        var heavy = _depth > HeavyAbove + (Kind == WeaponKind.Heavy ? -Margin : Margin);
        var light = _depth < LightBelow + (Kind == WeaponKind.Light ? Margin : -Margin);
        Kind = _automatic ? WeaponKind.Automatic : heavy ? WeaponKind.Heavy : light ? WeaponKind.Light : WeaponKind.Unknown;
    }

    /// <summary>Rounds a second if it is firing on its own right now, else 0.</summary>
    public int Firing(long now, bool held) => _automatic && held && _run >= 3 && Rate > 0 && now - _last < (2200 / Rate + 70) * Ms ? Rate : 0;
}

/// <summary>
/// The point at which a trigger lets the shot go. Up to the click the game sees an untouched trigger, from the
/// click on a pulled one, until it is let forward again; so the shot falls on the click and not before it.
/// </summary>
internal sealed class TriggerSear
{
    private bool _fired;

    /// <param name="pull">The trigger's real travel, 0-1.</param>
    /// <param name="wall">Where its resistance starts and ends, in tenths.</param>
    public double Apply(double pull, TriggerZone wall)
    {
        double rest = wall.Start / 10d, click = Math.Min(.92, (wall.End + .5) / 10);
        if (pull >= click) _fired = true;
        else if (pull < rest + .05) _fired = false;
        return _fired ? .4 + .6 * Math.Clamp((pull - rest) / (1 - rest), 0, 1) : 0;
    }

    public void Reset() => _fired = false;
}
