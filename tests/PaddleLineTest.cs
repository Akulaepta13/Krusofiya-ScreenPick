using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Compare the model input with direct bilinear interpolation, including the padded columns.
internal static partial class PaddleOcr {
    internal static void CheckPixels(int w,int h,int step){
        var pixels=new byte[w*h*step];
        new Random(w+h).NextBytes(pixels);
        var image=BitmapSource.Create(w,h,96,96,step==4?PixelFormats.Bgr32:PixelFormats.Bgr24,null,pixels,w*step);
        var area=new Rect(0,0,w,h);
        int scaled=(int)Math.Ceiling(w*48.0/h);
        int width=Math.Max(96,((scaled+7)/8)*8);
        var workspace=Enumerable.Repeat(float.NaN,width*150).ToArray();
        Raster raster;
        var data=Prepare(image,area,true,out raster,96,workspace);
        if(raster.ResizedWidth!=scaled || raster.TensorWidth!=width)throw new Exception("wrong raster size");
        for(int row=0;row<48;row++)for(int col=0;col<width;col++){
            double x=Math.Max(0,Math.Min(w-1,(col+.5)*w/scaled-.5));
            double y=Math.Max(0,Math.Min(h-1,(row+.5)*h/48-.5));
            float wx=(float)(x-(int)x),wy=(float)(y-(int)y);
            for(int c=0;c<3;c++){
                int left=(int)x*step+c,right=Math.Min(w-1,(int)x+1)*step+c;
                int top=(int)y*w*step,bottom=Math.Min(h-1,(int)y+1)*w*step;
                float a=pixels[top+left]*(1-wx)+pixels[top+right]*wx;
                float b=pixels[bottom+left]*(1-wx)+pixels[bottom+right]*wx;
                float expected=col>=scaled?0:(a*(1-wy)+b*wy)/127.5f-1;
                if(data[(c*48+row)*width+col]!=expected)throw new Exception("changed pixel or dirty padding");
            }
        }
    }
}

static class PaddleLineTest {
    static void Check(bool condition,string failure){
        if(!condition)throw new InvalidOperationException(failure);
    }

    static void Read(string text,string font,double size,bool dark,bool edge=false,int dpi=96,int repeats=1,bool neighbor=false){
        var foreground=dark?Brushes.White:Brushes.Black;
        var background=dark?Brushes.Black:Brushes.White;
        var format=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(font),size,foreground,1);
        var origin=new Point(edge?0:37,21);
        var ink=format.BuildGeometry(origin).Bounds;
        int width=(int)Math.Ceiling(ink.Right)+(edge?0:20),height=69;
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(background,null,new Rect(0,0,width,height));
            dc.DrawText(format,origin);
            if(neighbor){
                var second=new FormattedText("ТF ЛШ Win 112",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface(font),size,foreground,1);
                var secondInk=second.BuildGeometry(new Point()).Bounds;
                dc.DrawText(second,new Point(origin.X,ink.Bottom+1-secondInk.Top));
            }
        }
        var pixels=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        pixels.Render(visual);pixels.Freeze();
        BitmapSource frame=pixels;
        if(dpi!=96){
            var buffer=new byte[width*height*4];
            frame.CopyPixels(buffer,width*4,0);
            frame=BitmapSource.Create(width,height,dpi,dpi,frame.Format,null,buffer,width*4);
            frame.Freeze();
        }
        var expected=new List<Tuple<string,double>>();
        var elements=StringInfo.ParseCombiningCharacters(text);
        for(int i=0;i<elements.Length;i++){
            int first=elements[i];
            if(char.IsWhiteSpace(text[first])){
                while(i+1<elements.Length && char.IsWhiteSpace(text[elements[i+1]]))i++;
            }
            int end=i+1<elements.Length?elements[i+1]:text.Length;
            var part=format.BuildHighlightGeometry(origin,first,end-first).Bounds;
            expected.Add(Tuple.Create(char.IsWhiteSpace(text[first])?" ":text.Substring(first,end-first),
                part.Left+part.Width*.5));
        }

        double[] times=new double[repeats];
        double error=0,worst=0;
        for(int i=0;i<repeats;i++){
            var watch=Stopwatch.StartNew();
            var line=Task.Run(()=>PaddleOcr.ReadLine(frame,ink,CancellationToken.None)).GetAwaiter().GetResult();
            times[i]=watch.Elapsed.TotalMilliseconds;
            string wanted=string.Concat(expected.Select(e=>e.Item1));
            Check(line!=null && line.Text==wanted,"Expected "+wanted+", got "+(line==null?"<none>":line.Text));
            Check(line.ContentBounds==ink && line.Bounds.Contains(ink) && line.Bounds.Right<=width && line.Bounds.Bottom<=height,
                "Crop must be clipped in original pixels");
            if(edge)Check(line.Bounds.Left==0 && line.Bounds.Right==width,"Padding reached both screen edges");
            Check(line.Glyphs.Length==expected.Count && line.Confidence>0 && line.Confidence<=1,"One CTC output per grapheme");
            error=worst=0;
            for(int j=0;j<line.Glyphs.Length;j++){
                var glyph=line.Glyphs[j];
                Check(glyph.Text==expected[j].Item1 && glyph.FirstStep>=0 && glyph.EndStep>glyph.FirstStep &&
                    glyph.Confidence>0 && glyph.Confidence<=1,"CTC interval and probability");
                Check(glyph.Left>=line.Bounds.Left && glyph.Left<=glyph.Center && glyph.Center<=glyph.Right &&
                    glyph.Right<=line.Bounds.Right,"Glyph coordinates must stay in source pixels");
                if(j>0)Check(glyph.FirstStep>=line.Glyphs[j-1].EndStep && glyph.Center>=line.Glyphs[j-1].Center,
                    "Glyph positions and CTC steps must be ordered");
                double difference=Math.Abs(glyph.Center-expected[j].Item2);
                error+=difference;worst=Math.Max(worst,difference);
            }
            Check(worst<=line.Bounds.Height*.3+1,"CTC glyph centers drifted outside the expected row spacing");
        }
        Console.WriteLine("{0} {1}px @ {2} DPI {3}: first {4:F1}ms, warm {5:F1}..{6:F1}ms, center MAE {7:F2}px, max {8:F2}px",
            font,size,dpi,dark?"dark":"light",times[0],times.Skip(1).DefaultIfEmpty(times[0]).Min(),
            times.Skip(1).DefaultIfEmpty(times[0]).Max(),error/expected.Count,worst);
    }

    [STAThread] static int Main(){
        try{
            foreach(int step in new[]{3,4})foreach(int h in new[]{4,13,24,33,48,65,151})
                foreach(int w in new[]{5,119,807})if(w*48<=3200*h)PaddleOcr.CheckPixels(w,h,step);
            Read("Маршрут 72; Cache","Segoe UI",18,false,repeats:11);
            Read("Отклик 31 мс","Segoe UI",16,true,dpi:144);
            Read("grid A7 / 200%","Consolas",21,false);
            Read("Wide WWW and mill","Arial",21,true);
            Read("Смена   шага","Tahoma",18,false);
            Read("Next 29","Tahoma",14,true);
            Read("Rate 81 kHz","Arial",24,true,edge:true);
            Read("Prepare Cache Review Save Settings Rotate","Segoe UI",18,false);
            Read("Отчёт по заказу 61","Segoe UI",19,false,neighbor:true);
            var blank=BitmapSource.Create(320,48,96,96,PixelFormats.Bgr32,null,new byte[320*48*4],320*4);
            blank.Freeze();
            var area=new Rect(0,0,320,48);
            Check(PaddleOcr.ReadLine(blank,area,CancellationToken.None)==null,"Uniform raster must produce no text");
            Check(PaddleOcr.ReadLine(blank,Rect.Empty,CancellationToken.None)==null,"Empty region must produce no text");
            try{
                PaddleOcr.ReadLine(blank,area,new CancellationToken(true));
                throw new InvalidOperationException("Canceled OCR unexpectedly ran");
            }catch(OperationCanceledException){}
            Console.WriteLine("PASS 9 exact Unicode rows, CTC geometry, bounds, spaces, DPI and cancellation");
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
