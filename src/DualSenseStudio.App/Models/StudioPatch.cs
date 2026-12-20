namespace DualSenseStudio.App.Models;

public sealed record StudioPatch(bool Enabled = false,
    int LeftHz = 65,
    int RightHz = 170,
    int LeftGain = 70,
    int RightGain = 65,
    int Attack = 5,
    int Decay = 70,
    int Sustain = 65,
    int Release = 90,
    int Balance = 0,
    int Texture = 18,
    int Bass = 0,
    int Mid = 0,
    int Treble = 0,
    int Ceiling = 85,
    int Hold = 350)
{
    public StudioPatch Safe() => new(Enabled,
        Math.Clamp(LeftHz, 30, 400),
        Math.Clamp(RightHz, 30, 400),
        Math.Clamp(LeftGain, 0, 100),
        Math.Clamp(RightGain, 0, 100),
        Math.Clamp(Attack, 1, 250),
        Math.Clamp(Decay, 1, 500),
        Math.Clamp(Sustain, 0, 100),
        Math.Clamp(Release, 1, 700),
        Math.Clamp(Balance, -100, 100),
        Math.Clamp(Texture, 0, 100),
        Math.Clamp(Bass, -12, 6),
        Math.Clamp(Mid, -12, 6),
        Math.Clamp(Treble, -12, 6),
        Math.Clamp(Ceiling, 10, 100),
        Math.Clamp(Hold, 20, 1500));

    public static readonly StudioPatch[] Presets =
    [
        new(), new(true,85,238,90,72,1,35,20,45,0,45,2,0,3,90,55),
        new(true,56,124,79,52,18,115,85,125,0,33,3,0,-2,85,850),
        new(true,73,195,66,75,7,55,74,60,0,58,1,2,1,83,520),
        new(true,92,165,65,56,4,72,46,79,0,15,1,0,0,80,150),
        new(true,41,108,88,74,45,210,72,410,0,20,4,0,-3,90,900)
    ];
}
