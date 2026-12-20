namespace DualSenseStudio.App.Models;

public sealed record PadState
{
    public double LeftX { get; set; } public double LeftY { get; set; } public double RightX { get; set; } public double RightY { get; set; }
    public bool A { get; set; } public bool B { get; set; } public bool X { get; set; } public bool Y { get; set; }
    public bool LeftShoulder { get; set; } public bool RightShoulder { get; set; }
    public double LeftTrigger { get; set; } public double RightTrigger { get; set; }
    public bool Up { get; set; } public bool Down { get; set; } public bool Left { get; set; } public bool Right { get; set; }
    public bool Start { get; set; } public bool Back { get; set; }
    public bool LeftThumb { get; set; } public bool RightThumb { get; set; } public bool Guide { get; set; }
    public bool Touchpad { get; set; }
    // DualSense Edge back buttons and Fn keys, and the mute button every DualSense has.
    public bool LeftBack { get; set; } public bool RightBack { get; set; }
    public bool LeftFn { get; set; } public bool RightFn { get; set; } public bool Mic { get; set; }

    public void Reset()
    {
        LeftX = LeftY = RightX = RightY = 0;
        A = B = X = Y = false;
        LeftShoulder = RightShoulder = false;
        LeftTrigger = RightTrigger = 0;
        Up = Down = Left = Right = false;
        Start = Back = false;
        LeftThumb = RightThumb = Guide = Touchpad = false;
        LeftBack = RightBack = LeftFn = RightFn = Mic = false;
    }

    /// <summary>Copies every field from another state into this one (the input loop reuses its objects).</summary>
    public void CopyFrom(PadState o)
    {
        LeftX = o.LeftX; LeftY = o.LeftY; RightX = o.RightX; RightY = o.RightY;
        A = o.A; B = o.B; X = o.X; Y = o.Y;
        LeftShoulder = o.LeftShoulder; RightShoulder = o.RightShoulder;
        LeftTrigger = o.LeftTrigger; RightTrigger = o.RightTrigger;
        Up = o.Up; Down = o.Down; Left = o.Left; Right = o.Right;
        Start = o.Start; Back = o.Back;
        LeftThumb = o.LeftThumb; RightThumb = o.RightThumb; Guide = o.Guide; Touchpad = o.Touchpad;
        LeftBack = o.LeftBack; RightBack = o.RightBack; LeftFn = o.LeftFn; RightFn = o.RightFn; Mic = o.Mic;
    }

    public bool IsNeutral =>
        A == false && B == false && X == false && Y == false &&
        LeftShoulder == false && RightShoulder == false &&
        LeftThumb == false && RightThumb == false && Guide == false && Touchpad == false &&
        LeftBack == false && RightBack == false && LeftFn == false && RightFn == false && Mic == false &&
        Start == false && Back == false &&
        Up == false && Down == false && Left == false && Right == false &&
        Math.Abs(LeftX) < 0.02 && Math.Abs(LeftY) < 0.02 &&
        Math.Abs(RightX) < 0.02 && Math.Abs(RightY) < 0.02 &&
        LeftTrigger < 0.02 && RightTrigger < 0.02;

    public List<string> ActiveNames()
    {
        var r = new List<string>();
        if (A) r.Add("×"); if (B) r.Add("○"); if (X) r.Add("□"); if (Y) r.Add("△"); if (LeftShoulder) r.Add("L1"); if (RightShoulder) r.Add("R1");
        if (LeftTrigger > 0.02) r.Add("L2"); if (RightTrigger > 0.02) r.Add("R2"); if (Up) r.Add("بالا"); if (Down) r.Add("پایین"); if (Left) r.Add("چپ"); if (Right) r.Add("راست");
        if (Start) r.Add("Options"); if (Back) r.Add("Create"); if (Touchpad) r.Add("تاچ‌پد"); if (LeftThumb) r.Add("L3"); if (RightThumb) r.Add("R3"); if (Guide) r.Add("PS"); if (LeftBack) r.Add("پشتی چپ"); if (RightBack) r.Add("پشتی راست"); if (LeftFn || RightFn) r.Add("Fn"); if (Mic) r.Add("میکروفون"); if (Math.Abs(LeftX) > .08 || Math.Abs(LeftY) > .08) r.Add("آنالوگ چپ"); if (Math.Abs(RightX) > .08 || Math.Abs(RightY) > .08) r.Add("آنالوگ راست"); return r;
    }
}
