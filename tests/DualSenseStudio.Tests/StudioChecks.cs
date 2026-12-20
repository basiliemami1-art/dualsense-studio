using System.Diagnostics;
using DualSenseStudio.App.Models;
using DualSenseStudio.App.Services;

internal static class StudioChecks
{
    public static void Run(Action<bool,string> check)
    {
        var resting = new EngineFrame(new(),new(),new(Connected:true));
        check(MemoryBudget.CanSettle(resting) && !MemoryBudget.CanSettle(resting with { Raw=new(){ A=true } }) &&
            !MemoryBudget.CanSettle(resting with { Status=new(Game:"race") }) &&
            !MemoryBudget.CanSettle(resting with { Audio=new(Streaming:true) }),"Startup memory pass skips input, gameplay and haptic streams");
        var processes = HapticMonitor.Snapshot(new() { [-1] = "stale" });
        using (var self = Process.GetCurrentProcess())
            check(!processes.ContainsKey(-1) && processes.GetValueOrDefault(self.Id) == self.ProcessName,
                "Process snapshot refreshes and matches the active executable");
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
        var quiet = new float[4096];
        monitor.Feed(quiet, quiet); monitor.Spectrum(bins);
        check(bins.All(x=>x==0),"Silent Studio window clears all spectrum bins");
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
        using (var audio = new ControllerAudio())
        {
            audio.PlayTest(2);
            var playing = audio.CurrentSession;
            Array.Clear(l); Array.Clear(r);
            playing.Mix(l,r);
            check(playing.SweepHz > 0 && l.Any(x => x != 0),"HD sweep produces output before stop");
            audio.Record(clip);
            audio.Cancel();
            Array.Clear(l); Array.Clear(r);
            audio.CurrentSession.Mix(l,r);
            check(playing != audio.CurrentSession && !audio.IsRecording && audio.CurrentSession.SweepHz == 0 &&
                l.Concat(r).All(x => x == 0),"Cancel detaches active sweep and recording");
            var shortClip = new ControllerAudio.Clip();
            shortClip.Append([.1f,.2f],[.4f,.5f]);
            audio.Replay(shortClip);
            Array.Fill(l,1f); Array.Fill(r,1f);
            check(audio.CurrentSession.Mix(l,r) && l[1]==.2f && r[0]==.4f && l.Skip(2).Concat(r.Skip(2)).All(x=>x==0),
                "Replay preserves stereo and silences the last partial block");
        }
        var q=new HapticQueue();
        var h=new byte[Ds5Bluetooth.HapticBytes];
        long tick=Stopwatch.Frequency;
        for(int i=0;i<90;i++)
        {
            tick += Stopwatch.Frequency * (i%2==0?40:3) /1000;
            q.Push(h,[],tick); q.TryPop(h,[],out _,out _,tick);
        }
        check(q.JitterMs>10 && q.Cushion>=3,"Sustained alternating packet intervals increase startup cushion");
        if (Environment.GetEnvironmentVariable("STUDIO_STRESS") == "1")
        {
            // Advance by sample count rather than accumulating rounded Stopwatch ticks.
            var queue = new HapticQueue();
            var rx = new byte[h.Length];
            int packets = (int)(24L * 3600 * 48000 / OpusSpeaker.InputFrames);
            int delivered = 0;
            long maxAge = 0;
            for (long n=0; n<packets; n++)
            {
                long at = Stopwatch.Frequency + (long)(n * OpusSpeaker.InputFrames / 48000d * Stopwatch.Frequency);
                BitConverter.TryWriteBytes(h.AsSpan(),n);
                queue.Push(h,[],at);
                if (queue.TryPop(rx,[],out _,out var age,at) == HapticQueue.Pop.Sent)
                {
                    if (BitConverter.ToInt64(rx) != delivered++) throw new Exception("Packet out of sequence");
                    maxAge = Math.Max(maxAge,age);
                }
            }
            check(delivered == packets-1 && queue.Count==1 && queue.Overflows+queue.Trimmed+queue.Expired==0 &&
                maxAge <= Stopwatch.Frequency * OpusSpeaker.InputFrames / 48000 + 1,
                $"24 simulated hours at 48 kHz, {packets} ordered haptic packets including final cushion");
        }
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
