using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

sealed partial class Motion {
    // On .NET Framework this reflects the worker budget at startup, including
    // inherited CPU affinity. Environment.ProcessorCount counts the whole machine.
    static int MinWorkers {
        get{
            int workers,io;
            ThreadPool.GetMinThreads(out workers,out io);
            return workers;
        }
    }
    static bool MouseButtonDown(int logicalButton){
        return ButtonState(Forms.SystemInformation.MouseButtonsSwapped?3-logicalButton:logicalButton)<0;
    }
    enum FrameStart:byte { Cancel,Panel,Snip,SnipReady }
    const int MinSnipSize=3;
    // The background process owns this window. Only the chosen frame crosses the child pipe.
    sealed partial class Immediate:Forms.NativeWindow,IDisposable {
        [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr hwnd,IntPtr ps);
        [DllImport("user32.dll")] static extern int GetUpdateRgn(IntPtr hwnd,IntPtr region,bool erase);
        [DllImport("gdi32.dll")] static extern int SelectClipRgn(IntPtr dc,IntPtr region);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
        [DllImport("user32.dll")] static extern bool EndPaint(IntPtr hwnd,IntPtr ps);
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr hwnd,ref Box r,bool clear);
        [DllImport("user32.dll")] static extern bool UpdateWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd,int command);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr GetCapture();
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
        [DllImport("user32.dll")] static extern int FillRect(IntPtr dc,ref Box r,IntPtr brush);
        [DllImport("user32.dll")] static extern int FrameRect(IntPtr dc,ref Box r,IntPtr brush);
        [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(int color);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int n);
        [DllImport("msimg32.dll")] static extern bool AlphaBlend(IntPtr dc,int x,int y,int w,int h,IntPtr source,int sx,int sy,int sw,int sh,int blend);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] static extern bool DuplicateHandle(IntPtr source,SafeMemoryMappedFileHandle handle,
            IntPtr target,out IntPtr duplicate,uint access,bool inherit,uint options);
        struct Box {internal int l,t,r,b;}
        readonly IntPtr paint=Marshal.AllocHGlobal(128);
        readonly Dispatcher owner=Dispatcher.CurrentDispatcher;
        Drawing.Rectangle bounds;
        Drawing.Rectangle[] screens;
        Drawing.Point initialCursor,lastMouse;
        Dib raw,shade,buffer;
        Sprite[] rims;
        MemoryMappedFile rawSection;
        IntPtr damage;
        IntPtr previous;
        volatile int button;
        volatile bool rectangleReady;
        int x0,y0,x,y,wheel,tab;
        bool edit,alt,ctrl,released,enter,ignoreShift,ignoreCtrl,ignoreAlt,twice,handedOff;
        double firstPress;
        readonly TaskCompletionSource<bool> interaction=new TaskCompletionSource<bool>();
        TaskCompletionSource<bool> dragStarted;
        TaskCompletionSource<bool> heldRelease;
        internal bool RepeatShot {get;private set;}
        internal Action ReleaseInputs {get;set;}
        string pendingKey;
        internal void Shortcut(string value){
            if(!handedOff && !PlainSnip && value=="Win+Shift+S"){
                pendingKey=null;Repeat();
            }else{
                pendingKey=value;
                interaction.TrySetResult(true);
            }
        }
        internal void Repeat(){RepeatShot=true;interaction.TrySetResult(true);}
        volatile bool cancelled;
        readonly StringBuilder query=new StringBuilder();
        internal Immediate(string[] settings){
            PreparePanel(settings);
            CreateHandle(new Forms.CreateParams{Caption=Ui.T("ScreenPick · Кадр"),Style=unchecked((int)0x80000000),ExStyle=0x80,Width=2,Height=2});
            DisableWindowTransition(Handle);
#if WARM_TEST
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--no-prime")>=0)return;
#endif
            using(var a=new Dib(2,2))using(var b=new Dib(2,2)){
                Dim(a,b,2,2);
                bounds=Forms.Screen.PrimaryScreen.Bounds;
                screens=new[]{new Drawing.Rectangle(Drawing.Point.Empty,bounds.Size)};
                initialCursor=bounds.Location;
                LocatePanel("capture");
                DrawLight(b.DC,680);
                DrawPanel(b.DC,74,Now);
            }
        }
        static void Dim(Dib source,Dib target,int w,int h){
            var rect=new Box{r=w,b=h};
            var brush=CreateSolidBrush(0x241410);
            try{FillRect(target.DC,ref rect,brush);}
            finally{DeleteObject(brush);}
            if(!AlphaBlend(target.DC,0,0,w,h,source.DC,0,0,w,h,207<<16))throw new InvalidOperationException(Ui.T("Не удалось затемнить кадр"));
        }
        internal bool Animations {get{return motion;}}
        void AllocateRaw(int w,int h){
            try{
                rawSection=MemoryMappedFile.CreateNew(null,checked(w*h*4));
                raw=new Dib(w,h,section:rawSection.SafeMemoryMappedFileHandle.DangerousGetHandle());
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidOperationException){}
            if(raw==null){
                if(rawSection!=null){rawSection.Dispose();rawSection=null;}
                raw=new Dib(w,h);
            }
        }
        static double WaveStart(double invoked,double ready){
            // A slow desktop copy must not skip the start of the visible wave.
            return Math.Max(invoked-28,ready-32);
        }
        internal void Open(string request,double invoked,string shortcut,bool layered=false){
            if(!string.IsNullOrEmpty(shortcut)){
                ignoreShift=ShortcutMap.IgnoreShift(request,shortcut) && ButtonState(16)<0;
                ignoreCtrl=shortcut.Contains("Ctrl+") && ButtonState(17)<0;
                ignoreAlt=shortcut.Contains("Alt+") && ButtonState(18)<0;
            }
            bool quick=request=="Win+Shift+S";
            if(!quick || pixels==null)interaction.TrySetResult(true);
            bool free=quick && !MouseButtonDown(1);
            previous=GetForegroundWindow();
            initialCursor=Forms.Cursor.Position;
            bounds=Forms.SystemInformation.VirtualScreen;
            screens=Displays(bounds);
            int w=bounds.Width,h=bounds.Height;
            AllocateRaw(w,h);
            raw.Copy(bounds,layered);
            shade=new Dib(w,h);
            buffer=new Dib(w,h);
            // Start pacing during preparation, before the first visible frame.
            // The dispatcher cannot process its queued tick until Open yields.
            if(pixels!=null)AnimateEntrance();
            Dim(raw,shade,w,h);
            damage=CreateRectRgn(0,0,0,0);
            // Measure at the same DPI as the final window on a mixed-DPI desktop.
            SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,screens.Length>1?w:2,screens.Length>1?h:2,0x14);
            LocatePanel(request);
            if(pixels==null)AnimateEntrance();
            if(fieldWidth==0)interaction.TrySetResult(true);
            if(quick && motion && !interaction.Task.IsCompleted)dragStarted=new TaskCompletionSource<bool>();
            panelTime=Now;
            started=WaveStart(invoked,panelTime);
            lastMouse=Forms.Cursor.Position;
            lastMouse.Offset(-bounds.Left,-bounds.Top);
            SetWindowPos(Handle,new IntPtr(-1),bounds.X,bounds.Y,w,h,0x40);
            ActivateCapture(Handle,previous);
            if(entranceClock==null)UpdateWindow(Handle);
            else DrawEntranceFrame();
            var cursor=Forms.Cursor.Position;
            if(free && MouseButtonDown(1) && bounds.Contains(cursor) && GetForegroundWindow()==Handle &&
               Hit(cursor.X-bounds.Left,cursor.Y-bounds.Top)<0)
                Begin(1,cursor.X-bounds.Left,cursor.Y-bounds.Top);
        }
        void EndInteraction(){
            interaction.TrySetResult(true);
            if(heldRelease==null)return;
            heldRelease.TrySetResult(true);heldRelease=null;
        }
        internal bool Cancel(){
            if(cancelled || handedOff || buffer==null)return false;
            cancelled=true;EndInteraction();
            if(!released && GetCapture()==Handle)ReleaseCapture();
            if(motion && sprites[0]!=null && (fieldWidth>0 || colour)){
                cancelTime=Now;
                if(entranceClock==null)owner.BeginInvoke((Action)AnimateEntrance,DispatcherPriority.Render);
                return true;
            }
            owner.BeginInvoke((Action)delegate{if(Handle!=IntPtr.Zero)ShowWindow(Handle,0);});
            return true;
        }
        void Draw(){
            bool clip=damage!=IntPtr.Zero && GetUpdateRgn(Handle,damage,false)>1;
            IntPtr dc=BeginPaint(Handle,paint);
            try{
                if(buffer==null)return;
                // Present the shade, glow and controls in one blit so DWM never sees a half-painted frame.
                var canvas=buffer.DC;
                SelectClipRgn(canvas,clip?damage:IntPtr.Zero);
                BitBlt(canvas,0,0,bounds.Width,bounds.Height,shade.DC,0,0,0xCC0020);
                PaintEntrance(canvas);
                if(button==1 || button!=0 && x!=x0 && y!=y0){
                    var box=new Box{l=Math.Min(x,x0),t=Math.Min(y,y0),r=Math.Max(x,x0),b=Math.Max(y,y0)};
                    Reveal(canvas,box);
                    if(button==1)DrawSnipBorder(canvas,box);
                    else if(rims!=null)DrawRim(canvas,box);
                    else FrameRect(canvas,ref box,GetStockObject(0));
                }
                BitBlt(dc,0,0,bounds.Width,bounds.Height,canvas,0,0,0xCC0020);
            }finally{EndPaint(Handle,paint);}
        }
        // Keep both tones visible on moving edges. Only the preview can collapse to a line.
        const int FrameMargin=2;
        static void DrawSnipBorder(IntPtr canvas,Box box){
            if(box.r==box.l)box.r++;
            if(box.b==box.t)box.b++;
            FrameRect(canvas,ref box,GetStockObject(0));
            box.l--;box.t--;box.r++;box.b++;
            FrameRect(canvas,ref box,GetStockObject(2));
        }
        // Stretch only the sides. The eight disjoint tiles never blend twice at a corner.
        int RimScale {get{return Math.Max(4,Math.Min(8,D(4)));}}
        void PrepareRim(){
            using(var stream=typeof(Immediate).Assembly.GetManifestResourceStream((colour?"Lens":"LensPlain")+RimScale+".bin")){
                if(stream==null)return;
                using(var reader=new BinaryReader(new System.IO.Compression.DeflateStream(stream,System.IO.Compression.CompressionMode.Decompress))){
                    rims=new Sprite[Selection.RimCorners.Length];
                    for(int i=0;i<rims.Length;i++)rims[i]=new Sprite(reader);
                }
            }
        }
        void DrawRim(IntPtr dc,Box b){
            int w=b.r-b.l,h=b.b-b.t,shorter=Math.Min(w,h);
            if(shorter<D(Selection.Small)){FrameRect(dc,ref b,GetStockObject(0));return;}
            // Shrinking the entire corner can drop the white stroke during GDI sampling.
            int index=rims.Length-1;
            while(index>0 && D(Selection.RimCorners[index])>shorter/2)index--;
            var rim=rims[index];
            int corner=Selection.RimCorners[index];
            // Round the inside and the halo separately so odd sizes keep the same baseline.
            int tile=corner*RimScale/4+Selection.GlowPadding*RimScale/4;
            int side=(int)(dpi*corner),pad=D(Selection.GlowPadding);
            int sw=rim.w,sh=rim.h/2;
            int span=side+pad;
            for(int i=0;i<2;i++){
                int tx=i==0?b.l-pad:b.r-side,ty=i==0?b.t-pad:b.b-side;
                int sx=i==0?0:sw-tile,sy=i==0?0:sh-tile;
                if(w>2*side)AlphaBlend(dc,b.l+side,ty,w-2*side,span,rim.dib.DC,tile,sy,sw-2*tile,tile,Blend(1));
                if(h>2*side)AlphaBlend(dc,tx,b.t+side,span,h-2*side,rim.dib.DC,sx,tile,tile,sh-2*tile,Blend(1));
                for(int j=0;j<2;j++){
                    bool focus=(i==0)==(x<x0) && (j==0)==(y<y0) && shorter>=D(16);
                    int top=j==0?b.t-pad:b.b-side;
                    int row=(j==0?0:sh-tile)+(focus?sh:0);
                    AlphaBlend(dc,tx,top,span,span,rim.dib.DC,sx,row,tile,tile,Blend(1));
                }
            }
        }
        void Reveal(IntPtr dc,Box b){
            int w=b.r-b.l,h=b.b-b.t;
            if(w<=0 || h<=0)return;
            int diameter=Math.Min(2*D(Selection.Radius),Math.Min(w,h)/2);
            int saved=button==2 && rims!=null && diameter>1?SaveDC(dc):0;
            if(saved!=0){
                var clip=CreateRoundRectRgn(b.l,b.t,b.r+1,b.b+1,diameter,diameter);
                if(clip!=IntPtr.Zero){ExtSelectClipRgn(dc,clip,1);DeleteObject(clip);}
            }
            BitBlt(dc,b.l,b.t,w,h,raw.DC,b.l,b.t,0xCC0020);
            if(saved!=0)RestoreDC(dc,saved);
        }
        void Begin(int key,int px,int py){
            if(key==2 && modes!=4 && sprites[0]!=null && rims==null)PrepareRim();
            button=key;x=x0=px;y=y0=py;
            firstPress=Now;
            if(fading<0)fading=Now-started;
            ctrl=!ignoreCtrl && ButtonState(17)<0;alt=!ignoreAlt && ButtonState(18)<0;
            // A plain snip can finish here. Raising WPF mid-drag stalls pointer
            // updates while the new window takes focus and captures the mouse.
            if(key!=1 || ctrl || alt)interaction.TrySetResult(true);
            else if(dragStarted!=null)dragStarted.TrySetResult(true);
            SetCapture(Handle);
        }
        internal static bool RepeatClick(int x0,int y0,int x,int y,int px,int py,double elapsed,Drawing.Size area,int timeout){
            return elapsed>=0 && elapsed<=timeout && Math.Abs(x-x0)<MinSnipSize && Math.Abs(y-y0)<MinSnipSize &&
                Math.Abs(px-x0)<=area.Width/2 && Math.Abs(py-y0)<=area.Height/2;
        }
        void MoveTo(int px,int py){
            // The unchanged centre of a large selection need not be copied again.
            int l=Math.Min(px,x),r=Math.Max(px,x),t=Math.Min(py,y),b=Math.Max(py,y);
            if(rims!=null){
                int d=D(Selection.CornerSize+Selection.GlowPadding)+1;
                int left=Math.Min(l,x0)-d,right=Math.Max(r,x0)+d,top=Math.Min(t,y0)-d,bottom=Math.Max(b,y0)+d;
                Redraw(left,t-d,right,b+d);
                Redraw(l-d,top,r+d,bottom);
                if(x!=px)Redraw(left,y0-d,right,y0+d);
                if(y!=py)Redraw(x0-d,top,x0+d,bottom);
                x=px;y=py;return;
            }
            int margin=button==1?FrameMargin:1;
            if(x!=px)Redraw(l-margin,Math.Min(t,y0)-margin,r+margin,Math.Max(b,y0)+margin);
            if(y!=py)Redraw(Math.Min(l,x0)-margin,t-margin,Math.Max(r,x0)+margin,b+margin);
            x=px;y=py;
        }
        protected override void WndProc(ref Forms.Message m){
            int msg=m.Msg;
            if(msg==515 || msg==518)msg-=2;
            if(msg==15){Draw();return;}
            if(msg==20){m.Result=(IntPtr)1;return;}
            if(msg==32){
                var p=Forms.Cursor.Position;
                SetCursor(PanelCursor(p.X-bounds.Left,p.Y-bounds.Top).Handle);
                m.Result=(IntPtr)1;return;
            }
            if(msg==16 || msg==126 || (msg==256 && m.WParam==(IntPtr)27)){Cancel();return;}
            // Capture loss only aborts input still owned by the cover.
            if(!handedOff && ((button!=0 && !released) || pressed>=0) &&
               (msg==31 || msg==533 || (msg==28 && m.WParam==IntPtr.Zero)))Cancel();
            if(button==0 && pressed<0 && !cancelled){
                // Hand over on toolbar hover or keyboard navigation. WM_MOUSEWHEEL
                // carries signed screen coordinates, unlike the client drag messages.
                long pos=m.LParam.ToInt64();
                if(msg==512){
                    var cursor=new Drawing.Point((short)pos,(short)(pos>>16));
                    if(cursor!=lastMouse && Hit(cursor.X,cursor.Y)>=0)interaction.TrySetResult(true);
                    lastMouse=cursor;
                }
                if(msg==522){
                    x=(short)pos;y=(short)(pos>>16);
                    if(Hit(x-bounds.Left,y-bounds.Top)<0)wheel+=(short)(m.WParam.ToInt64()>>16);
                    interaction.TrySetResult(true);
                    return;
                }
                if(msg==256 && (m.WParam==(IntPtr)16 || m.WParam==(IntPtr)17))interaction.TrySetResult(true);
            }
            if(msg==257 || msg==261){
                if(m.WParam==(IntPtr)16)ignoreShift=false;
                if(m.WParam==(IntPtr)17)ignoreCtrl=false;
                if(m.WParam==(IntPtr)18)ignoreAlt=false;
            }
            if(!ignoreShift && msg==256 && m.WParam==(IntPtr)16 && button==1 && ButtonState(91)>=0 && ButtonState(92)>=0)edit=true;
            if(msg==258 && button==0 && !cancelled && !enter && GetForegroundWindow()==Handle){
                char ch=(char)m.WParam.ToInt32();
                if(ch=='\b' && query.Length>0)query.Length--;
                else if(ch=='\r')enter=query.Length>0;
                else if(ch=='\t')tab=!ignoreShift && ButtonState(16)<0?-1:1;
                else if(!char.IsControl(ch) && query.Length<4096)query.Append(ch);
                interaction.TrySetResult(true);
                return;
            }
            if(!cancelled && (msg==513 || msg==516 || !released &&
                (pressed>=0 && (msg==514 || msg==512) || button!=0 && (msg==512 || msg==514 || msg==517)))){
                int data=m.LParam.ToInt32();
                int px=(short)data,py=(short)(data>>16);
                if(released){
                    if(twice || button!=(msg==513?1:2) || Hit(px,py)>=0 || !RepeatClick(x0,y0,x,y,px,py,Now-firstPress,
                        Forms.SystemInformation.DoubleClickSize,Forms.SystemInformation.DoubleClickTime))return;
                    twice=true;released=false;edit=false;
                    Begin(button,px,py);return;
                }
                if(PanelMouse(msg,px,py))return;
                if(button==0)Begin(msg==513?1:2,px,py);
                else{
                    // Show the first non-empty rectangle before the next animation tick.
                    // Keep coalescing subsequent moves, particularly on slow machines.
                    bool first=msg==512 && (x==x0 || y==y0);
                    MoveTo(px,py);
                    if(first && x!=x0 && y!=y0 && entranceClock!=null)UpdateWindow(Handle);
                }
                if(!ignoreShift && ButtonState(16)<0 && ButtonState(91)>=0 && ButtonState(92)>=0)edit=true;
                if(msg==(button==1?514:517)){
                    rectangleReady=PlainSnip &&
                        Math.Abs(Clamp(x,bounds.Width)-Clamp(x0,bounds.Width))>=MinSnipSize &&
                        Math.Abs(Clamp(y,bounds.Height)-Clamp(y0,bounds.Height))>=MinSnipSize;
                    released=true;ReleaseCapture();EndInteraction();
                }
                return;
            }
            base.WndProc(ref m);
        }
        bool WriteFramePixels(BinaryWriter pipe,Process child){
            IntPtr handle;
            const uint SectionMapRead=4;
            if(rawSection!=null && DuplicateHandle(GetCurrentProcess(),rawSection.SafeMemoryMappedFileHandle,
                child.Handle,out handle,SectionMapRead,false,0)){
                // The negative width tags a read-only section in the child handle table.
                pipe.Write(-bounds.Width);pipe.Write(bounds.Height);pipe.Write(handle.ToInt64());
                return true;
            }
            pipe.Write(bounds.Width);pipe.Write(bounds.Height);
            WriteRawPixels(pipe);
            return false;
        }
        void WriteRawPixels(BinaryWriter pipe){
            var block=new byte[65536];
            int bytes=checked(bounds.Width*bounds.Height*4);
            for(int offset=0;offset<bytes;offset+=block.Length){
                int size=Math.Min(bytes-offset,block.Length);
                Marshal.Copy(IntPtr.Add(raw.Data,offset),block,0,size);pipe.Write(block,0,size);
            }
        }
        bool PlainSnip {get{return button==1 && !ctrl && !alt && !twice;}}
        bool HoldsForFrame(bool snip){return pressed>=0 || snip && PlainSnip && !released;}
        FrameStart StartMode(bool snip){
            if(cancelled)return FrameStart.Cancel;
            if(snip && PlainSnip)return rectangleReady?FrameStart.SnipReady:FrameStart.Snip;
            return FrameStart.Panel;
        }
        int StartWait(double now){
            if(dragStarted==null || dragStarted.Task.IsCompleted || interaction.Task.IsCompleted)return 0;
            return Math.Max(0,(int)Math.Ceiling(started+LightProfile.Meet+LightProfile.Crest.End-now));
        }
        DispatcherPriority HandoffPriority(bool snip){
            return snip && rectangleReady?DispatcherPriority.Normal:DispatcherPriority.Background;
        }
        T InvokeHandoff<T>(bool snip,Func<T> action){
            var priority=HandoffPriority(snip);
            if(priority==DispatcherPriority.Normal)return owner.Invoke(action,priority);
            var step=owner.InvokeAsync(action,priority);
            // Promote a stalled step in place without overtaking a queued press or release.
            while(step.Wait(TimeSpan.FromMilliseconds(150))==DispatcherOperationStatus.Pending){
                owner.Invoke((Action)delegate{
                    const uint QS_KEY=1;
                    if((GetQueueStatus(QS_KEY|QS_MOUSEBUTTON)>>16)==0)step.Priority=DispatcherPriority.Normal;
                },DispatcherPriority.Normal);
            }
            return step.Task.GetAwaiter().GetResult();
        }
        internal void ReleaseHandoffInputs(){
            var release=ReleaseInputs;
            ReleaseInputs=null;
            if(release!=null)release();
        }
        void WaitForInteraction(){
            int left=(int)Math.Ceiling(LightProfile.Lifetime-(Now-started));
            interaction.Task.Wait(Math.Max(0,left));
        }
        bool OpeningVisible(){
            return !cancelled && button==0 && !RepeatShot && entranceClock!=null && Now-started<LightProfile.Lifetime;
        }
        internal FirstGesture AwaitGesture(bool snip,Func<bool> stopped=null,int childId=0){
            // Don't switch renderers during the wave or an ongoing frame selection.
            WaitForInteraction();
            while(stopped==null || !stopped()){
                FirstGesture gesture=null;
                // A completed rectangle cannot become a double-click. Give its
                // handoff priority, but let queued input settle for other gestures.
                var release=InvokeHandoff(snip,delegate{
                    if(!cancelled && HoldsForFrame(snip)){
                        if(GetCapture()!=Handle || GetForegroundWindow()!=Handle || !MouseButtonDown(1))Cancel();
                        else{
                            if(heldRelease==null)heldRelease=new TaskCompletionSource<bool>();
                            return heldRelease.Task;
                        }
                    }
                    // The timeout can win the race with the last composition tick.
                    // Clear the expired wave before the child starts showing its window.
                    if(!cancelled && button==0 && entranceClock!=null && Now-started>=LightProfile.Lifetime)
                        DrawEntranceFrame();
                    handedOff=true;
                    if(childId!=0){
                        if(!cancelled)AllowSetForegroundWindow(childId);
                        ReleaseHandoffInputs();
                    }
                    gesture=new FirstGesture{button=cancelled?-1:button,x0=x0,y0=y0,x=x,y=y,edit=edit,alt=alt,ctrl=ctrl,
                        released=released,twice=twice,query=query.ToString(),enter=enter,chosen=chosen,cover=Handle,
                        repeatShot=RepeatShot,wheel=wheel,tab=tab};
                    return null;
                });
                if(release==null)return gesture;
                // Recover from missing mouse-up while the native window owns it.
                release.Wait(1000);
            }
            return null;
        }
        internal BitmapSource LocalFrame(out Drawing.Rectangle screen,out Drawing.Point cursor,out IntPtr source,out double light){
            screen=bounds;cursor=initialCursor;source=previous;light=sprites[0]==null?0:started;
            if(rawSection!=null){
                try{return SectionFrame(rawSection.SafeMemoryMappedFileHandle.DangerousGetHandle(),bounds.Width,bounds.Height);}
                catch(COMException){}catch(ArgumentException){}catch(InvalidOperationException){}
            }
            var image=BitmapSource.Create(bounds.Width,bounds.Height,96,96,PixelFormats.Bgr32,null,
                raw.Data,checked(bounds.Width*bounds.Height*4),bounds.Width*4);
            image.Freeze();return image;
        }
        internal void Transfer(Process child,bool snip){
            var gate=new DispatcherFrame();
            var ui=Thread.CurrentThread;
            bool boosted=false;
            // On one processor keep the only pool worker available for queued input.
            var options=MinWorkers==1?TaskCreationOptions.LongRunning:TaskCreationOptions.None;
            Task work=Task.Factory.StartNew(delegate{
                using(var pipe=new BinaryWriter(child.StandardInput.BaseStream)){
                    pipe.Write(previous.ToInt64());
                    pipe.Write(sprites[0]==null?0:started);
                    pipe.Write(initialCursor.X);pipe.Write(initialCursor.Y);
                    pipe.Write(bounds.Left);pipe.Write(bounds.Top);
                    bool shared=WriteFramePixels(pipe,child);
                    pipe.Flush();
                    string ready=child.StandardOutput.ReadLine();
                    if(shared && ready=="pixels"){
                        WriteRawPixels(pipe);pipe.Flush();ready=child.StandardOutput.ReadLine();
                    }
                    if(ready!="ready")throw new IOException(Ui.T("Сеанс не запущен"));
                    // Keep WPF startup away from the moving crest unless input needs it.
                    int left=StartWait(Now);
                    if(left>0)Task.WaitAny(new Task[]{dragStarted.Task,interaction.Task},left);
                    var start=InvokeHandoff(snip,delegate{
                        var mode=StartMode(snip);
                        // The child is about to build the panel or thumbnail. Give the
                        // visible cover precedence until it hands off this capture.
                        bool animating=mode==FrameStart.Panel && snip && dragStarted!=null &&
                                       !interaction.Task.IsCompleted && entranceClock!=null;
                        if((animating || mode==FrameStart.Snip || mode==FrameStart.SnipReady) && ui.Priority==ThreadPriority.Normal){
                            ui.Priority=ThreadPriority.AboveNormal;
                            boosted=true;
                        }
                        if(mode==FrameStart.Panel)ReleaseHandoffInputs();
                        return mode;
                    });
                    pipe.Write((byte)start);pipe.Flush();
                    if(start==FrameStart.Cancel)return;
                    if(start==FrameStart.Panel){
                        // Keep accepting input until the child has presented the matching
                        // frame behind us. An idle opening needs no second renderer.
                        WaitForInteraction();
                        pipe.Write(InvokeHandoff(snip,OpeningVisible));pipe.Flush();
                        if(child.StandardOutput.ReadLine()!="gesture")throw new IOException(Ui.T("Кадр недоступен"));
                    }
                    var gesture=AwaitGesture(snip,()=>child.HasExited,child.Id);
                    if(gesture==null)return;
                    gesture.Write(pipe);pipe.Flush();
                    FinishTransfer(child.StandardOutput,pipe);
                }
            },CancellationToken.None,options,TaskScheduler.Default);
            work.ContinueWith(t=>{gate.Continue=false;},TaskScheduler.Default);
            try{Dispatcher.PushFrame(gate);}
            finally{if(boosted)ui.Priority=ThreadPriority.Normal;}
            work.GetAwaiter().GetResult();
            WaitForCancelFade();
        }
        void FinishTransfer(TextReader output,BinaryWriter pipe){
            string status=output.ReadLine();
            if(status!="snipped" && status!="shown")return;
            // Uncover the desktop before the child can process another shortcut.
            owner.Invoke((Action)delegate{
                entranceClock=null;
                ShowWindow(Handle,0);
                ReleasePixels();
            });
            if(status=="snipped" && output.ReadLine()!="shown")return;
            // Stay behind queued shortcuts. Background can stall indefinitely after hiding the cover.
            pipe.Write(owner.Invoke(()=>pendingKey,DispatcherPriority.Normal)??"");
            pipe.Flush();
        }
        internal void WaitForCancelFade(){
            if(cancelled && cancelTime>0){
                var fade=new DispatcherFrame();
                var timer=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(Math.Max(1,ExitMs-(Now-cancelTime)))};
                timer.Tick+=delegate{fade.Continue=false;};
                timer.Start();Dispatcher.PushFrame(fade);timer.Stop();
            }
        }
        void ReleasePixels(){
            if(rims!=null)foreach(var rim in rims)if(rim!=null)rim.Dispose();
            if(buffer!=null)buffer.Dispose();
            if(shade!=null)shade.Dispose();
            if(raw!=null)raw.Dispose();
            if(rawSection!=null)rawSection.Dispose();
            rims=null;buffer=shade=raw=null;rawSection=null;
        }
        public void Dispose(){
            ClearPanel();DestroyHandle();
            if(damage!=IntPtr.Zero)DeleteObject(damage);
            ReleasePixels();
            Marshal.FreeHGlobal(paint);
        }
    }

    sealed class FirstGesture {
        internal int button,x0,y0,x,y,chosen,wheel,tab;
        internal bool edit,alt,ctrl,released,enter,repeatShot,twice;
        internal string query;
        internal IntPtr cover;
        internal void ResumeOpening(Motion ui){
            // A drag already faded the light in the native window. Replaying the
            // elapsed pulse, even for one frame, flashes across the selection.
            if(button!=0 || repeatShot || LightProfile.Now-ui.firstLight>=LightProfile.Lifetime)return;
            ui.edges.PlayFrom(.86*ui.intensity,ui.firstLight);
            ui.edges.EnsureOpening();
        }
        internal Rect CompletedSnip(int width,int height){
            if(button!=1 || !released || twice || repeatShot || alt || ctrl || chosen>=0 ||
               wheel!=0 || tab!=0 || enter || !string.IsNullOrEmpty(query))return Rect.Empty;
            // Both endpoints are physical pixels in the original virtual desktop.
            var box=new Rect(new Point(Clamp(x0,width),Clamp(y0,height)),new Point(Clamp(x,width),Clamp(y,height)));
            return box.Width>=MinSnipSize && box.Height>=MinSnipSize?box:Rect.Empty;
        }
        internal Shots.Shot PublishSnip(BitmapSource image,Drawing.Rectangle screen,IntPtr source,bool quiet){
            var box=CompletedSnip(image.PixelWidth,image.PixelHeight);
            if(edit || box.IsEmpty)return null;
            var saved=Crop(image,box,delegate{
                // The child owns the selected pixels. WPF creation and output can still take time.
                if(source!=IntPtr.Zero && GetForegroundWindow()==cover)SetForegroundWindow(source);
                try{Console.WriteLine("snipped");}
                catch(IOException){} // Finish saving even if the parent has exited.
            });
            Shots.Origin=new Point(screen.Left+x,screen.Top+y);
            return Shots.BeginPublish(saved,quiet);
        }
        internal bool FinishSnip(Motion ui,Drawing.Rectangle screen){
            var frame=ui.earlyFrame??ui.frozen;
            if(frame==null || ui.mode!="frame")return false;
            var box=CompletedSnip(frame.PixelWidth,frame.PixelHeight);
            if(box.IsEmpty)return false;
            ui.earlyFrame=null;ui.earlyCursor=null;
            ui.DeliverShot(frame,box,edit,new Point(screen.Left+x,screen.Top+y),cover);
            return true;
        }
        bool behindCover;
        internal void Activate(Motion ui){
            ui.host.ShowActivated=true;
            if(!behindCover)ui.host.Topmost=true;
            if(ui.host.IsVisible)ui.FocusCapture(new WindowInteropHelper(ui.host).Handle,cover,!behindCover);
        }
        internal void Present(Motion ui){
            if(ui.host.IsVisible && !ui.closingPanel && !ui.closed){
                if(behindCover && ui.dragging)WaitForFrame(3,drag:ui);
                else if(ui.dragging && button>0 && MinWorkers<=4)WaitForFrame(24,drag:ui);
                else WaitForFrame(2);
            }
            if(behindCover && !ui.closed)ui.host.Topmost=true;
        }
        internal void Apply(Motion ui){
            if(ui.frozen==null || !ui.host.IsVisible)return;
            // Take input immediately, but keep the native outline above the unpainted WPF frame.
            behindCover=button==2 && !released && cover!=IntPtr.Zero && x!=x0 && y!=y0;
            Activate(ui);
            if(query.Length>0){
                ui.input.Text=query;ui.input.CaretIndex=query.Length;
            }
            if(chosen>=0){
                ui.Btn(Immediate.Buttons[chosen]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(chosen==3 || chosen==5 || chosen==7)return;
            }
            if(button==0){
                if(wheel!=0)ui.ZoomAt(ui.host.PointFromScreen(new Point(x,y)),wheel);
                if(tab!=0){
                    ScreenPick.KeyboardCue.Show(ui.host,true);
                    ui.input.MoveFocus(new TraversalRequest(tab<0?FocusNavigationDirection.Previous:FocusNavigationDirection.Next));
                }
                if(enter)ui.Submit();
                return;
            }
            var matrix=PresentationSource.FromVisual(ui.host).CompositionTarget.TransformFromDevice;
            var start=matrix.Transform(new Point(x0,y0));
            var end=matrix.Transform(new Point(x,y));
            ui.BeginDrag(button==1?MouseButton.Left:MouseButton.Right,start,twice,alt,ctrl);
            ui.editFirst|=edit;
            if(released || !MouseButtonDown(button))ui.ReleaseDrag(end);
            else{
                if(ui.fastEntry && (end-start).LengthSquared>=9){
                    ui.QuietBar(true,true);ui.mutedBar=true;
                }
                ui.pointer=end;ui.MarkDrag();
            }
        }
        internal static T WhileRendering<T>(Task<T> read){
            if(read.IsCompleted)return read.GetAwaiter().GetResult();
            var frame=new DispatcherFrame();
            read.ContinueWith(t=>{frame.Continue=false;},TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            return read.GetAwaiter().GetResult();
        }
        internal static FirstGesture Read(BinaryReader pipe){
            Console.WriteLine("gesture");
            return ReadPayload(pipe);
        }
        internal static FirstGesture ReadPayload(BinaryReader pipe){
            return new FirstGesture{button=pipe.ReadInt32(),x0=pipe.ReadInt32(),y0=pipe.ReadInt32(),x=pipe.ReadInt32(),y=pipe.ReadInt32(),
                edit=pipe.ReadBoolean(),alt=pipe.ReadBoolean(),ctrl=pipe.ReadBoolean(),released=pipe.ReadBoolean(),twice=pipe.ReadBoolean(),
                query=pipe.ReadString(),enter=pipe.ReadBoolean(),chosen=pipe.ReadInt32(),cover=new IntPtr(pipe.ReadInt64()),
                repeatShot=pipe.ReadBoolean(),wheel=pipe.ReadInt32(),tab=pipe.ReadInt32()};
        }
        internal void Write(BinaryWriter pipe){
            pipe.Write(button);pipe.Write(x0);pipe.Write(y0);pipe.Write(x);pipe.Write(y);
            pipe.Write(edit);pipe.Write(alt);pipe.Write(ctrl);pipe.Write(released);pipe.Write(twice);
            pipe.Write(query);pipe.Write(enter);pipe.Write(chosen);pipe.Write(cover.ToInt64());pipe.Write(repeatShot);
            pipe.Write(wheel);pipe.Write(tab);
        }
    }
    static BitmapSource ReadPixels(BinaryReader pipe,out IntPtr source,out Drawing.Rectangle bounds,out double started,
        out Drawing.Point cursor,Action requestPixels=null){
        source=new IntPtr(pipe.ReadInt64());
        started=pipe.ReadDouble();
        cursor=new Drawing.Point(pipe.ReadInt32(),pipe.ReadInt32());
        bounds=Forms.SystemInformation.VirtualScreen;
        if(pipe.ReadInt32()!=bounds.X || pipe.ReadInt32()!=bounds.Y)throw new IOException(Ui.T("Изменилось расположение экранов"));
        int w=pipe.ReadInt32(),h=pipe.ReadInt32();
        if(w==-bounds.Width && h==bounds.Height)return ReadSectionFrame(pipe,bounds.Width,h,requestPixels);
        if(w!=bounds.Width || h!=bounds.Height)throw new IOException(Ui.T("Изменился размер экрана"));
        return ReadFramePixels(pipe,w,h);
    }

    static BitmapSource ReadSectionFrame(BinaryReader pipe,int w,int h,Action requestPixels){
        using(var section=new SafeFileHandle(new IntPtr(pipe.ReadInt64()),true)){
            if(!section.IsInvalid){
                try{return SectionFrame(section.DangerousGetHandle(),w,h);}
                catch(COMException){}catch(ArgumentException){}catch(InvalidOperationException){}
            }
        }
        if(requestPixels==null)throw new IOException(Ui.T("Недоступен кадр"));
        requestPixels();return ReadFramePixels(pipe,w,h);
    }

    static BitmapSource SectionFrame(IntPtr section,int w,int h){
        var image=Imaging.CreateBitmapSourceFromMemorySection(section,w,h,PixelFormats.Bgr32,checked(w*4),0);
        image.Freeze();return image;
    }

    static BitmapSource ReadFramePixels(BinaryReader pipe,int w,int h){
        int bytes=checked(w*h*4);
        var image=new WriteableBitmap(w,h,96,96,PixelFormats.Bgr32,null);
        var chunk=new byte[65536];
        image.Lock();
        try{
            IntPtr target=image.BackBuffer;
            for(int offset=0;offset<bytes;){
                int n=pipe.Read(chunk,0,Math.Min(chunk.Length,bytes-offset));
                if(n==0)throw new EndOfStreamException();
                Marshal.Copy(chunk,0,IntPtr.Add(target,offset),n);
                offset+=n;
            }
            image.AddDirtyRect(new Int32Rect(0,0,w,h));
        }finally{image.Unlock();}
        image.Freeze();return image;
    }
}
