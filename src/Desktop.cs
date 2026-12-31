using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

sealed partial class Motion {
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("dwmapi.dll",EntryPoint="DwmFlush")] static extern int FlushDesktop();
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
#if UPDATE_WINDOW_TEST
    static readonly string settingsFile=Path.Combine(Path.GetTempPath(),"ScreenPick-Window-"+Guid.NewGuid().ToString("N"),"settings.ini");
#elif PREFERENCES_TEST
    static readonly string settingsFile=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"prefs-settings.ini");
#else
    static readonly string settingsFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Krusofiya","CircleSnip","settings.ini");
#endif
    Hotkeys keys;
    bool desktop,localSession,settingText,quiet,shiftReady,color=true,side,restoring,fromShortcut;
    bool searchLeft;
    double intensity=1.15;
    string activationKey;
    string theme {get{return Shots.Theme;}set{Shots.Theme=value;}}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    static void DisableWindowTransition(IntPtr window){
        const int transitionsForcedDisabled=3;
        int on=1;
        DwmSetWindowAttribute(window,transitionsForcedDisabled,ref on,sizeof(int));
    }
    bool offline,checkLetters,captureInterface;
    ShortcutMap shortcuts=new ShortcutMap();
    bool snipKeys {get{return shortcuts.Enabled;}set{shortcuts.Enabled=value;}}
    string shortcut {get{return shortcuts.Keys[ShortcutMap.Extra];}set{shortcuts.Keys[ShortcutMap.Extra]=value;}}
    string activationGesture;
    Action<string> shortcutHandler;
    bool lightTheme,contrastTheme;
    void ReadTheme(){SetTheme(Shots.LightTheme);}
    void SetTheme(bool light){
        bool high=SystemParameters.HighContrast;
        if(lightTheme==light && contrastTheme==high)return;
        lightTheme=light;contrastTheme=high;
        surface.glass=Palette(host,light,high);
        field.Background=new SolidColorBrush(light?Color.FromArgb(22,28,86,120):Color.FromArgb(34,255,255,255)){Opacity=.04};
    }
    System.Collections.Generic.HashSet<string> localApps=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string sourceApp="";
    bool appliedPrivateMode;
    bool privateMode {get{return offline || localSession || localApps.Contains(sourceApp);}set{localSession=value;}}
    void ApplyPrivacy(){
        bool localOnly=privateMode;
        bool changed=appliedPrivateMode!=localOnly;
        appliedPrivateMode=localOnly;
        UpdateTranslationHint();
        if(localOnly){
            recentTranslations=null;
            RememberScreen(null);
            translationRead=null;
            bool translating=translateScreenRequested || translationWork!=null;
            InvalidateGesture();translateScreenRequested=false;
            if(dragging)ClearSelection();
            CancelTranslation();++serial;Reset();
            if(translating && frozen!=null && !closingPanel){
                translationStatus=Ui.T("Перевод остановлен в локальном режиме");
                if(translatedLines==null)RefreshTranslationPanel(pendingTranslationLanguage??lang);
                else PaintTranslation(translatedLanguage);
            }
        }
        if(changed || translationSetup)RefreshTranslationChoice();
        if(changed && modifying && photo && !dragging && !closingPanel && !showing)EditRegion(confirmBox);
        preload.IsEnabled=!localOnly && boot==null;
    }
    static string ApplicationName(IntPtr window){
        try{
            int pid;GetWindowThreadProcessId(window,out pid);
            using(var process=System.Diagnostics.Process.GetProcessById(pid))return process.ProcessName;
        }catch(ArgumentException){}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        return "";
    }
    void SetApplication(IntPtr window){
        string app=ApplicationName(window);
        if(sourceApp!=app){
            recentTranslations=null;
            RememberScreen(null);
        }
        sourceApp=app;
        Shots.SourceApp=sourceApp;
        ApplyPrivacy();
    }
    string lang=System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName=="ru"?"ru":"en";
    int editDelay=300;
    string mode="frame";
    IntPtr previous;
    int version;
    void Setup(Hotkeys sessionKeys=null,Action<string> sessionAction=null,bool deferInput=false){
        host.ShowInTaskbar=false;host.Topmost=true;
        keys=sessionKeys??new Hotkeys(host,delegate{ActivateKey(keys.Active);});
        var handle=new WindowInteropHelper(host).Handle;
        DisableWindowTransition(handle);
        host.Closed+=delegate {Application.Current.Shutdown();};
        InitGestures();
        ShowUpdateBadge();
        if(!deferInput)SetupInput(sessionAction);
    }
    void SetupInput(Action<string> sessionAction){
        keys.StopEarlyHook();
        var handle=new WindowInteropHelper(host).Handle;
        keys.Cancel=delegate{
            if(!host.IsVisible || PrefsOpen || showing || pending || frozen==null)return false;
            if(closingPanel || !host.ShowActivated || !host.IsEnabled)return false;
            var foreground=GetForegroundWindow();
            if(foreground!=handle && RootOf(foreground,3)==handle)return false;
            int stamp=version;
            host.Dispatcher.BeginInvoke((Action)delegate{
                if(!closed && version==stamp && host.IsVisible && !PrefsOpen && !showing && !pending)CloseOverlay();
            },DispatcherPriority.Input);
            return true;
        };
#if !PREVIEW && !LOAD
        SetSnipKeys(snipKeys,sessionAction);
#endif
    }
    void ActivateKey(string chord){
        if(installingUpdate)return;
        StartKey(chord);
    }
    void StartKey(string chord){
        if(TryPrintDesktop(chord,animate.IsChecked==true,localSession,localApps,this))return;
        activationGesture=shortcuts.Gesture(chord);
        activationKey=chord=="extra" || chord=="second"?"Win+Shift+S":chord;fromShortcut=true;
        try{if(chord=="Win+Shift+R" && Recording)StopRecording();else Capture();}
        finally{activationGesture=activationKey=null;fromShortcut=false;}
    }
    void SetSnipKeys(bool enabled,Action<string> sessionAction=null){
        shortcuts.Enabled=enabled;
        shortcutHandler=sessionAction??ActivateKey;
        keys.VideoKey=Recording || RegionVideo.Available();
        keys.Configure(shortcuts,shortcutHandler);
    }
    bool ApplyShortcuts(ShortcutMap next){
        if(keys==null || !keys.Configure(next,shortcutHandler,false,true))return false;
        shortcuts=next;
        Persist();
        return true;
    }
    void Quit(){if(!closed)host.Close();}
    static string[] ReadSettings(){
        for(int attempt=0;;attempt++){
            try{return File.ReadAllLines(settingsFile);}
            catch(FileNotFoundException){return new string[0];}
            catch(DirectoryNotFoundException){return new string[0];}
            catch(UnauthorizedAccessException){return null;}
            catch(IOException){
                if(attempt==2)return null;
                Thread.Sleep(30);
            }
        }
    }
    static bool ReadShotPresentation(string[] lines,bool animateDefault){
        bool animateShots=animateDefault;
        foreach(var row in lines){
            if(row.StartsWith("anim=",StringComparison.Ordinal))animateShots=row=="anim=1";
            if(row.StartsWith("copy=",StringComparison.Ordinal))Shots.SaveCopy=row=="copy=1";
            int value;
            if(row.StartsWith("corner=",StringComparison.Ordinal) && int.TryParse(row.Substring(7),out value) && value>=0 && value<4)
                Shots.Corner=value;
            if(row.StartsWith("previewMs=",StringComparison.Ordinal) && int.TryParse(row.Substring(10),out value))
                Shots.PreviewMs=Math.Max(0,Math.Min(10000,value));
        }
        return animateShots;
    }
    void LoadSettings(string[] lines=null,bool outputLoaded=false){
        try{
            if(lines==null)lines=ReadSettings();
            if(lines==null || lines.Length==0){
                if(!outputLoaded)Shots.Animate=animate.IsChecked==true;
                return;
            }
            shortcuts=ShortcutMap.Read(lines);
            localApps=ReadShotOptions(lines,out quiet,out editorFirst,!outputLoaded);
            animate.IsChecked=Shots.Animate;
            captureInterface=Array.IndexOf(lines,"captureInterface=1")>=0;
            bool legacyVideoFolder=Array.IndexOf(lines,"videoFolderVersion=2")<0;
            foreach(string row in lines){
                var pair=row.Split(new[]{'='},2);
                if(pair.Length!=2)continue;
                string value=pair[1];bool on=value=="1";
                switch(pair[0]){
                    case "warm":preload.IsChecked=on;break;
                    case "color":color=on;break;
                    case "searchLeft":searchLeft=on;break;
                    case "offline":offline=on;break;
                    case "checkLetters":checkLetters=on;break;
                    case "googleTranslation":useGoogleTranslation=on;break;
                    case "updates":automaticUpdates=on;break;
                    case "guideVisits":guideVisits=value=="2"?2:value=="1"?1:0;break;
                    case "skipUpdate":skippedVersion=value;break;
                    case "light":int power;if(int.TryParse(value,out power))intensity=Math.Max(.15,Math.Min(1.15,power/100.0));break;
                    case "lang":lang=value=="en"?"en":"ru";break;
                    case "videoFps":videoFps=value=="30"?30:60;break;
                    case "videoNvenc":videoNvenc=on;break;
                    case "recordCursor":recordCursor=on;break;
                    case "soundSystem":soundSystem=on;break;
                    case "soundMic":soundMic=on;break;
                    case "videoFolder":if(Path.IsPathRooted(value))videoFolder=ReadVideoFolder(value,legacyVideoFolder);break;
                    case "delay":int d;if(int.TryParse(value,out d))editDelay=Math.Max(100,Math.Min(1500,d));break;
                }
            }
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static string Flag(bool value){return value?"1":"0";}
    void Persist(){
        if(!desktop)return;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile));
            var lines=new System.Collections.Generic.List<string>{"guide=1","offline="+Flag(offline),"theme="+theme,"corner="+Shots.Corner,"anim="+Flag(animate.IsChecked==true),
                "searchLeft="+Flag(searchLeft),"warm="+Flag(preload.IsChecked==true),"quiet="+Flag(quiet),"color="+Flag(color),"light="+(int)Math.Round(intensity*100),
                "lang="+lang,"folder="+Shots.Folder,"copy="+Flag(Shots.SaveCopy),
                "editorFirst="+Flag(editorFirst),"previewMs="+Shots.PreviewMs,
                "videoFps="+videoFps,"videoNvenc="+Flag(videoNvenc),"recordCursor="+Flag(recordCursor),"soundSystem="+Flag(soundSystem),
                "soundMic="+Flag(soundMic),"videoFolder="+videoFolder,"videoFolderVersion=2",
                "sort="+Flag(Shots.SortByApp),"clip="+Flag(Shots.ClipboardOnly),"delay="+editDelay};
            shortcuts.Save(lines);
            if(checkLetters)lines.Add("checkLetters=1");
            if(useGoogleTranslation.HasValue)lines.Add("googleTranslation="+Flag(useGoogleTranslation.Value));
            if(captureInterface)lines.Add("captureInterface=1");
            if(!automaticUpdates)lines.Add("updates=0");
            if(guideVisits>0)lines.Add("guideVisits="+guideVisits);
            if(Updates.ParseVersion(skippedVersion)!=null)lines.Add("skipUpdate="+skippedVersion);
            foreach(string app in localApps)lines.Add("localApp="+app);
            // Keep the last complete profile if a write fails, e.g. on a full disk.
            string temp=settingsFile+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllLines(temp,lines);
                if(File.Exists(settingsFile))File.Replace(temp,settingsFile,null);
                else File.Move(temp,settingsFile);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            SetSaveWarning(false);
        }catch(Exception){SetSaveWarning(true);}
    }
    static Button ActionButton(string caption,Action run,bool primary=false){
        var button=new Button{Width=double.NaN,Height=36,FontSize=14,FontWeight=FontWeights.SemiBold,
            Margin=new Thickness(3,2,3,2),MinWidth=48,Background=Brushes.Transparent};
        button.Content=new TextBlock{Text=caption,Margin=new Thickness(12,0,12,1),VerticalAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(button,caption);
        if(primary)button.Tag="primary";
        button.SetResourceReference(Control.BackgroundProperty,"Highlight");
        button.Click+=delegate{run();};
        return button;
    }
    static TextBlock Label(string value){
        return new TextBlock{Text=value,FontSize=14,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(10,7,10,7)};
    }
    void SelectMode(string name,bool newFrame=false){
        mode=name;
        foreach(string other in new[]{"frame","video","lens","type","translate"})Btn(other).Tag=other==name?"active":null;
        if(!desktop)return;
        if(newFrame && videoBar!=null){videoBar.Visibility=Visibility.Collapsed;videoBar.IsHitTestVisible=true;}
        ClearSelection();input.Focus();
        // A direct video capture needs no words. Start on the same frame if the user switches tools.
        if(mode!="video" && frozen!=null && (newFrame || recognition==null))
            StartRecognition(newFrame && fromShortcut && activationKey=="Win+Shift+S" && animate.IsChecked==true);
        translateScreenRequested=mode=="translate";
        if(translateScreenRequested && UseLocalTranslation && recognition!=null && !recognition.IsCompleted)
            translator.Warm(lang);
        if(mode=="type" || translateScreenRequested)ShowWords();
        if(mode=="video" && !RegionVideo.Available())VideoHelp();
        UpdateVideoBar();
    }
    [DllImport("user32.dll",EntryPoint="GetDC")] static extern IntPtr ScreenDC(IntPtr window);
    [DllImport("user32.dll",EntryPoint="ReleaseDC")] static extern int ReturnDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr item);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,int[] info,int usage,out IntPtr bits,IntPtr section,int offset);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest,int dx,int dy,int w,int h,IntPtr src,int x,int y,int operation);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    internal sealed class Dib:IDisposable {
        internal readonly IntPtr DC,Data;
        readonly IntPtr map,old;
        internal Dib(int w,int h,bool topDown=true,IntPtr section=default(IntPtr)){
            DC=CreateCompatibleDC(IntPtr.Zero);
            map=CreateDIBSection(DC,new[]{40,w,topDown?-h:h,32<<16|1,0,0,0,0,0,0},0,out Data,section,0);
            old=SelectObject(DC,map);
            if(old==IntPtr.Zero || Data==IntPtr.Zero){Dispose();throw new InvalidOperationException(Ui.T("Недостаточно ресурсов для кадра"));}
        }
        internal void Copy(Drawing.Rectangle bounds,bool layered=false){
            const int SourceCopy=0xCC0020,CaptureBlt=0x40000000;
            var screen=ScreenDC(IntPtr.Zero);
            try{
                if(screen==IntPtr.Zero || !BitBlt(DC,0,0,bounds.Width,bounds.Height,screen,bounds.X,bounds.Y,
                    SourceCopy|(layered?CaptureBlt:0)) || !GdiFlush())
                    throw new InvalidOperationException(Ui.T("Не удалось получить кадр с дисплея"));
            }finally{if(screen!=IntPtr.Zero)ReturnDC(IntPtr.Zero,screen);}
        }
        public void Dispose(){
            if(old!=IntPtr.Zero)SelectObject(DC,old);
            if(map!=IntPtr.Zero)DeleteObject(map);
            if(DC!=IntPtr.Zero)DeleteDC(DC);
        }
    }
    static BitmapSource Grab(Drawing.Rectangle bounds,bool flash=false,bool layered=false){
        int w=bounds.Width,h=bounds.Height;
        using(var raw=new Dib(w,h)){
            raw.Copy(bounds,layered);
            if(flash)ScreenFlash.Start(bounds);
            var frame=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,raw.Data,checked(w*h*4),w*4);
            frame.Freeze();return frame;
        }
    }
    [DllImport("user32.dll",EntryPoint="GetAsyncKeyState")] static extern short ButtonState(int code);
    BitmapSource earlyFrame;
    bool earlyButtonFree;
    void Capture(){
        if(closed || installingUpdate)return;
        double began=Immediate.Now;
        if(ScreenFlash.Stop())FlushDesktop();
        bool snapshot=fromShortcut && activationKey!="Win+Shift+R" && activationKey!="Win+Shift+T";
        bool quick=snapshot && (earlyFrame!=null?earlyButtonFree:!MouseButtonDown(1));
        var initial=earlyFrame;earlyFrame=null;
        var bounds=Forms.SystemInformation.VirtualScreen;
        var cursor=initial==null?Forms.Cursor.Position:earlyCursor??Forms.Cursor.Position;
        earlyCursor=null;
        bool include=captureInterface && snapshot && initial==null && (host.IsVisible || PrefsOpen || Shots.PopupVisible);
        bool reuse=include && host.IsVisible;
        var oldPanel=reuse?PanelArea:Rect.Empty;
        double nextTop=reuse && dock.Opacity>0?dock.Margin.Top+dock.ActualHeight+12:0;
        try{
            if(Recording){recordingBar.Hide();FlushDesktop();}
            // Flatten the visible UI before clearing it. Keep just one interactive overlay.
            if(include)initial=Grab(bounds,layered:true);
            if(PrefsOpen){ClosePrefs();if(!include)FlushDesktop();}
            if(host.IsVisible){
                Dismiss(reuseHost:reuse,restorePin:false);
                if(!reuse)FlushDesktop();
            }
            if(!reuse){
                if(initial==null || include)previous=GetForegroundWindow();
                SetApplication(previous);
            }
            if(Shots.Hide() && !include)FlushDesktop();
            ReadTheme();
#if LOAD
            grabStart=At;
#endif
            var frame=initial??Grab(bounds);
#if LOAD
            grabEnd=At;
#endif
            var hwnd=new WindowInteropHelper(host).Handle;
            SetWindowPos(hwnd,IntPtr.Zero,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x14);
            var matrix=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
            host.Width=bounds.Width*matrix.M11;host.Height=bounds.Height*matrix.M22;
            LayoutDisplays(bounds,Displays(bounds),cursor);wide=false;
            if(nextTop>0 && oldPanel==PanelArea && nextTop+dock.ActualHeight+72<PanelArea.Bottom)
                dock.Margin=PanelMargin(0,nextTop-PanelArea.Top);
            StartFrame(frame,include);
            if(activationKey=="Win+Shift+T")SelectMode("type");
            if(host.ShowActivated)EnterBar(false,(int)Math.Min(68,Immediate.Now-began+27));
            else if(fastEntry){
                dock.IsHitTestVisible=true;
                dock.Opacity=1;
            }else needsBar=true;
            host.Show();
            if(!host.ShowActivated)return;
            FocusCapture(hwnd);
            if(quick && !dragging && MouseButtonDown(1) && GetForegroundWindow()==hwnd){
                var pos=Forms.Cursor.Position;
                var point=host.PointFromScreen(new Point(pos.X,pos.Y));
                if(bounds.Contains(pos) && !new Rect(dock.TranslatePoint(new Point(),host),dock.RenderSize).Contains(point))
                    BeginDrag(MouseButton.Left,point,false);
            }
        }catch(Exception ex){Shots.Status(Ui.T("Захват недоступен"),ex.Message);}
        finally{
            if(Recording)recordingBar.Show();
            else RestorePinnedIfIdle();
        }
    }
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from,uint to,bool attach);

    // A shortcut observed by the hook does not grant foreground rights like WM_HOTKEY.
    static void ActivateCapture(IntPtr hwnd,IntPtr source){
        var active=GetForegroundWindow();
        if(active==hwnd || (active!=source && active!=IntPtr.Zero))return;
        if(SetForegroundWindow(hwnd))return;
        if(source==IntPtr.Zero || GetForegroundWindow()!=source || IsHungAppWindow(source))return;
        int pid;
        uint own=GetCurrentThreadId(),other=GetWindowThreadProcessId(source,out pid);
        if(other==0 || own==other || !AttachThreadInput(own,other,true))return;
        try{if(GetForegroundWindow()==source)SetForegroundWindow(hwnd);}
        finally{AttachThreadInput(own,other,false);}
    }
    void FocusCapture(IntPtr hwnd,IntPtr cover=default(IntPtr),bool raise=true){
        if(raise)SetWindowPos(hwnd,new IntPtr(-1),0,0,0,0,0x13);
        var source=cover!=IntPtr.Zero && GetForegroundWindow()==cover?cover:previous;
        ActivateCapture(hwnd,source);
        if(!fastEntry && needsBar){needsBar=false;EnterBar();}
        input.Focus();Keyboard.Focus(input);
        if(GetForegroundWindow()!=hwnd){
            int stamp=version;
            host.Dispatcher.BeginInvoke(DispatcherPriority.Background,(Action)delegate{
                if(closed || stamp!=version || !host.IsVisible || PrefsOpen || closingPanel || showing || pending)return;
                if(source!=IntPtr.Zero && GetForegroundWindow()==source){
                    ActivateCapture(hwnd,source);Keyboard.Focus(input);
                }
            });
        }
    }
    double firstLight;
    bool closingPanel,fastEntry,needsBar;
    const int ExitMs=330,ExitRise=13,ExitFadeLead=20;
    async void CloseOverlay(){
        if(closingPanel)return;
        if(!desktop || animate.IsChecked!=true || !SystemParameters.ClientAreaAnimation || dragging || !host.IsVisible){Dismiss();return;}
        int stamp=version;
        closingPanel=true;
        InvalidateGesture();translateScreenRequested=false;CancelTranslation();CancelRecognition();
        if(!showing && !pending && freeze!=null && freeze.Opacity>=1)LiveBackdrop(false);
        int duration=showing?ReturnMs+48:ExitMs;
        if(PrefsOpen)ExitPrefs(duration);
        if(showing || pending)Escape();
        dock.IsHitTestVisible=false;
        if(videoBar!=null && videoBar.Visibility==Visibility.Visible){
            videoBar.IsHitTestVisible=false;
            Fade(videoBar,videoBar.Opacity,0,duration-ExitFadeLead);
        }
        edges.FadeOut(ExitMs);
        var slide=(TranslateTransform)dock.RenderTransform;
        slide.BeginAnimation(TranslateTransform.YProperty,Ease(slide.Y,-ExitRise,duration));
        Fade(dock,dock.Opacity,0,duration-ExitFadeLead);
        Dim(0,duration);
        await Task.Delay(duration);
        if(!closed && version==stamp && closingPanel)Dismiss();
    }
    void RestorePinnedIfIdle(){
        if(!closed && !Recording && !host.IsVisible)Shots.RestorePinned();
    }
    void Dismiss(bool restoreFocus=true,bool keepSettings=false,bool reuseHost=false,bool restorePin=true){
        closingPanel=false;fastEntry=false;needsBar=false;
        CancelRecognition();
        if(!desktop){host.Close();return;}
        if(showing || pending){
            restoring=true;Escape();restoring=false;
        }
        ++version;
        if(keepSettings && preferences!=null){
            preferences.Owner=null;
            preferences.ShowInTaskbar=true;
        }else ClosePrefs();
        restoreFocus=!reuseHost && restoreFocus && (host.IsActive || GetForegroundWindow()==previous);
        StopFlow();edges.Stop();
        if(!reuseHost)host.Hide();
        if(restoreFocus && previous!=IntPtr.Zero)SetForegroundWindow(previous);
#if LOAD
        if(GetForegroundWindow()==previous)restoredAt=At;
#endif
        if(videoBar!=null){videoBar.Visibility=Visibility.Collapsed;videoBar.IsHitTestVisible=true;videoBar.BeginAnimation(UIElement.OpacityProperty,null);videoBar.Opacity=1;}
        ClearSelection();
        frozen=null;still.Source=null;words=new System.Collections.Generic.List<OcrWord>();recognition=null;
        displayRecognition=null;ocrDemand=null;publishedDisplays.Clear();
        LiveBackdrop(false);
        input.Clear();side=false;
        field.BeginAnimation(FrameworkElement.WidthProperty,null);field.Width=compact;target=compact;
        if(!pending && boot!=null && !boot.IsCompleted)++serial;
        if(priming){priming=false;homeReady=false;if(web!=null && web.Session!=null)web.Session.Stop();}
        if(restorePin)RestorePinnedIfIdle();
    }
}
