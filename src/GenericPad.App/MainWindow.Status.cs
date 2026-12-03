using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Interop;
using GenericPad.App.Models;
using GenericPad.App.Services;

namespace GenericPad.App;

public partial class MainWindow
{
    private void UpdateVisuals()
    {
        var preview = DateTime.UtcNow < _previewTestUntil;
        var phase = DateTime.UtcNow.TimeOfDay.TotalSeconds * 3.2;
        var display = preview ? _pad with
        {
            LeftX = Math.Sin(phase) * .78, LeftY = Math.Cos(phase) * .62,
            RightX = Math.Cos(phase * .82) * .7, RightY = Math.Sin(phase * .82) * .58,
            LeftTrigger = (Math.Sin(phase) + 1) / 2, RightTrigger = (Math.Cos(phase) + 1) / 2,
            A = true, B = true, X = true, Y = true, LeftThumb = true, RightThumb = true,
            LeftShoulder = true, RightShoulder = true, Guide = true, Touchpad = true,
            Up = true, Down = true, Left = true, Right = true, Start = true, Back = true
        } : _pad;
        ControllerView.SetState(display);
        _largePreview?.SetState(display);
        LtProgress.Value = Math.Clamp(display.LeftTrigger * 100, 0, 100);
        RtProgress.Value = Math.Clamp(display.RightTrigger * 100, 0, 100);
        LtText.Text = $"L2  {LtProgress.Value:0}%";
        RtText.Text = $"R2  {RtProgress.Value:0}%";
        StickCoordsText.Text = FormattableString.Invariant($"L {display.LeftX:+0.00;-0.00;0.00} · {display.LeftY:+0.00;-0.00;0.00}     R {display.RightX:+0.00;-0.00;0.00} · {display.RightY:+0.00;-0.00;0.00}");
        var active = display.ActiveNames();
        var signature = string.Join(",", active);
        if (signature != _lastActiveSignature)
        {
            _lastActiveSignature = signature;
            ActiveButtonsText.Text = active.Count == 0 ? "هیچ‌کدام" : string.Join("  ·  ", active);
        }
    }
    private readonly UpdateService _updates = new();

    // Each prerequisite with its state and, when missing, its official download page. Nothing is installed.
    private void RefreshPrerequisites()
    {
        PrerequisitePanel.Children.Clear();
        var missing = 0;
        foreach (var item in Prerequisites.Check())
        {
            if (!item.Installed) missing++;
            var line = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            line.Inlines.Add(new System.Windows.Documents.Run(item.Installed ? "✓ " : "✗ ") { Foreground = item.Installed ? ActiveControlBrush : WarningBrush });
            line.Inlines.Add(new System.Windows.Documents.Run(item.Name) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run($" · {item.Purpose} · {(item.Installed ? "نصب است" : "نصب نیست")} ") { Foreground = Frozen(170, 181, 200) });
            if (!item.Installed)
            {
                var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("صفحهٔ دانلود")) { NavigateUri = new Uri(item.Url), Foreground = Frozen(122, 200, 255) };
                link.RequestNavigate += (_, e) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
                line.Inlines.Add(link);
            }
            PrerequisitePanel.Children.Add(line);
        }
        UiLocalizer.Translate(PrerequisitePanel);
        // Straight after installing, show what is still missing.
        if (App.FirstRun && missing > 0) SideTabs.SelectedIndex = SideTabs.Items.Count - 1;
    }

    private async Task CheckUpdatesAsync()
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = $"نسخهٔ {UpdateService.Version} · در حال بررسی…";
        var result = await _updates.CheckAsync(_updateSource);
        UpdateStatusText.Text = $"نسخهٔ {UpdateService.Version} · {result}";
        ApplyUpdateButton.IsEnabled = _updates.ReadyVersion != null;
        CheckUpdateButton.IsEnabled = true;
        if (_updates.ReadyVersion != null) Log(result);
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync();
    private void ApplyUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updates.ReadyVersion == null) return;
        var error = _updates.RestartNow();
        if (error.Length > 0) { UpdateStatusText.Text = error; Log(error); return; }
        // Closing releases the controller as usual; the updater installs once the app has exited, then starts it.
        Close();
    }

    private static readonly int[] IdleOffMinutes = [0, 10, 15, 30, 60];
    private void PowerOff_Click(object sender, RoutedEventArgs e) => _engine?.PowerOffController();

    private static readonly string[] GameModeNames = ["خودکار", "همیشه DualSense (بومی)", "همیشه Xbox مجازی (سازگاری)"];
    private static readonly string[] GameProfileNames = ["پروفایل را تغییر نده", "پروفایل ۱", "پروفایل ۲", "پروفایل ۳", "پروفایل ۴"];

    // One card per game: its mode, its profile while it runs, what was learned, and a way to forget it.
    private void RefreshGames()
    {
        if (_engine == null) return;
        _shownTrialRequest = _engine.TrialRequest;
        var games = _engine.Games.All;
        GamesPanel.Children.Clear(); _gameBoxes.Clear();
        GamesEmptyText.Visibility = games.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var game in games)
        {
            var exe = game.Exe;
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock { Text = exe, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var forget = new Button { Content = "فراموش کن", Padding = new Thickness(8, 3, 8, 3), FontSize = 11, Background = InactiveControlBrush, ToolTip = "آنچه دربارهٔ این بازی آموخته یا انتخاب شده پاک می‌شود" };
            forget.Click += (_, _) => _engine.Games.Forget(exe);
            Grid.SetColumn(forget, 1);
            header.Children.Add(forget);
            var played = game.LastPlayed == default ? "" : $" · آخرین اجرا {game.LastPlayed:yyyy/MM/dd HH:mm}";
            var note = new TextBlock { Text = Loc.T(GamePolicy.Describe(game)) + Loc.T(played), Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 6) };
            var choices = new Grid();
            choices.ColumnDefinitions.Add(new ColumnDefinition());
            choices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            choices.ColumnDefinitions.Add(new ColumnDefinition());
            var mode = new ComboBox { ItemsSource = GameModeNames.Select(Loc.T).ToArray(), SelectedIndex = Math.Clamp(game.Mode, 0, 2), FontSize = 12 };
            AutomationProperties.SetName(mode, $"حالت {exe}");
            mode.SelectionChanged += (_, _) => { if (mode.SelectedIndex >= 0) _engine.Games.Update(exe, e => e with { Mode = mode.SelectedIndex }); };
            var profile = new ComboBox { ItemsSource = GameProfileNames.Select(Loc.T).ToArray(), SelectedIndex = Math.Clamp(game.Profile + 1, 0, ProfileSlot.Count), FontSize = 12 };
            AutomationProperties.SetName(profile, $"پروفایل {exe}");
            profile.SelectionChanged += (_, _) => { if (profile.SelectedIndex >= 0) _engine.Games.Update(exe, e => e with { Profile = profile.SelectedIndex - 1 }); };
            Grid.SetColumn(profile, 2);
            _gameBoxes.Add(mode); _gameBoxes.Add(profile);
            choices.Children.Add(mode);
            choices.Children.Add(profile);
            var body = new StackPanel();
            body.Children.Add(header); body.Children.Add(note); body.Children.Add(choices);
            // Untested and left on automatic: a trial only when asked, since an Xbox-only game has no pad during it.
            if (game is { Learned: 0, Mode: 0 })
            {
                var waiting = string.Equals(_engine.TrialRequest, exe, StringComparison.OrdinalIgnoreCase);
                var trial = new Button
                {
                    Content = waiting ? "آزمایش در انتظار اجرای بازی" : $"آزمایش با DualSense ({GamePolicy.ProbeMs / 1000} ثانیه)",
                    IsEnabled = !waiting, Padding = new Thickness(8, 4, 8, 4), FontSize = 11, Margin = new Thickness(0, 6, 0, 0),
                    ToolTip = "دفعهٔ بعد که بازی جلوی صفحه باشد (بلوتوث و حالت سازگاری)، دسته ۳۰ ثانیه به‌صورت DualSense به بازی داده می‌شود و برنامه می‌بیند بازی از آن استفاده می‌کند یا نه. بازی‌ای که فقط دستهٔ Xbox را می‌شناسد در این مدت دسته ندارد.",
                };
                trial.Click += (_, _) => { _engine.RequestTrial(exe); _gamesDirty = true; };
                body.Children.Add(trial);
            }
            GamesPanel.Children.Add(new Border
            {
                Background = Frozen(12, 20, 34), BorderBrush = Frozen(38, 53, 75), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), Child = body,
            });
        }
        UiLocalizer.Translate(GamesPanel);
    }

    private void UpdateConnectionUi(EngineStatus s)
    {
        CurrentGameText.Text = s.Game.Length > 0 ? $"بازی فعلی: {s.Game}" : "بازی‌ای در حال اجرا نیست.";
        CurrentGameNote.Text = s.GameNote.Length > 0 ? s.GameNote : s.Game.Length > 0 ? "حالت انتخابی شما (سراسری)" : "";
        var autoGame = s.AutoNative ? s.Game : "";
        if (autoGame != _autoNativeGame) { _autoNativeGame = autoGame; RefreshSettingLabels(); }
        BatteryText.Text = s.Native && s.Battery == "—" ? "در اختیار بازی" : s.Battery;
        ConnectionText.Text = s.AutoNative ? $"بومی · {s.Game}" : s.Native ? "حالت بومی" : s.Connected ? $"DualSense · {s.Transport}" : "در انتظار DualSense";
        ConnectionDot.Fill = s.Native ? Brushes.DeepSkyBlue : s.Connected ? ActiveControlBrush : Brushes.Orange;
        FpsText.Text = s.Connected ? $"{s.PollHz:0} Hz ورودی" : "آماده اتصال";
        ReportsText.Text = s.Native ? "Native DualSense" : s.VirtualConnected ? "Xbox 360 مجازی متصل" : "خروجی Xbox قطع";
        if (DateTime.UtcNow >= _noticeUntil)
            StatusText.Text = s.Native ? "بازی سازگار مستقیماً دسته را کنترل می‌کند. پس از استفاده از لرزش بلوتوث، برای حالت بومی USB را وصل کنید."
                : s.Keyboard ? "حالت کیبورد فعال است؛ با خروج از پنجره همهٔ کلیدها آزاد می‌شوند."
                : !s.Connected ? "DualSense یا DualSense Edge را وصل کنید؛ اتصال خودکار است. کنترلرهای Xbox مجازی از ورودی حذف شده‌اند."
                : s.ManualOff ? "خروجی بازی به انتخاب شما قطع است؛ پیش‌نمایش دسته همچنان فعال است."
                : s.VirtualConnected ? "آماده بازی · ورودی PS5 به Xbox تبدیل می‌شود؛ در بازی ممکن است راهنمای دکمه‌های Xbox نمایش داده شود."
                : $"دسته متصل است، خروجی بازی آماده نیست: {s.Error}";
        DiagSdl.Text = $"دسته: {(s.Connected ? s.Device : s.Native ? "واگذار به بازی" : "قطع")} · اتصال: {s.Transport}";
        DiagVirtual.Text = $"خروجی Xbox: {(s.VirtualConnected ? "Xbox 360 متصل" : "قطع")} · {s.Reports} گزارش";
        DiagRumble.Text = $"{s.Feedback} · {s.FeedbackCount} بازخورد بازی";
        DiagPerformance.Text = $"حلقه ورودی: {s.PollHz:0.0} Hz · پردازش متوسط: {s.ProcessingMs:0.000} ms\nاین زمان، تأخیر کامل دسته تا بازی نیست. پیش‌نمایش حداکثر ۳۰ فریم است.";
        CapabilityText.Text = s.Native ? "هپتیک و تریگر تطبیقی: وابسته به پشتیبانی بازی"
            : s.Connected ? $"لرزش: {(s.Rumble ? "پشتیبانی می‌شود" : "ناموجود")} · چراغ: {(s.Led ? "قابل تنظیم" : "ناموجود")}" : "قابلیت‌های دسته پس از اتصال نمایش داده می‌شوند.";
        VirtualToggleButton.Content = s.ManualOff ? "وصل خروجی بازی" : "قطع خروجی بازی";
        VirtualToggleButton.IsEnabled = (s.Connected || s.Keyboard) && !s.Native;
        AdaptiveTriggerBox.IsEnabled = s.Connected && !s.Native;
        CustomTriggerPanel.IsEnabled = s.Connected && !s.Native;
        LightbarBox.IsEnabled = s.Connected && s.Led && !s.Native;
        RumbleTestButton.IsEnabled = s.Connected && s.Rumble && !s.Native;
        CalibrateButton.IsEnabled = s.Connected && !s.Native && _calibrationUntil == default;
        UpdateBridge(s.Bridge);
        var devices = s.Devices ?? [];
        var signature = string.Join("|", devices.Select(d => $"{d.Id}:{d.Name}")) + $"/{s.SelectedId}/{s.Native}";
        if (signature != _deviceSignature)
        {
            _deviceSignature = signature; _refreshingDevices = true;
            DeviceBox.ItemsSource = devices;
            DeviceBox.DisplayMemberPath = "Name";
            DeviceBox.SelectedValuePath = "Id";
            DeviceBox.SelectedValue = s.SelectedId;
            DeviceBox.IsEnabled = devices.Length > 1 && !s.Native;
            _refreshingDevices = false;
        }
        DeviceHint.Text = s.Native ? "برای انتخاب دسته، حالت بومی را خاموش کنید." : devices.Length == 0 ? "دسته‌ای پیدا نشد؛ USB یا Bluetooth را بررسی کنید." : $"{devices.Length} دستهٔ PS5 شناسایی شد";
    }

    private void UpdateHaptics(HapticReport? r, EngineStatus s, ControllerAudioStatus? audio)
    {
        if (r == null) return;
        // Audio peaks are linear amplitude; the square root keeps light textures visible. Without the USB
        // endpoint (Bluetooth) the meters show what the HD lane sends instead.
        var usbMeter = r.Endpoint?.HasHapticChannels == true;
        HapticLeftMeter.Value = Math.Sqrt(Math.Clamp(usbMeter ? r.PeakLeft : audio?.PeakLeft ?? 0, 0, 1)) * 100;
        HapticRightMeter.Value = Math.Sqrt(Math.Clamp(usbMeter ? r.PeakRight : audio?.PeakRight ?? 0, 0, 1)) * 100;
        var e = r.Endpoint;
        var signature = $"{e}|{r.Game}|{r.GameFromAudio}|{r.MonoAudio}|{string.Join(",", r.Conflicts ?? [])}|{r.Steam}|{r.Error}|{s.Transport}|{s.Native}";
        if (signature == _hapticSignature) return;
        _hapticSignature = signature;
        var advice = new List<string>();
        string headline, detail;
        Brush dot;
        if (e == null || !e.IsActive && !e.IsDisabled)
        {
            dot = WarningBrush;
            headline = "کانال هپتیک در دسترس نیست";
            detail = s.Transport == "Bluetooth"
                ? "دسته با بلوتوث وصل است. هپتیک بومی بازی‌های PC فقط از راه USB می‌رسد؛ روی بلوتوث «هپتیک HD» برنامه، لرزش و صدای بازی را به هپتیک دسته تبدیل می‌کند."
                : "DualSense را با کابل USB داده (ترجیحاً مستقیم به پورت کیس یا لپ‌تاپ) وصل کنید تا کانال صوتی هپتیک ساخته شود. هپتیک بومی روی بلوتوث کار نمی‌کند.";
        }
        else if (e.IsDisabled)
        {
            dot = ErrorBrush;
            headline = "صدای DualSense در ویندوز غیرفعال است";
            detail = "بدون آن بازی هپتیک نمی‌فرستد: Settings › System › Sound › More sound settings › Playback › روی دسته راست‌کلیک › Enable.";
        }
        else if (e.Channels < 4)
        {
            dot = WarningBrush;
            headline = $"دستگاه صوتی دسته فقط {e.Channels} کانال دارد";
            detail = "هپتیک روی کانال ۳ و ۴ است. در More sound settings › Playback › دسته › Configure حالت Quadraphonic را انتخاب کنید.";
        }
        else
        {
            dot = e.Muted ? ErrorBrush : e.Haptic < .5f || e.StereoSpeakerSetup ? WarningBrush : ActiveControlBrush;
            headline = e.Muted ? "صدای دسته بی‌صداست؛ هپتیک بازی هم قطع می‌شود" : "کانال هپتیک آماده است؛ اتصال USB با ۴ کانال";
            detail = $"هپتیک {e.Haptic * 100:0}٪ · بلندگوی دسته {e.Speaker * 100:0}٪";
            if (e.Muted) advice.Add("صدای دسته را در ویندوز باز کنید یا «تنظیم شدت هپتیک» را روشن کنید تا برنامه آن را باز کند.");
            else if (e.Haptic < .5f) advice.Add($"کانال هپتیک روی {e.Haptic * 100:0}٪ است و ضعیف حس می‌شود؛ با «تنظیم شدت هپتیک» آن را بالا ببرید.");
            if (e.StereoSpeakerSetup) advice.Add("پیکربندی بلندگوی دسته استریو است؛ در Playback › دسته › Configure حالت Quadraphonic را انتخاب کنید.");
            if (e.IsDefault) advice.Add("DualSense خروجی پیش‌فرض ویندوز است؛ همهٔ صدای بازی از بلندگوی دسته پخش می‌شود و تشخیص بازی از روی صدا خاموش است. هدفون یا اسپیکر را پیش‌فرض کنید.");
        }
        if (r.Game.Length > 0)
            detail += r.GameFromAudio ? $"\n{r.Game} در حال فرستادن هپتیک به دسته است." : $"\n{r.Game} اجرا شده است (فهرست بازی‌های سازگار).";
        if (r.MonoAudio) advice.Add("Mono audio ویندوز روشن است و کانال‌های هپتیک را با صدا یکی می‌کند: Settings › Accessibility › Audio › Mono audio را خاموش کنید.");
        var conflicts = (r.Conflicts ?? []).ToList();
        if (BridgeToggle.IsChecked == true && conflicts.Remove("HidHide"))
            advice.Add("HidHide دستهٔ بلوتوث را از بازی پنهان می‌کند، که برای DualSense مجازی لازم است؛ GenericPad.exe باید در فهرست Applications آن باشد.");
        if (conflicts.Count > 0)
            advice.Add($"{string.Join("، ", conflicts)} روی سیستم است؛ اگر DualSense را پنهان یا مجازی کند، بازی دستهٔ واقعی را نمی‌بیند و هپتیک نمی‌فرستد.");
        if (r.Steam && (s.Native || r.Game.Length > 0))
            advice.Add("در بازی‌های Steam اگر هپتیک نبود: Properties › Controller › Disable Steam Input برای همان بازی.");
        if (r.Error.Length > 0) advice.Add($"خطای بررسی صدا: {r.Error}");
        HapticDot.Fill = dot;
        HapticHeadline.Text = headline;
        HapticDetail.Text = detail;
        HapticAdvice.Text = string.Join("\n", advice.Select(a => "• " + a));
        HapticAdvice.Visibility = advice.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DiagHaptics.Text = e == null ? "هپتیک: دستگاه صوتی DualSense پیدا نشد (USB لازم است)"
            : $"هپتیک: {e.Name} · {(e.IsActive ? $"{e.Channels} کانال" : e.IsDisabled ? "غیرفعال" : "قطع")}{(r.Game.Length > 0 ? $" · بازی: {r.Game}" : "")}";
    }

    private void HidHideFix_Click(object sender, RoutedEventArgs e) => _engine?.FixHidHide();

    private void UpdateBridge(BridgeStatus? b)
    {
        b ??= new();
        BridgeStatusText.Text = b.State switch
        {
            BridgeState.Running when b.GameAudioPackets > 0 || b.OutputReports > 0 =>
                $"فعال · بازی به DualSense مجازی وصل است · فرمان‌های بازی: {b.OutputReports}{DriveSummary(b.Drive)} · ارسال بلوتوث: {b.HapticPackets} بسته{(b.Speaker ? " · بلندگو فعال" : "")}{(b.Underruns > 0 ? $" · {b.Underruns} وقفه" : "")}",
            BridgeState.Running => $"فعال · {b.Detail} (ورودی: {b.InputReports} گزارش)",
            BridgeState.Off => BridgeToggle.IsChecked == true ? "آماده · با روشن شدن حالت بومی (دستی یا با اجرای بازی) ساخته می‌شود." : "خاموش · در حالت بومی، بازی دستهٔ بلوتوث را مستقیم می‌بیند (بدون هپتیک).",
            _ => b.Detail,
        };
        var warning = b.HidHide switch
        {
            HidHideState.PadVisible => "دستهٔ بلوتوث فعلی در HidHide پنهان نیست (مثلاً بعد از pair دوباره). بازی آن را هم می‌بیند و ممکن است به‌جای دستهٔ مجازی آن را بگیرد؛ آن‌وقت فقط لرزش ساده دارید.",
            HidHideState.CloakOff => "پنهان‌سازی HidHide خاموش است؛ بازی دستهٔ بلوتوث را هم می‌بیند و ممکن است آن را بگیرد.",
            HidHideState.AppNotAllowed => "GenericPad در فهرست برنامه‌های مجاز HidHide نیست؛ اگر دسته پنهان باشد، GenericPad هم آن را نمی‌بیند.",
            HidHideState.NotInstalled when b.State != BridgeState.Off => "HidHide نصب نیست؛ بازی دستهٔ بلوتوث را هم می‌بیند و ممکن است آن را به‌جای دستهٔ مجازی بگیرد.",
            _ => "",
        };
        HidHideWarning.Text = warning;
        HidHideWarning.Visibility = warning.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HidHideFixButton.Visibility = b.HidHide is HidHideState.PadVisible or HidHideState.CloakOff or HidHideState.AppNotAllowed ? Visibility.Visible : Visibility.Collapsed;
        BridgeStatusText.Foreground = b.State switch
        {
            BridgeState.Running => ActiveControlBrush,
            BridgeState.Failed or BridgeState.NeedsUsbIp => WarningBrush,
            _ => (Brush)FindResource("MutedBrush"),
        };
    }

    /// <summary>What the game authored so far: its haptics, triggers and speaker, or plain rumble played as haptics.</summary>
    private static string DriveSummary(GameDrive? d)
    {
        if (d == null) return "";
        var parts = new List<string>();
        if (d.HapticMs > 0) parts.Add($"هپتیک بازی {d.HapticMs / 1000d:0.0} ث");
        if (d.TriggerEffects > 0) parts.Add($"افکت تریگر {d.TriggerEffects}");
        if (d.SpeakerMs > 0) parts.Add($"بلندگو {d.SpeakerMs / 1000d:0.0} ث");
        if (d.SynthRumbleMs > 0) parts.Add($"لرزش بازی ← هپتیک {d.SynthRumbleMs / 1000d:0.0} ث");
        else if (d.RumbleCommands > 0) parts.Add($"فرمان لرزش ساده {d.RumbleCommands}");
        return parts.Count == 0 ? "" : " · " + string.Join(" · ", parts);
    }

    private void UpdateHd(ControllerAudioStatus? a, EngineStatus s)
    {
        a ??= new();
        var on = HdHapticsToggle.IsChecked == true;
        var b = s.Bridge;
        var bridgeOn = s.Native && b?.State == BridgeState.Running;
        var key = new HdKey(a.Transport, a.Ready, a.Streaming, a.Error, a.WriteErrors, s.Connected, s.Native, s.Transport,
            s.HdRumble, on, (int)(a.PacketsPerSecond / 5), b?.State ?? BridgeState.Off,
            bridgeOn ? b!.Source : FeedbackSource.Waiting, bridgeOn ? b!.DisplayQueueDelay : null,
            bridgeOn ? b!.Dropped : 0, bridgeOn ? b!.Underruns : 0);
        if (key == _hdKey) return;
        _hdKey = key;
        Brush dot;
        string headline, detail;
        if (bridgeOn)
        {
            // Native over Bluetooth: say where the feeling comes from and how fresh it is, so a weak feeling
            // can be told apart: from the game, from the conversion, or from the link.
            dot = Brushes.DeepSkyBlue;
            headline = b!.Source switch
            {
                FeedbackSource.GameHaptics => "هپتیک خود بازی",
                FeedbackSource.ConvertedRumble => "لرزش بازی، تبدیل‌شده به هپتیک",
                FeedbackSource.PlainRumble => "لرزش سادهٔ بازی (موتور شبیه‌سازی دسته)",
                _ => "در انتظار سیگنال بازی",
            };
            var parts = new List<string>();
            if (b.DisplayQueueDelay is not null)
                parts.Add("زمان انتظار بسته‌های هپتیک در صف نرم‌افزاری بلوتوث");
            else if (b.Source == FeedbackSource.GameHaptics)
                parts.Add("در انتظار نخستین اندازه‌گیری صف هپتیک بازی");
            else if (b.Source == FeedbackSource.ConvertedRumble)
                parts.Add("موج از شدت لرزش بازی در لحظهٔ ارسال ساخته می‌شود.");
            else parts.Add("دسته در اختیار بازی است؛ هر هپتیک یا لرزشی که بفرستد همین‌جا نشان داده می‌شود.");
            if (b.Dropped > 0) parts.Add($"{b.Dropped} بسته برای تازه ماندن حذف شد");
            if (b.Underruns > 0) parts.Add($"{b.Underruns} وقفه");
            detail = string.Join(" · ", parts);
        }
        else if (s.Native)
        {
            dot = Brushes.DeepSkyBlue;
            headline = "دسته در اختیار بازی است";
            detail = "هپتیک طراحی‌شدهٔ بازی مستقیم به دسته می‌رسد؛ هپتیک HD برنامه تا بستن بازی خاموش است.";
        }
        else if (!s.Connected)
        {
            dot = WarningBrush;
            headline = "در انتظار DualSense…";
            detail = "با بلوتوث یا USB وصل کنید؛ هپتیک HD روی هر دو کار می‌کند.";
        }
        else if (!on)
        {
            dot = WarningBrush;
            headline = "هپتیک HD خاموش است";
            detail = "لرزش بازی با لرزش استاندارد دسته پخش می‌شود.";
        }
        else if (!a.Ready)
        {
            dot = s.Transport == "USB" ? WarningBrush : ErrorBrush;
            headline = "مسیر هپتیک HD آماده نیست";
            detail = a.Error.Length > 0 ? a.Error
                : s.Transport == "USB" ? "دستگاه صوتی ۴ کاناله DualSense پیدا نشد؛ وضعیت کانال هپتیک را در پایین ببینید. تا آن موقع لرزش استاندارد فعال است."
                : "در حال آماده‌سازی…";
        }
        else
        {
            dot = ActiveControlBrush;
            headline = a.Transport.StartsWith("Bluetooth") ? "هپتیک HD روی بلوتوث فعال است، بدون USB" : "هپتیک HD روی USB فعال است";
            var parts = new List<string>
            {
                a.Streaming ? $"بازی در حال لرزاندن دسته است · {a.PacketsPerSecond:0} بسته در ثانیه" : "آماده · فقط با فرمان لرزش بازی فعال می‌شود",
                s.HdRumble ? "لرزش بازی ← هپتیک" : "لرزش بازی ← لرزش استاندارد",
            };
            if (a.WriteErrors > 0) parts.Add($"{a.WriteErrors} ارسال ناموفق");
            detail = string.Join(" · ", parts);
        }
        QueueMetrics.Visibility = key.QueueDelay is null ? Visibility.Collapsed : Visibility.Visible;
        if (key.QueueDelay is { } measured)
        {
            MedianDelayText.Text = $"{measured.MedianMs} ms";
            P95DelayText.Text = $"{measured.P95Ms} ms";
        }
        HdDot.Fill = dot;
        HdHeadline.Text = headline;
        HdDetail.Text = detail;
        HdTestButton.IsEnabled = a.Ready && !s.Native;
        SweepButton.IsEnabled = a.Ready && !s.Native;
    }

    private void UpdateGyro(GyroState state)
    {
        if (state == _lastGyro) return;
        _lastGyro = state;
        var activation = GyroActivationBox.SelectedIndex switch { 1 => "همیشه روشن", 2 => "با L2 خاموش می‌شود", _ => "با نگه‌داشتن L2" };
        GyroStatusText.Text = state switch
        {
            GyroState.Active => $"فعال · چرخش دسته، استیک راست را حرکت می‌دهد ({activation})",
            GyroState.Waiting => GyroActivationBox.SelectedIndex == 0 ? "آماده · L2 را نگه دارید تا ژیرو فعال شود" : $"آماده · {activation}",
            GyroState.Calibrating => "در حال کالیبراسیون… دسته را تکان ندهید",
            GyroState.NoSensor => "این دسته ژیروسکوپ گزارش نمی‌کند",
            _ => GyroToggle.IsChecked == true ? "در انتظار DualSense در حالت سازگاری" : "خاموش",
        };
        GyroStatusText.Foreground = state == GyroState.Active ? ActiveControlBrush : state == GyroState.NoSensor ? WarningBrush : (Brush)FindResource("MutedBrush");
        GyroCalibrateButton.IsEnabled = state is GyroState.Active or GyroState.Waiting;
    }
}
