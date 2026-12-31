using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

namespace DualSenseStudio.App;

/// <summary>
/// Where everything in the window really is, at the sizes and scalings people use: nothing cut off, nothing beyond the
/// edge, nothing under something else, every control with a name, every text readable against what lies behind it.
/// </summary>
public partial class MainWindow
{
    private static readonly (int Width,int Height)[] LayoutSizes=[(790,520),(980,590),(1232,736),(1340,780)];
    private const string LongGame="Assassin's Creed Shadows - Deluxe Edition";

    private FrameworkElement Root=>(FrameworkElement)Content;

    /// <summary>The window as it would be at this size. It is never shown, so it takes its size from Width and Height.</summary>
    private void Sized(double width,double height)
    {
        (MinWidth,MinHeight)=(Math.Min(MinWidth,width),Math.Min(MinHeight,height));
        (Width,Height)=(width,height);
        UpdateRail();
        var size=new Size(width,height);
        Root.Measure(size);Root.Arrange(new Rect(size));Root.UpdateLayout();
        // Triggers that follow the size have their say a moment later.
        Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.Loaded);
        Root.Measure(size);Root.Arrange(new Rect(size));Root.UpdateLayout();
    }

    private static IEnumerable<DependencyObject> Shown(DependencyObject from)
    {
        if (from is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) yield break;
        yield return from;
        for (var i=0;i<VisualTreeHelper.GetChildrenCount(from);i++) foreach (var child in Shown(VisualTreeHelper.GetChild(from,i))) yield return child;
    }
    private static T? Above<T>(DependencyObject? from) where T:DependencyObject
    {
        for (from=from==null?null:VisualTreeHelper.GetParent(from);from!=null;from=VisualTreeHelper.GetParent(from)) if (from is T found) return found;
        return null;
    }
    private static bool Within(DependencyObject? part,DependencyObject whole)
    {
        for (;part!=null;part=VisualTreeHelper.GetParent(part)) if (part==whole) return true;
        return false;
    }
    private Rect Place(FrameworkElement e)=>e.TransformToAncestor(Root).TransformBounds(new Rect(0,0,e.ActualWidth,e.ActualHeight));
    private static string Named(FrameworkElement e)=>e switch
    {
        TextBlock t when t.Text.Length==1 && t.Text[0]>=0xE000=>$"sign {(int)t.Text[0]:X4}", TextBlock t=>$"text \"{t.Text}\"", _=>$"{e.GetType().Name} {(e.Name.Length>0?e.Name:UIElementAutomationPeer.CreatePeerForElement(e)?.GetName())}",
    };

    /// <summary>How wide the words are where nothing limits them, measured by the same kind of element.</summary>
    private static double Wide(TextBlock t)
    {
        var free=new TextBlock{Text=t.Text,FontFamily=t.FontFamily,FontSize=t.FontSize,FontWeight=t.FontWeight,FontStyle=t.FontStyle,FontStretch=t.FontStretch,FlowDirection=t.FlowDirection,Language=t.Language,UseLayoutRounding=t.UseLayoutRounding};
        TextOptions.SetTextFormattingMode(free,TextOptions.GetTextFormattingMode(t)); VisualTreeHelper.SetRootDpi(free,VisualTreeHelper.GetDpi(t));
        free.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        return free.DesiredSize.Width;
    }

    /// <summary>In a column that is as wide as what is in it, a longer choice makes the box wider.</summary>
    private static bool Grows(FrameworkElement e)=>double.IsNaN(e.Width) && double.IsInfinity(e.MaxWidth) && VisualTreeHelper.GetParent(e) is Grid g && Grid.GetColumn(e)<g.ColumnDefinitions.Count && g.ColumnDefinitions[Grid.GetColumn(e)].Width.IsAuto;

    private DependencyObject? Hit(Point at)
    {
        DependencyObject? hit=null;
        VisualTreeHelper.HitTest(Root,o=>o is UIElement { Visibility: not Visibility.Visible } or UIElement { IsHitTestVisible: false } ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
            r=>{ hit=r.VisualHit; return HitTestResultBehavior.Stop; },new PointHitTestParameters(at));
        return hit;
    }

    /// <summary>Everything that is wrong with what is on screen now.</summary>
    private void Problems(string where,string lang,ISet<string> found)
    {
        var all=new Rect(0,0,Root.ActualWidth,Root.ActualHeight);
        foreach (var t in Shown(Root).OfType<TextBlock>().Where(t=>t.Text.Length>0).ToList())
        {
            var place=Place(t);
            var scroll=Above<ScrollViewer>(t);
            var frame=scroll==null?all:Place(scroll);
            if (Above<ScrollBar>(t)!=null || t.ActualWidth==0) continue;
            if (place.Left<frame.Left-1 || place.Right>frame.Right+1) found.Add($"{where}: {Named(t)} reaches beyond the edge");
            // An ellipsis, or a slot that is smaller than the words in it (what it asked for is no measure: that is cut to the slot, too).
            var icon=(t.FontFamily.Source??"").Contains("MDL2");
            var cut=!icon && t.TextWrapping==TextWrapping.NoWrap && t.Inlines.Count<=1 && Wide(t)>t.ActualWidth+1.5 || LayoutInformation.GetLayoutClip(t) is { } clip && (clip.Bounds.Width<(icon?t.DesiredSize.Width:t.ActualWidth)-1.5 || !icon && clip.Bounds.Height<t.ActualHeight-3);
            // In a box that is narrower than what it holds (a selected item, a button).
            for (DependencyObject? up=VisualTreeHelper.GetParent(t);!cut && !icon && up is FrameworkElement box && box!=scroll;up=VisualTreeHelper.GetParent(up))
            {
                if (LayoutInformation.GetLayoutClip(box) is not { } hole || box is Control { ClipToBounds: false } and not ContentControl) continue;
                var part=t.TransformToAncestor(box).TransformBounds(new Rect(0,0,t.ActualWidth,t.ActualHeight));
                cut=part.Left<hole.Bounds.Left-1.5 || part.Right>hole.Bounds.Right+1.5;
            }
            if (cut && !(t.ToolTip is string full && full.Contains(t.Text))) found.Add($"{where}: {Named(t)} is cut off");
            if (lang=="en" && Loc.HasPersian(t.Text) && t.Text!="فارسی") found.Add($"{where}: Persian in the English window: {t.Text}");
        }
        // The choices that are not chosen now have to fit as well: beside them are the padding, the border and the arrow.
        foreach (var box in Shown(Root).OfType<ComboBox>().Where(c=>c.ActualWidth>0 && !Grows(c)).ToList())
            foreach (var choice in box.Items.OfType<ComboBoxItem>().Select(i=>i.Content).OfType<string>())
                if (Wide(new TextBlock{Text=choice,FontFamily=box.FontFamily,FontSize=box.FontSize,FontWeight=box.FontWeight,FlowDirection=box.FlowDirection,Language=box.Language})>box.ActualWidth-box.Padding.Left-box.Padding.Right-22+1.5 && !(box.ToolTip is string tip && tip.Contains(choice)))
                    found.Add($"{where}: the choice \"{choice}\" of {box.Name} would be cut off");
        foreach (var control in Shown(Root).OfType<Control>().Where(c=>c is ButtonBase or ComboBox or Slider or TextBox or ListBoxItem && c is not RepeatButton
            && !(c.TemplatedParent is ComboBox or ScrollBar or Slider)).ToList())
        {
            if (Above<ScrollViewer>(control) is { } scroll && Within(scroll,SideTabs))
            {
                var y=control.TransformToAncestor(scroll).Transform(new Point()).Y;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset+y-(scroll.ViewportHeight-control.ActualHeight)/2);
                Root.UpdateLayout();
            }
            var place=Place(control); var name=UIElementAutomationPeer.CreatePeerForElement(control)?.GetName() ?? "";
            if (place.Width<14 || place.Height<14) found.Add($"{where}: {Named(control)} is only {place.Width:0}x{place.Height:0}");
            else if (!all.Contains(new Rect(place.X+1,place.Y+1,place.Width-2,place.Height-2)) && place.Height<all.Height*.6) found.Add($"{where}: {Named(control)} lies outside the window at {place:0}");
            else if (control.IsEnabled && !Within(Hit(new Point(place.X+place.Width/2,place.Y+Math.Min(place.Height/2,20))),control)) found.Add($"{where}: {Named(control)} is behind {Hit(new Point(place.X+place.Width/2,place.Y+Math.Min(place.Height/2,20)))}");
            if (name.Length==0 && control.Focusable) found.Add($"{where}: {control.GetType().Name} \"{control.Name}\" near y {place.Y:0} has no name for a screen reader");
            else if (lang=="en" && Loc.HasPersian(name) && name!="فارسی") found.Add($"{where}: Persian name in the English window: {name}");
        }
    }

    // ---- Words against what is behind them.
    private static double Light(Color c)
    {
        static double Part(byte v){var x=v/255d;return x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);}
        return .2126*Part(c.R)+.7152*Part(c.G)+.0722*Part(c.B);
    }
    private static double Contrast(Color a,Color b){double x=Light(a),y=Light(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);}
    private void Unreadable(string where,ISet<string> found)
    {
        const double half=.5;
        var texts=Shown(Root).OfType<TextBlock>().Where(t=>t.Text.Length>0 && t.Foreground is SolidColorBrush && t.ActualWidth>0).ToList();
        var faint=texts.ConvertAll(t=>{ double all=1; for (DependencyObject? up=t;up!=null;up=VisualTreeHelper.GetParent(up)) if (up is UIElement e) all*=e.IsEnabled?e.Opacity:0; return all; });
        // The same window without its words is what lies behind them.
        var before=texts.ConvertAll(t=>t.Opacity);
        foreach (var t in texts) t.SetCurrentValue(OpacityProperty,0d);
        Root.UpdateLayout();
        var picture=new RenderTargetBitmap((int)(Root.ActualWidth*half),(int)(Root.ActualHeight*half),96*half,96*half,PixelFormats.Pbgra32);
        picture.Render(Root);
        for (var i=0;i<texts.Count;i++) texts[i].SetCurrentValue(OpacityProperty,before[i]);
        int width=picture.PixelWidth,height=picture.PixelHeight; var dots=new byte[width*height*4]; picture.CopyPixels(dots,width*4,0);
        for (var i=0;i<texts.Count;i++)
        {
            var t=texts[i]; if (faint[i]==0) continue; // what cannot be used may look so
            var place=Place(t); if (((FrameworkElement)Root).FlowDirection==FlowDirection.RightToLeft) place.X=Root.ActualWidth-place.Right; // drawn mirrored
            var ink=((SolidColorBrush)t.Foreground).Color; var opacity=ink.A/255d*((SolidColorBrush)t.Foreground).Opacity*faint[i];
            var seen=new List<double>();
            for (var y=Math.Max(0,(int)(place.Top*half));y<Math.Min(height,place.Bottom*half);y+=2)
                for (var x=Math.Max(0,(int)(place.Left*half));x<Math.Min(width,place.Right*half);x+=2)
                {
                    var at=(y*width+x)*4; var under=Color.FromRgb(dots[at+2],dots[at+1],dots[at]);
                    byte Mix(byte top,byte low)=>(byte)Math.Round(top*opacity+low*(1-opacity));
                    seen.Add(Contrast(Color.FromRgb(Mix(ink.R,under.R),Mix(ink.G,under.G),Mix(ink.B,under.B)),under));
                }
            if (seen.Count==0) continue;
            seen.Sort(); var worst=seen[seen.Count/10];
            var large=t.FontSize>=24 || t.FontSize>=18.6 && t.FontWeight.ToOpenTypeWeight()>=600 || (t.FontFamily.Source??"").Contains("MDL2");
            if (worst<(large?3:4.5)) found.Add($"{where}: {Named(t)} has a contrast of {worst:0.0}");
        }
    }

    public List<string> AuditLayout(string lang,string path)
    {
        var found=new SortedSet<string>(StringComparer.Ordinal);
        var notes=new List<string>();
        var states=new (string Name,EngineStatus Status)[]
        {
            ("waiting",new(OutputKind:VirtualPadKind.Xbox360)),
            ("playing",new(Connected:true,VirtualConnected:false,Battery:"100%",Transport:"Bluetooth",Rumble:true,Led:true,PollHz:500,Game:LongGame,OutputKind:VirtualPadKind.DualShock4,SelectedId:1,Devices:[new(1,"DualSense Edge Wireless Controller")])),
        };
        void Shoot(string name,double scale)
        {
            if (path.Length==0) return;
            var picture=new RenderTargetBitmap((int)(Root.ActualWidth*scale),(int)(Root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            picture.Render(Root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(picture));
            using var file=File.Create(Path.Combine(path,$"{lang}-layout-{name}.png"));png.Save(file);
        }
        // Everything open, so that nothing hides in a closed section.
        foreach (var expander in _index.Select(x=>x.Item).OfType<Expander>()) expander.IsExpanded=true;
        LanguageRestartButton.Visibility=Visibility.Visible; // only there after another language was chosen
        foreach (var (width,height) in LayoutSizes)
            foreach (var (state,status) in states)
            {
                UpdateConnectionUi(status); PollingBadge.Text=Loc.T("500 Hz هدف");
                for (var page=0;page<11;page++)
                {
                    Navigation.SelectedIndex=page; Sized(width,height);
                    if (state=="playing" && page is 0 or 5 or 10 || page==10) { ((ScrollViewer)SideTabs.SelectedContent).ScrollToTop(); Root.UpdateLayout(); Shoot($"{width}x{height}-{state}-{page}",1); }
                    Problems($"{lang} {width}x{height} {state} page {page}",lang,found);
                }
            }
        // Other scalings round to other pixels, and text gets a little wider or narrower.
        foreach (var scale in new[]{1.5,2,3})
        {
            VisualTreeHelper.SetRootDpi(this,new DpiScale(scale,scale));
            // Windows has everything measured anew then; without a window on a screen it has to be asked for.
            foreach (var part in Shown(Root).OfType<UIElement>()) part.InvalidateMeasure();
            foreach (var (width,height) in new[]{LayoutSizes[0],LayoutSizes[^1]})
                foreach (var page in new[]{0,5,10})
                {
                    Navigation.SelectedIndex=page; Sized(width,height); ((ScrollViewer)SideTabs.SelectedContent).ScrollToTop(); Root.UpdateLayout();
                    if (page==10) Shoot($"{width}x{height}-at-{scale*100:0}",scale);
                    Problems($"{lang} {width}x{height} at {scale*100:0}% page {page}",lang,found);
                }
        }
        VisualTreeHelper.SetRootDpi(this,new DpiScale(1,1));
        var before=ThemeBox.SelectedIndex;
        for (var theme=0;theme<ThemeBox.Items.Count;theme++)
        {
            ThemeBox.SelectedIndex=theme;
            // High enough that a whole page is in it without scrolling.
            for (var page=0;page<11;page++) { Navigation.SelectedIndex=page; Sized(1232,3600); Unreadable($"{lang} theme {theme} page {page}",found); }
            if (path.Length>0) { Sized(790,520); Shoot($"790x520-theme-{theme}",1); }
        }
        ThemeBox.SelectedIndex=before;
        if (path.Length>0) File.WriteAllLines(Path.Combine(path,$"{lang}-layout.txt"),found);
        return [..found];
    }

    /// <summary>The window as the keyboard finds it. It is shown for this, beyond the edge of the screens; no engine runs.</summary>
    public void AuditKeyboard(string lang,Action<bool,string> check)
    {
        WindowStartupLocation=WindowStartupLocation.Manual; ShowActivated=ShowInTaskbar=false; Left=-9000; Top=-9000; Width=790; Height=520;
        Show(); Left=-9000; Top=-9000; UpdateLayout();
        try
        {
            // As they are saved: the profiles are a new list every time.
            static bool Same(AppSettings a,AppSettings b)=>System.Text.Json.JsonSerializer.Serialize(a)==System.Text.Json.JsonSerializer.Serialize(b);
            void Pump()=>Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ContextIdle);
            void Press(Key key)
            {
                if (Keyboard.FocusedElement is not UIElement at) return;
                foreach (var routed in new[]{Keyboard.PreviewKeyDownEvent,Keyboard.KeyDownEvent})
                {
                    var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(this)!,0,key){RoutedEvent=routed};
                    at.RaiseEvent(e); if (e.Handled) break;
                }
                Pump();
            }
            Pump();
            check(ActualWidth==790 && Tag as string=="Narrow" && Navigation.Width==48 && !ReferenceEquals(PageTools.Parent,PageTitle),lang+" a window of 790 has the menu as signs and its tools in the title bar");
            check(ProfileQuick.IsVisible && ActiveProfileBox.Items.Count==ProfileQuick.Items.Count,lang+" the profile can be chosen without the controller in view");
            var profile=ProfileQuick.SelectedIndex; ProfileQuick.SelectedIndex=(profile+1)%4; Pump();
            check(ActiveProfileBox.SelectedIndex==ProfileQuick.SelectedIndex,lang+" both profile lists are the same choice"); ProfileQuick.SelectedIndex=profile; Pump();

            // Away and back: a window that filled the screen fills it again.
            foreach (var state in new[]{WindowState.Maximized,WindowState.Normal})
            {
                WindowState=state; Pump(); WindowState=WindowState.Minimized; Pump(); RestoreFromTray(); Pump();
                check(WindowState==state,lang+$" a window hidden in the tray comes back as it was ({state})");
            }
            ShowInTaskbar=false; Left=-9000; Top=-9000; Pump();
            check(ActualWidth==790 && ActualHeight==520,lang+" and has its size again");

            // The menu of signs says what each is.
            check(Navigation.Items.OfType<ListBoxItem>().All(x=>x.ToolTip is string tip && tip.Contains('\n') && System.Windows.Automation.AutomationProperties.GetName(x).Length>1 && (lang!="en" || !Loc.HasPersian(tip))),lang+" every sign in the menu has a name and says what the page is for");
            Navigation.SelectedIndex=0; ((ListBoxItem)Navigation.Items[0]).Focus(); Pump();
            var reached=new HashSet<int>{Navigation.SelectedIndex};
            for (var i=0;i<12;i++){ Press(Key.Down); reached.Add(Navigation.SelectedIndex); }
            check(reached.Count==11,lang+" the arrow keys open every page");

            // From page to page with Tab alone: what can be used can be reached, from top to bottom.
            foreach (var section in _index.Select(x=>x.Item).OfType<Expander>()) section.IsExpanded=true;
            for (var page=0;page<11;page++)
            {
                Navigation.SelectedIndex=page; Pump(); UpdateLayout();
                var scroll=(ScrollViewer)SideTabs.SelectedContent;
                var want=Shown(scroll).OfType<Control>().Where(c=>c.IsVisible && c.IsEnabled && c.Focusable && c.IsTabStop && c is (ButtonBase or Slider or TextBox or ComboBox)
                    && c is not RepeatButton && c.TemplatedParent is (null or Expander)).ToHashSet();
                var got=new List<Control>(); ((ListBoxItem)Navigation.SelectedItem).Focus();
                for (var i=0;i<250 && Keyboard.FocusedElement is UIElement at;i++)
                {
                    at.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    if (Keyboard.FocusedElement is not Control now || now is ListBoxItem) { if (got.Count>0 && Keyboard.FocusedElement is ListBoxItem x && ReferenceEquals(x,Navigation.SelectedItem)) break; continue; }
                    if (want.Contains(now) && !got.Contains(now)) got.Add(now);
                }
                // Of buttons that exclude each other one stop is enough: the arrows do the rest.
                var missed=want.Except(got).Where(c=>c is not RadioButton).ToList();
                check(missed.Count==0,lang+$" page {page}: Tab reaches all {want.Count} controls"+string.Concat(missed.Take(5).Select(c=>" | "+Named(c))));
                double last=double.MinValue; var jump="";
                foreach (var c in got){ var y=c.TransformToAncestor((Visual)scroll.Content).Transform(new Point(0,c.ActualHeight/2)).Y; if (y<last-60) jump=Named(c); last=Math.Max(last,y); }
                check(jump.Length==0,lang+$" page {page}: Tab goes from top to bottom {jump}");
                var seen=got.All(c=>c.Style is null || c.FocusVisualStyle!=null || c.Template!=null);
                check(seen,lang+$" page {page}: the focus can be seen");
            }

            // The guide: skipped, repeated, and it changes nothing by itself.
            Navigation.SelectedIndex=6; ((ListBoxItem)Navigation.Items[6]).Focus(); Pump();
            var settings=CaptureSettings(); var home=Keyboard.FocusedElement;
            Welcome_Click(this,new()); Pump();
            check(GuideLayer.IsVisible && ReferenceEquals(Keyboard.FocusedElement,GuideNext) && GuideTitle.Text.Length>0,lang+" the guide opens and takes the keyboard");
            Press(Key.Escape);
            check(!GuideLayer.IsVisible && ReferenceEquals(Keyboard.FocusedElement,home) && Navigation.SelectedIndex==6,lang+" Esc skips the guide and gives the keyboard back");
            Welcome_Click(this,new()); Pump();
            var titles=new List<string>(); var fits=true; var native=true;
            for (var step=0;step<Guide.Length;step++)
            {
                UpdateLayout(); titles.Add(GuideTitle.Text); native&=lang!="en" || !Loc.HasPersian(GuideStep.Text+GuideTitle.Text+GuideText.Text+GuideAction.Content+GuideNext.Content+GuideState.Text);
                foreach (var part in new FrameworkElement[]{GuideStep,GuideTitle,GuideText,GuideAction,GuideNext}) fits&=new Rect(0,0,790,520).Contains(Place(part));
                // Tab stays inside while it is open.
                for (var i=0;i<6;i++){ ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)); fits&=Within(Keyboard.FocusedElement as DependencyObject,GuideLayer); }
                if (step<Guide.Length-1) GuideNext_Click(this,new());
            }
            check(titles.Distinct().Count()==Guide.Length && fits && native,lang+" the guide can be repeated, fits 790x520 on every step and keeps Tab inside");
            check(Same(CaptureSettings(),settings),lang+" looking through the guide changes no setting");

            // The simple view, from the guide's last step.
            GuideAction_Click(this,new()); Pump();
            check(ViewSimple.IsChecked==true && Same(CaptureSettings(),settings with { SimpleView=true }),lang+" the simple view changes nothing but itself");
            GuideNext_Click(this,new()); Pump();
            check(FullPages.All(i=>!((ListBoxItem)Navigation.Items[i]).IsVisible) && _advanced!.All(s=>s.Visibility==Visibility.Collapsed),lang+" the simple view hides the advanced pages and sections");
            GyroToggle.IsChecked=true; Navigation.SelectedIndex=9; ApplyView(); Pump();
            check(ViewHint.Text.Contains(Loc.T("ژیروسکوپ")) && CaptureSettings().GyroAim,lang+" a hidden feature that is on goes on working, and is named"); GyroToggle.IsChecked=false;
            SearchInput.Text="___"; SearchInput.Text=""; var hit=_index.FindIndex(x=>x.Page==2 && x.Item is Slider);
            SearchInput.Text=_index[hit].Label; ((Button)Matches.Children[0]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump();
            check(SideTabs.SelectedIndex==_index.First(x=>x.Label.Contains(_index[hit].Label,StringComparison.OrdinalIgnoreCase)).Page && ((ListBoxItem)Navigation.SelectedItem).IsVisible,lang+" the search still leads to hidden pages");
            ViewFull.IsChecked=true; Pump();
            check(Navigation.Items.OfType<ListBoxItem>().All(x=>x.IsVisible) && _advanced!.All(s=>s.Visibility==Visibility.Visible),lang+" and everything comes back");

            // Wider and narrower while it is open, and the menu as the user left it.
            Width=1340; Height=780; Pump(); UpdateLayout();
            // Windows lets no window grow past the screen: on one of 1024 this is as wide as it gets, and there the menu stays small.
            var roomy=ActualWidth>=1130;
            check(ActualWidth>=960 && Tag is null && ReferenceEquals(PageTools.Parent,PageTitle) && !ProfileQuick.IsVisible && Navigation.Width==(roomy?164:48),lang+$" a wide window puts everything back in its place ({ActualWidth:0})");
            Width=790; Height=520; Pump();
        }
        finally { Close(); }
    }
}
