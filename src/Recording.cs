using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;
using SoundIcon=System.Windows.Shapes.Path;

internal sealed partial class RegionVideo {
    volatile Process encoder;
    internal readonly Stopwatch Elapsed=new Stopwatch();
    internal readonly Task<string> Finished;
    internal readonly Drawing.Rectangle Captured;
    internal string SoundWarning;
    internal volatile bool Stopping;

    internal static bool MediaAvailable(){
        return File.Exists(Path.Combine(Environment.SystemDirectory,"mfplat.dll")) &&
            File.Exists(Path.Combine(Environment.SystemDirectory,"mfreadwrite.dll"));
    }
    internal static bool Available(){return MediaAvailable() || FindEncoder()!=null;}
    internal static string FindEncoder(){
        try{return Encoder();}
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
    internal static string Encoder(){
        var local=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"Video\ffmpeg-9.1-essentials_build\bin\ffmpeg.exe");
        if(File.Exists(local))return local;
        foreach(var home in new[]{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"AppData","Local")}){
            if(!Path.IsPathRooted(home))continue;
            var package=Path.Combine(home,@"Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe");
            if(!Directory.Exists(package))continue;
            foreach(var build in Directory.GetDirectories(package,"ffmpeg-*")){
                var file=Path.Combine(build,"bin","ffmpeg.exe");
                if(File.Exists(file))return file;
            }
        }
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"FFmpeg\bin\ffmpeg.exe");
        if(Path.IsPathRooted(exe) && File.Exists(exe))return exe;
        throw new FileNotFoundException("FFmpeg не найден");
    }

    internal static Drawing.Rectangle Area(Drawing.Rectangle screen,Rect selection,Drawing.Rectangle[] displays=null){
        // Selection is in desktop pixels relative to screen.Location. A pointer resting on the last
        // column/row of a display reports that pixel's index, not the display edge.
        const double Slack=.02;
        int left=(int)Math.Floor(selection.Left+Slack),top=(int)Math.Floor(selection.Top+Slack);
        int right=(int)Math.Ceiling(selection.Right-Slack),bottom=(int)Math.Ceiling(selection.Bottom-Slack);
        foreach(var d in displays??new[]{new Drawing.Rectangle(Drawing.Point.Empty,screen.Size)}){
            if(selection.Top<d.Bottom && selection.Bottom>d.Top && selection.Right>=d.Right-1-Slack && selection.Right<d.Right)right=Math.Max(right,d.Right);
            if(selection.Left<d.Right && selection.Right>d.Left && selection.Bottom>=d.Bottom-1-Slack && selection.Bottom<d.Bottom)bottom=Math.Max(bottom,d.Bottom);
        }
        var area=Drawing.Rectangle.FromLTRB(screen.Left+left,screen.Top+top,screen.Left+right,screen.Top+bottom);
        if(area.Width<16 || area.Height<16 || !screen.Contains(area))throw new ArgumentException("Выдели область от 16 × 16 пикселей");
        return area;
    }
    internal static string Input(Drawing.Rectangle area,bool direct=false,int fps=30,bool cursor=true){
        string draw=cursor?"1":"0";
        if(direct)return "-f lavfi -i ddagrab=output_idx=0:offset_x="+area.X+":offset_y="+area.Y+
            ":video_size="+area.Width+"x"+area.Height+":framerate="+fps+":draw_mouse="+draw;
        return "-f gdigrab -framerate "+fps+" -draw_mouse "+draw+" -offset_x "+area.X+" -offset_y "+area.Y+" -video_size "+area.Width+"x"+area.Height+" -i desktop";
    }
    internal static Drawing.Rectangle Bar(Drawing.Rectangle work,Drawing.Rectangle area,int w,int h){
        if(area.Contains(work))return new Drawing.Rectangle(work.Left+12,work.Bottom-h-12,w,h);
        int x=Math.Max(work.Left+8,Math.Min(area.Left+(area.Width-w)/2,work.Right-w-8));
        int y=area.Top-h-10;
        if(y<work.Top){
            y=area.Bottom+10;
            if(y+h>work.Bottom){
                y=work.Top+8;
                if(area.Right+w+10<=work.Right)x=area.Right+10;
                else if(area.Left-w-10>=work.Left)x=area.Left-w-10;
            }
        }
        return new Drawing.Rectangle(x,y,w,h);
    }
    static Process Launch(string exe,Drawing.Rectangle area,bool direct,int fps,bool cursor){
#if RECORDING_TEST
        string source=direct?"-f lavfi -i missing_fixture_filter":"-re -f lavfi -i testsrc=size="+area.Width+"x"+area.Height+":rate="+fps;
#else
        string source=Input(area,direct,fps,cursor);
#endif
        // A pipe stops the encoder if the app exits. Short MP4 fragments keep earlier footage readable.
        var start=new ProcessStartInfo(exe,"-hide_banner -loglevel quiet -nostats -filter_threads 2 "+source+
            " -an -vf "+(direct?"hwdownload,format=bgra,format=yuv420p":"pad=ceil(iw/2)*2:ceil(ih/2)*2")+" -c:v libx264 -pix_fmt yuv420p -threads 4 -preset ultrafast -crf 18"+
            " -g "+fps+" -movflags +frag_keyframe+empty_moov+default_base_moof -flush_packets 1 -f mp4 pipe:1"){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe),
            RedirectStandardInput=true,RedirectStandardOutput=true
        };
        return Process.Start(start);
    }
    internal RegionVideo(string exe,string path,Drawing.Rectangle area,bool direct=false,int fps=30,bool cursor=true,Task<bool> start=null,
        SoundCapture sound=null,Drawing.Rectangle? nvencMonitor=null){
        if(fps!=30 && fps!=60)throw new ArgumentOutOfRangeException("fps");
        Captured=area;
        if(nvencMonitor.HasValue){
            if(exe==null)throw new ArgumentNullException("exe");
            Finished=RecordNvenc(exe,path,nvencMonitor.Value,area,fps,cursor,sound);
            return;
        }
        if(exe!=null && sound!=null)throw new ArgumentException("sound");
        var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        if(exe==null){
            Finished=RecordWindows(file,area,fps,cursor,start,sound);
            return;
        }
        try {encoder=Launch(exe,area,direct,fps,cursor);Elapsed.Start();}
        catch {file.Dispose();File.Delete(path);throw;}
        Finished=Task.Run(delegate{
            using(file){
                while(true){
                    using(var current=encoder){
                        try {
                            current.StandardOutput.BaseStream.CopyTo(file);
                            current.WaitForExit();
                            if(Stopping && current.ExitCode==0 && file.Length>=1024)return path;
                            if(!direct || Stopping || file.Length!=0)throw new IOException("Запись прервана. Проверь файл в "+Path.GetDirectoryName(path));
                        }finally{if(!current.HasExited)current.Kill();}
                    }
                    direct=false;
                    encoder=Launch(exe,area,false,fps,cursor);
                    if(Stopping)RequestFinish();
                }
            }
        });
    }
    void RequestFinish(){
        try{
            var current=encoder;
            current.StandardInput.Write("q");
            current.StandardInput.Flush();
        }catch(IOException){}catch(InvalidOperationException){}
    }
    internal void Stop(){
        if(Stopping || Finished.IsCompleted)return;
        Stopping=true;
        if(encoder==null)return;
        RequestFinish();
        Task.Delay(4000).ContinueWith(delegate(Task timeout){
            try {
                var current=encoder;
                if(!Finished.IsCompleted && current!=null && !current.HasExited)current.Kill();
            }
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
        },TaskScheduler.Default);
    }
}

sealed partial class Motion {
    internal static SoundIcon RecordingIcon(bool system,Brush color){
        var icon=new SoundIcon{Width=14,Height=14,Margin=new Thickness(0,0,10,0),Stretch=Stretch.Uniform,
            Stroke=color,StrokeThickness=1.6,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        SetRecordingIcon(icon,system,false);
        return icon;
    }
    static void SetRecordingIcon(SoundIcon icon,bool system,bool lost){
        string shape=system?"M4 9h4l5-4v14l-5-4H4z M16.5 8.5a5 5 0 0 1 0 7 M19 6a8.5 8.5 0 0 1 0 12"
            :"M12 3a3 3 0 0 1 3 3v6a3 3 0 0 1-6 0V6a3 3 0 0 1 3-3z M5 11a7 7 0 0 0 14 0 M12 18v3 M8 21h8";
        string label=system?(lost?"Запись звука компьютера прервалась":"Записывается звук компьютера")
            :(lost?"Запись микрофона прервалась":"Записывается микрофон");
        icon.Data=Geometry.Parse(shape+(lost?" M3 3L21 21":""));
        if(lost)icon.Stroke=Brushes.OrangeRed;
        icon.ToolTip=label;
        System.Windows.Automation.AutomationProperties.SetName(icon,label);
    }
    internal static void UpdateRecordingSound(SoundCapture sound,SoundIcon system,SoundIcon mic,TextBlock size){
        bool sysLost=sound.SystemLost,micLost=sound.MicLost;
        if(!sysLost && !micLost)return;
        string label=sysLost && micLost?"Без звука":sysLost?"Нет звука\nкомпьютера":"Микрофон\nнедоступен";
        if(size.Text==label)return;
        if(sysLost)SetRecordingIcon(system,true,true);
        if(micLost)SetRecordingIcon(mic,false,true);
        size.FontSize=12;
        size.Text=label;
        size.ToolTip=sound.Warning;
    }
#if !RECORDING_TEST
    int videoFps=60;
    bool recordCursor=true;
    bool videoNvenc;
    bool windowsVideoFailed;
    object cameraIcon;
    void RecordingState(string label){
        var button=Btn("video");
        if(cameraIcon==null)cameraIcon=button.Content;
        button.Content=Recording ? new Border{Width=15,Height=15,CornerRadius=new CornerRadius(4),
            Background=Brushes.OrangeRed} : cameraIcon;
        button.ToolTip=label;
        System.Windows.Automation.AutomationProperties.SetName(button,label);
    }
    RegionVideo video;
    Window recordingBar;
    bool Recording {get{return recordingBar!=null;}}
#if PREVIEW || LOAD
    string videoFolder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rec3");
#else
    string videoFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos,
        Environment.SpecialFolderOption.DoNotVerify),"ScreenPick");
#endif
    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    const string FfmpegCommand="winget install Gyan.FFmpeg";
    void VideoHelp(){
        if(!host.IsVisible){Shots.Status("Запись недоступна","Откройте «Настройки → Запись видео».");return;}
        Strip(new Point(PanelCenter,PanelArea.Bottom-44),Label("В Windows нет компонентов записи видео"),
            ActionButton("Как включить",OpenPrefsVideo));
    }
    void OpenPrefsVideo(){
        OpenPrefs();
        if(preferences==null)return;
        var sections=(ListBox)preferences.FindName("sections");
        foreach(ListBoxItem item in sections.Items)if((int)item.Tag==2){sections.SelectedItem=item;break;}
    }
    void RecordScreen(){
        if(Recording)return;
        var monitor=Forms.Screen.FromPoint(Forms.Cursor.Position);
        BeginRecording(monitor);
    }
    static void CheckRecordingScreen(Drawing.Rectangle captured,Drawing.Rectangle current){
        if(current!=captured)throw new IOException("Расположение экранов изменилось. Выдели область ещё раз.");
    }
    async void BeginRecording(Forms.Screen whole=null){
        if(Recording || whole==null && (frozen==null || region.IsEmpty))return;
        Window bar=null;
        RegionVideo prepared=null;
        var start=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
        try {
            if(whole!=null)ReadTheme();
            var screen=whole==null?Forms.SystemInformation.VirtualScreen:whole.Bounds;
            if(whole==null)CheckRecordingScreen(desktopBounds,screen);
            var area=whole==null?RegionVideo.Area(screen,region,displays):screen;
            var monitor=whole??Forms.Screen.FromRectangle(area);
            bool system=soundSystem,mic=soundMic;
            bool nvenc=videoNvenc;
            string exe=nvenc?RegionVideo.FindEncoder():null;
            if(nvenc && exe==null)throw new IOException("Для NVIDIA NVENC нужен FFmpeg с поддержкой WGC. Команда установки: "+FfmpegCommand);
            if(nvenc && !monitor.Bounds.Contains(area))throw new IOException("Для NVIDIA NVENC выберите область на одном экране или отключите этот режим в настройках.");
            if(system || mic){
                if(!nvenc && !RegionVideo.MediaAvailable()){
                    const string msg="Для записи звука нужны компоненты мультимедиа Windows. Выключите звук или откройте «Настройки → Запись видео».";
                    if(host.IsVisible)Strip(new Point(PanelCenter,PanelArea.Bottom-44),Label(msg),ActionButton("Настройки",OpenPrefsVideo));
                    else Shots.Status("Запись недоступна",msg);
                    return;
                }
                string problem=SoundCapture.Check(system,mic);
                if(problem!=null){ShowSoundProblem(problem,mic);return;}
            }else if(!nvenc){
                exe=RegionVideo.FindEncoder();
                if(exe==null && !RegionVideo.Available()){VideoHelp();return;}
            }
            if(keys!=null)keys.VideoKey=true;
            string directory=videoFolder;
            int fps=videoFps;
            bool cursor=recordCursor;
            if(!Path.IsPathRooted(directory))throw new IOException("Папка видео недоступна");
            Directory.CreateDirectory(directory);
            var time=new TextBlock{FontSize=15,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Width=78,TextAlignment=TextAlignment.Center};
            var size=new TextBlock{Text=whole==null?area.Width+" × "+area.Height:"Весь экран",FontSize=13,VerticalAlignment=VerticalAlignment.Center,
                Foreground=(Brush)host.FindResource("Soft"),Margin=new Thickness(0,0,9,0)};
            var dot=new Border{Width=10,Height=10,CornerRadius=new CornerRadius(5),Background=Brushes.OrangeRed,Margin=new Thickness(15,0,0,0)};
            var action=new Button{Width=36,Height=36,Tag="round",Content="✕",ToolTip="Отменить запись",Margin=new Thickness(0,0,5,0)};
            System.Windows.Automation.AutomationProperties.SetName(action,"Отменить запись");
            action.Click+=delegate{StopRecording();};
            DockPanel.SetDock(action,Dock.Right);
            size.TextAlignment=TextAlignment.Center;
            var row=new DockPanel{Children={dot,time}};
            var sound=system||mic?new SoundCapture(system,mic):null;
            var systemIcon=system?RecordingIcon(true,host.Foreground):null;
            var micIcon=mic?RecordingIcon(false,host.Foreground):null;
            double barWidth=234+(system?24:0)+(mic?24:0);
            if(system)row.Children.Add(systemIcon);
            if(mic)row.Children.Add(micIcon);
            row.Children.Add(action);
            row.Children.Add(size);
            bar=new Window{Title="ScreenPick · Запись экрана",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,ShowActivated=false,Topmost=true,
                Left=host.Left,Top=host.Top,Width=barWidth,Height=48,FontFamily=host.FontFamily,Foreground=host.Foreground,
                Content=new Border{CornerRadius=new CornerRadius(24),BorderThickness=new Thickness(1),
                    BorderBrush=(Brush)host.FindResource("Separator"),Background=(Brush)host.FindResource("Glass"),Child=row}};
            bar.Resources.MergedDictionaries.Add(host.Resources);
            ScreenPick.KeyboardCue.Track(bar);
            bar.KeyDown+=(s,e)=>{if(e.Key==Key.Escape)StopRecording();};
            bar.Closing+=(s,e)=>{if(bar==recordingBar && video!=null){e.Cancel=true;StopRecording();}};
            bar.Closed+=delegate{
                if(bar!=recordingBar)return;
                recordingBar=null;
                RecordingState("Запись видео");
            };
            recordingBar=bar;
            RecordingState("Отменить отсчёт");
            if(host.IsVisible)Dismiss();
            PlaceRecordingBar(bar,monitor.WorkingArea,area);
            time.Text="Через 3";
            bar.Show();
            // Only the timer is excluded. Older Windows versions would record a black rectangle.
            if(area.Contains(monitor.WorkingArea) && FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory,"user32.dll")).FileBuildPart>=19041)
                SetWindowDisplayAffinity(new WindowInteropHelper(bar).Handle,0x11);
            if(animate.IsChecked==true)bar.BeginAnimation(UIElement.OpacityProperty,Glide(0,1,145));
            var path=Path.Combine(directory,"ScreenPick "+DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff")+".mp4");
            if(exe==null)prepared=new RegionVideo(null,path,area,false,fps,cursor,start.Task,sound);
            for(int count=3;count>0;count--){
                time.Text="Через "+count;
                await Task.Delay(1000);
                if(bar!=recordingBar)return;
            }
            if(whole!=null && !Array.Exists(Forms.Screen.AllScreens,s=>s.DeviceName==whole.DeviceName && s.Bounds==whole.Bounds))
                throw new IOException("Экран отключён или изменил положение. Запись отменена.");
            CheckRecordingScreen(screen,whole==null?Forms.SystemInformation.VirtualScreen:Forms.Screen.FromRectangle(area).Bounds);
            // Only a single display at the desktop origin maps unambiguously to DXGI output 0.
            bool direct=Forms.Screen.AllScreens.Length==1 && screen.X==0 && screen.Y==0 &&
                (area.Width%2==0 && area.Height%2==0);
            video=prepared??new RegionVideo(exe,path,area,direct,fps,cursor,
                sound:sound,
                nvencMonitor:nvenc?(Drawing.Rectangle?)monitor.Bounds:null);
            start.SetResult(true);
            RecordingState("Остановить запись");
            var clock=video.Elapsed;
            time.Text=clock.IsRunning?"00:00":"Запуск";
            action.Content=new Border{Width=13,Height=13,CornerRadius=new CornerRadius(3),Background=host.Foreground};
            action.ToolTip="Остановить и сохранить";
            System.Windows.Automation.AutomationProperties.SetName(action,"Остановить и сохранить");
            timer.Tick+=delegate{
                time.Text=video.Stopping?"Сохраняю":!clock.IsRunning?"Запуск":clock.Elapsed.ToString(clock.Elapsed.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss");
                if(sound!=null)UpdateRecordingSound(sound,systemIcon,micIcon,size);
            };
            timer.Start();
            string saved=await video.Finished;
            if(saved==null)return;
            windowsVideoFailed=false;
            if(video.SoundWarning!=null){
                Shots.Status("Видео сохранено",video.SoundWarning+"\n"+saved,true);
            }else if(host.IsVisible)Notice("Видео сохранено");
            else Shots.Status("Видео сохранено",saved);
        }catch(Exception ex){
            if(ex is SoundException)Shots.Status("Запись не начата",ex.Message);
            else if(prepared!=null && prepared.Finished.IsFaulted && !prepared.Elapsed.IsRunning){
                windowsVideoFailed=true;
                Shots.Status("Windows не смогла начать запись","Откройте «Настройки → Запись видео».");
            }else if(host.IsVisible)Notice(ex.Message);
            else Shots.Status("Запись экрана",ex.Message);
        }finally{
            timer.Stop();
            if(prepared!=null && start.TrySetResult(false))ObserveCancelled(prepared);
            if(bar!=null && bar==recordingBar){
                if(video!=null)video.Stop();
                video=null;recordingBar=null;bar.Close();
                RecordingState("Запись видео");
            }
        }
    }
    static void PlaceRecordingBar(Window bar,Drawing.Rectangle work,Drawing.Rectangle area){
        var handle=new WindowInteropHelper(bar).EnsureHandle();
        if(Forms.Screen.AllScreens.Length>1)SetWindowPos(handle,IntPtr.Zero,work.Left,work.Top,0,0,0x15);
        var scale=HwndSource.FromHwnd(handle).CompositionTarget.TransformToDevice;
        int w=(int)Math.Ceiling(bar.Width*scale.M11),h=(int)Math.Ceiling(bar.Height*scale.M22);
        var box=RegionVideo.Bar(work,area,w,h);
        SetWindowPos(handle,IntPtr.Zero,box.X,box.Y,w,h,0x14);
    }
    static async void ObserveCancelled(RegionVideo cancelled){
        try{await cancelled.Finished;}catch(Exception){ /* Cancelled before capture. */ }
    }
    void StopRecording(){
        if(video!=null){video.Stop();RecordingState("Сохраняю видео…");}
        else if(recordingBar!=null)recordingBar.Close();
    }
    void CloseRecording(){
        if(video==null)return;
        video.Stop();
        try{video.Finished.Wait(5500);}catch(AggregateException){}
    }
#endif
}
