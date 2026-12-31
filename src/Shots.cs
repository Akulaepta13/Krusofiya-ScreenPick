using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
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
    static bool animate=true;
    static event Action MotionChanged;
    public static bool Animate {
        get{return animate;}
        set{if(animate!=value){animate=value;var changed=MotionChanged;if(changed!=null)changed();}}
    }
    internal static bool MotionAllowed {get{return Animate && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;}}

    internal static void WatchMotion(Window window,Action reduce){
        Action changed=delegate{if(!MotionAllowed)reduce();};
        System.ComponentModel.PropertyChangedEventHandler system=delegate(object sender,System.ComponentModel.PropertyChangedEventArgs args){
            if(args.PropertyName!="ClientAreaAnimation" && args.PropertyName!="HighContrast")return;
            if(window.Dispatcher.CheckAccess())changed();
            else window.Dispatcher.BeginInvoke((Action)(()=>{if(window.IsVisible)changed();}));
        };
        MotionChanged+=changed;
        SystemParameters.StaticPropertyChanged+=system;
        window.Closed+=delegate{MotionChanged-=changed;SystemParameters.StaticPropertyChanged-=system;};
    }
    // A thumbnail can open the editor before the capture window is constructed.
    static string theme="system";
    internal static event Action ThemeChanged;
    internal static string Theme {
        get{return theme;}
        set{
            string next=value=="light" || value=="dark"?value:"system";
            if(theme==next)return;
            theme=next;
            var changed=ThemeChanged;
            if(changed!=null)changed();
        }
    }
    static Windows.UI.ViewManagement.UISettings systemColors;
    internal static Windows.UI.ViewManagement.UISettings SystemPalette {
        get{return systemColors??(systemColors=new Windows.UI.ViewManagement.UISettings());}
    }
    internal static bool LightTheme {
        get{return SystemParameters.HighContrast || theme=="system"
            ?SystemPalette.GetColorValue(Windows.UI.ViewManagement.UIColorType.Foreground).G<128:theme=="light";}
    }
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
        public readonly ImageBrush Video;
        public readonly System.Drawing.Size FrameSize;
        public readonly string App=SourceApp;
        public readonly Point? Release=Origin;
        public FileInfo File;
        public Task<FileInfo> Writing;
        public Task Pending=Task.FromResult(true);
        internal Failure Recovery;
        internal bool Preparing;
        public Shot(BitmapSource image){
            Image=image;
            FrameSize=new System.Drawing.Size(image.PixelWidth,image.PixelHeight);
        }
        internal Shot(FileInfo video,System.Drawing.Size size){
            File=video;FrameSize=size;Release=null;
            Video=new ImageBrush{Stretch=Stretch.UniformToFill};
        }
        internal DataObject DragData(FileInfo file){
            var data=new DataObject();
            if(Current(file))data.SetData(DataFormats.FileDrop,new[]{file.FullName});
            else if(Video!=null)throw new FileNotFoundException();
            if(Video==null)data.SetImage(Image);
            return data;
        }
    }
    internal static string Name(){
        return "ScreenPick "+DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff")+".png";
    }
    internal static string PickFile(Window owner){
        var picker=new SaveFileDialog{FileName=Name(),DefaultExt=".png",Filter=Ui.T("Изображение PNG|*.png"),OverwritePrompt=false};
        if((owner==null?picker.ShowDialog():picker.ShowDialog(owner))!=true)return null;
        if(!string.Equals(Path.GetExtension(picker.FileName),".png",StringComparison.OrdinalIgnoreCase) || File.Exists(picker.FileName))
            throw new IOException(Ui.T("Выберите новое имя файла с расширением .png."));
        return picker.FileName;
    }
    internal static bool Current(FileInfo saved){
        if(saved==null)return false;
        var now=new FileInfo(saved.FullName);
        return now.Exists && (now.Attributes&FileAttributes.ReparsePoint)==0 &&
            now.Length==saved.Length && now.CreationTimeUtc==saved.CreationTimeUtc &&
            now.LastWriteTimeUtc==saved.LastWriteTimeUtc;
    }
    // Only move a copy created for this frame. Check and rename on the same handle.
    internal sealed class FavoriteCopy {
        [StructLayout(LayoutKind.Sequential)]
        struct FileIdentity {
            public uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WrittenLow,WrittenHigh;
            public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileIdentity info);
        [DllImport("kernel32.dll")]
        static extern bool SetFileInformationByHandle(SafeFileHandle file,int kind,byte[] info,int size);
        readonly string home;
        FileIdentity created;
        byte[] digest;
        internal FileInfo File;
        internal bool Starred=true;
        internal readonly string DirectoryName;
        internal FavoriteCopy(string folder){
            if(!Path.IsPathRooted(folder))throw new IOException();
            home=Path.GetFullPath(folder);
            // Reuse the existing folder across upgrades and Windows language changes.
            string ru=Path.Combine(home,"Избранное"),en=Path.Combine(home,"Favorites");
            string preferred=Ui.Russian?ru:en,other=Ui.Russian?en:ru;
            DirectoryName=!Directory.Exists(preferred) && Directory.Exists(other)?other:preferred;
        }
        internal void CheckDirectory(){
            for(var dir=new DirectoryInfo(DirectoryName);dir!=null;dir=dir.Parent)
                if(dir.Exists && (dir.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException();
        }
        internal void Identify(FileStream stream){
            stream.Position=0;
            if(!GetFileInformationByHandle(stream.SafeFileHandle,out created))throw new IOException();
            using(var sha=SHA256.Create())digest=sha.ComputeHash(stream);
        }
        internal FileInfo Move(string folder){
            if(!string.Equals(home,Path.GetFullPath(folder),StringComparison.OrdinalIgnoreCase))throw new IOException();
            CheckDirectory();
            // GENERIC_READ | DELETE, shared reads only, open links themselves rather than their targets.
            using(var handle=CreateFile(File.FullName,0x80010000,1,IntPtr.Zero,3,0x00200000,IntPtr.Zero)){
                if(handle.IsInvalid){
                    int error=Marshal.GetLastWin32Error();
                    if(error==2 || error==3)return null;
                    throw new IOException();
                }
                FileIdentity now;
                if(!GetFileInformationByHandle(handle,out now))throw new IOException();
                if(now.Volume!=created.Volume || now.IndexHigh!=created.IndexHigh || now.IndexLow!=created.IndexLow ||
                    now.Links!=1 || !Current(File))return null;
                using(var input=new FileStream(handle,FileAccess.Read))
                using(var sha=SHA256.Create()){
                    if(!digest.SequenceEqual(sha.ComputeHash(input)))return null;
                    string destination=Starred?home:DirectoryName;
                    Directory.CreateDirectory(destination);
                    var next=new FileInfo(Path.Combine(destination,Path.GetFileNameWithoutExtension(Name())+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".png"));
                    var name=System.Text.Encoding.Unicode.GetBytes(next.FullName);
                    // FILE_RENAME_INFO starts with ReplaceIfExists=false and RootDirectory=NULL.
                    int lengthOffset=2*IntPtr.Size;
                    var data=new byte[lengthOffset+4+name.Length+2];
                    BitConverter.GetBytes(name.Length).CopyTo(data,lengthOffset);
                    name.CopyTo(data,lengthOffset+4);
                    if(!SetFileInformationByHandle(handle,3,data,data.Length))throw new IOException();
                    next.Refresh();
                    return next;
                }
            }
        }
    }
    // A burst should not start a full-resolution PNG compressor on every CPU core.
    static readonly SemaphoreSlim encoderSlot=new SemaphoreSlim(1,1);
    internal static async Task<FileInfo> WriteAsync(BitmapSource image,string directory,FileInfo previous,string name,FavoriteCopy favorite=null){
        await encoderSlot.WaitAsync().ConfigureAwait(false);
        try {return await Task.Run(()=>Write(image,directory,previous,name,favorite)).ConfigureAwait(false);}
        finally {encoderSlot.Release();}
    }

    // Write next to the destination. Neither a failed encoder nor a full disk damages the original.
    internal static FileInfo Write(BitmapSource image,string directory,FileInfo previous,string explicitName,FavoriteCopy favorite=null){
        if(favorite!=null)favorite.CheckDirectory();
        bool named=explicitName!=null;
        bool replace=!named && previous!=null && Current(previous);
        string target=named?explicitName:replace?previous.FullName:Path.Combine(directory,Name());
        if(!Path.IsPathRooted(target))throw new IOException(Ui.T("Выберите папку с полным путём."));
        directory=Path.GetDirectoryName(target);
        Directory.CreateDirectory(directory);
        var temp=Path.Combine(directory,"."+Guid.NewGuid().ToString("N")+".tmp");
        bool created=false;
        try {
            using(var stream=new FileStream(temp,FileMode.CreateNew,favorite==null?FileAccess.Write:FileAccess.ReadWrite,FileShare.None)){
                created=true;
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                encoder.Save(stream);
                if(favorite!=null)favorite.Identify(stream);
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
    [DllImport("ole32.dll")]
    static extern int OleFlushClipboard();

    // Runs only on the dedicated STA. After publication another application
    // can open the data and wait for this thread to render it. Pump those
    // requests while waiting to persist the image. Never publish it twice.
    static void CopyImage(BitmapSource image){
#if SHOTS_TEST
        Clipboard.SetImage(image);
#else
        var data=new DataObject();
        data.SetImage(image);
        Clipboard.SetDataObject(data,false);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        for(;;){
            int hr=OleFlushClipboard();
            if(hr>=0)return;
            if(hr!=unchecked((int)0x800401D0) || clock.ElapsedMilliseconds>=850)
                Marshal.ThrowExceptionForHR(hr);
            Forms.Application.DoEvents();
            Thread.Sleep(12);
            if(!Clipboard.IsCurrent(data))throw new IOException(Ui.T("Содержимое буфера обмена изменилось."));
        }
#endif
    }
    internal static Task Copy(BitmapSource image){
        var result=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock(copies){
            copies.Enqueue(delegate{
                try {
                    CopyImage(image);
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
            get {return Disk?(Clipboard?Ui.T("Не сохранено и не скопировано"):Ui.T("Не удалось сохранить PNG")):Ui.T("Не удалось скопировать");}
        }
        public FileInfo AvailableFile {get{return SavedOriginal && Favorite!=null?Favorite:Saved??Favorite;}}
        public string Detail {
            get {
                if(AvailableFile==Favorite && Favorite!=null)return Ui.T("Копия в «Избранном»");
                if(Saved!=null)return SavedOriginal && Masks.Count>0?Ui.T("Исходный PNG сохранён"):Ui.T("PNG сохранён");
                return Copied?Ui.T("Снимок скопирован в буфер"):Ui.T("Снимок доступен до выхода");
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
    internal static void FavoriteChanged(Shot shot,FileInfo previous,FileInfo favorite){
        var job=shot.Recovery;
        if(job==null || favorite==null && job.Favorite!=previous)return;
        job.Favorite=favorite;
        if(failures.Contains(job))Changed(job);
    }
    internal static void Resolved(Shot shot,bool disk,bool copied){
        var job=shot.Recovery;
        if(job==null)return;
        if(disk){job.Disk=false;job.Saved=shot.File;job.SavedOriginal=false;job.DiskError=null;}
        if(copied){job.Clipboard=false;job.Copied=true;job.CopyError=null;}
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
        var recover=discard?"":Ui.T("Их можно восстановить в разделе «Снимки». ");
        if(!Confirm(owner,Ui.T("Есть снимки с ошибками сохранения или копирования. ")+recover+
            Ui.T("Отказаться от незавершённых операций и продолжить?")) || Working || failures.Exists(job=>Array.IndexOf(confirmed,job)<0))return false;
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
            !Confirm(owner,job.Detail+Ui.T(". Отказаться от незавершённых операций для этого снимка?")))return;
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
        else{
            if(prepared!=null)prepared.Close();
            foreach(var stack in ThumbStacks())stack.KeepPin();
        }
    }
    internal static bool PreviewVideo(string path,System.Drawing.Size size,bool quiet){
        if(PreviewMs<=0)return false;
        try{
            var file=new FileInfo(path);
            if(!file.Extension.Equals(".mp4",StringComparison.OrdinalIgnoreCase) || !file.Exists || file.Length==0)return false;
            var shot=new Shot(file,size);
            Preview(shot,quiet);
            shot.Pending=LoadPoster(shot);
            return true;
        }catch(Exception){return false;} // Keep the saved-file notification if the popup failed.
    }
    [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory {
        void GetImage(System.Drawing.Size size,int flags,out IntPtr bitmap);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr bitmap);
    static BitmapSource VideoFrame(string path){
        const int thumbnailOnly=8;
        var iid=typeof(IShellItemImageFactory).GUID;
        IShellItemImageFactory factory;
        SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out factory);
        IntPtr bitmap=IntPtr.Zero;
        try{
            factory.GetImage(new System.Drawing.Size(480,480),thumbnailOnly,out bitmap);
            var image=Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }finally{
            if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
            Marshal.ReleaseComObject(factory);
        }
    }
    static async Task LoadPoster(Shot shot){
        try{
            // Update this brush only. Never reopen a dismissed popup.
            shot.Video.ImageSource=await Task.Run(()=>VideoFrame(shot.File.FullName));
        }catch(Exception){ /* The play button and file drop also work without a Windows thumbnail provider. */ }
    }
    public static void Open(BitmapSource frozen){new Editor(new[]{new Shot(frozen)}).Show();}

    static Window notice,recordingNotice;
    static ThumbStack thumbnails,otherPin;
    static ThumbCard pinned;
    static DispatcherTimer life;
    static ThumbStack[] ThumbStacks(){
        if(thumbnails==null)return otherPin==null?new ThumbStack[0]:new[]{otherPin};
        return otherPin==null?new[]{thumbnails}:new[]{thumbnails,otherPin};
    }
    internal static bool PopupVisible {get{return notice!=null || recordingNotice!=null || ThumbStacks().Any(s=>s.Window.IsVisible);}}
    public static bool Hide(){
        bool visible=PopupVisible;
        foreach(var stack in ThumbStacks())stack.Hide();
        if(notice!=null){notice.Close();notice=null;}
        if(recordingNotice!=null)recordingNotice.Close();
        PlanThumbs();
        return visible;
    }
    internal static void RestorePinned(){
        var stack=ThumbStacks().FirstOrDefault(s=>s.Cards.Contains(pinned));
        if(stack==null || stack.Window.IsVisible)return;
        stack.OnlyPin=true;
        stack.Layout(0);
        try{stack.Show();}
        catch(InvalidOperationException){stack.Window.Close();}
        PlanThumbs();
    }
    // WPF can paint a new layout before its first animation tick. Apply the
    // starting value now, then count elapsed time from this input, even after idle.
    internal static void StartMotion(IAnimatable target,DependencyProperty property,AnimationTimeline animation){
        var clock=animation.CreateClock();
        target.ApplyAnimationClock(property,clock);
        clock.Controller.SeekAlignedToLastTick(TimeSpan.Zero,TimeSeekOrigin.BeginTime);
        clock.Controller.Begin();
    }
    internal static DoubleAnimation Arrive(double start,double end,int ms,IEasingFunction ease=null){
        return new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){
            EasingFunction=ease??new CubicEase{EasingMode=EasingMode.EaseOut},
            FillBehavior=FillBehavior.Stop};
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
    static Window Popup(FrameworkElement body,double w,double h,bool quiet,Point? release=null){
        var cursor=Forms.Cursor.Position;
        var origin=release??new Point(cursor.X,cursor.Y);
        var area=Forms.Screen.FromPoint(new System.Drawing.Point((int)origin.X,(int)origin.Y)).WorkingArea;
        bool motion=MotionAllowed;
        double inset=motion?17:0;
        body.Margin=new Thickness(inset);
        var window=PopupWindow(body);
        window.IsHitTestVisible=!quiet;
        window.Width=Math.Max(1,w+2*inset);window.Height=Math.Max(1,h+2*inset);
        window.Left=area.Left;window.Top=area.Top;
        var hwnd=new WindowInteropHelper(window).EnsureHandle();
        // Choose the release monitor in physical pixels before measuring its work area in DIPs.
        if(Forms.Screen.AllScreens.Length>1)SetWindowPos(hwnd,IntPtr.Zero,area.Left,area.Top,0,0,0x15);
        var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
        var work=new Rect(area.Left*scale.M11,area.Top*scale.M22,area.Width*scale.M11,area.Height*scale.M22);
        var column=new Rect((Corner&1)==0?work.Right-w-22:work.Left+22,work.Top+20,w,Math.Max(0,work.Height-40));
        window.Left=column.X-inset;
        // Skip the transparent animation margins when stacking notifications on this monitor.
        var occupied=PopupObstacles(area).Concat(ThumbStacks().Where(s=>s.Monitor==area &&
            (s.Window.IsVisible || s.Cards.Contains(pinned))).Select(s=>s.Occupied));
        window.Top=PopupTop(column,h,Corner<2,occupied)-inset;
        if(motion){
            var rise=new TranslateTransform(0,5);
            body.RenderTransform=rise;
            body.Opacity=.85;
            Action settle=delegate{
                rise.BeginAnimation(TranslateTransform.YProperty,null);rise.Y=0;
                body.BeginAnimation(UIElement.OpacityProperty,null);body.Opacity=1;
            };
            WatchMotion(window,settle);
            EventHandler start=null;
            start=delegate{
                window.ContentRendered-=start;
                if(!MotionAllowed){settle();return;}
                var shift=Arrive(rise.Y,0,135);
                var opacity=Arrive(body.Opacity,1,90);
                shift.FillBehavior=opacity.FillBehavior=FillBehavior.HoldEnd;
                shift.Completed+=delegate{settle();};
                rise.BeginAnimation(TranslateTransform.YProperty,shift);
                body.BeginAnimation(UIElement.OpacityProperty,opacity);
            };
            window.ContentRendered+=start;
        }
        SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|0x08000080|(quiet?0x20:0));
        try{window.Show();}
        catch{window.Close();throw;}
        return window;
    }
    static IEnumerable<Rect> PopupObstacles(System.Drawing.Rectangle monitor){
        foreach(var window in new[]{notice,recordingNotice}){
            if(window==null || !window.IsVisible ||
                Forms.Screen.FromHandle(new WindowInteropHelper(window).Handle).WorkingArea!=monitor)continue;
            double pad=((FrameworkElement)window.Content).Margin.Left;
            yield return new Rect(window.Left+pad,window.Top+pad,window.Width-2*pad,window.Height-2*pad);
        }
    }
    static Border NoticeBody(FrameworkElement content){
        bool high=SystemParameters.HighContrast,light=LightTheme;
        var body=new Border{CornerRadius=new CornerRadius(16),Child=content,
            Background=high?SystemColors.WindowBrush:FrozenBrush(light?Color.FromRgb(246,248,252):Color.FromRgb(22,32,51)),
            BorderThickness=new Thickness(1),BorderBrush=high?SystemColors.WindowTextBrush:
                FrozenBrush(light?Color.FromRgb(218,225,236):Color.FromRgb(51,65,88))};
        TextElement.SetForeground(body,high?SystemColors.WindowTextBrush:light?FrozenBrush(Color.FromRgb(25,27,32)):Brushes.White);
        return body;
    }
    static void ExpirePopup(Window window,int seconds,bool pauseOnHover){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(seconds)};
        bool leaving=false;
        Action finish=delegate{if(leaving && window.IsVisible)window.Close();};
        WatchMotion(window,finish);
        window.Closed+=delegate{timer.Stop();};
        timer.Tick+=delegate{
            timer.Stop();
            leaving=true;
            if(!MotionAllowed){finish();return;}
            var fade=Arrive(window.Opacity,0,140,new SineEase{EasingMode=EasingMode.EaseInOut});
            fade.FillBehavior=FillBehavior.HoldEnd;
            fade.Completed+=delegate{finish();};
            window.BeginAnimation(Window.OpacityProperty,fade);
        };
        if(pauseOnHover){
            var body=(FrameworkElement)window.Content;
            body.MouseEnter+=delegate{
                timer.Stop();
                if(!leaving)return;
                leaving=false;
                window.BeginAnimation(Window.OpacityProperty,MotionAllowed?Arrive(window.Opacity,1,75):null);
            };
            body.MouseLeave+=delegate{if(window.IsVisible)timer.Start();};
            if(body.IsMouseOver)return;
        }
        timer.Start();
    }
    static Border StatusBody(string title,string detail){
        var body=NoticeBody(new TextBlock{FontSize=14,Margin=new Thickness(16,12,16,12),
                TextWrapping=TextWrapping.Wrap,
                TextTrimming=TextTrimming.CharacterEllipsis,Text=title+"\n"+detail});
        body.ToolTip=detail;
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
        window.Closed+=delegate{if(window==notice)notice=null;if(window==recordingNotice)recordingNotice=null;};
        body.MouseLeftButtonUp+=delegate{window.Close();};
        ExpirePopup(window,recording?9:4,false);
    }
    static void Notice(Failure issue){
        if(notice!=null)notice.Close();
        var panel=RecoveryIssue(issue,true);
        var body=NoticeBody(panel);
        body.Padding=new Thickness(12);
        body.Measure(new Size(368,double.PositiveInfinity));
        var window=notice=Popup(body,368,Math.Ceiling(body.DesiredSize.Height),issue.Quiet,issue.Shot.Release);
        window.Title=Ui.T("ScreenPick · Ошибка сохранения или копирования");
        ScreenPick.KeyboardCue.Track(window);
        visibleIssue=issue;
        window.Closed+=delegate{if(window==notice){notice=null;visibleIssue=null;}};
        ExpirePopup(window,9,true);
    }
    const string RecoveryButton=@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
        <Grid>
            <Border x:Name='box' Background='#29464D' BorderThickness='2' BorderBrush='Transparent'
                    CornerRadius='9' Padding='{TemplateBinding Padding}'>
                <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
            </Border>
            <Border x:Name='ring' Visibility='Hidden' BorderThickness='2' CornerRadius='9' BorderBrush='#B6EFEB'/>
        </Grid>
        <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#386269'/></Trigger>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='ring' Property='Visibility' Value='{DynamicResource KeyboardCue}'/></Trigger>
            <Trigger Property='IsPressed' Value='True'><Setter TargetName='box' Property='Opacity' Value='.7'/></Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter TargetName='box' Property='Opacity' Value='.55'/></Trigger>
        </ControlTemplate.Triggers>
    </ControlTemplate>";
    static StackPanel RecoveryIssue(Failure issue,bool popup){
        var rows=new StackPanel {Margin=popup?new Thickness(0):new Thickness(5,9,5,9)};
        string title=popup?issue.Label:issue.Label+" · "+issue.Captured.ToString("HH:mm:ss.fff");
        rows.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold});
        rows.Children.Add(new TextBlock{Text=issue.Detail,TextTrimming=TextTrimming.CharacterEllipsis});
        if(popup && issue.Quiet){
            rows.Children.Add(new TextBlock{Text=Ui.T("Действия доступны в разделе «Снимки»"),Margin=new Thickness(0,8,0,0)});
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
        add(Ui.T("Повторить"),delegate{Retry(issue,null);});
        if(issue.Disk || issue.Saved==null && issue.Favorite==null)
            add(Ui.T("Сохранить как…"),delegate{SaveRecovery(issue,Window.GetWindow(rows));});
        add(Ui.T("Отказаться…"),delegate{Discard(issue,Window.GetWindow(rows));});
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
    const double PinSize=28,PinGap=4,StackStep=10,CardGap=10,MinThumbSide=48;
    static readonly Brush ThumbBridge=FrozenBrush(Color.FromArgb(1,0,0,0));
    static Brush FrozenBrush(Color color){
        var brush=new SolidColorBrush(color);brush.Freeze();return brush;
    }
    internal static Size ThumbSize(double workWidth,double workHeight,int width,int height){
        double limit=Math.Max(160,Math.Min(312,Math.Min(workWidth/8,workHeight*.24)));
        double w=Math.Max(1,Math.Min(limit,workWidth-44));
        double h=Math.Max(1,Math.Min(limit*.64,(workHeight-60-2*CardGap)/3));
        double factor=Math.Min(w/width,h/height);
        return new Size(Math.Min(w,Math.Max(MinThumbSide,width*factor)),Math.Min(h,Math.Max(MinThumbSide,height*factor)));
    }
    static Button PinButton(out System.Windows.Shapes.Path icon,out Border chrome){
        var box=new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.BackgroundProperty,ThumbBridge);
        box.SetValue(UIElement.ClipToBoundsProperty,true);
        var content=new FrameworkElementFactory(typeof(ContentPresenter));
        box.AppendChild(content);
        icon=ScreenPick.Tabler.Symbol(ScreenPick.Tabler.Pin,24);
        icon.LayoutTransform=new ScaleTransform(18.0/24,18.0/24);
        chrome=new Border{Width=PinSize,Height=PinSize,CornerRadius=new CornerRadius(8),Child=icon,IsHitTestVisible=false};
        var button=new Button{Width=PinSize,Height=PinSize,Focusable=false,IsTabStop=false,Cursor=Cursors.Hand,Content=chrome,
            Template=new ControlTemplate(typeof(Button)){VisualTree=box}};
        chrome.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){Source=button});
        return button;
    }
    internal sealed class ThumbLayout {
        internal readonly Rect[] Folded,Spread;
        internal readonly Rect Area;
        readonly bool right;

        internal ThumbLayout(Size[] sizes,int corner,bool quiet){
            bool bottom=corner<2;
            right=(corner&1)==0;
            Folded=new Rect[sizes.Length];Spread=new Rect[sizes.Length];
            var area=Rect.Empty;
            double rise=0;
            for(int i=0;i<sizes.Length;i++){
                var first=sizes[0];var size=sizes[i];
                double step=i*StackStep;
                Folded[i]=new Rect(right?-first.Width-step:step,bottom?-first.Height-step:step,first.Width,first.Height);
                Spread[i]=new Rect(right?-size.Width:0,bottom?-size.Height-rise:rise,size.Width,size.Height);
                // The folded crop keeps its size while cross-fading at the far end of the slide.
                if(!quiet && first.Height>size.Height)
                    area.Union(new Rect(right?-first.Width:0,bottom?-first.Height-rise:rise,first.Width,first.Height));
                rise+=size.Height+CardGap;
                area.Union(Folded[i]);
                if(!quiet){area.Union(Spread[i]);area.Union(PinAt(Folded[i]));area.Union(PinAt(Spread[i]));}
            }
            if(!area.IsEmpty)area.Inflate(7,10);
            Area=area;
        }
        internal Rect PinAt(Rect card){
            double width=PinSize+PinGap;
            return new Rect(right?card.Left-width:card.Right,card.Top+(card.Height-PinSize)*.5,width,PinSize);
        }
    }

    internal sealed class ThumbCard {
        static long order;
        internal readonly Shot Shot;
        internal readonly int Duration;
        internal readonly long Order=++order;
        internal double Remaining;
        internal bool Expiring,Committed;
        internal bool CanPick {get{return !Committed;}}
        internal Clock ExitDelay;
        internal AnimationClock ExitFade;
        internal Grid Face,Ghost;
        internal ThumbCard(Shot shot,int ms){Shot=shot;Duration=ms;Remaining=ms;}
    }
    static double ThumbNow(){return System.Diagnostics.Stopwatch.GetTimestamp()*1000.0/System.Diagnostics.Stopwatch.Frequency;}

    static void PlanThumbs(){
        var now=ThumbNow();
        double next=double.PositiveInfinity;
        foreach(var stack in ThumbStacks()){
            stack.Account(now);
            next=Math.Min(next,stack.NextExpiry());
        }
        if(life!=null)life.Stop();
        if(double.IsPositiveInfinity(next))return;
        if(life==null){
            life=new DispatcherTimer(DispatcherPriority.Background);
            life.Tick+=delegate{
                life.Stop();
                double elapsed=ThumbNow();
                foreach(var stack in ThumbStacks()){stack.Account(elapsed);stack.Expire();}
                PlanThumbs();
            };
        }
        life.Interval=TimeSpan.FromMilliseconds(Math.Max(1,next));
        life.Start();
    }

    static void ShowThumb(Shot shot,bool quiet,Window prepared){
        var origin=shot.Release;
        var cursor=origin.HasValue?new System.Drawing.Point((int)origin.Value.X,(int)origin.Value.Y):Forms.Cursor.Position;
        var monitor=Forms.Screen.FromPoint(cursor).WorkingArea;
        var current=thumbnails;
        if(current==null || !current.Accepts(monitor,quiet)){
            var previous=thumbnails;
            var reuse=otherPin;
            if(reuse!=null && reuse.Accepts(monitor,quiet)){
                current=reuse;otherPin=null;
            }else current=null;
            if(current==null){
                var window=prepared??PopupWindow(new Canvas());
                prepared=null;
                try{
                    window.Left=monitor.Left;window.Top=monitor.Top;
                    var hwnd=new WindowInteropHelper(window).EnsureHandle();
                    if(Forms.Screen.AllScreens.Length>1)SetWindowPos(hwnd,IntPtr.Zero,monitor.Left,monitor.Top,0,0,0x15);
                    var scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
                    var work=new Rect(monitor.Left*scale.M11,monitor.Top*scale.M22,monitor.Width*scale.M11,monitor.Height*scale.M22);
                    SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|0x08000080|(quiet?0x20:0));
                    current=new ThumbStack(window,monitor,work,scale.M11,quiet,Corner);
                }catch{window.Close();throw;}
            }
            if(previous!=null){
                if(previous.Quiet==quiet)previous.MoveUnpinnedTo(current);
                if(previous.Cards.Contains(pinned)){
                    if(otherPin!=null)otherPin.Window.Close();
                    otherPin=previous;otherPin.KeepPin();
                }else previous.Window.Close();
            }
            thumbnails=current;
        }
        if(prepared!=null && prepared!=current.Window)prepared.Close();
        var now=ThumbNow();
        current.Account(now);
        // An exit already on screen owns its removal until its fade completes.
        if(!current.Window.IsVisible || current.OnlyPin)current.Prune();
        if(current.Corner!=Corner && !current.Cards.Contains(pinned))current.Corner=Corner;
        current.OnlyPin=false;
        current.Revision++;
        var card=new ThumbCard(shot,PreviewMs);
        current.Cards.Add(card);
        var stacks=ThumbStacks();
        while(stacks.Sum(s=>s.Cards.Count)>3){
            var victim=stacks.SelectMany(s=>s.Cards).Where(c=>c!=pinned && c!=card)
                .OrderByDescending(c=>c.Expiring).ThenBy(c=>c.Order).First();
            var owner=stacks.First(s=>s.Cards.Contains(victim));
            if(owner==current)current.Forget(victim);
            else owner.Remove(victim);
        }
        current.Layout(current.Window.IsVisible?150:0,card);
        try{current.Show();}
        catch{current.Window.Close();throw;}
        current.Account(ThumbNow());
        card.Remaining=card.Duration;
        PlanThumbs();
    }

    internal sealed class ThumbStack {
        internal readonly Window Window;
        internal readonly Canvas Body;
        internal readonly System.Drawing.Rectangle Monitor;
        internal readonly bool Quiet;
        internal readonly List<ThumbCard> Cards=new List<ThumbCard>();
        internal int Corner,Revision;
        internal bool Expanded,OnlyPin;
        internal Rect Occupied;
        readonly Rect work;
        readonly double pixel;
        readonly List<Rect> gaps=new List<Rect>();
        readonly StackPanel pinControls;
        readonly Button pinButton;
        readonly Border pinChrome,pinBridge;
        readonly System.Windows.Shapes.Path pinIcon;
        ThumbLayout geometry;
        Rect surfaceBounds=Rect.Empty;
        ThumbCard hover,pressed,rightPressed;
        Point anchor;
        Rect pressedBounds;
        bool crossed,opening,arranging;
        int pressRevision;
        internal bool Rendered,Ticking;
        double last,acrossGapUntil;
        long lastPinOrder;
        double resumePinUntil;
        Action arrival;

        internal ThumbStack(Window window,System.Drawing.Rectangle monitor,Rect area,double pixel,bool quiet,int corner){
            Window=window;Monitor=monitor;work=area;this.pixel=pixel;Quiet=quiet;Corner=corner;
            Body=(Canvas)window.Content;
            Window.IsHitTestVisible=!quiet;
            Window.ContentRendered+=FirstFrame;
            Window.Closed+=delegate{
                Revision++;
                if(Cards.Contains(pinned))pinned=null;
                if(thumbnails==this)thumbnails=null;
                if(otherPin==this)otherPin=null;
                ThemeChanged-=Theme;
                Window.ContentRendered-=FirstFrame;
                foreach(var card in Cards)StopExit(card);
                Cards.Clear();Body.Children.Clear();
                PlanThumbs();
            };
            WatchMotion(window,ReduceMotion);
            ThemeChanged+=Theme;
            if(quiet)return;
            pinButton=PinButton(out pinIcon,out pinChrome);
            pinBridge=new Border{Width=PinGap,Background=ThumbBridge};
            pinControls=new StackPanel{Orientation=Orientation.Horizontal,Visibility=Visibility.Collapsed};
            pinControls.Children.Add(pinButton);pinControls.Children.Add(pinBridge);
            Panel.SetZIndex(pinControls,10);
            Body.Children.Add(pinControls);
            Body.MouseEnter+=delegate{acrossGapUntil=0;PlanThumbs();};
            Body.MouseMove+=Track;
            Body.MouseLeave+=delegate(object sender,MouseEventArgs e){
                var point=e.GetPosition(Body);
                acrossGapUntil=gaps.Any(g=>g.Contains(point))?ThumbNow()+350:0;
                rightPressed=null;
                UpdatePin(null);
                PlanThumbs();
            };
            Body.MouseLeftButtonDown+=Press;
            Body.MouseLeftButtonUp+=Release;
            Body.LostMouseCapture+=delegate(object sender,MouseEventArgs e){
                if(e.OriginalSource!=Body)return;
                if(!opening && dragSource!=Window)CancelledPress();
            };
            Body.MouseRightButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                rightPressed=null;
                if(pinControls.IsMouseOver)return;
                var face=FaceAt(e.GetPosition(Body));
                if(face!=null && Owns((ThumbCard)face.Tag))rightPressed=(ThumbCard)face.Tag;
            };
            Body.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){
                var card=rightPressed;
                rightPressed=null;
                if(!Owns(card) || pressed!=null || opening || dragSource==Window || pinControls.IsMouseOver)return;
                var face=FaceAt(e.GetPosition(Body));
                if(face!=null && face.Tag==card){Dismiss(card,false);e.Handled=true;}
            };
            pinButton.Click+=delegate{if(Owns(hover))TogglePin(hover);};
            pinButton.LostMouseCapture+=delegate{PlanThumbs();};
        }
        internal bool Accepts(System.Drawing.Rectangle monitor,bool quiet){
            return Monitor==monitor && Quiet==quiet &&
                (Corner==Shots.Corner || !Window.IsVisible && !Cards.Contains(pinned));
        }
        internal void Show(){
            if(Window.IsVisible)return;
            Window.Topmost=true;
            Window.Show();
            if(Rendered && Window.IsVisible)StartArrival();
        }
        void FirstFrame(object sender,EventArgs e){
            if(!Window.IsVisible)return;
            Rendered=true;
            StartArrival();
            PlanThumbs();
        }
        void StartArrival(){
            var start=arrival;
            arrival=null;
            if(start!=null)start();
        }
        internal void Hide(){
            if(!Window.IsVisible)return;
            Account(ThumbNow());
            Rendered=true;
            Revision++;
            CancelledPress();
            UpdatePin(null);
            Window.Hide();
            acrossGapUntil=0;
            arrival=null;
            surfaceBounds=Rect.Empty;
            Prune();
            foreach(var card in Cards)DropVisuals(card);
            if(Cards.Count==0)Window.Close();
        }
        internal void KeepPin(){
            Revision++;
            CancelledPress();
            foreach(var card in Cards.ToArray())if(card!=pinned)Forget(card);
            if(Cards.Count==0){Window.Close();return;}
            OnlyPin=true;
            Layout(0);
        }
        internal void MoveUnpinnedTo(ThumbStack target){
            Account(ThumbNow());
            Prune();
            var moving=Cards.Where(c=>c!=pinned).ToArray();
            if(moving.Length==0)return;
            Revision++;
            foreach(var card in moving)Forget(card);
            target.Account(ThumbNow());
            target.Cards.AddRange(moving);
            target.Cards.Sort((a,b)=>a.Order.CompareTo(b.Order));
            target.Expanded|=Expanded;
        }
        internal void Account(double now){
            double elapsed=Math.Max(0,now-last);
            if(Ticking){
                foreach(var card in Cards)if(card!=pinned && !card.Expiring)card.Remaining-=elapsed;
            }
            last=now;
            Ticking=Rendered && (!Window.IsVisible || OnlyPin || dragSource==null && !ThumbStacks().Any(s=>s.Interacting(now)));
        }
        bool Interacting(double now){
            return Window.IsVisible && !Quiet &&
                (Body.IsMouseOver || pressed!=null || opening || pinButton.IsMouseCaptured || acrossGapUntil>now);
        }
        internal double NextExpiry(){
            if(!Ticking)return acrossGapUntil>last?acrossGapUntil-last:double.PositiveInfinity;
            var due=Cards.Where(c=>c!=pinned && !c.Expiring).Select(c=>c.Remaining).ToArray();
            if(due.Length==0)return double.PositiveInfinity;
            // A hidden stack needs only one wake to release its retained captures.
            return Window.IsVisible && !OnlyPin?due.Min():due.Max();
        }
        internal void Prune(){
            foreach(var card in Cards.ToArray())if(card!=pinned && (card.Expiring || card.Remaining<=0))Forget(card);
        }
        internal void Expire(){
            if(!Ticking)return;
            var due=Cards.Where(c=>c!=pinned && !c.Expiring && c.Remaining<=0).ToArray();
            foreach(var card in due)Dismiss(card,true);
        }
        void Dismiss(ThumbCard card,bool timeout){
            if(!Cards.Contains(card))return;
            if(!Window.IsVisible || !MotionAllowed || card.Duration<400 || card.Face==null ||
                timeout && OnlyPin){
                Remove(card);
                return;
            }
            BeginExit(card,timeout);
            PlanThumbs();
        }
        internal void BeginExit(ThumbCard card,bool timeout){
            if(!timeout && card.CanPick){
                if(card==pinned)pinned=null;
                BlockExitInput(card);
            }
            if(card.Expiring)return;
            card.Expiring=true;
            var face=card.Face;
            var fade=Arrive(face.Opacity,0,180,new SineEase{EasingMode=EasingMode.EaseInOut});
            fade.FillBehavior=FillBehavior.HoldEnd;
            var clock=fade.CreateClock();
            card.ExitFade=clock;
            clock.Completed+=delegate{
                if(card.ExitFade!=clock)return;
                if(card.ExitDelay!=null)CommitExit(card,card.ExitDelay);
                Remove(card,false);
            };
            face.ApplyAnimationClock(UIElement.OpacityProperty,clock);
            if(card.Ghost!=null){
                var ghostFade=Arrive(card.Ghost.Opacity,0,180,fade.EasingFunction);
                ghostFade.FillBehavior=FillBehavior.HoldEnd;
                card.Ghost.BeginAnimation(UIElement.OpacityProperty,ghostFade);
            }
            var delay=new ParallelTimeline{Duration=TimeSpan.FromMilliseconds(80)}.CreateClock(true);
            card.ExitDelay=delay;
            delay.Completed+=delegate{CommitExit(card,delay);};
            delay.Controller.Begin();
        }
        void CommitExit(ThumbCard card,Clock delay){
            if(card.ExitDelay!=delay)return;
            card.ExitDelay=null;
            delay.Controller.Remove();
            BlockExitInput(card);
            Layout(225,null,true);
        }
        void BlockExitInput(ThumbCard card){
            card.Committed=true;
            card.Face.IsHitTestVisible=false;
            if(card.Ghost!=null)card.Ghost.IsHitTestVisible=false;
            if(card==hover)UpdatePin(null);
        }
        static void StopExit(ThumbCard card){
            var delay=card.ExitDelay;
            card.ExitDelay=null;
            card.ExitFade=null;
            if(delay!=null)delay.Controller.Remove();
        }
        internal void TogglePin(ThumbCard card){
            if(Quiet || !card.CanPick || !Cards.Contains(card))return;
            foreach(var stack in ThumbStacks())stack.Account(ThumbNow());
            if(card.Expiring)RestoreFading(card);
            var previous=ThumbStacks().FirstOrDefault(s=>s.Cards.Contains(pinned));
            if(previous!=null && previous.OnlyPin)previous.ForgetHidden(pinned);
            else if(card==pinned && OnlyPin)ForgetHidden(card);
            pinned=pinned==card?null:card;
            SetPinLook();
            PlanThumbs();
        }
        void ForgetHidden(ThumbCard visible){
            foreach(var item in Cards.ToArray())if(item!=visible)Forget(item);
            OnlyPin=false;
        }
        internal void RestoreFading(ThumbCard card){
            if(!card.Expiring || !card.CanPick)return;
            StopExit(card);
            card.Expiring=false;card.Remaining=Math.Min(650,card.Duration);
            var face=card.Face;double from=face.Opacity;
            face.BeginAnimation(UIElement.OpacityProperty,null);face.Opacity=1;
            if(MotionAllowed)StartMotion(face,UIElement.OpacityProperty,Arrive(from,1,75));
            if(card.Ghost!=null){
                var ghost=card.Ghost;
                var fade=Arrive(ghost.Opacity,0,75);
                ghost.Opacity=0;
                fade.Completed+=delegate{if(card.Ghost==ghost && !card.Expiring){card.Ghost=null;DropSurface(ghost);}};
                StartMotion(ghost,UIElement.OpacityProperty,fade);
            }
        }
        internal Shot[] Group(ThumbCard card){
            // A pin left on screen must not share a mutable file with a tab in another editor.
            return new[]{card.Shot}.Concat(Cards.AsEnumerable().Reverse().Where(c=>!OnlyPin && c!=card && c!=pinned && c.CanPick && c.Shot.Video==null)
                .Select(c=>c.Shot)).ToArray();
        }
        internal void FinishDrop(ThumbCard card,int revision,DragDropEffects result){
            if(Revision==revision && (result&DragDropEffects.Copy)!=0)Dismiss(card,false);
        }
        internal void Remove(ThumbCard card,bool layout=true){
            if(!Cards.Contains(card))return;
            Forget(card);
            if(Cards.Count==0){Window.Close();return;}
            if(OnlyPin && !Cards.Contains(pinned)){Hide();OnlyPin=false;}
            if(layout && Window.IsVisible)Layout(0);
            PlanThumbs();
        }
        internal void Forget(ThumbCard card){
            StopExit(card);
            if(card==pinned)pinned=null;
            if(card==hover)UpdatePin(null);
            if(card==pressed)CancelledPress();
            Cards.Remove(card);
            DropVisuals(card);
        }
        void DropVisuals(ThumbCard card){
            DropSurface(card.Face);
            DropSurface(card.Ghost);
            card.Face=card.Ghost=null;
        }
        void DropSurface(Grid surface){
            if(surface==null)return;
            surface.BeginAnimation(UIElement.OpacityProperty,null);
            surface.RenderTransform=Transform.Identity;
            Body.Children.Remove(surface);
        }

        Grid Surface(ThumbCard card,Size size){
            bool video=card.Shot.Video!=null;
            string hint=video?Ui.T("Открыть видео или перетащить MP4"):Ui.T("Открыть в редакторе или перетащить");
            var surface=new Grid{Tag=card,Width=size.Width,Height=size.Height,Cursor=Cursors.Hand,
                ToolTip=Quiet?null:hint};
            System.Windows.Automation.AutomationProperties.SetName(surface,hint);
            double radius=Math.Min(8,Math.Min(size.Width,size.Height)*.5);
            var rounding=new CornerRadius(radius);
            var color=SystemParameters.HighContrast?SystemColors.WindowTextBrush:
                FrozenBrush(LightTheme?Color.FromArgb(51,27,34,43):Color.FromArgb(77,255,255,255));
            var picture=card.Shot.Video??new ImageBrush(card.Shot.Image){Stretch=Stretch.UniformToFill};
            if(!video)picture.Freeze();
            surface.Children.Add(new Border{CornerRadius=rounding,Background=FrozenBrush(Color.FromArgb(12,0,0,0)),
                Margin=new Thickness(-2,-1,-2,-3),IsHitTestVisible=false,
                Visibility=SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible});
            var content=new Border{CornerRadius=rounding,Background=picture};
            if(video){
                content.Background=FrozenBrush(Color.FromRgb(23,33,46));
                content.Child=new Border{CornerRadius=rounding,Background=picture};
            }
            surface.Children.Add(content);
            surface.Children.Add(new Border{CornerRadius=rounding,BorderThickness=new Thickness(pixel),BorderBrush=color,
                IsHitTestVisible=false});
            if(video){
                var play=ScreenPick.Tabler.Symbol(ScreenPick.Tabler.Play,16);
                play.Fill=Brushes.White;play.Margin=new Thickness(3,0,0,0);
                surface.Children.Add(new Border{Width=36,Height=36,CornerRadius=new CornerRadius(18),
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
                    Background=FrozenBrush(Color.FromArgb(185,8,15,24)),IsHitTestVisible=false,Child=play});
            }
            RenderOptions.SetBitmapScalingMode(surface,BitmapScalingMode.LowQuality);
            if(!Quiet)surface.MouseEnter+=delegate(object sender,MouseEventArgs e){HoverAt(e.GetPosition(Body));};
            return surface;
        }
        void Theme(){
            bool high=SystemParameters.HighContrast;
            foreach(var card in Cards){
                if(card.Face==null)continue;
                card.Face.Children[0].Visibility=high?Visibility.Collapsed:Visibility.Visible;
                var rim=(Border)card.Face.Children[2];
                rim.BorderBrush=high?SystemColors.WindowTextBrush:
                    FrozenBrush(LightTheme?Color.FromArgb(51,27,34,43):Color.FromArgb(77,255,255,255));
            }
            SetPinLook();
        }
        void ReduceMotion(){
            foreach(var card in Cards.Where(c=>c.Expiring).ToArray())Remove(card,false);
            if(Cards.Count!=0 && Window.IsVisible)Layout(0);
            StopPinMotion();
            Theme();
        }
        static Point Position(FrameworkElement face){
            var m=face.RenderTransform.Value;
            return new Point(Canvas.GetLeft(face)+m.OffsetX,Canvas.GetTop(face)+m.OffsetY);
        }
        static void Place(FrameworkElement element,Point point){
            Canvas.SetLeft(element,point.X);Canvas.SetTop(element,point.Y);
        }
        static void Slide(FrameworkElement element,Vector from,int ms,bool expand,bool reflow=false){
            if(ms==0 || from.Length<.1){element.RenderTransform=Transform.Identity;return;}
            var shift=new TranslateTransform(from.X,from.Y);
            element.RenderTransform=shift;
            if(element.CacheMode==null)element.CacheMode=new BitmapCache();
            var time=KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms));
            var x=new DoubleAnimationUsingKeyFrames();
            var y=new DoubleAnimationUsingKeyFrames();
            x.KeyFrames.Add(new DiscreteDoubleKeyFrame(from.X,KeyTime.FromTimeSpan(TimeSpan.Zero)));
            y.KeyFrames.Add(new DiscreteDoubleKeyFrame(from.Y,KeyTime.FromTimeSpan(TimeSpan.Zero)));
            if(expand){
                var curve=new KeySpline(.22,.08,.18,1);
                x.KeyFrames.Add(new SplineDoubleKeyFrame(0,time,curve));
                y.KeyFrames.Add(new SplineDoubleKeyFrame(0,time,curve));
            }else{
                IEasingFunction ease=reflow?(IEasingFunction)new SineEase{EasingMode=EasingMode.EaseInOut}:
                    new CubicEase{EasingMode=EasingMode.EaseOut};
                x.KeyFrames.Add(new EasingDoubleKeyFrame(0,time,ease));
                y.KeyFrames.Add(new EasingDoubleKeyFrame(0,time,ease));
            }
            x.Completed+=delegate{if(element.RenderTransform==shift)element.RenderTransform=Transform.Identity;};
            shift.BeginAnimation(TranslateTransform.XProperty,x);shift.BeginAnimation(TranslateTransform.YProperty,y);
        }
        internal void Layout(int ms,ThumbCard entering=null,bool reflow=false){
            // A second preview can arrive before ContentRendered. Do not strand the
            // previous card at its initial opacity when replacing the pending entrance.
            if(arrival!=null && Window.IsVisible)StartArrival();
            if(!MotionAllowed || !reflow && (!Window.IsVisible || PreviewMs<400))ms=0;
            var visible=Cards.Where(c=>(!c.Expiring || c.ExitDelay!=null) && (!OnlyPin || c==pinned)).ToArray();
            if(visible.Length==0)return;
            arranging=true;
            try{
                var sizes=visible.Select(c=>ThumbSize(work.Width,work.Height,c.Shot.FrameSize.Width,c.Shot.FrameSize.Height)).ToArray();
                geometry=new ThumbLayout(sizes,Corner,Quiet);
                bool right=(Corner&1)==0,bottom=Corner<2;
                var box=geometry.Area;
                double top=work.Top+20+(bottom?0:box.Top),end=work.Bottom-20+(bottom?box.Bottom:0);
                var column=new Rect((right?work.Right-22:work.Left+22)+box.X,top,box.Width,Math.Max(0,end-top));
                var obstacles=PopupObstacles(Monitor).Concat(ThumbStacks().Where(s=>s!=this && s.Monitor==Monitor &&
                    (s.Window.IsVisible || s.Cards.Contains(pinned))).Select(s=>s.Occupied));
                // Keep the corner fixed when the reserved expansion extends toward the center.
                var occupied=new Rect(column.X,PopupTop(column,box.Height,bottom,obstacles),box.Width,box.Height);
                var previous=new Point(Window.Left,Window.Top);
                var bounds=surfaceBounds;
                // A layered HWND can present its new origin before WPF updates its content.
                if(!bounds.Contains(occupied))bounds.Union(occupied);
                Occupied=occupied;
                // Keep the HWND's physical pixel rounding out of local card coordinates.
                var originPx=new Point(Math.Round(bounds.Left/pixel)*pixel,Math.Round(bounds.Top/pixel)*pixel);
                if(surfaceBounds!=bounds){
                    surfaceBounds=bounds;
                    Window.Left=originPx.X;Window.Top=originPx.Y;Window.Width=bounds.Width;Window.Height=bounds.Height;
                    Body.Width=bounds.Width;Body.Height=bounds.Height;
                }
                Vector local=(occupied.TopLeft-originPx)-(box.TopLeft-new Point());
                gaps.Clear();
                int position=0;
                Rect prior=Rect.Empty;
                foreach(var card in Cards){
                    if(card.Expiring){
                        foreach(var layer in new[]{card.Face,card.Ghost}){
                            if(layer==null)continue;
                            Place(layer,Position(layer)+(previous-originPx));
                            layer.RenderTransform=Transform.Identity;
                        }
                        if(visible.Contains(card))position++;
                        prior=Rect.Empty;
                        continue;
                    }
                    if(!visible.Contains(card)){
                        DropVisuals(card);
                        continue;
                    }
                    var rect=(Expanded?geometry.Spread:geometry.Folded)[position];
                    rect.Offset(local);
                    // Slide the back shots out from under the anchor. A quick click
                    // during expansion must still reach the card under the pointer.
                    int z=visible.Length-position;
                    var face=card.Face;
                    Point origin=face==null?rect.TopLeft:Position(face)+(previous-originPx);
                    bool resize=face!=null && (face.Width!=rect.Width || face.Height!=rect.Height);
                    // Growing the layered window changes local coordinates, not the
                    // destination. Keep both clocks and the outgoing crop in flight.
                    bool sameTarget=ms!=0 && face!=null && !resize &&
                        (new Point(Canvas.GetLeft(face),Canvas.GetTop(face))+(previous-originPx)-rect.TopLeft).Length<.1;
                    if(card.Ghost!=null){
                        var layer=card.Ghost;
                        if(sameTarget){
                            Place(layer,new Point(Canvas.GetLeft(layer),Canvas.GetTop(layer))+(previous-originPx));
                            Panel.SetZIndex(layer,z);
                        }else{DropSurface(layer);card.Ghost=null;}
                    }
                    if(resize){
                        var ghost=face;
                        if(ms!=0){
                            card.Ghost=ghost;
                            var destination=new Point(right?rect.Right-ghost.Width:rect.Left,
                                bottom?rect.Bottom-ghost.Height:rect.Top);
                            Place(ghost,destination);
                            Slide(ghost,origin-destination,ms,ms==175,reflow);
                            origin=rect.TopLeft+(origin-destination);
                            Panel.SetZIndex(ghost,z);
                            var fade=Arrive(ghost.Opacity,0,ms);
                            ghost.Opacity=0;
                            fade.Completed+=delegate{if(card.Ghost==ghost && !card.Expiring){card.Ghost=null;DropSurface(ghost);}};
                            StartMotion(ghost,UIElement.OpacityProperty,fade);
                        }else Body.Children.Remove(ghost);
                        face=null;
                    }
                    if(face==null){
                        face=card.Face=Surface(card,rect.Size);
                        Body.Children.Add(face);
                        if(card.Ghost!=null)StartMotion(face,UIElement.OpacityProperty,Arrive(0,1,ms));
                    }
                    if(ms==0){
                        face.BeginAnimation(UIElement.OpacityProperty,null);face.Opacity=1;
                    }
                    Place(face,rect.TopLeft);
                    Panel.SetZIndex(face,z);
                    if(!sameTarget)Slide(face,origin-rect.TopLeft,ms,ms==175,reflow);
                    if(Expanded && !Quiet && !prior.IsEmpty)Gap(prior,rect);
                    prior=rect;position++;
                }
                if(entering!=null && MotionAllowed && entering.Duration>=400)
                    ArriveCard(entering,visible.Length>1,right,bottom);
                if(!Quiet)UpdatePin(hover);
            }finally{arranging=false;}
        }
        void Gap(Rect a,Rect b){
            double y=Math.Min(a.Bottom,b.Bottom),height=Math.Max(a.Top,b.Top)-y;
            double left=Math.Min(a.Left,b.Left),width=Math.Max(a.Right,b.Right)-left;
            if(height>0 && width>0)gaps.Add(new Rect(left,y,width,height));
        }
        void ArriveCard(ThumbCard card,bool repeat,bool right,bool bottom){
            var face=card.Face;
            int duration=Math.Min(repeat?120:180,card.Duration*2/5);
            var shift=new TranslateTransform((right?1:-1)*(repeat?2:4),(bottom?1:-1)*(repeat?4:8));
            face.RenderTransform=shift;
            double opacity=repeat?.9:.75;
            face.Opacity=opacity;
            Action play=delegate{
                if(card.Face!=face || !Window.IsVisible || face.RenderTransform!=shift)return;
                face.Opacity=1;
                if(!MotionAllowed){face.RenderTransform=Transform.Identity;return;}
                Slide(face,new Vector(shift.X,shift.Y),duration,false);
                StartMotion(face,UIElement.OpacityProperty,Arrive(opacity,1,Math.Min(90,duration)));
            };
            if(Rendered && Window.IsVisible)play();
            else arrival=play;
        }

        internal Grid FaceAt(Point point){
            // A nearly transparent incoming face must not take a click from the visible shot underneath it.
            var faces=Body.Children.OfType<Grid>().Reverse().OrderByDescending(g=>Panel.GetZIndex(g));
            foreach(var face in faces){
                if(!((ThumbCard)face.Tag).CanPick || face.Opacity<.15)continue;
                var position=Position(face);
                var extent=new Rect(position,new Size(face.Width,face.Height));
                if(!extent.Contains(point))continue;
                var rounding=((Border)face.Children[1]).CornerRadius.TopLeft;
                double x=Math.Min(point.X-extent.Left,extent.Right-point.X);
                double y=Math.Min(point.Y-extent.Top,extent.Bottom-point.Y);
                if(x>=rounding || y>=rounding || new Vector(x-rounding,y-rounding).Length<=rounding)return face;
            }
            return null;
        }
        bool Owns(ThumbCard card){return Window.IsVisible && card!=null && card.CanPick && Cards.Contains(card) && (!OnlyPin || card==pinned);}
        async void Track(object sender,MouseEventArgs e){
            if(arranging || opening || dragSource!=null)return;
            if(pressed!=null){
                if(!crossed && (e.GetPosition(Window)-anchor).Length>=6)await Drag(pressed);
                return;
            }
            HoverAt(e.GetPosition(Body));
        }
        void HoverAt(Point point){
            if(arranging || opening || pressed!=null || dragSource!=null || pinControls.IsMouseOver)return;
            var face=FaceAt(point);
            var card=face==null?null:(ThumbCard)face.Tag;
            if(card!=hover)PointAt(card);
        }
        void PointAt(ThumbCard card){
            if(arranging || opening || pressed!=null || dragSource!=null || !Window.IsVisible)return;
            if(Owns(card)){
                RestoreFading(card);
                // Allow time to cross the empty wedge between a narrow and a wide card.
                card.Remaining=Math.Max(card.Remaining,Math.Min(650,card.Duration));
                if(!Expanded && !OnlyPin && Cards.Count(c=>c.CanPick)>1){
                    Expanded=true;
                    Layout(175);
                }
            }
            UpdatePin(card);
            PlanThumbs();
        }
        void SetPinLook(){
            if(hover==null || pinButton==null)return;
            bool held=hover==pinned,high=SystemParameters.HighContrast,light=LightTheme;
            string label=held?Ui.T("Открепить"):Ui.T("Закрепить до использования");
            pinButton.ToolTip=label;
            System.Windows.Automation.AutomationProperties.SetName(pinButton,label);
            var color=high?SystemColors.WindowTextBrush:light?Brushes.Black:Brushes.White;
            pinIcon.Data=held?ScreenPick.Tabler.PinFilled:ScreenPick.Tabler.Pin;
            pinIcon.Stroke=held?null:color;
            pinIcon.Fill=held?color:null;
            pinButton.Background=high?SystemColors.WindowBrush:light?FrozenBrush(Color.FromRgb(238,243,251)):
                FrozenBrush(Color.FromRgb(43,53,70));
        }
        void StopPinMotion(){
            if(pinChrome==null)return;
            var shift=pinChrome.RenderTransform as TranslateTransform;
            if(shift!=null)shift.BeginAnimation(TranslateTransform.XProperty,null);
            pinChrome.BeginAnimation(UIElement.OpacityProperty,null);
            pinChrome.Opacity=1;
            pinChrome.RenderTransform=Transform.Identity;
        }
        internal void AnimatePin(bool right,bool animate){
            StopPinMotion();
            if(!animate)return;
            var shift=new TranslateTransform(right?PinSize+PinGap:-(PinSize+PinGap),0);
            pinChrome.RenderTransform=shift;
            pinChrome.Opacity=0;
            var ease=new SineEase{EasingMode=EasingMode.EaseInOut};
            var slide=Arrive(shift.X,0,150,ease);
            slide.FillBehavior=FillBehavior.HoldEnd;
            slide.Completed+=delegate{
                if(pinChrome.RenderTransform==shift)StopPinMotion();
            };
            shift.BeginAnimation(TranslateTransform.XProperty,slide);
            var fade=Arrive(0,1,140,ease);
            fade.FillBehavior=FillBehavior.HoldEnd;
            pinChrome.BeginAnimation(UIElement.OpacityProperty,fade);
        }
        void UpdatePin(ThumbCard card){
            if(Quiet)return;
            if(!Owns(card) || card.Face==null || pressed!=null || dragSource!=null || opening){
                // A moving edge can cross a stationary pointer twice in one frame.
                // Hide the hit area immediately but let the short slide finish.
                if(hover!=null){
                    lastPinOrder=hover.Order;
                    resumePinUntil=ThumbNow()+60;
                }
                hover=null;pinControls.Visibility=Visibility.Collapsed;
                pinControls.RenderTransform=Transform.Identity;
                return;
            }
            bool entering=hover!=card || pinControls.Visibility!=Visibility.Visible;
            bool resume=hover==null && lastPinOrder==card.Order && ThumbNow()<resumePinUntil;
            bool right=(Corner&1)==0;
            if(entering){
                hover=card;SetPinLook();
                int bridgePosition=right?1:0;
                if(pinControls.Children.IndexOf(pinBridge)!=bridgePosition){
                    pinControls.Children.Remove(pinBridge);
                    pinControls.Children.Insert(bridgePosition,pinBridge);
                }
            }
            var at=new Point(Canvas.GetLeft(card.Face),Canvas.GetTop(card.Face));
            var place=geometry.PinAt(new Rect(at,new Size(card.Face.Width,card.Face.Height)));
            Place(pinControls,place.TopLeft);
            pinControls.RenderTransform=card.Face.RenderTransform;
            pinControls.Visibility=Visibility.Visible;
            if(entering && !resume)AnimatePin(right,MotionAllowed && card.Duration>=400);
        }
        void Press(object sender,MouseButtonEventArgs e){
            if(pinControls.IsMouseOver)return;
            var face=FaceAt(e.GetPosition(Body));
            var card=face==null?null:(ThumbCard)face.Tag;
            if(!Owns(card) || opening || dragSource!=null || pressed!=null)return;
            anchor=e.GetPosition(Window);
            pressedBounds=face.TransformToAncestor(Window).TransformBounds(new Rect(face.RenderSize));
            int revision=Revision;
            if(!Body.CaptureMouse())return;
            if(revision!=Revision || !Owns(card)){
                if(Body.IsMouseCaptured)Body.ReleaseMouseCapture();
                return;
            }
            pressed=card;pressRevision++;crossed=false;
            RestoreFading(card);
            UpdatePin(null);PlanThumbs();
            e.Handled=true;
        }
        void CancelledPress(){
            pressed=null;pressRevision++;
            if(Body.IsMouseCaptured)Body.ReleaseMouseCapture();
            PlanThumbs();
        }
        void Release(object sender,MouseButtonEventArgs e){
            var card=pressed;
            if(card==null || opening || !Body.IsMouseCaptured)return;
            var at=e.GetPosition(Window);
            var live=card.Face==null?Rect.Empty:card.Face.TransformToAncestor(Window).TransformBounds(new Rect(card.Face.RenderSize));
            if(crossed || (at-anchor).Length>=6 || !pressedBounds.Contains(at) && !live.Contains(at)){
                CancelledPress();
                return;
            }
            opening=true;
            int revision=Revision;
            CancelledPress();
            e.Handled=true;
            Editor editor=null;
            try{
                if(revision!=Revision || !Owns(card))return;
                if(card.Shot.Video!=null){
                    if(!Current(card.Shot.File))throw new FileNotFoundException();
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(card.Shot.File.FullName){UseShellExecute=true});
                    if(revision==Revision && Owns(card))Dismiss(card,false);
                    return;
                }
                editor=new Editor(Group(card));
                if(revision!=Revision || !Owns(card)){editor.Close();return;}
                Window.Topmost=false;
                editor.Show();
                if(revision!=Revision || !Owns(card))return;
                foreach(var item in Cards.ToArray())
                    if(item.Shot.Video==null && (item==card || item!=pinned))Forget(item);
                if(Cards.Count==0){Window.Close();return;}
                Layout(0);
            }catch(Exception){
                if(editor!=null)try{editor.Close();}catch(InvalidOperationException){}
                if(card.Shot.Video!=null)Status(Ui.T("Не удалось открыть видео"),card.Shot.File.FullName);
                else Status(Ui.T("Не удалось открыть редактор"),Ui.T("Попробуйте открыть снимок ещё раз."));
            }finally{
                opening=false;
                if(Window.IsVisible)Window.Topmost=true;
                PlanThumbs();
            }
        }
        async Task Drag(ThumbCard card){
            crossed=true;
            int press=pressRevision,revision=Revision;
            try{
                var file=card.Shot.File;
                if(card.Shot.Writing!=null){
                    try{file=await card.Shot.Writing;}
                    catch(Exception){file=null;}
                }
                if(revision!=Revision || press!=pressRevision || !Owns(card) ||
                    !Body.IsMouseCaptured || Mouse.LeftButton!=MouseButtonState.Pressed)return;
                var data=card.Shot.DragData(file);
                dragSource=Window;
                try{
                    CancelledPress();
                    if(revision!=Revision || !Owns(card) || Mouse.LeftButton!=MouseButtonState.Pressed)return;
                    FinishDrop(card,revision,DragDrop.DoDragDrop(Body,data,DragDropEffects.Copy));
                }finally{dragSource=null;PlanThumbs();}
            }catch(Exception){
                if(card.Face!=null)card.Face.ToolTip=card.Shot.Video!=null?Ui.T("Не удалось перетащить видео"):
                    Ui.T("Не удалось перетащить. Откройте снимок в редакторе.");
            }
        }
    }
}
