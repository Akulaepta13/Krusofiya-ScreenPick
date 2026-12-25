using System;
using System.IO;
using System.Linq;
using Drawing=System.Drawing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Input;
using System.Threading.Tasks;

sealed partial class Motion {
    static readonly string LogPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native.log");
    string error;
    bool testStarted;
    sealed partial class Immediate {
        internal void CheckRim(){
            using(var image=new Dib(360,160)){
                dpi=1;
                PrepareRim();
                var b=new Box{l=32,t=32,r=328,b=128};
                DrawRim(image.DC,b);
                GdiFlush();
                var left=System.Drawing.Color.FromArgb(System.Runtime.InteropServices.Marshal.ReadInt32(image.Data,4*(80*360+30)));
                var right=System.Drawing.Color.FromArgb(System.Runtime.InteropServices.Marshal.ReadInt32(image.Data,4*(80*360+329)));
                Assert(left.B>left.R+25 && right.R>right.B+25,"right-drag glow on first native frame");
            }
        }
    }
    static System.Drawing.Color Sample(){
        using(var point=new System.Drawing.Bitmap(1,1)){
            using(var g=System.Drawing.Graphics.FromImage(point))
                g.CopyFromScreen(150,330,0,0,point.Size);
            return point.GetPixel(0,0);
        }
    }
    static void Assert(bool ok,string what){
        if(!ok)throw new Exception(what);
        File.AppendAllText(LogPath,"PASS "+what+Environment.NewLine);
    }
    async Task CheckDisplays(Window fixture){
        var physical=desktopBounds;
        int half=physical.Width/2,h=physical.Height;
        var simulated=new Drawing.Rectangle(-half,-60,physical.Width,h);
        var left=RelativeToDesktop(new Drawing.Rectangle(-half,-60,half,h),simulated);
        var right=RelativeToDesktop(new Drawing.Rectangle(0,0,physical.Width-half,h-60),simulated);
        LayoutDisplays(simulated,new[]{left,right},new Drawing.Point(120,104));
        host.UpdateLayout();
        edges.Play(.86);
        await Task.Delay(400);
        Assert(Math.Abs(Center(dock,host).X-host.Width*.75)<2 && PanelArea.Top>0,"single toolbar on pointer screen");
        Assert(PanelPixels==ScreenRect(right) && DisplayAt(new Point(90,90))==ScreenRect(left),"separate full-display Lens bounds");
        var region=new Rect(half-100,500,250,110);
        Assert(RegionVideo.Area(simulated,region)==new Drawing.Rectangle(-100,440,250,110) &&
            Crop(frozen,region).PixelWidth==250 && (Pixel(View(region.TopLeft))-region.TopLeft).Length<.01,
            "negative origin, cross-screen capture and video");
        Assert(TipScreen(new Point(55,150)).Right<=PanelArea.Left,"selection actions on other screen");
        var original=words;
        words=new System.Collections.Generic.List<OcrWord>{
            new OcrWord{Line=0,Text="First",Bounds=new Rect(30,100,60,20)},
            new OcrWord{Line=1,Text="Second",Bounds=new Rect(half+30,110,80,20)}
        };
        Assert(PanelWords().Single().Text=="Second","full-screen translation excludes other screen");
        words=original;
        var sentinel=new Window{Width=100,Height=70,ShowInTaskbar=false,Title="ScreenPick secondary focus test"};
        try{
            sentinel.Show();sentinel.Activate();
            await Task.Delay(130);
            var hwnd=new WindowInteropHelper(sentinel).Handle;
            Assert(GetForegroundWindow()==hwnd && previous!=hwnd && keys.Cancel(),"Escape accepted after focus changed");
            await Task.Delay(490);
            Assert(!host.IsVisible && GetForegroundWindow()==hwnd && !keys.Cancel(),"no focus theft and no Escape interception after close");
        }finally{sentinel.Close();}
        fixture.Activate();
        await Task.Delay(170);
        Capture();await Task.Delay(200);
        Assert(!Multiple && PanelArea.Width==host.Width,"single screen restored after topology change");
    }
    int BrightPixels(Rect box){
        var crop=Crop(frozen,box);
        var pixels=new int[crop.PixelWidth*crop.PixelHeight];
        crop.CopyPixels(pixels,crop.PixelWidth*4,0);
        return pixels.Count(c=>((c>>16)&255)>200 && ((c>>8)&255)>200 && (c&255)>200);
    }
    async Task CheckInterfaceCapture(IntPtr source){
        guideVisits=2;
        preload.IsChecked=false;
        var bar=new Rect(Pixel(dock.TranslatePoint(new Point(),host)),Pixel(dock.TranslatePoint(new Point(dock.ActualWidth,dock.ActualHeight),host)));
        ActivateKey("Win+Shift+S");
        await Task.Delay(540);
        Assert(!interfaceFrame && BrightPixels(bar)==0,"default shortcut excludes old toolbar");
        captureInterface=true;
        input.Text="ScreenPick";
        await Task.Delay(320);
        int count=Application.Current.Windows.Count;
        ActivateKey("Win+Shift+S");
        await Task.Delay(520);
        Assert(interfaceFrame && BrightPixels(bar)>60 && input.Text=="" && previous==source,
            "previous toolbar in pixels, fresh query and original source");
        Assert(Pixel(dock.TranslatePoint(new Point(),host)).Y>bar.Bottom,"old toolbar exposed for selection");
        BeginDrag(MouseButton.Left,View(bar.TopLeft),false);
        Assert(dragging && !photo && Mouse.Captured==host,"region can start on captured toolbar");
        ClearSelection();
        var second=Pixel(Center(dock,host));
        ActivateKey("Ctrl+Alt+K");
        await Task.Delay(500);
        Assert(BrightPixels(new Rect(second.X-bar.Width/2,second.Y-20,bar.Width,40))>20 &&
            Application.Current.Windows.Count==count && previous==source,"custom shortcut captures second toolbar in same host");
        OpenPrefs();
        await Task.Delay(460);
        var header=Pixel(host.PointFromScreen(((FrameworkElement)preferences.FindName("heading")).PointToScreen(new Point())));
        ActivateKey("Win+Shift+S");
        await Task.Delay(460);
        Assert(!PrefsOpen && BrightPixels(new Rect(header.X,header.Y,230,68))>30 && previous==source,
            "layered settings window captured before close");
        Escape();await Task.Delay(480);
        Assert(!host.IsVisible && frozen==null && GetForegroundWindow()==source,"one Escape releases entire capture and restores focus");
        ActivateKey("Win+Shift+S");
        await Task.Delay(460);
        Assert(!interfaceFrame && BrightPixels(bar)==0 && Pixel(Center(dock,host)).Y<bar.Bottom,"normal capture restored");
    }
    async void Inspect(){
        if(testStarted)return;
        testStarted=true;
        File.WriteAllText(LogPath,"");
        Window fixture=null;
        try{
            using(var cover=new Immediate(new string[0]))cover.CheckRim();
            desktop=true;Setup();host.Hide();
            fixture=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                Background=new SolidColorBrush(Color.FromRgb(42,95,165)),WindowState=WindowState.Maximized,
                Title="CircleSnip • контрольный кадр",ShowInTaskbar=false};
            fixture.Content=new System.Windows.Controls.TextBlock{Text="CircleSnip",FontSize=56,Foreground=Brushes.White,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            fixture.Topmost=true;fixture.Show();fixture.Activate();
            var hwnd=new WindowInteropHelper(fixture).Handle;
            SetForegroundWindow(hwnd);
            await Task.Delay(220);
            FixtureFocus.Activate(hwnd);
            await Task.Delay(290);
            fixture.Topmost=false;
            Assert(GetForegroundWindow()==hwnd,"neutral foreground");
            Capture();
            await Task.Delay(550);
            Assert(keys.Active=="","no additional hotkey by default");
            Assert(previous==hwnd && host.IsVisible && frozen!=null && boot==null,"frozen desktop, no WebView");
            var data=new byte[4];
            frozen.CopyPixels(new Int32Rect(50,200,1,1),data,4,0);
            Assert(Math.Abs(data[0]-165)<=2 && Math.Abs(data[1]-95)<=2,"correct source pixels");
            Assert(frozen.PixelWidth==System.Windows.Forms.SystemInformation.VirtualScreen.Width,"physical width");
            Assert(tips.Children.Count==0,"no tutorial strip");
            Assert(GetForegroundWindow()==new WindowInteropHelper(host).Handle,"overlay foreground");
            if(Array.IndexOf(Environment.GetCommandLineArgs(),"--self-capture")>=0){
                await CheckInterfaceCapture(hwnd);
                File.AppendAllText(LogPath,"ALL PASS");
                return;
            }
            QuietBar(true);
            Assert(dock.CacheMode==frameCache,"drag caches the quiet toolbar");
            QuietBar(false);
            Assert(dock.CacheMode==null,"release restores interactive toolbar");
            var stillPixel=Sample();
            var preloadBefore=preload.IsChecked;
            preload.IsChecked=false;
            input.Text="a";
            var firstKey=System.Diagnostics.Stopwatch.StartNew();
            int samples=0,peak=0;
            while(firstKey.ElapsedMilliseconds<480){
                var sample=Sample();
                peak=Math.Max(peak,Math.Abs(sample.B-stillPixel.B));
                samples++;
                await Task.Delay(5);
            }
            Assert(samples>=5 && peak<=2 && !live && boot==null && backdrop.CacheMode==frameCache,"stable background on first key, peak "+peak);
            input.Clear();
            preload.IsChecked=preloadBefore;
            fixture.Background=new SolidColorBrush(Color.FromRgb(201,111,43));
            await Task.Delay(180);
            Assert(Sample().ToArgb()==stillPixel.ToArgb(),"capture stays frozen");
            BeforeSearch();
            await Task.Delay(305);
            Assert(live && freeze.Opacity<.01 && backdrop.CacheMode==null,"search exposes the background");
            var red=Sample();
            fixture.Background=new SolidColorBrush(Color.FromRgb(42,95,165));
            await Task.Delay(180);
            var blue=Sample();
            Assert(red.R>blue.R+80 && blue.B>red.B+60 && red.R<201 && blue.B<165,"live dimmed background "+red+" "+blue);
            var empty=Task.FromResult(new System.Collections.Generic.List<OcrWord>());
            recognition=empty;words=empty.Result;
            AfterSearch(false);
            Assert(recognition==empty,"a frame without text is recognized once");
            await Task.Delay(300);
            Assert(!live && freeze.Opacity>.99 && backdrop.CacheMode==frameCache,"opaque again after search");
            var skipped=new TaskCompletionSource<System.Collections.Generic.List<OcrWord>>();
            skipped.SetCanceled();
            recognition=skipped.Task;
            AfterSearch(false);
            Assert(recognition!=skipped.Task,"interrupted recognition restarts on return");
            await recognition;
            var first=frozen;
            Escape();await Task.Delay(160);
            Assert(host.IsVisible && dock.Opacity>0 && dock.Opacity<1,"panel fades on Escape");
            await Task.Delay(330);
            Assert(frozen==null && !host.IsVisible && backdrop.CacheMode==null,"escape releases capture");
            fixture.Background=new SolidColorBrush(Color.FromRgb(33,74,102));fixture.Activate();
            await Task.Delay(430);Assert(GetForegroundWindow()==hwnd,"focus returned");
            Capture();
            await Task.Delay(360);
            frozen.CopyPixels(new Int32Rect(50,200,1,1),data,4,0);
            Assert(!object.ReferenceEquals(frozen,first) && Math.Abs(data[0]-102)<=2,"second capture is new");
            if(!Multiple)await CheckDisplays(fixture);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            int cycles=Array.IndexOf(Environment.GetCommandLineArgs(),"--endurance")>=0?360:12;
            for(int i=0;i<cycles;i++){
                Escape();await Task.Delay(490);
                Assert(GetForegroundWindow()==hwnd && !host.IsVisible && frozen==null && recognition==null,"released "+i);
                if((i+1)%30==0)using(var process=System.Diagnostics.Process.GetCurrentProcess()){
                    File.AppendAllText(LogPath,string.Format("cycle {0} private MiB {1} handles {2} managed MiB {3}",
                        i+1,process.PrivateMemorySize64>>20,process.HandleCount,GC.GetTotalMemory(false)>>20)+Environment.NewLine);
                }
                Capture();
                await Task.Delay(55);
                Assert(frozen!=null && host.IsVisible && !showing && boot==null,"fresh capture "+i);
            }
            File.AppendAllText(LogPath,cycles+" open-close cycles "+timer.ElapsedMilliseconds+" ms including delays"+Environment.NewLine);
            Escape();await Task.Delay(490);
            if(cycles>12){
                await Task.Delay(3000);
                using(var process=System.Diagnostics.Process.GetCurrentProcess())
                    File.AppendAllText(LogPath,"idle private MiB "+(process.PrivateMemorySize64>>20)+" working MiB "+(process.WorkingSet64>>20)+Environment.NewLine);
            }
            var pages=new System.Windows.Controls.StackPanel();
            foreach(string text in new[]{"Доброе утро","Синий круг"})
                pages.Children.Add(new System.Windows.Controls.Border{Height=fixture.ActualHeight,Background=Brushes.White,
                    Child=new System.Windows.Controls.TextBlock{Text=text,FontSize=68,Foreground=Brushes.Black,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
            var scroll=new System.Windows.Controls.ScrollViewer{Content=pages};
            fixture.Content=scroll;fixture.Activate();await Task.Delay(310);
            Capture();words=await recognition;lang="ru";
            Assert(words.Any(w=>w.Text.Contains("утро")),"first page OCR");
            SelectMode("translate");
            scroll.ScrollToEnd();
            scroll.UpdateLayout();
            WaitForFrame(2);
            Assert(scroll.ScrollableHeight>0 && scroll.VerticalOffset==scroll.ScrollableHeight,"second page reached");
            await Task.Delay(185);
            Assert(boot==null && translationAddress==null && words.Any(w=>w.Text.Contains("утро")),"no change behind frozen translation");
            Escape();await Task.Delay(490);Capture();words=await recognition;
            File.AppendAllText(LogPath,"scroll "+scroll.VerticalOffset+" of "+scroll.ScrollableHeight+
                ", fixture foreground before capture "+(previous==hwnd)+", recognized words "+words.Count+
                ", first page "+words.Any(w=>w.Text.Contains("утро"))+", second page "+words.Any(w=>w.Text.Contains("круг"))+Environment.NewLine);
            Assert(words.Any(w=>w.Text.Contains("круг")) && !words.Any(w=>w.Text.Contains("утро")),"fresh OCR after source scroll");
            var count=Application.Current.Windows.Count;
            region=new Rect(21,60,230,116);
            FinishShot(true);
            await Task.Delay(450);
            Assert(Application.Current.Windows.Count>count && !host.IsVisible,"Shift path opens editor");
            Assert(error==null && boot==null,"offline only");
            File.AppendAllText(LogPath,"ALL PASS");
        }catch(Exception e){File.AppendAllText(LogPath,e.ToString());Environment.ExitCode=1;}
        finally{

            if(keys!=null)keys.Dispose();
            foreach(Window w in Application.Current.Windows.Cast<Window>().ToArray())if(w!=host)w.Close();
            host.Close();
        }
    }
}
