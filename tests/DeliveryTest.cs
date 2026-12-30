// Interactive test. Owns the mouse briefly and puts synthetic images on the Windows clipboard.
// Build separately with /main:DeliveryTest. Optional --word uses a new hidden, unsaved Word document.
// --explorer runs just the drag to a new empty folder in File Explorer.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using Pixel=System.Drawing.Point;

internal static class DeliveryTest {
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Pixel pt);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,[Out]int[] box);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,System.Text.StringBuilder title,int max);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd,uint msg,int w,int l);
    delegate bool EnumChild(IntPtr h,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumChild callback,IntPtr data);
    [DllImport("user32.dll")] static extern void mouse_event(int flags,int x,int y,int data,int extra);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    static Window fixture;
    static int clicks;
    static readonly Stopwatch time=Stopwatch.StartNew();
    static void Check(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("{0} PASS {1}",time.ElapsedMilliseconds,label);
    }
    static async Task Until(Func<bool> test,string label,int timeout=5500){
        long start=time.ElapsedMilliseconds;
        while(!test()){
            if(time.ElapsedMilliseconds-start>timeout)throw new TimeoutException(label);
            await Task.Delay(24);
        }
        Check(true,label);
    }
    static int Hold(string id){
        using(var ready=EventWaitHandle.OpenExisting(id+".ready"))
        using(var stop=EventWaitHandle.OpenExisting(id+".stop")){
            for(int n=0;n<30;n++){
                if(!OpenClipboard(IntPtr.Zero)){Thread.Sleep(20);continue;}
                try {ready.Set();return stop.WaitOne(7000)?0:2;}
                finally {CloseClipboard();}
            }
            return 3;
        }
    }
    static BitmapSource Frame(int index){
        int width=256+index;
        var pixels=new byte[width*144*4];
        for(int n=0;n<pixels.Length;n+=4){
            pixels[n]=181;pixels[n+1]=(byte)(90+index*9);pixels[n+2]=(byte)(30+index*12);
        }
        var frame=BitmapSource.Create(width,144,96,96,PixelFormats.Bgr32,null,pixels,width*4);
        frame.Freeze();
        return frame;
    }
    static bool Match(BitmapSource image,int index){
        if(image==null || image.PixelWidth!=256+index || image.PixelHeight!=144)return false;
        var pixels=new byte[4];
        new FormatConvertedBitmap(image,PixelFormats.Bgr32,null,0).CopyPixels(new Int32Rect(0,0,1,1),pixels,4,0);
        return pixels[0]==181 && pixels[1]==90+index*9 && pixels[2]==30+index*12;
    }
    static Window Popup<T>() where T:FrameworkElement {
        return Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.Title=="ScreenPick" && w.IsVisible && w.Content is T);
    }
    static Window EditorWindow(){
        return Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.FindName("stage") is Canvas);
    }
    static IntPtr Handle(Window w){return new WindowInteropHelper(w).Handle;}
    static IEnumerable<Grid> Cards(Window w){
        return ((Canvas)w.Content).Children.OfType<Grid>().Where(g=>g.Tag is Shots.ThumbCard);
    }
    static Grid Facing(Window w){return Cards(w).OrderByDescending(g=>Panel.GetZIndex(g)).First();}
    static Pixel Center(Window w){
        FrameworkElement surface=w.Title=="ScreenPick" && w.Content is Canvas?(FrameworkElement)Facing(w):w;
        var p=surface.PointToScreen(new Point(surface.ActualWidth*.5,surface.ActualHeight*.5));
        return new Pixel((int)p.X,(int)p.Y);
    }
    static Pixel WindowPosition(Window w){
        var p=w.PointToScreen(new Point());
        return new Pixel((int)p.X,(int)p.Y);
    }
    static async Task Click(Window at,Window recipient,FrameworkElement target=null){
        var screen=target==null?new Point():target.PointToScreen(new Point(target.ActualWidth*.5,target.ActualHeight*.5));
        var p=target==null?Center(at):new Pixel((int)screen.X,(int)screen.Y);
        Forms.Cursor.Position=p;
        await Task.Delay(65);
        Check(WindowFromPoint(p)==Handle(recipient) && Forms.Cursor.Position==p && Forms.Control.MouseButtons==Forms.MouseButtons.None,
            "hit testing reaches "+recipient.Title);
        mouse_event(2,0,0,0,0);
        try {await Task.Delay(56);}
        finally {mouse_event(4,0,0,0,0);}
        await Task.Delay(110);
    }
    static async Task<Window> Capture(int i,bool quiet){
        uint seq=GetClipboardSequenceNumber();
        Shots.Save(Frame(i),false,quiet);
        var w=Popup<Canvas>();
        Check(w!=null,"thumbnail displayed "+i);
        var body=(Canvas)w.Content;
        var facing=Cards(w).Single(g=>Match(((Shots.ThumbCard)g.Tag).Shot.Image,i));
        if(Shots.Animate && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast && Shots.PreviewMs>=400){
            double side=(Shots.Corner&1)==0?1:-1;
            double vertical=Shots.Corner<2?1:-1;
            var position=WindowPosition(w);
            double x=side*facing.RenderTransform.Value.OffsetX;
            double y=vertical*facing.RenderTransform.Value.OffsetY;
            double scale=facing.RenderTransform.Value.M11,opacity=facing.Opacity;
            Check(x>0 && x<=4.01 && y>0 && y<=8.01 &&
                scale==1 && opacity>0 && opacity<1,"thumbnail starts inside corner "+i);
            Check(body.RenderTransform.Value.IsIdentity && Cards(w).Where(g=>g!=facing)
                .All(rear=>rear.RenderTransform.Value.IsIdentity && rear.Opacity==1),"earlier shots remain still");
            int positions=0;
            var clock=Stopwatch.StartNew();
            while(!facing.RenderTransform.Value.IsIdentity && clock.ElapsedMilliseconds<Shots.PreviewMs){
                await Task.Delay(7);
                var frame=facing.RenderTransform.Value;
                double next=side*frame.OffsetX,nextY=vertical*frame.OffsetY;
                if(next<x)positions++;
                if(next<0 || next>x || nextY<0 || nextY>y || frame.M11<scale ||
                    frame.M22!=frame.M11 || facing.Opacity<opacity || WindowPosition(w)!=position)throw new Exception("unstable entrance");
                x=next;y=nextY;scale=frame.M11;opacity=facing.Opacity;
            }
            Check(facing.RenderTransform.Value.IsIdentity && opacity==1 && positions>1,
                "settled at target, samples "+positions+", ms "+clock.ElapsedMilliseconds);
        }else Check(facing.RenderTransform.Value.IsIdentity && facing.Opacity==1,"no motion when disabled");
        // Windows can change the sequence before the producer has flushed the data.
        // Opening it from the test at that point competes with the operation under test.
        var shot=((Shots.ThumbCard)facing.Tag).Shot;
        await Until(()=>shot.Pending.IsCompleted,"delivery completed "+i);
        Check(shot.Pending.Status==TaskStatus.RanToCompletion && !Shots.CanRetry &&
            GetClipboardSequenceNumber()!=seq,"clipboard update "+i);
        Check(Match(Clipboard.GetImage(),i),"Bgr32 clipboard pixels "+i);
        Check(GetForegroundWindow()==Handle(fixture),"preview preserves focus "+i);
        Check(body.Background==null && body.Children.OfType<StackPanel>().All(p=>p.Visibility==Visibility.Collapsed),
            "reserved canvas has no background and the unhovered pin is absent");
        facing=Facing(w);
        foreach(double edge in new[]{3.0,facing.ActualWidth-3}){
            var p=facing.PointToScreen(new Point(edge,facing.ActualHeight*.5));
            Check(WindowFromPoint(new Pixel((int)p.X,(int)p.Y))==Handle(quiet?fixture:w),"horizontal hit bounds "+i);
        }
        return w;
    }
    static void Hide(Window w){
        IntPtr h=Handle(w);
        var p=Center(w);
        Check(Shots.Hide(),"preview hidden for next capture");
        DwmFlush();
        Check(!IsWindowVisible(h) && WindowFromPoint(p)==Handle(fixture) && Popup<Canvas>()==null,"underlying window exposed");
    }
    static async Task ExpiryMotion(){
        if(!Shots.MotionAllowed)return;
        int duration=Shots.PreviewMs;
        try{
            Shots.PreviewMs=650;
            Shots.Preview(new Shots.Shot(Frame(1)),false);
            var window=Popup<Canvas>();
            var bottom=(Shots.ThumbCard)Facing(window).Tag;
            await Task.Delay(205);
            Shots.PreviewMs=1700;
            Shots.Preview(new Shots.Shot(Frame(2)),false);
            var upper=Cards(window).Select(g=>(Shots.ThumbCard)g.Tag).Single(c=>c!=bottom);
            await Until(()=>upper.Face.RenderTransform.Value.IsIdentity,"folded stack entrance settles");
            double before=upper.Face.PointToScreen(new Point()).Y;
            await Until(()=>bottom.Face!=null && bottom.Face.Opacity>.1 && bottom.Face.Opacity<.9,
                "first preview visibly fades before leaving");
            await Until(()=>bottom.Face==null && !upper.Face.RenderTransform.Value.IsIdentity,
                "the other card is still moving when the fade finishes");
            await Until(()=>upper.Face.RenderTransform.Value.IsIdentity,"remaining preview settles at the corner");
            Check(upper.Face.PointToScreen(new Point()).Y>before+2 && GetForegroundWindow()==Handle(fixture),
                "expiry moves a card toward the corner without taking focus");
            await Until(()=>Popup<Canvas>()==null,"last preview fades and closes the window");
        }finally{Shots.PreviewMs=duration;}
    }
    static async Task Series(){
        Shots.ClipboardOnly=true;
        int duration=Shots.PreviewMs;
        try{
            Shots.PreviewMs=200;
            Shots.Preview(new Shots.Shot(Frame(1)),true);
            var brief=Popup<Canvas>();
            Check(brief!=null && ((Canvas)brief.Content).RenderTransform.Value.IsIdentity,
                "short preview is readable without an entrance");
            await Until(()=>Popup<Canvas>()==null,"short preview closes");
        }finally{Shots.PreviewMs=duration;}
        Window w=null;
        for(int i=1;i<=4;i++){
            if(w!=null)Hide(w);
            Shots.Corner=i-1;
            w=await Capture(i,false);
            var corner=Center(w);var mid=Center(fixture);
            Check((corner.X<mid.X)==((Shots.Corner&1)!=0) && (corner.Y<mid.Y)==(Shots.Corner>=2),"thumbnail corner "+Shots.Corner);
            var stack=Cards(w).OrderByDescending(g=>Panel.GetZIndex(g)).ToArray();
            Check(stack.Length==Math.Min(i,3),"only three recent thumbnails remain "+i);
            for(int j=0;j<stack.Length;j++){
                var frame=(ImageBrush)stack[j].Children.OfType<Border>().Single(b=>b.Background is ImageBrush).Background;
                Check(Match((BitmapSource)frame.ImageSource,i-stack.Length+1+j) && frame.Stretch==Stretch.UniformToFill &&
                    ReferenceEquals(frame.ImageSource,((Shots.ThumbCard)stack[j].Tag).Shot.Image),
                    "original snapshot rendered and retained at its stack index "+j);
                Check(stack[j].Width==stack[0].Width && stack[j].Height==stack[0].Height &&
                    Math.Abs(Canvas.GetLeft(stack[j])-Canvas.GetLeft(stack[0])-((Shots.Corner&1)==0?-10:10)*j)<.01 &&
                    Math.Abs(Canvas.GetTop(stack[j])-Canvas.GetTop(stack[0])-(Shots.Corner<2?-10:10)*j)<.01,
                    "folded shots extend toward the center from the oldest anchor");
            }
        }
        Shots.Corner=0;
        await Until(()=>Popup<Canvas>()==null,"automatic fade and close");
        await ExpiryMotion();
        Shots.Animate=false;
        w=await Capture(5,true);
        Check(Cards(w).All(b=>!b.HasAnimatedProperties && b.RenderTransform.Value.IsIdentity),
            "disabled preview motion");
        Check(Cards(w).Count()==1 && ((Canvas)w.Content).Children.Count==1,"quiet series starts at one without a pin");
        int before=clicks;
        await Click(w,fixture);
        Check(clicks==before+1 && GetForegroundWindow()==Handle(fixture) && EditorWindow()==null && w.IsVisible,
            "quiet preview passes click without activation");
        Hide(w);
        // The next interactive preview reuses this corner. Leave the click-through target first.
        Forms.Cursor.Position=Center(fixture);
        await Task.Delay(75);
        Shots.Animate=true;
        w=await Capture(6,false);
        w=await Capture(7,false);
        var baseCard=Facing(w);
        var basePosition=baseCard.PointToScreen(new Point());
        Forms.Cursor.Position=Center(w);
        var pin=((Canvas)w.Content).Children.OfType<StackPanel>().Single();
        await Until(()=>pin.Visibility==Visibility.Visible && Cards(w).Count()==2 &&
            Cards(w).All(c=>c.RenderTransform.Value.IsIdentity) && Cards(w).Any(c=>Canvas.GetTop(c)<Canvas.GetTop(baseCard)),
            "hover reveals both live images and a single pin");
        Check(baseCard.PointToScreen(new Point())==basePosition && GetForegroundWindow()==Handle(fixture),
            "hover does not move the anchor or activate the preview");
        var selected=Cards(w).OrderBy(c=>Canvas.GetTop(c)).First();
        Check(Match(((Shots.ThumbCard)selected.Tag).Shot.Image,7),"newer source is on top after hover");
        await Click(w,w,selected);
        await Until(()=>EditorWindow()!=null && EditorWindow().IsActive,"interactive preview opens editor");
        var editor=EditorWindow();
        var gallery=(StackPanel)editor.FindName("gallery");
        var firstPreview=((Grid)((Button)gallery.Children[0]).Content).Children.OfType<Image>().Single();
        Check(gallery.Children.Count==2 && ((BitmapSource)firstPreview.Source).PixelWidth>0,
            "editor receives both interactive frames in its gallery");
        var stage=(Canvas)editor.FindName("stage");
        Check(Math.Abs(stage.Width/stage.Height-(256.0+7)/144)<.001,"clicked frame is active");
        editor.Close();
        Forms.Cursor.Position=Center(fixture);
        fixture.Activate();
        Shots.Save(Frame(6),false,true);
        var current=Handle(Popup<Canvas>());
        Check(Shots.Hide() && !IsWindowVisible(current) &&
            GetForegroundWindow()==Handle(fixture),"new capture cancels entry and preserves focus");
        await Until(()=>!Shots.Working,"delivery finished after hiding the preview");
        Check(!Shots.CanRetry && Match(Clipboard.GetImage(),6),"cancelled animation did not cancel delivery");
    }
    static async Task LongDrag(){
        Shots.ClipboardOnly=true;
        var thumb=await Capture(9,false);
        var from=Center(thumb);
        var to=Center(fixture);
        var source=Handle(thumb);
        var target=Handle(fixture);
        Forms.Cursor.Position=from;
        await Task.Delay(80);
        Check(WindowFromPoint(from)==source && WindowFromPoint(to)==target &&
            Forms.Control.MouseButtons==Forms.MouseButtons.None && GetForegroundWindow()==target,"long drag starts on preview");
        bool busy=false,visible=false;
        thumb.QueryContinueDrag+=delegate{busy=Shots.Busy;};
        await Task.Run(delegate{
            mouse_event(2,0,0,0,0);
            try{
                Thread.Sleep(80);
                Forms.Cursor.Position=new Pixel(from.X-16,from.Y);
                Thread.Sleep(120);
                if(WindowFromPoint(to)!=target)return;
                Forms.Cursor.Position=to;
                Thread.Sleep(Shots.PreviewMs+450);
                visible=IsWindowVisible(source);
            }finally{
                if(WindowFromPoint(Forms.Cursor.Position)!=target)Forms.Cursor.Position=from;
                mouse_event(4,0,0,0,0);
            }
        });
        Check(visible && busy,"preview and session survive drag past timeout");
        await Until(()=>!Shots.Busy && Popup<Canvas>()==null,"drag releases session and restarts preview timeout");
    }
    static async Task Retry(){
        Shots.ClipboardOnly=false;
        string name=@"Local\ScreenPick.Delivery."+Guid.NewGuid().ToString("N");
        uint seq=GetClipboardSequenceNumber();
        using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,name+".ready"))
        using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,name+".stop"))
        using(var holder=Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--hold "+name){
            CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,UseShellExecute=false})){
            try {
                await Until(()=>ready.WaitOne(0),"other process locked clipboard",1500);
                Shots.Save(Frame(7),false,false);
                await Until(()=>Shots.CanRetry && RecoveryNotice()!=null,"copy failed and retry notice appeared");
                Check(seq==GetClipboardSequenceNumber(),"failed copy did not clear clipboard");
                string path=Directory.GetFiles(Shots.Folder,"*.png").Single();
                using(var f=File.OpenRead(path))Check(Match(BitmapFrame.Create(f),7),"disk save succeeds under clipboard lock");
                var labels=((StackPanel)((Border)RecoveryNotice().Content).Child).Children.OfType<TextBlock>();
                Check(labels.Any(t=>t.Text==Ui.T("PNG сохранён")) &&
                    labels.All(t=>!t.Text.Contains(Path.GetFileName(path)) && !t.Text.Contains(Shots.Folder)),
                    "notice confirms the saved PNG without exposing a file name or folder");
            } finally {stop.Set();holder.WaitForExit(1000);}
            Check(holder.HasExited && holder.ExitCode==0,"clipboard released");
        }
        await Task.Delay(210);
        var notice=RecoveryNotice();
        var panel=(StackPanel)((Border)notice.Content).Child;
        var retry=panel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b=>(string)b.Content==Ui.T("Повторить"));
        await Click(notice,notice,retry);
        await Until(()=>seq!=GetClipboardSequenceNumber() && !Shots.CanRetry,"retry via real notification click");
        await Task.Delay(160);
        Check(Match(Clipboard.GetImage(),7) && Directory.GetFiles(Shots.Folder,"*.png").Length==1,
            "retry delivered exact image without duplicate file");
        Shots.Hide();
    }
    static Window RecoveryNotice(){
        return Application.Current.Windows.Cast<Window>().FirstOrDefault(w=>w.IsVisible && w.Title==Ui.T("ScreenPick · Ошибка сохранения или копирования"));
    }
    static void PasteInWord(){
        var type=Type.GetTypeFromProgID("Word.Application");
        if(type==null || Process.GetProcessesByName("WINWORD").Length>0){
            Console.WriteLine("SKIP Word unavailable or already running");return;
        }
        dynamic word=Activator.CreateInstance(type);
        dynamic doc=null;
        if(word.Visible || word.Documents.Count!=0)throw new Exception("existing Word instance");
        try {
            doc=word.Documents.Add(Visible:false);
            Check(Match(Clipboard.GetImage(),7),"neutral clipboard before Word paste");
            doc.Range(0,0).Paste();
            Check(doc.InlineShapes.Count==1 || doc.Shapes.Count==1,"image pasted into a new unsaved Word document");
        } finally {
            if(doc!=null)doc.Close(0);
            if(!word.Visible && word.Documents.Count==0)word.Quit(0);
        }
    }
    static async Task ExplorerDrop(){
        string name="ScreenPick Drop "+Guid.NewGuid().ToString("N");
        string target=Directory.CreateDirectory(Path.Combine(Shots.Folder,name)).FullName;
        var existing=new HashSet<IntPtr>();
        EnumWindows((h,d)=>{existing.Add(h);return true;},IntPtr.Zero);
        IntPtr folder=IntPtr.Zero;
        string copy=null;
        Func<IntPtr,bool> ours=h=>{
            if(h==IntPtr.Zero || existing.Contains(h) || !IsWindowVisible(h))return false;
            var caption=new System.Text.StringBuilder(512);
            GetWindowText(h,caption,caption.Capacity);
            return caption.ToString().Contains(name);
        };
        try {
            using(var process=Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"/n,\""+target+"\""))
                await Until(()=>ours(folder=GetForegroundWindow()),"new test folder foreground");
            await Task.Delay(530);
            int pid;uint thread=GetWindowThreadProcessId(folder,out pid);
            var rect=new int[4];
            Check(Process.GetProcessById(pid).ProcessName=="explorer" && GetWindowRect(folder,rect),"File Explorer window");
            var to=new Pixel(rect[0]+(rect[2]-rect[0])*6/10,rect[1]+(rect[3]-rect[1])*6/10);
            Func<bool> valid=()=>{
                int owner;
                return GetForegroundWindow()==folder && ours(folder) && Forms.Control.ModifierKeys==Forms.Keys.None &&
                    GetWindowThreadProcessId(WindowFromPoint(to),out owner)==thread && pid==owner;
            };
            Check(valid() && Directory.GetFileSystemEntries(target).Length==0,"empty drop target");
            Shots.Save(Frame(8),false,false);
            await Until(()=>Directory.GetFiles(Shots.Folder,"*.png").Length==1 && Popup<Canvas>()!=null,"saved source and thumbnail");
            await Task.Delay(290);
            string file=Directory.GetFiles(Shots.Folder,"*.png").Single();
            copy=Path.Combine(target,Path.GetFileName(file));
            var thumb=Popup<Canvas>();
            var from=Center(thumb);
            Forms.Cursor.Position=from;
            await Task.Delay(65);
            Check(valid() && WindowFromPoint(from)==Handle(thumb) && Forms.Cursor.Position==from &&
                Forms.Control.MouseButtons==Forms.MouseButtons.None,"drag reaches thumbnail");
            await Task.Run(delegate{
                mouse_event(2,0,0,0,0);
                try {
                    Thread.Sleep(88);
                    Forms.Cursor.Position=new Pixel(from.X-16,from.Y);
                    Thread.Sleep(100);
                    if(valid()){Forms.Cursor.Position=to;Thread.Sleep(360);}
                } finally {
                    if(!valid() || Forms.Cursor.Position!=to)Forms.Cursor.Position=from;
                    mouse_event(4,0,0,0,0);
                }
            });
            await Until(()=>File.Exists(copy) && new FileInfo(copy).Length==new FileInfo(file).Length,"Explorer copied PNG");
            Check(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(copy)),"original and drop are byte-identical");
            using(var input=File.OpenRead(copy))Check(Match(BitmapFrame.Create(input),8),"dropped image pixels");
        } finally {
            Shots.Hide();
            if(ours(folder)){
                PostMessage(folder,0x10,0,0);
                for(int i=0;i<50 && IsWindowVisible(folder);i++)Thread.Sleep(25);
                Check(!IsWindowVisible(folder),"closed test folder");
            }
            if(copy!=null && File.Exists(copy))File.Delete(copy);
            Directory.Delete(target);
        }
    }
    static async Task Run(bool word,bool explorer){
        var start=Forms.Cursor.Position;
        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"delivery-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            Shots.Folder=dir;
            fixture=new Window{Title="DeliveryTest",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                WindowState=WindowState.Maximized,ShowInTaskbar=false,Background=Brushes.SteelBlue,
                Content=new TextBlock{Text="ScreenPick   ·   Проверка миниатюр",FontSize=26,Foreground=Brushes.White,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
            fixture.PreviewMouseLeftButtonDown+=delegate{clicks++;};
            fixture.Show();fixture.Activate();
            await Task.Delay(260);
            Forms.Cursor.Position=Center(fixture);
            Shots.Origin=new Point(Forms.Cursor.Position.X,Forms.Cursor.Position.Y);
            if(explorer){await ExplorerDrop();return;}
            uint seq=GetClipboardSequenceNumber();
            Shots.Open(Frame(0));
            await Task.Delay(400);
            Check(EditorWindow()!=null && EditorWindow().IsActive,"local editor activated");
            EditorWindow().Close();
            await Task.Delay(160);
            Check(seq==GetClipboardSequenceNumber() && Directory.GetFiles(dir).Length==0,"local open and close does not export");
            fixture.Activate();
            if(GetForegroundWindow()!=Handle(fixture)){
                // Closing the unowned editor may return focus to another application.
                fixture.Topmost=true;
                try{await Click(fixture,fixture);}finally{fixture.Topmost=false;}
            }
            Check(GetForegroundWindow()==Handle(fixture),"fixture owns focus before the first preview");
            await LongDrag();
            await Series();
            Check(Directory.GetFiles(dir).Length==0,"clipboard-only series leaves no files");
            await Retry();
            if(word)PasteInWord();
        } finally {
            Shots.Hide();
            Forms.Cursor.Position=start;
            foreach(var file in Directory.GetFiles(dir,"ScreenPick *.png"))File.Delete(file);
            Directory.Delete(dir);
        }
    }
    [STAThread] static int Main(string[] args){
        if(args.Length==2 && args[0]=="--hold")return Hold(args[1]);
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        int result=1;
        app.Startup+=async delegate{
            try {await Run(args.Contains("--word"),args.Contains("--explorer"));result=0;Console.WriteLine("ALL PASS");}
            catch(Exception error){Console.WriteLine(error);}
            finally{app.Shutdown();}
        };
        app.Run();
        return result;
    }
}
