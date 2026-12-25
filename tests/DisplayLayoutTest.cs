using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;

#if !UPDATE_WINDOW_TEST
#error Isolated profile required
#endif

static class DisplayLayoutTest {
    [STAThread] static int Main(){
        try{Motion.CheckDisplayLayout();return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}

sealed partial class Motion {
    static void CheckDisplay(bool ok,string label){
        if(!ok)throw new Exception(label);
    }
    internal static void CheckDisplayLayout(){
        var desk=new Drawing.Rectangle(-1920,-120,4480,1560);
        var left=RelativeToDesktop(new Drawing.Rectangle(-1920,-120,1920,1080),desk);
        var right=RelativeToDesktop(new Drawing.Rectangle(0,0,2560,1440),desk);
        foreach(double dpi in new[]{1,1.25,1.5,2}){
            var a=ScreenRect(left,1/dpi,1/dpi);
            var b=ScreenRect(right,1/dpi,1/dpi);
            CheckDisplay(Math.Abs(a.Right-b.Left)<.01 && Math.Abs(b.Top*dpi-120)<.01,"offset screens");
        }
        var top=new Rect(0,0,1920,1080);
        var bottom=new Rect(0,1080,1920,1080);
        CheckDisplay(SelectionTip(new Rect(80,1083,85,20),bottom,true).Y>1103,"word near top seam");
        CheckDisplay(SelectionTip(new Rect(80,990,85,83),top,false).Y<990,"box near bottom seam");
        var words=new[]{
            new OcrWord{Text="left",Line=0,Bounds=new Rect(1790,150,44,18)},
            new OcrWord{Text="other",Line=1,Bounds=new Rect(1350,720,44,18)},
            new OcrWord{Text="right",Line=2,Bounds=new Rect(1922,150,44,18)}
        };
        var start=new Point(1798,155);
        foreach(bool whole in new[]{false,true}){
            var selected=OcrSelection.Select(words,start,new Point(1917,155),whole,top);
            CheckDisplay(selected.Count==1 && selected[0].Line==0,"OCR snapped to another screen");
        }
        CheckDisplay(OcrSelection.Select(words,start,new Point(1935,155),true,top).Last().Line==2,"explicit seam crossing");
        CheckDisplay(OcrSelection.Hit(new[]{new OcrWord{Bounds=new Rect(30,1080,40,20)}},new Point(40,1079),top)<0,"vertical tolerance crossed seam");
        CheckRecordingScreen(desk,desk);
        CheckDisplay(RegionVideo.Area(desk,new Rect(1900,155,60,35))==new Drawing.Rectangle(-20,35,60,35),"video seam");
        var deskDisplays=new[]{new Drawing.Rectangle(0,0,1920,1080),new Drawing.Rectangle(1920,120,2560,1440)};
        CheckDisplay(RegionVideo.Area(desk,new Rect(0,0,1919,1079),deskDisplays)==new Drawing.Rectangle(-1920,-120,1920,1080),"left monitor last pixel");
        CheckDisplay(RegionVideo.Area(desk,new Rect(1920,120,2559,1439),deskDisplays)==new Drawing.Rectangle(0,0,2560,1440),"right monitor last pixel");
        CheckDisplay(RegionVideo.Area(desk,new Rect(1900,155,60,35),deskDisplays)==new Drawing.Rectangle(-20,35,60,35),"video seam with displays");
        foreach(double dpi in new[]{1,1.25,1.5}){
            double w=1920/dpi,h=1080/dpi;
            double sx=w/1920,sy=h/1080;
            var sel=new Rect(0,0,(1919/dpi)/sx,(1079/dpi)/sy);
            CheckDisplay(RegionVideo.Area(new Drawing.Rectangle(0,0,1920,1080),sel)==new Drawing.Rectangle(0,0,1920,1080),"DPI "+dpi);
        }
        try{
            CheckRecordingScreen(desk,new Drawing.Rectangle(Drawing.Point.Empty,desk.Size));
            throw new Exception("accepted stale recording coordinates");
        }catch(IOException){}
        Console.WriteLine("PASS display offsets, seam selection, actions, recording origin");
        foreach(var format in new[]{PixelFormats.Bgr32,PixelFormats.Bgra32}){
            var bytes=new byte[640*120*4];
            new Random(42).NextBytes(bytes);
            var frame=BitmapSource.Create(640,120,96,96,format,null,bytes,640*4);
            frame.Freeze();
            var area=new Drawing.Rectangle(315,3,325,117);
            var image=Task.Run(()=>OcrFrame(frame,area)).GetAwaiter().GetResult();
            var original=Crop(frame,ScreenRect(area));
            CheckDisplay(image.IsFrozen && image.Format==format && Pixels(image).SequenceEqual(Pixels(original)),"color or alpha");
            CheckDisplay(Pixels(new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0)).SequenceEqual(
                Pixels(new FormatConvertedBitmap(original,PixelFormats.Gray8,null,0))),"OCR grayscale");
            Console.WriteLine("PASS "+format+" pixels and Gray8 OCR input");
        }
    }
    static byte[] Pixels(BitmapSource image){
        int stride=image.PixelWidth*image.Format.BitsPerPixel/8;
        var pixels=new byte[stride*image.PixelHeight];
        image.CopyPixels(pixels,stride,0);
        return pixels;
    }
}
