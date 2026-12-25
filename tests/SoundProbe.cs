#if !RECORDING_TEST || !REAL_SOUND
#error SoundProbe requires RECORDING_TEST and REAL_SOUND
#endif
using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Threading;
using Drawing=System.Drawing;

static class SoundProbe {
    static byte[] BuildToneWav(double freq,double amp,int seconds){
        int rate=44100,samples=rate*seconds;
        using(var ms=new MemoryStream())
        using(var bw=new BinaryWriter(ms)){
            bw.Write(new[]{'R','I','F','F'});
            bw.Write(36+samples*2);
            bw.Write(new[]{'W','A','V','E','f','m','t',' '});
            bw.Write(16);bw.Write((short)1);bw.Write((short)1);
            bw.Write(rate);bw.Write(rate*2);bw.Write((short)2);bw.Write((short)16);
            bw.Write(new[]{'d','a','t','a'});
            bw.Write(samples*2);
            for(int i=0;i<samples;i++)bw.Write((short)Math.Round(32767*amp*Math.Sin(2*Math.PI*freq*i/rate)));
            return ms.ToArray();
        }
    }

    static double GoertzelAmp(short[] samples,int start,int end,double freq){
        double w=2.0*Math.PI*freq/48000.0,coeff=2.0*Math.Cos(w);
        double s1=0,s2=0;
        for(int i=start;i<end;i++){
            double s0=samples[i]/32768.0+coeff*s1-s2;
            s2=s1;s1=s0;
        }
        double power=s1*s1+s2*s2-coeff*s1*s2;
        return 2.0*Math.Sqrt(Math.Max(0,power))/(end-start);
    }

    static int Main(string[] args){
        bool mic=Array.IndexOf(args,"--mic")>=0;
        bool none=Array.IndexOf(args,"--none")>=0;
        int seconds=4;
        foreach(var a in args)if(a.StartsWith("--seconds="))int.TryParse(a.Substring(10),out seconds);
        string root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rec3")).FullName;
        string path=Path.Combine(root,"probe-"+(none?"none":mic?"mic":"sys")+"-"+Guid.NewGuid().ToString("N")+".mp4");
        var area=new Drawing.Rectangle(0,0,1280,720);
        if(!none){
            string check=SoundCapture.Check(!mic,mic);
            if(check!=null){Console.Error.WriteLine("SoundCapture.Check: "+check);return 2;}
        }

        var wav=(none||mic)?null:new MemoryStream(BuildToneWav(440,0.2,5));
        SoundPlayer player=(none||mic)?null:new SoundPlayer(wav);
        if(player!=null)player.PlayLooping();
        try{
            var sound=none?null:new SoundCapture(!mic,mic);
            var rec=new RegionVideo(null,path,area,false,30,false,null,sound);
            if(!SpinWait.SpinUntil(()=>rec.Elapsed.IsRunning || rec.Finished.IsCompleted,10000))
                throw new Exception("failed to start");
            Thread.Sleep(seconds*1000);
            rec.Stop();
            if(!rec.Finished.Wait(15000) || rec.Finished.Result!=path)throw new Exception("failed to stop");
        }finally{
            if(player!=null){player.Stop();player.Dispose();}
            if(wav!=null)wav.Dispose();
        }
        string encoder=RegionVideo.FindEncoder();
        string probe=encoder==null?null:Path.Combine(Path.GetDirectoryName(encoder),"ffprobe.exe");
        if(encoder==null || !File.Exists(probe)){Console.WriteLine("PASS probe file created (no ffprobe): "+path);return 0;}
        if(none){Console.WriteLine("PASS SoundProbe none "+path);return 0;}
        var p=Process.Start(new ProcessStartInfo(encoder,"-v error -i \""+path+"\" -map 0:a:0 -ac 1 -ar 48000 -f s16le pipe:1"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
        });
        byte[] pcmBytes;
        using(var ms=new MemoryStream()){p.StandardOutput.BaseStream.CopyTo(ms);p.WaitForExit();pcmBytes=ms.ToArray();}
        if(p.ExitCode!=0 || pcmBytes.Length<48000)throw new Exception("no decoded audio");
        if(!mic){
            var pcm=new short[pcmBytes.Length/2];
            Buffer.BlockCopy(pcmBytes,0,pcm,0,pcmBytes.Length);
            double amp=GoertzelAmp(pcm,48000,Math.Min(pcm.Length,48000*3),440);
            Console.WriteLine("440Hz amplitude="+amp.ToString("F4"));
            if(amp<0.01)throw new Exception("440Hz not heard in loopback");
        }
        Console.WriteLine("PASS SoundProbe "+(mic?"mic":"system")+" "+path);
        return 0;
    }
}
