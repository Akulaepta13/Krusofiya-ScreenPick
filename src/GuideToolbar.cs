using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

sealed partial class Motion {
    sealed class GuideToolbar {
        const double Scale=1.5,Top=18,Mid=28.5,Step=108;
        const int Width=DockFixedWidth+IdleSearchWidth;
        internal static Point Button(int index){
            return new Point(560+Scale*(DockInset+DockStep*(index+.5)-Width*.5),Top+Mid*Scale);
        }
        internal readonly Geometry[] Tools=new Geometry[9];
        readonly DrawingGroup[] plain=new DrawingGroup[9],selected=new DrawingGroup[6];
        readonly DrawingGroup[] text;
        readonly Brush glass,separator,wash;
        readonly Pen rim;
        readonly Geometry narrow,wide,shortField,longField;
        static Pen Stroke(Brush brush,double width){
            return new Pen(brush,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        }
        static Geometry Plate(double width){
            return ScreenPick.SmoothBorder.Shape(new Rect(.5,.5,width-1,56),DockRadius);
        }
        static Geometry QueryShape(double width){
            return ScreenPick.SmoothBorder.Shape(new Rect(0,Mid-20,width,40),DockRadius-8);
        }
        internal GuideToolbar(Motion app,string query="фьорды"){
            Func<string,Brush> paint=id=>((Brush)app.host.FindResource(id)).CloneCurrentValue();
            glass=paint("Glass");rim=new Pen(paint("Rim"),1);separator=paint("Separator");
            var ink=paint("InkColor");var soft=paint("Soft");var active=paint("ActiveInk");var tile=paint("ActiveMode");
            var shape=(Geometry)app.host.FindResource("ModeShape");
            wash=app.field.Background.CloneCurrentValue();wash.Opacity=1;
            narrow=Plate(Width);wide=Plate(Width+100);
            shortField=QueryShape(IdleSearchWidth);longField=QueryShape(IdleSearchWidth+100);
            string[] ids={"frame","video","lens","whole","type","translate","loupe","settings","exit"};
            for(int i=0;i<ids.Length;i++){
                var box=i==6?null:(Viewbox)(i==1 && app.cameraIcon!=null?app.cameraIcon:app.Btn(ids[i]).Content);
                var path=box==null?app.Get<System.Windows.Shapes.Path>("loupe"):(System.Windows.Shapes.Path)((Canvas)box.Child).Children[0];
                var icon=Tools[i]=path.Data.CloneCurrentValue();
                var bounds=icon.Bounds;
                double stroke=box==null?1.9:path.StrokeThickness;
                double scale=box==null?(path.Width-stroke)/Math.Max(bounds.Width,bounds.Height):box.Width/24;
                double dx=box==null?-(bounds.X+bounds.Width*.5):-12,dy=box==null?-(bounds.Y+bounds.Height*.5):-12;
                double x=i<6?DockInset+DockStep*(i+.5):i==6?20.5:DockDivider+DockStep*(i-6.5);
                for(int state=0;state<(i<6?2:1);state++){
                    var group=new DrawingGroup{Transform=new TranslateTransform(x,Mid)};
                    using(var d=group.Open()){
                        if(state==1){
                            d.PushTransform(new TranslateTransform(-20,-18.5));
                            d.DrawGeometry(tile,null,shape);d.Pop();
                        }
                        d.PushTransform(new MatrixTransform(scale,0,0,scale,scale*dx,scale*dy));
                        d.DrawGeometry(null,Stroke(state==1?active:box==null?soft:ink,box==null?stroke/scale:stroke),icon);
                        d.Pop();
                    }
                    group.Freeze();
                    if(state==1)selected[i]=group;else plain[i]=group;
                }
            }
            var hint=app.Get<TextBlock>("hint");
            text=new DrawingGroup[query.Length+1];
            for(int n=0;n<text.Length;n++){
                var face=new Typeface(app.host.FontFamily,FontStyles.Normal,n==0?hint.FontWeight:FontWeights.Normal,FontStretches.Normal);
                var line=new FormattedText(n==0?hint.Text:query.Substring(0,n),CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,face,app.host.FontSize,n==0?soft:ink,1);
                var group=text[n]=new DrawingGroup();
                using(var d=group.Open()){
                    d.DrawText(line,new Point(42,Mid-line.Height*.5));
                    if(n>0)d.DrawRectangle(ink,null,new Rect(43+line.WidthIncludingTrailingWhitespace,Mid-9,1,18));
                }
                group.Freeze();
            }
        }
        // typed is elapsed time from the first lesson keystroke, negative before typing.
        internal void Draw(DrawingContext dc,double t,int active,double hide,double typed=-1){
            if(hide>=1)return;
            int count=typed<0?0:Math.Min(text.Length-1,1+(int)(typed/Step));
            double extra=count<5?0:100*Blend(typed,4*Step,4*Step+198);
            double width=Width+extra,field=IdleSearchWidth+extra;
            double y=Top-Scale*(14*(1-Blend(t,0,345))+6*hide);
            dc.PushTransform(new MatrixTransform(Scale,0,0,Scale,560-width*Scale*.5,y));
            dc.PushOpacity((.48+.52*Blend(t,0,146))*(1-hide));
            if(t<300){
                double inset=width*.35*(1-Blend(t,0,300));
                dc.PushClip(new RectangleGeometry(new Rect(inset,0,width-inset*2,57),DockRadius,DockRadius));
            }
            dc.DrawGeometry(glass,rim,extra==0?narrow:extra==100?wide:Plate(width));
            double m=Blend(t,60,255),s=Blend(t,20,183),o=Blend(t,100,298);
            dc.PushOpacity(m);
            if(m<1)dc.PushTransform(new TranslateTransform(0,5*(1-m)));
            for(int i=0;i<6;i++)dc.DrawDrawing(i==active?selected[i]:plain[i]);
            dc.DrawRectangle(separator,null,new Rect(DockFieldX-7,Mid-10,1,20));
            if(m<1)dc.Pop();
            dc.Pop();
            dc.PushOpacity(s);
            dc.PushTransform(new TranslateTransform(DockFieldX,5*(1-s)));
            if(count>0){
                dc.PushOpacity(Blend(typed,0,165));
                dc.DrawGeometry(wash,null,extra==0?shortField:extra==100?longField:QueryShape(field));
                dc.Pop();
            }
            dc.DrawDrawing(plain[6]);
            dc.DrawDrawing(text[count]);
            dc.Pop();dc.Pop();
            dc.PushOpacity(o);
            dc.PushTransform(new TranslateTransform(DockFieldX+field,5*(1-o)));
            dc.DrawRectangle(separator,null,new Rect(6,Mid-10,1,20));
            dc.DrawDrawing(plain[7]);dc.DrawDrawing(plain[8]);
            dc.Pop();dc.Pop();
            if(t<300)dc.Pop();
            dc.Pop();dc.Pop();
        }
    }
}
