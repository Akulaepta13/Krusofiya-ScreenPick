#if !RECORDING_TEST
#error This test must use the synthetic source, never a desktop.
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Drawing=System.Drawing;

static class RecordingTest {
    static void Check(bool value,string name){if(!value)throw new Exception(name);}

    static double GoertzelAmp(short[] samples,int start,int end,double freq,int rate=48000){
        if(end<=start)return 0;
        double w=2.0*Math.PI*freq/rate,coeff=2.0*Math.Cos(w);
        double s1=0,s2=0;
        for(int i=start;i<end;i++){
            double s0=samples[i]/32768.0+coeff*s1-s2;
            s2=s1;s1=s0;
        }
        double power=s1*s1+s2*s2-coeff*s1*s2;
        return 2.0*Math.Sqrt(Math.Max(0,power))/(end-start);
    }

    static double RmsDb(short[] samples,int start,int end){
        if(end<=start)return -120;
        double sum=0;
        for(int i=start;i<end;i++){double v=samples[i]/32768.0;sum+=v*v;}
        return 20.0*Math.Log10(Math.Sqrt(sum/(end-start))+1e-12);
    }

    static void TestArea(){
        var full=new Drawing.Rectangle(0,0,1920,1080);
        Check(RegionVideo.Area(full,new Rect(new Point(0,0),new Point(1919,1079)))==full,"1919x1079 forward");
        Check(RegionVideo.Area(full,new Rect(new Point(1919,1079),new Point(0,0)))==full,"1919x1079 reverse");
        foreach(double dpi in new[]{1.0,1.25,1.5}){
            double w=1920/dpi,h=1080/dpi;
            double sx=w/1920,sy=h/1080;
            Check(RegionVideo.Area(full,new Rect(0,0,(1919/dpi)/sx,(1079/dpi)/sy))==full,"DPI "+dpi);
        }
        var screen=new Drawing.Rectangle(-1920,0,1920,1080);
        Check(RegionVideo.Area(screen,new Rect(0,0,1919,1079))==screen,"negative origin full");
        var area=RegionVideo.Area(screen,new Rect(440.5,10.25,318,180));
        Check(area==new Drawing.Rectangle(-1480,10,319,181),"physical pixel selection");
        var desk=new Drawing.Rectangle(-1920,-120,4480,1560);
        var displays=new[]{new Drawing.Rectangle(0,0,1920,1080),new Drawing.Rectangle(1920,120,2560,1440)};
        Check(RegionVideo.Area(desk,new Rect(0,0,1919,1079),displays)==new Drawing.Rectangle(-1920,-120,1920,1080),"two displays left");
        Check(RegionVideo.Area(desk,new Rect(1920,120,2559,1439),displays)==new Drawing.Rectangle(0,0,2560,1440),"two displays right");
        Check(RegionVideo.Area(desk,new Rect(1900,155,60,35),displays)==new Drawing.Rectangle(-20,35,60,35),"two displays seam");
        Check(RegionVideo.Area(desk,new Rect(1900,155,19,35),displays)==new Drawing.Rectangle(-20,35,20,35),"seam snap right");
        Check(RegionVideo.Input(area).Contains("-offset_x -1480 -offset_y 10 -video_size 319x181 -i desktop"),"secondary screen");
        Check(RegionVideo.Input(new Drawing.Rectangle(23,40,800,460),true).Contains("offset_x=23:offset_y=40:video_size=800x460:"),"direct crop");
        Check(RegionVideo.Input(area,false,60,false).Contains("-framerate 60 -draw_mouse 0"),"GDI 60 fps without cursor");
        Check(RegionVideo.Input(area,true,60,false).EndsWith(":framerate=60:draw_mouse=0"),"DXGI 60 fps without cursor");
        Check(RegionVideo.Input(area,true).EndsWith(":framerate=30:draw_mouse=1"),"DXGI default cursor");
        foreach(var target in new[]{area,new Drawing.Rectangle(-1920,0,980,1080),new Drawing.Rectangle(-720,0,720,1080),
            new Drawing.Rectangle(-1920,360,1920,720)}){
            var bar=RegionVideo.Bar(screen,target,293,60);
            Check(screen.Contains(bar) && !target.IntersectsWith(bar),"control outside video");
        }
        var fullBar=RegionVideo.Bar(screen,screen,293,60);
        Check(screen.Contains(fullBar) && fullBar.Top>screen.Top+screen.Height/2,"visible full-screen stop clear of panel");
        foreach(var bad in new[]{new Rect(0,0,12,70),new Rect(1,1000,134,200)}){
            try{RegionVideo.Area(screen,bad);throw new Exception("invalid selection");}
            catch(ArgumentException){}
        }
    }

    static void TestMixer(){
        var m=new SoundMixer(2);
        m.SetOrigin(10000000L);
        var p0=new float[960*2];
        for(int i=0;i<960*2;i++)p0[i]=0.8f;
        m.Add(0,p0,960,10000000L+200000L);
        m.Add(1,p0,960,10000000L+200000L);
        var chunks=new List<byte[]>();
        m.Pump(10000000L+2000000L,chunks);
        Check(chunks.Count>=1,"mixer emitted gap");
        for(int i=0;i<chunks[0].Length;i++)Check(chunks[0][i]==0,"gap zero filled");
        m.Flush(1920,chunks);
        short maxPeak=0;
        foreach(var c in chunks)
            for(int i=0;i+1<c.Length;i+=2){
                short s=(short)(c[i]|(c[i+1]<<8));
                short a=s==short.MinValue?short.MaxValue:Math.Abs(s);
                if(a>maxPeak)maxPeak=a;
            }
        Check(maxPeak>10000 && maxPeak<=(short)(0.99*32767),"limiter peak "+maxPeak);

        // 10 min of 0.1% drift simulation
        var mDrift=new SoundMixer(1);
        mDrift.SetOrigin(10000000L);
        var pkt=new float[480*2];
        for(int step=0;step<60000;step++){
            long t=10000000L+(long)(step*100000L/1.001);
            mDrift.Add(0,pkt,480,t);
            if(step%10==9){
                chunks.Clear();
                mDrift.Pump(t+2000000L,chunks);
            }
        }
        Check(mDrift.Emitted>48000L*590,"10 min drift pump");

        // Converter: 44.1 kHz mono 1 kHz -> 48 kHz stereo
        var conv=new StereoConverter(44100,1,16,false);
        var raw=new short[4410];
        for(int i=0;i<raw.Length;i++)raw[i]=(short)Math.Round(32767*0.5*Math.Sin(2*Math.PI*1000*i/44100.0));
        float[] stereo=null;
        var h=GCHandle.Alloc(raw,GCHandleType.Pinned);
        int outF;
        try{outF=conv.Convert(h.AddrOfPinnedObject(),raw.Length,ref stereo);}
        finally{h.Free();}
        Check(outF>4750 && outF<=4810,"resampled count "+outF);
        var mono=new short[outF];
        for(int i=0;i<outF;i++)mono[i]=(short)Math.Round(stereo[i*2]*32767);
        Check(GoertzelAmp(mono,0,outF,1000)>0.35,"converter 1kHz");

        // 6ch center kept
        var conv6=new StereoConverter(48000,6,32,true);
        var raw6=new float[6*100];
        for(int i=0;i<100;i++)raw6[i*6+2]=0.5f;
        var h6=GCHandle.Alloc(raw6,GCHandleType.Pinned);
        try{outF=conv6.Convert(h6.AddrOfPinnedObject(),100,ref stereo);}
        finally{h6.Free();}
        Check(outF==100 && Math.Abs(stereo[0]-0.3535f)<0.01 && Math.Abs(stereo[1]-0.3535f)<0.01,"6ch center");
        Console.WriteLine("PASS mixer and converter unit tests");
    }

    [STAThread] static void Main(string[] args){
        if(Array.IndexOf(args,"--english")>=0){
            var english=CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture=english;
            Thread.CurrentThread.CurrentUICulture=english;
        }
        bool longRun=Array.IndexOf(args,"--long")>=0;
        TestArea();
        TestMixer();
        var clock=new WgcRecordingClock();
        long qpc=Stopwatch.Frequency;
        Check(!clock.Observe("[Parsed_showinfo_1] n:0 pts:0 pts_time:0",qpc),"reject unknown WGC time base");
        clock.Observe("[Parsed_showinfo_1] config in time_base: 1/10000000, frame_rate: 90/1",qpc);
        Check(clock.Observe("[Parsed_showinfo_1] n:0 pts:0 pts_time:0",qpc+qpc/4),"initial WGC observation");
        Check(clock.Observe("[Parsed_showinfo_1] n:1 pts:5000000 pts_time:0.5",qpc+qpc/2+qpc/100),"steady WGC observation");
        Check(clock.Origin==qpc+qpc/100,"late first message does not trim an extra quarter second");
        var crop=RegionVideo.NvencSource(new Drawing.Rectangle(-1920,0,1920,1080),new Drawing.Rectangle(-1480,10,319,181),
            new IntPtr(32768),false);
        Check(crop=="gfxcapture=hmonitor=32768:max_framerate=90:capture_cursor=0:crop_left=440:crop_top=10:crop_right=1161:crop_bottom=889:width=320:height=182","NVENC monitor crop");
        var root=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rec3")).FullName;
        var area=new Drawing.Rectangle(-1480,10,319,181);
        var exe=RegionVideo.FindEncoder();
        if(Array.IndexOf(args,"--stall")>=0){
            Check(exe!=null && File.Exists(Path.Combine(Path.GetDirectoryName(exe),"ffprobe.exe")),"FFmpeg and ffprobe required");
            VerifyEncoderPause(root,area);
            VerifyStopWithBacklog(root,area,Path.Combine(Path.GetDirectoryName(exe),"ffprobe.exe"));
            return;
        }
        if(Array.IndexOf(args,"--nvenc")>=0){
            Check(exe!=null,"FFmpeg required for NVENC integration test");
            VerifyAudioMode(root,area,false,false,3,"nvenc-silent",true);
            VerifyAudioMode(root,area,true,true,4,"nvenc-sound",true);
            return;
        }
        if(!longRun && exe!=null)foreach(var fps in new[]{30,60})Encode(exe,root,area,fps);
        if(!RegionVideo.MediaAvailable()){Console.WriteLine("Windows media unavailable, native test skipped");return;}

        if(longRun){
            VerifyAudioMode(root,area,true,true,600,"long-10m");
            return;
        }

        var cancel=new TaskCompletionSource<bool>();
        var emptyPath=Path.Combine(root,Guid.NewGuid().ToString("N")+".mp4");
        var cancelSound=new SoundCapture(true,false);
        var cancelled=new RegionVideo(null,emptyPath,area,false,30,false,cancel.Task,cancelSound);
        cancel.SetResult(false);
        Check(cancelled.Finished.Wait(12000) && cancelled.Finished.Result==null && !File.Exists(emptyPath) && cancelSound.Opened==0,"countdown cancel with sound");

        foreach(var fps in new[]{30,60})Encode(null,root,area,fps);
        if(exe!=null){
            VerifyDecodedEdges(root,new Drawing.Rectangle(0,0,1920,1080));
            VerifyDecodedEdges(root,area);
        }

        // Audio modes integration
        VerifyAudioMode(root,area,false,false,3,"none");
        VerifyAudioMode(root,area,true,false,4,"system");
        VerifyAudioMode(root,area,false,true,4,"mic");
        VerifyAudioMode(root,area,true,true,4,"both");
        if(exe!=null && File.Exists(Path.Combine(Path.GetDirectoryName(exe),"ffprobe.exe")))VerifyEncoderPause(root,area);

        // Mic failure test
        SoundCapture.TestFailMic=true;
        try{
            var failPath=Path.Combine(root,Guid.NewGuid().ToString("N")+".mp4");
            var failSound=new SoundCapture(false,true);
            var failRec=new RegionVideo(null,failPath,area,false,30,false,null,failSound);
            bool faulted=false;
            try{failRec.Finished.Wait(10000);}
            catch(AggregateException ae){faulted=ae.InnerException is SoundException;}
            Check(faulted && !File.Exists(failPath) && failSound.Opened==0,"mic failure");
        }finally{SoundCapture.TestFailMic=false;}

        string sample=VerifyDeviceLoss(root,area,exe,true,false);
        VerifyDeviceLoss(root,area,exe,false,true);
        VerifyDeviceLoss(root,area,exe,true,true);
        if(exe!=null)VerifyNvencSave(sample,exe);

        // Immediate stop after start
        var immPath=Path.Combine(root,Guid.NewGuid().ToString("N")+".mp4");
        var immRec=new RegionVideo(null,immPath,area,false,30,false,null,new SoundCapture(true,true));
        Check(SpinWait.SpinUntil(()=>immRec.Elapsed.IsRunning || immRec.Finished.IsCompleted,10000),"imm first sample");
        immRec.Stop();
        Check(immRec.Finished.Wait(6000),"immediate stop <=6s");
        Console.WriteLine("PASS all RecordingTest checks");
    }

    static string VerifyDeviceLoss(string root,Drawing.Rectangle area,string exe,bool loseSystem,bool loseMic){
        var path=Path.Combine(root,Guid.NewGuid().ToString("N")+".mp4");
        var sound=new SoundCapture(true,true);
        string previous=Ui.Russian?"Предыдущее предупреждение.":"Previous warning.";
        sound.SetWarning(previous);
        var sys=Motion.RecordingIcon(true,System.Windows.Media.Brushes.White);
        var mic=Motion.RecordingIcon(false,System.Windows.Media.Brushes.White);
        string fullScreen=Ui.Russian?"Весь экран":"Full screen";
        var size=new System.Windows.Controls.TextBlock{Text=fullScreen};
        var firstSys=sys.Data;
        var firstMic=mic.Data;
        SoundCapture.TestLoseSystemAfterMs=loseSystem?800:0;
        SoundCapture.TestLoseMicAfterMs=loseMic?950:0;
        var rec=new RegionVideo(null,path,area,false,30,false,null,sound);
        try{
            Motion.UpdateRecordingSound(sound,sys,mic,size);
            Check(size.Text==fullScreen,"previous warning does not mark healthy sources lost");
            Check(SpinWait.SpinUntil(()=>sound.SystemLost==loseSystem && sound.MicLost==loseMic,10000),"device loss observed");
            Motion.UpdateRecordingSound(sound,sys,mic,size);
            string expected=loseSystem && loseMic?"Без звука":loseSystem?"Нет звука\nкомпьютера":"Микрофон\nнедоступен";
            Check(!rec.Finished.IsCompleted && size.Text==Ui.T(expected),"timer warning before stop");
            Check((firstSys!=sys.Data)==loseSystem && (firstMic!=mic.Data)==loseMic,"only lost icons change");
            Check(sys.ToolTip.ToString()==Ui.T(loseSystem?"Запись звука компьютера прервалась":"Записывается звук компьютера") &&
                mic.ToolTip.ToString()==Ui.T(loseMic?"Запись микрофона прервалась":"Записывается микрофон"),"truthful timer hints");
            Thread.Sleep(1400);
        }finally{
            rec.Stop();
            SoundCapture.TestLoseSystemAfterMs=SoundCapture.TestLoseMicAfterMs=0;
        }
        Check(rec.Finished.Wait(6000) && rec.Finished.Result==path && File.Exists(path),"loss graceful stop");
        Check(rec.SoundWarning.Contains(previous) &&
            rec.SoundWarning.Contains(Ui.Russian?"Запись звука компьютера прервалась.":"System audio recording interrupted.")==loseSystem &&
            rec.SoundWarning.Contains(Ui.Russian?"Запись микрофона прервалась.":"Microphone recording interrupted.")==loseMic,
            "loss warning survives other warnings");
        if(exe!=null){
            var bytes=RunToolBytes(exe,"-v error -i \""+path+"\" -map 0:a:0 -ac 1 -ar 48000 -f s16le pipe:1");
            var pcm=new short[bytes.Length/2];
            Buffer.BlockCopy(bytes,0,pcm,0,bytes.Length);
            Check(pcm.Length>=96000,"audio timeline retained");
            foreach(int hz in new[]{440,1000}){
                bool lost=hz==440?loseSystem:loseMic;
                double before=GoertzelAmp(pcm,19200,33600,hz),after=GoertzelAmp(pcm,76800,96000,hz);
                Check(before>.05 && (lost?after<.01:after>.05),"tone "+hz+" before="+before+" after="+after);
            }
        }
        Console.WriteLine("PASS device loss system="+loseSystem+" mic="+loseMic);
        return path;
    }

    static void VerifyNvencSave(string sample,string exe){
        var video=sample+".video.mp4";
        var audio=sample+".audio.m4a";
        RunTool(exe,"-v error -n -i \""+sample+"\" -map 0:v:0 -c:v copy \""+video+"\" -map 0:a:0 -c:a aac -b:a 160k \""+audio+"\"");
        foreach(string mode in new[]{"success","timeout","launch","error","collision"}){
            string path=sample+"-"+mode+".mp4",v=path+".part.mp4",a=path+".part.m4a";
            var separate=Path.ChangeExtension(path,".m4a");
            File.Copy(video,v);
            File.Copy(audio,a);
            if(mode=="error")Directory.CreateDirectory(Path.ChangeExtension(v,".mux.mp4"));
            if(mode=="collision")File.WriteAllText(separate,"existing");
            var warning=RegionVideo.SaveNvencAudio(mode=="launch"?exe+".missing":exe,path,v,a,
                mode=="collision"?-1:0,mode=="timeout"?0:15000);
            Check(File.Exists(path) && !File.Exists(v),mode+" video saved");
            if(mode=="success"){
                Check(warning==null && !File.Exists(a) && !File.Exists(separate),"successful mux cleanup");
            }else{
                if(mode=="collision"){
                    Check(File.ReadAllText(separate)=="existing","do not overwrite a previous M4A");
                    separate=a;
                }
                Check(warning!=null && warning.Contains(Path.GetFileName(separate)),mode+" audio location");
                Check(new FileInfo(separate).Length==new FileInfo(audio).Length,mode+" complete M4A");
                Check(new FileInfo(path).Length==new FileInfo(video).Length,mode+" original video");
            }
            var decode=mode=="success"?path:separate;
            var pcm=RunToolBytes(exe,"-v error -i \""+decode+"\" -map 0:a:0 -ac 1 -ar 48000 -f s16le pipe:1");
            Check(pcm.Length>=192000,mode+" decodable audio");
            Console.WriteLine("PASS NVENC save "+mode);
        }
    }

    static string RunTool(string exe,string args){
        var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true});
        string s=p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Check(p.ExitCode==0,"tool failed: "+exe+" "+args);
        return s;
    }

    static byte[] RunToolBytes(string exe,string args){
        var p=Process.Start(new ProcessStartInfo(exe,args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true});
        using(var ms=new MemoryStream()){
            p.StandardOutput.BaseStream.CopyTo(ms);
            p.WaitForExit();
            Check(p.ExitCode==0,"tool failed: "+exe+" "+args);
            return ms.ToArray();
        }
    }

    static void VerifyEncoderPause(string root,Drawing.Rectangle area){
        RegionVideo.TestVideoRequest=ms=>{
            if(ms<2750)return;
            RegionVideo.TestVideoRequest=null;
            Thread.Sleep(333);
        };
        try{
            VerifyAudioMode(root,area,true,true,4,"stall");
            Check(RegionVideo.TestVideoRequest==null,"encoder did not stall");
        }finally{RegionVideo.TestVideoRequest=null;}
    }
    static void VerifyStopWithBacklog(string root,Drawing.Rectangle area,string probe){
        var path=Path.Combine(root,Guid.NewGuid().ToString("N")+".mp4");
        using(var paused=new ManualResetEventSlim())
        using(var resume=new ManualResetEventSlim()){
            RegionVideo.TestVideoRequest=ms=>{
                if(ms<400)return;
                RegionVideo.TestVideoRequest=null;
                paused.Set();
                resume.Wait(5000);
            };
            var rec=new RegionVideo(null,path,area,false,30,false,null,new SoundCapture(true,true));
            double stopped;
            try{
                Check(paused.Wait(5000),"waiting for encoder pause");
                Thread.Sleep(800); // Exceed the half-second backlog before Stop.
                stopped=rec.Elapsed.Elapsed.TotalSeconds;
                rec.Stop();
                Thread.Sleep(350);
            }finally{RegionVideo.TestVideoRequest=null;resume.Set();rec.Stop();}
            Check(rec.Finished.Wait(6000) && rec.Finished.Result==path,"stop with full video queue");
            var streams=RunTool(probe,"-v error -show_entries stream=duration -of csv=p=0 \""+path+"\"")
                .Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            Check(streams.Length==2,"two streams after stalled stop");
            foreach(string duration in streams)
                Check(Math.Abs(double.Parse(duration,CultureInfo.InvariantCulture)-stopped)<=.15,"stalled stop "+duration+" vs "+stopped);
            Console.WriteLine("PASS both streams end at Stop while the video queue is full");
        }
    }
    static void VerifyAudioMode(string root,Drawing.Rectangle area,bool sys,bool mic,int seconds,string label,bool nvenc=false){
        var path=Path.Combine(root,"audio-"+label+"-"+Guid.NewGuid().ToString("N")+".mp4");
        var sound=(sys||mic)?new SoundCapture(sys,mic):null;
        var encoder=RegionVideo.FindEncoder();
        var rec=new RegionVideo(nvenc?encoder:null,path,area,false,nvenc?60:30,false,null,sound,
            nvenc?area:(Drawing.Rectangle?)null);
        try{
            Check(SpinWait.SpinUntil(()=>rec.Elapsed.IsRunning || rec.Finished.IsCompleted,10000),label+" start");
            Thread.Sleep(seconds*1000);
            Check(!rec.Finished.IsCompleted,label+" running");
        }finally{rec.Stop();}
        Check(rec.Finished.Wait(15000) && rec.Finished.Result==path,label+" stop");
        if(nvenc)Check(rec.SoundWarning==null,label+" warning: "+rec.SoundWarning);
        string probe=encoder==null?null:Path.Combine(Path.GetDirectoryName(encoder),"ffprobe.exe");
        if(encoder==null || !File.Exists(probe)){
            Console.WriteLine("SKIP ffprobe verification for "+label);
            return;
        }
        string vStream=RunTool(probe,"-v error -select_streams v:0 -show_entries stream=codec_name,duration -of csv=p=0 \""+path+"\"").Trim();
        string aStream=RunTool(probe,"-v error -select_streams a:0 -show_entries stream=codec_name,sample_rate,channels,duration -of csv=p=0 \""+path+"\"").Trim();
        if(!sys && !mic){
            Check(vStream.StartsWith("h264,") && string.IsNullOrEmpty(aStream),"none mode has video only: "+vStream+" / "+aStream);
            Console.WriteLine("PASS audio mode "+label);
            return;
        }
        Check(vStream.StartsWith("h264,") && aStream.StartsWith("aac,48000,2,"),"streams: "+vStream+" | "+aStream);
        double vDur=double.Parse(vStream.Split(',')[1],CultureInfo.InvariantCulture);
        double aDur=double.Parse(aStream.Split(',')[3],CultureInfo.InvariantCulture);
        Check(Math.Abs(aDur-vDur)<=0.15,"duration diff "+aDur+" vs "+vDur);

        byte[] pcmBytes=RunToolBytes(encoder,"-v error -i \""+path+"\" -map 0:a:0 -ac 1 -ar 48000 -f s16le pipe:1");
        var pcm=new short[pcmBytes.Length/2];
        Buffer.BlockCopy(pcmBytes,0,pcm,0,pcmBytes.Length);
        int sFrom=(int)(1.6*48000),sTo=Math.Min(pcm.Length,(int)(2.8*48000));
        double amp440=GoertzelAmp(pcm,sFrom,sTo,440);
        double amp1000=GoertzelAmp(pcm,sFrom,sTo,1000);
        Check(sys?(amp440>0.05):(amp440<0.01),label+" 440Hz="+amp440.ToString("F4"));
        Check(mic?(amp1000>0.05):(amp1000<0.01),label+" 1000Hz="+amp1000.ToString("F4"));
        if(sys && !mic){
            double db1=RmsDb(pcm,(int)(0.05*48000),(int)(0.25*48000));
            double db2=RmsDb(pcm,(int)(1.1*48000),(int)(1.4*48000));
            Check(db1<-50 && db2<-50,"silence rms "+db1.ToString("F1")+" "+db2.ToString("F1"));
        }

        // Sync check: video flash frames vs 3 kHz audio bursts
        if(sys && !nvenc){
            var vTimeLines=RunTool(probe,"-v error -select_streams v:0 -show_entries frame=best_effort_timestamp_time -of csv=p=0 \""+path+"\"")
                .Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
            if(label=="stall"){
                double previous=0,worst=0;
                foreach(string stamp in vTimeLines){
                    double time=double.Parse(stamp,CultureInfo.InvariantCulture);
                    if(time>=2.7 && previous<=3.2)worst=Math.Max(worst,time-previous);
                    previous=time;
                }
                Check(worst>0 && worst<=.100001,"video gap during encoder pause, ms="+worst*1000);
                Console.WriteLine("PASS worst frame interval during 333 ms encoder pause: {0:F1} ms",worst*1000);
            }
            byte[] gray=RunToolBytes(encoder,"-v error -i \""+path+"\" -vf scale=16:16 -fps_mode passthrough -f rawvideo -pix_fmt gray pipe:1");
            var aFirstStr=RunTool(probe,"-v error -select_streams a:0 -read_intervals %+#1 -show_entries frame=best_effort_timestamp_time -of csv=p=0 \""+path+"\"").Trim();
            double aBase=string.IsNullOrEmpty(aFirstStr)?0:double.Parse(aFirstStr,CultureInfo.InvariantCulture);
            var flashes=new List<double>();
            bool prevBright=false;
            for(int f=0;f<vTimeLines.Length && (f+1)*256<=gray.Length;f++){
                int sum=0;for(int p=0;p<256;p++)sum+=gray[f*256+p];
                bool bright=(sum/256.0)>180;
                double t=double.Parse(vTimeLines[f],CultureInfo.InvariantCulture);
                if(bright && !prevBright && t>=0.4)flashes.Add(t);
                prevBright=bright;
            }
            double maxDeltaMs=0,firstDeltaMs=0,lastDeltaMs=0;
            int matched=0;
            foreach(double vt in flashes){
                int c=(int)((vt-aBase)*48000);
                int lo=Math.Max(0,c-12000),hi=Math.Min(pcm.Length-480,c+12000);
                double bestAmp=0,bestT=0;
                for(int pos=lo;pos<hi;pos+=240){
                    double a3k=GoertzelAmp(pcm,pos,pos+480,3000);
                    if(a3k>bestAmp){bestAmp=a3k;bestT=aBase+pos/48000.0;}
                }
                if(bestAmp>0.15){
                    double dMs=Math.Abs(bestT-vt)*1000.0;
                    if(matched==0)firstDeltaMs=dMs;
                    lastDeltaMs=dMs;
                    if(dMs>maxDeltaMs)maxDeltaMs=dMs;
                    matched++;
                }
            }
            Check(matched>=2,"sync bursts matched="+matched);
            Check(maxDeltaMs<=100.0,"sync max delta "+maxDeltaMs.ToString("F1")+" ms");
            Console.WriteLine("PASS audio mode "+label+" sync max="+maxDeltaMs.ToString("F1")+"ms (first="+firstDeltaMs.ToString("F1")+"ms, last="+lastDeltaMs.ToString("F1")+"ms)");
        }else{
            Console.WriteLine("PASS audio mode "+label);
        }
    }

    static void VerifyDecodedEdges(string root,Drawing.Rectangle rect){
        var path=Path.Combine(root,"edges-"+rect.Width+"x"+rect.Height+"-"+Guid.NewGuid().ToString("N")+".mp4");
        var rec=new RegionVideo(null,path,rect,false,30,false);
        try{
            Check(SpinWait.SpinUntil(()=>rec.Elapsed.IsRunning || rec.Finished.IsCompleted,10000),"edges start "+rect.Width+"x"+rect.Height);
            Thread.Sleep(600);
        }finally{rec.Stop();}
        Check(rec.Finished.Wait(10000) && rec.Finished.Result==path,"edges stop "+rect.Width+"x"+rect.Height);
        string encoder=RegionVideo.FindEncoder();
        int w=(rect.Width+1)&~1,h=(rect.Height+1)&~1;
        byte[] rgb=RunToolBytes(encoder,"-v error -i \""+path+"\" -vf \"select=eq(n\\,1)\" -frames:v 1 -f rawvideo -pix_fmt rgb24 pipe:1");
        Check(rgb.Length==w*h*3,"decoded rgb size "+rgb.Length+" expected "+(w*h*3));
        Func<int,int,int[]> px=(x,y)=>{
            int p=(y*w+x)*3;
            return new[]{(int)rgb[p],(int)rgb[p+1],(int)rgb[p+2]};
        };
        int aw=rect.Width,ah=rect.Height;
        var tl=px(0,0);Check(tl[0]>130 && tl[1]<tl[0]-55 && tl[2]<tl[0]-55,"TL "+string.Join(",",tl));
        var tr=px(aw-1,0);Check(tr[1]>130 && tr[0]<tr[1]-55 && tr[2]<tr[1]-55,"TR "+string.Join(",",tr));
        var bl=px(0,ah-1);Check(bl[2]>130 && bl[0]<bl[2]-55 && bl[1]<bl[2]-55,"BL "+string.Join(",",bl));
        var br=px(aw-1,ah-1);Check(br[0]>130 && br[1]>130 && br[2]<br[0]-55 && br[2]<br[1]-55,"BR "+string.Join(",",br));
        var top=px(aw/2,0);Check(top[1]>130 && top[2]>130 && top[0]<top[1]-55 && top[0]<top[2]-55,"Top "+string.Join(",",top));
        var bot=px(aw/2,ah-1);Check(bot[0]>130 && bot[2]>130 && bot[1]<bot[0]-55 && bot[1]<bot[2]-55,"Bottom "+string.Join(",",bot));
        var left=px(0,ah/2);Check(left[0]>130 && left[1]>=75 && left[1]<=205 && left[2]<left[0]-55,"Left "+string.Join(",",left));
        var right=px(aw-1,ah/2);Check(right[1]>130 && right[2]>=75 && right[2]<=205 && right[0]<right[1]-55,"Right "+string.Join(",",right));
        Console.WriteLine("PASS decoded edges "+rect.Width+"x"+rect.Height+" (encoded "+w+"x"+h+")");
    }

    static void Encode(string exe,string root,Drawing.Rectangle area,int fps){
        var path=Path.Combine(root,"Синтетический тест "+Guid.NewGuid().ToString("N")+".mp4");
        try{new RegionVideo(exe,path,area,false,0);throw new Exception("invalid fps");}
        catch(ArgumentOutOfRangeException){}
        Check(!File.Exists(path),"invalid settings left a file");
        var video=new RegionVideo(exe,path,area,true,fps,false);
        try {
            Check(SpinWait.SpinUntil(()=>video.Elapsed.IsRunning || video.Finished.IsCompleted,10000),"first sample");
            Thread.Sleep(1800);
            Check(!video.Finished.IsCompleted,"encoder terminated unexpectedly");
        }finally{video.Stop();video.Stop();}
        Check(video.Finished.Wait(6000) && video.Finished.Result==path,"graceful stop");
        var length=new FileInfo(path).Length;
        try{new RegionVideo(exe,path,area);throw new Exception("file overwritten");}
        catch(IOException){}
        Check(length>1024 && new FileInfo(path).Length==length,"output file changed");
        var encoder=exe??RegionVideo.FindEncoder();
        string probe=encoder==null?null:Path.Combine(Path.GetDirectoryName(encoder),"ffprobe.exe");
        if(!File.Exists(probe)){
            using(var file=File.OpenRead(path)){
                file.Position=4;
                using(var reader=new BinaryReader(file))Check(new string(reader.ReadChars(4))=="ftyp","invalid MP4 header");
            }
            Console.WriteLine("Recording OK, MP4 header only (ffprobe unavailable)");return;
        }
        var info=new ProcessStartInfo(probe,"-v error -show_entries stream=codec_name,width,height,pix_fmt,avg_frame_rate -of csv=p=0 \""+path+"\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
        };
        using(var process=Process.Start(info)){
            var result=process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            Check(process.ExitCode==0 && result.StartsWith("h264,320,182,yuv420p,") &&
                (exe==null || result.EndsWith(","+fps+"/1")),"invalid MP4: "+result);
            Console.WriteLine("Recording OK "+result+" "+length+" bytes, "+path);
        }
    }
}
