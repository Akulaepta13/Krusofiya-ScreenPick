using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed class Selection : FrameworkElement {
    internal const int Radius=14,GlowPadding=12,CornerSize=24,Small=12;
    // At native size a one-pixel stroke survives even on a very narrow selection.
    internal static readonly int[] RimCorners={Small/2,8,12,16,CornerSize};
    readonly ImageBrush pixels=new ImageBrush{ViewportUnits=BrushMappingMode.Absolute,Stretch=Stretch.Fill};
    readonly RectangleGeometry cut=new RectangleGeometry();
    static readonly Pen white=new Pen(Brushes.White,1.15),backing=new Pen(Brushes.Gray,3.15),
        outline=new Pen(Brushes.White,1.35),
        corners=new Pen(Brushes.White,2.7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
    Pen[] halo;
    Brush tint;
    static Pen Colored(Brush source,double width,double alpha){
        var b=source.CloneCurrentValue();
        b.RelativeTransform=source.RelativeTransform;
        b.Opacity=source.Opacity*alpha;
        return new Pen(b,width);
    }
    bool lens,held;
    internal bool AwaitingFirstOutline {get;private set;}
    Point start;
    readonly System.Diagnostics.Stopwatch clock=new System.Diagnostics.Stopwatch();
    public Selection(){RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.NearestNeighbor);}
    public void Clear(){
        Stop();
        AwaitingFirstOutline=false;
        cut.Rect=Rect.Empty;
        pixels.ImageSource=null;
        halo=null;tint=null;
        InvalidateVisual();
    }
    public void Show(BitmapSource source,Rect full,Rect box,bool photo,Brush color,bool wave,bool dragging,Point anchor){
        held=dragging;start=anchor;
        if(!photo && dragging && !box.IsEmpty){
            box.Width=Math.Max(1,box.Width);box.Height=Math.Max(1,box.Height);
        }
        if(box.IsEmpty || box.Width<.5 || box.Height<.5){if(!cut.Rect.IsEmpty)Clear();return;}
        if(pixels.ImageSource!=source)pixels.ImageSource=source;
        if(pixels.Viewport!=full)pixels.Viewport=full;
        bool refresh=cut.Rect.IsEmpty || lens!=photo;
        if(refresh)AwaitingFirstOutline=photo && dragging;
        lens=photo;
        cut.Rect=box;
        if(photo){
            cut.RadiusX=cut.RadiusY=Math.Min(Radius,Math.Min(box.Width,box.Height)*.25);
            if(color!=null && tint!=color){
                tint=color;
                halo=new[]{Colored(color,18,.026),Colored(color,13,.055),Colored(color,9,.1),
                    Colored(color,6,.21),Colored(color,3.6,.53)};
            }
            if(color==null){halo=null;tint=null;}
            if(wave && !clock.IsRunning){clock.Restart();CompositionTarget.Rendering+=Ripple;}
            InvalidateVisual();
        }else{
            if(refresh){cut.RadiusX=cut.RadiusY=0;InvalidateVisual();}
        }
        if(!wave)Stop();
    }
    void Stop(){
        if(!clock.IsRunning)return;
        CompositionTarget.Rendering-=Ripple;clock.Reset();
    }
    void Ripple(object sender,EventArgs e){
        if(clock.ElapsedMilliseconds>=380)Stop();
        InvalidateVisual();
    }
    static void Corner(StreamGeometryContext ctx,Point p,double dx,double dy,double a,double r){
        ctx.BeginFigure(new Point(p.X+a*dx,p.Y),false,false);
        ctx.LineTo(new Point(p.X+r*dx,p.Y),true,false);
        ctx.QuadraticBezierTo(p,new Point(p.X,p.Y+r*dy),true,true);
        ctx.LineTo(new Point(p.X,p.Y+a*dy),true,false);
    }
    void Side(StreamGeometryContext ctx,Point start,Point end,Point corner,Point next,int index){
        Vector span=end-start;double time=clock.Elapsed.TotalMilliseconds;
        int n=(int)Math.Ceiling(span.Length/12);
        Vector normal=new Vector(-span.Y,span.X);normal.Normalize();
        double amplitude=1.45*Math.Pow(Math.Max(0,1-time/380),1.7);
        for(int i=1;i<=n;i++){
            double u=(double)i/n;
            ctx.LineTo(start+span*u+normal*(Math.Sin(Math.PI*u)*Math.Sin(12*u-time*.022+index)*amplitude),true,true);
        }
        ctx.QuadraticBezierTo(corner,next,true,true);
    }
    Geometry Wave(Rect b,double r){
        var path=new StreamGeometry();
        using(var c=path.Open()){
            Vector dx=new Vector(r,0),dy=new Vector(0,r);
            c.BeginFigure(b.TopLeft+dx,false,true);
            Side(c,b.TopLeft+dx,b.TopRight-dx,b.TopRight,b.TopRight+dy,0);
            Side(c,b.TopRight+dy,b.BottomRight-dy,b.BottomRight,b.BottomRight-dx,1);
            Side(c,b.BottomRight-dx,b.BottomLeft+dx,b.BottomLeft,b.BottomLeft-dy,2);
            Side(c,b.BottomLeft-dy,b.TopLeft+dy,b.TopLeft,b.TopLeft+dx,3);
        }
        return path;
    }
    protected override void OnRender(DrawingContext dc){
        Rect b=cut.Rect;
        if(b.IsEmpty)return;
        if(!lens)dc.DrawGeometry(null,backing,cut);
        dc.DrawGeometry(pixels,lens?null:white,cut);
        if(lens)DrawLens(dc,true);
        AwaitingFirstOutline=false;
    }
    // The cold window uses the same outline, baked with and without the corner accents.
    internal void DrawLens(DrawingContext dc,bool accents,int corner=CornerSize){
        Rect b=cut.Rect;
        double r=cut.RadiusX,a=Math.Min(Math.Min(CornerSize-2,corner-1),.46*Math.Min(b.Width,b.Height));
        Geometry shape=clock.IsRunning?Wave(b,r):cut;
        if(halo!=null && Math.Min(b.Width,b.Height)>=Small)foreach(var pen in halo)dc.DrawGeometry(null,pen,shape);
        dc.DrawGeometry(null,outline,shape);
        if(!accents || a<7)return;
        if(held){
            Point end=new Point(start.X<=b.Left+1?b.Right:b.Left,start.Y<=b.Top+1?b.Bottom:b.Top);
            var focus=new StreamGeometry();
            using(var c=focus.Open())Corner(c,end,end.X==b.Right?-1:1,end.Y==b.Bottom?-1:1,a,r);
            dc.DrawGeometry(null,corners,focus);
            return;
        }
        if(clock.IsRunning)a*=1-Math.Pow(1-Math.Min(1,clock.Elapsed.TotalMilliseconds/122),3);
        if(a<7)return;
        r=Math.Min(a,r);
        var path=new StreamGeometry();
        using(var c=path.Open()){
            Corner(c,b.TopLeft,1,1,a,r);Corner(c,b.TopRight,-1,1,a,r);
            Corner(c,b.BottomRight,-1,-1,a,r);Corner(c,b.BottomLeft,1,-1,a,r);
        }
        dc.DrawGeometry(null,corners,path);
    }
}
