using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GenericPad.App.Models;
using GenericPad.App.Services;

namespace GenericPad.App;

public partial class MainWindow
{
    public void Audit(string lang,string path)
    {
        static void Check(bool ok,string message)
        {
            if (!ok) throw new Exception(message);
            Console.WriteLine("PASS "+message);
        }
        Left=Top=0;
        var root=(FrameworkElement)Content;
        void Draw(string name,int width=1340,int height=780)
        {
            var size=new Size(width,height);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            if (path.Length==0) return;
            var img=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            img.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var f=File.Create(Path.Combine(path,lang+name+".png"));enc.Save(f);
        }
        UpdateVisuals(); UpdateHd(new(),new());
        Draw("home");
        for(int page=0;page<10;page++)
        {
            Navigation.SelectedIndex=page;
            if(page==5)AdaptiveTriggerBox.SelectedIndex=4;
            Draw(page.ToString());
            Check(SideTabs.SelectedIndex==page && SideTabs.SelectedContent is ScrollViewer { ActualHeight: > 240 },lang+" page "+page);
        }
        NativeHapticsToggle.IsChecked=true;
        UpdateConnectionUi(new(Connected:true,Game:"MockGame",Native:false,OutputKind:VirtualPadKind.DualShock4));
        Check(!EffectiveNative && HdControls.IsEnabled && FeedbackControls.IsEnabled && ReportsText.Text.Contains("DualShock 4"),"Compatibility overrides global native mode");
        UpdateConnectionUi(new(Native:true,Bridge:new(BridgeState.Running)));
        Check(EffectiveNative && !FeedbackControls.IsEnabled && ConnectionText.Text.Contains("Bluetooth"),"Bridge status");
        NativeHapticsToggle.IsChecked=false;
        UpdateConnectionUi(new());
        MuteRumbleToggle.IsChecked=false;
        StopEffects_Click(this,new());
        Check(_effectsPaused && !CaptureSettings().MuteGameRumble && CaptureSettings().AdaptiveTriggerMode==4,"Pause keeps the saved trigger and mute state");
        Resume_Click(this,new());
        Check(!_effectsPaused && HdControls.IsEnabled,"Resume effects");
        Navigation.SelectedIndex=4;
        PatchPreset.SelectedIndex=1;StoreA_Click(this,new());PatchPreset.SelectedIndex=2;
        SwapA_Click(this,new());
        Check(CapturePatch()==StudioPatch.Presets[1],"A/B patch recall");
        _lastEdit=0;PatchLeftHz.Value=300;Undo_Click(this,new());
        Check(PatchLeftHz.Value==85,"Undo");
        Redo_Click(this,new());Check(PatchLeftHz.Value==300,"Redo");
        ShowModel(true);Draw("model");
        ShowModel(false);Search_Click(this,new());SearchInput.Text="HD";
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
        for (int i=0;i<6;i++){ThemeBox.SelectedIndex=i;Draw("theme"+i);}
        ThemeBox.SelectedIndex=1;
        static double Lum(string key)=>((SolidColorBrush)Application.Current.Resources[key]).Color is var c?(.2126*c.R+.7152*c.G+.0722*c.B)/255:0;
        Check(Lum("PanelBrush")>.85 && Lum("TextBrush")<.3 && Lum("P_111B2D")>.85,"Light theme repaints panels and text");
        ThemeBox.SelectedIndex=0;
        Check(Lum("PanelBrush")<.15 && Lum("TextBrush")>.85,"Dark theme restores the palette");
        static IEnumerable<DependencyObject> Tree(DependencyObject d){yield return d;for(int i=0;i<VisualTreeHelper.GetChildrenCount(d);i++)foreach(var c in Tree(VisualTreeHelper.GetChild(d,i)))yield return c;}
        var glyphs=Tree(root).OfType<TextBlock>().Where(t=>t.Text is "\uE7A7" or "\uE7A6" or "\uE721").ToList();
        Check(glyphs.Count==3 && glyphs.All(t=>t.FontFamily.Source.Contains("MDL2")),"Top bar icons use the icon font");
        foreach(var exp in _index.Select(x=>x.Item).OfType<Expander>())exp.IsExpanded=true;
        for(int page=0;page<10;page++)
        {
            Navigation.SelectedIndex=page;
            root.Measure(new Size(980,590));root.Arrange(new Rect(0,0,980,590));root.UpdateLayout();
            var scroll=(ScrollViewer)SideTabs.SelectedContent;
            scroll.ScrollToEnd();root.UpdateLayout();
        }
        Check(true,"Expanded pages");
    }
}

internal static class StudioUi
{
    [STAThread] public static int Main(string[] args)
    {
        try
        {
            var app=new App();app.InitializeComponent();
            foreach(var lang in new[]{"fa","en"})
                new MainWindow(new AppSettings(Language:lang,ReduceMotion:true)).Audit(lang,args.FirstOrDefault()??"");
            return 0;
        }
        catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
