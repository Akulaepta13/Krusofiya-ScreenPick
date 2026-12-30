using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using Drawing=System.Drawing;

#if !UPDATE_WINDOW_TEST
#error Isolated profile required
#endif

static class DisplayLayoutTest {
    [STAThread] static int Main(){
        try{Motion.CheckDisplayLayout();return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}

sealed partial class Motion {
    static void CheckDisplay(bool ok,string label){
        if(!ok)throw new Exception(label);
    }
    sealed partial class Immediate {
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(SafeFileHandle section,
            int access,int offsetHigh,int offsetLow,UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr view);

        internal static void CheckSectionHandoff(){
            const int width=677,height=135;
            var expected=new byte[width*height*4];
            new Random(638).NextBytes(expected);
            for(int n=0;n<3;n++){
                BitmapSource image,local;
                using(var native=new Immediate(new[]{"anim=0"}))
                using(var target=Process.GetCurrentProcess())
                using(var bytes=new MemoryStream())
                using(var write=new BinaryWriter(bytes))
                using(var read=new BinaryReader(bytes)){
                    native.bounds=new Drawing.Rectangle(0,0,width,height);
                    native.AllocateRaw(width,height);
                    Marshal.Copy(expected,0,native.raw.Data,expected.Length);
                    Drawing.Rectangle screen;
                    Drawing.Point cursor;
                    IntPtr source;
                    double light;
                    local=native.LocalFrame(out screen,out cursor,out source,out light);
                    CheckDisplay(screen==new Drawing.Rectangle(0,0,width,height),"same-process frame coordinates");
                    CheckDisplay(native.WriteFramePixels(write,target),"section must be sent without streaming pixels");
                    write.Flush();bytes.Position=0;
                    CheckDisplay(read.ReadInt32()==-width && read.ReadInt32()==height,"expected compact frame packet");
                    using(var handle=new SafeFileHandle(new IntPtr(read.ReadInt64()),true)){
                        var writable=MapViewOfFile(handle,2,0,0,UIntPtr.Zero);
                        if(writable!=IntPtr.Zero)UnmapViewOfFile(writable);
                        CheckDisplay(writable==IntPtr.Zero && bytes.Position==bytes.Length,"frame access or packet length");
                        image=SectionFrame(handle.DangerousGetHandle(),width,height);
                    }
                }
                CheckDisplay(image.IsFrozen && image.Format==PixelFormats.Bgr32 &&
                    Task.Run(()=>Pixels(image)).GetAwaiter().GetResult().SequenceEqual(expected),"section outlived by frozen pixels");
                CheckDisplay(local.IsFrozen && Task.Run(()=>Pixels(local)).GetAwaiter().GetResult().SequenceEqual(expected),
                    "same-process frame survives disposal of the native cover");
            }
            using(var fallback=new MemoryStream())
            using(var write=new BinaryWriter(fallback))
            using(var read=new BinaryReader(fallback)){
                write.Write(0L);write.Write(expected);write.Flush();fallback.Position=0;
                int requests=0;
                var image=ReadSectionFrame(read,width,height,()=>requests++);
                CheckDisplay(requests==1 && Pixels(image).SequenceEqual(expected),"section failure must request the original stream once");
            }
            Console.WriteLine("PASS read-only frame packet, exact Bgr32 after both handles close and three openings");
        }

        internal static void CheckHandoff(){
            CheckDisplay(WaveStart(1000,1002)==972 && WaveStart(1000,1120)==1088,
                "desktop capture time must not skip the start of the wave");
            using(var n=new Immediate(new[]{"anim=0"})){
                // Hold the first background operation off the queue, as with a stalled dispatcher timer.
                DispatcherOperation paused=null;
                DispatcherHookEventHandler pause=(s,e)=>{
                    if(paused!=null || e.Operation.Priority!=DispatcherPriority.Background)return;
                    paused=e.Operation;
                    paused.Priority=DispatcherPriority.Inactive;
                };
                var limit=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromSeconds(3)};
                limit.Tick+=delegate{if(paused!=null)paused.Abort();};
                n.owner.Hooks.OperationPosted+=pause;
                limit.Start();
                try{
                    int count=0;
                    n.owner.BeginInvoke((Action)(()=>n.Shortcut("settings")),DispatcherPriority.Input);
                    var key=n.InvokeHandoff(true,delegate{count++;return n.pendingKey;});
                    CheckDisplay(key=="settings" && count==1 && paused!=null && paused.Status==DispatcherOperationStatus.Completed,
                        "a stalled handoff must yield to input, then complete exactly once");
                }finally{limit.Stop();n.owner.Hooks.OperationPosted-=pause;}
            }
            foreach(string status in new[]{"shown","snipped\nshown"})
            using(var n=new Immediate(new[]{"anim=0"}))
            using(var reply=new StringReader(status))
            using(var bytes=new MemoryStream())
            using(var write=new BinaryWriter(bytes))
            using(var read=new BinaryReader(bytes)){
                n.handedOff=true;
                n.Shortcut("Win+Shift+T");
                n.owner.BeginInvoke((Action)(()=>n.Shortcut("Win+Shift+S")),DispatcherPriority.Normal);
                // A pending input turn must not delay the final reply to the waiting child.
                var input=n.owner.BeginInvoke((Action)(()=>n.Shortcut("settings")),DispatcherPriority.Input);
                try{
                    n.FinishTransfer(reply,write);
                    bytes.Position=0;
                    CheckDisplay(read.ReadString()=="Win+Shift+S" && bytes.Position==bytes.Length,
                        "the last queued shortcut must reach the child before the dispatcher goes idle");
                }finally{input.Abort();}
            }
            Console.WriteLine("PASS delayed wave, stalled handoff, pending input and repeated shortcut");
        }

        internal static void CheckSearchOutline(){
            var overlay=new Selection();
            var viewport=new Size(100,80);
            var boxArea=new Rect(8,8,80,60);
            overlay.Show(null,new Rect(viewport),boxArea,true,null,false,true,boxArea.TopLeft);
            CheckDisplay(overlay.AwaitingFirstOutline,"queued outline treated as drawn");
            overlay.Measure(viewport);overlay.Arrange(new Rect(viewport));overlay.UpdateLayout();
            new RenderTargetBitmap(100,80,96,96,PixelFormats.Pbgra32).Render(overlay);
            CheckDisplay(!overlay.AwaitingFirstOutline,"rendered outline still pending");
            overlay.Clear();
            overlay.Show(null,new Rect(viewport),boxArea,true,null,false,true,boxArea.TopLeft);
            overlay.Clear();
            CheckDisplay(!overlay.AwaitingFirstOutline,"cancelled outline still pending");
            if(System.Windows.Forms.SystemInformation.HighContrast)return;
            foreach(double scale in new[]{1,1.25,1.5,1.75,2})
            foreach(bool color in new[]{false,true})
            using(var native=new Immediate(new[]{"anim=0",color?"color=1":"color=0"}))
            using(var image=new Dib(460,240)){
                native.dpi=scale;
                native.PrepareRim();
                CheckDisplay(native.rims!=null,"missing search outline at "+scale);
                var all=new Box{r=460,b=240};
                var box=new Box{l=40,t=40,r=420,b=200};
                Func<int,int,int> green=(x,y)=>Marshal.ReadByte(image.Data,(y*460+x)*4+1);
                foreach(int direction in new[]{0,1,2,3}){
                    native.x0=(direction&1)==0?box.l:box.r;
                    native.y0=(direction&2)==0?box.t:box.b;
                    native.x=box.r+box.l-native.x0;
                    native.y=box.b+box.t-native.y0;
                    FillRect(image.DC,ref all,GetStockObject(4));
                    native.DrawRim(image.DC,box);GdiFlush();
                    int margin=native.D(Selection.GlowPadding)-1;
                    CheckDisplay(green(40,40)<60 && green(419,199)<60 && green(419,40)<60 && green(40,199)<60,
                        "squared corner on cold right drag");
                    CheckDisplay(green(40-margin,120)<5 && green(419+margin,120)<5 &&
                        green(230,40-margin)<5 && green(230,199+margin)<5,"clipped glow on cold right drag");
                    for(int column=40+native.D(Selection.CornerSize);column<420-native.D(Selection.CornerSize);column++)
                        CheckDisplay(green(column,40)>140 && green(column,199)>140,"gap in horizontal edges");
                    for(int row=40+native.D(Selection.CornerSize);row<200-native.D(Selection.CornerSize);row++)
                        CheckDisplay(green(40,row)>140 && green(419,row)>140,"gap in vertical edges");
                }
                // Check every intermediate width, including odd pixel counts during a drag.
                for(int size=native.D(Selection.Small);size<=2*native.D(Selection.CornerSize);size++){
                    FillRect(image.DC,ref all,GetStockObject(4));
                    native.DrawRim(image.DC,new Box{l=40,t=40,r=200,b=40+size});
                    native.DrawRim(image.DC,new Box{l=260,t=40,r=260+size,b=200});GdiFlush();
                    CheckDisplay(green(120,40)>140 && green(120,39+size)>140 &&
                        green(260,120)>140 && green(259+size,120)>140,"lost thin edge at "+size+"px, scale "+scale);
                }
                FillRect(image.DC,ref all,GetStockObject(4));
                native.DrawRim(image.DC,new Box{l=40,t=40,r=45,b=42});GdiFlush();
                CheckDisplay(green(40,40)>150 && green(35,40)==0 && green(40,46)==0,"oversized tiny selection");
            }
            Console.WriteLine("PASS cold search outline, four directions, colour on/off, 100–200% DPI");
        }
        internal static void CheckOpening(){
            if(System.Windows.Forms.SystemInformation.HighContrast)return;
            using(var native=new Immediate(new[]{"anim=1","color=1"}))
            using(var canvas=new Dib(1920,1080)){
                var bounds=new Drawing.Rectangle(0,0,1920,1080);
                var box=new Box{r=1920,b=1080};
                foreach(double dpi in new[]{1,1.25,1.5}){
                    native.dpi=dpi;
                    foreach(int ms in new[]{680,740,850}){
                        FillRect(canvas.DC,ref box,GetStockObject(4));
                        native.DrawLight(canvas.DC,ms,bounds);GdiFlush();
                        // The same three moving peaks are checked in the WPF renderer by EdgeTest.
                        int x=960-native.D((ms==680?42:ms==740?110:221)*Math.Min(1.4,960/dpi/524));
                        int brightest=0;
                        for(int y=native.D(ms==850?11:16);y<=native.D(23);y++){
                            int offset=(y*1920+x)*4;
                            brightest=Math.Max(brightest,System.Runtime.InteropServices.Marshal.ReadByte(canvas.Data,offset+1));
                        }
                        CheckDisplay(brightest>115,"missing native crest at "+ms+" ms, scale "+dpi);
                        if(ms==740){
                            // Repainting only the crest must composite the same overlapping
                            // layers as a full perimeter draw, leaving the rest untouched.
                            int half=native.D(520*native.CrestScale(bounds.Width)),h=native.D(63);
                            int stride=1920*4;
                            var expected=new byte[h*stride];
                            Marshal.Copy(canvas.Data,expected,0,expected.Length);
                            FillRect(canvas.DC,ref box,GetStockObject(4));
                            var clip=CreateRectRgn(960-half,0,960+half,h);
                            try{
                                SelectClipRgn(canvas.DC,clip);
                                native.DrawLight(canvas.DC,ms,bounds);GdiFlush();
                                var actual=new byte[expected.Length];
                                Marshal.Copy(canvas.Data,actual,0,actual.Length);
                                for(int y=0;y<h;y++){
                                    int start=y*stride+(960-half)*4;
                                    for(int k=start;k<start+8*half;k++)
                                        if(actual[k]!=expected[k])throw new Exception("clipped crest differs from full frame");
                                }
                                CheckDisplay(actual[0]==0,"partial repaint changed a distant corner");
                            }finally{SelectClipRgn(canvas.DC,IntPtr.Zero);DeleteObject(clip);}
                        }
                    }
                }
                CheckDisplay(!native.interaction.Task.IsCompleted,"expected passive opening");
                native.started=1000;
                CheckDisplay(native.StartWait(1400)==0,"no delayed panel outside the cold wave");
                native.dragStarted=new TaskCompletionSource<bool>();
                double crestEnd=native.started+LightProfile.Meet+LightProfile.Crest.End;
                native.panelTime=native.started;
                native.lastGlow=crestEnd-7;
                CheckDisplay(native.NextEdges(crestEnd-1)==Edges.Crest && native.NextEdges(crestEnd)==Edges.Upper,
                    "the first fade refresh must clear the top crest");
                native.lastGlow=crestEnd;native.paintedUpper=true;
                CheckDisplay(native.NextEdges(crestEnd+7)==Edges.Lower && native.NextEdges(crestEnd+17)==Edges.All,
                    "alternate only on fast refreshes and catch up after a late tick");
                native.lastGlow=native.started+LightProfile.Lifetime-7;
                CheckDisplay(native.NextEdges(native.lastGlow+7)==Edges.All,"clear all edges on the last frame");
                native.cancelTime=crestEnd;native.lastGlow=crestEnd;
                CheckDisplay(native.NextEdges(crestEnd+7)==Edges.All,"closing must update all edges");
                native.cancelTime=0;native.fading=crestEnd-native.started;
                native.lastGlow=crestEnd+175;
                CheckDisplay(native.NextEdges(crestEnd+181)==Edges.All,"drag fade needs a complete final clear");
                native.lastGlow=crestEnd+181;
                CheckDisplay(native.NextEdges(crestEnd+188)==Edges.None,"keep the panel moving without repainting empty edges");
                native.fading=-1;
                CheckDisplay(native.StartWait(1400)==crestEnd-1400 && native.StartWait(crestEnd-1)==1 &&
                    native.StartWait(crestEnd)==0,"delay the passive panel until the last crest, not the edge fade");
                native.Shortcut("Win+Shift+T");native.Shortcut("settings");
                CheckDisplay(native.StartWait(1400)==0 && native.pendingKey=="settings",
                    "a new command wakes the cover and preserves the latest request");
                native.Repeat();
                CheckDisplay(native.RepeatShot && native.interaction.Task.IsCompleted,"repeat must interrupt the handoff wait");
            }
            using(var native=new Immediate(new[]{"anim=1","color=1"})){
                var wheel=System.Windows.Forms.Message.Create(native.Handle,522,new IntPtr(-120<<16),
                    new IntPtr((360<<16)|((-625)&65535)));
                native.WndProc(ref wheel);
                CheckDisplay(native.interaction.Task.IsCompleted && native.wheel==-120 && native.x==-625 && native.y==360,
                    "early wheel must interrupt the intro and retain signed coordinates and delta");
            }
            Console.WriteLine("PASS cold opening, moving crests at 100/125/150% and immediate repeat");
        }

        void SendPointer(int msg,int px,int py){
            var message=System.Windows.Forms.Message.Create(Handle,msg,IntPtr.Zero,new IntPtr((py<<16)|(px&65535)));
            WndProc(ref message);
        }
        internal static void CheckEarlySnip(){
            using(var n=new Immediate(new[]{"anim=1","color=1"})){
                n.ignoreCtrl=n.ignoreAlt=true;
                n.dragStarted=new TaskCompletionSource<bool>();n.started=1000;
                CheckDisplay(n.StartWait(1800)>0,"cover is still waiting near the crest");
                n.Begin(1,365,345);
                CheckDisplay(n.StartWait(1800)==0 && n.StartMode(true)==FrameStart.Snip && n.HoldsForFrame(true),
                    "a late primary press uses the lightweight path and keeps ownership through release");
                n.Shortcut("Win+Shift+S");
                n.SendPointer(514,391,387);
                CheckDisplay(n.pendingKey=="Win+Shift+S" && !n.AwaitGesture(true).CompletedSnip(1920,1080).IsEmpty,
                    "a second shortcut during a drag must not discard the first selection");
                n.AnimateEntrance();
                CheckDisplay(n.entranceClock==null,"a deferred start must not revive a released surface");
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.buffer=new Dib(2,2);
                n.ignoreCtrl=n.ignoreAlt=true;
                n.ignoreShift=true;
                CheckDisplay(n.StartMode(true)==FrameStart.Panel,"idle opening must prepare WPF");
                n.interaction.TrySetResult(true);
                n.entranceClock=System.Threading.Thread.CurrentThread;
                n.started=Immediate.Now-730;
                CheckDisplay(n.OpeningVisible() && !n.handedOff,"prepare the active wave while the cover still accepts input");
                n.started=Immediate.Now-LightProfile.Lifetime;
                CheckDisplay(!n.OpeningVisible(),"idle handoff must not restart the expired light");
                n.started=Immediate.Now-730;
                n.Begin(1,670,452);
                CheckDisplay(!n.OpeningVisible(),"a drag must not restore the light");
                n.dragStarted=new TaskCompletionSource<bool>();
                n.SendPointer(512,380,295);
                CheckDisplay(n.StartMode(true)==FrameStart.Snip && n.StartMode(false)==FrameStart.Panel &&
                    n.HoldsForFrame(true) && !n.HoldsForFrame(false) && n.x==380 && n.y==295 &&
                    n.HandoffPriority(true)==System.Windows.Threading.DispatcherPriority.Background && n.entranceClock!=null,
                    "native drag must survive an early wake without pausing the entrance");
                var release=n.heldRelease=new TaskCompletionSource<bool>();
                n.SendPointer(514,360,254);
                n.SendPointer(533,0,0);
                CheckDisplay(n.released && n.rectangleReady && !n.HoldsForFrame(true) && n.StartMode(true)==FrameStart.SnipReady &&
                    n.StartMode(false)==FrameStart.Panel && release.Task.IsCompleted &&
                    n.x==360 && n.y==254,"frame must finish at the mouse-up pixel");
                CheckDisplay(n.entranceClock!=null && n.buffer!=null &&
                    n.HandoffPriority(true)==System.Windows.Threading.DispatcherPriority.Normal &&
                    n.HandoffPriority(false)==System.Windows.Threading.DispatcherPriority.Background,
                    "ready snip accelerates handoff without freezing the fade or dropping its pixels");
                var gesture=n.AwaitGesture(true);
                using(var bytes=new MemoryStream())
                using(var write=new BinaryWriter(bytes))
                using(var read=new BinaryReader(bytes))
                using(var reply=new StringWriter()){
                    gesture.Write(write);write.Flush();bytes.Position=0;
                    var output=Console.Out;
                    try{
                        Console.SetOut(reply);
                        var received=FirstGesture.ReadPayload(read);
                        CheckDisplay(gesture.CompletedSnip(1920,1080)==new Rect(360,254,310,198) &&
                            received.CompletedSnip(1920,1080)==gesture.CompletedSnip(1920,1080) &&
                            received.cover==n.Handle && bytes.Position==bytes.Length && reply.ToString().Length==0,
                            "native snip reads the complete gesture without requesting it");
                        bytes.Position=0;
                        var panel=FirstGesture.Read(read);
                        CheckDisplay(panel.cover==n.Handle && bytes.Position==bytes.Length &&
                            reply.ToString()=="gesture"+Environment.NewLine,"panel still requests the gesture before reading it");
                        bytes.SetLength(bytes.Length-1);bytes.Position=0;
                        bool truncated=false;
                        try{FirstGesture.ReadPayload(read);}
                        catch(EndOfStreamException){truncated=true;}
                        CheckDisplay(truncated && reply.ToString()=="gesture"+Environment.NewLine,
                            "a truncated snip must fail without acknowledging the image");
                    }finally{Console.SetOut(output);}
                }
                n.handedOff=true;
                n.Shortcut("Win+Shift+S");n.Shortcut("PrintScreen");
                CheckDisplay(!n.Cancel() && !n.RepeatShot && n.pendingKey=="PrintScreen",
                    "coalesce late shortcuts without modifying the accepted gesture");
            }
            foreach(int msg in new[]{31,533,28,126,16})
            foreach(int key in new[]{1,2}){
                using(var n=new Immediate(new[]{"anim=0"})){
                    n.buffer=new Dib(2,2);
                    n.ignoreCtrl=n.ignoreAlt=true;
                    n.interaction.TrySetResult(true);
                    var release=n.heldRelease=new TaskCompletionSource<bool>();
                    n.Begin(key,340,380);
                    n.SendPointer(msg,0,0);
                    n.SendPointer(key==1?514:517,480,532);
                    CheckDisplay(n.StartMode(true)==FrameStart.Cancel && !n.released &&
                        release.Task.IsCompleted,"late up after cancellation "+msg+", button "+key);
                }
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.buffer=new Dib(2,2);
                n.Begin(2,365,345);
                CheckDisplay(n.StartMode(true)==FrameStart.Panel && n.interaction.Task.IsCompleted &&
                    !n.HoldsForFrame(true),"do not hold right-button recognition");
                n.handedOff=true;
                n.SendPointer(533,0,0);
                CheckDisplay(!n.cancelled,"capture changed by the child after handoff");
                n.SendPointer(517,391,387);
                CheckDisplay(!n.rectangleReady,"right drag must not prioritize the snip handoff");
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.ignoreCtrl=n.ignoreAlt=true;
                n.dragStarted=new TaskCompletionSource<bool>();
                n.entranceClock=System.Threading.Thread.CurrentThread;
                n.Begin(1,365,345);
                n.SendPointer(514,367,347);
                CheckDisplay(!n.rectangleReady && n.released && n.StartMode(true)==FrameStart.Snip && n.entranceClock!=null &&
                    n.HandoffPriority(true)==System.Windows.Threading.DispatcherPriority.Background,
                    "a tiny click must wait for potential double-click input");
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.ignoreCtrl=n.ignoreAlt=true;
                n.dragStarted=new TaskCompletionSource<bool>();
                n.entranceClock=System.Threading.Thread.CurrentThread;
                n.Begin(1,365,345);n.edit=true;
                n.SendPointer(514,450,425);
                CheckDisplay(n.edit && n.entranceClock!=null && n.StartMode(true)==FrameStart.SnipReady &&
                    n.AwaitGesture(true).edit,"a ready snip must carry Shift to the editor");
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.ignoreCtrl=n.ignoreAlt=true;
                n.Begin(1,1,345);
                n.SendPointer(514,-15,425);
                CheckDisplay(!n.rectangleReady,"a clipped sliver is not a finished rectangle");
            }
            using(var n=new Immediate(new[]{"anim=0"})){
                n.Begin(1,365,345);n.ctrl=true;
                CheckDisplay(n.StartMode(true)==FrameStart.Panel && !n.HoldsForFrame(true),"Ctrl belongs to WPF");
                n.ctrl=false;n.alt=true;
                CheckDisplay(n.StartMode(true)==FrameStart.Panel && !n.HoldsForFrame(true),"Alt belongs to WPF");
                n.SendPointer(514,391,387);
            }
            var drag=new FirstGesture{button=1,chosen=-1,released=true,x0=670,y0=452,x=360,y=254};
            CheckDisplay(drag.CompletedSnip(1920,1080)==new Rect(360,254,310,198),"reverse or fractional DPI snip");
            drag.x=-3;drag.y=1200;
            CheckDisplay(drag.CompletedSnip(1920,1080)==new Rect(0,452,670,628),"clip to source frame");
            drag.x=668;
            CheckDisplay(drag.CompletedSnip(1920,1080).IsEmpty,"tiny click must keep panel alive");
            drag.x=230;drag.released=false;
            CheckDisplay(drag.CompletedSnip(1920,1080).IsEmpty,"still held");
            drag.released=true;drag.button=2;
            CheckDisplay(drag.CompletedSnip(1920,1080).IsEmpty,"right button is not a capture");
            drag.button=1;drag.chosen=3;
            CheckDisplay(drag.CompletedSnip(1920,1080).IsEmpty,"toolbar must handle its own gesture");
            Console.WriteLine("PASS cold snip, mouse-up, lost capture, clipping and tool routing");
        }

        internal static void CheckCompactEntrance(){
            if(System.Windows.Forms.SystemInformation.HighContrast)return;
            using(var native=new Immediate(new[]{"anim=0","theme=dark"})){
                double dpi=Math.Max(1,GetDpiForWindow(native.Handle)/96d);
                foreach(int logicalWidth in new[]{450,543,544,720}){
                    int width=(int)Math.Round(logicalWidth*dpi),height=(int)Math.Ceiling(80*dpi);
                    var bounds=new Drawing.Rectangle(0,0,width,height);
                    native.bounds=bounds;
                    native.screens=new[]{bounds};
                    native.initialCursor=bounds.Location;
                    native.LocatePanel("Win+Shift+S");
                    bool compact=width/dpi<544;
                    int x=native.D(native.left+29),y=native.D(native.top+29);
                    CheckDisplay(native.Hit(x,y)==-1,"an unpainted panel cannot handle input");
                    using(var bitmap=new Dib(width,height)){
                        int count=width*height*4;
                        var before=Enumerable.Repeat((byte)35,count).ToArray();
                        Marshal.Copy(before,0,bitmap.Data,count);
                        native.DrawPanel(bitmap.DC,500,500);
                        CheckDisplay(native.Hit(x,y)==(compact?-1:0),"cold toolbar captured a hidden button or lost a visible one");
                        if(!compact){
                            int[] centers={30,74,118,162,206,250,349,448,492};
                            for(int i=0;i<centers.Length;i++)
                                CheckDisplay(native.Hit(native.D(native.left+centers[i]),y)==i,"cold toolbar hit "+Buttons[i]);
                            CheckDisplay(native.Hit(native.D(native.left+286),y)==6 &&
                                native.Hit(native.D(native.left+412),y)==6,"cold search edges");
                        }
                        GdiFlush();
                        var after=new byte[count];
                        Marshal.Copy(bitmap.Data,after,0,count);
                        CheckDisplay(after.SequenceEqual(before)==compact,"cold toolbar rendering disagrees with its hit area");
                    }
                }
            }
            using(var native=new Immediate(new[]{"anim=1","theme=dark"})){
                int width=native.D(720),height=native.D(80);
                var bounds=new Drawing.Rectangle(0,0,width,height);
                native.bounds=bounds;
                native.screens=new[]{bounds};
                native.initialCursor=bounds.Location;
                native.LocatePanel("Win+Shift+S");
                native.buffer=new Dib(width,height);
                int wholeX=native.D(native.left+172);
                native.DrawPanel(native.buffer.DC,60,60);
                int y=native.D(native.paintedTop+29);
                CheckDisplay(native.Hit(wholeX,y)==9,"whole icon is still invisible on the painted frame");
                native.SendPointer(513,wholeX,y);native.SendPointer(514,wholeX,y);
                CheckDisplay(native.chosen<0 && !native.cancelled,"backdrop press must not launch whole");
                native.DrawPanel(native.buffer.DC,110,110);
                y=native.D(native.paintedTop+29);
                int settingsX=native.D(native.left+448);
                CheckDisplay(native.Hit(native.D(native.left+30),y)==-1 && native.Hit(settingsX,y)==-1 && native.Hit(wholeX,y)==3,
                    "an opened icon must be clickable while clipped controls stay inactive");
                native.SendPointer(513,wholeX,y);native.SendPointer(514,wholeX,y);
                CheckDisplay(native.chosen==3 && !native.cancelled,"normal toolbar mouse-up releases capture");
                native.SendPointer(513,wholeX,y);
                CheckDisplay(native.HoldsForFrame(true),"toolbar press retains ownership after interaction wake");
                native.SendPointer(533,0,0);
                CheckDisplay(native.cancelled,"a lost toolbar press must not survive the native window");
            }
            using(var native=new Immediate(new[]{"anim=1","theme=dark"}))
            using(var canvas=new Dib(1920,1080)){
                var bounds=new Drawing.Rectangle(0,0,1920,1080);
                native.bounds=bounds;native.screens=new[]{bounds};native.initialCursor=bounds.Location;
                native.LocatePanel("Win+Shift+S");native.DrawPanel(canvas.DC,500,500);
                int x=native.D(native.left+30),y=native.D(native.top+29);
                native.lastMouse=new Drawing.Point(x,y);
                native.SendPointer(512,x,y);
                CheckDisplay(!native.interaction.Task.IsCompleted,"stationary mouse over a visible control must keep the wave native");
                native.SendPointer(512,x+1,y);
                CheckDisplay(native.interaction.Task.IsCompleted,"real movement over the toolbar must wake the panel");
            }
            Console.WriteLine("PASS cold toolbar hit targets match the painted frame on normal and compact displays");
        }
    }
    sealed class FragmentedFrame:MemoryStream {
        internal FragmentedFrame(byte[] bytes):base(bytes){}
        public override int Read(byte[] buffer,int offset,int count){return base.Read(buffer,offset,Math.Min(997,count));}
    }
    static void CheckFrameTransfer(){
        const int width=677,height=135;
        var bytes=new byte[width*height*4+1];
        new Random(82).NextBytes(bytes);
        using(var pipe=new BinaryReader(new FragmentedFrame(bytes))){
            var image=ReadFramePixels(pipe,width,height);
            var copied=Task.Run(()=>Pixels(image)).GetAwaiter().GetResult();
            CheckDisplay(image.IsFrozen && image.Format==PixelFormats.Bgr32 &&
                copied.SequenceEqual(bytes.Take(bytes.Length-1)) && pipe.ReadByte()==bytes.Last(),"pixel transfer boundary");
        }
        using(var pipe=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-2))){
            try{ReadFramePixels(pipe,width,height);throw new Exception("incomplete frame accepted");}
            catch(EndOfStreamException){}
        }
        Console.WriteLine("PASS frozen Bgr32 from fragmented pipe, exact pixels, trailing data and truncated frame");
    }
    internal static void CheckDisplayLayout(){
        var profile=Path.GetDirectoryName(settingsFile);
        Directory.CreateDirectory(profile);
        try{
            using(var locked=new FileStream(settingsFile,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                CheckDisplay(ReadSettings()==null,"locked settings must not be treated as a new unprotected profile");
        }finally{File.Delete(settingsFile);Directory.Delete(profile);}
        CheckFrameTransfer();
        CheckInterruptedOpening();
        Immediate.CheckSectionHandoff();
        Immediate.CheckHandoff();
        Immediate.CheckOpening();
        Immediate.CheckSearchOutline();
        Immediate.CheckEarlySnip();
        Immediate.CheckCompactEntrance();
        CheckCompactDockLayout();
        var desk=new Drawing.Rectangle(-1920,-120,4480,1560);
        var left=RelativeToDesktop(new Drawing.Rectangle(-1920,-120,1920,1080),desk);
        var right=RelativeToDesktop(new Drawing.Rectangle(0,0,2560,1440),desk);
        foreach(double dpi in new[]{1,1.25,1.5,2}){
            var a=ScreenRect(left,1/dpi,1/dpi);
            var b=ScreenRect(right,1/dpi,1/dpi);
            CheckDisplay(Math.Abs(a.Right-b.Left)<.01 && Math.Abs(b.Top*dpi-120)<.01,"offset screens");
        }
        var top=new Rect(0,0,1920,1080);
        var bottom=new Rect(0,1080,1920,1080);
        CheckDisplay(SelectionTip(new Rect(80,1083,85,20),bottom,true).Y>1103,"word near top seam");
        CheckDisplay(SelectionTip(new Rect(80,990,85,83),top,false).Y<990,"box near bottom seam");
        var words=new[]{
            new OcrWord{Text="left",Line=0,Bounds=new Rect(1790,150,44,18)},
            new OcrWord{Text="other",Line=1,Bounds=new Rect(1350,720,44,18)},
            new OcrWord{Text="right",Line=2,Bounds=new Rect(1922,150,44,18)}
        };
        var start=new Point(1798,155);
        foreach(bool whole in new[]{false,true}){
            var selected=OcrSelection.Select(words,start,new Point(1917,155),whole,top);
            CheckDisplay(selected.Count==1 && selected[0].Line==0,"OCR snapped to another screen");
        }
        var across=new Point(1935,155);
        var beside=new Rect(1920,120,2560,1440);
        var wanted=new[]{"left","right"};
        CheckDisplay(OcrSelection.Select(words,start,across,true,top,beside).Select(w=>w.Text).SequenceEqual(wanted),
            "explicit seam crossing");
        CheckDisplay(OcrSelection.Select(words,across,start,true,beside,top).Select(w=>w.Text).SequenceEqual(wanted),
            "reverse seam crossing");
        CheckDisplay(OcrSelection.Hit(new[]{new OcrWord{Bounds=new Rect(30,1080,40,20)}},new Point(40,1079),top)<0,"vertical tolerance crossed seam");
        CheckRecordingScreen(desk,desk);
        CheckDisplay(RegionVideo.Area(desk,new Rect(1900,155,60,35))==new Drawing.Rectangle(-20,35,60,35),"video seam");
        var deskDisplays=new[]{new Drawing.Rectangle(0,0,1920,1080),new Drawing.Rectangle(1920,120,2560,1440)};
        CheckDisplay(RegionVideo.Area(desk,new Rect(0,0,1919,1079),deskDisplays)==new Drawing.Rectangle(-1920,-120,1920,1080),"left monitor last pixel");
        CheckDisplay(RegionVideo.Area(desk,new Rect(1920,120,2559,1439),deskDisplays)==new Drawing.Rectangle(0,0,2560,1440),"right monitor last pixel");
        CheckDisplay(RegionVideo.Area(desk,new Rect(1900,155,60,35),deskDisplays)==new Drawing.Rectangle(-20,35,60,35),"video seam with displays");
        foreach(double dpi in new[]{1,1.25,1.5}){
            double w=1920/dpi,h=1080/dpi;
            double sx=w/1920,sy=h/1080;
            var sel=new Rect(0,0,(1919/dpi)/sx,(1079/dpi)/sy);
            CheckDisplay(RegionVideo.Area(new Drawing.Rectangle(0,0,1920,1080),sel)==new Drawing.Rectangle(0,0,1920,1080),"DPI "+dpi);
        }
        try{
            CheckRecordingScreen(desk,new Drawing.Rectangle(Drawing.Point.Empty,desk.Size));
            throw new Exception("accepted stale recording coordinates");
        }catch(IOException){}
        Console.WriteLine("PASS display offsets, seam selection, actions, recording origin");
        foreach(var format in new[]{PixelFormats.Bgr32,PixelFormats.Bgra32}){
            var bytes=new byte[640*120*4];
            new Random(42).NextBytes(bytes);
            var frame=BitmapSource.Create(640,120,96,96,format,null,bytes,640*4);
            frame.Freeze();
            var area=new Drawing.Rectangle(315,3,325,117);
            var image=Task.Run(()=>OcrFrame(frame,area)).GetAwaiter().GetResult();
            var original=Crop(frame,ScreenRect(area));
            CheckDisplay(image.IsFrozen && image.Format==format && Pixels(image).SequenceEqual(Pixels(original)),"color or alpha");
            CheckDisplay(Pixels(new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0)).SequenceEqual(
                Pixels(new FormatConvertedBitmap(original,PixelFormats.Gray8,null,0))),"OCR grayscale");
            Console.WriteLine("PASS "+format+" pixels and Gray8 OCR input");
        }
    }
    static void CheckInterruptedOpening(){
        var ui=new Motion(false);
        try{
            ui.firstLight=LightProfile.Now-730;
            foreach(int key in new[]{1,2})
                foreach(bool up in new[]{true,false})
                    new FirstGesture{button=key,released=up}.ResumeOpening(ui);
            new FirstGesture{repeatShot=true}.ResumeOpening(ui);
            CheckDisplay(!ui.edges.Started,"dragging or recapturing must not relight the wave after handoff");
            ui.firstLight=LightProfile.Now-LightProfile.Lifetime;
            new FirstGesture().ResumeOpening(ui);
            CheckDisplay(!ui.edges.Started,"do not start a renderer for an expired wave");
            ui.firstLight=LightProfile.Now-730;
            new FirstGesture{tab=1}.ResumeOpening(ui);
            CheckDisplay(ui.edges.Started && ui.edges.Ready,"early navigation should retain the unexpired pulse");
        }finally{ui.host.Close();}
        Console.WriteLine("PASS opening light during handoff, drag, repeat, fade and keyboard input");
    }
    static void CheckCompactDockLayout(){
        var ui=new Motion(false);
        try{
            var root=ui.Get<Grid>("root");
            var video=ui.Get<Border>("videoBar");
            video.Visibility=ui.back.Visibility=Visibility.Visible;
            ui.Get<TextBlock>("soundState").Visibility=Visibility.Collapsed;
            root.Measure(new Size(1000,720));
            root.Arrange(new Rect(0,0,1000,720));
            root.UpdateLayout();
            Action<FrameworkElement,Button,bool,double> checkInset=(surface,button,left,inset)=>{
                var origin=button.TranslatePoint(new Point(),surface);
                double side=left?origin.X:surface.ActualWidth-origin.X-button.ActualWidth;
                CheckDisplay(Math.Abs(origin.Y-inset)<1e-6 && Math.Abs(side-inset)<1e-6,
                    button.Name+" inset "+side+" x "+origin.Y);
            };
            checkInset(video,ui.Btn("screenVideo"),true,6);
            checkInset(video,ui.Btn("micSound"),false,6);
            checkInset(ui.sheet,ui.back,true,11);
            checkInset(ui.sheet,ui.Btn("dismiss"),false,11);
            video.Visibility=ui.back.Visibility=Visibility.Collapsed;
            foreach(int width in new[]{1220,720,544,543,450,375,320}){
                var first=new Drawing.Rectangle(0,0,width,430);
                var second=new Drawing.Rectangle(width,40,width,430);
                var bounds=new Drawing.Rectangle(0,0,2*width,470);
                ui.host.Width=bounds.Width;ui.host.Height=bounds.Height;
                foreach(var screen in new[]{first,second}){
                    ui.LayoutDisplays(bounds,new[]{first,second},new Drawing.Point(screen.Left+24,screen.Top+24));
                    root.Measure(new Size(ui.host.Width,ui.host.Height));
                    root.Arrange(new Rect(0,0,ui.host.Width,ui.host.Height));
                    root.UpdateLayout();
                    foreach(var control in new FrameworkElement[]{ui.dock,ui.field,ui.Btn("frame"),ui.Btn("settings"),ui.Btn("exit")}){
                        var box=new Rect(control.TranslatePoint(new Point(),root),control.RenderSize);
                        CheckDisplay(ui.PanelArea.Contains(box),"capture toolbar crossed the display edge: "+control.Name+" "+box);
                    }
                    // WPF can constrain the host and transform fractional coordinates across displays.
                    double available=ui.PanelArea.Width;
                    const double tolerance=1e-6;
                    CheckDisplay(ui.compactDock==(available<544),"toolbar row count");
                    if(!ui.compactDock){
                        double settingsX=Center(ui.Btn("settings"),ui.dock).X;
                        CheckDisplay(Math.Abs(ui.dock.ActualWidth-522)<tolerance && Math.Abs(ui.dock.ActualHeight-DockHeight)<tolerance &&
                            Math.Abs(ui.Btn("frame").ActualHeight-41)<tolerance && Math.Abs(ui.field.ActualWidth-128)<tolerance &&
                            Math.Abs(ui.input.ActualWidth-76)<tolerance && Math.Abs(settingsX-448)<tolerance,
                            "WPF toolbar must match the first frame: "+ui.dock.RenderSize+", field "+ui.field.RenderSize+", settings "+settingsX);
                        foreach(int length in new[]{1,4,5,18,19,26,27,1500,0}){
                            ui.input.Text=new string('я',length);
                            int wanted=length<=4?128:length<=18?228:length<=26?284:340;
                            CheckDisplay(ui.target==Math.Min(available-416,wanted),"search width for "+length+" characters");
                        }
                    }
                    var expand=ui.Btn("expand");
                    double before=ui.sheet.Width;
                    expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    double expanded=Math.Min(available-48,1080);
                    CheckDisplay(expanded>before?expand.Visibility==Visibility.Visible && ui.sheet.Width==expanded:
                        expand.Visibility==Visibility.Collapsed && ui.sheet.Width==before,"wrong search width toggle at "+available);
                }
            }
        }finally{ui.host.Close();}
        Console.WriteLine("PASS capture and search on compact left and right displays");
    }
    static byte[] Pixels(BitmapSource image){
        int stride=image.PixelWidth*image.Format.BitsPerPixel/8;
        var pixels=new byte[stride*image.PixelHeight];
        image.CopyPixels(pixels,stride,0);
        return pixels;
    }
}
