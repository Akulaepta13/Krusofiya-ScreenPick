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
    sealed partial class Immediate {
        internal void CheckReverseDrag(){
            const int width=320,height=210;
            bounds=new System.Drawing.Rectangle(-4000,-4000,width,height);
            screens=new[]{new System.Drawing.Rectangle(0,0,width,height)};
            raw=new Dib(width,height);shade=new Dib(width,height);buffer=new Dib(width,height);
            damage=CreateRectRgn(0,0,0,0);
            SetWindowPos(Handle,IntPtr.Zero,bounds.X,bounds.Y,width,height,0x54);
            button=1;x=x0=90;y=y0=40;
            Func<int,int,int> pixel=(u,v)=>Marshal.ReadInt32(buffer.Data,4*(v*width+u))&0xffffff;
            foreach(int background in new[]{4,0}){
                var all=new Box{r=width,b=height};
                FillRect(raw.DC,ref all,GetStockObject(background));
                Dim(raw,shade,width,height);Redraw(0,0,width,height);
                foreach(int p in new[]{286,262,180,179,110,91,90,89,20,93,225}){
                    MoveTo(p,170);UpdateWindow(Handle);GdiFlush();
                    int edge=p>x0?p-1:p;
                    AssertPrint(pixel(edge,100)==0xffffff,"moving side lost at "+p);
                    if(p>x0){
                        AssertPrint(pixel(p,100)==0x808080,"missing neutral keyline during drag");
                        AssertPrint(pixel(p+1,100)==pixel(310,100),"stale strip after shrinking");
                    }
                }
                MoveTo(215,y0);UpdateWindow(Handle);GdiFlush();
                AssertPrint(pixel(150,y0)==0xffffff,"horizontal line disappeared");
            }
            var gesture=new FirstGesture{button=1,released=true,chosen=-1,x0=x0,y0=y0,x=150,y=85};
            AssertPrint(gesture.CompletedSnip(width,height)==new Rect(90,40,60,45),"outline changed crop");
            gesture.x=x0;
            AssertPrint(gesture.CompletedSnip(width,height).IsEmpty,"line accepted as a shot");
        }
    }
    internal static void TestPrintScreen(bool hosted){
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        using(var cover=new Immediate(new[]{"anim=0"}))cover.CheckReverseDrag();
        Console.WriteLine("PASS reverse drag on light and dark frames, crossing both axes and exact crop");
        var apps=ReadShotOptions(new[]{"offline=1"});
        var empty=ShortcutMap.Read(new string[0]);
        AssertPrint(!empty.Enabled && empty.Command("PrintScreen")==null,"missing profile");
        var legacy=ShortcutMap.Read(new[]{"key=Ctrl+Alt+S"});
        AssertPrint(legacy.Enabled && legacy.Command("Ctrl+Alt+S")=="extra" &&
            legacy.Command("PrintScreen")=="PrintScreen","legacy defaults");
        var partial=ShortcutMap.Read(new[]{"guide=1","printArea=1",""});
        AssertPrint(!partial.Enabled && partial.Command("PrintScreen")==null,"no implicit binding");
        var extra=ShortcutMap.Read(new[]{"snip=0","key=PrtSc","printArea=1"});
        AssertPrint(!extra.Enabled && extra.Command("PrintScreen")=="extra" && !extra.UsesHook("PrintScreen"),
            "assigned PrtSc works separately");
        extra=ShortcutMap.Read(new[]{"snip=0","key=PrtSc"});
        AssertPrint(extra.Command("PrintScreen")=="PrintScreen" && !extra.UsesHook("PrintScreen"),"legacy direct PrtSc");
        foreach(string original in new[]{"PrintScreen","Win+Shift+T","Win+Shift+R"}){
            var migrated=ShortcutMap.Read(new[]{"snip=1","key="+original});
            migrated.Assign(ShortcutMap.Area,"Ctrl+F21");
            migrated.Assign(ShortcutMap.Area,original);
            var saved=new System.Collections.Generic.List<string>();
            migrated.Save(saved);
            var reopened=ShortcutMap.Read(saved.ToArray());
            AssertPrint(reopened.Command(original)=="Win+Shift+S" && reopened.Command("Ctrl+F21")==original,
                "swapping with a migrated extra shortcut lost its action: "+original);
            reopened.Enabled=false;
            AssertPrint(reopened.Command(original)==null && reopened.Command("Ctrl+F21")==original,
                "extra shortcut keeps its action when standard shortcuts are disabled");
            reopened.Assign(ShortcutMap.Extra,"");
            reopened.Assign(ShortcutMap.Extra,"F21");
            AssertPrint(reopened.Command("F21")=="extra","clearing a legacy binding restores area selection");
        }
        var oldArea=ShortcutMap.Read(new[]{"snip=1","key=Ctrl+PrintScreen","printArea=1"});
        AssertPrint(oldArea.Command("Win+Shift+S")=="Win+Shift+S" && oldArea.Command("PrintScreen")=="Win+Shift+S" &&
            oldArea.Command("Ctrl+PrintScreen")=="extra","retain both area gestures and extra");
        var alias=oldArea.Copy();
        alias.Assign(ShortcutMap.Second,"Ctrl+Shift+K");
        string aliasCommand=alias.Command("Ctrl+Shift+K");
        AssertPrint(alias.Gesture(aliasCommand)=="Ctrl+Shift+K" && ShortcutMap.IgnoreShift(aliasCommand,alias.Gesture(aliasCommand)) &&
            alias.Command("PrintScreen")==null,"remapped second area key keeps its own modifiers");
        var map=ShortcutMap.Read(new[]{"snip=1","key=F21"});
        map.Assign(ShortcutMap.Area,"PrintScreen");
        map.Assign(ShortcutMap.Video,"Win+Shift+T");
        AssertPrint(map.Command("PrintScreen")=="Win+Shift+S" && map.Command("Win+Shift+S")=="PrintScreen" &&
            map.Command("Win+Shift+T")=="Win+Shift+R" && map.Command("Win+Shift+R")=="Win+Shift+T","swap both pairs");
        map.Assign(ShortcutMap.Desktop,"Ctrl+Alt+S");
        map.Assign(ShortcutMap.Text,"");
        AssertPrint(map.Command("Ctrl+Alt+S")=="PrintScreen" && map.Command("Win+Shift+S")==null &&
            map.Command("Win+Shift+R")==null && !map.UsesHook("Win+Shift+R"),"custom desktop and unbound OCR");
        foreach(var target in new[]{map,oldArea,extra,alias}){
            var lines=new System.Collections.Generic.List<string>();target.Save(lines);
            var loaded=ShortcutMap.Read(lines.ToArray());
            foreach(string gesture in target.Keys)AssertPrint(loaded.Command(gesture)==target.Command(gesture),"reload "+gesture);
        }
        map.Enabled=false;
        AssertPrint(map.Command("Ctrl+Alt+S")==null && map.Command("Win+Shift+T")==null && map.Command("F21")=="extra",
            "disabled actions never retarget another shortcut");
        var invalid=ShortcutMap.Read(new[]{"snip=1","hotText=Ctrl+1","hotVideo=Control + D1","hotDesktop=A"});
        AssertPrint(invalid.Keys[ShortcutMap.Desktop]=="" && invalid.Command("Ctrl+1")=="Win+Shift+T" &&
            invalid.Keys[ShortcutMap.Video]=="","reject invalid and duplicate bindings");
        foreach(int row in new[]{ShortcutMap.Text,ShortcutMap.Video}){
            var moved=ShortcutMap.Read(new[]{"snip=1","key="});
            moved.Assign(row,"Win+Shift+S");
            moved.Assign(ShortcutMap.Area,"PrintScreen");
            string action=moved.Command("Win+Shift+S");
            AssertPrint(action==ShortcutMap.Defaults[row] && ShortcutMap.IgnoreShift(action,moved.Gesture(action)),
                "holding the launch Shift must not edit a "+action+" selection");
            AssertPrint(moved.Command("PrintScreen")=="Win+Shift+S" &&
                !ShortcutMap.IgnoreShift("Win+Shift+S",moved.Gesture("Win+Shift+S")),"Shift after PrtSc still opens the editor");
        }
        AssertPrint(!ShortcutMap.IgnoreShift("Win+Shift+S","Win+Shift+S") &&
            ShortcutMap.IgnoreShift("Win+Shift+S","Ctrl+Shift+S"),"legacy Shift gesture stays specific to Win+Shift+S");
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
        ReadShotOptions(new[]{"clip=1","sort=1","folder="+tmp,"theme=light"});
        AssertPrint(Shots.Theme=="light" && Shots.ClipboardOnly && Shots.Destination("Game.exe")==Path.Combine(tmp,"Game"),
            "shot and editor settings before the capture UI exists");
        ReadShotOptions(new[]{"theme=dark"},out quiet,out editor,false);
        AssertPrint(Shots.Theme=="light","promoting preview keeps the current theme");
        ReadShotOptions(new[]{"theme=dark"});
        AssertPrint(Shots.Theme=="dark","explicit dark editor");
        ReadShotOptions(new[]{"theme=invalid"});
        AssertPrint(Shots.Theme=="system","unknown theme follows Windows");
        apps=ReadShotOptions(new[]{"folder="+tmp});
        AssertPrint(Shots.Theme=="system" && !Shots.ClipboardOnly && !Shots.SortByApp && Shots.Folder==tmp && apps.Count==0,"option reset");
        var ignored=ReadShotOptions(new[]{"folder="+tmp+"new","clip=1","sort=1","quiet=1","localApp=Sample"},
            out quiet,out editor,false);
        AssertPrint(quiet && ignored.Contains("Sample") && Shots.Folder==tmp && !Shots.ClipboardOnly && !Shots.SortByApp,
            "opening the panel after preview keeps current output settings");
        int corner=Shots.Corner,preview=Shots.PreviewMs;
        bool copy=Shots.SaveCopy,animate=Shots.Animate;
        try{
            AssertPrint(!ReadShotPresentation(new[]{"corner=3","previewMs=0","copy=1","anim=0"},true) &&
                Shots.Corner==3 && Shots.PreviewMs==0 && Shots.SaveCopy,"light session honors preview and copy settings");
            AssertPrint(ReadShotPresentation(new[]{"previewMs=14000","corner=5"},true) &&
                Shots.Corner==3 && Shots.PreviewMs==10000,"preview limits and default animations");
            AssertPrint(!ReadShotPresentation(new string[0],false),"system reduced motion disables default preview effects");
            ReadShotOptions(new[]{"anim=0","theme=dark"});
            AssertPrint(!Shots.Animate && !Shots.MotionAllowed && Shots.Theme=="dark",
                "first standalone editor and failure notice honor anim=0 before the capture UI");
            ReadShotOptions(new[]{"anim=1"},out quiet,out editor,false);
            AssertPrint(!Shots.Animate,"promoting a prepared thumbnail keeps its motion preference");
            ReadShotOptions(new[]{"anim=1"});
            AssertPrint(Shots.Animate && Shots.MotionAllowed==(SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast),
                "Windows motion restrictions do not rewrite the personal preference");
        }finally{Shots.Corner=corner;Shots.PreviewMs=preview;Shots.SaveCopy=copy;Shots.Animate=animate;}
        Console.WriteLine("PASS PrintScreen routing, privacy, pulse and shot preferences");
        if(!hosted)return;
        var dispatcher=Dispatcher.CurrentDispatcher;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        Directory.CreateDirectory(tmp);
        Shots.Folder=tmp;
        for(int pass=0;pass<3;pass++){
            Shots.ClipboardOnly=pass!=0;
            var foreground=GetForegroundWindow();
            var before=GetClipboardSequenceNumber();
            var clock=Stopwatch.StartNew();
            AssertPrint(TryPrintDesktop("PrintScreen",pass!=2,false,apps),"PrintScreen ignored");
            long returned=clock.ElapsedMilliseconds;
            if(pass!=1)AssertPrint(ScreenFlash.Stop()==(pass==0 && Shots.MotionAllowed),"pulse switch");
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
