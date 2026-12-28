using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

internal static class Shots {
    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr wnd,int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr wnd,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    public static int Corner {get;set;}
    internal static int PreviewMs=3600;
    static string folder;
    public static string Folder {
        get {
            if(!string.IsNullOrWhiteSpace(folder))return folder;
            var id=new Guid("B7BEDE81-DF94-4682-A7D8-57A52620B86F");
            IntPtr path;
            if(SHGetKnownFolderPath(ref id,0x4000,IntPtr.Zero,out path)==0) {
                try {return folder=Marshal.PtrToStringUni(path);}
                finally {Marshal.FreeCoTaskMem(path);}
            }
            return folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,
                Environment.SpecialFolderOption.DoNotVerify),"Screenshots");
        }
        set {folder=value;}
    }
    public static bool SaveCopy {get;set;}
    public static bool ClipboardOnly {get;set;}
    public static bool Animate=true;
    public static Point? Origin {get;set;}
    public static string SourceApp {get;set;}
    public static bool SortByApp {get;set;}

    internal static string Destination(string app){
        if(!SortByApp || string.IsNullOrWhiteSpace(app))return Folder;
        app=app.Substring(app.LastIndexOfAny(new[]{'\\','/'})+1).Trim();
        if(app.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))app=app.Substring(0,app.Length-4);
        foreach(char c in Path.GetInvalidFileNameChars())app=app.Replace(c,'_');
        if(app.Length>72)app=app.Substring(0,char.IsHighSurrogate(app[71])?71:72);
        app=app.Trim(' ','.');
        if(app.Length==0)return Folder;
        if(System.Text.RegularExpressions.Regex.IsMatch(app,@"^(?:CON|CONIN\$|CONOUT\$|PRN|AUX|NUL|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant))app="_"+app;
        return Path.Combine(Folder,app);
    }

    internal sealed class Shot {
        public readonly BitmapSource Image;
        public readonly string App=SourceApp;
        public readonly Point? Release=Origin;
        public FileInfo File;
        public Task<FileInfo> Writing;
        public Task Pending=Task.FromResult(true);
        internal Failure Recovery;
        internal bool Preparing;
        public Shot(BitmapSource image){ Image=image; }
    }
    internal static string Name(){
        return "ScreenPick "+DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff")+".png";
    }
    internal static string PickFile(Window owner){
        var picker=new SaveFileDialog{FileName=Name(),DefaultExt=".png",Filter="Изображение PNG|*.png",OverwritePrompt=false};
        if((owner==null?picker.ShowDialog():picker.ShowDialog(owner))!=true)return null;
        if(!string.Equals(Path.GetExtension(picker.FileName),".png",StringComparison.OrdinalIgnoreCase) || File.Exists(picker.FileName))
            throw new IOException("Выберите новое имя файла с расширением .png.");
        return picker.FileName;
    }
    internal static bool Current(FileInfo saved){
        if(saved==null)return false;
        var now=new FileInfo(saved.FullName);
        return now.Exists && (now.Attributes&FileAttributes.ReparsePoint)==0 &&
            now.Length==saved.Length && now.CreationTimeUtc==saved.CreationTimeUtc &&
            now.LastWriteTimeUtc==saved.LastWriteTimeUtc;
    }
    // A burst should not start a full-resolution PNG compressor on every CPU core.
    static readonly SemaphoreSlim encoderSlot=new SemaphoreSlim(1,1);
    internal static async Task<FileInfo> WriteAsync(BitmapSource image,string directory,FileInfo previous,string name){
        await encoderSlot.WaitAsync().ConfigureAwait(false);
        try {return await Task.Run(()=>Write(image,directory,previous,name)).ConfigureAwait(false);}
        finally {encoderSlot.Release();}
    }

    // Write next to the destination. Neither a failed encoder nor a full disk damages the original.
    internal static FileInfo Write(BitmapSource image,string directory,FileInfo previous,string explicitName){
        bool named=explicitName!=null;
        bool replace=!named && previous!=null && Current(previous);
        string target=named?explicitName:replace?previous.FullName:Path.Combine(directory,Name());
        if(!Path.IsPathRooted(target))throw new IOException("Выберите папку с полным путём.");
        directory=Path.GetDirectoryName(target);
        Directory.CreateDirectory(directory);
        var temp=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                created=true;
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream);
            }
            if(replace && Current(previous))File.Replace(temp,target,null);
            else {
                if(replace)target=Path.Combine(directory,Name());
                try {File.Move(temp,target);}
                catch(IOException){
                    if(named || !File.Exists(target))throw;
                    target=Path.Combine(directory,Path.GetFileNameWithoutExtension(Name())+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".png");
                    File.Move(temp,target);
                }
            }
            created=false;
            var info=new FileInfo(target);
            info.Refresh();
            return info;
        } finally {
            if(created)try {File.Delete(temp);} catch(IOException){} catch(UnauthorizedAccessException){}
        }
    }

    // Keep Win+V in capture order. A busy clipboard must not block input on the dispatcher.
    static readonly Queue<Action> copies=new Queue<Action>();
    static void CopyLoop(){
        for(;;){
            Action next;
            lock(copies){
                if(copies.Count==0)return;
                next=copies.Peek();
            }
            next();
            lock(copies){
                copies.Dequeue();
                if(copies.Count==0)return;
            }
        }
    }
    internal static Task Copy(BitmapSource image){
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(copies){
            copies.Enqueue(delegate{
                try {
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    for(int n=0;n<4;n++){
                        try {Clipboard.SetImage(image);break;}
                        catch(ExternalException){
                            // WPF can already spend a full second retrying the same operation.
                            if(n==3 || clock.ElapsedMilliseconds>=350)throw;
                            Thread.Sleep(45*(n+1));
                        }
                    }
                    result.SetResult(true);
                } catch(Exception ex){result.SetException(ex);}
            });
            if(copies.Count==1){
                try {
                    var worker=new Thread(CopyLoop){IsBackground=true};
                    worker.SetApartmentState(ApartmentState.STA);
                    worker.Start();
                } catch {copies.Dequeue();throw;}
            }
        }
        return result.Task;
    }

    internal sealed class Failure {
        public Shot Shot;
        internal Task Copying;
        public readonly DateTime Captured=DateTime.Now;
        public Func<BitmapSource> Edited;
        public readonly HashSet<Drawing> Masks=new HashSet<Drawing>();
        public bool Disk,Clipboard,Quiet,Copied,SavedOriginal;
        public FileInfo Saved,Favorite;
        public string DiskError,CopyError,ImageError;
        public string Label {
            get {return Disk?(Clipboard?"Не сохранено и не скопировано":"Не удалось сохранить PNG"):"Не удалось скопировать";}
        }
        public FileInfo AvailableFile {get{return SavedOriginal && Favorite!=null?Favorite:Saved??Favorite;}}
        public string Detail {
            get {
                if(AvailableFile==Favorite && Favorite!=null)return "Копия в «Избранном» · "+Favorite.Name;
                if(Saved!=null)return (SavedOriginal && Masks.Count>0?"Исходный PNG сохранён · ":"PNG сохранён · ")+Saved.Name;
                return Copied?"Снимок скопирован в буфер":"Снимок доступен до выхода";
            }
        }
    }
    static readonly List<Failure> failures=new List<Failure>();
    static Failure visibleIssue;
    internal static event Action RecoveryChanged;
    public static bool CanRetry {get{return failures.Count>0;}}
    static void Retry(Failure job,string name){
        if(job.Shot.Preparing || !failures.Contains(job))return;
        job.Shot.Pending=Deliver(job,name);
    }
    static void Changed(Failure job){
        if(!job.Disk && !job.Clipboard || job.Shot.Recovery==null)failures.Remove(job);
        if(job==visibleIssue && notice!=null){
            if(failures.Contains(job))Notice(job);else notice.Close();
        }
        if(RecoveryChanged!=null)RecoveryChanged();
    }
    internal static void Preparing(Shot shot,bool active){
        shot.Preparing=active;
        if(failures.Contains(shot.Recovery) && RecoveryChanged!=null)RecoveryChanged();
    }
    internal static void Remember(Shot shot,Editor.Frame frame,BitmapSource rendered=null){
        var job=shot.Recovery;
        if(job==null)return;
        foreach(var mark in frame.Marks)if(Editor.Frame.IsCover(mark))job.Masks.Add(mark);
        if(job.Masks.Count==0 && rendered!=null){
            job.Edited=()=>rendered;
            return;
        }
        // Retry uses the current crop and edits, plus all privacy masks even after undo.
        var safe=new Editor.Frame(frame);
        foreach(var mask in job.Masks)if(!safe.Marks.Contains(mask))safe.Marks.Add(mask);
        job.Edited=()=>safe.Flatten(shot.Image);
    }
    internal static void Resolved(Shot shot,bool disk,bool copied,FileInfo favorite=null){
        var job=shot.Recovery;
        if(job==null)return;
        if(disk){job.Disk=false;job.Saved=shot.File;job.SavedOriginal=false;job.DiskError=null;}
        if(copied){job.Clipboard=false;job.Copied=true;job.CopyError=null;}
        if(favorite!=null)job.Favorite=favorite;
        if(!job.Disk && !job.Clipboard)shot.Recovery=null;
        if(failures.Contains(job))Changed(job);
    }
    static bool Confirm(Window owner,string detail){
        const MessageBoxButton buttons=MessageBoxButton.YesNo;
        const MessageBoxImage icon=MessageBoxImage.Warning;
        const MessageBoxResult choice=MessageBoxResult.No;
        return (owner==null?MessageBox.Show(detail,"ScreenPick",buttons,icon,choice):
            MessageBox.Show(owner,detail,"ScreenPick",buttons,icon,choice))==MessageBoxResult.Yes;
    }
    internal static bool ConfirmExit(Window owner=null,bool discard=false){
        if(Working)return false;
        if(!CanRetry)return true;
        var confirmed=failures.ToArray();
        var recover=discard?"":"Их можно восстановить в разделе «Снимки». ";
        if(!Confirm(owner,"Есть снимки с ошибками сохранения или копирования. "+recover+
            "Отказаться от незавершённых операций и продолжить?") || Working || failures.Exists(job=>Array.IndexOf(confirmed,job)<0))return false;
        if(discard){
            foreach(var job in failures)job.Shot.Recovery=null;
            failures.Clear();
            if(visibleIssue!=null && notice!=null)notice.Close();
            if(RecoveryChanged!=null)RecoveryChanged();
        }
        return true;
    }
    static void Discard(Failure job,Window owner){
        if(!failures.Contains(job) || job.Shot.Preparing ||
            !Confirm(owner,job.Detail+". Отказаться от незавершённых операций для этого снимка?"))return;
        if(!failures.Remove(job))return;
        job.Shot.Recovery=null;
        Changed(job);
    }
    static void SaveRecovery(Failure job,Window owner){
        if(!failures.Contains(job) || job.Shot.Preparing)return;
        try{
            var name=PickFile(owner);
            if(name!=null)Retry(job,name);
        }catch(Exception ex){
            job.DiskError=ex.Message;
            Notice(job);
        }
    }
    static int delivering;
    static Window dragSource;
    internal static bool Working {get{return delivering!=0 || dragSource!=null;}}
    internal static bool Busy {get{return Working || CanRetry;}}
    static void StartOutput(Failure job,BitmapSource image,string name){
        var shot=job.Shot;
        if(job.Disk || name!=null){
            try {shot.Writing=WriteAsync(image,name==null?Destination(shot.App):null,null,name);}
            catch(Exception ex){job.DiskError=ex.Message;}
        }
        if(job.Clipboard && name==null){
            try{job.Copying=Copy(image);}
            catch(Exception ex){job.CopyError=ex.Message;}
        }
    }
    static async Task Deliver(Failure job,string name,bool started=false){
        delivering++;
        var shot=job.Shot;
        try{
            if(failures.Remove(job))Changed(job);
            bool original=job.Edited==null;
            job.ImageError=null;
            if(!started)StartOutput(job,original?shot.Image:job.Edited(),name);
            if(job.Copying!=null){
                try {await job.Copying;job.Clipboard=false;job.Copied=true;job.CopyError=null;}
                catch(Exception ex){job.CopyError=ex.Message;}
                finally{job.Copying=null;}
            }
            if(shot.Writing!=null){
                try {shot.File=job.Saved=await shot.Writing;job.Disk=false;job.SavedOriginal=original;job.DiskError=null;}
                catch(Exception ex){job.DiskError=ex.Message;}
                finally {shot.Writing=null;}
            }
        }catch(Exception ex){job.ImageError=ex.Message;}
        finally{delivering--;}
        if(!job.Disk && !job.Clipboard){
            shot.Recovery=null;
            if(RecoveryChanged!=null)RecoveryChanged();
            return;
        }
        failures.Add(job);
        if(RecoveryChanged!=null)RecoveryChanged();
        Notice(job);
    }
    // A cold capture can start both outputs before the UI dispatcher is available.
    internal static Shot BeginPublish(BitmapSource frozen,bool quiet){
        var shot=new Shot(frozen);
        shot.Recovery=new Failure{Shot=shot,Disk=!ClipboardOnly,Clipboard=true,Quiet=quiet};
        StartOutput(shot.Recovery,frozen,null);
        return shot;
    }
    internal static void Track(Shot shot){
        shot.Pending=Deliver(shot.Recovery,null,true);
    }
    internal static Shot Publish(BitmapSource frozen,bool quiet){
        var shot=BeginPublish(frozen,quiet);
        Track(shot);
        return shot;
    }
    public static void Save(BitmapSource frozen,bool edit,bool quiet){
        var shot=Publish(frozen,quiet);
        if(edit)new Editor(new[]{shot}).Show();
        else Preview(shot,quiet);
    }
    internal static void Preview(Shot shot,bool quiet,Window prepared=null){
        if(PreviewMs>0)ShowThumb(shot,quiet,prepared);
        else Clear();
    }
    public static void Open(BitmapSource frozen){new Editor(new[]{new Shot(frozen)}).Show();}

    static readonly List<Shot> series=new List<Shot>();
    static Window preview,notice,recordingNotice;
    static DispatcherTimer life;
    internal static bool PopupVisible {get{return preview!=null || notice!=null || recordingNotice!=null;}}
    public static bool Hide(){
        bool visible=PopupVisible;
        if(preview!=null){preview.Close();preview=null;}
        if(life!=null && !life.IsEnabled)life.Start();
        if(notice!=null){notice.Close();notice=null;}
        if(recordingNotice!=null)recordingNotice.Close();
        // Keep the series until its timer expires even when hidden for the next capture.
        return visible;
    }
    static void Clear(){
        if(life!=null){life.Stop();life=null;}
        if(preview!=null){preview.Close();preview=null;}
        series.Clear();
    }
    internal static DoubleAnimation Arrive(double start,double end,int ms,IEasingFunction ease=null){
        return new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=ease??new CubicEase{EasingMode=EasingMode.EaseOut},
            FillBehavior=FillBehavior.Stop};
    }
    static void Press(ScaleTransform press,double scale){
        var change=Arrive(press.ScaleX,scale,125);
        change.FillBehavior=FillBehavior.HoldEnd;
        press.BeginAnimation(ScaleTransform.ScaleXProperty,change);
        press.BeginAnimation(ScaleTransform.ScaleYProperty,change);
    }
    internal static double PopupTop(Rect column,double height,bool bottom,IEnumerable<Rect> occupied){
        double y=bottom?column.Bottom-height:column.Top;
        foreach(var r in occupied.Where(r=>column.IntersectsWith(r)).OrderBy(r=>bottom?-r.Bottom:r.Top)){
            if(bottom?y>=r.Bottom+12:y+height+12<=r.Top)break;
            y=bottom?Math.Min(y,r.Top-height-12):Math.Max(y,r.Bottom+12);
        }
        return Math.Max(column.Top,Math.Min(column.Bottom-height,y));
    }
    static Window PopupWindow(FrameworkElement body){
        return new Window {Title="ScreenPick",ShowActivated=false,ShowInTaskbar=false,Topmost=true,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,Focusable=false,Content=body,Width=1,Height=1};
    }
    // The first HWND otherwise loads the graphics driver on the critical path.
    // This is the child's first window. Keep software rendering local to this small surface.
    internal static Window PreparePreview(){
        Window window=null;
        try{
            var previous=RenderOptions.ProcessRenderMode;
            try{
                RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
                window=PopupWindow(new Canvas());
                var handle=new WindowInteropHelper(window).EnsureHandle();
                HwndSource.FromHwnd(handle).CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
            }finally{RenderOptions.ProcessRenderMode=previous;}
            return window;
        }catch(Exception){
            // A window/driver failure must not abandon the pipe or a pending copy.
            if(window!=null)window.Close();
            return null;
        }
    }
    static Window Popup(FrameworkElement body,double w,double h,bool quiet,Point? release=null,Shot shot=null,Window prepared=null){
        var cursor=Forms.Cursor.Position;
        var origin=release??new Point(cursor.X,cursor.Y);
        var area=Forms.Screen.FromPoint(new System.Drawing.Point((int)origin.X,(int)origin.Y)).WorkingArea;
        double inset=Animate?17:0;
        body.Margin=new Thickness(inset);
        var window=prepared??PopupWindow(body);
        window.IsHitTestVisible=!quiet;
        window.Width=Math.Max(1,w+2*inset);window.Height=Math.Max(1,h+2*inset);
        window.Left=area.Left;window.Top=area.Top;
        var hwnd=new WindowInteropHelper(window).EnsureHandle();
        // Choose the release monitor in physical pixels before measuring its work area in DIPs.
        if(Forms.Screen.AllScreens.Length>1)SetWindowPos(hwnd,IntPtr.Zero,area.Left,area.Top,0,0,0x15);
        var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
        if(shot!=null){
            var size=ThumbSize(area.Width*scale.M11,area.Height*scale.M22,shot.Image.PixelWidth,shot.Image.PixelHeight);
            w=size.Width;h=size.Height+4*(series.Count-1);
            window.Width=w+2*inset;window.Height=h+2*inset;
            LayoutThumb(window,(Canvas)body,shot,quiet,size);
        }
        window.Left=(Corner&1)==0?area.Right*scale.M11-w-22-inset:area.Left*scale.M11+22-inset;
        var column=new Rect(window.Left+inset,area.Top*scale.M22+20,w,Math.Max(0,area.Height*scale.M22-40));
        // Skip the transparent animation margins when stacking notifications on this monitor.
        var occupied=new List<Rect>();
        foreach(var other in new[]{preview,notice,recordingNotice}){
            if(other==null || !other.IsVisible || Forms.Screen.FromHandle(new WindowInteropHelper(other).Handle).WorkingArea!=area)continue;
            double pad=((FrameworkElement)other.Content).Margin.Left;
            occupied.Add(new Rect(other.Left+pad,other.Top+pad,other.Width-2*pad,other.Height-2*pad));
        }
        window.Top=PopupTop(column,h,Corner<2,occupied)-inset;
        if(Animate && !(body is Canvas)){
            var rise=new TranslateTransform();
            body.RenderTransform=rise;
            rise.BeginAnimation(TranslateTransform.YProperty,Arrive(9,0,160));
            body.BeginAnimation(UIElement.OpacityProperty,Arrive(0,1,130));
        }
        SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|0x08000080|(quiet?0x20:0));
        window.Show();
        return window;
    }
    static Border StatusBody(string title,string detail){
        var body=new Border{CornerRadius=new CornerRadius(16),Background=new SolidColorBrush(Color.FromRgb(22,32,51)),
            Child=new TextBlock{Foreground=Brushes.White,FontSize=14,Margin=new Thickness(16,12,16,12),
                TextWrapping=TextWrapping.Wrap,
                TextTrimming=TextTrimming.CharacterEllipsis,Text=title+"\n"+detail},ToolTip=detail};
        body.Measure(new Size(368,190));
        return body;
    }
    internal static void Status(string title,string detail,bool recording=false){
        if(recording){
            if(recordingNotice!=null)recordingNotice.Close();
        }else if(notice!=null)return;
        var body=StatusBody(title,detail);
        double height=Math.Max(68,Math.Ceiling(body.DesiredSize.Height));
        var window=Popup(body,368,height,false);
        if(recording)recordingNotice=window;else notice=window;
        window.Title=title;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(recording?9:4)};
        window.Closed+=delegate{timer.Stop();if(window==notice)notice=null;if(window==recordingNotice)recordingNotice=null;};
        timer.Tick+=delegate{window.Close();};
        body.MouseLeftButtonUp+=delegate{window.Close();};
        timer.Start();
    }
    static void Notice(Failure issue){
        if(notice!=null)notice.Close();
        var panel=RecoveryIssue(issue,true);
        foreach(var child in panel.Children){
            var text=child as TextBlock;
            if(text!=null)text.Foreground=Brushes.White;
        }
        var body=new Border{CornerRadius=new CornerRadius(16),Background=new SolidColorBrush(Color.FromRgb(41,37,48)),
            Padding=new Thickness(12),Child=panel};
        body.Measure(new Size(368,double.PositiveInfinity));
        var window=notice=Popup(body,368,Math.Ceiling(body.DesiredSize.Height),issue.Quiet,issue.Shot.Release);
        window.Title="ScreenPick · Ошибка сохранения или копирования";
        visibleIssue=issue;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(9)};
        window.Closed+=delegate{timer.Stop();if(window==notice){notice=null;visibleIssue=null;}};
        timer.Tick+=delegate{window.Close();};
        body.MouseEnter+=delegate{timer.Stop();};
        body.MouseLeave+=delegate{timer.Start();};
        timer.Start();
    }
    const string RecoveryButton=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
        <Border x:Name='box' Background='#38465F' BorderThickness='2' BorderBrush='Transparent'
                CornerRadius='9' Padding='{TemplateBinding Padding}'>
            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#485C7B'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#9FCAFF'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='box' Property='Opacity' Value='.7'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='box' Property='Opacity' Value='.55'/></Trigger>
        </ControlTemplate.Triggers>
    </ControlTemplate>";
    static StackPanel RecoveryIssue(Failure issue,bool popup){
        var rows=new StackPanel {Margin=popup?new Thickness(0):new Thickness(5,9,5,9)};
        var reason=string.Join("\n",new[]{issue.DiskError,issue.CopyError,issue.ImageError}).Trim();
        var saved=issue.AvailableFile;
        string title=popup?issue.Label:issue.Label+" · "+issue.Captured.ToString("HH:mm:ss.fff");
        rows.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold,ToolTip=reason});
        rows.Children.Add(new TextBlock{Text=issue.Detail,TextTrimming=TextTrimming.CharacterEllipsis,
            ToolTip=saved==null?reason:saved.FullName});
        if(popup && issue.Quiet){
            rows.Children.Add(new TextBlock{Text="Действия доступны в разделе «Снимки»",Margin=new Thickness(0,8,0,0)});
            return rows;
        }
        var actions=new WrapPanel{Margin=new Thickness(0,7,0,0)};
        rows.Children.Add(actions);
        var template=popup && !SystemParameters.HighContrast?
            (ControlTemplate)System.Windows.Markup.XamlReader.Parse(RecoveryButton):null;
        Action<string,Action> add=delegate(string text,Action action){
            var button=new Button{Content=text,MinHeight=25,Padding=new Thickness(7,2,7,2),Margin=new Thickness(0,0,6,0)};
            if(template!=null){
                button.Template=template;button.Foreground=Brushes.White;button.MinHeight=32;
                button.FontSize=13;button.Cursor=Cursors.Hand;button.FocusVisualStyle=null;
            }
            button.Click+=delegate{action();};
            actions.Children.Add(button);
        };
        add("Повторить",delegate{Retry(issue,null);});
        if(issue.Disk || issue.Saved==null && issue.Favorite==null)
            add("Сохранить как…",delegate{SaveRecovery(issue,Window.GetWindow(rows));});
        add("Отказаться…",delegate{Discard(issue,Window.GetWindow(rows));});
        Action sync=delegate{actions.IsEnabled=!issue.Shot.Preparing;};
        rows.Loaded+=delegate{RecoveryChanged+=sync;sync();};
        rows.Unloaded+=delegate{RecoveryChanged-=sync;};
        sync();
        return rows;
    }
    internal static FrameworkElement RecoveryOptions(){
        var panel=new StackPanel();
        Action render=delegate{
            panel.Children.Clear();
            panel.Visibility=CanRetry?Visibility.Visible:Visibility.Collapsed;
            foreach(var issue in failures)panel.Children.Add(RecoveryIssue(issue,false));
        };
        panel.Loaded+=delegate{RecoveryChanged+=render;render();};
        panel.Unloaded+=delegate{RecoveryChanged-=render;};
        render();
        return panel;
    }
    internal static Size ThumbSize(double workWidth,double workHeight,int width,int height){
        double limit=Math.Max(160,Math.Min(312,Math.Min(workWidth/8,workHeight*.24)));
        double w=Math.Max(1,Math.Min(limit,workWidth-44));
        double h=Math.Max(1,Math.Min(limit*.64,workHeight-48));
        double factor=Math.Max(0,Math.Min((w-6)/width,(h-8)/height));
        return new Size(Math.Min(w,Math.Max(68,Math.Round(width*factor)+6)),
            Math.Min(h,Math.Max(54,Math.Round(height*factor)+8)));
    }
    static void ShowThumb(Shot shot,bool quiet,Window prepared){
        if(preview!=null)preview.Close();
        if(life!=null)life.Stop();
        series.Insert(0,shot);
        if(series.Count>3)series.RemoveAt(3);
        var body=prepared==null?new Canvas():(Canvas)prepared.Content;
        body.Cursor=Cursors.Hand;body.UseLayoutRounding=true;
        if(!quiet)body.ToolTip="Открыть в редакторе или перетащить";
        preview=Popup(body,0,0,quiet,shot.Release,shot,prepared);
    }
    static void LayoutThumb(Window window,Canvas body,Shot shot,bool quiet,Size size){
        bool bottom=Corner<2,contrast=SystemParameters.HighContrast;
        double w=size.Width,h=size.Height,top=bottom?4*(series.Count-1):0;
        Brush rim=contrast?SystemColors.WindowTextBrush:new SolidColorBrush(Color.FromArgb(105,211,224,246));
        // Rear cards suggest the series without rendering or exposing previous captures.
        for(int i=series.Count-1;i>0;i--){
            var border=new Border{Width=Math.Max(1,w-i*18),Height=h,CornerRadius=new CornerRadius(13),
                BorderThickness=new Thickness(contrast?1:0),BorderBrush=rim,
                Background=contrast?SystemColors.WindowBrush:new SolidColorBrush(i==1?Color.FromRgb(55,76,113):Color.FromRgb(80,99,130))};
            Canvas.SetLeft(border,i*9);Canvas.SetTop(border,top+(bottom?-4:4)*i);
            body.Children.Add(border);
        }
        var inner=new Grid();
        inner.Children.Add(new Border{CornerRadius=new CornerRadius(10),Margin=new Thickness(2,bottom?4:2,2,bottom?2:4),
            Background=new ImageBrush(shot.Image){Stretch=Stretch.Uniform}});
        if(!contrast){
            var edge=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            edge.GradientStops.Add(new GradientStop(Color.FromRgb(100,147,248),0));
            edge.GradientStops.Add(new GradientStop(Color.FromRgb(70,200,251),.5));
            edge.GradientStops.Add(new GradientStop(Color.FromRgb(64,231,189),1));
            var fade=new LinearGradientBrush{StartPoint=new Point(0,bottom?0:1),EndPoint=new Point(0,bottom?1:0)};
            fade.GradientStops.Add(new GradientStop(Colors.White,0));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent,1));
            inner.Children.Add(new Border{Height=28,BorderThickness=new Thickness(1.8,bottom?2.5:0,1.8,bottom?0:2.5),
                CornerRadius=bottom?new CornerRadius(14,14,0,0):new CornerRadius(0,0,14,14),Margin=new Thickness(-1),
                VerticalAlignment=bottom?VerticalAlignment.Top:VerticalAlignment.Bottom,BorderBrush=edge,OpacityMask=fade});
        }
        var front=new Border{Width=w,Height=h,CornerRadius=new CornerRadius(14),Child=inner,
            BorderThickness=new Thickness(1),BorderBrush=rim,
            Background=contrast?SystemColors.WindowBrush:new SolidColorBrush(Color.FromRgb(23,32,52))};
        Canvas.SetTop(front,top);body.Children.Add(front);
        RenderOptions.SetBitmapScalingMode(front,BitmapScalingMode.LowQuality);
        bool motion=Animate && SystemParameters.ClientAreaAnimation && !contrast && PreviewMs>=400;
        int enter=Math.Min(250,PreviewMs*2/5),exit=Math.Min(145,PreviewMs/4);
        ScaleTransform press=null;
        Action<bool> move=null;
        var timer=life=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(PreviewMs)};
        bool leaving=false;
        if(motion){
            // Keep both sides moving inward even when a wide card grows around its centre.
            const double initial=.92;
            double dx=((Corner&1)==0?1:-1)*Math.Max(10,w*(1-initial)*.5+2),dy=bottom?12:-12;
            var slide=new TranslateTransform(dx,dy);
            var zoom=new ScaleTransform(initial,initial);
            press=new ScaleTransform();
            body.CacheMode=new BitmapCache();
            body.Opacity=.6;
            body.RenderTransformOrigin=new Point(.5,.5);
            body.RenderTransform=new TransformGroup{Children={press,zoom,slide}};
            move=delegate(bool hide){
                leaving=hide;
                int ms=hide?exit:enter;
                double target=hide?initial:1;
                var ease=new QuadraticEase{EasingMode=EasingMode.EaseOut};
                var x=Arrive(slide.X,hide?dx:0,ms,ease);
                var y=Arrive(slide.Y,hide?dy:0,ms,ease);
                var sizeChange=Arrive(zoom.ScaleX,target,ms,ease);
                var fade=Arrive(body.Opacity,hide?0:1,hide?ms:Math.Min(ms,120),ease);
                if(hide)fade.Completed+=delegate{if(leaving && window==preview)Clear();};
                slide.BeginAnimation(TranslateTransform.XProperty,x);
                slide.BeginAnimation(TranslateTransform.YProperty,y);
                zoom.BeginAnimation(ScaleTransform.ScaleXProperty,sizeChange);
                zoom.BeginAnimation(ScaleTransform.ScaleYProperty,sizeChange);
                body.BeginAnimation(UIElement.OpacityProperty,fade);
                slide.X=hide?dx:0;slide.Y=hide?dy:0;
                zoom.ScaleX=zoom.ScaleY=target;body.Opacity=hide?0:1;
            };
        }
        timer.Tick+=delegate{
            timer.Stop();
            if(window!=preview){if(timer==life)Clear();return;}
            if(!motion){Clear();return;}
            move(true);
        };
        // A cold HWND can take longer to create than the entire entrance.
        EventHandler start=null;
        start=delegate{
            window.ContentRendered-=start;
            if(!window.IsVisible || timer!=life)return;
            if(motion)move(false);
            if(quiet || (!body.IsMouseOver && !body.IsMouseCaptured && window!=dragSource))timer.Start();
        };
        window.ContentRendered+=start;
        if(quiet)return;
        Point anchor=new Point();
        body.MouseEnter+=delegate{
            timer.Stop();
            if(leaving)move(false);
        };
        body.MouseLeave+=delegate{if(window==preview && window!=dragSource && !body.IsMouseCaptured)timer.Start();};
        body.MouseRightButtonUp+=delegate{Clear();};
        body.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            anchor=e.GetPosition(window);
            if(!body.CaptureMouse())return;
            timer.Stop();
            if(motion)Press(press,.97);
        };
        body.LostMouseCapture+=delegate{
            if(motion)Press(press,1);
            if(window==preview && window!=dragSource && !body.IsMouseOver)timer.Start();
        };
        body.MouseLeftButtonUp+=delegate{
            if(!body.IsMouseCaptured)return;
            body.ReleaseMouseCapture();
            var group=series.ToArray();
            var from=body.PointToScreen(new Point(w*.5,top+h*.5));
            var editor=new Editor(group,from);
            Clear();
            editor.Show();
        };
        body.MouseMove+=async delegate(object sender,MouseEventArgs e){
            if(dragSource!=null || !body.IsMouseCaptured || (e.GetPosition(window)-anchor).Length<6)return;
            // DoDragDrop pumps messages, including MouseLeave and the session idle timer.
            dragSource=window;
            try {
                timer.Stop();
                body.ReleaseMouseCapture();
                var file=shot.File;
                if(shot.Writing!=null){
                    try {file=await shot.Writing;}
                    catch(Exception){file=null;} // Deliver handles the error. Image drag is still available.
                }
                if(window!=preview || Mouse.LeftButton!=MouseButtonState.Pressed)return;
                var data=new DataObject();
                if(Current(file))data.SetData(DataFormats.FileDrop,new[]{file.FullName});
                data.SetImage(shot.Image);
                DragDrop.DoDragDrop(body,data,DragDropEffects.Copy);
            } catch(Exception){body.ToolTip="Не удалось перетащить. Откройте снимок в редакторе.";}
            finally {
                dragSource=null;
                if(window==preview && !body.IsMouseOver)timer.Start();
            }
        };
    }
}
