using System.Diagnostics;
using GenericPad.App.Models;
using GenericPad.App.Services;

internal static class StudioChecks
{
    public static void Run(Action<bool,string> check)
    {
        var fake = new HapticReport(Endpoint:new("usb","USB",1,4,false,1,1,1,0,false), PeakLeft:.1f,PeakRight:.2f);
        var hd = new ControllerAudioStatus(Transport:"Bluetooth 0x39",PeakLeft:.6f,PeakRight:.4f);
        check(new EngineStatus(Transport:"Bluetooth").Levels(fake,hd,default) == (.6f,.4f),"Bluetooth HD ignores unrelated USB meters");
        check(new EngineStatus(Native:true,Bridge:new(BridgeState.Running)).Levels(fake,hd,(.5f,.9f)) == (.5f,.9f),"Bridge peaks win over USB");
        check(new EngineStatus(Native:true).Levels(fake,null,default) == (.1f,.2f),"Native USB follows endpoint");
        var values = Enumerable.Range(1,100).Reverse().Select(i=>(double)i).ToArray();
        check(TimingStats.Measure(values)==new TimingStats(50,95,99),"P50/P95/P99 nearest rank");
        var patch = new StudioPatch(true,LeftHz:188,RightGain:0,Attack:1,Decay:1,Sustain:100,Texture:0,Ceiling:50);
        var l = new float[4096];var r = new float[4096];
        var synth = new RumbleSynth { Patch=patch };
        synth.Render(1,1,l,r);
        check(l.Max() is > .45f and <= .5f && r.All(v=>v==0),"Left-only Studio routing and limiter");
        var monitor=new StudioMonitor{Watching=true};
        var bins=new float[34];
        monitor.Feed(l,r); monitor.Spectrum(bins);
        check(Array.IndexOf(bins,bins.Max())==15,"FFT finds 188 Hz within a single bin");
        Array.Clear(l); synth.Render(0,0,l,r); Array.Clear(l); synth.Render(0,0,l,r);
        check(l.Skip(500).All(x=>x==0),"Release reaches silence");
        foreach(var preset in StudioPatch.Presets)
        {
            Array.Clear(l);Array.Clear(r);
            new StudioVoice().Render(preset,1,1,l,r);
            check(l.Concat(r).All(v=>float.IsFinite(v)&&Math.Abs(v)<=1) && l.Any(v=>v!=0), "Studio preset bounded "+preset.LeftHz);
        }
        var restored=ProfileSlot.From(new AppSettings(Studio:patch,CurvePower:1.28)).ApplyTo(new());
        check(restored.Studio==patch && restored.CurvePower==1.28,"Profiles keep their patch and curve");
        var clip=new ControllerAudio.Clip();
        for (int j=0;j<80;j++) clip.Append(l,r);
        check(clip.Length==288000 && clip.Left[1]==l[1],"Haptic clip is limited to 6 seconds");
        var q=new HapticQueue();
        var h=new byte[Ds5Bluetooth.HapticBytes];
        long tick=Stopwatch.Frequency;
        for(int i=0;i<90;i++)
        {
            tick += Stopwatch.Frequency * (i%2==0?40:3) /1000;
            q.Push(h,[],tick); q.TryPop(h,[],out _,out _,tick);
        }
        check(q.JitterMs>10 && q.Cushion>=3,"Sustained alternating packet intervals increase startup cushion");
        var dir=Directory.CreateTempSubdirectory("DualSenseChecks-").FullName;
        var path=Path.Combine(dir,"games.json");
        try
        {
            var lib=new GameLibrary(path,true);
            for(int i=0;i<100;i++)lib.Update("demo",g=>g with{Profile=i%4});
            check(lib.Flush() && new GameLibrary(path).Get("demo")?.Profile==3,"Writer flushes the latest revision");
            lib.Update("demo",g=>g with{Mode=1});lib.Dispose();
            File.WriteAllText(path,"[broken");
            var backup=new GameLibrary(path);
            check(backup.Get("demo")?.Profile==3 && Directory.GetFiles(dir,"*.corrupt-*").Length==1,"Corrupt library preserved and backup restored");
            var denied=new GameLibrary(dir);
            bool failed=false,announced=false;
            denied.SaveFailed+=_=>failed=true;denied.Changed+=()=>announced=true;
            denied.Update("demo",g=>g);
            check(failed && !announced && denied.LastError.Length>0,"Failed game save cannot announce success");
        }
        finally
        {
            foreach(var file in Directory.GetFiles(dir)) File.Delete(file);
            Directory.Delete(dir);
        }
    }
}
