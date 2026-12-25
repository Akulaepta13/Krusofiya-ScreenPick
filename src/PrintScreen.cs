using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

sealed partial class Motion {
    static bool TryPrintDesktop(string chord,bool animateFlash,bool withInterface=false){
        if(chord!="PrintScreen")return false;
        try{
            if(ScreenFlash.Stop() | (!withInterface && Shots.Hide()))FlushDesktop();
            var bounds=Forms.SystemInformation.VirtualScreen;
            var image=Grab(bounds,animateFlash,withInterface);
            if(Shots.SortByApp)Shots.SourceApp=ApplicationName(GetForegroundWindow());
            Shots.Publish(image,false);
        }catch(Exception ex){Shots.Status("Не удалось снять экран",ex.Message);}
        return true;
    }

    // Only opacity changes. The desktop keeps moving and the window never receives focus or clicks.
    sealed class ScreenFlash:Forms.NativeWindow {
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window,int key,byte alpha,int flags);
        const int NoActivate=0x08000000,Layered=0x80000,ToolWindow=0x80,Transparent=0x20;
        const int Popup=unchecked((int)0x80000000),BlackRect=4;
        static ScreenFlash active;
        readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(10)};
        readonly Stopwatch clock=new Stopwatch();
        internal static bool Stop(){
            if(active==null)return false;
            active.timer.Stop();
            if(active.Handle!=IntPtr.Zero)active.DestroyHandle();
            active=null;
            return true;
        }
        internal static byte Alpha(double ms){
            if(ms<=0 || ms>=180)return 0;
            double t=ms<45?ms/45:(180-ms)/135;
            return (byte)Math.Round(36*t*t*(3-2*t));
        }
        internal static void Start(System.Drawing.Rectangle bounds){
            try{
                var flash=active=new ScreenFlash();
                flash.CreateHandle(new Forms.CreateParams{ClassName="STATIC",Style=Popup|BlackRect,
                    ExStyle=NoActivate|Layered|ToolWindow|Transparent});
                DisableWindowTransition(flash.Handle);
                if(!flash.SetAlpha(3) || !SetWindowPos(flash.Handle,new IntPtr(-1),bounds.X,bounds.Y,
                    bounds.Width,bounds.Height,0x50)){Stop();return;}
                flash.timer.Tick+=flash.Tick;
                flash.clock.Start();
                flash.timer.Start();
            }catch(System.ComponentModel.Win32Exception){Stop();}
        }
        bool SetAlpha(byte opacity){return SetLayeredWindowAttributes(Handle,0,opacity,2);}
        void Tick(object sender,EventArgs args){
            if(active!=this)return;
            double ms=clock.Elapsed.TotalMilliseconds;
            if(ms>=180 || !SetAlpha(Alpha(ms)))Stop();
        }
    }
}
