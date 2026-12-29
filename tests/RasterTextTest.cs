using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class RasterTextTest {
    [STAThread] static int Main(){
        try{
            CheckLabel(false,12,new Point(8,91),new Rect(0,40,280,115),"Cache open");
            CheckLabel(true,17,new Point(152,86),new Rect(65,39,520,136),"Поиск File 204");
            CheckLabel(true,26,new Point(174,119),new Rect(77,72,512,130),"Terminal log");
            CheckSmallMono(false,12);
            CheckSmallMono(true,15);
            CheckNeighbors();
            var icons=Render(dc=>{
                dc.DrawRectangle(Brushes.DarkSlateGray,null,new Rect(0,0,700,280));
                var pen=new Pen(Brushes.White,2);
                for(int i=0;i<16;i++)dc.DrawEllipse(null,pen,new Point(40+i*31,130),8,8);
            });
            var area=new Rect(10,50,520,150);
            var point=new Point(195,130);
            Require(RasterText.Locate(icons,area,point,CancellationToken.None).Count==0,"repeated icons");
            Require(RasterText.Locate(icons,area,new Point(670,130),CancellationToken.None).Count==0,"pointer outside crop");
            try{
                RasterText.Locate(icons,area,point,new CancellationToken(true));
                throw new Exception("locator ignored cancellation");
            }catch(OperationCanceledException){}
            Console.WriteLine("PASS light/dark raster word, absolute coordinates, monitor edge, small monospace rows, neighboring words in both directions, distinct groups, repeated icons and cancellation");
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }

    static void CheckSmallMono(bool dark,int size){
        var brush=dark?Brushes.White:Brushes.Black;
        var origin=new Point(32,85);
        var label=new FormattedText("Sync files after save",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Consolas"),size,brush,1);
        var ink=label.BuildGeometry(origin).Bounds;
        var frame=Render(dc=>{
            dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,700,280));
            dc.DrawText(label,origin);
            dc.DrawText(Text("Other column",size,brush),new Point(ink.Right+20,origin.Y));
        });
        foreach(double x in new[]{ink.Left+size,ink.Right-size}){
            var point=new Point(x,ink.Top+ink.Height*.5);
            var hits=RasterText.Locate(frame,new Rect(0,0,620,170),point,CancellationToken.None);
            Require(hits.Count==1 && hits[0].Left<=ink.Left+2 && Math.Abs(hits[0].Right-ink.Right)<=2,
                "small monospace row split or joined to next column at "+size+"px: "+string.Join(" | ",hits));
        }
    }

    static void CheckNeighbors(){
        var labels=new[]{"Recover","text","line"}.Select(s=>Text(s,26,Brushes.White)).ToArray();
        var places=new Point[labels.Length];
        var ink=new Rect[labels.Length];
        double left=132;
        for(int i=0;i<labels.Length;i++){
            var unplaced=labels[i].BuildGeometry(new Point(0,108)).Bounds;
            places[i]=new Point(left-unplaced.Left,108);
            ink[i]=labels[i].BuildGeometry(places[i]).Bounds;
            left=ink[i].Right+14;
        }
        var frame=Render(dc=>{
            dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,700,280));
            for(int i=0;i<labels.Length;i++)dc.DrawText(labels[i],places[i]);
            dc.DrawText(Text("another row",26,Brushes.White),new Point(132,139));
            dc.DrawText(Text("other column",26,Brushes.White),new Point(530,108));
        });
        foreach(int index in new[]{0,2}){
            var target=ink[index];
            var anchor=new Point(target.X+target.Width*.5,target.Y+target.Height*.5);
            var hits=RasterText.Locate(frame,new Rect(35,54,600,154),anchor,CancellationToken.None);
            Require(hits.Count==3 && hits[0].Contains(anchor) && hits.All(b=>b.Top<135 && b.Right<500) &&
                ink.All(expected=>hits.Any(got=>Rect.Intersect(expected,got).Width>=expected.Width*.65)),
                "nearby groups from either end: "+string.Join(" | ",hits));
        }
    }

    static void CheckLabel(bool dark,int size,Point origin,Rect area,string label){
        Brush color=dark?Brushes.GhostWhite:Brushes.Black;
        var text=Text(label,size,color);
        var truth=text.BuildGeometry(origin).Bounds;
        var word=text.BuildHighlightGeometry(origin,0,label.IndexOf(' ')).Bounds;
        var point=new Point(word.Left+word.Width/2,truth.Top+truth.Height*.55);
        var frame=Render(dc=>{
            dc.DrawRectangle(dark?Brushes.MidnightBlue:Brushes.Ivory,null,new Rect(0,0,700,280));
            dc.DrawText(Text("Other column",size,color),new Point(448,origin.Y));
            dc.DrawText(Text("Unrelated row",size,color),new Point(origin.X,origin.Y+size+22));
            dc.DrawText(text,origin);
        });
        var hits=RasterText.Locate(frame,area,point,CancellationToken.None);
        Require(hits.Count>0 && hits.Count<=3 && hits.All(area.Contains),"nearby ranked absolute candidates for "+label);
        var found=hits[0];
        var overlap=Rect.Intersect(truth,found);
        Require(!overlap.IsEmpty && found.Contains(point) && overlap.Width>=word.Width*.65 &&
            overlap.Height>=truth.Height*.60 && found.Right<440,"anchor and column separation for "+label+
                " point="+point+" expected="+truth+" word="+word+" found="+found);
    }

    static FormattedText Text(string value,int size,Brush color){
        return new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),size,color,1);
    }

    static BitmapSource Render(Action<DrawingContext> draw){
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen())draw(dc);
        var bitmap=new RenderTargetBitmap(700,280,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }

    static void Require(bool ok,string name){if(!ok)throw new Exception(name);}
}
