using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

sealed partial class Motion {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    const string Home="https://www.google.com/";
    readonly Window host;
    readonly Grid dock,page,backdrop;
    readonly BitmapCache frameCache=new BitmapCache();
    readonly Border sheet,field;
    readonly SolidColorBrush veil=new SolidColorBrush(Color.FromRgb(16,20,36)){Opacity=.19};
    readonly TextBox input;
    readonly CheckBox preload,animate;
    readonly TextBlock hint,title;
    readonly Button back;
    readonly Grid token;
    readonly Contour surface;
    bool loaded,primeHome=true,priming,homeReady,firstPage;
    ulong primeNav;
    string expected;
    double compact,panelWidth,widePanelWidth;
    bool compactDock;
    BrowserHost web;
    Task<BrowserSession> boot;
    bool closed,pending,showing,wide;
    int serial;
    ulong nav;
    T Get<T>(string name) where T:class { return (T)host.FindName(name); }
    Button Btn(string name){return Get<Button>(name);}
    [STAThread] static void Main(string[] args) {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
#if !PREVIEW && !LOAD
        if(args.Length==1 && args[0]=="--check-updates"){
            if(DefaultCapture.Installed())Updates.CheckInBackground(settingsFile,updateCache);
            return;
        }
        using(var running=new System.Threading.Mutex(false,@"Local\Krusofiya.ScreenPick.Running"))
            RunDesktop(args);
        return;
#else
        var app=new Application();
#if PREVIEW
        try{
#endif
            var ui=new Motion(Array.IndexOf(args,"--enter")==-1);
            ui.primeHome=Array.IndexOf(args,"--engine")==-1;
#if RECORD
            ui.TestBackdrop();
#endif
            app.Run(ui.host);
#if PREVIEW
        }catch(Exception ex){File.WriteAllText(LogPath,ex.ToString());Environment.ExitCode=1;}
#endif
#endif
    }
    [StructLayout(LayoutKind.Sequential)] struct Margins { public int left,right,top,bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd,ref Margins margins);
    bool live;
    void LiveBackdrop(bool value){
        // Only cache the static picture. Rebuilding a full-screen texture during fades stalls Present.
        backdrop.CacheMode=!value && frozen!=null && !closingPanel?frameCache:null;
        if(live==value)return;
        var window=new System.Windows.Interop.WindowInteropHelper(host).Handle;
        int width=value?-1:0;
        var margins=new Margins{left=width,right=width,top=width,bottom=width};
        if(DwmExtendFrameIntoClientArea(window,ref margins)!=0)return;
        live=value;
    }
    internal Motion(bool first) {
        host=ScreenPick.WindowMarkup.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Motion.xaml"));
        ScreenPick.KeyboardCue.Track(host);
        ShapeDock(host);
        var screen=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).Bounds;
        host.Left=screen.Left;host.Top=screen.Top;
        backdrop=Get<Grid>("backdrop");
        var interop=new System.Windows.Interop.WindowInteropHelper(host);
        var composition=System.Windows.Interop.HwndSource.FromHwnd(interop.EnsureHandle());
        // Set the surface format before the first frame. Only extend glass when search actually opens.
        composition.CompositionTarget.BackgroundColor=Colors.Transparent;
#if PREVIEW || LOAD
        LiveBackdrop(true);
#endif
        var matrix=composition.CompositionTarget.TransformFromDevice;
        host.Left=screen.Left*matrix.M11;host.Top=screen.Top*matrix.M22;
        host.Width=screen.Width*matrix.M11;host.Height=screen.Height*matrix.M22;
        dock=Get<Grid>("dock");page=Get<Grid>("page");sheet=Get<Border>("sheet");
        field=Get<Border>("field");Get<Border>("veil").Background=veil;
        input=Get<TextBox>("query");preload=new CheckBox();animate=new CheckBox();
        hint=Get<TextBlock>("hint");title=Get<TextBlock>("title");
        token=Get<Grid>("token");surface=new Contour((Brush)host.FindResource("Glass"),(LinearGradientBrush)host.FindResource("Spectrum"));
        Get<Grid>("light").Children.Add(surface);
        Get<Grid>("glow").Children.Add(edges);
        Get<Grid>("selectionLayer").Children.Add(selection);
        back=Btn("back");preload.IsChecked=first;
        animate.IsChecked=SystemParameters.ClientAreaAnimation;
        FitLayout();
        page.SizeChanged+=delegate {
            page.Clip=new RectangleGeometry(new Rect(0,0,page.ActualWidth,page.ActualHeight),22,22);
        };
        dock.SizeChanged+=(s,e)=>{
            // Typing can widen the bar before its entrance completes. The search clip uses screen coordinates.
            var mask=dock.Clip as RectangleGeometry;
            if(e.WidthChanged && mask!=null && mask!=dockCut)
                mask.Transform=new ScaleTransform(e.NewSize.Width/(compact+DockFixedWidth),1);
        };
        input.TextChanged+=delegate {
            bool any=input.Text.Length>0;
            var visibility=any?Visibility.Hidden:Visibility.Visible;
            if(hint.Visibility!=visibility){
                hint.Visibility=visibility;
                field.Background.BeginAnimation(Brush.OpacityProperty,Glide(field.Background.Opacity,any?1:.04,animate.IsChecked==true?165:1));
            }
            double end=compact;
            if(input.Text.Length>4 && !compactDock)end=Math.Min(PanelArea.Width-DockWidthReserve,
                input.Text.Length<=18?228:input.Text.Length<=26?284:340);
            if(end!=target) {
                target=end;
                field.BeginAnimation(FrameworkElement.WidthProperty,Glide(field.ActualWidth>0?field.ActualWidth:compact,end,animate.IsChecked==true?198:1));
            }
            if(any && !settingText && (translationWork!=null || translateScreenRequested))ClearSelection();
            if(any && !privateMode && !settingText && preload.IsChecked==true && boot==null) Prepare();
        };
        field.Background=new SolidColorBrush(Color.FromArgb(34,255,255,255)){Opacity=.04};
        target=compact;
        input.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
            if(e.Key==Key.Enter){e.Handled=true;if(!e.IsRepeat) Submit();}
        };
        host.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
            if(e.Key==Key.Escape){e.Handled=true;if(!e.IsRepeat) Escape();}
            if(showing && e.Key==Key.F5){if(revealed && web!=null && web.Session!=null)web.Session.Reload();e.Handled=true;}
        };
        host.Closed+=delegate {closed=true;serial++;CancelRecognition();CancelTranslation();RememberScreen(null);StopFlow();edges.Shutdown();selection.Clear();if(web!=null)web.Dispose();};
        host.ContentRendered+=delegate {if(!desktop){EnterBar();input.Focus();}};
        Btn("whole").Click+=async delegate{
            if(frozen==null || showing || privateMode){if(privateMode)Notice(Ui.T("Локальный режим"));return;}
            SelectMode("lens");
            photo=forced=true;region=PanelPixels;
            DrawFrame();await SendRegion(false);
        };
        string[] tools={"frame","video","lens","type","translate"};
        Btn("frame").Tag="active";
        foreach(string name in tools) {
            Btn(name).Click+=delegate {
                if(name=="video" && Recording){StopRecording();return;}
                SelectMode(name);
                input.Focus();
            };
        }
        Get<FrameworkElement>("loupe").MouseLeftButtonDown+=(s,e)=>{e.Handled=true;Submit();};
        Btn("retry").Click+=async delegate{
            if(!showing || privateMode || pending)return;
            Get<Border>("offline").Visibility=Visibility.Collapsed;
            var address=expected;var wasSide=side;
            restoring=true;Escape();restoring=false;side=wasSide;
            if(address==GoogleLens.Upload)await SendRegion(false);
            else await Search(address,null);
        };
        Btn("exit").Click+=delegate {CloseOverlay();};
        Btn("dismiss").Click+=delegate {Escape();};
        Btn("settings").Click+=delegate {OpenPrefs();};
        Btn("expand").Click+=delegate {
            if(widePanelWidth<=panelWidth)return;
            wide=!wide;sheet.Width=wide?widePanelWidth:panelWidth;
        };
        back.Click+=delegate {if(revealed && web!=null && web.Session!=null && web.Session.CanGoBack)web.Session.GoBack();};
#if LOAD
        input.IsReadOnly=true;
        host.PreviewKeyDown+=delegate(object s,KeyEventArgs e){if(e.Key!=Key.Escape)e.Handled=true;};
        host.PreviewMouseDown+=delegate(object s,MouseButtonEventArgs e){e.Handled=true;};
#else
        Get<Border>("veil").MouseLeftButtonDown+=delegate {if(!desktop)Escape();};
#endif
        field.MouseLeftButtonDown+=delegate {input.Focus();};
#if PREVIEW
        host.ContentRendered+=delegate { Inspect(); };
#endif
    }
    // Match the XAML columns and the six layers baked by EntranceArt.
    const int DockInset=8,DockStep=44,DockDivider=13,IdleSearchWidth=128;
    const int ModeLayerWidth=6*DockStep+DockDivider,OptionLayerWidth=2*DockStep+DockDivider;
    const int DockFieldX=DockInset+ModeLayerWidth,DockFixedWidth=DockFieldX+OptionLayerWidth+DockInset;
    const int DockWidthReserve=DockFixedWidth+22;
    static bool UseCompactDock(double width){return width<DockWidthReserve+IdleSearchWidth;}
    void FitLayout(){
        var area=PanelArea;
        compactDock=UseCompactDock(area.Width);
        double buttonWidth=compactDock?Math.Max(23,Math.Min(41,Math.Floor((area.Width-32)/8)-3)):41;
        compact=compactDock?Math.Max((buttonWidth+3)*8,area.Width-40):IdleSearchWidth;
        // Fill the second row without moving the loupe or the input.
        double pad=12+(compactDock?(compact-(area.Width-40))*.5:0);
        field.Padding=new Thickness(pad,7,pad,7);
        Get<Canvas>("fieldOutline").Margin=new Thickness(-pad,-7,-pad,-7);
        Grid.SetRow(field,compactDock?1:0);
        Grid.SetColumn(field,compactDock?0:1);
        Grid.SetColumnSpan(field,compactDock?3:1);
        field.Margin=new Thickness(0,compactDock?4:0,0,0);
        var separatorVisibility=compactDock?Visibility.Collapsed:Visibility.Visible;
        Get<FrameworkElement>("modeSeparator").Visibility=Get<FrameworkElement>("optionSeparator").Visibility=separatorVisibility;
        foreach(string name in new[]{"frame","video","lens","whole","type","translate","settings","exit"})
            Btn(name).Width=buttonWidth;
        field.BeginAnimation(FrameworkElement.WidthProperty,null);
        field.Width=target=compact;
        panelWidth=Math.Max(1,Math.Min(area.Width-36,Math.Max(560,Math.Min(680,(area.Height-40)*.66))));
        widePanelWidth=Math.Min(area.Width-48,1080);
        Btn("expand").Visibility=widePanelWidth>panelWidth?Visibility.Visible:Visibility.Collapsed;
        sheet.Width=panelWidth;sheet.Height=Math.Max(1,Math.Min(1100,area.Height-36));
        wide=false;
        dock.Margin=PanelMargin(0,Math.Max(15,Math.Min(46,area.Height*.038)));
    }
    double target;
    static DoubleAnimationUsingKeyFrames Glide(double from,double to,int ms,int delay=0){
        var a=new DoubleAnimationUsingKeyFrames{BeginTime=TimeSpan.FromMilliseconds(delay)};
        a.KeyFrames.Add(new DiscreteDoubleKeyFrame(from,TimeSpan.Zero));
        a.KeyFrames.Add(new SplineDoubleKeyFrame(to,TimeSpan.FromMilliseconds(ms),new KeySpline(.23,1,.32,1)));
        return a;
    }
    void EnterBar(bool returning=false,int elapsed=0){
        if(closed || showing)return;
        dock.IsHitTestVisible=true;
        var bar=Get<Grid>("tools");
        bool resume=returning && dock.Opacity>0 && animate.IsChecked==true;
        if(resume && bar.Opacity<1)Fade(bar,bar.Opacity,1,126);
        else{bar.BeginAnimation(UIElement.OpacityProperty,null);bar.Opacity=1;}
        dock.Clip=null;
        double start=returning?dock.Opacity:.48;
        if(animate.IsChecked!=true)elapsed=0;
        Fade(dock,start,1,animate.IsChecked!=true?1:returning?194:146,returning && !resume && animate.IsChecked==true?48:0);
        var move=(TranslateTransform)dock.RenderTransform;
        double from=resume?move.Y:returning?-7:-14;
        move.Y=0;move.BeginAnimation(TranslateTransform.YProperty,Glide(from,0,animate.IsChecked==true?345:1));
        if(!returning && elapsed>0 && color)edges.Play(.86*intensity,elapsed);
        else if(!returning)Edges(.86);
        int delay=20;
        foreach(var part in new FrameworkElement[]{field,Get<StackPanel>("modes"),Get<StackPanel>("options")}){
            var offset=new TranslateTransform();
            part.RenderTransform=offset;
            part.BeginAnimation(UIElement.OpacityProperty,null);part.Opacity=1;
            if(animate.IsChecked!=true || returning)continue;
            offset.Y=5;
            offset.BeginAnimation(TranslateTransform.YProperty,Glide(5,0,215,delay));
            part.Opacity=0;part.BeginAnimation(UIElement.OpacityProperty,Ease(0,1,184,delay));
            delay+=40;
        }
        if(returning || compactDock || animate.IsChecked!=true)return;
        double w=compact+DockFixedWidth;
        var clip=new RectangleGeometry(new Rect(w*.35,0,w*.30,DockHeight),DockRadius,DockRadius);
        dock.Clip=clip;
        var open=new RectAnimationUsingKeyFrames();
        open.KeyFrames.Add(new DiscreteRectKeyFrame(clip.Rect,TimeSpan.Zero));
        open.KeyFrames.Add(new SplineRectKeyFrame(new Rect(0,0,w,DockHeight),TimeSpan.FromMilliseconds(300),new KeySpline(.31,0,.45,1)));
        open.KeyFrames.Add(new SplineRectKeyFrame(new Rect(-32,-32,w+64,DockHeight+64),TimeSpan.FromMilliseconds(376),new KeySpline(.33,0,.67,1)));
        open.Completed+=delegate{if(dock.Clip==clip)dock.Clip=null;};
        clip.BeginAnimation(RectangleGeometry.RectProperty,open);
    }
    void QuietBar(bool quiet,bool immediate=false){
        dock.CacheMode=quiet?frameCache:null;
        if(showing || !dock.IsHitTestVisible)return;
        var y=(TranslateTransform)dock.RenderTransform;
        if(immediate){
            dock.BeginAnimation(UIElement.OpacityProperty,null);
            y.BeginAnimation(TranslateTransform.YProperty,null);
            if(videoBar!=null && videoBar.Visibility==Visibility.Visible){
                videoBar.BeginAnimation(UIElement.OpacityProperty,null);
                videoBar.Opacity=quiet?.32:1;
            }
            dock.Opacity=quiet?.32:1;y.Y=quiet?-6:0;return;
        }
        dock.BeginAnimation(UIElement.OpacityProperty,Glide(dock.Opacity,quiet?.32:1,animate.IsChecked==true?124:1));
        y.BeginAnimation(TranslateTransform.YProperty,Glide(y.Y,quiet?-6:0,animate.IsChecked==true?153:1));
        if(videoBar!=null && videoBar.Visibility==Visibility.Visible)
            videoBar.BeginAnimation(UIElement.OpacityProperty,Glide(videoBar.Opacity,quiet?.32:1,animate.IsChecked==true?124:1));
    }
    void Escape(bool fresh=false){
        if(PrefsOpen && !closingPanel && !restoring){ExitPrefs();return;}
        if(!showing && !pending){CloseOverlay();return;}
        ++serial;
        StopCurtain();
        bool open=showing,stop=pending;
        bool move=animate.IsChecked==true && !fresh && !restoring && sheet.IsHitTestVisible;
        bool held=move && HoldPage();
        double dim=veil.Opacity;
        pending=showing=priming=homeReady=false;nav=primeNav=0;
        UpdateVideoBar();
        Get<Grid>("browserLayer").IsHitTestVisible=false;
        Get<Border>("offline").Visibility=Visibility.Collapsed;
        Btn("manual").Visibility=Visibility.Collapsed;
        ((TranslateTransform)Get<Border>("shine").RenderTransform).BeginAnimation(TranslateTransform.XProperty,null);
        input.IsReadOnly=false;
        bool interrupted=open && !sheet.IsHitTestVisible && !fresh && !restoring && animate.IsChecked==true;
        sheet.IsHitTestVisible=false;
        if(interrupted)FadeOpening();
        else{
            ResetMotion();
            if(held)RetreatPage(side,serial);
            else if(move)Retract(side);
            else Fade(sheet,sheet.Opacity,0,animate.IsChecked==true && !fresh && !restoring?94:1);
        }
        if(web!=null && web.Session!=null){
            web.Focusable=false;
            web.Session.Cancel();
            web.Session.IsMuted=true;
            if(stop)web.Session.Stop();
            if(held)web.IsEnabled=false;
            else web.Visibility=Visibility.Hidden;
            ClearPage(serial);
        }
        if(closingPanel)return;
        if(desktop)AfterSearch(fresh);
        if(open || !dock.IsHitTestVisible)EnterBar(true);
        veil.BeginAnimation(Brush.OpacityProperty,Glide(dim,.19,animate.IsChecked==true?160:1));
        input.Focus();input.SelectAll();
    }
    static bool Http(string s){
        Uri uri;return Uri.TryCreate(s,UriKind.Absolute,out uri) && (uri.Scheme=="http" || uri.Scheme=="https");
    }
    static string Destination(string s){
        s=s.Trim();return s.Length==0?Home:Home+"search?q="+Uri.EscapeDataString(s);
    }
    int generation;
    Task<BrowserSession> Engine(){
#if SCREEN_TEXT_TEST
        ++testEngineRequests;
        return Task.FromException<BrowserSession>(new InvalidOperationException("WebView disabled in gesture tests"));
#else
        return boot??(boot=Initialize(generation));
#endif
    }
    async void Prepare(bool preloadHome=true){
        int id=serial;
        var attempt=Engine();
        try{
            var core=await attempt;
            if(!preloadHome || translationWork!=null || privateMode || !primeHome || closed || serial!=id || pending || showing || boot!=attempt)return;
            priming=true;
            core.IsMuted=true;
            core.Navigate(Home);
        }catch{if(!closed && !pending && !showing && boot==attempt) Reset();}
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x,int y,int right,int bottom,int width,int height);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr handle,IntPtr rgn,bool redraw);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr gdi);
    Int32Rect? browserClip;
    int clipRadius;
    [DllImport("user32.dll",EntryPoint="WindowFromPoint")] static extern IntPtr SurfaceAt(System.Drawing.Point point);
    [DllImport("user32.dll",EntryPoint="GetAncestor")] static extern IntPtr RootOf(IntPtr hwnd,uint flags);
    double exposure;
    readonly System.Diagnostics.Stopwatch curtain=new System.Diagnostics.Stopwatch();
    bool ClipBrowser(Int32Rect box,int radius){
        if(web==null || web.Handle==IntPtr.Zero)return false;
        if(browserClip==box && clipRadius==radius)return true;
        IntPtr clip=CreateRoundRectRgn(box.X,box.Y,box.X+box.Width,box.Y+box.Height,radius,radius);
        if(clip==IntPtr.Zero)return false;
        if(SetWindowRgn(web.Handle,clip,true)==0){DeleteObject(clip);return false;}
        browserClip=box;clipRadius=radius;return true;
    }
    void StageWeb(){
        StopCurtain();
        exposure=0;
        web.IsEnabled=true;
        web.Visibility=ClipBrowser(new Int32Rect(),0)?Visibility.Visible:Visibility.Hidden;
    }
    void RoundWeb(){
        if(web==null || !web.IsVisible || !showing || !revealed)return;
        var scale=PresentationSource.FromVisual(host).CompositionTarget.TransformToDevice;
        var area=new Rect(0,0,web.ActualWidth,web.ActualHeight*exposure);
        // A child HWND does not inherit the WPF sheet clip or its opacity.
        if(sheet.Clip!=null){
            var frame=sheet.Clip.Bounds;
            var offset=page.TranslatePoint(new Point(),sheet);
            frame.Offset(-offset.X,-offset.Y);
            area.Intersect(frame);
        }
        if(area.IsEmpty || area.Width<1 || area.Height<1){ClipBrowser(new Int32Rect(),0);return;}
        var box=new Int32Rect((int)Math.Round(area.X*scale.M11),(int)Math.Round(area.Y*scale.M22),
            (int)Math.Round(area.Width*scale.M11)+1,(int)Math.Round(area.Height*scale.M22)+1);
        ClipBrowser(box,(int)Math.Round(44*scale.M11));
    }
    void ShowWeb(){
        if(!showing || !revealed || web==null || Get<Border>("offline").IsVisible)return;
        // The native child can paint ahead of a moving WPF clip. FinishOpen calls us again.
        if(!sheet.IsHitTestVisible)return;
        web.Visibility=Visibility.Visible;
        if(!curtain.IsRunning && exposure<1){
            if(animate.IsChecked==true)StartCurtain();
            else{exposure=1;RoundWeb();}
        }
        web.Focusable=true;web.FocusPage();
    }
    void StartCurtain(){
        curtain.Restart();
        CompositionTarget.Rendering+=RevealPage;
    }
    void StopCurtain(){
        if(!curtain.IsRunning)return;
        CompositionTarget.Rendering-=RevealPage;
        curtain.Stop();
    }
    void RevealPage(object sender,EventArgs e){
        if(closed || web==null || !web.IsVisible || !revealed){StopCurtain();return;}
        exposure=Blend(curtain.Elapsed.TotalMilliseconds,0,134);
        RoundWeb();
        if(exposure>=1)StopCurtain();
    }
    void Reset(){
        StopCurtain();browserClip=null;
        generation++;
        if(web!=null){Get<Grid>("browserLayer").Children.Remove(web);web.Dispose();web=null;}
        boot=null;preload.IsEnabled=true;
        priming=homeReady=false;primeNav=0;
    }
    static bool profileStarted;
    static void StartSearchProfile(){
        if(profileStarted)return;
        profileStarted=true;
        // Let the CLR compile previously used WebView2 methods while the browser starts.
        var folder=Path.GetDirectoryName(settingsFile);
        if(!Directory.Exists(folder))return;
        try{
            System.Runtime.ProfileOptimization.SetProfileRoot(folder);
            System.Runtime.ProfileOptimization.StartProfile("Search.jit");
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(NotSupportedException){}
    }
    async Task<BrowserSession> Initialize(int stamp){
#if LOAD
        starts++;initAt=At;
#endif
        preload.IsEnabled=false;
        // Let WPF submit the first character, then start the controller even during continuous input.
        await Dispatcher.Yield(DispatcherPriority.Loaded);
        if(closed || stamp!=generation || privateMode)throw new OperationCanceledException();
        return await CreateBrowser(stamp);
    }
    async Task<BrowserSession> CreateBrowser(int stamp){
#if BROWSER_TEST
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TestBrowser");
#else
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Krusofiya","CircleSnip",
#if PREVIEW || LOAD
        "LocalCheck"
#else
        "Google"
#endif
        );
#endif
        var view=new BrowserHost{Visibility=Visibility.Hidden,Focusable=false};
        view.SizeChanged+=delegate{RoundWeb();};
        web=view;Get<Grid>("browserLayer").Children.Add(view);
        await view.Start(this,path);
        if(closed || web!=view || stamp!=generation || privateMode)throw new OperationCanceledException();
        StageWeb();
#if LOAD
        readyAt=At;
#endif
        return view.Session;
    }
    void NavigationStarted(ulong id,bool preloadHome){
        if(preloadHome){
            primeNav=id;
#if RECORD && !STEP
            primeStarted=timeline.ElapsedMilliseconds;
#endif
#if LOAD
            homeAt=At;
#endif
        }else{
            nav=id;
#if RECORD && !STEP
            if(queryStarted<0)queryStarted=timeline.ElapsedMilliseconds;
#endif
#if LOAD
            if(searchAt==0)searchAt=At;
#endif
        }
    }
    void UpdateLocation(string url){
        if(!showing || !Http(url))return;
        var u=new Uri(url);
        title.Text=expected==GoogleLens.Upload && GoogleLens.IsResult(url)?Ui.T("Google Объектив"):(u.Scheme=="https" && u.IdnHost=="www.google.com")?Ui.T("Поиск"):u.GetLeftPart(UriPartial.Authority);
    }
    void UpdateHistory(bool can){
        if(!showing)return;
        bool hasBack=!firstPage && can;
        back.Visibility=hasBack?Visibility.Visible:Visibility.Collapsed;
        Get<FrameworkElement>("symbol").Visibility=hasBack?Visibility.Collapsed:Visibility.Visible;
    }
    void Completed(ulong id,bool success,int status,CoreWebView2WebErrorStatus error,string url){
        if(id==primeNav && priming){
            homeReady=success && url==Home;
#if LOAD
            if(homeReady)homeDone=At;
#endif
            return;
        }
        if(error!=CoreWebView2WebErrorStatus.OperationCanceled){
            if(id==nav && showing && desktop && expected==GoogleLens.Upload &&
               (!success || status==404 || status>=500))
                OfferManual();
            Open(id);
            if(!success && id==nav && showing){
                RevealWeb(serial);
                web.Visibility=Visibility.Hidden;
                Get<Border>("offline").Visibility=Visibility.Visible;
                Btn("retry").Focus();
            }
        }
    }
    async void Submit(){
        await Search(Destination(input.Text),null);
    }
    async Task Search(string url,byte[] png){
        if(pending || showing || closed || closingPanel)return;
        if(privateMode){Notice(Ui.T("В локальном режиме сеть отключена"));return;}
#if SCREEN_TEXT_TEST
        if(testNavigation==null)throw new InvalidOperationException("Test requires a navigation sink");
        await testNavigation(url,png);return;
#else
        CancelTranslation();
        if(desktop)BeforeSearch();
        int id=++serial;
        expected=url;
        bool reuse=expected==Home && homeReady;
        priming=false;nav=0;
        pending=firstPage=true;
        UpdateVideoBar();
        title.Text=Ui.T("Поиск");
        back.Visibility=Visibility.Collapsed;
        Get<FrameworkElement>("symbol").Visibility=Visibility.Visible;
        ClosePrefs();
        Gather(id);
        try{
            var core=await Engine();
            if(closed || serial!=id)return;
            StageWeb();
            core.IsMuted=false;
            nav=0;
#if LOAD
            navigateAt=At;
#endif
            if(reuse && core.Source==Home){
                core.UseHome(primeNav);nav=primeNav;Open(nav);RevealWeb(id);
            } else core.Navigate(expected,png);
        }catch(Exception e){
            if(closed || serial!=id)return;
            Reset();Escape();
#if PREVIEW
            error=e.ToString();
#elif LOAD
            failure=e.Message;
#else
            MessageBox.Show(host,e.Message,Ui.T("Не удалось открыть Google"));
#endif
        }
#endif
    }
    void Open(ulong id){
        if(id!=nav || nav==0 || !pending || closed || loaded)return;
        loaded=true;
        if(showing)pending=false;
#if LOAD
        revealAt=At;
#endif
        if(!checkingPaint && !revealed)PreviewContent(serial,id);
    }
}
