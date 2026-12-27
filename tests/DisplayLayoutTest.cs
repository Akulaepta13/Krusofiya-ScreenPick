using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;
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
    sealed partial class Immediate {
        [DllImport("kernel32.dll")] static extern IntPtr MapViewOfFile(SafeFileHandle section,
            int access,int offsetHigh,int offsetLow,UIntPtr bytes);
        [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(IntPtr view);

        internal static void CheckSectionHandoff(){
            const int width=677,height=135;
            var expected=new byte[width*height*4];
            new Random(638).NextBytes(expected);
            for(int n=0;n<3;n++){
                BitmapSource image;
                using(var native=new Immediate(new[]{"anim=0"}))
                using(var target=Process.GetCurrentProcess())
                using(var bytes=new MemoryStream())
                using(var write=new BinaryWriter(bytes))
                using(var read=new BinaryReader(bytes)){
                    native.bounds=new Drawing.Rectangle(0,0,width,height);
                    native.AllocateRaw(width,height);
                    Marshal.Copy(expected,0,native.raw.Data,expected.Length);
                    CheckDisplay(native.WriteFramePixels(write,target),"section must be sent without streaming pixels");
                    write.Flush();bytes.Position=0;
                    CheckDisplay(read.ReadInt32()==-width && read.ReadInt32()==height,"expected compact frame packet");
                    using(var handle=new SafeFileHandle(new IntPtr(read.ReadInt64()),true)){
                        var writable=MapViewOfFile(handle,2,0,0,UIntPtr.Zero);
                        if(writable!=IntPtr.Zero)UnmapViewOfFile(writable);
                        CheckDisplay(writable==IntPtr.Zero && bytes.Position==bytes.Length,"frame access or packet length");
                        image=SectionFrame(handle.DangerousGetHandle(),width,height);
                    }
                }
                CheckDisplay(image.IsFrozen && image.Format==PixelFormats.Bgr32 &&
                    Task.Run(()=>Pixels(image)).GetAwaiter().GetResult().SequenceEqual(expected),"section outlived by frozen pixels");
            }
            using(var fallback=new MemoryStream())
            using(var write=new BinaryWriter(fallback))
            using(var read=new BinaryReader(fallback)){
                write.Write(0L);write.Write(expected);write.Flush();fallback.Position=0;
                int requests=0;
                var image=ReadSectionFrame(read,width,height,()=>requests++);
                CheckDisplay(requests==1 && Pixels(image).SequenceEqual(expected),"section failure must request the original stream once");
            }
            Console.WriteLine("PASS read-only frame packet, exact Bgr32 after both handles close and three openings");
        }

        internal static void CheckOpening(){
            if(System.Windows.Forms.SystemInformation.HighContrast)return;
            using(var native=new Immediate(new[]{"anim=1","color=1"}))
            using(var canvas=new Dib(1920,1080)){
                var bounds=new Drawing.Rectangle(0,0,1920,1080);
                var box=new Box{r=1920,b=1080};
                foreach(double dpi in new[]{1,1.25,1.5}){
                    native.dpi=dpi;
                    foreach(int ms in new[]{680,740,850}){
                        FillRect(canvas.DC,ref box,GetStockObject(4));
                        native.DrawLight(canvas.DC,ms,bounds);GdiFlush();
                        // The same three moving peaks are checked in the WPF renderer by EdgeTest.
                        int x=960-native.D((ms==680?42:ms==740?110:221)*Math.Min(1.4,960/dpi/524));
                        int brightest=0;
                        for(int y=native.D(ms==850?11:16);y<=native.D(23);y++){
                            int offset=(y*1920+x)*4;
                            brightest=Math.Max(brightest,System.Runtime.InteropServices.Marshal.ReadByte(canvas.Data,offset+1));
                        }
                        CheckDisplay(brightest>115,"missing native crest at "+ms+" ms, scale "+dpi);
                    }
                }
                CheckDisplay(!native.interaction.Task.IsCompleted,"expected passive opening");
                native.Repeat();
                CheckDisplay(native.RepeatShot && native.interaction.Task.IsCompleted,"repeat must interrupt the handoff wait");
            }
            Console.WriteLine("PASS cold opening, moving crests at 100/125/150% and immediate repeat");
        }
    }
    sealed class FragmentedFrame:MemoryStream {
        internal FragmentedFrame(byte[] bytes):base(bytes){}
        public override int Read(byte[] buffer,int offset,int count){return base.Read(buffer,offset,Math.Min(997,count));}
    }
    static void CheckFrameTransfer(){
        const int width=677,height=135;
        var bytes=new byte[width*height*4+1];
        new Random(82).NextBytes(bytes);
        using(var pipe=new BinaryReader(new FragmentedFrame(bytes))){
            var image=ReadFramePixels(pipe,width,height);
            var copied=Task.Run(()=>Pixels(image)).GetAwaiter().GetResult();
            CheckDisplay(image.IsFrozen && image.Format==PixelFormats.Bgr32 &&
                copied.SequenceEqual(bytes.Take(bytes.Length-1)) && pipe.ReadByte()==bytes.Last(),"pixel transfer boundary");
        }
        using(var pipe=new BinaryReader(new MemoryStream(bytes,0,bytes.Length-2))){
            try{ReadFramePixels(pipe,width,height);throw new Exception("incomplete frame accepted");}
            catch(EndOfStreamException){}
        }
        Console.WriteLine("PASS frozen Bgr32 from fragmented pipe, exact pixels, trailing data and truncated frame");
    }
    internal static void CheckDisplayLayout(){
        CheckFrameTransfer();
        Immediate.CheckSectionHandoff();
        Immediate.CheckOpening();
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
        var across=new Point(1935,155);
        var beside=new Rect(1920,120,2560,1440);
        var wanted=new[]{"left","right"};
        CheckDisplay(OcrSelection.Select(words,start,across,true,top,beside).Select(w=>w.Text).SequenceEqual(wanted),
            "explicit seam crossing");
        CheckDisplay(OcrSelection.Select(words,across,start,true,beside,top).Select(w=>w.Text).SequenceEqual(wanted),
            "reverse seam crossing");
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
