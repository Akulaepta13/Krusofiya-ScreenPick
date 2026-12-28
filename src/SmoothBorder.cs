using System;
using System.Windows;
using System.Windows.Media;

namespace ScreenPick {
    public sealed class SmoothBorder : System.Windows.Controls.Border {
        protected override void OnRender(DrawingContext dc){
            double stroke=BorderThickness.Left;
            if(RenderSize.Width<=stroke || RenderSize.Height<=stroke)return;
            if(CornerRadius.TopLeft<=0 || BorderThickness!=new Thickness(stroke) ||
               CornerRadius!=new CornerRadius(CornerRadius.TopLeft) ||
               Background==Brushes.Transparent && BorderBrush==Brushes.Transparent){
                base.OnRender(dc);return;
            }
            var area=new Rect(RenderSize);
            var pen=stroke>0 && BorderBrush!=null && BorderBrush!=Brushes.Transparent?new Pen(BorderBrush,stroke):null;
            // CornerRadius describes the outer edge, including half of a visible stroke.
            double inset=pen==null?0:stroke*.5;
            area.Inflate(-inset,-inset);
            dc.DrawGeometry(Background,pen,Shape(area,CornerRadius.TopLeft-inset));
        }

        public static StreamGeometry Shape(Rect bounds,double radius){
            var path=new StreamGeometry();
            if(!bounds.IsEmpty){
                double r=Math.Min(Math.Max(0,radius)*1.45,Math.Min(bounds.Width,bounds.Height)*.5);
                var x=new Vector(r,0);
                var y=new Vector(0,r);
                using(var dc=path.Open()){
                    dc.BeginFigure(bounds.TopLeft+x,true,true);
                    Corner(dc,bounds.TopRight,x,y);
                    Corner(dc,bounds.BottomRight,y,-x);
                    Corner(dc,bounds.BottomLeft,-x,-y);
                    Corner(dc,bounds.TopLeft,-y,x);
                }
            }
            path.Freeze();
            return path;
        }

        // The two cubics meet with matching derivatives and reach zero curvature at each straight edge.
        static void Corner(StreamGeometryContext dc,Point corner,Vector incoming,Vector outgoing){
            dc.LineTo(corner-incoming,true,false);
            dc.BezierTo(corner-incoming*.8,corner-incoming*.4,corner+(outgoing-incoming)*.2,true,false);
            dc.BezierTo(corner+outgoing*.4,corner+outgoing*.8,corner+outgoing,true,false);
        }
    }
}
