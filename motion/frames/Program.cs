using System.Globalization;
using System.IO;
using DualSenseStudio.App.Controls.Pad;
using DualSenseStudio.Film;

// look <file> <width> <height> <size> yaw pitch [roll lean studio leftPull rightPull]: one picture, to find an angle.
float N(int i, float other = 0) => args.Length > i ? float.Parse(args[i], CultureInfo.InvariantCulture) : other;
using var draw = new Drawer();
switch (args[0])
{
    case "look":
        for (var i = 5; i + 1 < args.Length; i += 7)
        {
            var take = new Take { Size = N(4), Studio = N(i + 4, 1) };
            take.Pose.Yaw = N(i); take.Pose.Pitch = N(i + 1); take.Pose.Roll = N(i + 2); take.Pose.Lean = N(i + 3);
            take.Pose.LeftPull = take.Pose.Glow[10] = N(i + 5); take.Pose.RightPull = take.Pose.Glow[11] = N(i + 6);
            int w = (int)N(2), h = (int)N(3);
            draw.Save(draw.Shoot(take, w, h), w, h, Path.Combine(args[1], $"look{(i - 5) / 7:00}.png"));
        }
        break;
    // film <folder> [step] [shot...]: every picture of the film, or every n-th.
    case "film":
    {
        var step = (int)N(2, 1);
        var wanted = args.Skip(3).ToArray();
        var made = 0;
        foreach (var shot in Film.Shots)
        {
            if (wanted.Length > 0 && !wanted.Contains(shot.Name)) continue;
            for (var i = (int)Math.Round(shot.From * Film.Rate); i < Math.Min(shot.To, Film.Length) * Film.Rate - .5; i++)
            {
                if (i % step != 0) continue;
                var t = i / (double)Film.Rate;
                var take = Film.At(shot.Name, t, (float)(t * 15 % Math.Tau));
                var all = draw.Shoot(take, shot.Width, shot.Height);
                var kept = Drawer.Crop(all, shot.Width, shot.CropX, shot.CropY, shot.CropWidth, shot.CropHeight);
                draw.Save(kept, shot.CropWidth, shot.CropHeight, Path.Combine(args[1], $"{shot.Name}-{i:0000}.png"));
                made++;
            }
        }
        Console.WriteLine($"{made} pictures");
        break;
    }
    // light <file>: what the light bar and the fingers do at every moment, for the stage and the words around the controller.
    case "light":
    {
        var rows = Enumerable.Range(0, (int)(Film.Length * Film.Rate)).Select(i =>
        {
            var t = i / (double)Film.Rate;
            var c = Film.Colour(t);
            var (l, r) = Film.Hum(t);
            var p = Film.At(Film.Shots.LastOrDefault(s => t >= s.From)!.Name, t, 0).Pose;
            return FormattableString.Invariant($"[{(int)c.X},{(int)c.Y},{(int)c.Z},{Film.Shine(t):0.###},{Film.Studio(t):0.###},{Math.Min(1, l):0.###},{Math.Min(1, r):0.###},{Film.Pull(t):0.####},{p.Left.X:0.###},{p.Left.Y:0.###},{p.Right.X:0.###},{p.Right.Y:0.###},{p.LeftPull:0.###},{p.RightPull:0.###},{p.Yaw:0.##},{p.Pitch:0.##},{p.Roll:0.##},{p.Lean:0.##}]");
        });
        File.WriteAllText(args[1], "[" + string.Join(",\n", rows) + "]\n");
        break;
    }
    // spin <folder> <count> <width> <height> <size>: once round, without the light bar and what a white one adds, for the website.
    case "spin":
    {
        int count = (int)N(2), w = (int)N(3), h = (int)N(4);
        for (var i = 0; i < count; i++)
        {
            var take = new Take { Size = N(5) };
            take.Pose.Roll = 360f * i / count; take.Pose.Yaw = 11; take.Pose.Pitch = 9;
            var (bare, added) = draw.Split(take, w, h);
            draw.Save(bare, w, h, Path.Combine(args[1], $"bare{i:000}.png"));
            draw.Save(added, w, h, Path.Combine(args[1], $"glow{i:000}.png"));
        }
        break;
    }
}
Console.WriteLine(draw.Adapter);
