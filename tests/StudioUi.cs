using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

public partial class MainWindow
{
    // The picture itself has to change, not only the numbers behind it.
    private bool ModelChanges()
    {
        byte[] Look(PadState pad) { Model.Display(pad); Model.Finish(); return Model.Seen(); }
        byte[] rest=Look(new()), pressed=Look(new(){ A=true, RightTrigger=1 }), again=Look(new());
        return rest.Length>1000 && !rest.AsSpan().SequenceEqual(pressed) && rest.AsSpan().SequenceEqual(again);
    }

    // The graphics driver goes away while the controller is on screen.
    private void AuditDriver(string lang,Action<bool,string> check)
    {
        var pressed=new PadState { A=true, LeftX=.6, RightTrigger=.7 };
        byte[] Look() { Model.Display(pressed); Model.Finish(); return Model.Seen(); }
        void Fail(int times,int code) { var left=times; Controls.Pad.PadStudio.Trouble=()=>{ if (left-->0) throw new Controls.Pad.Direct3D.Failure("Test",code); }; }
        try
        {
            var before=Look(); var hardware=Controls.Pad.PadStudio.Adapter;
            Fail(1,unchecked((int)0x887A0005));
            check(before.AsSpan().SequenceEqual(Look()) && Controls.Pad.PadStudio.Adapter==hardware,lang+" the same picture is back after the graphics device was lost");
            Fail(2,unchecked((int)0x80004005));
            var soft=Look();
            check(Controls.Pad.PadStudio.Adapter=="software" && soft.Length>1000 && soft.Any(b=>b!=0) && !Controls.Pad.PadStudio.Broken,lang+" a driver that keeps failing is replaced by software drawing");
            Fail(1,unchecked((int)0x887A0007));
            check(before.AsSpan().SequenceEqual(Look()) && Controls.Pad.PadStudio.Adapter==hardware,lang+" the graphics chip draws again when it can");
            // Everything that moves it still does.
            Model.Set(10,5); var tilted=Look(); Model.Set(0,0);
            var light=Model.LightColor; Model.SetLight(Colors.OrangeRed); var red=Look(); Model.SetLight(light);
            check(!tilted.AsSpan().SequenceEqual(before) && !red.AsSpan().SequenceEqual(before) && Look().AsSpan().SequenceEqual(before),lang+" input, tilt and light work as before after coming back");
        }
        finally { Controls.Pad.PadStudio.Trouble=null; Model.Display(new()); }
        foreach (var (quality,rate) in new[]{(1,1),(2,2),(0,0)})
        {
            ModelQualityBox.SelectedIndex=quality; ModelRateBox.SelectedIndex=rate; ShowModelInfo();
            check(CaptureSettings() is var s && s.ModelQuality==quality && s.ModelRate==rate*30 && ModelInfo.Text.Length>0 && (lang!="en" || !Loc.HasPersian(ModelInfo.Text)),lang+$" 3D quality {quality} and rate {rate*30} are kept and explained");
        }
    }

    // Two games, one window: what the button and the switch change, and for whom.
    private void AuditGames(string lang,Action<bool,string> check)
    {
        var file=Path.Combine(Path.GetTempPath(),"dss-ui-"+Guid.NewGuid().ToString("N"),"games.json");
        Library=new GameLibrary(file);
        try
        {
            foreach (var exe in new[]{"GameA","GameB"}) Library.Update(exe,g=>g with { LastPlayed=DateTime.Now });
            bool Out(string exe)=>Library.Get(exe) is { NoSmart: true };
            SmartStatus Behind(string exe)=>new(SmartState.NoGame,exe,LeftOut:Out(exe));
            string Says()=>SmartThisGame.Content.ToString()!;
            ShowSmart(new(SmartState.Listening,"GameA"));
            ShowSmart(Behind("GameA"));
            check(SmartThisGame.Visibility==Visibility.Visible && Says().Contains("GameA") && SmartHeadline.Text.Contains("GameA") && (lang!="en" || !Loc.HasPersian(Says()+SmartHeadline.Text+SmartDetail.Text)),lang+" a game behind this window still has its button, with its name");
            SmartThisGame_Click(this,new());
            check(Out("GameA") && !Out("GameB"),lang+" the button leaves out the game it names, and only that");
            ShowSmart(Behind("GameA"));
            check(SmartThisGame.Visibility==Visibility.Visible && Says()==(lang=="en"?"Turn on for GameA":"برای GameA روشن کن"),lang+" a game left out can be let in again from here");
            SmartThisGame_Click(this,new());
            check(!Out("GameA"),lang+" let in again");
            // B comes to the front after the button was drawn for A.
            ShowSmart(Behind("GameA"));_shownSmart=new(SmartState.Listening,"GameB");
            SmartThisGame_Click(this,new());
            check(Out("GameA") && !Out("GameB"),lang+" a quick change of games never changes the wrong one");
            ShowSmart(new(SmartState.NoGame));
            check(SmartThisGame.Visibility==Visibility.Collapsed,lang+" no game, no button");
            Navigation.SelectedIndex=8;
            RefreshGames();
            ToggleButton Switch(string exe)=>_cards[exe].Smart;
            void Press(string exe){Switch(exe).IsChecked=Switch(exe).IsChecked!=true;Switch(exe).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));RefreshGames();}
            check(Switch("GameA").IsChecked==false && Switch("GameB").IsChecked==true,lang+" the games page shows the choice of each game");
            var label=Switch("GameA").Content.ToString()!+System.Windows.Automation.AutomationProperties.GetName(Switch("GameA"))+Switch("GameA").ToolTip;
            check(label.Contains("GameA") && (lang!="en" || !Loc.HasPersian(label)),lang+" the switch says what it is, in this language");
            Press("GameB");Press("GameA");
            check(!Out("GameA") && Out("GameB") && Switch("GameB").IsChecked==false && Switch("GameA").IsChecked==true,lang+" the switch works both ways");
            Library.Flush();
            using var reopened=new GameLibrary(file);
            check(reopened.Get("GameB") is { NoSmart: true } && reopened.Get("GameA") is { NoSmart: false },lang+" the choice is still there after a restart");
        }
        finally { Library.Dispose();Library=null;Directory.Delete(Path.GetDirectoryName(file)!,true); }
        RefreshGames();
        ShowSmart(new(SmartState.Off));
    }

    public void Audit(string lang,string path)
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }
        Left=Top=0;
        var root=(FrameworkElement)Content;
        void Draw(string name,int width=1340,int height=780,int scale=1)
        {
            var size=new Size(width,height);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            if (path.Length==0) return;
            // Drawn on their own thread otherwise; a picture waits for them.
            Controls.TiltView.Sharper=scale;
            if (Model.Visibility==Visibility.Visible) Model.Finish();
            if (Tilt.ActualWidth>0) Tilt.Finish();
            root.UpdateLayout();
            var img=new RenderTargetBitmap(width*scale,height*scale,96*scale,96*scale,PixelFormats.Pbgra32);
            img.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var f=File.Create(Path.Combine(path,lang+name+".png"));enc.Save(f);
        }
        // Use physical screen coordinates, since Left/Right in a mirrored template are logical.
        var screen = new Grid { Width=440, Height=112, Background=Shell.Background, FlowDirection=FlowDirection.LeftToRight };
        var rows = new StackPanel { FlowDirection=FlowDirection, Margin=new Thickness(10) };
        screen.Children.Add(rows);
        var switches = new[] { AutoNativeToggle, BridgeToggle }.Select(source => new ToggleButton
        {
            Style=source.Style, Content=source.Content, Margin=new Thickness(0,3,0,3)
        }).ToArray();
        foreach (var button in switches) rows.Children.Add(button);
        foreach (var enabled in new[]{true,false})
        {
            switches[0].IsChecked=enabled;
            switches[1].IsChecked=!enabled;
            screen.Measure(new Size(440,112));
            screen.Arrange(new Rect(0,0,440,112));
            screen.UpdateLayout();
            foreach (var button in switches)
            {
                double Center(string name)
                {
                    var part=(FrameworkElement)button.Template.FindName(name,button);
                    return part.TranslatePoint(new Point(part.ActualWidth/2,part.ActualHeight/2),screen).X;
                }
                var track=Center("ToggleLamp");
                var offset=Center("ToggleDot")-track;
                Check(lang=="fa" ? track<80 : track>360,lang+" switch follows row direction");
                Check(button.IsChecked==true ? offset>4 : offset< -4,lang+" physical switch position for checked="+button.IsChecked);
            }
            if (enabled && path.Length>0)
            {
                var img = new RenderTargetBitmap(880,224,192,192,PixelFormats.Pbgra32);
                img.Render(screen);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(img));
                using var f = File.Create(Path.Combine(path,lang+"-switches.png")); enc.Save(f);
            }
        }
        UpdateVisuals(); UpdateHd(new(),new());
        Draw("home");
        if (path.Length != 0)
        {
            Navigation.SelectedIndex=5; Draw("-smart-off",1540,900,2);
            SmartSwitch.IsChecked=true;
            ShowSmart(new(SmartState.Listening,"ExampleGame"));
            LampShot.Opacity=1; LampRain.Opacity=.6;
            Draw("-smart-on",1540,900,2);
            Draw("-smart-narrow",930,700,2);
            foreach (var part in ((StackPanel)((ScrollViewer)SideTabs.SelectedContent).Content).Children.OfType<Expander>()) part.IsExpanded=true;
            SmartTriggerBox.SelectedIndex=2;
            Draw("-smart-more",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToVerticalOffset(690); Draw("-smart-more1",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToVerticalOffset(1330); Draw("-smart-more3",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToEnd(); Draw("-smart-more2",1540,900,2);
            ((ScrollViewer)SideTabs.SelectedContent).ScrollToTop(); SmartTriggerBox.SelectedIndex=1;
            SmartSwitch.IsChecked=false;
        }
        for(int page=0;page<11;page++)
        {
            Navigation.SelectedIndex=page;
            if(page==6)AdaptiveTriggerBox.SelectedIndex=4;
            Draw(page.ToString());
            if (page==10) foreach (var (width,height) in new[]{(1340,780),(1232,736),(980,590),(790,520)})
            {
                // A low window makes the items lower; it never hides one.
                Draw("-menu"+height,width,height);
                var items=Navigation.Items.Cast<ListBoxItem>().ToArray();
                var seen=items.All(i=>{ var top=i.TranslatePoint(new Point(),Navigation).Y; return top>=0 && i.ActualHeight>=20 && top+i.ActualHeight<=Navigation.ActualHeight+.5; });
                Check(seen && Rail.TranslatePoint(new Point(0,Rail.ActualHeight),root).Y<=height,lang+$" every page in the menu at {width}x{height}, {items[0].ActualHeight:0} high");
            }
            Check(SideTabs.SelectedIndex==page && SideTabs.SelectedContent is ScrollViewer { ActualHeight: > 240 },lang+" page "+page);
        }
        // What scrolls out of a page fades at that edge, and only there.
        {
            Navigation.SelectedIndex=0; root.Measure(new Size(1232,736)); root.Arrange(new Rect(0,0,1232,736)); root.UpdateLayout();
            var scroll=(ScrollViewer)SideTabs.SelectedContent;
            (double Top,double Bottom) Fades() { root.UpdateLayout(); FadeEdges(); return (((Border)SideTabs.Template.FindName("FadeTop",SideTabs)).Opacity,((Border)SideTabs.Template.FindName("FadeBottom",SideTabs)).Opacity); }
            scroll.ScrollToTop(); var first=Fades(); scroll.ScrollToVerticalOffset(scroll.ScrollableHeight/2); var middle=Fades(); scroll.ScrollToEnd(); var last=Fades(); scroll.ScrollToTop(); root.UpdateLayout();
            Check(scroll.ScrollableHeight>60 && first==(0d,1d) && middle==(1d,1d) && last==(1d,0d),lang+" a page fades only at the edge it goes on beyond");
        }
        _noticeUntil=default; UpdateConnectionUi(new(Connected:true,Battery:"82٪",Second:true));
        Check(StatusText.Text.EndsWith(lang=="en"?"not ready.":"آماده نیست.") && BatteryText.FlowDirection==FlowDirection.LeftToRight && SecondaryStatus.Visibility==Visibility.Visible,lang+" no reason, no colon; the second player is named while there is one");
        UpdateConnectionUi(new(Connected:true,Battery:"82٪ · شارژ",Error:"X1"));
        Check(StatusText.Text.EndsWith(": X1") && BatteryText.FlowDirection==((FrameworkElement)BatteryText.Parent).FlowDirection && SecondaryStatus.Visibility==Visibility.Collapsed,lang+" a reason is given when there is one");
        NativeHapticsToggle.IsChecked=true;
        UpdateConnectionUi(new(Connected:true,Game:"MockGame",Native:false,OutputKind:VirtualPadKind.DualShock4));
        Check(!EffectiveNative && HdControls.IsEnabled && FeedbackControls.IsEnabled && ReportsText.Text.Contains("DualShock 4"),"Compatibility overrides global native mode");
        UpdateConnectionUi(new(Native:true,Bridge:new(BridgeState.Running)));
        Check(EffectiveNative && !RumbleSlider.IsEnabled && !MuteRumbleToggle.IsEnabled && ConnectionText.Text.Contains("Bluetooth"),"Bridge status");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running)));
        Check(HdTestButton.IsEnabled && HdControls.IsEnabled && !HdHapticsToggle.IsEnabled && HdControls.Children.OfType<Expander>().All(e=>e==PitchSettings || !e.IsEnabled),"Haptic test works in native mode; compatibility options stay off");
        var bridged=(BridgeToggle.IsChecked,NativeHdRumbleToggle.IsChecked); BridgeToggle.IsChecked=NativeHdRumbleToggle.IsChecked=true;
        Check(HapticStyleBox.IsEnabled && PitchSettings.IsEnabled && MotorSettings.IsEnabled && !SweepRow.IsEnabled,lang+" native mode: grain, pitch and motor strength can be set, as plain rumble follows them");
        NativeHdRumbleToggle.IsChecked=false;
        Check(!HapticStyleBox.IsEnabled && !PitchSettings.IsEnabled && !MotorSettings.IsEnabled,lang+" and not when the pad plays the rumble itself");
        (BridgeToggle.IsChecked,NativeHdRumbleToggle.IsChecked)=bridged;
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.WaitingForPad,"x"),PadHidden:true));
        Check(HdHeadline.Text==(lang=="en"?"Controller hidden":"دسته پنهان است") && HdDetail.Text.Contains("HidHide"),lang+" haptics page names HidHide as the reason");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.WaitingForPad,"x")));
        Check(HdHeadline.Text==(lang=="en"?"Native haptics are not ready":"هپتیک بومی آماده نیست"),lang+" haptics page says native haptics are not ready");
        UpdateHd(null,new(Native:true),true);
        Check(HdHeadline.Text==(lang=="en"?"The controller's haptic output is ready":"خروجی هپتیک دسته آماده است"),lang+" cabled pad is shown as ready");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running,Source:FeedbackSource.OwnTest)));
        Check(HdHeadline.Text==(lang=="en"?"The app's haptic test":"تست هپتیک برنامه"),lang+" own test is not shown as a game");
        NativeHapticsToggle.IsChecked=false;
        UpdateConnectionUi(new(PadHidden:true));
        Check(HiddenPadButton.Visibility==Visibility.Visible && ConnectionText.Text==(lang=="en"?"Controller hidden":"دسته پنهان است"),lang+" hidden controller offers a fix");
        UpdateConnectionUi(new());
        Check(HiddenPadButton.Visibility==Visibility.Collapsed,"Fix is gone once the controller is visible");
        MuteRumbleToggle.IsChecked=false;
        StopEffects_Click(this,new());
        Check(_effectsPaused && !CaptureSettings().MuteGameRumble && CaptureSettings().AdaptiveTriggerMode==4,"Pause keeps the saved trigger and mute state");
        UpdateHd(null,new(Native:true,Bridge:new(BridgeState.Running)));
        Check(HdTestButton.IsEnabled && !HdHapticsToggle.IsEnabled && HdHeadline.Text==(lang=="en"?"Vibration and triggers are paused":"لرزش و تریگرها متوقف‌اند"),lang+" pause is explained on the haptics page");
        Resume_Click(this,new());
        Check(!_effectsPaused && HdControls.IsEnabled && HdHapticsToggle.IsEnabled,"Resume effects");
        Navigation.SelectedIndex=4;
        Check(ImportPatch.Content.ToString()==(lang=="en"?"Import patch":"ورود الگو") &&
              ExportPatch.Content.ToString()==(lang=="en"?"Export patch":"خروجی الگو"),lang+" patch actions");
        LoadPatch(StudioPatchFile.Decode(StudioPatchFile.Encode(StudioPatch.Presets[3])));
        Check(CapturePatch()==StudioPatch.Presets[3],lang+" patch import");
        PatchPreset.SelectedIndex=1;StoreA_Click(this,new());PatchPreset.SelectedIndex=2;
        SwapA_Click(this,new());
        Check(CapturePatch()==StudioPatch.Presets[1],"A/B patch recall");
        // The new feature has one switch in two places, and nothing changes until it is used.
        Check(!CaptureSettings().SmartHaptics && CaptureSettings().Smart==SmartProfile.Shooter && ((RadioButton)SmartPresets.Children[0]).IsChecked==true,lang+" smart haptics starts off, with the shooter profile");
        HdHapticsToggle.IsChecked=false;
        SmartQuick.IsChecked=true;
        Check(SmartSwitch.IsChecked==true && CaptureSettings().SmartHaptics && HdHapticsToggle.IsChecked==true,lang+" title-bar button turns smart haptics on, with the HD haptics it needs");
        SmartSwitch.IsChecked=false;
        Check(SmartQuick.IsChecked==false && !CaptureSettings().SmartHaptics,lang+" page button turns it off again");
        for (int i=0;i<SmartProfile.Presets.Length;i++)
        {
            SmartPreset_Click(SmartPresets.Children[i],new());
            Check(CaptureSmart()==SmartProfile.Presets[i] && ((RadioButton)SmartPresets.Children[i]).IsChecked==true,lang+" smart preset "+i);
        }
        SmartShots.Value=33;
        Check(SmartPresets.Children.OfType<RadioButton>().All(b=>b.IsChecked!=true),lang+" own values belong to no preset");
        SmartName.Text="My profile"; SmartTriggerBox.SelectedIndex=2;
        Check(SmartBowTry.Visibility==Visibility.Visible && SmartForcePanel.Visibility==Visibility.Visible,lang+" bow offers its try button");
        SmartTriggerBox.SelectedIndex=1;SmartFireBox.SelectedIndex=0;
        Check(SmartClickPanel.Visibility==Visibility.Visible,lang+" gun trigger offers the shot on its click");
        SmartFireBox.SelectedIndex=1;
        Check(SmartClickPanel.Visibility==Visibility.Collapsed,lang+" no click option when another button fires");
        Check(!CaptureSmart().Tremble,lang+" trigger motor is quiet in automatic fire");
        SmartTrembleToggle.IsChecked=true;
        Check(CaptureSettings().Smart!.Tremble,lang+" trigger tremble can be switched on");
        ShowSmart(new(SmartState.Listening,"MockGame",Led:true));
        Check(SmartDetail.Text.Length>0 && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" says when the game's vibration gives the moment");
        ShowSmart(new(SmartState.Listening,"MockGame",Pedal:true));
        Check(SmartDetail.Text.Contains("R2") && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" says when R2 behaves like a throttle");
        foreach (var weapon in Enum.GetValues<WeaponKind>())
        {
            ShowSmart(new(SmartState.Listening,"MockGame",Weapon:weapon,Rate:weapon==WeaponKind.Automatic?700:0));
            Check(SmartDetail.Text.Contains("700")==(weapon==WeaponKind.Automatic) && (lang!="en" || !Loc.HasPersian(SmartDetail.Text)),lang+" weapon shown as "+weapon);
        }
        SmartPitch.Value=90;SmartLength.Value=130;
        Check(CaptureSettings().Smart is { Pitch: 90, Length: 130 },lang+" pitch and length of a shot are part of the profile");
        foreach (var fit in new SmartCalibration[] { new(), new(42), new(42,3,60,-20) })
        {
            ShowFit("MockGame",fit);
            Check(SmartFitGame.Visibility==Visibility.Visible && SmartFitText.Text.Contains("MockGame") && SmartCare.Value==fit.Care && SmartForget.IsEnabled==(fit!=new SmartCalibration()) && (lang!="en" || !Loc.HasPersian(SmartFitText.Text)),lang+" says what was learned about a game: "+fit);
        }
        ShowFit("",new());
        Check(SmartFitGame.Visibility==Visibility.Collapsed,lang+" no game, nothing to set for it");
        ShowMeter(null);
        Check(MeterFound.Text=="—" && MeterSent.Text=="—" && MeterKinds.Text=="",lang+" no measurement is shown as none");
        ShowMeter(new(1500,(12,18),(35,61),9,4,2,3,5));
        Check(MeterFound.Text.Contains("12") && MeterFound.Text.Contains("18") && MeterSent.Text.Contains("61") && MeterHeard.Text=="9" && MeterKnocks.Text=="5" && MeterKinds.Text.Contains("4")
            && (lang!="en" || !Loc.HasPersian(MeterSound.Text+MeterFound.Text+MeterSent.Text+MeterKinds.Text)),lang+" sound, recognition and command are shown apart, and hits apart from knocks");
        SmartFireBox.SelectedIndex=0;SmartTriggerBox.SelectedIndex=2;
        var shared=SmartProfileFile.Encode(CaptureSmart());
        LoadSmart(SmartProfile.Gentle);
        LoadSmart(SmartProfileFile.Decode(shared));
        Check(CaptureSmart() is { Name: "My profile", Shots: 33, Trigger: TriggerFeel.Bow, Tremble: true },lang+" shared smart profile comes back the same");
        foreach (var state in Enum.GetValues<SmartState>())
        {
            ShowSmart(new(state,"MockGame"));
            Check(SmartThisGame.Visibility==Visibility.Visible == state is not (SmartState.Off or SmartState.Native),lang+" program button in state "+state);
            Check(SmartHeadline.Text.Length>0 && SmartDetail.Text.Length>0 && (lang!="en" || !Loc.HasPersian(SmartHeadline.Text+SmartDetail.Text)),lang+" smart state "+state);
        }
        AuditGames(lang,Check);
        NativeHapticsToggle.IsChecked=true;
        _shownSmart=new(SmartState.Native); ShowSmart(_shownSmart);
        Check(SmartThisGame.Visibility==Visibility.Visible && SmartThisGame.Content.ToString()==(lang=="en"?"Switch to compatibility mode":"رفتن به حالت سازگاری"),lang+" native mode offers the way out");
        SmartThisGame_Click(this,new());
        Check(NativeHapticsToggle.IsChecked==false && !CaptureSettings().NativeHapticsPassthrough,lang+" one click returns to compatibility mode");
        LoadSmart(SmartProfile.Shooter);PushSettings();
        _lastEdit=0;PatchLeftHz.Value=300;Undo_Click(this,new());
        Check(PatchLeftHz.Value==85,"Undo");
        Redo_Click(this,new());Check(PatchLeftHz.Value==300,"Redo");
        bool saver = CaptureSettings().MemorySaver;
        MemoryToggle.IsChecked = false;
        Check(saver && !CaptureSettings().MemorySaver,"Memory preference is persisted by settings capture");
        MemoryToggle.IsChecked = saver;
        Model.Animate=false; // nothing advances a glow that fades in while the window is not on screen
        ShowModel(true); Model.Display(new()); Draw("model");
        Check(Mode3D.IsChecked==true && Mode2D.IsChecked!=true,"Preview switch marks the 3D view as the current one");
        Model.Display(new() { A=true, Y=true, LeftX=.8, RightTrigger=.9, Touchpad=true });
        Model.Set(16,-14);Draw("pressed");
        Check(Model.Visibility==Visibility.Visible && ModelChanges(),"3D controller responds to input and rotation");
        Model.Set(0,0);Model.Display(new());
        AuditDriver(lang,Check);
        var big=BuildLargePreview();
        big.Measure(new Size(1040,720));big.Arrange(new Rect(0,0,1040,720));big.UpdateLayout();
        Check(_largeModel is { ActualWidth: > 900 } && _largePreview==null,"Large view preserves 3D mode");
        var viewer = _largeModel!;
        double CameraWidth() => viewer.CameraDistance;
        var initialWidth = CameraWidth();
        viewer.ViewAngle(90,0);
        Check(CameraWidth()>initialWidth,"Camera steps back when grips rotate across the short edge");
        viewer.ViewAngle(0,0);
        Check(Math.Abs(CameraWidth()-initialWidth)<.0001,"Camera reset restores framing");
        viewer.SetMuted(true);
        viewer.Display(new(){Mic=true,LeftTrigger=1,RightTrigger=.4});
        viewer.SetMuted(false);
        viewer.Display(new());
        Controls.TiltView.Sharper=2;
        if(path.Length!=0)
        {
            viewer.Finish();big.UpdateLayout();
            var image=new RenderTargetBitmap(2080,1440,192,192,PixelFormats.Pbgra32);
            image.Render(big);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using var file=File.Create(Path.Combine(path,lang+"large.png"));png.Save(file);
        }
        if (path.Length != 0 && lang == "fa")
        {
            foreach (var (name,yaw,pitch) in new[]{("rear",0d,143d),("detail",-24d,14d),("ports",12d,-75d)})
            {
                _largeModel!.ViewAngle(yaw,pitch);_largeModel.Finish();big.UpdateLayout();
                var image=new RenderTargetBitmap(2080,1440,192,192,PixelFormats.Pbgra32);
                image.Render(big);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
                using var file=File.Create(Path.Combine(path,lang+name+".png"));png.Save(file);
            }
        }
        _largeModel=null;
        Mode2D.IsChecked=true;
        Check(Photo.Visibility==Visibility.Visible && Model.Visibility==Visibility.Collapsed && Mode3D.IsChecked!=true && !CaptureSettings().ModelView,"Choosing 2D shows the photo and saves the choice");
        Search_Click(this,new());SearchInput.Text="HD";
        Check(Matches.Children.Count>0,"Search includes nested items");
        SearchLayer.Visibility=Visibility.Collapsed;
        Rail_Click(this,new());Draw("narrow",980,590);
        Compact_Click(this,new());Draw("compact",550,650);
        Check(SideTabs.Visibility==Visibility.Collapsed && Hero.Visibility==Visibility.Visible,"Compact view");
        Compact_Click(this,new());Draw("restored");
        Check(SideTabs.Visibility==Visibility.Visible,"Restore");
        // A prerequisite line as built for a missing driver: several translated runs and a link.
        var line=new TextBlock();
        line.Inlines.Add(new System.Windows.Documents.Run("✗ "));
        line.Inlines.Add(new System.Windows.Documents.Run("HidHide"));
        line.Inlines.Add(new System.Windows.Documents.Run(" · پنهان کردن دستهٔ بلوتوث از بازی‌ها در حالت بومی · نصب نیست "));
        line.Inlines.Add(new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("صفحهٔ دانلود")));
        var holder=new StackPanel();holder.Children.Add(line);
        UiLocalizer.Translate(holder);
        Check(lang=="fa" || !Loc.HasPersian(new System.Windows.Documents.TextRange(line.ContentStart,line.ContentEnd).Text),"Multi-run lines with a link translate without error");
        // English translation must not turn plain text blocks into text trees: each later update would insert a Run.
        StickCoordsText.Text="L +0.10 · +0.00     R +0.00 · +0.00";
        Check(!LogicalTreeHelper.GetChildren(StickCoordsText).OfType<System.Windows.Documents.Inline>().Any() && !LogicalTreeHelper.GetChildren(ConnectionText).OfType<System.Windows.Documents.Inline>().Any(),"Translated plain text stays plain, so frequent updates rebuild no text tree");
        var listed=Path.Combine(Path.GetTempPath(),Path.GetRandomFileName(),"games.json");Directory.CreateDirectory(Path.GetDirectoryName(listed)!);
        Library=new GameLibrary(listed);
        foreach (var exe in new[]{"GameA","GameB"}) Library.Update(exe,g=>g with { LastPlayed=DateTime.Now });
        RefreshGames();
        for (int i=0;i<6;i++)
        {
            ThemeBox.SelectedIndex=i;RefreshGames();Draw("theme"+i);
            // The rows were there before the theme changed: they follow it, and do not wait for the next start.
            var card=(Border)GamesPanel.Children[0];
            static IEnumerable<TextBlock> Words(DependencyObject from)=>LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>().SelectMany(c=>(c is TextBlock t?new[]{t}:[]).Concat(c is Panel or Decorator?Words(c):[]));
            var under=((SolidColorBrush)card.Background).Color;
            var worst=Words(card.Child).Where(w=>w.Foreground is SolidColorBrush && w.Text.Length>2).Min(w=>Contrast(under,((SolidColorBrush)w.Foreground).Color));
            Check(worst>=4.5,$"Theme {i}: a game that was listed before the change can be read ({worst:0.0}:1)");
        }
        Library.Dispose();Library=null;Directory.Delete(Path.GetDirectoryName(listed)!,true);
        ThemeBox.SelectedIndex=1;
        static double Lin(byte v){var x=v/255.0;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);}
        static double RelLum(Color c)=>.2126*Lin(c.R)+.7152*Lin(c.G)+.0722*Lin(c.B);
        static double Contrast(Color a,Color b){var (x,y)=(RelLum(a),RelLum(b));return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
        var probe=new System.Windows.Controls.Primitives.ToggleButton{Style=(Style)FindResource("PillToggle"),IsChecked=true,Content="x"};
        probe.ApplyTemplate();probe.Measure(new Size(240,40));probe.Arrange(new Rect(0,0,240,40));
        var dot=((System.Windows.Shapes.Ellipse)probe.Template.FindName("ToggleDot",probe)).Fill;
        var lamp=((Border)probe.Template.FindName("ToggleLamp",probe)).Background;
        Check(dot is SolidColorBrush d && lamp is SolidColorBrush l && Contrast(d.Color,l.Color)>=3,"Light theme: an on switch's thumb stands out from its track (3:1)");
        var press=new Button{Content="x"};
        press.Measure(new Size(90,40));press.Arrange(new Rect(0,0,90,40));press.UpdateLayout();
        static IEnumerable<DependencyObject> Parts(DependencyObject o)=>Enumerable.Range(0,VisualTreeHelper.GetChildrenCount(o)).Select(i=>VisualTreeHelper.GetChild(o,i)).SelectMany(c=>Parts(c).Prepend(c));
        var caption=((SolidColorBrush)Parts(press).OfType<TextBlock>().Single().Foreground).Color;
        foreach(var (hue,name) in new[]{("#387BFF","blue"),("#FFE14D","yellow"),("#53E6B6","mint")})
        {
            _accent=hue;ApplyTheme();
            var stops=((LinearGradientBrush)Resources["AccentFill"]).GradientStops;
            Check(stops.All(s=>Contrast(caption,s.Color)>=4.2),"Light theme: captions are readable on a "+name+" accent button");
        }
        _accent="#387BFF";ApplyTheme();
        var photo=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/dualsense-studio-render.png"));
        var corner=new byte[4];new System.Windows.Media.Imaging.FormatConvertedBitmap(photo,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(2,2,1,1),corner,4,0);
        Check(corner[3]<16,"The 2D photo has a transparent background, so light panels show no dark tile");
        static double Lum(string key)=>((SolidColorBrush)Application.Current.Resources[key]).Color is var c?(.2126*c.R+.7152*c.G+.0722*c.B)/255:0;
        Check(Lum("PanelBrush")>.85 && Lum("TextBrush")<.3 && Lum("P_111B2D")>.85,"Light theme repaints panels and text");
        ThemeBox.SelectedIndex=0;
        Check(Lum("PanelBrush")<.15 && Lum("TextBrush")>.85,"Dark theme restores the palette");
        static IEnumerable<DependencyObject> Tree(DependencyObject d){yield return d;for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)foreach(var c in Tree(VisualTreeHelper.GetChild(d,i)))yield return c;}
        var glyphs=Tree(root).OfType<TextBlock>().Where(t=>t.Text is "\uE7A7" or "\uE7A6" or "\uE721").ToList();
        Check(glyphs.Count==3 && glyphs.All(t=>t.FontFamily.Source.Contains("MDL2")),"Top bar icons use the icon font");
        foreach(var exp in _index.Select(x=>x.Item).OfType<Expander>())exp.IsExpanded=true;
        for(int page=0;page<11;page++)
        {
            Navigation.SelectedIndex=page;
            root.Measure(new Size(980,590));root.Arrange(new Rect(0,0,980,590));root.UpdateLayout();
            var scroll=(ScrollViewer)SideTabs.SelectedContent;
            scroll.ScrollToEnd();root.UpdateLayout();
        }
        // What these pages look like at each size is measured in LayoutAudit.
    }

    /// <summary>The button that brings a newly chosen language: there when it is needed, and what it leaves behind. Closes the window.</summary>
    public void AuditLanguage(string lang,Action<bool,string> check)
    {
        var (own,other)=lang=="fa"?(1,2):(2,1);
        check(LanguageRestartButton.Visibility==Visibility.Collapsed,lang+" no restart is offered while the language stays");
        LanguageBox.SelectedIndex=other;
        check(LanguageRestartButton.Visibility==Visibility.Visible,lang+" another language offers to start again");
        LanguageBox.SelectedIndex=own;
        check(LanguageRestartButton.Visibility==Visibility.Collapsed,lang+" going back to the language on the screen takes the offer away");
        LanguageBox.SelectedIndex=0;
        check(LanguageRestartButton.Visibility==(Loc.MeansEnglish("")==Loc.English?Visibility.Collapsed:Visibility.Visible),lang+" the language of Windows offers it only when it is another one");
        LanguageBox.SelectedIndex=other;
        var closed=false;Closed+=(_,_)=>closed=true;App.StartAgain=false;
        LanguageRestartButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        check(closed && App.StartAgain,lang+" the button closes the app and asks for the next start");
        check(new SettingsStore().Load().Language==(lang=="fa"?"en":"fa"),lang+" and the new language is saved by then");
        App.StartAgain=false;
        Environment.SetEnvironmentVariable("VELOPACK_FIRSTRUN","true");
        var next=App.Again(Environment.ProcessPath!);
        Environment.SetEnvironmentVariable("VELOPACK_FIRSTRUN",null);
        check(next.FileName==Environment.ProcessPath && !next.Environment.ContainsKey("VELOPACK_FIRSTRUN"),lang+" the next start is this program, and not a first start again");
    }
}

/// <summary>The app's looks without its start: no second window, no lock against a second copy, no call to the one that runs.</summary>
internal sealed class QuietApp : App { protected override void OnStartup(StartupEventArgs e) { } }

internal static class StudioUi
{
    [STAThread] public static int Main(string[] args)
    {
        if (HiddenDesktop.Run(ref args) is { } result) return result;
        try
        {
            Console.OutputEncoding=new System.Text.UTF8Encoding(false);
            var app=new QuietApp();app.InitializeComponent();
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown; // or the first window that closes takes the later ones with it
            if (app.StartupUri!=null || Services.AppPaths.DataDir!=OwnFolder.Path) throw new InvalidOperationException("These checks would use the player's own settings; run them with scripts/test-ui.ps1.");
            var path=args.FirstOrDefault()??""; var part=args.Length>1?args[1]:"all"; var bad=0;
            void Check(bool ok,string name){Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(!ok)bad++;}
            // "only" makes the pictures for the website without the checks. The parts run side by side in test-ui.ps1.
            foreach(var lang in new[]{"fa","en"}.Where(l=>args.Length<3 || args[2]==l))
            {
                MainWindow Open()=>new(new AppSettings(Language:lang,ReduceMotion:true));
                if (part is "all" or "checks") Open().Audit(lang,path);
                if (path.Length>0 && part is ("all" or "checks" or "only")) Open().Showcase(lang,path);
                if (part is "all" or "checks") Open().AuditLanguage(lang,Check);
                if (part is "all" or "keyboard") Open().AuditKeyboard(lang,Check);
                if (part is "all" or "layout")
                {
                    var problems=Open().AuditLayout(lang,path);
                    foreach (var problem in problems) Console.WriteLine("LAYOUT "+problem);
                    Check(problems.Count==0,lang+" every page at four window sizes, four scalings and six themes: nothing cut off, covered, out of reach, unnamed or hard to read");
                }
            }
            if (bad>0) throw new Exception($"{bad} checks failed");
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
