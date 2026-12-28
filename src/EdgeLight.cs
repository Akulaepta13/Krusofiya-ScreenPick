using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class LightProfile {
    internal static double Now {get{return Stopwatch.GetTimestamp()*1000d/Stopwatch.Frequency;}}
    internal const double Meet=600, Lifetime=2400, Depth=62;
    internal const double HeadTail=40+190; // Distance from the front to the back of its broad highlight.
    internal static readonly int[][] Colors={
            new[]{0x79a4ff,0x68ebff,0xab96ff},new[]{0x79a4ff,0xe7a4ff,0xffbb94},
            new[]{0xab96ff,0xe4b7ff,0x92a4ff,0x83f4ff},new[]{0xffbb94,0xfbabbf,0xffba8b,0xff9ac8},
            new[]{0x83f4ff,0x739bff,0xa49fff},new[]{0xff9ac8,0xd2abff,0xa49fff}
        };
    internal static double Smooth(double t,double a,double b) {
        double u=Math.Min(1,Math.Max(0,(t-a)/(b-a)));
        return u*u*(3-2*u);
    }

    internal const int TextureWidth=193;
    internal static int[] Texture(int[] colors){
        const int w=TextureWidth,h=(int)Depth;
        var pixels=new int[w*h];
        for(int y=0;y<h;y++) {
            double a=.47*Math.Exp(-y/5.0)+.53*Math.Exp(-y/22.0);
            a*=1-Smooth(y,36,62);
            double white=.54*Math.Exp(-y*y/1.9);
            double saturation=.78*(1-white);
            for(int x=0;x<w;x++) {
                double u=Math.Max(0,Math.Min(1,1.32*x/(w-1)-.16))*(colors.Length-1);
                int i=Math.Min((int)u,colors.Length-2);
                int pixel=(int)Math.Round(a*255)<<24;
                double mix=Smooth(u,i,i+1);
                for(int c=0;c<3;c++) {
                    int v=colors[i]>>(8*c)&255, next=colors[i+1]>>(8*c)&255;
                    double channel=v+(next-v)*mix;
                    channel=Math.Max(0,channel-saturation*(255-channel));
                    pixel|=(int)Math.Round(a*(channel+(255-channel)*white))<<(8*c);
                }
                pixels[y*w+x]=pixel;
            }
        }
        return pixels;
    }
    internal static double Pulse(int i,double phase,out double shift,out double depth){
        double delay=i==0?0:i==2?115:235;
        double age=phase-delay;
        double peak=.56*Smooth(age,0,95)+.41*Smooth(age,0,336)-.56*Smooth(age,336,984)
                   +.17*Smooth(age,984,1368);
        shift=.072*Math.Sin((age-115)*.0042)+(i==0?.074:i==4?-.074:0);
        depth=.72+.28*peak;
        return peak*(1-Smooth(phase,1368+delay,Lifetime));
    }
    // Both renderers must place the crests at the same position during the window handoff.
    internal struct Crest {
        internal const double Start=-57,End=510;
        internal readonly double Light,Envelope,Spread,Height;
        readonly double front,width;
        internal Crest(double t){
            Light=Smooth(t,Start,43)*(1-Smooth(t,43,273));
            Envelope=Smooth(t,-13,82)*(1-Smooth(t,82,End));
            double elapsed=Math.Max(0,t);
            Spread=.85*(Math.Sqrt(elapsed*elapsed+1600)-40);
            front=Math.Sqrt(Spread*Spread+400);
            width=68+19*Smooth(t,70,390);
            Height=Envelope*18;
        }
        internal double HeightAt(double x){
            double u=(Math.Sqrt(x*x+400)-front)/width;
            return 1+Height*(Math.Exp(-u*u)+.29*Math.Exp(-2.1*(u+1.87)*(u+1.87)));
        }
    }
    internal static double Distance(double span,double ms){
        double p=ms/Meet;
        return span*(.7*p+.3*Smooth(p,0,1));
    }
}

internal sealed class EdgeLight : FrameworkElement {
    const double Meet=LightProfile.Meet,Lifetime=LightProfile.Lifetime,Depth=LightProfile.Depth;
    internal double PixelScale=1;
    double? started;
    readonly VisualCollection visuals;
    readonly DrawingVisual ripple=new DrawingVisual();
    readonly Arm[] arms;
    double strength,fade=-1,fadeMs=180;

    // Keep mask updates confined to narrow visuals along the edges.
    sealed class Arm : DrawingVisual {
        readonly BitmapSource glow;
        readonly TranslateTransform travel=new TranslateTransform();
        readonly MatrixTransform drift=new MatrixTransform();
        readonly LinearGradientBrush front=new LinearGradientBrush {
            MappingMode=BrushMappingMode.Absolute, StartPoint=new Point(-142,0), EndPoint=new Point(108,0)
        };
        double length,offset;

        internal Arm(params int[] colors) {
            glow=Texture(colors);
            front.GradientStops.Add(new GradientStop(Colors.White,0));
            front.GradientStops.Add(new GradientStop(Color.FromArgb(242,255,255,255),.24));
            front.GradientStops.Add(new GradientStop(Color.FromArgb(165,255,255,255),.54));
            front.GradientStops.Add(new GradientStop(Color.FromArgb(28,255,255,255),.82));
            front.GradientStops.Add(new GradientStop(Colors.Transparent,1));
            front.Transform=travel;
            Opacity=0;
        }

        internal void Place(double start,double span,Matrix matrix) {
            length=span;
            offset=start;
            Transform=new MatrixTransform(matrix);
            var band=new Rect(0,0,span,Depth);
            Clip=new RectangleGeometry(band);
            using(var dc=RenderOpen()) {
                dc.PushTransform(drift);
                dc.DrawImage(glow,new Rect(-span*.16,0,span*1.32,Depth));
                dc.Pop();
                dc.PushTransform(travel);
                dc.DrawEllipse(Head,null,new Point(-40,0),190,42);
                dc.DrawEllipse(Head,null,new Point(-19,0),78,10);
                dc.Pop();
            }
        }

        internal void Draw(double distance,double alpha,double shift,double depth) {
            double x=distance-offset;
            if(x<=-108 || alpha==0){Opacity=0;return;}
            drift.Matrix=new Matrix(1,0,0,depth,shift*length,0);
            if(x<length+LightProfile.HeadTail) {
                travel.X=x;
                OpacityMask=x<length+142?front:null;
            } else if(travel.X!=length+LightProfile.HeadTail) {
                travel.X=length+LightProfile.HeadTail;
                OpacityMask=null;
            }
            Opacity=alpha;
        }
    }

    // Bake the colour and the transverse falloff once, not a blur pass per frame.
    static BitmapSource Texture(int[] colors) {
        const int w=LightProfile.TextureWidth,h=(int)Depth;
        var pixels=LightProfile.Texture(colors);
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
        image.Freeze();
        return image;
    }

    static RadialGradientBrush Shine(byte alpha) {
        var brush=new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha,255,255,255),0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha*.38),224,245,255),.39));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,218,239,255),1));
        brush.Freeze();
        return brush;
    }
    static readonly Brush Head=Shine(154),Flash=Shine(221);
    static readonly Pen Halo=Stroke(Color.FromArgb(42,100,151,255),22);
    static readonly Pen Ridge=Stroke(Color.FromArgb(144,116,150,255),6);
    static readonly Pen Glint=Stroke(Colors.White,2.1);
    static readonly Brush Water=LightBand();
    static Brush LightBand() {
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,64,156,255),0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(163,66,179,255),.30));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(162,139,131,255),.50));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(163,241,132,241),.70));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,255,144,148),1));
        brush.Freeze();
        return brush;
    }
    static Pen Stroke(Color color,double width) {
        var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        var clear=Color.FromArgb(0,color.R,color.G,color.B);
        brush.GradientStops.Add(new GradientStop(clear,0));
        brush.GradientStops.Add(new GradientStop(color,.30));
        brush.GradientStops.Add(new GradientStop(color,.70));
        brush.GradientStops.Add(new GradientStop(clear,1));
        var pen=new Pen(brush,width);
        pen.Freeze();
        return pen;
    }

    internal EdgeLight() {
        visuals=new VisualCollection(this);
        IsHitTestVisible=false;
        arms=Array.ConvertAll(LightProfile.Colors,c=>new Arm(c));
        foreach(var arm in arms)visuals.Add(arm);
        visuals.Add(ripple);
        Unloaded+=delegate { Stop(); };
        IsVisibleChanged+=delegate { if(!IsVisible)Stop(); };
    }

    protected override int VisualChildrenCount {get{return visuals.Count;}}
    protected override Visual GetVisualChild(int i){return visuals[i];}

    protected override void OnRenderSizeChanged(SizeChangedInfo change) {
        base.OnRenderSizeChanged(change);
        double w=ActualWidth,h=ActualHeight,m=w*.5;
        if(m<=0 || h<=0)return;
        // Avoid a one-pixel seam where two half-opacity edges meet on odd screens.
        var host=PresentationSource.FromVisual(this);
        double scale=host==null?PixelScale:host.CompositionTarget.TransformToDevice.M11;
        double join=Math.Round(m*scale)/scale;
        arms[0].Place(0,m,new Matrix(-join/m,0,0,-1,join,h));
        arms[1].Place(0,m,new Matrix((w-join)/m,0,0,-1,join,h));
        arms[2].Place(m,h,new Matrix(0,-1,1,0,0,h));
        arms[3].Place(m,h,new Matrix(0,-1,-1,0,w,h));
        arms[4].Place(m+h,m,new Matrix(join/m,0,0,1,0,0));
        arms[5].Place(m+h,m,new Matrix((join-w)/m,0,0,1,w,0));
        if(started.HasValue)Frame(LightProfile.Now-started.Value);
    }

    internal void Play(double intensity) {PlayFrom(intensity,LightProfile.Now);}
    internal void PlayFrom(double intensity,double start) {
        Stop();
        double offset=LightProfile.Now-start;
        if(!(intensity>0) || offset>=Lifetime)return;
        strength=Math.Min(1,intensity);
        fade=-1;
        started=start;
        if(offset>0)Frame(offset);
        CompositionTarget.Rendering+=Tick;
    }
    internal void FadeOut(double duration=180) {
        if(started.HasValue && fade<0){fade=LightProfile.Now-started.Value;fadeMs=duration;}
    }
    internal void Stop() {
        if(started.HasValue)CompositionTarget.Rendering-=Tick;
        started=null;
        foreach(var arm in arms)arm.Opacity=0;
        ripple.Opacity=0;
    }
    void Tick(object sender,EventArgs e){
        if(started.HasValue)Frame(LightProfile.Now-started.Value);
    }

    internal void Frame(double t) {
        if(t>=Lifetime || (fade>=0 && t>=fade+fadeMs)){Stop();return;}
        double gain=strength*(fade<0?1:1-LightProfile.Smooth(t,fade,fade+fadeMs));
        // Don't start a new pulse if a selection interrupts the opening.
        double phase=fade<0?t:Math.Min(t,fade);
        double distance=LightProfile.Distance(ActualWidth+ActualHeight,t);
        // The prototype's 14 / 41 / 57 percent brightness keys travel up the screen.
        for(int i=0;i<arms.Length;i+=2) {
            double shift,depth;
            double alpha=gain*LightProfile.Pulse(i,phase,out shift,out depth);
            arms[i].Draw(distance,alpha,shift,depth);
            arms[i+1].Draw(distance,alpha,shift,depth);
        }
        if(fade<0 || fade>Meet+LightProfile.Crest.Start)Collision(t-Meet,gain);
    }

    void Collision(double t,double gain) {
        if(t<=LightProfile.Crest.Start || t>=LightProfile.Crest.End){ripple.Opacity=0;return;}
        var crest=new LightProfile.Crest(t);
        double light=crest.Light,envelope=crest.Envelope,spread=crest.Spread,height=crest.Height;
        double centre=ActualWidth*.5;
        double scale=Math.Min(1.4,centre/524);
        var path=new StreamGeometry();
        using(var line=path.Open()){
            const int end=520,step=10;
            double prev=1,y=1,next=crest.HeightAt(-end+step);
            line.BeginFigure(new Point(centre-end*scale,0),true,true);
            line.LineTo(new Point(centre-end*scale,1),false,true);
            for(int x=-end;x<end;x+=step) {
                double after=crest.HeightAt(x+2*step);
                double left=centre+x*scale,dx=step*scale;
                line.BezierTo(new Point(left+dx/3,y+(next-prev)/6),
                    new Point(left+2*dx/3,next-(after-y)/6),new Point(left+dx,next),true,true);
                prev=y;y=next;next=after;
            }
            line.LineTo(new Point(centre+end*scale,0),false,true);
        }
        path.Freeze();
        ripple.Opacity=gain;
        using(var dc=ripple.RenderOpen()) {
            dc.PushOpacity(light);
            dc.DrawEllipse(Flash,null,new Point(centre,1),scale*(200+66*envelope),28+30*light);
            dc.Pop();
            dc.PushOpacity(envelope);
            dc.DrawGeometry(Water,Halo,path);
            dc.DrawEllipse(Head,null,new Point(centre-spread*scale,height*.4),122*scale,42);
            dc.DrawEllipse(Head,null,new Point(centre+spread*scale,height*.4),122*scale,42);
            dc.DrawGeometry(null,Ridge,path);
            dc.DrawGeometry(null,Glint,path);
            dc.Pop();
        }
    }
}
