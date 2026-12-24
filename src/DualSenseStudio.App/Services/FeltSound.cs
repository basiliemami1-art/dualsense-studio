namespace DualSenseStudio.App.Services;

/// <summary>
/// The last two thirds of a second of the game's sound, shaped for the actuators and marked with the time it was
/// heard. <see cref="SmartVoice"/> lets it through after a blast, so that no two feel the same.
/// </summary>
internal sealed class FeltSound
{
    private const int Size = 1 << 15, Slack = 480;
    private readonly float[] _left = new float[Size], _right = new float[Size];
    private long _count, _endsAt, _position = -1;

    public void Write(ReadOnlySpan<float> left, ReadOnlySpan<float> right, long endsAt)
    {
        lock (_left)
        {
            for (var i = 0; i < left.Length; i++) { var k = (int)((_count + i) & (Size - 1)); _left[k] = left[i]; _right[k] = right[i]; }
            _count += left.Length;
            _endsAt = endsAt;
        }
    }

    public void Reset() { lock (_left) { _count = 0; _endsAt = 0; _position = -1; } }

    /// <summary>
    /// What was heard from <paramref name="from"/> on. Goes on where the last call ended unless
    /// <paramref name="jump"/> allows a fresh start; false when nothing is known of that time.
    /// </summary>
    public bool Read(Span<float> left, Span<float> right, long from, double ticksPerFrame, bool jump)
    {
        lock (_left)
        {
            var wanted = _count - (long)((_endsAt - from) / ticksPerFrame);
            if (_position < 0 || jump || Math.Abs(wanted - _position) > Slack) _position = wanted;
            var any = false;
            for (var i = 0; i < left.Length; i++)
            {
                var at = _position + i;
                if (at < 0 || at >= _count || at < _count - Size) { left[i] = right[i] = 0; continue; }
                var k = (int)(at & (Size - 1));
                left[i] = _left[k]; right[i] = _right[k]; any = true;
            }
            _position += left.Length;
            return any;
        }
    }
}
