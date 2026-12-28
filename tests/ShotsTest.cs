#if SHOTS_TEST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class OcrWord {}
internal static class LocalOcr {
    internal static Task<List<OcrWord>> Pending;
    internal static CancellationToken Token;
    public static Task<List<OcrWord>> Read(BitmapSource image){return Pending??Task.FromResult(new List<OcrWord>());}
    public static Task<List<OcrWord>> Read(BitmapSource image,CancellationToken token){Token=token;return Read(image);}
    public static List<Rect> SensitiveBounds(IList<OcrWord> words){return new List<Rect>{new Rect(4,5,20,12)};}
}
internal static class Clipboard {
    internal static bool Fail;
    internal static int Copies;
    internal static BitmapSource Image;
    public static void SetImage(BitmapSource image){
        Interlocked.Increment(ref Copies);
        if(Fail)throw new IOException("Clipboard unavailable");
        Image=image;
    }
}
internal sealed class SaveFileDialog {
    internal static string Target;
    internal static int Opens;
    public string FileName{get;set;}
    public string DefaultExt{get;set;}
    public string Filter{get;set;}
    public bool OverwritePrompt{get;set;}
    public bool? ShowDialog(){return ShowDialog(null);}
    public bool? ShowDialog(Window owner){
        Opens++;
        FileName=Target;
        return Target!=null;
    }
}
internal static class MessageBox {
    internal static MessageBoxResult Answer=MessageBoxResult.No,Default;
    public static MessageBoxResult Show(string text,string title,MessageBoxButton buttons,MessageBoxImage icon,MessageBoxResult choice){
        return Show(null,text,title,buttons,icon,choice);
    }
    public static MessageBoxResult Show(Window owner,string text,string title,MessageBoxButton buttons,MessageBoxImage icon,MessageBoxResult choice){
        Default=choice;return Answer;
    }
}
internal static class ShotsTest {
    static void Check(bool ok,string message){ if(!ok)throw new Exception(message); }
    static byte[] Pixel(BitmapSource image,int x,int y){
        byte[] result=new byte[4];
        new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(x,y,1,1),result,4,0);
        return result;
    }
    static BitmapSource Read(string path){
        using(var input=File.OpenRead(path))
            return BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
    }
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Call(Editor editor,string method,params object[] args){
        typeof(Editor).GetMethod(method,Private).Invoke(editor,args);
    }
    static Editor.Frame Current(Editor editor){
        var doc=typeof(Editor).GetProperty("Doc",Private).GetValue(editor,null);
        return (Editor.Frame)doc.GetType().GetField("Current").GetValue(doc);
    }
    static GeometryDrawing Preview(Editor editor){
        var picture=typeof(Editor).GetField("picture",Private).GetValue(editor);
        return (GeometryDrawing)picture.GetType().GetField("Preview").GetValue(picture);
    }
    static void CheckStroke(Editor editor,BitmapSource source){
        var first=new Point(12,12);
        // WPF synchronizes the pointer inside CaptureMouse, before that call returns.
        Func<bool> capture=delegate{Call(editor,"ExtendStroke",first);return true;};
        Call(editor,"BeginStroke",first,capture);
        Call(editor,"FinishStroke",new Point(98,12));
        Check(Current(editor).Marks.Count==1 && Pixel(Current(editor).Flatten(source),40,12)[1]<160,"first brush down");
        Call(editor,"History",false);
        Call(editor,"BeginStroke",first,capture);
        Call(editor,"FinishStroke",first);
        Check(Pixel(Current(editor).Flatten(source),12,12)[1]<175,"brush dot");
        Call(editor,"History",false);
        Call(editor,"BeginStroke",first,new Func<bool>(delegate{return false;}));
        Check(Current(editor).Marks.Count==0,"capture refused");
        foreach(int shape in new[]{5,6}){
            Call(editor,"Mode",shape);
            Call(editor,"BeginStroke",first,capture);
            Call(editor,"FinishStroke",new Point(98,56));
            var mark=(GeometryDrawing)Current(editor).Marks[0];
            Check(mark.Brush==null && mark.Pen!=null && (shape==5?mark.Geometry is RectangleGeometry:mark.Geometry is EllipseGeometry),"outline geometry");
            Call(editor,"History",false);
        }
        Call(editor,"Mode",0);
    }
    static BitmapSource Blur(){
        const int w=160,h=90;
        var pixels=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=(w*y+x)*4;
            pixels[i+(x<80?0:2)]=255;
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
        image.Freeze();
        var editor=new Editor(new[]{new Shots.Shot(image)});
        var window=(Window)typeof(Editor).GetField("window",Private).GetValue(editor);
        var button=((StackPanel)window.FindName("tools")).Children.OfType<Button>()
            .Single(b=>AutomationProperties.GetName(b)=="Размытие");
        var area=new Rect(24,14,112,64);
        Call(editor,"Apply",new Editor.Frame(area));
        Call(editor,"DetectText");
        var masked=Current(editor);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var first=new Point(29,21);
        Func<bool> capture=delegate{Call(editor,"ExtendStroke",first);return true;};
        Call(editor,"BeginStroke",first,capture);
        Check(Preview(editor).Geometry is EllipseGeometry,"round blur on pointer down");
        Call(editor,"ExtendStroke",new Point(29,44));
        Call(editor,"ExtendStroke",new Point(125,44));
        var live=Preview(editor);
        Check(live.Pen.StartLineCap==PenLineCap.Round && live.Pen.EndLineCap==PenLineCap.Round &&
              live.Pen.LineJoin==PenLineJoin.Round && live.Geometry is PathGeometry,"continuous round stroke");
        var trial=new Editor.Frame(masked);
        trial.Marks.Add(live);
        var during=Pixel(trial.Flatten(image),56,30);
        Call(editor,"FinishStroke",new Point(125,72));
        var frame=Current(editor);
        var blurred=frame.Flatten(image);
        var blend=Pixel(blurred,56,30);
        Check(frame.Marks.Count==2 && frame.Marks[1]==live && live.IsFrozen && during.SequenceEqual(blend),"live preview matches export");
        Check(blend[0]>50 && blend[2]>50 && blend[1]==0 && blend[3]==255,"blend across colour edge");
        Check(Pixel(blurred,56,52).SequenceEqual(new byte[]{0,0,255,255}),"inside bounding box but outside stroke stays sharp");
        Check(Pixel(blurred,5,5).SequenceEqual(new byte[]{0,0,0,255}),"mask stays opaque over blur");
        Call(editor,"History",false);
        Check(Current(editor)==masked && Pixel(masked.Flatten(image),56,30)[2]==255,"undo blur");
        Call(editor,"History",true);
        Check(Current(editor)==frame && Pixel(frame.Flatten(image),56,30).SequenceEqual(blend),"redo blur");
        var at=new Point(80,66);
        Call(editor,"BeginStroke",at,new Func<bool>(delegate{return true;}));
        Call(editor,"FinishStroke",at);
        var dot=(GeometryDrawing)Current(editor).Marks.Last();
        Check(dot.Geometry is EllipseGeometry && dot.Brush==live.Pen.Brush &&
              Pixel(Current(editor).Flatten(image),56,52)[0]>50,"blur tap reuses texture and paints a dot");
        Call(editor,"History",false);
        Call(editor,"BeginStroke",at,new Func<bool>(delegate{return true;}));
        Call(editor,"ExtendStroke",new Point(50,66));
        Call(editor,"FinishStroke",at);
        Check(Current(editor)!=frame && Pixel(Current(editor).Flatten(image),56,52)[0]>50,"stroke returning to origin");
        Call(editor,"History",false);
        Call(editor,"BeginStroke",at,new Func<bool>(delegate{return false;}));
        Check(Current(editor)==frame && Preview(editor)==null,"blur capture refused");
        Layout(editor,680,420);
        var width=(Button)typeof(Editor).GetField("thickness",Private).GetValue(editor);
        Check(width.Visibility==Visibility.Visible,"blur size control visible");
        var radii=new HashSet<double>();
        for(int size=0;size<3;size++){
            width.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Call(editor,"BeginStroke",at,new Func<bool>(delegate{return true;}));
            var mark=Preview(editor);
            radii.Add(((EllipseGeometry)mark.Geometry).RadiusX);
            Check(mark.Brush==dot.Brush,"diameter independent of strength");
            Call(editor,"Cancel");
        }
        Check(radii.Count==3 && Current(editor)==frame,"three sizes, cancel without history");
        var strengths=((StackPanel)window.FindName("tools")).Children.OfType<Button>()
            .Where(b=>AutomationProperties.GetName(b).StartsWith("Размытие · ")).ToArray();
        var textureWidths=new int[3];
        foreach(int level in new[]{2,0,1}){
            strengths[level].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check((string)strengths[level].Tag=="selected" && strengths.Count(b=>b.Tag!=null)==1,"blur strength");
            Call(editor,"BeginStroke",at,new Func<bool>(delegate{return true;}));
            var brush=(ImageBrush)Preview(editor).Brush;
            textureWidths[level]=((BitmapSource)brush.ImageSource).PixelWidth;
            Call(editor,"Cancel");
        }
        Check(textureWidths[0]>textureWidths[1] && textureWidths[1]>textureWidths[2],"strength controls filter resolution");
        Call(editor,"Mode",4);
        Call(editor,"BeginStroke",new Point(52,22),new Func<bool>(delegate{return true;}));
        Call(editor,"FinishStroke",new Point(117,65));
        var cropped=Current(editor);
        Check(Pixel(cropped.Flatten(image),28,22).SequenceEqual(blend),"crop keeps stroke aligned");
        Call(editor,"Mode",3);
        Call(editor,"BeginStroke",new Point(80,44),new Func<bool>(delegate{return true;}));
        var croppedBrush=(ImageBrush)Preview(editor).Brush;
        Check(croppedBrush!=dot.Brush && croppedBrush.Viewport==cropped.Bounds,"crop invalidates blur cache");
        Call(editor,"Cancel");
        Call(editor,"Mode",0);
        Check(strengths.All(b=>b.Visibility==Visibility.Collapsed),"brush restored");
        var tiny=new Editor.Frame(new Rect(0,0,2,2));
        Check(tiny.Blur(image,15).IsFrozen,"tiny frame");
        return blurred;
    }
    static void Favorite(Editor editor){
        var window=(Window)typeof(Editor).GetField("window",Private).GetValue(editor);
        var button=((StackPanel)window.FindName("actions")).Children.OfType<Button>()
            .First(b=>AutomationProperties.GetName(b).StartsWith("Сохранить копию"));
        var loop=new DispatcherFrame();
        var limit=DateTime.UtcNow.AddSeconds(5);
        bool clicked=false;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(10)};
        timer.Tick+=delegate{
            if(!clicked){
                clicked=true;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));return;
            }
            if(DateTime.UtcNow>=limit || !(bool)typeof(Editor).GetField("busy",Private).GetValue(editor))loop.Continue=false;
        };
        timer.Start();
        try{Dispatcher.PushFrame(loop);}finally{timer.Stop();}
        Check((string)button.Tag=="selected","favorite action");
    }
    static bool EditingBusy(Editor editor){return (bool)typeof(Editor).GetField("busy",Private).GetValue(editor);}
    static void Until(Func<bool> done){
        var frame=new DispatcherFrame();
        var deadline=DateTime.UtcNow.AddSeconds(4);
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(12)};
        timer.Tick+=delegate{if(done() || DateTime.UtcNow>=deadline)frame.Continue=false;};
        timer.Start();
        try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
        Check(done(),"Async test timed out");
    }
    static void AutoExports(BitmapSource image,string temp){
        string[] names={"Ctrl+C","Ctrl+S","Ctrl+Shift+S","Избранное"};
        var failures=new List<string>();
        for(int index=0;index<names.Length;index++){
            var folder=Directory.CreateDirectory(Path.Combine(temp,"auto-"+index)).FullName;
            Shots.Folder=folder;
            var editor=new Editor(new[]{new Shots.Shot(image)});
            var ocr=new TaskCompletionSource<List<OcrWord>>();
            var window=(Window)typeof(Editor).GetField("window",Private).GetValue(editor);
            LocalOcr.Pending=ocr.Task;
            Clipboard.Image=null;
            SaveFileDialog.Target=Path.Combine(folder,"named.png");
            SaveFileDialog.Opens=0;
            int operation=index;
            Action export=delegate{
                if(operation==0)Call(editor,"Copy");
                else if(operation==3){
                    var bar=(StackPanel)window.FindName("actions");
                    bar.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                } else Call(editor,"Save",operation==2,false);
            };
            Call(editor,"DetectText");
            export();
            Until(()=>!EditingBusy(editor));
            bool blocked=Clipboard.Image==null && SaveFileDialog.Opens==0 && !Directory.GetFiles(folder,"*.png",SearchOption.AllDirectories).Any();
            ocr.SetResult(new List<OcrWord>());
            LocalOcr.Pending=null;
            var auto=(Button)typeof(Editor).GetField("auto",Private).GetValue(editor);
            Until(()=>auto.IsEnabled);
            export();
            Until(()=>!EditingBusy(editor));
            var files=Directory.GetFiles(folder,"*.png",SearchOption.AllDirectories);
            bool safe=operation==0?Clipboard.Image!=null && Pixel(Clipboard.Image,5,5)[0]==0:
                files.Length==1 && Pixel(Read(files[0]),5,5)[0]==0;
            if(!blocked || !safe)failures.Add(names[index]);
            Console.WriteLine("Auto {0}: blocked={1}, masked export after OCR={2}",names[index],blocked,safe);
        }
        Check(failures.Count==0,"Auto export failures: "+string.Join(", ",failures));
    }
    static void RetryRedacted(BitmapSource image,string temp){
        var path=Path.Combine(temp,"broken-folder");
        File.WriteAllText(path,"File in place of output directory");
        Shots.Folder=path;
        Clipboard.Fail=true;
        var shot=Shots.Publish(image,false);
        Until(()=>shot.Pending.IsCompleted);
        Check(Shots.CanRetry,"Capture failures available for recovery");
        var editor=new Editor(new[]{shot});
        Call(editor,"DetectText");
        Shots.Folder=Directory.CreateDirectory(Path.Combine(temp,"recovered")).FullName;
        Favorite(editor);
        Call(editor,"History",false);
        Clipboard.Fail=false;
        Clipboard.Image=null;
        RecoveryAction("Повторить");
        Until(()=>shot.Pending.IsCompleted);
        Shots.Hide();
        bool safeDisk=shot.File!=null && Pixel(Read(shot.File.FullName),5,5)[0]==0;
        bool safeCopy=Clipboard.Image!=null && Pixel(Clipboard.Image,5,5)[0]==0;
        Console.WriteLine("Retry after favorite: PNG masked={0}, clipboard masked={1}",safeDisk,safeCopy);
        Check(safeDisk && safeCopy,"Original pixels escaped through retry");
    }
    static void AutoInterrupted(BitmapSource image){
        foreach(bool cancel in new[]{true,false}){
            var editor=new Editor(new[]{new Shots.Shot(image)});
            var previous=Current(editor);
            var ocr=new TaskCompletionSource<List<OcrWord>>();
            Clipboard.Image=null;
            LocalOcr.Pending=ocr.Task;
            Call(editor,"DetectText");
            Call(editor,"Copy");
            if(cancel){
                Call(editor,"StopDetection");
                Check(LocalOcr.Token.IsCancellationRequested,"Esc cancels the OCR request");
                ocr.SetResult(new List<OcrWord>());
            }else ocr.SetException(new IOException("OCR unavailable"));
            LocalOcr.Pending=null;
            var auto=(Button)typeof(Editor).GetField("auto",Private).GetValue(editor);
            Until(()=>auto.IsEnabled);
            Check(Current(editor)==previous && Clipboard.Image==null,"Interrupted OCR commits no masks or export");
            Call(editor,"DetectText");
            Call(editor,"Copy");
            Until(()=>!EditingBusy(editor));
            Check(Clipboard.Image!=null && Pixel(Clipboard.Image,5,5)[0]==0,"Fresh OCR and masked export after interruption");
        }
        Console.WriteLine("PASS OCR cancellation, late completion and exception");
    }
    static void RecoveryAction(string action){
        var rows=(StackPanel)Shots.RecoveryOptions();
        var entry=(StackPanel)rows.Children[0];
        var button=entry.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single(b=>(string)b.Content==action);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static void Recovery(BitmapSource image,string temp){
        var path=Path.Combine(temp,"blocked-destination");
        File.WriteAllText(path,"File in place of output directory");
        Shots.Folder=path;
        Clipboard.Fail=false;
        Clipboard.Image=null;
        int copies=Clipboard.Copies;
        var shot=Task.Run(()=>Shots.BeginPublish(image,false)).GetAwaiter().GetResult();
        Until(()=>shot.Recovery.Copying.IsCompleted && shot.Writing.IsCompleted);
        Shots.Track(shot);
        Until(()=>shot.Pending.IsCompleted);
        Check(Clipboard.Copies==copies+1,"cold completion must not submit the clipboard twice");
        var options=(StackPanel)Shots.RecoveryOptions();
        var labels=((StackPanel)options.Children[0]).Children.OfType<TextBlock>().Select(t=>t.Text).ToArray();
        Check(!Shots.Working && Shots.Busy && Shots.CanRetry && shot.File==null && Clipboard.Image==image &&
            labels.Contains("Снимок скопирован в буфер"),"PNG failure reports successful clipboard and stays available");
        Check(!Shots.ConfirmExit() && MessageBox.Default==MessageBoxResult.No && Shots.CanRetry,"Exit preserves by default");
        MessageBox.Answer=MessageBoxResult.Yes;
        Check(Shots.ConfirmExit() && Shots.CanRetry,"Confirmed exit can proceed, recoverable if setup fails");
        MessageBox.Answer=MessageBoxResult.No;
        RecoveryAction("Отказаться…");
        Check(Shots.CanRetry,"Cancel discard keeps the shot");
        SaveFileDialog.Target=null;
        RecoveryAction("Сохранить как…");
        Check(Shots.CanRetry && shot.File==null,"Cancel Save As keeps the shot");
        SaveFileDialog.Target=Path.Combine(temp,"recovered-png.png");
        RecoveryAction("Сохранить как…");
        Until(()=>shot.Pending.IsCompleted);
        Check(!Shots.Busy && shot.File.FullName==SaveFileDialog.Target && Pixel(Read(shot.File.FullName),5,5)[0]==255,
            "Save As recovers PNG with the default folder still unavailable");

        var cropped=Shots.Publish(image,false);
        Until(()=>cropped.Pending.IsCompleted);
        var editor=new Editor(new[]{cropped});
        Call(editor,"Apply",new Editor.Frame(new Rect(0,0,80,60)));
        Call(editor,"Copy");
        Until(()=>!EditingBusy(editor));
        Shots.Folder=temp;
        RecoveryAction("Повторить");
        Until(()=>cropped.Pending.IsCompleted);
        Check(!Shots.CanRetry && Read(cropped.File.FullName).PixelWidth==80 && Clipboard.Image.PixelHeight==60,
            "Retry after explicit copy preserves the crop");

        Shots.Folder=path;
        var unsaved=Shots.Publish(image,false);
        Until(()=>unsaved.Pending.IsCompleted);
        var active=new Editor(new[]{unsaved});
        Call(active,"Apply",new Editor.Frame(new Rect(8,6,65,45)));
        Shots.Folder=temp;
        RecoveryAction("Повторить");
        Until(()=>unsaved.Pending.IsCompleted);
        var recovered=Read(unsaved.File.FullName);
        Check(!Shots.CanRetry && recovered.PixelWidth==65 && recovered.PixelHeight==45,
            "Retry must not export pixels outside an unsaved crop");

        Shots.ClipboardOnly=true;
        Clipboard.Fail=true;
        var copyOnly=Shots.Publish(image,false);
        Until(()=>copyOnly.Pending.IsCompleted);
        SaveFileDialog.Target=Path.Combine(temp,"copy-only-recovery.png");
        RecoveryAction("Сохранить как…");
        Until(()=>copyOnly.Pending.IsCompleted);
        Check(Shots.CanRetry && copyOnly.File.FullName==SaveFileDialog.Target && File.Exists(SaveFileDialog.Target),
            "Copy-only failure can save a PNG while the clipboard remains unavailable");
        MessageBox.Answer=MessageBoxResult.Yes;
        RecoveryAction("Отказаться…");
        Check(!Shots.Busy && File.Exists(SaveFileDialog.Target),"Confirmed discard releases only the unfinished operation");
        var background=Shots.Publish(image,false);
        var second=Shots.Publish(image,false);
        Until(()=>background.Pending.IsCompleted && second.Pending.IsCompleted);
        RecoveryAction("Повторить");
        Until(()=>background.Pending.IsCompleted);
        Check(((Panel)Shots.RecoveryOptions()).Children.Count==2,"Repeated error keeps both shots available");
        RecoveryAction("Отказаться…");
        Check(((Panel)Shots.RecoveryOptions()).Children.Count==1,"Discard affects the selected shot only");
        MessageBox.Answer=MessageBoxResult.No;
        Check(!Shots.ConfirmExit(null,true) && Shots.CanRetry,"Cancel keeps background recovery");
        MessageBox.Answer=MessageBoxResult.Yes;
        Check(Shots.ConfirmExit(null,true) && !Shots.Busy,"Confirmed background discard releases recovery");
        Shots.Hide();
        Shots.ClipboardOnly=Clipboard.Fail=false;
        MessageBox.Answer=MessageBoxResult.No;
        Console.WriteLine("PASS partial success, exit confirmation, Save As and confirmed discard");
    }
    static void PopupLayout(BitmapSource image){
        var laptop=Shots.ThumbSize(1536,816,1920,1080);
        var large=Shots.ThumbSize(2560,1392,3840,2160);
        var scaled=Shots.ThumbSize(1920,1032,3840,2160);
        Check(laptop.Width==192 && large.Width==312 && scaled.Width*2>laptop.Width*1.25,
            "thumbnail follows logical work area at 125%, 150% and 200%");
        foreach(var work in new[]{new Size(1024,536),new Size(720,1212),new Size(1536,816),new Size(2560,1392)}){
            foreach(var pixels in new[]{new Size(1,1),new Size(3840,1),new Size(1,3840),new Size(1024,2048)}){
                var size=Shots.ThumbSize(work.Width,work.Height,(int)pixels.Width,(int)pixels.Height);
                Check(size.Width>=68 && size.Height>=54 && size.Width+44<=work.Width &&
                    size.Height+8+40<=work.Height,"thumbnail and stack remain inside work area");
            }
        }
        var duration=Shots.PreviewMs;
        Shots.PreviewMs=0;
        Shots.Preview(new Shots.Shot(image),false);
        Check(!Shots.PopupVisible,"disabled thumbnail must not open a window");
        Shots.PreviewMs=duration;
        var previous=RenderOptions.ProcessRenderMode;
        var prepared=Shots.PreparePreview();
        Check(prepared!=null && !prepared.IsVisible && !Shots.PopupVisible && prepared.Content is Canvas &&
            RenderOptions.ProcessRenderMode==previous,"preparing the first thumbnail leaves other windows unaffected");
        prepared.Close();
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        var status=typeof(Shots).GetMethod("StatusBody",flags);
        string message="Для записи звука нужны компоненты мультимедиа Windows. Выключите звук или откройте «Настройки → Запись видео».";
        var body=(Border)status.Invoke(null,new object[]{"Запись недоступна",message});
        var text=(TextBlock)body.Child;
        Check(text.TextWrapping==TextWrapping.Wrap && body.DesiredSize.Height>68,"recording help wraps beyond two lines");
        string path=new string('a',1024)+".mp4";
        body=(Border)status.Invoke(null,new object[]{"Видео сохранено",path});
        Check(body.DesiredSize.Height<=190 && Equals(body.ToolTip,path),"long path bounded with full tooltip");
        var failure=new Shots.Failure{Shot=new Shots.Shot(image),Disk=true,Clipboard=true};
        var panel=(StackPanel)typeof(Shots).GetMethod("RecoveryIssue",flags).Invoke(null,new object[]{failure,true});
        panel.Measure(new Size(344,double.PositiveInfinity));
        panel.Arrange(new Rect(0,0,344,panel.DesiredSize.Height));
        var buttons=panel.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().ToArray();
        Check(buttons.Length==3 && buttons.All(b=>b.Focusable && b.IsTabStop && b.ActualWidth>0 &&
            b.TranslatePoint(new Point(b.ActualWidth,0),panel).X<=344.5),"recovery actions fit and are keyboard focusable");
        var column=new Rect(10,20,368,560);
        foreach(bool bottom in new[]{true,false}){
            var shown=new List<Rect>();
            foreach(double height in new[]{176,98,158}){
                var next=new Rect(column.Left,Shots.PopupTop(column,height,bottom,shown),368,height);
                Check(column.Contains(next) && shown.All(r=>!r.IntersectsWith(next)),"status, recovery and thumbnail fit together");
                shown.Insert(0,next);
            }
            var first=shown.Last();
            shown.Remove(first);
            Check(Shots.PopupTop(column,first.Height,bottom,shown)==first.Top,"new status fills a gap after dismissal");
        }
        Console.WriteLine("PASS thumbnail sizing, disabled preview, notification and recovery layout");
    }
    static void Layout(Editor editor,int width,int height){
        var window=(Window)typeof(Editor).GetField("window",Private).GetValue(editor);
        var root=(FrameworkElement)window.Content;
        root.Measure(new Size(width,height));
        root.Arrange(new Rect(0,0,width,height));
        root.UpdateLayout();
        var bar=(StackPanel)window.FindName("tools");
        Check(bar.ActualWidth>400 && bar.ActualWidth<=width-18,"tools outside window");
        var actions=(StackPanel)window.FindName("actions");
        var gallery=(StackPanel)window.FindName("gallery");
        Check(gallery.TranslatePoint(new Point(gallery.ActualWidth,0),root).X<=actions.TranslatePoint(new Point(),root).X,"gallery overlaps save");
#if SHOTS_PREVIEW
        var frame=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        frame.Render(root);
        using(var stream=new MemoryStream()){
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            encoder.Save(stream);
            Console.WriteLine(Convert.ToBase64String(stream.ToArray()));
        }
#endif
    }
    [STAThread] static void Main(string[] args){
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pixels=Enumerable.Repeat((byte)255,120*100*4).ToArray();
        for(int i=3;i<pixels.Length;i+=4)pixels[i]=0;
        var image=BitmapSource.Create(120,100,96,96,PixelFormats.Bgr32,null,pixels,120*4);
        image.Freeze();
        if(args.Length==1 && args[0]=="--popup"){PopupLayout(image);return;}
        if(args.Length>0){
            var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ScreenPick-regression-"+Guid.NewGuid().ToString("N"))).FullName;
            try{
                if(args[0]=="--auto")AutoExports(image,folder);
                else if(args[0]=="--retry")RetryRedacted(image,folder);
                else if(args[0]=="--recovery")Recovery(image,folder);
                else throw new ArgumentException(args[0]);
            }finally{Directory.Delete(folder,true);}
            return;
        }
        PopupLayout(image);
        var group=new[]{new Shots.Shot(image),new Shots.Shot(image),new Shots.Shot(image)};
        var editor=new Editor(group);
        Layout(editor,1060,740);
        CheckStroke(editor,image);
        Call(editor,"Mode",2);
        Call(editor,"TextAt",new Point(5,28));
        ((TextBox)typeof(Editor).GetField("entry",Private).GetValue(editor)).Text="Фрагмент";
        Call(editor,"CommitText");
        Check(Current(editor).Marks.Count==1 && !Current(editor).Marks[0].Bounds.IsEmpty,"text");
        Call(editor,"Mode",1);
        Call(editor,"Add",Editor.Arrow(new Point(4,87),new Point(84,65),3,Brushes.Crimson));
        Call(editor,"DetectText");
        Check(Current(editor).Marks.Count==3 && Pixel(Current(editor).Flatten(image),5,5)[0]==0,"auto");
        Call(editor,"History",false);
        Check(Current(editor).Marks.Count==2 && Pixel(Current(editor).Flatten(image),5,5)[0]==255,"undo auto");
        Call(editor,"History",true);
        Check(Current(editor).Marks.Count==3 && Pixel(Current(editor).Flatten(image),5,5)[0]==0,"redo auto");
        Layout(editor,1060,740);Layout(editor,680,420);Layout(editor,755,520);
        var a=new Editor.Frame(new Rect(0,0,120,100));
        var crop=Editor.Pixels(new Rect(16.4,18.6,94.3,100),a.Bounds);
        Check(crop==new Rect(16,18,95,82),"crop + clamp");
        var b=new Editor.Frame(a){Bounds=crop};
        b.Marks.Add(Editor.Frame.Cover(new Rect(20,24,26,16)));
        b.Marks.Add(Editor.Arrow(new Point(62,72),new Point(108,72),6,Brushes.Red));
        var png=b.Flatten(image);
        Check(png.IsFrozen && png.PixelWidth==95 && png.PixelHeight==82 && a.Marks.Count==0,"immutable history");
        Check(Pixel(png,4,6).SequenceEqual(new byte[]{0,0,0,255}),"opaque mask corner");
        Check(Pixel(png,29,21).SequenceEqual(new byte[]{0,0,0,255}),"opaque mask end");
        Check(Pixel(png,30,21).All(p=>p==255),"white background");
        Check(Pixel(png,58,54).SequenceEqual(new byte[]{0,0,255,255}),"arrow");
        Check(Pixel(a.Flatten(image),20,24).All(p=>p==255),"undo");
        var temp=Path.Combine(Path.GetTempPath(),"CircleSnip-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string favorites=Path.Combine(temp,"Избранное");
        string appFolder=Path.Combine(temp,"Geometry Dash");
        try {
            Shots.Folder=temp;
            var blurred=Read(Shots.Write(Blur(),temp,null,null).FullName);
            Check(Pixel(blurred,56,30)[0]>50 && Pixel(blurred,56,30)[2]>50,"blur exported to PNG");
            Shots.SourceApp="Geometry Dash.exe";
            var shot=new Shots.Shot(image);
            Shots.SourceApp="Other";
            Check(Shots.Destination(shot.App)==temp,"sorting opt-in");
            Shots.SortByApp=true;
            Check(Shots.Destination(shot.App)==appFolder,"per-shot app");
            Check(Shots.Destination(@"..\..\CON.exe")==Path.Combine(temp,"_CON"),"reserved name");
            Check(Shots.Destination("..")==temp && Shots.Destination(null)==temp,"invalid name");
            Check(Shots.Destination(@"C:\games\A:B.exe")==Path.Combine(temp,"A_B"),"one directory");
            var sorted=Shots.WriteAsync(image,Shots.Destination(shot.App),null,null).Result;
            Check(sorted.DirectoryName==appFolder && Read(sorted.FullName).PixelWidth==image.PixelWidth,"sorted PNG");
            Favorite(editor);Favorite(editor);
            string[] saved=Directory.GetFiles(favorites,"*.png");
            Check(saved.Length==1 && Pixel(Read(saved[0]),5,5)[0]==0 && group[0].File==null,"separate favorite includes redaction");
            var first=Shots.WriteAsync(image,temp,null,null).Result;
            var changed=Shots.WriteAsync(png,temp,first,null).Result;
            Check(changed.FullName==first.FullName && Read(first.FullName).PixelWidth==95,"save in place");
            Check(Pixel(Read(first.FullName),4,6).SequenceEqual(new byte[]{0,0,0,255}),"PNG mask");
            File.WriteAllText(first.FullName,"untouched");
            var other=Shots.Write(image,temp,changed,null);
            Check(other.FullName!=first.FullName && File.ReadAllText(first.FullName)=="untouched","changed externally");
            bool failed=false;
            try {Shots.Write(png,temp,null,first.FullName);} catch(IOException){failed=true;}
            Check(failed && File.ReadAllText(first.FullName)=="untouched","no accidental overwrite");
            Check(Directory.GetFiles(temp,"*.tmp").Length==0,"no partial files");
            var jobs=Enumerable.Range(0,8).Select(i=>Task.Run(()=>Shots.Write(image,temp,null,null))).ToArray();
            Task.WaitAll(jobs);
            Check(jobs.Select(t=>t.Result.FullName).Distinct().Count()==8,"burst names");
        } finally {
            foreach(var folder in new[]{favorites,appFolder}){
                if(!Directory.Exists(folder))continue;
                foreach(var file in Directory.GetFiles(folder))File.Delete(file);
                Directory.Delete(folder);
            }
            foreach(var file in Directory.GetFiles(temp))File.Delete(file);
            Directory.Delete(temp);
        }
        Console.WriteLine("PASS Bgr32, reentrant brush, WPF layout, crop, blur, masks, arrow, history, favorite, app names, atomic save, external changes, burst");
        AutoInterrupted(image);
        var regressions=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ScreenPick-regression-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            Shots.SortByApp=false;
            AutoExports(image,regressions);
            RetryRedacted(image,regressions);
            Recovery(image,regressions);
        }finally{Directory.Delete(regressions,true);}
    }
}
#endif
