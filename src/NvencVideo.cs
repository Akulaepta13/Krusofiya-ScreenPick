using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Drawing=System.Drawing;

internal sealed partial class RegionVideo {
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Drawing.Point point,uint flags);
    const string PcmInput="-f s16le -ar 48000 -ac 2";
    const string NvencDevice="-init_hw_device d3d11va=capture:,vendor_id=0x10de -filter_hw_device capture";

    internal static string NvencSource(Drawing.Rectangle monitor,Drawing.Rectangle area,IntPtr handle,bool cursor){
        if(!monitor.Contains(area)||area.Width<16||area.Height<16||handle==IntPtr.Zero)
            throw new ArgumentException("Для NVIDIA NVENC выберите область на одном экране.");
        return string.Format(CultureInfo.InvariantCulture,
            "gfxcapture=hmonitor={0}:max_framerate=90:capture_cursor={1}:crop_left={2}:crop_top={3}"+
            ":crop_right={4}:crop_bottom={5}:width={6}:height={7}",
            handle.ToInt64(),cursor?1:0,area.Left-monitor.Left,area.Top-monitor.Top,
            monitor.Right-area.Right,monitor.Bottom-area.Bottom,(area.Width+1)&~1,(area.Height+1)&~1);
    }

    static Process StartNvencProcess(string exe,string arguments,bool input,Action<string> log){
        var process=new Process{StartInfo=new ProcessStartInfo(exe,arguments){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe),
            RedirectStandardInput=input,RedirectStandardError=true}};
        process.ErrorDataReceived+=(s,e)=>{if(e.Data!=null)log(e.Data);};
        try{
            if(!process.Start())throw new IOException("FFmpeg не запустился.");
            try{process.BeginErrorReadLine();}catch{StopNvencProcess(process);throw;}
            return process;
        }catch{process.Dispose();throw;}
    }
    static void StopNvencProcess(Process process){
        if(process.HasExited)return;
        try{process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){if(!process.HasExited)throw;}
    }
    static string NvencPath(string path){return "\""+path+"\"";}

    Task<string> RecordNvenc(string exe,string path,Drawing.Rectangle monitor,Drawing.Rectangle area,int fps,bool cursor,SoundCapture sound){
        return Task.Run(delegate{
            var partial=path+".partial-"+Guid.NewGuid().ToString("N");
            var videoPath=partial+".mp4";
            var audioPath=partial+".m4a";
            var muxPath=partial+".mux.mp4";
            Process audio=null;
            var clock=new WgcRecordingClock();
            long audioStart=0;
            string audioError=null;
            bool saved=false;
            string detail=null;
            try{
                if(Stopping)return null;
                if(sound!=null){
                    audio=StartNvencProcess(exe,"-hide_banner -loglevel error -n "+PcmInput+
                        " -i pipe:0 -c:a aac -b:a 160k "+NvencPath(audioPath),true,line=>audioError=line);
                    var input=audio.StandardInput;
                    long written=0;
                    sound.Start((bytes,index)=>{
                        try{
                            if(written!=index)throw new IOException("Потеряна часть звуковой дорожки.");
                            input.BaseStream.Write(bytes,0,bytes.Length);
                            written+=bytes.Length/4;
                        }catch(IOException ex){audioError=ex.Message;}
                    },delegate{try{input.Close();}catch(IOException ex){audioError=ex.Message;}});
                    audioStart=Stopwatch.GetTimestamp();
                    sound.SetOrigin(audioStart);
                }
#if RECORDING_TEST
                string source=string.Format(CultureInfo.InvariantCulture,"-re -f lavfi -i testsrc2=s={0}x{1}:r=90",
                    (area.Width+1)&~1,(area.Height+1)&~1);
                string graph="format=bgra,hwupload,settb=1/10000000,showinfo=checksum=0";
#else
                string source="";
                string graph=NvencSource(monitor,area,MonitorFromPoint(area.Location,0),cursor)+",showinfo=checksum=0";
#endif
                string args=string.Format(CultureInfo.InvariantCulture,
                    "-hide_banner -loglevel info -nostats -n {0} {1} -filter_complex \"{2},fps={3}[v]\""+
                    " -map [v] -an -c:v h264_nvenc -preset p4 -tune hq -b:v 20736k -bf 0"+
                    " -g {3} -movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 {4}",
                    NvencDevice,source,graph,fps,NvencPath(videoPath));
                using(var current=StartNvencProcess(exe,args,true,line=>{
                    if(clock.Observe(line,Stopwatch.GetTimestamp())&&!Elapsed.IsRunning)Elapsed.Start();
                    if(line.IndexOf("Parsed_showinfo",StringComparison.Ordinal)<0)detail=line;
                })){
                    encoder=current;
                    if(Stopping)RequestFinish();
                    var startup=Stopwatch.StartNew();
                    try{
                        while(!current.WaitForExit(250)){
                            if(!Elapsed.IsRunning && startup.ElapsedMilliseconds>=10000)StopNvencProcess(current);
                        }
                        current.WaitForExit();
                        if(!Elapsed.IsRunning || !File.Exists(videoPath) || new FileInfo(videoPath).Length<1024){
                            if(Stopping)return null;
                            throw new IOException("NVIDIA NVENC не запустился. Проверьте драйвер и FFmpeg с поддержкой WGC."+(
                                string.IsNullOrWhiteSpace(detail)?"":" ("+detail+")"));
                        }
                        if(!Stopping || current.ExitCode!=0)SoundWarning="Запись завершилась раньше. Сохранена доступная часть.";
                    }finally{
                        encoder=null;
                        StopNvencProcess(current);
                    }
                }

                if(sound!=null){
                    sound.Finish((long)((Stopwatch.GetTimestamp()-audioStart)*(double)SoundMixer.Rate/Stopwatch.Frequency));
                    if(!audio.WaitForExit(6000))StopNvencProcess(audio);
                    audio.WaitForExit();
                    if(audio.ExitCode!=0 || audioError!=null || clock.Origin<audioStart){
                        SoundWarning="Видео сохранено без звука. Не удалось синхронизировать дорожку.";
                    }else{
                        double trim=(clock.Origin-audioStart)/(double)Stopwatch.Frequency;
                        string mux=string.Format(CultureInfo.InvariantCulture,
                            "-nostdin -hide_banner -loglevel error -n -i {0} -i {1}"+
                            " -map 0:v:0 -map 1:a:0 -c:v copy -c:a aac -b:a 160k"+
                            " -af \"atrim=start={2:F6},asetpts=PTS-STARTPTS,apad\" -shortest {3}",
                            NvencPath(videoPath),NvencPath(audioPath),trim,NvencPath(muxPath));
                        using(var merge=StartNvencProcess(exe,mux,false,line=>audioError=line)){
                            if(!merge.WaitForExit(45000))StopNvencProcess(merge);
                            merge.WaitForExit();
                            if(merge.ExitCode==0 && File.Exists(muxPath) && new FileInfo(muxPath).Length>=1024){
                                File.Move(muxPath,path);
                                saved=true;
                                SoundWarning=SoundWarning??sound.Warning;
                                return path;
                            }
                            SoundWarning="Видео сохранено без звука. Не удалось собрать дорожку.";
                        }
                    }
                }
                File.Move(videoPath,path);
                saved=true;
                return path;
            }finally{
                if(audio!=null)StopNvencProcess(audio);
                if(sound!=null)sound.Dispose();
                if(audio!=null)audio.Dispose();
                if(saved || !Elapsed.IsRunning){
                    foreach(var known in new[]{videoPath,audioPath,muxPath})
                        try{File.Delete(known);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        });
    }
}

internal sealed class WgcRecordingClock {
    static readonly Regex FramePts=new Regex(@"\bn:\s*\d+\s+pts:\s*(\d+)\s+pts_time:",RegexOptions.CultureInvariant);
    bool qpcTimeBase;
    internal long Origin {get;private set;}

    internal WgcRecordingClock(){Origin=long.MaxValue;}

    internal bool Observe(string line,long received){
        if(line.IndexOf("Parsed_showinfo",StringComparison.Ordinal)<0)return false;
        if(line.Contains("config in time_base:"))qpcTimeBase=line.Contains("config in time_base: 1/10000000,");
        if(!qpcTimeBase)return false;
        var match=FramePts.Match(line);
        long pts;
        if(!match.Success || !long.TryParse(match.Groups[1].Value,NumberStyles.None,CultureInfo.InvariantCulture,out pts))return false;
        // shortcut: the minimum receipt bound estimates WGC QPC until the source exposes absolute timestamps.
        Origin=Math.Min(Origin,received-(long)Math.Round(pts*(double)Stopwatch.Frequency/TimeSpan.TicksPerSecond));
        return true;
    }
}
