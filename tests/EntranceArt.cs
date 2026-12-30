using System;
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Bake the actual controls separately so the first layer can stagger their motion without loading WPF.
sealed partial class Motion {
    static void Bake(BinaryWriter output,FrameworkElement target,int padding){
        double w=target.ActualWidth+padding*2,h=target.ActualHeight+padding*2;
        const double scale=1.25;
        int width=(int)Math.Round(w*scale),height=(int)Math.Round(h*scale);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            var offset=VisualTreeHelper.GetOffset(target);
            var brush=new VisualBrush(target){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(offset.X-padding,offset.Y-padding,w,h)};
            dc.DrawRectangle(brush,null,new Rect(0,0,width,height));
        }
        var pixels=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        pixels.Render(visual);
        var data=new byte[width*height*4];
        pixels.CopyPixels(data,width*4,0);
        if(Array.TrueForAll(data,b=>b==0))throw new Exception("Blank toolbar art: "+target.Name);
        output.Write(width);output.Write(height);output.Write(data);
    }
    [STAThread] static void Main(string[] args){
        foreach(var field in typeof(ScreenPick.Tabler).GetFields()){
            var icon=field.GetValue(null) as Geometry;
            if(icon!=null && (!icon.IsFrozen || icon.Bounds.IsEmpty || !new Rect(0,0,24,24).Contains(icon.Bounds)))
                throw new InvalidDataException("Invalid icon "+field.Name);
        }
        foreach(string language in new[]{"ru","en"})WriteToolbar(args[0],language);
    }
    static void WriteLens(string folder,Brush color,int quarters){
        using(var file=File.Create(Path.Combine(folder,(color==null?"LensPlain":"Lens")+quarters+".bin")))
        using(var output=new BinaryWriter(new DeflateStream(file,CompressionMode.Compress)))
            foreach(int corner in Selection.RimCorners)WriteLensSize(output,color,quarters/4d,corner);
    }
    static void WriteLensSize(BinaryWriter output,Brush color,double scale,int corner){
        const int pad=Selection.GlowPadding;
        var box=corner==Selection.CornerSize?new Rect(pad,pad,264,80):new Rect(pad,pad,corner*6,corner*2+4);
        var frame=new Selection();
        frame.Show(null,box,box,true,color,false,false,box.TopLeft);
        int width=(int)((box.Width+2*pad)*scale),height=(int)((box.Height+2*pad)*scale);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.PushTransform(new ScaleTransform(scale,scale));
            frame.DrawLens(dc,false,corner);
            dc.PushTransform(new TranslateTransform(0,height/scale));
            frame.DrawLens(dc,true,corner);
            dc.Pop();
            dc.Pop();
        }
        var bitmap=new RenderTargetBitmap(width,height*2,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bytes=new byte[width*height*8];
        bitmap.CopyPixels(bytes,width*4,0);
        output.Write(width);output.Write(height*2);output.Write(bytes);
    }
    static void WriteToolbar(string folder,string language){
        System.Threading.Thread.CurrentThread.CurrentUICulture=new System.Globalization.CultureInfo(language);
        foreach(bool light in new[]{false,true})
        using(var file=File.Create(Path.Combine(folder,(light?"Light.":"Dark.")+language+".bin")))
        using(var output=new BinaryWriter(new DeflateStream(file,CompressionMode.Compress))){
            var window=ScreenPick.WindowMarkup.Load(File.OpenRead(@"src\Motion.xaml"));
            if(!light && language=="ru"){
                for(int i=4;i<=8;i++){
                    WriteLens(folder,(Brush)window.FindResource("Spectrum"),i);
                    WriteLens(folder,null,i);
                }
            }
            if(((TextBlock)window.FindName("hint")).Text!=(language=="ru"?"Найти…":"Search…"))
                throw new InvalidDataException("Unexpected search prompt in toolbar art");
            ShapeDock(window);
            var root=(Grid)window.Content;
            var dock=(Grid)window.FindName("dock");
            var tools=(FrameworkElement)window.FindName("tools");
            var field=(Border)window.FindName("field");
            var area=new Size(1536,864);
            dock.Opacity=1;
            field.Background=Brushes.Transparent;
            Palette(window,light,false);
            tools.Opacity=0;
            root.Measure(area);root.Arrange(new Rect(area));root.UpdateLayout();
            if(Math.Abs(dock.ActualWidth-522)>.01 || Math.Abs(dock.ActualHeight-DockHeight)>.01 ||
               tools.TranslatePoint(new Point(),dock).Y!=DockPaddingY ||
               field.ActualWidth!=128 || field.TranslatePoint(new Point(),dock).X!=285 ||
               ((FrameworkElement)window.FindName("options")).ActualWidth!=101)
                throw new Exception("Update early toolbar geometry for "+dock.RenderSize);
            Bake(output,dock,32);
            tools.Opacity=1;
            Bake(output,field,0);
            Bake(output,(FrameworkElement)window.FindName("options"),0);
            foreach(string mode in new[]{"frame","video","type"}){
                var button=(Button)window.FindName(mode);
                button.Tag="active";
                root.UpdateLayout();
                Bake(output,(FrameworkElement)window.FindName("modes"),0);
                button.Tag=null;
            }
        }
    }
}
