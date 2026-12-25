using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>For those who are new here: a short guide that can be skipped and shown again, and a view with less in it.</summary>
public partial class MainWindow
{
    // ---- Simple view. It hides, and changes nothing: what is hidden goes on working as it was set.
    // Accuracy, gyroscope and studio, in the order of the menu.
    private static readonly int[] FullPages = [1, 2, 4];
    private List<Expander>? _advanced;

    private void ViewMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_uiReady) return;
        ApplyView();
        PushSettings();
    }

    private void ApplyView()
    {
        _advanced ??= [.. Sections(SideTabs).Where(s => s.Tag as string == "advanced")];
        var simple = ViewSimple.IsChecked == true;
        foreach (var section in _advanced) section.Visibility = simple ? Visibility.Collapsed : Visibility.Visible;
        for (var i = 0; i < Navigation.Items.Count; i++)
            // The search can still lead to a hidden page; it then stays in the menu while it is open.
            ((ListBoxItem)Navigation.Items[i]).Visibility = simple && FullPages.Contains(i) && SideTabs.SelectedIndex != i ? Visibility.Collapsed : Visibility.Visible;
        string[] on = [.. new[] { (GyroToggle, "ژیروسکوپ"), (DsuToggle, "سرور حرکت DSU"), (KeyboardToggle, "ورودی کیبورد"), (GameAudioToggle, "بافت صدای بازی") }
            .Where(x => x.Item1.IsChecked == true).Select(x => Loc.T(x.Item2))];
        ViewHint.Text = Loc.T(simple ? "دقت، ژیروسکوپ، استودیو و بخش‌های پیشرفته پنهان‌اند. هیچ تنظیمی عوض نشده است و همه مثل قبل کار می‌کنند." : "همهٔ صفحه‌ها و بخش‌ها دیده می‌شوند.")
            + (simple && on.Length > 0 ? " " + Loc.T($"پنهان ولی روشن: {string.Join(Loc.English ? ", " : "، ", on)}.") : "");

        static IEnumerable<Expander> Sections(DependencyObject from)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
            {
                if (child is Expander section) yield return section;
                foreach (var inner in Sections(child)) yield return inner;
            }
        }
    }

    /// <summary>In a narrow window the menu is a row of signs: each says what it is, to the mouse, the keyboard and a screen reader.</summary>
    private void DescribeMenu()
    {
        for (var i = 0; i < Navigation.Items.Count; i++)
        {
            var item = (ListBoxItem)Navigation.Items[i];
            var (name, about) = (Loc.T(item.Content.ToString() ?? ""), Loc.T(PageHints[i]));
            item.ToolTip = $"{name}\n{about}";
            AutomationProperties.SetName(item, name); AutomationProperties.SetHelpText(item, about);
        }
    }

    // ---- Guide.
    private sealed record GuideCard(string Title, string Text, string Action, int Page);
    private static readonly GuideCard[] Guide =
    [
        new("دسته را وصل کنید", "کابل USB را بزنید، یا برای بلوتوث دکمه‌های Create و PS را با هم نگه دارید تا چراغ تند چشمک بزند و دسته را در تنظیمات بلوتوث ویندوز اضافه کنید.", "صفحهٔ کنترل", 0),
        new("بازی دسته را چطور می‌بیند", "بازی‌هایی که DualSense را نمی‌شناسند یک دستهٔ Xbox 360 یا DualShock 4 می‌بینند؛ این کار ViGEmBus می‌خواهد. بازی‌هایی که DualSense را می‌شناسند در حالت بومی همهٔ جلوه‌های خودشان را دارند. برنامه برای هر بازی خودش انتخاب می‌کند و در صفحهٔ «بازی‌ها» می‌توانید عوضش کنید.", "دیدن پیش‌نیازها", 10),
        new("استیک‌ها را یک بار بسنجید", "هر دو استیک را رها کنید تا برنامه کمترین ددزون لازم را اندازه بگیرد. با یک بار، حرکت ناخواسته از بین می‌رود و استیک دقیق می‌ماند.", "شروع کالیبراسیون", 1),
        new("لرزش را حس کنید", "صفحهٔ «هپتیک» یک آزمایش کوتاه دارد. برای بازی‌هایی که DualSense را نمی‌شناسند، «هپتیک هوشمند» از صدای بازی و فشردن ماشه ضربهٔ شلیک می‌سازد. Esc همیشه همهٔ افکت‌ها را قطع می‌کند.", "صفحهٔ هپتیک", 3),
        new("کمتر ببینید", "اگر دقت، ژیروسکوپ، استودیو و تنظیم‌های پیشرفته را لازم ندارید، نمای ساده آن‌ها را پنهان می‌کند. هیچ تنظیمی عوض نمی‌شود و از صفحهٔ «ابزارها» برمی‌گردند.", "نمای ساده", 9),
    ];
    private int _guideAt;
    private IInputElement? _guideFrom;

    private void Welcome_Click(object sender, RoutedEventArgs e)
    {
        _guideFrom = Keyboard.FocusedElement;
        GuideLayer.Visibility = Visibility.Visible;
        ShowGuide(0);
        GuideNext.Focus();
    }

    private void ShowGuide(int step)
    {
        _guideAt = Math.Clamp(step, 0, Guide.Length - 1);
        var card = Guide[_guideAt];
        GuideStep.Text = Loc.T($"راهنمای شروع، {_guideAt + 1} از {Guide.Length}");
        GuideTitle.Text = Loc.T(card.Title); GuideText.Text = Loc.T(card.Text);
        GuideAction.Content = Loc.T(_guideAt == Guide.Length - 1 && ViewSimple.IsChecked == true ? "نمایش همه‌چیز" : card.Action);
        GuideBack.IsEnabled = _guideAt > 0;
        GuideNext.Content = Loc.T(_guideAt == Guide.Length - 1 ? "پایان" : "بعدی");
        GuideSkip.Visibility = _guideAt == Guide.Length - 1 ? Visibility.Hidden : Visibility.Visible;
        AutomationProperties.SetName(GuideLayer, GuideTitle.Text);
        GuideNow(_engine?.Frame.Status ?? new());
    }

    /// <summary>What is already done, as it changes.</summary>
    private void GuideNow(EngineStatus s)
    {
        GuideState.Text = _guideAt switch
        {
            0 => Loc.T(s.Connected || s.BluetoothNative ? $"✓ وصل است: {(s.Transport.Length > 0 && s.Connected ? $"DualSense · {s.Transport}" : "DualSense")}" : "هنوز دسته‌ای دیده نشده است."),
            1 => Loc.T(s.VirtualConnected ? $"✓ خروجی آماده است: {s.OutputName}" : "خروجی مجازی پس از وصل شدن دسته ساخته می‌شود."),
            _ => "",
        };
        GuideState.Visibility = GuideState.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void GuideNext_Click(object sender, RoutedEventArgs e) { if (_guideAt == Guide.Length - 1) CloseGuide(); else ShowGuide(_guideAt + 1); }
    private void GuideBack_Click(object sender, RoutedEventArgs e) { ShowGuide(_guideAt - 1); if (_guideAt == 0) GuideNext.Focus(); }
    private void GuideSkip_Click(object sender, RoutedEventArgs e) => CloseGuide();
    private void Guide_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        CloseGuide();
        e.Handled = true;
    }

    private void GuideAction_Click(object sender, RoutedEventArgs e)
    {
        if (_guideAt == Guide.Length - 1)
        {
            (ViewSimple.IsChecked == true ? ViewFull : ViewSimple).IsChecked = true;
            ShowGuide(_guideAt);
            return;
        }
        var step = _guideAt;
        CloseGuide();
        if (step == 2) StartGuide_Click(sender, e); else SideTabs.SelectedIndex = Guide[step].Page;
    }

    private void CloseGuide()
    {
        GuideLayer.Visibility = Visibility.Collapsed;
        (_guideFrom as UIElement ?? Navigation).Focus();
        _guideFrom = null;
    }
}
