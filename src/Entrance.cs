using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

sealed partial class Motion {
    sealed partial class Immediate {
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr dc,int state);
        [DllImport("gdi32.dll")] static extern int ExtSelectClipRgn(IntPtr dc,IntPtr clip,int mode);
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr region,int x,int y);
        [DllImport("gdi32.dll")] static extern bool RectVisible(IntPtr dc,ref Box rect);
        [DllImport("user32.dll")] static extern uint GetQueueStatus(uint flags);
        const uint QS_MOUSEBUTTON=0x0004;
        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action,int param,out int value,int update);
        internal static double Now {get{return LightProfile.Now;}}
        internal static readonly string[] Buttons={"frame","video","lens","whole","type","translate","query","settings","exit"};
        sealed class Sprite : IDisposable {
            internal readonly int w,h;
            internal readonly Dib dib;
            internal Sprite(BinaryReader reader){
                w=reader.ReadInt32();h=reader.ReadInt32();
                dib=new Dib(w,h);
                int stride=w*4;
                var row=new byte[stride];
                for(int y=0;y<h;y++){
                    for(int p=0;p<stride;){
                        int n=reader.Read(row,p,stride-p);
                        if(n<=0)throw new EndOfStreamException();
                        p+=n;
                    }
                    Marshal.Copy(row,0,IntPtr.Add(dib.Data,y*stride),stride);
                }
            }
            public void Dispose(){dib.Dispose();}
        }
        readonly Sprite[] sprites=new Sprite[6];
        readonly int[][] glow=new int[6][];
        const int Width=320,Depth=62,PanelEnterMs=376,DragFadeMs=180,HeadLead=108;
        readonly int[] band=new int[Width*Depth];
        Dib pixels,vertical;
        double panelTime,cancelTime;
        double started,dpi,left,top,fieldWidth,brightness=1.15;
        double paintedTop;
        PanelRow modesRow,searchRow,optionsRow;
        IntPtr panelClip;
        bool paintedPanel;
        bool motion=true,colour=true;
        volatile Thread entranceClock;
        double lastGlow;
        bool paintedUpper,settledPanel;
        int modes,chosen=-1;
        volatile int pressed=-1;
        double fading=-1;

        void PreparePanel(string[] settings){
            int enabled;
            motion=!SystemParametersInfo(0x1042,0,out enabled,0) || enabled!=0;
            bool light=false;
            try{light=Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))!=0;}
            catch(UnauthorizedAccessException){}
            foreach(var line in settings){
                if(line.StartsWith("anim="))motion=line=="anim=1";
                if(line.StartsWith("color="))colour=line=="color=1";
                if(line=="theme=light" || line=="theme=dark")light=line=="theme=light";
                int power;
                if(line.StartsWith("light=") && int.TryParse(line.Substring(6),out power))brightness=Math.Max(.15,Math.Min(1.15,power/100.0));
            }
            if(Forms.SystemInformation.HighContrast)return;
            using(var source=typeof(Immediate).Assembly.GetManifestResourceStream((light?"Light.":"Dark.")+Ui.Language+".bin")){
                if(source==null)return;
                using(var reader=new BinaryReader(new DeflateStream(source,CompressionMode.Decompress)))
                    for(int i=0;i<sprites.Length;i++)sprites[i]=new Sprite(reader);
            }
            if(!motion || !colour)return;
            for(int i=0;i<glow.Length;i++)glow[i]=LightProfile.Texture(LightProfile.Colors[i]);
            pixels=new Dib(Width,Depth);vertical=new Dib(Depth,Width);
        }
        void ClearPanel(){
            entranceClock=null;
            if(panelClip!=IntPtr.Zero)DeleteObject(panelClip);
            foreach(var image in sprites)if(image!=null)image.Dispose();
            if(pixels!=null)pixels.Dispose();
            if(vertical!=null)vertical.Dispose();
        }
        void LocatePanel(string request){
            paintedPanel=false;
            dpi=Math.Max(1,GetDpiForWindow(Handle)/96d);
            var focus=Array.Find(screens,r=>r.Contains(initialCursor.X-bounds.Left,initialCursor.Y-bounds.Top));
            if(focus.IsEmpty)focus=screens[0];
            double width=focus.Width/dpi;
            fieldWidth=UseCompactDock(width)?0:IdleSearchWidth;
            left=focus.X/dpi+(width-fieldWidth-DockFixedWidth)*.5;
            top=focus.Y/dpi+Math.Max(15,Math.Min(46,focus.Height/dpi*.038));
            modes=request=="Win+Shift+T"?5:request=="Win+Shift+R"?4:3;
        }
        int Hit(int px,int py){
            // Input uses the last painted frame, including staggered rows and the opening clip.
            if(!paintedPanel || button!=0 || !InPanelClip(px,py))return -1;
            double u=px/dpi-left;
            if(u<0 || u>=DockFixedWidth+fieldWidth || py<D(paintedTop) || py>=D(paintedTop+DockHeight))return -1;
            double mode=u-DockInset,query=u-DockFieldX,option=query-fieldWidth-DockDivider;
            if(mode>=0 && mode<6*DockStep){
                int index=(int)(mode/DockStep);
                if(HitRow(modesRow,py,left+DockInset+DockStep*(index+.5)))return index;
            }
            if(query>=0 && query<fieldWidth && HitRow(searchRow,py,px/dpi))return 6;
            if(option>=0 && option<2*DockStep){
                int index=(int)(option/DockStep);
                if(HitRow(optionsRow,py,left+DockFieldX+fieldWidth+DockDivider+DockStep*(index+.5)))return 7+index;
            }
            return 9;
        }
        bool SearchIcon(int px){return px/dpi-left<DockFieldX+35;}
        Forms.Cursor PanelCursor(int px,int py){
            int hit=Hit(px,py);
            if(hit<0)return Forms.Cursors.Cross;
            if(hit==9)return Forms.Cursors.Arrow;
            return hit==6 && !SearchIcon(px)?Forms.Cursors.IBeam:Forms.Cursors.Hand;
        }
        bool InPanelClip(int x,int y){return panelClip==IntPtr.Zero || PtInRegion(panelClip,x,y);}
        bool HitRow(PanelRow row,int py,double center){
            return row.Blend>(1<<24) && py>=D(row.Top) && py<D(row.Top+41) && InPanelClip(D(center),D(row.Top+20.5));
        }
        bool PanelMouse(int msg,int px,int py){
            if(msg==516 && Hit(px,py)>=0)return true;
            if(msg==513){
                pressed=Hit(px,py);
                if(pressed>=0){SetCapture(Handle);return true;}
            }
            if(pressed<0)return false;
            if(msg==514){
                int hit=Hit(px,py);
                if(pressed==hit && hit<9){
                    if(hit==8)Cancel();
                    else if(hit==6){if(SearchIcon(px))enter=true;}
                    else chosen=hit;
                }
                pressed=-1;ReleaseCapture();EndInteraction();
            }
            return true;
        }
        static double EaseIn(double v){
            double r=1-Math.Max(0,Math.Min(1,v));
            return 1-r*r*r*r;
        }
        int D(double x){return (int)Math.Round(dpi*x);}
        static int Blend(double strength){return (1<<24)|((int)Math.Round(255*Math.Max(0,Math.Min(1,strength)))<<16);}
        struct PanelRow {
            internal readonly double Top;
            internal readonly int Blend;
            internal PanelRow(double top,int blend){Top=top;Blend=blend;}
        }
        void Layer(IntPtr dc,int index,double x,double y,double w,double h,int blend){
            if(blend==(1<<24))return;
            var src=sprites[index];
            AlphaBlend(dc,D(x),D(y),D(x+w)-D(x),D(y+h)-D(y),src.dib.DC,0,0,src.w,src.h,blend);
        }
        Box PanelBounds(){
            return new Box{l=D(left-34),t=Math.Max(0,D(top-64)),r=D(left+DockFixedWidth+34+fieldWidth),b=D(top+94)};
        }
        void DrawPanel(IntPtr dc,double ms,double now){
            if(fieldWidth==0 || sprites[0]==null)return;
            var area=PanelBounds();
            if(paintedPanel && !RectVisible(dc,ref area))return;
            double k=motion?(cancelTime>0?cancelTime:now)-panelTime:500;
            double closing=cancelTime>0?LightProfile.Smooth(now-cancelTime,0,ExitMs):0;
            double quiet=fading<0?0:EaseIn((ms-fading)/132);
            double a=(.48+.52*LightProfile.Smooth(k,0,146))*(1-.68*quiet)*(1-closing);
            double y=top-14*(1-EaseIn(k/345))-6*quiet-12*closing;
            double width=DockFixedWidth+fieldWidth;
            int saved=SaveDC(dc);
            double opening=LightProfile.Smooth(k,0,300),shadow=LightProfile.Smooth(k,300,PanelEnterMs);
            if(panelClip!=IntPtr.Zero)DeleteObject(panelClip);
            panelClip=IntPtr.Zero;
            if(shadow<1){
                double trim=width*(.35*(1-opening)+.19*closing)-32*shadow;
                int diameter=D(2*DockRadius+64*shadow);
                panelClip=CreateRoundRectRgn(D(left+trim),D(y-32*shadow),D(left+width-trim),D(y+DockHeight+32*shadow),diameter,diameter);
                if(panelClip!=IntPtr.Zero)ExtSelectClipRgn(dc,panelClip,1);
            }
            Layer(dc,0,left-32,y-32,width+64,DockHeight+64,Blend(a));
            double m=LightProfile.Smooth(k,60,255),o=LightProfile.Smooth(k,100,298);
            modesRow=new PanelRow(y+DockPaddingY+5*(1-m),Blend(a*m));
            searchRow=new PanelRow(y+DockPaddingY+5*(1-EaseIn(k/265)),Blend(a*LightProfile.Smooth(k,20,183)));
            optionsRow=new PanelRow(y+DockPaddingY+5*(1-o),Blend(a*o));
            Layer(dc,modes,left+DockInset,modesRow.Top,ModeLayerWidth,41,modesRow.Blend);
            Layer(dc,1,left+DockFieldX,searchRow.Top,fieldWidth,41,searchRow.Blend);
            Layer(dc,2,left+DockFieldX+fieldWidth,optionsRow.Top,OptionLayerWidth,41,optionsRow.Blend);
            RestoreDC(dc,saved);
            paintedTop=y;paintedPanel=true;
            // A button can appear under a stationary pointer without WM_SETCURSOR.
            if(!settledPanel && button==0 && !cancelled && buffer!=null &&
                lastMouse.X>=area.l && lastMouse.X<area.r && lastMouse.Y>=area.t && lastMouse.Y<area.b &&
                GetForegroundWindow()==Handle)
                SetCursor(PanelCursor(lastMouse.X,lastMouse.Y).Handle);
        }

        // Resample the same premultiplied textures as EdgeLight, only along the narrow perimeter.
        void DrawLight(IntPtr dc,double ms){
            if(pixels==null)return;
            foreach(var screen in screens)DrawLight(dc,ms,screen);
        }
        void DrawLight(IntPtr dc,double t,System.Drawing.Rectangle bounds){
            double distance=LightProfile.Distance((bounds.Width+bounds.Height)/dpi,t);
            double fade=fading<0?1:1-LightProfile.Smooth(t,fading,fading+DragFadeMs);
            if(cancelTime>0)fade*=1-LightProfile.Smooth(Now-cancelTime,0,ExitMs);
            for(int i=0;i<6 && fade>0;i+=2){
                bool side=i==2;
                int width=side?bounds.Height:bounds.Width/2;
                double front=distance-(i==0?0:(bounds.Width*.5+(side?0:bounds.Height))/dpi);
                if(front<=-HeadLead)break;
                double shift,depth;
                double strength=LightProfile.Pulse(i,fading<0?t:Math.Min(t,fading),out shift,out depth);
                if(strength<=0)continue;
                int alpha=Blend(.86*brightness*fade*strength);
                if(alpha==(1<<24))continue;
                int thickness=D(Depth*depth);
                for(int j=i;j<=i+1;j++){
                    int dx=bounds.X+(j==1 || j==5?width:j==3?bounds.Width-thickness:0);
                    int dy0=i==0?bounds.Bottom-thickness:bounds.Y;
                    int w=side?thickness:width,h=side?width:thickness;
                    var strip=new Box{l=dx,t=dy0,r=dx+w,b=dy0+h};
                    if(!RectVisible(dc,ref strip))continue;
                    bool flip=j==0 || j==5;
                    var source=glow[j];
                    // Only an advancing front can leave the rest of the strip unwritten.
                    if(width/dpi-front>=HeadLead)Array.Clear(band,0,band.Length);
                    for(int u=0;u<Width;u++){
                        double along=(u+.5)/Width;
                        double delta=along*width/dpi-front;
                        if(delta>=HeadLead)break;
                        double mask=1-LightProfile.Smooth(delta,-142,HeadLead);
                        const int stride=LightProfile.TextureWidth;
                        int p=Math.Max(0,Math.Min(stride-1,(int)Math.Round(((along-shift+.16)/1.32)*(stride-1))));
                        int loc=side?(Width-u-1)*Depth:flip?Width-1-u:u;
                        if(i==0)loc+=(Depth-1)*Width;
                        if(j==3)loc+=Depth-1;
                        int step=side?(j==2?1:-1):i==0?-Width:Width;
                        double head=(delta+40)/190,core=(delta+19)/78;
                        double broad=head*head,fine=core*core;
                        if(mask==1 && broad>=1 && fine>=1){
                            for(int v=0;v<Depth;v++,p+=stride,loc+=step)band[loc]=source[p];
                            continue;
                        }
                        for(int v=0;v<Depth;v++,p+=stride,loc+=step){
                            double dy=v*depth;
                            double spot=broad+dy*dy/1764;
                            double tip=fine+dy*dy/100;
                            double flash=0;
                            if(spot<1){double f=1-Math.Sqrt(spot);flash=.60*f*f;}
                            if(tip<1){double f=1-Math.Sqrt(tip);flash+=.60*f*f*(1-flash);}
                            double a=(1-flash)*mask;
                            int white=(int)(255*flash*mask);
                            int c=source[p];
                            band[loc]=white+(int)((c&255)*a) | (white+(int)((c>>8&255)*a))<<8 |
                                (white+(int)((c>>16&255)*a))<<16 | (white+(int)((c>>24&255)*a))<<24;
                        }
                    }
                    var bitmap=side?vertical:pixels;
                    GdiFlush();Marshal.Copy(band,0,bitmap.Data,band.Length);
                    AlphaBlend(dc,dx,dy0,w,h,
                        bitmap.DC,0,0,side?Depth:Width,side?Width:Depth,alpha);
                }
            }
            if(fade>0 && (fading<0 || fading>LightProfile.Meet+LightProfile.Crest.Start))
                DrawCrest(dc,bounds,t-LightProfile.Meet,fade);
        }
        static double Shine(double radius){
            if(radius>=1)return 0;
            double r=Math.Sqrt(radius);
            return r<.39?1-.62*r/.39:.38*(1-r)/.61;
        }
        double CrestScale(int width){return Math.Min(1.4,width/(1048*dpi));}
        // Reuse the edge strip for the top ripple until WPF takes over, even on a slow launch.
        void DrawCrest(IntPtr dc,System.Drawing.Rectangle bounds,double t,double fade){
            if(t<=LightProfile.Crest.Start || t>=LightProfile.Crest.End)return;
            double scale=CrestScale(bounds.Width);
            int half=D(520*scale),mid=bounds.X+bounds.Width/2;
            var area=new Box{l=mid-half,r=mid+half,t=bounds.Y,b=bounds.Y+D(Depth)};
            if(!RectVisible(dc,ref area))return;
            var crest=new LightProfile.Crest(t);
            double flashWidth=200+66*crest.Envelope,flashHeight=28+30*crest.Light;
            for(int u=0;u<Width/2;u++){
                double x=(Width*.5-u-.5)*1040/Width;
                double y=crest.HeightAt(x);
                double edge=crest.Envelope*Math.Min(1,(520-x)/312);
                double centre=x*x/(flashWidth*flashWidth);
                double near=(x-crest.Spread)*scale,far=(x+crest.Spread)*scale;
                near=near*near/(122*122);far=far*far/(122*122);
                for(int v=0;v<Depth;v++){
                    double dy=v+.5-1,h=v+.5-crest.Height*.4;
                    double white=221*crest.Light*Shine(centre+dy*dy/(flashHeight*flashHeight));
                    double d=Math.Abs(v+.5-y);
                    double water=(v<y?163:0)*edge;
                    double heads=Math.Min(255,154*crest.Envelope*(Shine(near+h*h/1764)+Shine(far+h*h/1764)));
                    double stroke=edge*((d<11?42:0)+(d<3?119:0));
                    double glint=255*edge*Math.Max(0,Math.Min(1,1.55-d));
                    double baseAlpha=water+white*(1-water/255);
                    double tint=water*(1-heads/255)*(1-stroke/255)+stroke;
                    double alpha=baseAlpha+heads*(1-baseAlpha/255);
                    alpha+=stroke*(1-alpha/255);
                    alpha+=glint*(1-alpha/255);
                    tint*=1-glint/255;
                    band[v*Width+u]=band[(v+1)*Width-1-u]=
                        (int)alpha<<24 | (int)(alpha-.66*tint)<<16 | (int)(alpha-.37*tint)<<8 | (int)alpha;
                }
            }
            GdiFlush();Marshal.Copy(band,0,pixels.Data,band.Length);
            AlphaBlend(dc,area.l,area.t,2*half,D(Depth),
                pixels.DC,0,0,Width,Depth,Blend(.86*brightness*fade));
        }
        void PaintEntrance(IntPtr dc){
            double now=Now,ms=now-started;
            DrawLight(dc,ms);
            DrawPanel(dc,ms,now);
        }
        void Redraw(int l,int t,int r,int b){
            var box=new Box{l=l,t=t,r=r,b=b};
            InvalidateRect(Handle,ref box,false);
        }
        void AnimateEntrance(){
            if(entranceClock!=null || Handle==IntPtr.Zero || buffer==null ||
               !motion || sprites[0]==null || (fieldWidth==0 && !colour))return;
            // The pacing thread only waits for composition and queues one paint.
            // Keep it responsive while the child initializes WPF on a busy CPU.
            entranceClock=new Thread(PaceEntrance){IsBackground=true,Priority=ThreadPriority.AboveNormal};
            entranceClock.Start();
        }
        void PaceEntrance(){
            // Wait for the next composition while the owner paints this one. Keep at most
            // one pending redraw, even when drawing takes longer than one display frame.
            var clock=Thread.CurrentThread;
            bool single=MinWorkers==1,immediate=false,overlap=false;
            DispatcherOperation pending=null;
            Action draw=delegate{
                if(entranceClock!=clock)return;
                // A queued press has not yet set button. Let the owner process it first.
                if(!cancelled && !released && (GetQueueStatus(QS_MOUSEBUTTON)>>16)!=0)return;
                DrawEntranceFrame();
            };
            while(entranceClock==clock){
                double tick=Now;
                if(single || FlushDesktop()!=0)Thread.Sleep(18);
                // Composition can stop pacing us (e.g. during display changes).
                // A single short wait is normal when we catch the end of a refresh.
                bool fast=Now-tick<1;
                if(fast && immediate)Thread.Sleep(18);
                immediate=fast;
                if(entranceClock!=clock || owner.HasShutdownStarted)return;
                // The fade competes with the panel opening. Keep the same priority
                // until input, but yield when frames run long on consecutive refreshes.
                var status=pending==null?DispatcherOperationStatus.Completed:pending.Status;
                if(status==DispatcherOperationStatus.Pending)continue;
                bool busy=status==DispatcherOperationStatus.Executing;
                if(busy && overlap)continue;
                overlap=busy;
                bool wave=button==0 && pressed<0 && !interaction.Task.IsCompleted;
                pending=owner.BeginInvoke(draw,wave || pending==null?DispatcherPriority.Render:DispatcherPriority.Background);
            }
        }
        enum Edges { None, All, Moving, Crest, Upper, Lower }
        Edges NextEdges(double now){
            // Clear once after a drag, even if the panel is still settling.
            if(!colour || fading>=0 && lastGlow-started>=fading+DragFadeMs)return Edges.None;
            double ms=now-started;
            if(fading>=0 || cancelTime>0 || ms>=LightProfile.Lifetime || now-lastGlow>=10)return Edges.All;
            if(ms<LightProfile.Meet || now-panelTime<PanelEnterMs)return Edges.Moving;
            if(ms<LightProfile.Meet+LightProfile.Crest.End)return Edges.Crest;
            // Keep each blit's bounding box to half a display on fast refreshes.
            // Start at the top to clear the crest.
            return paintedUpper?Edges.Lower:Edges.Upper;
        }
        void DrawEntranceFrame(){
            double now=Now;
            var edges=NextEdges(now);
            // Present the last faded frame once. MoveTo handles the rest of a long drag.
            bool done=cancelTime>0?now-cancelTime>=ExitMs:
                now-started>=(colour?LightProfile.Lifetime:1200) ||
                fading>=0 && now-started>=fading+DragFadeMs && now-panelTime>=PanelEnterMs;
            int d=D(63);
            bool panel=fieldWidth>0 && (!settledPanel || fading>=0 || cancelTime>0);
            if(panel){
                var area=PanelBounds();
                InvalidateRect(Handle,ref area,false);
            }
            if(edges!=Edges.None)foreach(var r in screens){
                if(edges==Edges.Crest){
                    int mid=r.Left+r.Width/2,half=D(520*CrestScale(r.Width));
                    Redraw(mid-half,r.Top,mid+half,r.Top+d);
                    continue;
                }
                if(edges==Edges.Upper || edges==Edges.Lower){
                    bool upper=edges==Edges.Upper;
                    int split=r.Top+r.Height/2;
                    int y=upper?r.Top:r.Bottom-d;
                    Redraw(r.Left,y,r.Right,y+d);
                    int from=upper?r.Top+d:split,to=upper?split:r.Bottom-d;
                    if(from<to){
                        Redraw(r.Left,from,r.Left+d,to);
                        Redraw(r.Right-d,from,r.Right,to);
                    }
                    continue;
                }
                double span=(r.Width+r.Height)/dpi;
                double tail=edges==Edges.Moving?LightProfile.Distance(span,lastGlow-started)-LightProfile.HeadTail:0;
                if(tail<=r.Width*.5/dpi)Redraw(r.Left,r.Bottom-d,r.Right,r.Bottom);
                // Before the crest the wave only travels forward, including during a drag.
                double front=now-started<LightProfile.Meet+LightProfile.Crest.Start?
                    (LightProfile.Distance(span,now-started)+HeadLead)*dpi:double.PositiveInfinity;
                if(front>r.Width*.5+r.Height-d)Redraw(r.Left,r.Top,r.Right,r.Top+d);
                if(front<=r.Width*.5 || tail>(r.Width*.5+r.Height)/dpi)continue;
                Redraw(r.Left,r.Top+d,r.Left+d,r.Bottom-d);
                Redraw(r.Right-d,r.Top+d,r.Right,r.Bottom-d);
            }
            if(UpdateWindow(Handle)){
                if(panel && now-panelTime>=PanelEnterMs)settledPanel=true;
                if(edges!=Edges.Moving && edges!=Edges.Crest){
                    lastGlow=now;
                    paintedUpper=edges==Edges.Upper;
                }
            }
            if(done)entranceClock=null;
        }
    }
}
