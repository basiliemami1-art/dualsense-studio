namespace DualSenseStudio.App.Models;

// Compare the actual XInput precision, never a 7-bit approximation of the sticks.
public readonly record struct PadReport(short LX, short LY, short RX, short RY, byte LT, byte RT, uint Buttons)
{
    public static PadReport From(PadState p)
    {
        uint b = 0;
        if (p.A) b |= 1; if (p.B) b |= 2; if (p.X) b |= 4; if (p.Y) b |= 8;
        if (p.LeftShoulder) b |= 16; if (p.RightShoulder) b |= 32;
        if (p.Start) b |= 64; if (p.Back) b |= 128;
        if (p.LeftThumb) b |= 256; if (p.RightThumb) b |= 512; if (p.Guide) b |= 1024;
        if (p.Up) b |= 2048; if (p.Down) b |= 4096; if (p.Left) b |= 8192; if (p.Right) b |= 16384;
        return new(Axis(p.LeftX), Axis(p.LeftY), Axis(p.RightX), Axis(p.RightY), Trigger(p.LeftTrigger), Trigger(p.RightTrigger), b);
    }
    private static byte Trigger(double v) => (byte)Math.Round(Math.Clamp(double.IsFinite(v) ? v : 0, 0, 1) * 255);
    private static short Axis(double v) => (short)Math.Round(Math.Clamp(double.IsFinite(v) ? v : 0, -1, 1) * (v >= 0 ? 32767 : 32768));
}
