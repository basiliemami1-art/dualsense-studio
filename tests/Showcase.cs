using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>The pictures for the website and the README: the real window at twice its size, with input and signals made up for the picture.</summary>
public partial class MainWindow
{
    public void Showcase(string lang, string path)
    {
        Left = Top = 0;
        var root = (FrameworkElement)Content;
        void Draw(string name)
        {
            var size = new Size(1540, 900);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            // A connected controller fills in sentences that the checks without one never see.
            if (lang == "en" && Persian(root) is { } left) throw new Exception($"Persian text in the English window, {name}: {left}");
            Controls.TiltView.Sharper = 2;
            if (Model.Visibility == Visibility.Visible) Model.Finish();
            if (Tilt.ActualWidth > 0) Tilt.Finish();
            root.UpdateLayout();
            var picture = new RenderTargetBitmap(3080, 1800, 192, 192, PixelFormats.Pbgra32);
            picture.Render(root);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var file = File.Create(Path.Combine(path, $"{lang}-{name}.png"));
            png.Save(file);
            Console.WriteLine($"PICTURE {lang}-{name}");
        }

        static string? Persian(DependencyObject o) => o is TextBlock { IsVisible: true } t && t.Text != "فارسی" && Loc.HasPersian(t.Text) ? t.Text
            : Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(o)).Select(i => Persian(VisualTreeHelper.GetChild(o, i))).FirstOrDefault(x => x != null);

        var status = new EngineStatus(Connected: true, VirtualConnected: true, Battery: "82٪", Transport: "Bluetooth",
            Rumble: true, Led: true, PollHz: 240, HdRumble: true, SelectedId: 1, Devices: [new(1, "DualSense Wireless Controller")]);
        void Show(PadState pad, double yaw, double pitch, double left = 0, double right = 0)
        {
            _pad = pad;
            UpdateConnectionUi(status);
            UpdateHd(new("Bluetooth", true, left + right > 0, 47), status);
            Model.Animate = true;
            Model.ViewAngle(yaw, pitch);
            UpdateVisuals();
            Model.Hum(left, right);
            LeftStick.Set(pad.LeftX, pad.LeftY, DeadzoneSlider.Value / 100);
            RightStick.Set(pad.RightX, pad.RightY, DeadzoneSlider.Value / 100);
        }
        PollingBox.SelectedIndex = 2;
        ShowModel(true);

        Navigation.SelectedIndex = 0;
        Show(new() { LeftX = -.35, LeftY = .72, RightX = .5, RightY = .2, B = true, RightTrigger = .64, LeftTrigger = .28 }, -14, 9);
        Draw("controls");

        Navigation.SelectedIndex = 1;
        Show(new() { LeftX = .58, LeftY = .46, RightX = -.4, RightY = .62 }, 17, 12);
        Draw("accuracy");

        Navigation.SelectedIndex = 3;
        for (var i = 0; i < 64; i++)
        {
            // Footsteps, an engine and a shot, as the page draws them.
            double engine = .34 + .10 * Math.Sin(i * .55), shot = Math.Exp(-Math.Pow((i - 46) / 2.2, 2)), step = Math.Max(0, Math.Sin(i * .8)) * (i < 26 ? .45 : 0);
            HapticTrace.Add(Math.Min(1, engine * (i > 20 ? 1 : .2) + shot * .9), Math.Min(1, step + shot * .8 + .06));
        }
        (PeakL.Text, PeakR.Text) = ("L   81%", "R   64%");
        Show(new() { LeftTrigger = .4, RightTrigger = .85 }, -10, 14, 1, .8);
        Draw("haptics");

        Navigation.SelectedIndex = 4;
        PatchPreset.SelectedIndex = 1;
        for (var i = 0; i < Scope.Bins.Length; i++)
        {
            // A pattern of this very patch: 85 Hz on the left, 238 Hz on the right.
            double hertz = (i + .5) * 400 / Scope.Bins.Length;
            Scope.Bins[i] = (float)Math.Min(1, .92 * Math.Exp(-Math.Pow((hertz - 85) / 26, 2)) + .74 * Math.Exp(-Math.Pow((hertz - 238) / 30, 2)) + .05 + .05 * Math.Abs(Math.Sin(i * 2.1)));
        }
        Scope.InvalidateVisual();
        Show(new() { LeftX = .72, RightY = .4, A = true, LeftTrigger = .62, RightTrigger = .94 }, -20, 10);
        Draw("studio");

        Navigation.SelectedIndex = 5;
        SmartSwitch.IsChecked = true;
        ShowSmart(new(SmartState.Listening, lang == "fa" ? "بازی شما" : "your game", Weapon: WeaponKind.Automatic, Rate: 620));
        LampShot.Opacity = 1;
        StatusText.Text = Loc.T($"آمادهٔ بازی با {status.OutputName}");
        Show(new() { LeftTrigger = 1, RightTrigger = .78 }, 13, 26, 1, 1);
        Draw("smart");
        Controls.TiltView.Sharper = 1;
    }
}
