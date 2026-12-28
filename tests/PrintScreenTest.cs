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
        var apps=ReadShotOptions(new[]{"offline=1"});
        AssertPrint(!ReviewPrint(false,apps,"Sample",null) && ReviewPrint(true,apps,"Sample",null),
            "only temporary local mode blocks direct PrintScreen");
        foreach(string chord in new[]{"Win+Shift+S","Win+Shift+T","Win+Shift+R","Ctrl+PrintScreen","extra","capture"})
            AssertPrint(!TryPrintDesktop(chord,true,false,apps),"routed "+chord);
        apps=ReadShotOptions(new[]{"localApp=Sample","localApp=sample","localApp="});
        AssertPrint(apps.Count==1 && ReviewPrint(false,apps,"SAMPLE",null) &&
            ReviewPrint(false,apps,"ScreenPick","sample") && ReviewPrint(false,apps,"",null) &&
            !ReviewPrint(false,apps,"Other",null),"protected apps, overlay and unknown foreground");
        bool quiet,editor;
        apps=ReadShotOptions(new[]{"localApp=Sample","quiet=1","editorFirst=1"},out quiet,out editor);
        AssertPrint(quiet && editor &&
            ReviewShot(false,editor,false,apps,"Other") && ReviewShot(true,false,false,apps,"Other") &&
            ReviewShot(false,false,true,apps,"Other") && ReviewShot(false,false,false,apps,"sample") &&
            ReviewShot(false,false,false,apps,"") && !ReviewShot(false,false,false,apps,"Other"),
            "cold capture must respect Shift, editor, private session and source identity");
        ReadShotOptions(new[]{"quiet=0","editorFirst=0"},out quiet,out editor);
        AssertPrint(!quiet && !editor,"capture preference reset");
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
        apps=ReadShotOptions(new[]{"folder="+tmp});
        AssertPrint(!Shots.ClipboardOnly && !Shots.SortByApp && Shots.Folder==tmp && apps.Count==0,"option reset");
        var ignored=ReadShotOptions(new[]{"folder="+tmp+"new","clip=1","sort=1","quiet=1","localApp=Sample"},
            out quiet,out editor,false);
        AssertPrint(quiet && ignored.Contains("Sample") && Shots.Folder==tmp && !Shots.ClipboardOnly && !Shots.SortByApp,
            "opening the panel after preview keeps current output settings");
        int corner=Shots.Corner,preview=Shots.PreviewMs;
        bool copy=Shots.SaveCopy;
        try{
            AssertPrint(!ReadShotPresentation(new[]{"corner=3","previewMs=0","copy=1","anim=0"},true) &&
                Shots.Corner==3 && Shots.PreviewMs==0 && Shots.SaveCopy,"light session honors preview and copy settings");
            AssertPrint(ReadShotPresentation(new[]{"previewMs=14000","corner=5"},true) &&
                Shots.Corner==3 && Shots.PreviewMs==10000,"preview limits and default animations");
            AssertPrint(!ReadShotPresentation(new string[0],false),"system reduced motion disables default preview effects");
        }finally{Shots.Corner=corner;Shots.PreviewMs=preview;Shots.SaveCopy=copy;}
        Console.WriteLine("PASS PrintScreen routing, privacy, pulse and shot preferences");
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
            AssertPrint(TryPrintDesktop("PrintScreen",pass!=2,false,apps),"PrintScreen ignored");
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
