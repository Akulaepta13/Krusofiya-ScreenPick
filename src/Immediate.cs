using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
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
        Drawing.Point initialCursor;
        Dib raw,shade,buffer,rim;
        MemoryMappedFile rawSection;
        IntPtr damage;
        IntPtr previous;
        int button,x0,y0,x,y;
        bool edit,alt,ctrl,released,enter,ignoreShift,ignoreCtrl,ignoreAlt,twice;
        double firstPress;
        readonly TaskCompletionSource<bool> interaction=new TaskCompletionSource<bool>();
        internal bool RepeatShot {get;private set;}
        internal void Repeat(){RepeatShot=true;interaction.TrySetResult(true);}
        volatile bool cancelled;
        readonly StringBuilder query=new StringBuilder();
        internal Immediate(string[] settings){
            PreparePanel(settings);
            CreateHandle(new Forms.CreateParams{Caption="ScreenPick · Кадр",Style=unchecked((int)0x80000000),ExStyle=0x80,Width=2,Height=2});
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
                DrawPanel(b.DC,74);
            }
        }
        static void Dim(Dib source,Dib target,int w,int h){
            var rect=new Box{r=w,b=h};
            var brush=CreateSolidBrush(0x241410);
            try{FillRect(target.DC,ref rect,brush);}
            finally{DeleteObject(brush);}
            if(!AlphaBlend(target.DC,0,0,w,h,source.DC,0,0,w,h,207<<16))throw new InvalidOperationException("Не удалось затемнить кадр");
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
        internal void Open(string request,double invoked,string shortcut){
            started=invoked-28;
            if(request=="extra"){
                ignoreShift=shortcut.Contains("Shift+");
                ignoreCtrl=shortcut.Contains("Ctrl+");
                ignoreAlt=shortcut.Contains("Alt+");
            }
            bool quick=request=="Win+Shift+S";
            if(!quick || pixels==null)interaction.TrySetResult(true);
            bool free=quick && ButtonState(1)>=0;
            previous=GetForegroundWindow();
            initialCursor=Forms.Cursor.Position;
            bounds=Forms.SystemInformation.VirtualScreen;
            screens=Displays(bounds);
            int w=bounds.Width,h=bounds.Height;
            AllocateRaw(w,h);
            raw.Copy(bounds);
            shade=new Dib(w,h);
            Dim(raw,shade,w,h);
            buffer=new Dib(w,h);
            damage=CreateRectRgn(0,0,0,0);
            // Measure at the same DPI as the final window on a mixed-DPI desktop.
            SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,screens.Length>1?w:2,screens.Length>1?h:2,0x14);
            LocatePanel(request);
            panelTime=Now;
            SetWindowPos(Handle,new IntPtr(-1),bounds.X,bounds.Y,w,h,0x40);
            ActivateCapture(Handle,previous);
            UpdateWindow(Handle);
            owner.BeginInvoke((Action)AnimateEntrance,DispatcherPriority.Render);
            var cursor=Forms.Cursor.Position;
            if(free && ButtonState(1)<0 && bounds.Contains(cursor) && GetForegroundWindow()==Handle &&
               Hit(cursor.X-bounds.Left,cursor.Y-bounds.Top)<0)
                Begin(1,cursor.X-bounds.Left,cursor.Y-bounds.Top);
        }
        internal bool Cancel(){
            if(cancelled || buffer==null)return false;
            cancelled=true;interaction.TrySetResult(true);
            if(motion && sprites[0]!=null){cancelTime=Now;return true;}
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
                if(button!=0 && x!=x0 && y!=y0){
                    var box=new Box{l=Math.Min(x,x0),t=Math.Min(y,y0),r=Math.Max(x,x0),b=Math.Max(y,y0)};
                    BitBlt(canvas,box.l,box.t,box.r-box.l,box.b-box.t,raw.DC,box.l,box.t,0xCC0020);
                    if(rim!=null)DrawRim(canvas,box);
                    FrameRect(canvas,ref box,GetStockObject(0));
                }
                BitBlt(dc,0,0,bounds.Width,bounds.Height,canvas,0,0,0xCC0020);
            }finally{EndPaint(Handle,paint);}
        }
        const int Radius=12;
        // The initial HWND may own the entire right drag before WPF is ready.
        void PrepareRim(){
            var ramp=LightProfile.Texture(new[]{0x387aff,0x4acbff,0x4df4ae,0xffde65,0xff7160,0xffaf66});
            const int row=193*4;
            var strip=new byte[row*(2*Radius+2)];
            for(int y=0;y<=2*Radius;y++){
                int source=Math.Abs(y-Radius)*row;
                Buffer.BlockCopy(ramp,source,strip,y*row,row);
                for(int side=0;side<2;side++)
                    Buffer.BlockCopy(ramp,source+side*(row-4),strip,strip.Length-row+(side*(2*Radius+1)+y)*4,4);
            }
            rim=new Dib(193,2*Radius+2);
            Marshal.Copy(strip,0,rim.Data,strip.Length);
        }
        void DrawRim(IntPtr dc,Box b){
            int d=D(Radius),size=2*d+1,src=2*Radius+1;
            for(int i=0;i<2;i++){
                AlphaBlend(dc,b.l,(i==0?b.t:b.b-1)-d,b.r-b.l,size,rim.DC,0,0,193,src,Blend(.88));
                AlphaBlend(dc,(i==0?b.l:b.r-1)-d,b.t,size,b.b-b.t,rim.DC,i*src,src,src,1,Blend(.88));
            }
        }
        void Begin(int key,int px,int py){
            if(key==2 && colour && modes!=4 && sprites[0]!=null && rim==null)PrepareRim();
            button=key;x=x0=px;y=y0=py;
            interaction.TrySetResult(true);
            firstPress=Now;
            fading=Now-started;
            ctrl=!ignoreCtrl && ButtonState(17)<0;alt=!ignoreAlt && ButtonState(18)<0;
            SetCapture(Handle);
        }
        internal static bool RepeatClick(int x0,int y0,int x,int y,int px,int py,double elapsed,Drawing.Size area,int timeout){
            return elapsed>=0 && elapsed<=timeout && Math.Abs(x-x0)<3 && Math.Abs(y-y0)<3 &&
                Math.Abs(px-x0)<=area.Width/2 && Math.Abs(py-y0)<=area.Height/2;
        }
        void MoveTo(int px,int py){
            // The unchanged centre of a large selection need not be copied again.
            int l=Math.Min(px,x),r=Math.Max(px,x),t=Math.Min(py,y),b=Math.Max(py,y);
            if(rim!=null){
                int d=D(Radius)+1;
                int left=Math.Min(l,x0)-d,right=Math.Max(r,x0)+d,top=Math.Min(t,y0)-d,bottom=Math.Max(b,y0)+d;
                Redraw(left,t-d,right,b+d);
                Redraw(l-d,top,r+d,bottom);
                if(x!=px)Redraw(left,y0-d,right,y0+d);
                if(y!=py)Redraw(x0-d,top,x0+d,bottom);
                x=px;y=py;return;
            }
            if(x!=px){
                var strip=new Box{l=l-1,r=r+1,t=Math.Min(t,y0)-1,b=Math.Max(b,y0)+1};
                InvalidateRect(Handle,ref strip,false);
            }
            if(y!=py){
                var strip=new Box{l=Math.Min(l,x0)-1,r=Math.Max(r,x0)+1,t=t-1,b=b+1};
                InvalidateRect(Handle,ref strip,false);
            }
            x=px;y=py;
        }
        protected override void WndProc(ref Forms.Message m){
            int msg=m.Msg;
            if(msg==515 || msg==518)msg-=2;
            if(msg==15){Draw();return;}
            if(msg==20){m.Result=(IntPtr)1;return;}
            if(msg==32){SetCursor(Forms.Cursors.Cross.Handle);m.Result=(IntPtr)1;return;}
            if(msg==16 || (msg==256 && m.WParam==(IntPtr)27)){Cancel();return;}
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
                else MoveTo(px,py);
                if(!ignoreShift && ButtonState(16)<0 && ButtonState(91)>=0 && ButtonState(92)>=0)edit=true;
                if(msg==(button==1?514:517)){released=true;ReleaseCapture();}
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
        internal void Transfer(Process child){
            var gate=new DispatcherFrame();
            Task work=Task.Run(delegate{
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
                    if(ready!="ready")throw new IOException("Сеанс не запущен");
                    bool proceed=!cancelled;
                    pipe.Write(proceed);pipe.Flush();
                    if(!proceed)return;
                    if(child.StandardOutput.ReadLine()!="gesture")throw new IOException("Кадр недоступен");
                    // Cover the first WPF render stall only while idle. Input releases the transfer immediately.
                    int left=(int)Math.Min(270,LightProfile.Meet+LightProfile.Crest.End-(Now-started));
                    if(left>0)interaction.Task.Wait(left);
                    owner.Invoke((Action)delegate{
                        if(!cancelled)AllowSetForegroundWindow(child.Id);
                        pipe.Write(cancelled?-1:button);
                        pipe.Write(x0);pipe.Write(y0);pipe.Write(x);pipe.Write(y);
                        pipe.Write(edit);pipe.Write(alt);pipe.Write(ctrl);pipe.Write(released);pipe.Write(twice);
                        pipe.Write(query.ToString());pipe.Write(enter);
                        pipe.Write(chosen);pipe.Write(Handle.ToInt64());pipe.Write(RepeatShot);
                        pipe.Flush();
                    });
                    child.StandardOutput.ReadLine();
                }
            });
            work.ContinueWith(t=>{gate.Continue=false;},TaskScheduler.Default);
            Dispatcher.PushFrame(gate);
            work.GetAwaiter().GetResult();
            if(cancelled && cancelTime>0){
                var fade=new DispatcherFrame();
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(Math.Max(1,ExitMs-(Now-cancelTime)))};
                timer.Tick+=delegate{fade.Continue=false;};
                timer.Start();Dispatcher.PushFrame(fade);timer.Stop();
            }
        }
        public void Dispose(){
            ClearPanel();DestroyHandle();
            if(damage!=IntPtr.Zero)DeleteObject(damage);
            if(rim!=null)rim.Dispose();
            if(buffer!=null)buffer.Dispose();
            if(shade!=null)shade.Dispose();
            if(raw!=null)raw.Dispose();
            if(rawSection!=null)rawSection.Dispose();
            Marshal.FreeHGlobal(paint);
        }
    }

    sealed class FirstGesture {
        internal int button,x0,y0,x,y,chosen;
        internal bool edit,alt,ctrl,released,enter,repeatShot,twice;
        string query;
        IntPtr cover;
        internal void Apply(Motion ui){
            if(ui.frozen==null || !ui.host.IsVisible)return;
            ui.host.ShowActivated=true;ui.host.Topmost=true;
            ui.FocusCapture(new System.Windows.Interop.WindowInteropHelper(ui.host).Handle,cover);
            if(query.Length>0){
                ui.input.Text=query;ui.input.CaretIndex=query.Length;
            }
            if(chosen>=0){
                ui.Btn(Immediate.Buttons[chosen]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(chosen==3 || chosen==5 || chosen==7)return;
            }
            if(button==0){
                if(enter)ui.Submit();
                return;
            }
            var matrix=PresentationSource.FromVisual(ui.host).CompositionTarget.TransformFromDevice;
            var start=matrix.Transform(new Point(x0,y0));
            var end=matrix.Transform(new Point(x,y));
            ui.BeginDrag(button==1?MouseButton.Left:MouseButton.Right,start,twice,alt,ctrl);
            ui.editFirst|=edit;
            if(released || ButtonState(button)>=0)ui.ReleaseDrag(end);
            else{ui.pointer=end;ui.MarkDrag();}
        }
        internal static FirstGesture ReadWhileRendering(BinaryReader pipe){
            var frame=new DispatcherFrame();
            var read=Task.Run(()=>Read(pipe));
            read.ContinueWith(t=>{frame.Continue=false;},TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            return read.GetAwaiter().GetResult();
        }
        internal static FirstGesture Read(BinaryReader pipe){
            Console.WriteLine("gesture");
            return new FirstGesture{button=pipe.ReadInt32(),x0=pipe.ReadInt32(),y0=pipe.ReadInt32(),x=pipe.ReadInt32(),y=pipe.ReadInt32(),
                edit=pipe.ReadBoolean(),alt=pipe.ReadBoolean(),ctrl=pipe.ReadBoolean(),released=pipe.ReadBoolean(),twice=pipe.ReadBoolean(),
                query=pipe.ReadString(),enter=pipe.ReadBoolean(),chosen=pipe.ReadInt32(),cover=new IntPtr(pipe.ReadInt64()),
                repeatShot=pipe.ReadBoolean()};
        }
    }
    static BitmapSource ReadPixels(BinaryReader pipe,out IntPtr source,out Drawing.Rectangle bounds,out double started,
        out Drawing.Point cursor,Action requestPixels=null){
        source=new IntPtr(pipe.ReadInt64());
        started=pipe.ReadDouble();
        cursor=new Drawing.Point(pipe.ReadInt32(),pipe.ReadInt32());
        bounds=Forms.SystemInformation.VirtualScreen;
        if(pipe.ReadInt32()!=bounds.X || pipe.ReadInt32()!=bounds.Y)throw new IOException("Изменилось расположение экранов");
        int w=pipe.ReadInt32(),h=pipe.ReadInt32();
        if(w==-bounds.Width && h==bounds.Height)return ReadSectionFrame(pipe,bounds.Width,h,requestPixels);
        if(w!=bounds.Width || h!=bounds.Height)throw new IOException("Изменился размер экрана");
        return ReadFramePixels(pipe,w,h);
    }

    static BitmapSource ReadSectionFrame(BinaryReader pipe,int w,int h,Action requestPixels){
        using(var section=new SafeFileHandle(new IntPtr(pipe.ReadInt64()),true)){
            if(!section.IsInvalid){
                try{return SectionFrame(section.DangerousGetHandle(),w,h);}
                catch(COMException){}catch(ArgumentException){}catch(InvalidOperationException){}
            }
        }
        if(requestPixels==null)throw new IOException("Недоступен кадр");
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
