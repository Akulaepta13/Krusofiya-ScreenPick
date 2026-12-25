using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Drawing=System.Drawing;

internal sealed partial class RegionVideo {
#if !RECORDING_TEST
    [StructLayout(LayoutKind.Sequential)] struct CursorInfo {
        public int Size,Flags;
        public IntPtr Handle;
        public Drawing.Point Position;
    }
    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
    static void CopyCursor(IntPtr dc,Drawing.Rectangle area){
        var info=new CursorInfo{Size=Marshal.SizeOf(typeof(CursorInfo))};
        if(!GetCursorInfo(ref info) || info.Flags!=1 || info.Handle==IntPtr.Zero)return;
        using(var pointer=new System.Windows.Forms.Cursor(info.Handle))
        using(var g=Drawing.Graphics.FromHdc(dc)){
            var hot=pointer.HotSpot;
            g.SetClip(new Drawing.Rectangle(Drawing.Point.Empty,area.Size));
            pointer.Draw(g,new Drawing.Rectangle(info.Position.X-area.Left-hot.X,info.Position.Y-area.Top-hot.Y,
                pointer.Size.Width,pointer.Size.Height));
        }
    }
#endif
    static MediaStreamSample CreateAudioSample(byte[] bytes,long frameIndex){
        int frames=bytes.Length/4;
        long pts=frameIndex*TimeSpan.TicksPerSecond/SoundMixer.Rate;
        long endPts=(frameIndex+frames)*TimeSpan.TicksPerSecond/SoundMixer.Rate;
        using(var writer=new Windows.Storage.Streams.DataWriter()){
            writer.WriteBytes(bytes);
            var sample=MediaStreamSample.CreateFromBuffer(writer.DetachBuffer(),TimeSpan.FromTicks(pts));
            sample.Duration=TimeSpan.FromTicks(endPts-pts);
            return sample;
        }
    }
    // Use the OS media pipeline when there is no separate FFmpeg installation.
    Task<string> RecordWindows(FileStream file,Drawing.Rectangle area,int fps,bool cursor,Task<bool> start,SoundCapture sound){
        return Task.Run(async delegate {
            int width=(area.Width+1)&~1,height=(area.Height+1)&~1;
            var pool=new ConcurrentStack<byte[]>();
            var clock=Elapsed;
            long next=0;
            Exception captureError=null;
            var path=file.Name;
#if RECORDING_TEST
            var syntheticFrame=new byte[checked(width*height*4)];
            for(int i=0;i<syntheticFrame.Length;i+=4){syntheticFrame[i]=16;syntheticFrame[i+1]=16;syntheticFrame[i+2]=16;syntheticFrame[i+3]=255;}
            int aw=Math.Min(area.Width,width),ah=Math.Min(area.Height,height);
            Action<int,int,int,int,byte,byte,byte> paint=(x0,y0,x1,y1,b,g,r)=>{
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++){
                    int p=((height-1-y)*width+x)*4;
                    syntheticFrame[p]=b;syntheticFrame[p+1]=g;syntheticFrame[p+2]=r;syntheticFrame[p+3]=255;
                }
            };
            paint(0,0,11,11,0,0,255);
            paint(aw-12,0,aw-1,11,0,255,0);
            paint(0,ah-12,11,ah-1,255,0,0);
            paint(aw-12,ah-12,aw-1,ah-1,0,255,255);
            paint(12,0,aw-13,5,255,255,0);
            paint(12,ah-6,aw-13,ah-1,255,0,255);
            paint(0,12,5,ah-13,0,140,255);
            paint(aw-6,12,aw-1,ah-13,140,255,0);
#endif
            var audioLock=new object();
            var audioQueue=sound==null?null:new System.Collections.Generic.Queue<Tuple<byte[],long>>();
            bool audioEnded=false;
            MediaStreamSourceSampleRequest pendingAudioReq=null;
            MediaStreamSourceSampleRequestDeferral pendingAudioDef=null;
            int soundFinished=0;
            Action finishSound=delegate{
                if(sound!=null && Interlocked.Exchange(ref soundFinished,1)==0)
                    sound.Finish(Interlocked.Read(ref next)*SoundMixer.Rate/fps);
            };
            Action<byte[],long> onChunk=(bytes,frameIndex)=>{
                MediaStreamSourceSampleRequest req=null;
                MediaStreamSourceSampleRequestDeferral def=null;
                lock(audioLock){
                    if(pendingAudioReq!=null){
                        req=pendingAudioReq;def=pendingAudioDef;
                        pendingAudioReq=null;pendingAudioDef=null;
                    }else if(!audioEnded){
                        if(audioQueue.Count>=150){
                            audioQueue.Dequeue();
                            sound.SetWarning("Переполнение очереди звука. Часть аудио пропущена.");
                        }
                        audioQueue.Enqueue(Tuple.Create(bytes,frameIndex));
                    }
                }
                if(req!=null){
                    try{req.Sample=CreateAudioSample(bytes,frameIndex);}
                    finally{def.Complete();}
                }
            };
            Action onEnd=delegate{
                MediaStreamSourceSampleRequest req=null;
                MediaStreamSourceSampleRequestDeferral def=null;
                lock(audioLock){
                    audioEnded=true;
                    if(pendingAudioReq!=null){
                        req=pendingAudioReq;def=pendingAudioDef;
                        pendingAudioReq=null;pendingAudioDef=null;
                    }
                }
                if(req!=null){
                    try{req.Sample=null;}
                    finally{def.Complete();}
                }
            };
            try{
                using(file)
                using(var output=(Windows.Storage.Streams.IRandomAccessStream)(object)file.AsRandomAccessStream()){
                    var format=VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8,(uint)width,(uint)height);
                    format.FrameRate.Numerator=(uint)fps;format.FrameRate.Denominator=1;
                    MediaStreamSource source;
                    if(sound!=null){
                        var audioFormat=AudioEncodingProperties.CreatePcm(SoundMixer.Rate,2,16);
                        source=new MediaStreamSource(new VideoStreamDescriptor(format),new AudioStreamDescriptor(audioFormat)){BufferTime=TimeSpan.Zero,CanSeek=false};
                    }else{
                        source=new MediaStreamSource(new VideoStreamDescriptor(format)){BufferTime=TimeSpan.Zero,CanSeek=false};
                    }
                    source.Starting+=(sender,args)=>args.Request.SetActualStartPosition(TimeSpan.Zero);
                    source.SampleRequested+=(sender,args)=>{
                        if(args.Request.StreamDescriptor is AudioStreamDescriptor){
                            try{
                                if(captureError!=null || start!=null && (!start.IsCompleted || !start.Result)){
                                    finishSound();
                                    args.Request.Sample=null;
                                    return;
                                }
                                if(Stopping)finishSound();
                                Tuple<byte[],long> item=null;
                                bool endedNow=false;
                                lock(audioLock){
                                    if(audioQueue.Count>0)item=audioQueue.Dequeue();
                                    else if(audioEnded)endedNow=true;
                                    else{
                                        pendingAudioReq=args.Request;
                                        pendingAudioDef=args.Request.GetDeferral();
                                        return;
                                    }
                                }
                                args.Request.Sample=endedNow?null:CreateAudioSample(item.Item1,item.Item2);
                            }catch(Exception ex){
                                captureError=ex;
                                args.Request.Sample=null;
                                finishSound();
                            }
                            return;
                        }
                        try{
                            if(Stopping || captureError!=null || start!=null && (!start.IsCompleted || !start.Result)){finishSound();args.Request.Sample=null;return;}
                            long curNext=Interlocked.Read(ref next);
                            long due=curNext*TimeSpan.TicksPerSecond/fps;
                            int wait=(int)((due-clock.Elapsed.Ticks)/TimeSpan.TicksPerMillisecond);
                            if(wait>0)Thread.Sleep(wait);
                            if(Stopping){finishSound();args.Request.Sample=null;return;}
                            if(!clock.IsRunning)clock.Start();
                            long index=curNext==0?0:Math.Max(curNext,clock.Elapsed.Ticks*fps/TimeSpan.TicksPerSecond);
                            Interlocked.Exchange(ref next,index+1);
                            byte[] bytes;
                            if(!pool.TryPop(out bytes))bytes=new byte[checked(width*height*4)];
#if RECORDING_TEST
                            if(index%fps==0){
                                for(int i=0;i<bytes.Length;i++)bytes[i]=255;
                            }else{
                                Buffer.BlockCopy(syntheticFrame,0,bytes,0,bytes.Length);
                            }
#else
                            // A media callback may arrive on a different worker. A DC belongs to its creating thread.
                            using(var image=new Motion.Dib(width,height,false)){
                                image.Copy(area);
                                if(cursor)CopyCursor(image.DC,area);
                                Marshal.Copy(image.Data,bytes,0,bytes.Length);
                            }
#endif
                            var buffer=(Windows.Storage.Streams.IBuffer)(object)bytes.AsBuffer();
                            long pts=index*TimeSpan.TicksPerSecond/fps;
                            var frame=MediaStreamSample.CreateFromBuffer(buffer,TimeSpan.FromTicks(pts));
                            frame.Duration=TimeSpan.FromTicks((index+1)*TimeSpan.TicksPerSecond/fps-pts);
                            frame.Processed+=delegate{pool.Push(bytes);};
                            args.Request.Sample=frame;
                        }catch(Exception ex){captureError=ex;finishSound();args.Request.Sample=null;}
                    };
                    var target=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
                    target.Audio=sound!=null?AudioEncodingProperties.CreateAac(SoundMixer.Rate,2,192000):null;
                    target.Video.Width=(uint)width;target.Video.Height=(uint)height;
                    target.Video.Bitrate=(uint)Math.Max(1500000,Math.Min(60000000,(long)width*height*fps/6));
                    target.Video.FrameRate.Numerator=(uint)fps;target.Video.FrameRate.Denominator=1;
                    var converter=new MediaTranscoder{HardwareAccelerationEnabled=true};
                    var prepare=new TaskCompletionSource<PrepareTranscodeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    converter.PrepareMediaStreamSourceTranscodeAsync(source,output,target).Completed=(op,status)=>{
                        try{prepare.TrySetResult(op.GetResults());}catch(Exception ex){prepare.TrySetException(ex);}
                    };
                    var plan=await prepare.Task;
                    if(start!=null && !await start || Stopping)return null;
                    if(!plan.CanTranscode)throw new IOException("Windows не удалось подготовить запись H.264. "+plan.FailureReason);
                    if(sound!=null){sound.Start(onChunk,onEnd);sound.SetOrigin(Stopwatch.GetTimestamp());clock.Start();}
                    var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    plan.TranscodeAsync().Completed=(op,status)=>{
                        try{op.GetResults();done.TrySetResult(true);}catch(Exception ex){done.TrySetException(ex);}
                    };
                    try{await done.Task;}
                    catch(Exception){if(Stopping && Interlocked.Read(ref next)==0)return null;throw;}
                    if(captureError!=null)throw new IOException("Не удалось захватить кадр.",captureError);
                    if(!Stopping || Interlocked.Read(ref next)==0 || file.Length<256)throw new IOException("Windows не удалось сохранить видео.");
                    if(sound!=null)SoundWarning=sound.Warning;
                    return path;
                }
            }finally{
                finishSound();
                MediaStreamSourceSampleRequest req=null;
                MediaStreamSourceSampleRequestDeferral def=null;
                lock(audioLock){
                    audioEnded=true;
                    if(pendingAudioReq!=null){
                        req=pendingAudioReq;def=pendingAudioDef;
                        pendingAudioReq=null;pendingAudioDef=null;
                    }
                }
                if(req!=null){
                    try{req.Sample=null;}
                    finally{def.Complete();}
                }
                if(sound!=null){
                    if(SoundWarning==null)SoundWarning=sound.Warning;
                    sound.Dispose();
                }
                if(Interlocked.Read(ref next)==0){
                    try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        });
    }
}
