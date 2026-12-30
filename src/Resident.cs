using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

sealed partial class Motion {
#if PREFERENCES_TEST
    const string Wake=@"Local\Krusofiya.ScreenPick.Test.Activate";
    const string SettingsSignal=@"Local\Krusofiya.ScreenPick.Test.Settings";
    const string VideoSignal=@"Local\Krusofiya.ScreenPick.Test.Video";
#else
    const string Wake=@"Local\Krusofiya.CircleSnip.Activate";
    const string SettingsSignal=@"Local\Krusofiya.ScreenPick.Settings";
    const string VideoSignal=@"Local\Krusofiya.ScreenPick.Video";
#endif
    const string SetupSignal=SettingsSignal+".Setup";
    const int SleepNormal=41,SleepLocal=42;

    static HashSet<string> ReadShotOptions(string[] lines){
        bool quiet,editor;
        return ReadShotOptions(lines,out quiet,out editor);
    }
    static HashSet<string> ReadShotOptions(string[] lines,out bool quiet,out bool editor,bool applyOutput=true){
        var apps=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string appearance="system";
        quiet=editor=false;
        if(applyOutput){Shots.Folder=null;Shots.ClipboardOnly=Shots.SortByApp=false;}
        foreach(string line in lines){
            if(line.StartsWith("quiet=",StringComparison.Ordinal))quiet=line=="quiet=1";
            if(line.StartsWith("editorFirst=",StringComparison.Ordinal))editor=line=="editorFirst=1";
            if(line.StartsWith("localApp=",StringComparison.Ordinal) && line.Length>9)apps.Add(line.Substring(9));
            if(!applyOutput)continue;
            if(line.StartsWith("theme=",StringComparison.Ordinal))appearance=line.Substring(6);
            if(line.StartsWith("clip=",StringComparison.Ordinal))Shots.ClipboardOnly=line=="clip=1";
            if(line.StartsWith("sort=",StringComparison.Ordinal))Shots.SortByApp=line=="sort=1";
            if(line.StartsWith("folder=",StringComparison.Ordinal)){
                string path=line.Substring(7);
                if(path.IndexOfAny(Path.GetInvalidPathChars())<0 && Path.IsPathRooted(path))Shots.Folder=path;
            }
        }
        if(applyOutput){
            Shots.Animate=ReadShotPresentation(lines,SystemParameters.ClientAreaAnimation);
            Shots.Theme=appearance;
        }
        return apps;
    }
    static RegisteredWaitHandle Listen(EventWaitHandle wake,Action action){
        var dispatcher=Dispatcher.CurrentDispatcher;
        return ThreadPool.RegisterWaitForSingleObject(wake,delegate{dispatcher.BeginInvoke(action);},null,Timeout.Infinite,false);
    }
    static bool CanExitForSetup(Motion ui){
        if(Shots.Busy || Shots.PopupVisible)return false;
        if(ui!=null && (ui.host.IsVisible || ui.translationDownload!=null || ui.applyingUpdate ||
            ui.installingUpdate || ui.Recording || ui.PrefsOpen && !ui.preferences.IsEnabled))return false;
        var app=Application.Current;
        if(app!=null)foreach(Window window in app.Windows)
            if(ui==null || window!=ui.host && window!=ui.preferences)return false;
        return true;
    }

    static string updateCache {get{return Path.ChangeExtension(settingsFile,"updates");}}
    static void CheckForUpdates(object unused){
        try{
            if(!Updates.Due(settingsFile,updateCache) || !DefaultCapture.Installed())return;
            var check=Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath,"--check-updates"){
                UseShellExecute=false,CreateNoWindow=true});
            if(check!=null)check.Dispose();
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.ComponentModel.Win32Exception){}
    }
    static bool NeedsGuide(){
        var settings=ReadSettings();
        return settings!=null && Array.IndexOf(settings,"guide=1")<0;
    }
    // One resident process owns the shortcuts, the UI exits after the last window and write.
    static void RunDesktop(string[] args){
        if(args.Length>=2 && args[0]=="--session"){
            EventWaitHandle existing;
            if(EventWaitHandle.TryOpenExisting(Wake,out existing)){
                using(existing)RunSession(existing,args,args[1]);
                return;
            }
        }
        bool owner,newSettings;
        string clip=null;
        if(args.Length>0 && args[0]=="--screenclip"){
            clip=DefaultCapture.ActionFor(args);
            if(clip==null)return;
            args=new string[0];
        }
        bool resume=args.Length==1 && args[0].StartsWith("--updated=",StringComparison.Ordinal);
        bool prefs=resume || Array.IndexOf(args,"--settings")>=0;
        bool install=Array.IndexOf(args,"--install")>=0;
        using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,Wake,out owner))
        using(var videoWake=new EventWaitHandle(false,EventResetMode.AutoReset,VideoSignal))
        using(var settingsWake=new EventWaitHandle(false,EventResetMode.AutoReset,SettingsSignal,out newSettings)){
            if(!owner){
                if(install)Forms.MessageBox.Show("ScreenPick уже запущен. Откройте настройки и нажмите Ctrl+Q, затем запустите ScreenPick из меню «Пуск».","Krusofiya ScreenPick");
                else if(clip=="video")videoWake.Set();
                else if(prefs){
                    if(newSettings)Forms.MessageBox.Show("Сначала закройте CircleSnip через настройки.","Krusofiya ScreenPick");
                    else settingsWake.Set();
                }else if(Array.IndexOf(args,"--background")<0 && Array.IndexOf(args,"--tray")<0)wake.Set();
                return;
            }
#if WARM_TEST
            if(Array.IndexOf(args,"--warm")>=0){RunSession(wake,args,"warm");return;}
#endif
            bool background=Array.IndexOf(args,"--tray")>=0 || Array.IndexOf(args,"--background")>=0;
            bool updated=resume && args[0]=="--updated="+Updates.Current && DefaultCapture.Installed();
            string initial=updated?"updated":prefs?"settings":!background && NeedsGuide()?"welcome":clip??"capture";
            bool local=false;
            string flags=(Array.IndexOf(args,"--enter")>=0?" --enter":"")+(Array.IndexOf(args,"--engine")>=0?" --engine":"");
            using(var timer=new System.Threading.Timer(CheckForUpdates,null,2500,3600000))
            while(true){
                string options=flags+(local?" --local":"");
                using(var child=background?WaitForShortcut(wake,settingsWake,videoWake,options,local):StartSession(initial,options,false)){
                    if(child==null)return;
                    child.WaitForExit();
                    if(child.ExitCode!=SleepNormal && child.ExitCode!=SleepLocal){
                        Environment.ExitCode=child.ExitCode;
                        return;
                    }
                    local=child.ExitCode==SleepLocal;
                }
                background=true;
            }
        }
    }

    static Process StartSession(string action,string options,bool immediate){
        return Process.Start(new ProcessStartInfo(Forms.Application.ExecutablePath,
            "--session "+action+options+(immediate?" --frame":"")){UseShellExecute=false,
            RedirectStandardInput=immediate,RedirectStandardOutput=immediate,CreateNoWindow=true});
    }
    static string[] ReadShortcutSettings(WaitHandle[] signals,out int request){
        request=WaitHandle.WaitTimeout;
        // Only a locked profile needs retries. Missing files already return an empty profile.
        int delay=250;
        string[] settings;
        while((settings=ReadSettings())==null){
            request=WaitHandle.WaitAny(signals,delay);
            if(request!=WaitHandle.WaitTimeout)return null;
            delay=Math.Min(30000,delay*4);
        }
        return settings;
    }
    static Process WaitForShortcut(EventWaitHandle wake,EventWaitHandle settingsWake,EventWaitHandle videoWake,string options,bool local){
        using(var setupWake=new EventWaitHandle(false,EventResetMode.AutoReset,SetupSignal)){
            int startup;
            var settings=ReadShortcutSettings(new WaitHandle[]{wake,settingsWake,videoWake,setupWake},out startup);
            if(settings==null)return startup==3?null:StartSession(new[]{"capture","settings","video"}[startup],options,false);
            return ListenForShortcut(wake,settingsWake,videoWake,setupWake,options,local,settings);
        }
    }
    static Process ListenForShortcut(EventWaitHandle wake,EventWaitHandle settingsWake,EventWaitHandle videoWake,
        EventWaitHandle setupWake,string options,bool local,string[] settings){
        var map=ShortcutMap.Read(settings);
        double invoked=0;
        string request=null;
        var loop=new DispatcherFrame();
        var apps=ReadShotOptions(settings);
        Action<string> next=null;
        using(var first=new Immediate(settings))
        using(var bindings=new Hotkeys(null,()=>next("extra")))
        {
            next=value=>{
                if(!loop.Continue){
                    first.Shortcut(value);
                    return;
                }
                if(TryPrintDesktop(value,first.Animations,local,apps))return;
                invoked=Immediate.Now;request=value;loop.Continue=false;
            };
            Action capture=()=>next("capture");
            bindings.VideoKey=RegionVideo.Available();
            bindings.Configure(map,next);
            var registration=Listen(wake,capture);
            var preferences=Listen(settingsWake,()=>next("settings"));
            var video=Listen(videoWake,()=>next("video"));
            var setup=Listen(setupWake,delegate{
                if(loop.Continue && CanExitForSetup(null))loop.Continue=false;
            });
            bool listening=true;
            Action release=delegate{
                if(!listening)return;
                listening=false;
                registration.Unregister(null);preferences.Unregister(null);video.Unregister(null);
                setup.Unregister(null);
                bindings.ReleaseRegistered();
            };
            try{
                Dispatcher.PushFrame(loop);
                if(request==null)return null;
                if(request=="Win+Shift+S")first.ReleaseInputs=release;
                else release();
                // After handoff the resident is blocked in WaitForExit. Finish any PrtSc writes
                // here, where their pixels and retry actions are still accessible.
                bool pending=Shots.Busy;
                if(pending)FinishResidentPrints();
                if(ScreenFlash.Stop() | Shots.Hide() | pending)FlushDesktop();
                if(pending)invoked=Immediate.Now;
                if(request=="settings" || request=="video" || request=="PrintScreen")return StartSession(request,options,false);
                bindings.Cancel=first.Cancel;
                return OpenCaptureSession(first,request,options,invoked,map.Gesture(request));
            }finally{release();}
        }
    }

    static Process OpenCaptureSession(Immediate first,string request,string options,double invoked,string key){
        // Launch only on demand, in parallel with capturing and dimming the desktop.
        var startup=request=="Win+Shift+S"?Task.Run(()=>StartSession(request,options,true)):null;
        try{first.Open(request,invoked,key);}
        catch(InvalidOperationException){
            // A child waiting for pixels exits on EOF. Retry with a fresh capture.
            if(startup!=null)using(var unused=startup.GetAwaiter().GetResult())unused.StandardInput.Close();
            first.ReleaseHandoffInputs();
            return StartSession(request,options,false);
        }
        var child=startup==null?StartSession(request,options,true):FirstGesture.WhileRendering(startup);
        try{first.Transfer(child,request=="Win+Shift+S");}
        catch(IOException){if(!child.HasExited)Forms.MessageBox.Show("Не удалось открыть панель. Попробуйте ещё раз.","ScreenPick");}
        return child;
    }

    static void FinishResidentPrints(){
        var frame=new DispatcherFrame();
        Window recovery=null;
        var dispatcher=Dispatcher.CurrentDispatcher;
        Action update=delegate{
            if(!frame.Continue || Shots.Working)return;
            if(!Shots.CanRetry){frame.Continue=false;return;}
            Shots.Hide();
            if(recovery!=null)return;
            recovery=new Window{
                Title="ScreenPick · Снимки PrtSc",Width=440,SizeToContent=SizeToContent.Height,
                MaxHeight=SystemParameters.WorkArea.Height*.8,WindowStartupLocation=WindowStartupLocation.CenterScreen,
                Content=new System.Windows.Controls.ScrollViewer{
                    VerticalScrollBarVisibility=System.Windows.Controls.ScrollBarVisibility.Auto,
                    Padding=new Thickness(14),Content=Shots.RecoveryOptions()}
            };
            recovery.Closing+=(s,e)=>{e.Cancel=!Shots.ConfirmExit(recovery,true);};
            recovery.Closed+=delegate{recovery=null;frame.Continue=false;};
            recovery.Show();
        };
        // A retry removes its old error immediately before starting the new write.
        Action changed=delegate{dispatcher.BeginInvoke(update);};
        Shots.RecoveryChanged+=changed;
        try{update();if(frame.Continue)Dispatcher.PushFrame(frame);}
        finally{Shots.RecoveryChanged-=changed;if(recovery!=null)recovery.Close();}
    }

    static void WaitForFrame(int frames,LightHost opening=null,Motion drag=null){
        // Rendering precedes composition. Multiple callbacks can share the same timestamp.
        var painted=new DispatcherFrame();
        var fallback=new DispatcherTimer(DispatcherPriority.Normal){Interval=TimeSpan.FromMilliseconds(drag==null?85:380)};
        fallback.Tick+=delegate{painted.Continue=false;};
        TimeSpan? previous=null;
        EventHandler next=(s,e)=>{
            var time=((RenderingEventArgs)e).RenderingTime;
            if(time==previous)return;
            previous=time;
            if(drag!=null && (!drag.dragging || drag.closed || !drag.host.IsVisible)){
                painted.Continue=false;
                return;
            }
            if(opening!=null){
                opening.EnsureOpening();
                if(!opening.Ready)return;
                // The first layout may have used this entire interval. Allow the light to be presented.
                fallback.Stop();fallback.Start();
                opening=null;
                return;
            }
            if(--frames==0)painted.Continue=false;
        };
        CompositionTarget.Rendering+=next;
        fallback.Start();
        try{Dispatcher.PushFrame(painted);}
        finally{fallback.Stop();CompositionTarget.Rendering-=next;}
        FlushDesktop();
    }

    internal static Task PrepareCaptureOcr(string request,CancellationToken token){
        return request=="Win+Shift+T"?Task.Run(()=>PaddleOcr.Warm(token),token):Task.CompletedTask;
    }

    static void RunSession(EventWaitHandle wake,string[] args,string request){
        if(request!="Win+Shift+T"){
            RunSessionCore(wake,args,request);
            return;
        }
        using(var startup=new CancellationTokenSource()){
            try{
                PrepareCaptureOcr(request,startup.Token);
                RunSessionCore(wake,args,request);
            }finally{startup.Cancel();}
        }
    }

    static string CompleteHandoff(BinaryReader pipe){
        try{
            Console.WriteLine("shown");
            string key=FirstGesture.WhileRendering(Task.Run((Func<string>)pipe.ReadString));
            return key.Length==0?null:key;
        }catch(IOException){} // Losing the parent must not discard an accepted shot.
        finally{pipe.Dispose();}
        return null;
    }

    static bool CaptureNextSnip(Hotkeys bindings,string[] settings,Func<Motion> buildUi){
        bool layered=Array.IndexOf(settings,"captureInterface=1")>=0 && Shots.PopupVisible;
        if(ScreenFlash.Stop() | (!layered && Shots.Hide()))FlushDesktop();
        var pump=bindings.EarlyDispatcher;
        Immediate cover=null;
        try{
            try{
                pump.Invoke((Action)delegate{
                    cover=new Immediate(settings);
                    bindings.Cancel=cover.Cancel;
                    cover.Open("Win+Shift+S",Immediate.Now,bindings.AreaGesture,layered);
                });
            }catch(InvalidOperationException){return false;}
            // The temporary shortcut pump keeps the native cover live during main XAML creation.
            var ui=pump.CheckAccess()?null:buildUi();
            var options=MinWorkers==1?TaskCreationOptions.LongRunning:TaskCreationOptions.None;
            var receive=Task.Factory.StartNew(()=>cover.AwaitGesture(true),CancellationToken.None,options,TaskScheduler.Default);
            var gesture=FirstGesture.WhileRendering(receive);
            if(gesture.button<0){pump.Invoke((Action)cover.WaitForCancelFade);return true;}
            if(ui==null)ui=buildUi();
            System.Drawing.Rectangle screen=default(System.Drawing.Rectangle);
            System.Drawing.Point cursor=default(System.Drawing.Point);
            IntPtr source=IntPtr.Zero;
            double light=0;
            var frame=pump.Invoke(()=>cover.LocalFrame(out screen,out cursor,out source,out light));
            if(Forms.SystemInformation.VirtualScreen!=screen)return true;
            if(layered)Shots.Hide();
            ui.earlyFrame=frame;ui.earlyCursor=cursor;ui.earlyButtonFree=false;ui.previous=source;
            ui.fastEntry=light>0;ui.firstLight=light;
            ui.host.Topmost=false;ui.host.ShowActivated=false;
            ui.SetApplication(source);
            if(!gesture.FinishSnip(ui,screen)){
                ui.StartKey("Win+Shift+S");
                if(ui.fastEntry && ui.animate.IsChecked==true && ui.color)gesture.ResumeOpening(ui);
                gesture.Apply(ui);
                if(ui.host.IsVisible && !ui.closingPanel && !ui.closed){
                    if(ui.dragging && gesture.button>0 && MinWorkers<=4)WaitForFrame(24,drag:ui);
                    else WaitForFrame(2);
                }
            }
            return true;
        }finally{
            if(cover!=null)pump.Invoke((Action)delegate{bindings.Cancel=null;cover.Dispose();});
        }
    }

    static void RunSessionCore(EventWaitHandle wake,string[] args,string request){
        double entered=0;
        bool free=!MouseButtonDown(1);
        IntPtr source=GetForegroundWindow();
        var screen=Forms.SystemInformation.VirtualScreen;
        var cursor=Forms.Cursor.Position;
        System.Windows.Media.Imaging.BitmapSource early=null;
        var pipe=Array.IndexOf(args,"--frame")>=0?new BinaryReader(Console.OpenStandardInput()):null;
        if(pipe!=null){
            try{early=ReadPixels(pipe,out source,out screen,out entered,out cursor,()=>Console.WriteLine("pixels"));}
            catch(IOException){
                Environment.ExitCode=Array.IndexOf(args,"--local")>=0?SleepLocal:SleepNormal;return;
            }
        }
        else if(request!="warm" && request!="settings" && request!="updated" && request!="welcome"){
            try{early=Grab(screen);}
            catch(InvalidOperationException){} // Retry once with the current monitor after initialization.
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        // Initial capture starts async work before Application.Run installs WPF's context.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        bool local=Array.IndexOf(args,"--local")>=0;
        var settings=ReadSettings();
        if(settings==null){
            // Never silently drop clip-only or protected-app rules on a locked profile.
            if(pipe!=null)pipe.Dispose();
            else MessageBox.Show("Не удалось прочитать настройки. Проверьте доступ к файлу настроек и откройте ScreenPick снова.",
                "ScreenPick",MessageBoxButton.OK,MessageBoxImage.Warning);
            Environment.ExitCode=local?SleepLocal:SleepNormal;
            return;
        }
        FirstGesture snip=null;
        bool nativeSnip=false;
        Shots.Shot published=null;
        Window prepared=null;
        bool previewQuiet=false;
        if(pipe!=null){
            try{
                Console.WriteLine("ready");
                var start=(FrameStart)pipe.ReadByte();
                nativeSnip=(start==FrameStart.Snip || start==FrameStart.SnipReady) && request=="Win+Shift+S";
                if(!nativeSnip && start!=FrameStart.Panel){
                    pipe.Dispose();Environment.ExitCode=local?SleepLocal:SleepNormal;return;
                }
                if(nativeSnip){
                    bool editor;
                    var apps=ReadShotOptions(settings,out previewQuiet,out editor);
                    Shots.SourceApp=ApplicationName(source);
                    if(ReviewShot(false,editor,local,apps,Shots.SourceApp))snip=FirstGesture.ReadPayload(pipe);
                    else{
                        // A completed drag can be copied before WPF competes for the CPU.
                        // While the button is still down, prepare the preview in parallel.
                        Func<FirstGesture> capture=delegate{
                            var gesture=FirstGesture.ReadPayload(pipe);
                            if(gesture.button>=0 && Forms.SystemInformation.VirtualScreen==screen)
                                published=gesture.PublishSnip(early,screen,source,previewQuiet);
                            return gesture;
                        };
                        if(start==FrameStart.SnipReady){
                            snip=capture();
                            if(published!=null && Shots.PreviewMs>0)prepared=Shots.PreparePreview();
                        }else{
                            var receive=Task.Run(capture);
                            if(Shots.PreviewMs>0)prepared=Shots.PreparePreview();
                            try{snip=FirstGesture.WhileRendering(receive);}
                            finally{if(prepared!=null && published==null)prepared.Close();}
                        }
                        if(published!=null)early=null;
                    }
                    if(snip.button<0 || (published==null && Forms.SystemInformation.VirtualScreen!=screen)){
                        pipe.Dispose();Environment.ExitCode=local?SleepLocal:SleepNormal;return;
                    }
                }
            }catch(IOException){pipe.Dispose();Environment.ExitCode=local?SleepLocal:SleepNormal;return;}
            catch(Exception ex){
                pipe.Dispose();Environment.ExitCode=local?SleepLocal:SleepNormal;
                MessageBox.Show(ex.Message,"Не удалось создать снимок");return;
            }
        }
        bool light=published!=null,preload=Array.IndexOf(args,"--enter")<0,prime=Array.IndexOf(args,"--engine")<0;
        Motion ui=null;
        Hotkeys bindings=null;
        bool waiting=true;
        string deferredKey=null;
        var sinceUse=Stopwatch.StartNew();
        Action<string> dispatch=null;
        Action replay=delegate{
            waiting=false;
            if(deferredKey==null)return;
            string key=deferredKey;deferredKey=null;
            app.Dispatcher.BeginInvoke((Action)(()=>dispatch(key)),DispatcherPriority.Normal);
        };
        Func<Motion> createUi=delegate{
            ui=new Motion(true){desktop=true,localSession=local,primeHome=prime};
            app.MainWindow=ui.host;
            ui.LoadSettings(settings,light);
            if(!preload)ui.preload.IsChecked=false;
            ui.host.IsVisibleChanged+=delegate{sinceUse.Restart();};
            return ui;
        };
        dispatch=key=>{
            if(waiting){deferredKey=key;return;}
            sinceUse.Restart();
            bool promote=ui==null;
            if(promote)waiting=true;
            try{
                if(promote){
                    bool handled=key=="Win+Shift+S" && CaptureNextSnip(bindings,settings,delegate{
                        createUi();ui.Setup(bindings,dispatch,true);return ui;
                    });
                    if(ui!=null)ui.SetupInput(dispatch);
                    else if(!handled){createUi();ui.Setup(bindings,dispatch);}
                    if(handled)return;
                }
                if(key=="capture")ui.Capture();
                else if(key=="settings")ui.OpenPrefs();
                else if(key=="video"){if(!ui.Recording)ui.ActivateKey("Win+Shift+R");}
                else ui.ActivateKey(key);
            }finally{
                if(promote){
                    // A fast snip or early Escape can complete without showing the capture host.
                    if(ui==null)Shots.RestorePinned();
                    else ui.RestorePinnedIfIdle();
                    replay();
                }
            }
        };
        bindings=new Hotkeys(null,()=>dispatch("extra"));
        var settingsWake=new EventWaitHandle(false,EventResetMode.AutoReset,SettingsSignal);
        var videoWake=new EventWaitHandle(false,EventResetMode.AutoReset,VideoSignal);
        var video=Listen(videoWake,()=>dispatch("video"));
        var registration=Listen(wake,()=>dispatch("capture"));
        var preferences=Listen(settingsWake,()=>dispatch("settings"));
        var setupWake=new EventWaitHandle(false,EventResetMode.AutoReset,SetupSignal);
        var setup=Listen(setupWake,delegate{
            if(waiting || !CanExitForSetup(ui))return;
            if(ui==null)app.Shutdown();
            else{ui.ClosePrefs();ui.Quit();}
        });
        var idle=new DispatcherTimer(DispatcherPriority.ApplicationIdle){Interval=TimeSpan.FromSeconds(1)};
        idle.Tick+=delegate{
            if(ui!=null)ui.PollUpdateCache();
            if(waiting || Shots.Busy || app.Windows.Count>(ui==null?0:1) ||
               ui!=null && (ui.applyingUpdate || ui.translationDownload!=null || ui.Recording || ui.host.IsVisible)){sinceUse.Restart();return;}
            if(sinceUse.Elapsed.TotalSeconds<6)return;
            Environment.ExitCode=(ui==null?local:ui.localSession)?SleepLocal:SleepNormal;
            if(ui==null)app.Shutdown();else ui.Quit();
        };
        try{
            if(light){
                Shots.Track(published);
                try{Shots.Preview(published,previewQuiet,prepared);}
                catch(Exception ex){
                    if(prepared!=null)prepared.Close();
                    MessageBox.Show(ex.Message,"Не удалось показать снимок");
                }
                prepared=null;published=null;
                bindings.VideoKey=RegionVideo.Available();
#if !PREVIEW && !LOAD
                if(!bindings.Configure(ShortcutMap.Read(settings),dispatch,true)){
                    // The resident keeps handling input if Windows rejects the temporary hook.
                    createUi();ui.Setup(bindings,dispatch);
                }
#endif
                string key=CompleteHandoff(pipe);pipe=null;
                if(deferredKey==null)deferredKey=key;
            }else{
                createUi();
                if(request=="welcome" && !ui.Guide(null,settings.Length==0))return;
                bool trial=request=="welcome" && !ui.snipKeys && ui.shortcut=="";
                ui.Setup(bindings,dispatch);
                if(request=="welcome")ui.Persist();
                if(trial)request="capture";
                if(early!=null && Forms.SystemInformation.VirtualScreen==screen){
                    ui.earlyCursor=cursor;ui.earlyFrame=early;ui.earlyButtonFree=free;ui.previous=source;
                    early=null;
                }
                if(pipe!=null){
                    if(ui.earlyFrame==null){
                        Environment.ExitCode=ui.localSession?SleepLocal:SleepNormal;
                        return;
                    }
                    ui.earlyButtonFree=false;
                    ui.fastEntry=entered>0;
                    ui.firstLight=entered;
                    ui.host.Topmost=false;
                    ui.host.ShowActivated=false;
                }
                switch(request){
#if WARM_TEST
                    case "warm":
                        var pixels=System.Windows.Media.Imaging.BitmapSource.Create(2,2,96,96,System.Windows.Media.PixelFormats.Bgr32,null,new int[4],8);
                        pixels.Freeze();ui.StartFrame(pixels);ui.Dismiss(false);break;
#endif
                    case "welcome":
                        if(bindings.Bound(ShortcutMap.Area))Shots.Status("ScreenPick готов",bindings.AreaGesture.Replace("+"," + ")+"   ·   Сделать снимок");
                        else ui.OpenPrefs();
                        break;
                    case "updated":ui.CreatePreferences(true).Show();break;
                    case "settings":ui.OpenPrefs();break;
                    case "capture":ui.Capture();break;
                    case "PrintScreen":
                        try{
                            if(Shots.SortByApp)Shots.SourceApp=ApplicationName(source);
                            Shots.Open(ui.earlyFrame??Grab(Forms.SystemInformation.VirtualScreen));
                            ui.earlyFrame=null;
                        }catch(Exception ex){Shots.Status("Не удалось снять экран",ex.Message);}
                        break;
                    case "video":ui.ActivateKey("Win+Shift+R");break;
                    default:if(!nativeSnip)ui.StartKey(request);break;
                }
                if(pipe!=null){
                    // A drag already owned by the cover doesn't need a second fullscreen
                    // window, a layout pass or OCR. A click can still fall back to the panel.
                    int frameVersion=ui.version;
                    bool opening=false;
                    if(nativeSnip)ui.SetApplication(ui.previous);
                    else{
                        bool visible=FirstGesture.WhileRendering(Task.Run((Func<bool>)pipe.ReadBoolean));
                        opening=visible && ui.version==frameVersion && ui.fastEntry && ui.animate.IsChecked==true &&
                            ui.color && LightProfile.Now-ui.firstLight<LightProfile.Lifetime;
                        if(opening)ui.edges.PlayFrom(.86*ui.intensity,ui.firstLight);
                        WaitForFrame(2,opening?ui.edges:null);
                    }
                    var first=snip??FirstGesture.WhileRendering(Task.Run(()=>FirstGesture.Read(pipe)));
                    if(first.button<0 || (!nativeSnip && !ui.host.IsVisible)){
                        Environment.ExitCode=ui.localSession?SleepLocal:SleepNormal;
                        return;
                    }
                    // A second hotkey can replace the frame while the dispatcher pumps.
                    bool current=ui.version==frameVersion;
                    if(!current)first.Activate(ui);
                    else if(request!="Win+Shift+S" || !first.FinishSnip(ui,screen)){
                        if(nativeSnip && ui.earlyFrame!=null)ui.StartKey(request);
                        // Input could have changed while the opening frame was composing.
                        if(opening && (first.button!=0 || first.repeatShot))ui.edges.Stop();
                        first.Apply(ui);
                    }
                    if(ui.host.IsVisible && !ui.closingPanel && !ui.closed){
                        // Input is already live. Keep the frozen selection behind WPF until
                        // its first surface reaches the compositor, or the user releases it.
                        if(ui.dragging && first.button>0 && MinWorkers<=4)WaitForFrame(24,drag:ui);
                        else WaitForFrame(2);
                    }
                    string key=CompleteHandoff(pipe);pipe=null;
                    if(deferredKey==null)deferredKey=key;
                    if(deferredKey==null && ui.captureInterface && current && first.repeatShot && ui.host.IsVisible && !ui.closingPanel)
                        deferredKey="Win+Shift+S";
                }
            }
            replay();
            if(request!="warm")idle.Start();
            app.Run();
        }catch(IOException){
            if(pipe==null)throw;
            Environment.ExitCode=(ui==null?local:ui.localSession)?SleepLocal:SleepNormal;
        }finally{
            if(pipe!=null)pipe.Dispose();
            idle.Stop();registration.Unregister(null);preferences.Unregister(null);settingsWake.Dispose();
            video.Unregister(null);videoWake.Dispose();
            setup.Unregister(null);setupWake.Dispose();
            if(ui!=null)ui.CloseRecording();
            bindings.Dispose();
        }
    }
}
