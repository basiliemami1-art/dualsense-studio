using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    private bool _loadingSmart;
    private int _smartPort = new AppSettings().SmartTelemetryPort;
    private SmartStatus? _shownSmart;
    private (SmartEffect Effect, Ellipse Lamp)[]? _lamps;

    private SmartProfile CaptureSmart() => new(SmartName.Text, (int)SmartStrength.Value, (int)SmartSensitivity.Value,
        (int)SmartShots.Value, (int)SmartBlasts.Value, (int)SmartHeart.Value, (int)SmartRain.Value, (int)SmartRoad.Value, (int)SmartEngine.Value, (int)SmartGear.Value,
        (int)SmartOthers.Value, Math.Max(0, SmartFireBox.SelectedIndex), (TriggerFeel)Math.Max(0, SmartTriggerBox.SelectedIndex), (int)SmartForce.Value,
        SmartClickToggle.IsChecked == true, (int)SmartWind.Value, (int)SmartTexture.Value, SmartTrembleToggle.IsChecked == true,
        (int)SmartPitch.Value, (int)SmartLength.Value);

    private void LoadSmart(SmartProfile profile)
    {
        _loadingSmart = true;
        profile = profile.Safe();
        SmartName.Text = profile.Name;
        SmartStrength.Value = profile.Strength; SmartSensitivity.Value = profile.Sensitivity;
        SmartShots.Value = profile.Shots; SmartBlasts.Value = profile.Blasts; SmartHeart.Value = profile.Heartbeat;
        SmartRain.Value = profile.Rain; SmartRoad.Value = profile.Road; SmartEngine.Value = profile.Engine; SmartGear.Value = profile.Gear;
        SmartOthers.Value = profile.OtherShots; SmartFireBox.SelectedIndex = profile.FireButton;
        SmartTriggerBox.SelectedIndex = (int)profile.Trigger; SmartForce.Value = profile.TriggerForce;
        SmartClickToggle.IsChecked = profile.Click; SmartWind.Value = profile.Wind; SmartTexture.Value = profile.Texture;
        SmartTrembleToggle.IsChecked = profile.Tremble; SmartPitch.Value = profile.Pitch; SmartLength.Value = profile.Length;
        _loadingSmart = false;
        RefreshSmart();
    }

    private void RefreshSmart()
    {
        var profile = CaptureSmart() with { Name = "" };
        for (var i = 0; i < SmartPresets.Children.Count; i++) ((RadioButton)SmartPresets.Children[i]).IsChecked = SmartProfile.Presets[i] == profile;
        SmartForcePanel.Visibility = profile.Trigger == TriggerFeel.Same ? Visibility.Collapsed : Visibility.Visible;
        SmartBowTry.Visibility = profile.Trigger == TriggerFeel.Bow ? Visibility.Visible : Visibility.Collapsed;
        // Fired with another button, the trigger has no shot to hold back.
        SmartClickPanel.Visibility = profile is { Trigger: TriggerFeel.Gun, FireButton: 0 } ? Visibility.Visible : Visibility.Collapsed;
        SmartTriggerHint.Text = profile.Trigger switch
        {
            TriggerFeel.Gun => "R2 اول آزاد است، بعد سفت می‌شود و در لحظهٔ شلیک می‌شکند. لگد در خود دسته حس می‌شود، نه در ماشه. پس از چند تیر با سلاح شما هماهنگ می‌شود: کلت سبک، شاتگان سنگین؛ L2 هم با سلاح سنگین‌تر سفت‌تر می‌شود.",
            TriggerFeel.Bow => "R2 هرچه بیشتر کشیده شود سفت‌تر می‌شود و کشش زه در دست حس می‌شود؛ با رها کردن ناگهانی، تیر در دست حس می‌شود.",
            TriggerFeel.Pedals => "R2 گاز سبک و L2 ترمز سفت است. با دادهٔ Forza، هنگام لغزش چرخ‌ها می‌لرزند.",
            _ => "هپتیک هوشمند به تریگرها دست نمی‌زند.",
        };
        SmartDataHint.Text = $"در تنظیمات HUD بازی، Data Out را روشن کنید و نشانی 127.0.0.1 و درگاه {_smartPort} را بنویسید. آن‌وقت دنده، دور موتور، جنس جاده و برخورد از خود بازی می‌آید، نه از صدا.";
    }

    private void SmartEdited()
    {
        if (!_uiReady || _loadingSmart) return;
        RefreshSmart();
        PushSettings();
    }
    private void Smart_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SmartEdited();
    private void SmartBox_Changed(object sender, SelectionChangedEventArgs e) => SmartEdited();
    private void SmartToggle_Changed(object sender, RoutedEventArgs e) => SmartEdited();
    private void SmartName_Changed(object sender, TextChangedEventArgs e) => SmartEdited();

    private void SmartPreset_Click(object sender, RoutedEventArgs e)
    {
        LoadSmart(SmartProfile.Presets[SmartPresets.Children.IndexOf((UIElement)sender)] with { Name = SmartName.Text });
        PushSettings();
    }

    // The page's own card and the button in the title bar are one switch.
    private void SmartSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!_uiReady) return;
        if (SmartSwitch.IsChecked == true && HdHapticsToggle.IsChecked != true)
        {
            HdHapticsToggle.IsChecked = true;
            Notice("هپتیک هوشمند روشن شد؛ «هپتیک HD» هم که به آن نیاز دارد روشن شد.");
        }
        else Notice(SmartSwitch.IsChecked == true ? "هپتیک هوشمند روشن شد." : "هپتیک هوشمند خاموش شد.");
        PushSettings();
    }

    // A film in full screen looks like a game from outside; this remembers, per program, where not to listen.
    // The button does what it says: the program it names, not whichever has come to the front since.
    private (string Game, bool LeftOut)? _smartTarget;
    private void SmartThisGame_Click(object sender, RoutedEventArgs e)
    {
        if (_smartTarget is not { } target) { NativeHapticsToggle.IsChecked = false; return; }
        SetSmartFor(target.Game, target.LeftOut);
    }

    /// <summary>The player's choice for one program; it stays until they change it, here or on the games page.</summary>
    internal void SetSmartFor(string game, bool on) => Library?.Update(game, g => g with { NoSmart = !on });
    /// <summary>The engine's own; the UI test has no engine and brings one.</summary>
    internal GameLibrary? Library { get => field ?? _engine?.Games; set; }

    private void SmartTry_Click(object sender, RoutedEventArgs e)
    {
        if (_engine == null) return;
        var why = _engine.TrySmart(Enum.Parse<SmartEffect>((string)((Button)sender).Tag), CaptureSmart());
        if (why.Length > 0) Notice(why);
    }

    private void UpdateSmart()
    {
        if (_engine == null || !SmartHeadline.IsVisible) return;
        var status = _engine.Smart;
        _lamps ??= [(SmartEffect.Shot, LampShot), (SmartEffect.Blast, LampBlast), (SmartEffect.Heartbeat, LampHeartbeat), (SmartEffect.Rain, LampRain), (SmartEffect.Wind, LampWind),
            (SmartEffect.Road, LampRoad), (SmartEffect.Engine, LampEngine), (SmartEffect.Gear, LampGear)];
        foreach (var (effect, lamp) in _lamps)
        {
            var opacity = Math.Round(.18 + .82 * Math.Clamp(status.Levels![(int)effect], 0, 1), 2);
            if (lamp.Opacity != opacity) lamp.Opacity = opacity;
        }
        if (SmartFitPanel.IsExpanded && Environment.TickCount64 - _meterAt >= 250) { _meterAt = Environment.TickCount64; ShowFit(status.Game, _engine.Fit(status.Game)); ShowMeter(status.Meter); }
        status = status with { Meter = null, Levels = null, Danger = status.Danger > 0 ? 1 : 0, Rate = (int)Math.Round(status.Rate * 60 / 50d) * 50 };
        if (status == _shownSmart) return;
        _shownSmart = status;
        ShowSmart(status);
    }

    private long _meterAt;
    private string _fitGame = "";

    /// <summary>What was learned about one game, and the player's own correction for it.</summary>
    private void ShowFit(string game, SmartCalibration fit)
    {
        SmartFitGame.Visibility = game.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (game.Length == 0) { _fitGame = ""; return; }
        SmartFitText.Text = Loc.T(!fit.Known ? $"دربارهٔ {game} هنوز چیزی یاد گرفته نشده است. پس از چند تیر و با بیرون رفتن از بازی ذخیره می‌شود."
            : fit.Trust >= 2 ? $"{game} با هر تیر دسته را می‌لرزاند؛ لحظهٔ تیر از همان می‌آید."
            : $"در {game} صدای تیر حدود {fit.Lag} میلی‌ثانیه پس از فشردن ماشه می‌آید.");
        SmartForget.IsEnabled = fit != new SmartCalibration();
        if (SmartCare.IsMouseCaptureWithin && _fitGame == game) return;
        _loadingSmart = true;
        _fitGame = game; SmartCare.Value = fit.Care;
        _loadingSmart = false;
    }

    private void ShowMeter(SmartMeter? meter)
    {
        static string Times((float Usual, float Slow) t, bool any) => any ? Loc.T($"معمولاً {t.Usual:0} و گاهی تا {t.Slow:0} میلی‌ثانیه") : "—";
        MeterSound.Text = meter is not { SoundAge: >= 0 } ? "—" : meter.SoundAge < 100 ? Loc.T("همین حالا") : Loc.T($"{meter.SoundAge / 1000:0.0} ثانیه پیش");
        MeterFound.Text = Times(meter?.Found ?? default, meter?.Heard > 0);
        MeterSent.Text = Times(meter?.Sent ?? default, meter?.Knocks > 0);
        MeterHeard.Text = $"{meter?.Heard ?? 0:0}"; MeterKnocks.Text = $"{meter?.Knocks ?? 0:0}";
        MeterKinds.Text = meter is not { Heard: > 0 } ? "" : Loc.T($"تیر خودتان: {meter.Own} · تیر دیگران: {meter.Others} · کنارگذاشته، چون به شلیک نمی‌خورد: {meter.Unsure}");
    }

    private void SmartCare_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_uiReady || _loadingSmart || _fitGame.Length == 0) return;
        var care = (int)e.NewValue;
        Library?.Update(_fitGame, g => g with { Fit = ((g.Fit ?? new()) with { Care = care }).Safe() });
    }

    private void SmartForget_Click(object sender, RoutedEventArgs e)
    {
        if (_fitGame.Length == 0) return;
        if (_engine != null) _engine.ForgetFit(_fitGame); else Library?.Update(_fitGame, g => g with { Fit = null });
        ShowFit(_fitGame, new());
        Notice($"آنچه دربارهٔ {_fitGame} یاد گرفته شده بود پاک شد؛ از نو یاد گرفته می‌شود.");
    }

    private void ShowSmart(SmartStatus status)
    {
        (SmartHeadline.Text, SmartDetail.Text) = status.State switch
        {
            SmartState.Paused => ("افکت‌ها متوقف‌اند", "لرزش قطع است؛ «توقف لرزش بازی و آزمایش» را خاموش کنید یا «ادامهٔ افکت‌ها» را بزنید."),
            SmartState.NoPad => ("دسته وصل نیست", "دسته را با بلوتوث یا کابل USB وصل کنید."),
            SmartState.Native => ("کنار مانده است، چون دسته در حالت بومی است", "در این حالت خود بازی هپتیک DualSense را می‌فرستد. برای بازی‌ای که از DualSense پشتیبانی نمی‌کند، حالت سازگاری را انتخاب کنید."),
            SmartState.NoHd => ("منتظر هپتیک HD", "هپتیک HD باید روشن و مسیر آن به دسته باز باشد؛ وضعیت آن در صفحهٔ هپتیک است."),
            SmartState.NoGame when status is { Game.Length: > 0, LeftOut: true } => ($"برای {status.Game} خاموش است", "این انتخاب برای همین برنامه می‌ماند؛ در برنامه‌های دیگر کار می‌کند."),
            SmartState.NoGame when status.Game.Length > 0 => ($"{status.Game} باز است، ولی جلوی صفحه نیست", "تا برنگشته‌اید به صدای آن گوش داده نمی‌شود. اگر این برنامه بازی نیست، همین‌جا کنارش بگذارید."),
            SmartState.NoGame => ("آماده؛ منتظر بازی", "بازی را اجرا کنید و جلوی صفحه نگه دارید. تریگرها از همین حالا کار می‌کنند."),
            SmartState.Excluded => ($"برای {status.Game} خاموش است", "این انتخاب برای همین برنامه می‌ماند؛ در برنامه‌های دیگر کار می‌کند."),
            SmartState.Starting => ("در حال وصل شدن به صدای بازی…", "اگر این پیام ماند، دلیلش در گزارش صفحهٔ وضعیت نوشته شده است."),
            SmartState.Listening => ($"به {status.Game} گوش می‌دهد",
                status.Danger > 0 ? "لبهٔ تصویر قرمز مانده است؛ ضربان قلب پخش می‌شود."
                : status.Driving ? "دادهٔ رسمی بازی هم می‌رسد."
                : status.Pedal ? "R2 طولانی نگه داشته می‌شود و شلیکی شنیده نمی‌شود. اگر R2 در این بازی گاز است، پروفایل «رانندگی» را انتخاب کنید."
                : status.Weapon != WeaponKind.Unknown ? status.Weapon switch
                {
                    WeaponKind.Automatic => status.Rate > 0 ? $"سلاح شما: خودکار، حدود {status.Rate} تیر در دقیقه." : "سلاح شما: خودکار.",
                    WeaponKind.Heavy => "سلاح شما: سنگین، مثل شاتگان یا تک‌تیرانداز.",
                    _ => "سلاح شما: سبک، مثل کلت.",
                }
                : status.Led ? "لحظهٔ هر تیر از لرزش خود بازی می‌آید."
                : status.Seeing ? "لبهٔ تصویر هم زیر نظر است."
                : "چراغ کنار هر جلوه نشان می‌دهد همین حالا چه شنیده شد."),
            _ => ("خاموش", "با روشن کردن آن، ماشه مثل ماشهٔ واقعی سفت می‌شود و هر تیر شما لگد خودش را دارد؛ حتی اگر بازی از DualSense پشتیبانی نکند."),
        };
        // Native mode by the player's own choice is one click away from working; a game that took the pad itself is not asked.
        var leave = status.State == SmartState.Native && NativeHapticsToggle.IsChecked == true;
        // Which program the choice is for does not depend on whether it is being listened to: whoever opens this page has
        // just left the game. Switched off, or with the pad handed to the game, there is nothing to choose.
        var program = status.Game.Length > 0 && status.State is not (SmartState.Off or SmartState.Native);
        var leftOut = status.LeftOut || status.State == SmartState.Excluded;
        _smartTarget = program ? (status.Game, leftOut) : null;
        SmartThisGame.Visibility = leave || program ? Visibility.Visible : Visibility.Collapsed;
        SmartThisGame.Content = Loc.T(leave ? "رفتن به حالت سازگاری" : leftOut ? $"برای {status.Game} روشن کن" : $"برای {status.Game} نه");
        SmartDot.SetResourceReference(Shape.FillProperty, status.State switch
        {
            SmartState.Listening => "AccentBrush", SmartState.Off => "P_78879D", _ => "P_FFB454",
        });
    }

    private const string SmartFilter = "DualSense haptic profile (*" + SmartProfileFile.Extension + ")|*" + SmartProfileFile.Extension;

    private void SmartImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = SmartFilter };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            LoadSmart(SmartProfileFile.Read(dialog.FileName));
            PushSettings();
            Notice("پروفایل هوشمند باز شد.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { Notice("این فایل پروفایل هوشمند معتبری نیست."); }
    }

    private void SmartExport_Click(object sender, RoutedEventArgs e)
    {
        var profile = CaptureSmart().Safe();
        var name = string.Concat(profile.Name.Split(System.IO.Path.GetInvalidFileNameChars())).Trim(' ', '.');
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = SmartFilter, FileName = (name.Length > 0 ? name : "haptics") + SmartProfileFile.Extension, DefaultExt = SmartProfileFile.Extension };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllBytes(dialog.FileName, SmartProfileFile.Encode(profile));
            Notice("پروفایل هوشمند ذخیره شد؛ فایل را می‌توانید برای دیگران بفرستید.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Notice("ذخیرهٔ فایل پروفایل ممکن نیست."); }
    }
}
