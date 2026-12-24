using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Controls.Pad;

namespace DualSenseStudio.Film;

/// <summary>One picture of the controller, as the film needs it.</summary>
internal struct Take()
{
    internal PadPose Pose = PadPose.Rest;
    /// <summary>Pixels per unit of the model; the controller is about 3.8 units wide. The camera keeps this distance while it turns.</summary>
    internal double Size = 300;
    /// <summary>How bright the studio is. The light bar and the keys keep their own light: 0 leaves only them.</summary>
    internal float Studio = 1;
}

internal sealed unsafe class Drawer : IDisposable
{
    private readonly PadRenderer _pad = new(false);
    private PadRenderer.Canvas? _canvas;
    private readonly SemaphoreSlim _room = new(20);
    private readonly List<Task> _writing = [];
    internal string Adapter => _pad.Adapter;

    private byte[] Pixels(in Take take, int width, int height)
    {
        if (_canvas == null || _canvas.Width != width || _canvas.Height != height)
        {
            if (_canvas != null) _pad.Drop(_canvas);
            _canvas = _pad.MakeCanvas(width, height);
        }
        var pose = take.Pose with { Zoom = 1 };
        var wanted = height / 2d / Math.Tan(PadPose.FieldOfView * Math.PI / 360) / take.Size;
        pose.Zoom = (float)(wanted / pose.Frame(width, height).Distance);
        _pad.Draw(_canvas, pose, true, false);
        var all = new byte[width * height * 4];
        for (var y = 0; y < height; y++) new ReadOnlySpan<byte>(_canvas.Pixels + y * (long)_canvas.Row, width * 4).CopyTo(all.AsSpan(y * width * 4));
        return all;
    }

    private static Take Dark(in Take take)
    {
        var dark = take;
        dark.Pose.Light = default; dark.Pose.Glow = default; dark.Pose.Hum = default;
        return dark;
    }

    /// <summary>The picture, premultiplied, with the studio dimmed and every light of the controller left as it is.</summary>
    internal byte[] Shoot(in Take take, int width, int height)
    {
        var lit = Pixels(take, width, height);
        if (take.Studio > .999f) return lit;
        var bare = Pixels(Dark(take), width, height);
        var studio = take.Studio;
        for (var i = 0; i < lit.Length; i += 4)
            for (var c = 0; c < 3; c++)
                lit[i + c] = (byte)Math.Clamp(Math.Max(0, lit[i + c] - bare[i + c]) + bare[i + c] * studio + .5f, 0, lit[i + 3]);
        return lit;
    }

    /// <summary>The controller without its light bar, and what a white light bar adds to it: white, as strong as its alpha, so a page can give it any colour.</summary>
    internal (byte[] Bare, byte[] Added) Split(in Take take, int width, int height)
    {
        var bare = Pixels(Dark(take), width, height);
        var lit = take;
        lit.Pose.Light = new(.42f);
        var all = Pixels(lit, width, height);
        for (var i = 0; i < all.Length; i += 4)
        {
            var added = 0;
            for (var c = 0; c < 3; c++) added = Math.Max(added, all[i + c] - bare[i + c]);
            all[i] = all[i + 1] = all[i + 2] = all[i + 3] = (byte)added;
        }
        return (bare, all);
    }

    internal static byte[] Crop(byte[] all, int row, int x, int y, int width, int height)
    {
        if (x == 0 && y == 0 && width == row) return all;
        var part = new byte[width * height * 4];
        for (var i = 0; i < height; i++) all.AsSpan(((y + i) * row + x) * 4, width * 4).CopyTo(part.AsSpan(i * width * 4));
        return part;
    }

    internal void Save(byte[] pixels, int width, int height, string file)
    {
        _room.Wait();
        _writing.Add(Task.Run(() =>
        {
            try
            {
                var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(picture));
                using var to = File.Create(file);
                png.Save(to);
            }
            finally { _room.Release(); }
        }));
        _writing.RemoveAll(t => t.IsCompletedSuccessfully);
    }

    public void Dispose()
    {
        Task.WaitAll([.. _writing]);
        _pad.Dispose();
    }
}
