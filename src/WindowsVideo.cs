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
    // Use the OS media pipeline when there is no separate FFmpeg installation.
    Task<string> RecordWindows(FileStream file,Drawing.Rectangle area,int fps,bool cursor,Task<bool> start){
        return Task.Run(async delegate {
            int width=(area.Width+1)&~1,height=(area.Height+1)&~1;
            var pool=new ConcurrentStack<byte[]>();
            var clock=Elapsed;
            long next=0;
            Exception captureError=null;
            var path=file.Name;
            try{
                using(file)
                using(var output=(Windows.Storage.Streams.IRandomAccessStream)(object)file.AsRandomAccessStream()){
                    var format=VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8,(uint)width,(uint)height);
                    format.FrameRate.Numerator=(uint)fps;format.FrameRate.Denominator=1;
                    var source=new MediaStreamSource(new VideoStreamDescriptor(format)){BufferTime=TimeSpan.Zero,CanSeek=false};
                    source.Starting+=(sender,args)=>args.Request.SetActualStartPosition(TimeSpan.Zero);
                    source.SampleRequested+=(sender,args)=>{
                        try{
                            if(Stopping || captureError!=null || start!=null && (!start.IsCompleted || !start.Result)){args.Request.Sample=null;return;}
                            long due=next*TimeSpan.TicksPerSecond/fps;
                            int wait=(int)((due-clock.Elapsed.Ticks)/TimeSpan.TicksPerMillisecond);
                            if(wait>0)Thread.Sleep(wait);
                            if(Stopping){args.Request.Sample=null;return;}
                            if(!clock.IsRunning)clock.Start();
                            long index=Math.Max(next,clock.Elapsed.Ticks*fps/TimeSpan.TicksPerSecond);
                            next=index+1;
                            byte[] bytes;
                            if(!pool.TryPop(out bytes))bytes=new byte[checked(width*height*4)];
#if RECORDING_TEST
                            for(int i=0;i<bytes.Length;i+=4)bytes[i]=(byte)(index*5);
#else
                            // A media callback may arrive on a different worker. A DC belongs to its creating thread.
                            using(var image=new Motion.Dib(width,height)){
                                image.Copy(area);
                                if(cursor)CopyCursor(image.DC,area);
                                Marshal.Copy(image.Data,bytes,0,bytes.Length);
                            }
#endif
                            var buffer=(Windows.Storage.Streams.IBuffer)(object)bytes.AsBuffer();
                            long pts=index*TimeSpan.TicksPerSecond/fps;
                            var frame=MediaStreamSample.CreateFromBuffer(buffer,TimeSpan.FromTicks(pts));
                            frame.Duration=TimeSpan.FromTicks(next*TimeSpan.TicksPerSecond/fps-pts);
                            frame.Processed+=delegate{pool.Push(bytes);};
                            args.Request.Sample=frame;
                        }catch(Exception ex){captureError=ex;args.Request.Sample=null;}
                    };
                    var target=MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
                    target.Audio=null;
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
                    var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    plan.TranscodeAsync().Completed=(op,status)=>{
                        try{op.GetResults();done.TrySetResult(true);}catch(Exception ex){done.TrySetException(ex);}
                    };
                    try{await done.Task;}
                    catch(Exception){if(Stopping && next==0)return null;throw;}
                    if(captureError!=null)throw new IOException("Не удалось захватить кадр.",captureError);
                    if(!Stopping || next==0 || file.Length<256)throw new IOException("Windows не удалось сохранить видео.");
                    return path;
                }
            }finally{
                if(next==0){
                    try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        });
    }
}
