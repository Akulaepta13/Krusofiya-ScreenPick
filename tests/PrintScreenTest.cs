using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

static class PrintScreenTest {
    [STAThread] static void Main(){
        bool hosted=Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true";
        Motion.TestPrintScreen(hosted);
        Motion.TestText(hosted);
    }
}

sealed partial class Motion {
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    static void AssertPrint(bool condition,string label){
        if(!condition)throw new Exception(label);
    }
    internal static void TestPrintScreen(bool hosted){
        foreach(string chord in new[]{"Win+Shift+S","Win+Shift+T","Win+Shift+R","Ctrl+PrintScreen","extra","capture"})
            AssertPrint(!TryPrintDesktop(chord,true),"routed "+chord);
        byte previousAlpha=0;
        for(int ms=0;ms<=180;ms++){
            byte value=ScreenFlash.Alpha(ms);
            AssertPrint(value<=36 && (ms<=45?value>=previousAlpha:value<=previousAlpha),"pulse");
            previousAlpha=value;
        }
        AssertPrint(ScreenFlash.Alpha(45)==36 && ScreenFlash.Alpha(0)==0 && previousAlpha==0,"pulse endpoints");
        string tmp=Path.GetFullPath(Path.Combine("out","print-"+Guid.NewGuid().ToString("N")));
        ReadShotOptions(new[]{"clip=1","sort=1","folder="+tmp});
        AssertPrint(Shots.ClipboardOnly && Shots.Destination("Game.exe")==Path.Combine(tmp,"Game"),"shot preferences");
        ReadShotOptions(new[]{"folder="+tmp});
        AssertPrint(!Shots.ClipboardOnly && !Shots.SortByApp && Shots.Folder==tmp,"option reset");
        Console.WriteLine("PASS PrintScreen routing, pulse and shot preferences");
        if(!hosted)return;
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        var dispatcher=Dispatcher.CurrentDispatcher;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        Directory.CreateDirectory(tmp);
        for(int pass=0;pass<3;pass++){
            Shots.ClipboardOnly=pass!=0;
            var foreground=GetForegroundWindow();
            var before=GetClipboardSequenceNumber();
            var clock=Stopwatch.StartNew();
            AssertPrint(TryPrintDesktop("PrintScreen",pass!=2),"PrintScreen ignored");
            long returned=clock.ElapsedMilliseconds;
            if(pass!=1)AssertPrint(ScreenFlash.Stop()==(pass==0),"pulse switch");
            var frame=new DispatcherFrame();
            var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
            poll.Tick+=delegate{
                if((!Shots.Busy && clock.ElapsedMilliseconds>=250) || clock.ElapsedMilliseconds>5000)frame.Continue=false;
            };
            poll.Start();
            Dispatcher.PushFrame(frame);
            poll.Stop();
            var bounds=Forms.SystemInformation.VirtualScreen;
            var image=Clipboard.GetImage();
            AssertPrint(!Shots.Busy && GetClipboardSequenceNumber()!=before && image!=null &&
                image.PixelWidth==bounds.Width && image.PixelHeight==bounds.Height,"full clipboard image");
            AssertPrint(!ScreenFlash.Stop() && GetForegroundWindow()==foreground && !Shots.Hide(),"focus or visible UI");
            var files=Directory.GetFiles(tmp,"*.png");
            AssertPrint(files.Length==(pass==0?1:0),"disk preference");
            foreach(string path in files)File.Delete(path);
            Console.WriteLine("PASS desktop shot {0}x{1}, return {2} ms, full image, PNG mode, focus and pulse",bounds.Width,bounds.Height,returned);
        }
        Directory.Delete(tmp);
    }
}
