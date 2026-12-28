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
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed class OcrWord {}
internal sealed class IncompleteOcrPage : List<OcrWord> {
    internal IncompleteOcrPage(IEnumerable<OcrWord> words) : base(words) {}
}
internal static class LocalOcr {
    internal static Task<List<OcrWord>> Pending;
    internal static CancellationToken Token;
    public static Task<List<OcrWord>> Read(BitmapSource image){return Pending??Task.FromResult(new List<OcrWord>());}
    public static Task<List<OcrWord>> Read(BitmapSource image,CancellationToken token){Token=token;return Read(image);}
    public static List<Rect> SensitiveBounds(IList<OcrWord> words){
        return words is IncompleteOcrPage && words.Count==0?new List<Rect>():new List<Rect>{new Rect(4,5,20,12)};
    }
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
    static object Call(Editor editor,string method,params object[] args){
        return typeof(Editor).GetMethod(method,Private).Invoke(editor,args);
    }
    static T Field<T>(Editor editor,string field){
        return (T)typeof(Editor).GetField(field,Private).GetValue(editor);
    }
    static void Stroke(Editor editor,Point start,Func<bool> capture,bool secondClick=false){
        Call(editor,"BeginStroke",start,capture,secondClick);
    }
    static Editor.Frame Current(Editor editor){
        var doc=typeof(Editor).GetProperty("Doc",Private).GetValue(editor,null);
        return (Editor.Frame)doc.GetType().GetField("Current").GetValue(doc);
    }
    static GeometryDrawing Preview(Editor editor){
        var picture=typeof(Editor).GetField("picture",Private).GetValue(editor);
        return (GeometryDrawing)picture.GetType().GetField("Preview").GetValue(picture);
    }
    static T MarkField<T>(Drawing drawing,string key){
        var mark=typeof(Editor).GetMethod("MarkOf",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{drawing});
        return (T)mark.GetType().GetField(key).GetValue(mark);
    }
    static Drawing PictureDrawing(Editor editor,string field){
        var picture=Field<FrameworkElement>(editor,"picture");
        return (Drawing)picture.GetType().GetField(field).GetValue(picture);
    }
    static void CheckLiveStroke(BitmapSource source){
        var editor=new Editor(new[]{new Shots.Shot(source)});
        var box=new Rect(15,16,90,60);
        Call(editor,"Apply",new Editor.Frame(box));
        Layout(editor,1060,740);
        var stage=Field<Canvas>(editor,"stage");
        stage.RenderTransform=Transform.Identity;
        Func<int,byte[]> sample=x=>{
            stage.UpdateLayout();
            var pixels=new RenderTargetBitmap(90,60,96,96,PixelFormats.Pbgra32);
            pixels.Render(stage);
            return Pixel(pixels,x,24);
        };
        var first=new Point(21,40);
        Stroke(editor,first,delegate{return true;});
        Call(editor,"ExtendStroke",new Point(86,40));
        Check(sample(37)[1]<175,"live ink uses cropped image coordinates");
        Call(editor,"Cancel");
        Check(sample(37).All(p=>p==255),"cancel clears the live ink");
        Call(editor,"Add",Editor.Frame.Cover(new Rect(45,30,18,18)));
        Stroke(editor,first,delegate{return true;});
        Call(editor,"ExtendStroke",new Point(86,40));
        Check(sample(37).SequenceEqual(new byte[]{0,0,0,255}) && sample(22)[1]<175,
            "opaque areas must remain above ink during the drag");
        Call(editor,"FinishStroke",new Point(86,40));
        Check(sample(37).SequenceEqual(Pixel(Current(editor).Flatten(source),37,24)),"commit retains cover");
        Console.WriteLine("PASS live ink, crop, cancel and opaque preview order");
    }
    static void CheckStroke(Editor editor,BitmapSource source){
        var first=new Point(12,12);
        // WPF synchronizes the pointer inside CaptureMouse, before that call returns.
        Func<bool> capture=delegate{Call(editor,"ExtendStroke",first);return true;};
        Stroke(editor,first,capture);
        Call(editor,"FinishStroke",new Point(98,12));
        Check(Current(editor).Marks.Count==1 && Pixel(Current(editor).Flatten(source),40,12)[1]<160,"first brush down");
        Call(editor,"History",false);
        Stroke(editor,first,capture);
        Call(editor,"FinishStroke",first);
        Check(Pixel(Current(editor).Flatten(source),12,12)[1]<175,"brush dot");
        Call(editor,"History",false);
        Stroke(editor,first,delegate{return false;});
        Check(Current(editor).Marks.Count==0,"capture refused");
        Stroke(editor,first,capture);
        var path=Enumerable.Range(13,72).Select(x=>new Point(x,12))
            .Concat(Enumerable.Range(1,40).Select(y=>new Point(84,12+y)))
            .Concat(Enumerable.Range(1,28).Select(y=>new Point(84,52-y))).ToArray();
        foreach(var p in path)Call(editor,"ExtendStroke",p);
        var preview=Field<PolyLineSegment>(editor,"line").Points;
        Check(preview.Count<path.Length/2 && preview.Contains(new Point(84,12)) && preview.Contains(new Point(84,52)),
            "the preview preserves corners and direction changes");
        Call(editor,"FinishStroke",path.Last());
        var geometry=(PathGeometry)((GeometryDrawing)Current(editor).Marks.Single()).Geometry;
        Check(((PolyLineSegment)geometry.Figures[0].Segments[0]).Points.SequenceEqual(path),
            "the saved path contains every sampled point");
        var before=Current(editor);
        Drag(editor,first,first);
        Check(PictureDrawing(editor,"Selection")==before.Marks[0],"a click selects existing ink with the brush");
        var blank=new Point(25,65);
        Drag(editor,blank,blank);
        Check(PictureDrawing(editor,"Selection")==null && Current(editor)==before,"click away clears selection without painting a dot");
        Stroke(editor,blank,capture);
        Call(editor,"Cancel");
        Check(Field<List<Point>>(editor,"samples")==null && Current(editor)==before,"cancellation releases the sampled path");
        Call(editor,"History",false);
        foreach(int shape in new[]{5,6}){
            Call(editor,"Mode",shape);
            Stroke(editor,first,capture);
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
        Call(editor,"PickVariant",3);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var first=new Point(29,21);
        Func<bool> capture=delegate{Call(editor,"ExtendStroke",first);return true;};
        Stroke(editor,first,capture);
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
        Stroke(editor,at,delegate{return true;});
        Call(editor,"FinishStroke",at);
        var dot=(GeometryDrawing)Current(editor).Marks.Last();
        Check(dot.Geometry is EllipseGeometry && dot.Brush==live.Pen.Brush &&
              Pixel(Current(editor).Flatten(image),56,52)[0]>50,"blur tap reuses texture and paints a dot");
        Call(editor,"History",false);
        Stroke(editor,at,delegate{return true;});
        Call(editor,"ExtendStroke",new Point(50,66));
        Call(editor,"FinishStroke",at);
        Check(Current(editor)!=frame && Pixel(Current(editor).Flatten(image),56,52)[0]>50,"stroke returning to origin");
        Call(editor,"History",false);
        Stroke(editor,at,delegate{return false;});
        Check(Current(editor)==frame && Preview(editor)==null,"blur capture refused");
        Layout(editor,680,420);
        var width=(Button)typeof(Editor).GetField("thickness",Private).GetValue(editor);
        Check(width.Visibility==Visibility.Visible,"blur size control visible");
        var radii=new HashSet<double>();
        for(int size=0;size<3;size++){
            width.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Stroke(editor,at,delegate{return true;});
            var mark=Preview(editor);
            radii.Add(((EllipseGeometry)mark.Geometry).RadiusX);
            Check(mark.Brush==dot.Brush,"diameter independent of strength");
            Call(editor,"Cancel");
        }
        Check(radii.Count==3 && Current(editor)==frame,"three sizes, cancel without history");
        var strengths=Field<Button[]>(editor,"strengths");
        var textureWidths=new int[3];
        foreach(int level in new[]{2,0,1}){
            strengths[level].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check((string)strengths[level].Tag=="selected" && strengths.Count(b=>b.Tag!=null)==1,"blur strength");
            Stroke(editor,at,delegate{return true;});
            var brush=(ImageBrush)Preview(editor).Brush;
            textureWidths[level]=((BitmapSource)brush.ImageSource).PixelWidth;
            Call(editor,"Cancel");
        }
        Check(textureWidths[0]>textureWidths[1] && textureWidths[1]>textureWidths[2],"strength controls filter resolution");
        Call(editor,"Mode",4);
        Stroke(editor,new Point(52,22),delegate{return true;});
        Call(editor,"FinishStroke",new Point(117,65));
        var cropped=Current(editor);
        Check(Pixel(cropped.Flatten(image),28,22).SequenceEqual(blend),"crop keeps stroke aligned");
        Call(editor,"Mode",3);
        Stroke(editor,new Point(80,44),delegate{return true;});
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
            var auto=Field<Button[]>(editor,"modes")[3];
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
            var auto=Field<Button[]>(editor,"modes")[3];
            Until(()=>auto.IsEnabled);
            Check(Current(editor)==previous && Clipboard.Image==null,"Interrupted OCR commits no masks or export");
            Call(editor,"DetectText");
            Call(editor,"Copy");
            Until(()=>!EditingBusy(editor));
            Check(Clipboard.Image!=null && Pixel(Clipboard.Image,5,5)[0]==0,"Fresh OCR and masked export after interruption");
        }
        Console.WriteLine("PASS OCR cancellation, late completion and exception");
    }
    static void AutoPartial(BitmapSource image){
        foreach(bool found in new[]{true,false}){
            var editor=new Editor(new[]{new Shots.Shot(image)});
            var words=found?new[]{new OcrWord()}:Array.Empty<OcrWord>();
            LocalOcr.Pending=Task.FromResult<List<OcrWord>>(new IncompleteOcrPage(words));
            try{Call(editor,"DetectText");}
            finally{LocalOcr.Pending=null;}
            var status=Field<TextBlock>(editor,"tip").Text;
            int count=found?1:0;
            Check(status.Contains("Распознано частично") && status.Contains("Проверьте снимок вручную") &&
                status.Contains("Скрыто областей — "+count),"partial OCR warning includes the number of found areas");
            Check(Current(editor).Marks.Count==count,"partial OCR keeps the areas it found");
            Clipboard.Image=null;
            Call(editor,"Copy");
            Until(()=>!EditingBusy(editor));
            Check(Pixel(Clipboard.Image,5,5).SequenceEqual(found?new byte[]{0,0,0,255}:new byte[]{255,255,255,255}) &&
                Pixel(Clipboard.Image,40,40).All(p=>p==255),"partial OCR exports exactly the detected areas");
        }
        Console.WriteLine("PASS partial OCR warning and exact mask with and without detections");
    }
    static void HeldMask(BitmapSource image,string folder){
        var shot=new Shots.Shot(image);
        var editor=new Editor(new[]{shot,new Shots.Shot(image),new Shots.Shot(image)});
        Layout(editor,680,420);
        var window=Field<Window>(editor,"window");
        var gallery=(StackPanel)window.FindName("gallery");
        var firstTab=(Button)gallery.Children[0];
        var thumbnail=((Grid)firstTab.Content).Children.OfType<Image>().Single();
        Check(((BitmapSource)thumbnail.Source).PixelWidth<=38 && !ReferenceEquals(image,thumbnail.Source),"gallery holds a detached small bitmap");
        var hide=Field<Button[]>(editor,"modes")[3];
        LocalOcr.Token=CancellationToken.None;
        Call(editor,"PickVariant",7);
        Check((string)hide.Tag=="selected" && LocalOcr.Token==CancellationToken.None,"manual protection does not start OCR");
        folder=Directory.CreateDirectory(Path.Combine(folder,"held-mask")).FullName;
        Shots.Folder=folder;
        SaveFileDialog.Target=Path.Combine(folder,"held.png");
        SaveFileDialog.Opens=0;
        Clipboard.Image=null;
        int copies=Clipboard.Copies;
        var original=Current(editor);
        var failure=new Shots.Failure{Shot=shot,Clipboard=true};
        shot.Recovery=failure;
        Stroke(editor,new Point(6,8),delegate{return true;});
        Call(editor,"ExtendStroke",new Point(47,49));
        var shown=Preview(editor);
        Check(shown!=null && shot.Preparing && Editor.Frame.IsCover(shown),"recovery blocked while the cover is visible");
        Check((bool)Call(editor,"HandleKey",Key.C,ModifierKeys.Control,false),"Ctrl+C handled while held");
        Check((bool)Call(editor,"HandleKey",Key.S,ModifierKeys.Control|ModifierKeys.Shift,false),"Save As handled while held");
        Call(editor,"Copy");
        Call(editor,"Save",false,false);
        Call(editor,"Save",true,false);
        Call(editor,"Save",false,true);
        Call(editor,"History",false);
        Call(editor,"History",true);
        Call(editor,"DetectText");
        Check(Current(editor)==original && Preview(editor)==shown && !EditingBusy(editor) &&
            Field<Button[]>(editor,"modes")[3].IsEnabled &&
            !Field<Button[]>(editor,"exportButtons").Any(b=>b.IsEnabled) &&
            SaveFileDialog.Opens==0 && Clipboard.Copies==copies && !Directory.EnumerateFileSystemEntries(folder).Any(),
            "held gesture blocks every export, history and Auto without clearing the preview");
        Call(editor,"FinishStroke",new Point(47,49));
        Check(!shot.Preparing && Current(editor).Marks.Count==1 && AutomationProperties.GetItemStatus(firstTab)=="Есть правки" &&
            Pixel((BitmapSource)thumbnail.Source,8,8).SequenceEqual(new byte[]{0,0,0,255}),
            "committed mask covers thumbnail and enables recovery");
        Call(editor,"HandleKey",Key.C,ModifierKeys.Control,true);
        Call(editor,"HandleKey",Key.S,ModifierKeys.Control,true);
        Call(editor,"HandleKey",Key.Z,ModifierKeys.Control,true);
        Check(Clipboard.Copies==copies && Current(editor).Marks.Count==1 && !EditingBusy(editor),"held shortcuts do not fire after release");
        Call(editor,"HandleKey",Key.C,ModifierKeys.Control,false);
        Until(()=>!EditingBusy(editor));
        Check(Pixel(Clipboard.Image,12,12).SequenceEqual(new byte[]{0,0,0,255}),"explicit copy after release is opaque");
        Call(editor,"History",false);
        Check(Current(editor)==original && AutomationProperties.GetItemStatus(firstTab)=="" &&
            Pixel((BitmapSource)thumbnail.Source,8,8).All(p=>p==255),"undo updates thumbnail and saved state");
        Call(editor,"History",true);
        var covered=Current(editor);
        Stroke(editor,new Point(20,20),delegate{return true;});
        Call(editor,"ExtendStroke",new Point(30,30));
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
        Check(Current(editor)==covered && Preview(editor)==null && !shot.Preparing,"Escape drops only the active gesture");
        Stroke(editor,new Point(26,28),delegate{return true;});
        Call(editor,"FinishStroke",new Point(64,62));
        var overlapping=Current(editor);
        var overlap=new Point(33,33);
        Stroke(editor,overlap,delegate{return true;});
        Call(editor,"FinishStroke",overlap);
        Check(Current(editor)==overlapping,"one click never reveals an area");
        Stroke(editor,overlap,delegate{return true;},true);
        Call(editor,"FinishStroke",overlap);
        var after=Current(editor).Flatten(image);
        Check(Current(editor).Marks.Count==1 && Pixel(after,33,33)[0]==0 && Pixel(after,58,56)[0]==255,
            "double click removes only the top overlapping area");
        Stroke(editor,overlap,delegate{return true;});
        Call(editor,"FinishStroke",overlap+new Vector(1,1));
        Check(Pixel(Current(editor).Flatten(image),33,33)[0]==0,"a short drag never removes an area");
        Call(editor,"Save",false,false);
        Until(()=>!EditingBusy(editor));
        Check(shot.File!=null && Pixel(Read(shot.File.FullName),12,12)[0]==0 && AutomationProperties.GetItemStatus(firstTab)=="",
            "saving writes the opaque crop and clears the dirty marker");
        SaveFileDialog.Target=shot.File.FullName;
        Call(editor,"Save",true,false);
        Check(Field<TextBlock>(editor,"tip").Text.Contains("Ctrl+Shift+S"),"Save As error preserves its intent");
        Shots.Folder=shot.File.FullName;
        Call(editor,"Save",false,true);
        Until(()=>!EditingBusy(editor));
        Check(Field<TextBlock>(editor,"tip").Text.Contains("звезду"),"Favorite error preserves its intent");
        Shots.Folder=folder;
        Console.WriteLine("PASS held export, recovery gating, cover pixels, double click, gallery and save intent");
    }
    static void ZoomAndText(BitmapSource image){
        var strip=BitmapSource.Create(1,1000,96,96,PixelFormats.Bgr32,null,new byte[4000],4);
        strip.Freeze();
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(strip),new Shots.Shot(image)});
        Layout(editor,680,420);
        var window=Field<Window>(editor,"window");
        var tabs=((StackPanel)window.FindName("gallery")).Children.OfType<Button>().ToArray();
        var viewport=Field<Canvas>(editor,"viewport");
        var anchor=new Point(viewport.ActualWidth*.5+15,viewport.ActualHeight*.5+12);
        var before=(Point)Call(editor,"ImagePoint",anchor);
        Call(editor,"ZoomAt",anchor,2.5);
        var fit=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        Check((before-(Point)Call(editor,"ImagePoint",anchor)).Length<.001 && Field<TextBlock>(editor,"zoomLevel").Text=="×2,5",
            "wheel anchors image coordinates under the pointer");
        tabs[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<TextBlock>(editor,"zoomLevel").Text=="×1","new tab starts fitted even for a very thin capture");
        tabs[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<MatrixTransform>(editor,"viewTransform").Matrix==fit,"tab keeps its own pan and zoom");
        Call(editor,"Mode",4);
        var transform=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        var left=(Point)Call(editor,"ImagePoint",transform.Transform(new Point(9.3,11.2)));
        var right=(Point)Call(editor,"ImagePoint",transform.Transform(new Point(109.1,96.2)));
        Stroke(editor,right,delegate{return true;});
        Call(editor,"FinishStroke",left);
        Check(Current(editor).Bounds==new Rect(9,11,101,86) && Field<TextBlock>(editor,"zoomLevel").Text=="×1",
            "reverse zoomed crop keeps source pixels and refits");
        var exported=Current(editor).Flatten(image);
        Check(exported.PixelWidth==101 && exported.PixelHeight==86,"zoomed export keeps native crop resolution");
        Call(editor,"Mode",2);
        Call(editor,"TextAt",new Point(15,95));
        var input=Field<TextBox>(editor,"entry");
        double firstTop=Canvas.GetTop(input);
        input.Text="Первая\nSecond";
        Check(Canvas.GetTop(input)<firstTop && !(bool)Call(editor,"HandleKey",Key.C,ModifierKeys.Control,false) &&
            !(bool)Call(editor,"HandleKey",Key.Enter,ModifierKeys.Shift,false),"multiline input moves up and retains TextBox shortcuts");
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false);
        var mark=Current(editor).Marks.Single();
        Check(mark.Bounds.Bottom<=Current(editor).Bounds.Bottom && Field<TextBox>(editor,"entry")==null,"both caption lines fit the exported image");
        var caption=Current(editor).Flatten(image);
        int w=caption.PixelWidth,h=caption.PixelHeight;
        var lastRows=new byte[w*9*4];
        new FormatConvertedBitmap(caption,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(0,h-9,w,9),lastRows,w*4,0);
        Check(lastRows.Any(p=>p<200),"second caption line reaches the end of the saved raster");
        Call(editor,"TextAt",new Point(15,95));
        input=Field<TextBox>(editor,"entry");
        input.Text=string.Join("\n",Enumerable.Repeat("Не помещается",40));
        Check(!(bool)Call(editor,"CommitText") && Current(editor).Marks.Single()==mark &&
            Field<TextBlock>(editor,"tip").Text.Contains("не помещается"),"oversized text is preserved for editing");
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
        Check(Field<TextBox>(editor,"entry")==null && Current(editor).Marks.Single()==mark,"Escape leaves the previous caption");
        Console.WriteLine("PASS zoom anchor, individual views, native crop, two-line text and oversized label");
    }
    static BitmapSource ObjectPreview(Editor editor,BitmapSource source){
        var frame=Current(editor);
        var drawing=new DrawingVisual();
        using(var dc=drawing.RenderOpen())frame.Paint(dc,source,
            replaced:PictureDrawing(editor,"Replaced"),replacement:PictureDrawing(editor,"Replacement"));
        var raster=new RenderTargetBitmap((int)frame.Bounds.Width,(int)frame.Bounds.Height,96,96,PixelFormats.Pbgra32);
        raster.Render(drawing);
        return raster;
    }
    static void EditArrows(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image)});
        Layout(editor,680,420);
        var crop=new Rect(8,6,105,88);
        Call(editor,"Apply",new Editor.Frame(crop));
        Call(editor,"Mode",1);
        Stroke(editor,new Point(20,25),delegate{return true;});
        Call(editor,"FinishStroke",new Point(90,25));
        var arrow=Current(editor).Marks.Single();
        var cover=Editor.Frame.Cover(new Rect(44,39,22,22));
        Call(editor,"Add",cover);
        var original=Current(editor);
        Stroke(editor,new Point(55,25),delegate{return true;});
        Call(editor,"ExtendStroke",new Point(37,31));
        var moving=PictureDrawing(editor,"Replacement");
        Call(editor,"ExtendStroke",new Point(55,49));
        Check(moving==PictureDrawing(editor,"Replacement") && MarkField<Point>(moving,"End")==new Point(90,49) &&
            MarkField<Point>(arrow,"End")==new Point(90,25),"drag reuses the original geometry without shifting the source");
        var preview=ObjectPreview(editor,image);
        Check(Current(editor)==original && PictureDrawing(editor,"Replaced")==arrow &&
            Pixel(preview,26,19).All(p=>p==255) && Pixel(preview,26,43)[1]<160 && Pixel(preview,47,43)[0]==0,
            "drag preview replaces old ink and keeps opaque cover over the moved arrow");
        int copies=Clipboard.Copies;
        Call(editor,"Copy");
        Call(editor,"Save",true,false);
        Check(!EditingBusy(editor) && Clipboard.Copies==copies,"live object preview cannot export");
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
        Check(Current(editor)==original && PictureDrawing(editor,"Replaced")==null,"Escape restores the original arrow");
        Stroke(editor,new Point(55,25),delegate{return true;});
        Call(editor,"ExtendStroke",new Point(60,30));
        Call(editor,"ExtendStroke",new Point(55,25));
        Call(editor,"FinishStroke",new Point(55,25));
        Check(Current(editor)==original,"return to origin does not create history");
        Stroke(editor,new Point(55,25),delegate{return true;});
        Call(editor,"ExtendStroke",new Point(41,35));
        Call(editor,"FinishStroke",new Point(55,49));
        var moved=Current(editor);
        Check(moved.Marks.Count==2 && moved.Marks[1]==cover && MarkField<Point>(moved.Marks[0],"End")==new Point(90,49),
            "one frame moves the arrow without changing z-order");
        Call(editor,"History",false);
        Check(Current(editor)==original,"undo restores the entire drag in one step");
        Call(editor,"History",true);
        Check(Current(editor)==moved && PictureDrawing(editor,"Selection")==moved.Marks[0],"redo restores arrow selection");
        Drag(editor,new Point(55,49),new Point(55,49));
        Check(PictureDrawing(editor,"Selection")==cover,"cover blocks hit-testing on the arrow underneath");
        Check(Current(editor)==moved,"a click cannot uncover the arrow");
        Stroke(editor,new Point(35,49),delegate{return true;});
        Call(editor,"FinishStroke",new Point(35,49));
        var viewport=Field<Canvas>(editor,"viewport");
        Call(editor,"ZoomAt",new Point(viewport.ActualWidth*.5,viewport.ActualHeight*.5),2d);
        var tabs=((StackPanel)Field<Window>(editor,"window").FindName("gallery")).Children.OfType<Button>().ToArray();
        tabs[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(PictureDrawing(editor,"Selection")==null,"selection is local to the snapshot");
        tabs[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(PictureDrawing(editor,"Selection")==moved.Marks[0],"returning restores the handles of the selected object");
        var matrix=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        var handle=matrix.Transform(new Point(90-crop.X,49-crop.Y))+new Vector(3,2);
        var start=(Point)Call(editor,"ImagePoint",handle);
        Stroke(editor,start,delegate{return true;});
        Call(editor,"FinishStroke",start);
        Check(Current(editor)==moved,"clicking a handle off center does not jump");
        Stroke(editor,start,delegate{return true;});
        Call(editor,"FinishStroke",start+new Vector(-7,13));
        var resized=Current(editor).Marks[0];
        Check((MarkField<Point>(resized,"End")-new Point(83,62)).Length<.001 && MarkField<Point>(resized,"Start")==new Point(20,49),
            "DIP handle tolerance works after zoom, crop and returning to a tab");
        Call(editor,"SetVariant",10);
        Check(MarkField<int>(Current(editor).Marks[0],"Kind")==1,"selected arrow can become double-headed");
        Call(editor,"SetVariant",11);
        var thick=MarkField<double>(Current(editor).Marks[0],"Size");
        Call(editor,"Tint",2);
        Call(editor,"AdjustSelectionSize",1);
        var styled=Current(editor).Marks[0];
        Check(MarkField<int>(styled,"Kind")==2 && MarkField<double>(styled,"Size")==thick+1 &&
            MarkField<Brush>(styled,"Ink")==Field<SolidColorBrush[]>(editor,"colors")[2],"line subtype stays editable");
        Call(editor,"HandleKey",Key.C,ModifierKeys.Control,false);
        Until(()=>!EditingBusy(editor));
        Check(Pixel(Clipboard.Image,47,43).SequenceEqual(new byte[]{0,0,0,255}) &&
            Pixel(Clipboard.Image,75,56).SequenceEqual(Pixel(Current(editor).Flatten(image),75,56)),"export preserves cover without drawing handles");
        Call(editor,"HandleKey",Key.Delete,ModifierKeys.None,false);
        Check(Current(editor).Marks.Single()==cover,"Delete removes only the selected object");
        Call(editor,"History",false);
        Check(Current(editor).Marks[0]==styled,"undo restores subtype, color and width");
        Console.WriteLine("PASS arrow body, protected hit, replacement preview, zoom handle, subtype and undo");
    }
    static void ToolChoices(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image)});
        Layout(editor,680,420);
        Call(editor,"Mode",1);
        Stroke(editor,new Point(10,40),delegate{return true;});
        Call(editor,"FinishStroke",new Point(100,40));
        var original=Current(editor);
        Call(editor,"PickVariant",11);
        Check(Current(editor)==original && MarkField<int>(original.Marks[0],"Kind")==0,"sidebar sets next stroke only");
        Stroke(editor,new Point(10,63),delegate{return true;});
        Call(editor,"FinishStroke",new Point(100,63));
        Check(MarkField<int>(Current(editor).Marks[1],"Kind")==2,"line choice affects the next stroke");
        Call(editor,"Add",Editor.Arrow(new Point(10,42),new Point(100,42),1,Brushes.Red));
        Call(editor,"Mode",0);
        var point=new Point(45,40);
        Stroke(editor,point,delegate{return true;});
        Call(editor,"FinishStroke",point);
        Check(PictureDrawing(editor,"Selection")==original.Marks[0],"direct hit beats nearby line");
        var small=Current(editor).Blur(image,4).ImageSource as BitmapSource;
        Check(Pixel(small,12,10)[1]==255,"blur does not bake a movable arrow into the texture");
        var line=Current(editor).Marks[1];
        Call(editor,"HandleKey",Key.Down,ModifierKeys.None,false);
        Call(editor,"HandleKey",Key.Right,ModifierKeys.Shift,false);
        Check(MarkField<Point>(Current(editor).Marks[0],"Start")==new Point(20,41) &&
            Current(editor).Marks[1]==line,
            "arrow keys move only the selected object by one or ten source pixels");
        Call(editor,"PickVariant",12);
        Stroke(editor,new Point(9,80),delegate{return true;});
        Call(editor,"FinishStroke",new Point(98,80));
        var highlighter=(GeometryDrawing)Current(editor).Marks.Last();
        Check(highlighter.Pen.Brush.Opacity>0 && highlighter.Pen.Brush.Opacity<1,"marker keeps the underlying image visible");
        Call(editor,"PickVariant",7);
        Call(editor,"Mode",0);
        var privacy=Field<Button[]>(editor,"modes")[3];
        privacy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<int>(editor,"tool")==3,"blur is the default after leaving solid fill");
        Layout(editor,680,420);
        var overlap=new Point(53,80);
        Drag(editor,new Point(53,56),new Point(53,90));
        var frame=Current(editor);
        foreach(var target in new[]{frame.Marks.Last(),(Drawing)highlighter,frame.Marks.Last()}){
            Call(editor,"BeginObject",overlap,(Func<bool>)(()=>true),false,true);
            Call(editor,"FinishStroke",overlap);
            Check(Current(editor)==frame && PictureDrawing(editor,"Selection")==target,
                "Ctrl+click cycles overlapping strokes without adding history");
        }
        Console.WriteLine("PASS tool variants, exact hit, blur texture, nudge, marker, Ctrl+click and compact layout");
    }
    static void Drag(Editor editor,Point start,Point end){
        Stroke(editor,start,delegate{return true;});
        Call(editor,"FinishStroke",end);
    }
    static void EditMarks(BitmapSource image){
        var shot=new Shots.Shot(image);
        var editor=new Editor(new[]{shot,new Shots.Shot(image)});
        Layout(editor,1060,740);
        Call(editor,"Mode",5);
        Drag(editor,new Point(80,65),new Point(15,15));
        Call(editor,"PickVariant",12);
        Drag(editor,new Point(20,82),new Point(83,82));
        var start=Current(editor);
        var marker=start.Marks[1];
        var edge=new Point(30,15);
        Drag(editor,edge,edge);
        Check(Current(editor)==start && PictureDrawing(editor,"Selection")==start.Marks[0],"click with marker selects instead of painting a dot");
        Drag(editor,edge,edge+new Vector(7,4));
        var moved=Current(editor);
        Check(moved.Marks[1]==marker && MarkField<Point>(moved.Marks[0],"Start")==new Point(22,19),"move reverse rectangle below a later stroke");
        Drag(editor,new Point(87,19),new Point(99,10));
        Check(MarkField<Point>(Current(editor).Marks[0],"Start")==new Point(22,10) &&
            MarkField<Point>(Current(editor).Marks[0],"End")==new Point(99,69),"opposite corner stays fixed");
        Call(editor,"History",false);
        Check(Current(editor)==moved,"undo rectangle resize");
        Call(editor,"SetVariant",6);Call(editor,"Tint",2);Call(editor,"AdjustSize",1);
        var ellipse=(GeometryDrawing)Current(editor).Marks[0];
        Check(ellipse.Geometry is EllipseGeometry && ellipse.Pen.Brush==Field<SolidColorBrush[]>(editor,"colors")[2] &&
            ellipse.Pen.Thickness==((GeometryDrawing)moved.Marks[0]).Pen.Thickness+1,"change shape, color and thickness");
        Drag(editor,new Point(22,44),new Point(25,44));
        Check(MarkField<Point>(Current(editor).Marks[0],"Start")==new Point(25,19),"ellipse edge");
        var frame=Current(editor);
        var fold=Field<Button>(editor,"fold");
        Check(Field<bool>(editor,"compact"),"tools start collapsed");
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(editor,1060,740);
        var width=Field<Canvas>(editor,"viewport").ActualWidth;
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(editor,1060,740);
        Check(AutomationProperties.GetName(fold).Contains("названия") && Current(editor)==frame &&
            PictureDrawing(editor,"Selection")==frame.Marks[0] && Field<Canvas>(editor,"viewport").ActualWidth==width+92,
            "compact rail gives space without editing or losing selection");
        Layout(editor,680,420);
        Drag(editor,new Point(48,82),new Point(48,82));
        Drag(editor,new Point(48,82),new Point(54,78));
        var highlighter=(GeometryDrawing)Current(editor).Marks[1];
        Check(highlighter.Pen.Brush.Opacity==.42 && highlighter.Bounds.Left==marker.Bounds.Left+6 &&
            ((PathGeometry)highlighter.Geometry).Figures==((PathGeometry)((GeometryDrawing)marker).Geometry).Figures,
            "marker reuses path and opacity");
        Call(editor,"Tint",1);Call(editor,"AdjustSize",1);
        Check(((GeometryDrawing)Current(editor).Marks[1]).Pen.Brush.Opacity==.42,"changing marker color preserves opacity");
        Call(editor,"SetVariant",0);
        Check(((GeometryDrawing)Current(editor).Marks[1]).Pen.Brush.Opacity==1,"convert marker to pen");
        var brush=Current(editor).Marks[1];
        Drag(editor,brush.Bounds.TopRight,brush.Bounds.TopRight+new Vector(10,0));
        Check(Math.Abs(Current(editor).Marks[1].Bounds.Width-brush.Bounds.Width-10)<.01,"resize a horizontal brush path");
        Call(editor,"History",false);
        Call(editor,"RemoveSelection");
        Check(Current(editor).Marks.Single()==frame.Marks[0],"remove just the stroke");
        Call(editor,"Mode",0);
        var dot=new Point(38,84);
        Drag(editor,dot,dot);Drag(editor,dot,dot);
        Drag(editor,dot,new Point(44,84));Call(editor,"AdjustSize",1);
        Check(((EllipseGeometry)((GeometryDrawing)Current(editor).Marks.Last()).Geometry).Center==new Point(44,84),"editable brush dot");
        var dotFrame=Current(editor);
        width=Field<Canvas>(editor,"viewport").ActualWidth;
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(editor,680,420);
        Check(AutomationProperties.GetName(fold).Contains("значков") && Current(editor)==dotFrame &&
            PictureDrawing(editor,"Selection")==dotFrame.Marks.Last() && Field<Canvas>(editor,"viewport").ActualWidth==width-92,
            "expanded rail restores its width without editing or losing selection at the minimum size");
        Console.WriteLine("PASS shape corners, marker, brush path, dot, style, compact rail and undo");
    }
    static void EditBlur(){
        var pixels=new byte[160*100*4];
        for(int i=0;i<160*100;i++)pixels[i*4+(i%160<80?0:2)]=255;
        var image=BitmapSource.Create(160,100,96,96,PixelFormats.Bgr32,null,pixels,640);
        image.Freeze();
        var editor=new Editor(new[]{new Shots.Shot(image)});
        Layout(editor,680,420);
        Call(editor,"Mode",3);
        Drag(editor,new Point(20,25),new Point(49,25));
        Call(editor,"Mode",5);Drag(editor,new Point(10,56),new Point(135,87));
        var before=Current(editor);
        Drag(editor,new Point(32,25),new Point(32,25));
        Drag(editor,new Point(32,25),new Point(77,25));
        var after=Current(editor);
        var stroke=(GeometryDrawing)after.Marks[0];
        var mixed=Pixel(after.Flatten(image),80,25);
        Check(mixed[0]>50 && mixed[2]>50 && after.Marks[1]==before.Marks[1] &&
            stroke.Pen.Brush==((GeometryDrawing)before.Marks[0]).Pen.Brush,"moved blur samples new location, retaining texture and order");
        Check(Pixel(after.Flatten(image),90,25)[2]>mixed[2],"blur not pasted from original blue region");
        var strengths=Field<Button[]>(editor,"strengths");
        strengths[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var changed=Current(editor);
        Check(Field<int>(editor,"tool")==5 && MarkField<int>(changed.Marks[0],"Kind")==2 &&
            MarkField<int>(before.Marks[0],"Kind")==1 && ((GeometryDrawing)changed.Marks[0]).Pen.Brush!=stroke.Pen.Brush,
            "blur strength per object, not a tool switch");
        Layout(editor,680,420);
        Call(editor,"AdjustSize",1);
        var wide=(GeometryDrawing)Current(editor).Marks[0];
        Check(wide.Pen.Thickness>stroke.Pen.Thickness,"blur diameter");
        Drag(editor,wide.Bounds.BottomRight,wide.Bounds.BottomRight+new Vector(20,4));
        Check(Current(editor).Marks[0].Bounds.Width>wide.Bounds.Width+19,"resize blur");
        Call(editor,"History",false);Call(editor,"History",false);Call(editor,"History",false);
        Check(Current(editor)==after,"each blur operation has its own history step");
        Call(editor,"History",false);
        Check(Current(editor)==before && Pixel(before.Flatten(image),80,25)[0]==0,"undo movement leaves no ghost");
        Call(editor,"Mode",3);
        var p=new Point(45,47);
        Drag(editor,p,p);Drag(editor,p,p);Drag(editor,p,new Point(80,47));
        Check(Pixel(Current(editor).Flatten(image),80,47)[0]>50,"moved blur dot");
        Call(editor,"Mode",7);
        Drag(editor,new Point(19,61),new Point(60,93));
        Call(editor,"Mode",3);Drag(editor,new Point(20,77),new Point(55,77));
        Drag(editor,new Point(40,77),new Point(40,77));Drag(editor,new Point(40,77),new Point(112,77));
        var reveal=Current(editor).Flatten(image);
        Check(Pixel(reveal,40,77)[0]>240 && Pixel(reveal,112,77)[2]==0,"moving a cover cannot leave its black silhouette in an overlapping blur");
        Console.WriteLine("PASS blur at destination, strength, size, movement, dot and history");
    }
    static void EditCovers(BitmapSource image){
        var shot=new Shots.Shot(image);
        var editor=new Editor(new[]{shot});
        Layout(editor,680,420);
        var failure=new Shots.Failure{Shot=shot,Clipboard=true};
        shot.Recovery=failure;
        Call(editor,"Mode",7);
        Drag(editor,new Point(10,10),new Point(40,44));
        var first=Current(editor);
        var p=new Point(20,25);
        Drag(editor,p,p);
        Drag(editor,p,p+new Vector(.3,.3));
        Check(Current(editor)==first,"short click does not uncover pixels");
        Stroke(editor,p,delegate{return true;});
        Call(editor,"ExtendStroke",new Point(73,25));
        var during=ObjectPreview(editor,image);
        Check(shot.Preparing && Pixel(during,20,25)[0]==0 && Pixel(during,73,25)[0]==0,"both cover locations protected during drag");
        Call(editor,"Cancel");
        Check(!shot.Preparing && Current(editor)==first,"cancel cover edit");
        Drag(editor,p,new Point(73.3,25.2));
        var last=Current(editor);
        var moved=last.Flatten(image);
        Check(Pixel(moved,20,25)[0]==255 && Pixel(moved,73,25)[0]==0 &&
            last.Marks[0].Bounds==new Rect(63,10,30,34),"cover moves by whole pixels");
        var retry=failure.Edited();
        Check(Pixel(retry,20,25)[0]==0 && Pixel(retry,73,25)[0]==0,"recovery retains both protected regions");
        Drag(editor,new Point(63,44),new Point(60,51));
        Check(Current(editor).Marks.Single().Bounds==new Rect(60,10,33,41),"resize filled rectangle from bottom left");
        Call(editor,"History",false);
        Check(Current(editor)==last,"undo resize");
        Call(editor,"RemoveSelection");
        Check(Current(editor).Marks.Count==0,"explicitly delete selected cover");
        Call(editor,"History",false);
        Check(Current(editor)==last && Pixel(last.Flatten(image),73,25)[0]==0,"undo cover deletion restores opacity");
        Console.WriteLine("PASS opaque cover selection, drag cancellation, retry, resize, delete and undo");
    }
    static void EditCaptions(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image)});
        Layout(editor,680,420);
        Call(editor,"Mode",2);
        Call(editor,"TextAt",new Point(18,29));
        Field<TextBox>(editor,"entry").Text="Первая\nLine";
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false);
        var original=Current(editor).Marks.Single();
        var caption=(DrawingGroup)original;
        var backdrop=Field<Button>(editor,"backdrop");
        Check(MarkField<bool>(original,"Backdrop") && caption.Children.Count==2 &&
            ((GeometryDrawing)caption.Children[0]).Geometry is RectangleGeometry &&
            ((GeometryDrawing)caption.Children[1]).Brush==Brushes.White,"legible foreground on the default caption background");
        Call(editor,"Tint",3);
        caption=(DrawingGroup)Current(editor).Marks.Single();
        Check(((GeometryDrawing)caption.Children[1]).Brush==Brushes.Black,"light caption backgrounds use dark lettering");
        Call(editor,"History",false);
        Check((bool)Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false) &&
            Field<TextBox>(editor,"entry").Text=="Первая\nLine","Enter opens original multiline text");
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,true);
        Check(Field<TextBox>(editor,"entry")!=null && PictureDrawing(editor,"Replaced")==original &&
            PictureDrawing(editor,"Replacement")==null,"held Enter leaves one live text entry");
        Field<TextBox>(editor,"entry").Text="Первая\nEdited";
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
        Check(Current(editor).Marks.Single()==original && PictureDrawing(editor,"Replaced")==null,"Escape restores original caption");
        Call(editor,"Mode",2);
        var box=original.Bounds;
        var point=new Point((box.Left+box.Right)*.5,(box.Top+box.Bottom)*.5);
        Stroke(editor,point,delegate{return true;});
        Call(editor,"FinishStroke",point+new Vector(10,12));
        var moved=Current(editor).Marks.Single();
        Check(MarkField<Point>(moved,"Start")==MarkField<Point>(original,"Start")+new Vector(10,12),"the text tool moves an existing caption");
        var cover=Editor.Frame.Cover(new Rect(moved.Bounds.Left,moved.Bounds.Top,5,moved.Bounds.Height));
        Call(editor,"Add",cover);
        Call(editor,"EditSelectedText");
        Check(Field<TextBox>(editor,"entry")==null && Field<TextBlock>(editor,"tip").Text.Contains("перекрыта"),"covered caption cannot reveal its text in an entry");
        box=moved.Bounds;
        point=new Point(box.Right-1,box.Top+box.Height*.5);
        Stroke(editor,point,delegate{return true;});
        Call(editor,"FinishStroke",point+new Vector(11,0));
        var visible=Current(editor).Marks[0];
        box=visible.Bounds;
        point=new Point(box.Right-1,box.Top+box.Height*.5);
        Stroke(editor,point,delegate{return true;},true);
        var input=Field<TextBox>(editor,"entry");
        var stage=Field<Canvas>(editor,"stage");
        var overlay=Field<FrameworkElement>(editor,"entryCovers");
        Check(input!=null && input.Text=="Первая\nLine" && overlay!=null && !overlay.IsHitTestVisible &&
            stage.Children.IndexOf(overlay)>stage.Children.IndexOf(input),"double click reopens caption with black areas above the editable text");
        input.Text="Новый\nText";
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false);
        var edited=Current(editor).Marks[0];
        Check(MarkField<string>(edited,"Text")=="Новый\nText" && Current(editor).Marks[1]==cover &&
            Field<FrameworkElement>(editor,"entryCovers")==null,"committing text preserves order and removes the UI-only overlay");
        backdrop.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var plain=(DrawingGroup)Current(editor).Marks[0];
        Check(!MarkField<bool>(plain,"Backdrop") && plain.Children.Count==1 &&
            MarkField<string>(plain,"Text")==MarkField<string>(edited,"Text") &&
            Current(editor).Marks[1]==cover && Current(editor).Bounds.Contains(plain.Bounds),
            "remove caption background without touching other annotations");
        Call(editor,"History",false);
        Check(Current(editor).Marks[0]==edited && Equals(backdrop.Tag,"selected"),"undo restores background and button state");
        Call(editor,"History",true);
        Check(Current(editor).Marks[0]==plain && backdrop.Tag==null,"redo restores plain text");
        Call(editor,"History",false);
        Call(editor,"AdjustSelectionSize",1);
        Check(MarkField<double>(Current(editor).Marks[0],"Size")==MarkField<double>(edited,"Size")+2,"caption size is editable");
        Call(editor,"HandleKey",Key.Delete,ModifierKeys.None,false);
        Check(Current(editor).Marks.Single()==cover,"caption Delete does not remove the cover");
        Console.WriteLine("PASS caption drag, Enter, double click, original text, safe overlay and Delete");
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
        var portrait=Shots.ThumbSize(2560,1392,2160,3840);
        Check(laptop.Height==Math.Round((laptop.Width-6)*9/16)+6 &&
            portrait.Width==Math.Round((portrait.Height-6)*9/16)+6,"thumbnail keeps the same 3 DIP inset on every side");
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
    const double LayoutTolerance=.5;
    static Rect LayoutBounds(FrameworkElement item,FrameworkElement relativeTo){
        return new Rect(item.TranslatePoint(new Point(),relativeTo),
            item.TranslatePoint(new Point(item.ActualWidth,item.ActualHeight),relativeTo));
    }
    static Rect Fits(FrameworkElement item,FrameworkElement parent,Rect area,string label){
        var bounds=LayoutBounds(item,parent);
        area.Inflate(LayoutTolerance,LayoutTolerance);
        var clip=LayoutInformation.GetLayoutClip(item);
        var interior=new Rect(LayoutTolerance,LayoutTolerance,Math.Max(0,item.ActualWidth-2*LayoutTolerance),
            Math.Max(0,item.ActualHeight-2*LayoutTolerance));
        Check(item.Visibility==Visibility.Visible && bounds.Width>0 && bounds.Height>0 && area.Contains(bounds) &&
            (clip==null || clip.Bounds.Contains(interior)),label+" fits "+area+" actual="+bounds+
            (clip==null?"":" layout clip="+clip.Bounds));
        var text=item as TextBlock;
        if(text!=null && !string.IsNullOrEmpty(text.Text)){
            var measured=new FormattedText(text.Text,text.Language.GetSpecificCulture(),text.FlowDirection,
                new Typeface(text.FontFamily,text.FontStyle,text.FontWeight,text.FontStretch),text.FontSize,Brushes.Black,
                null,TextOptions.GetTextFormattingMode(text),VisualTreeHelper.GetDpi(text).PixelsPerDip);
            Check(measured.WidthIncludingTrailingWhitespace<=bounds.Width+LayoutTolerance &&
                measured.Height<=bounds.Height+LayoutTolerance,label+" displays the full text «"+text.Text+"»");
        }
        return bounds;
    }
    static void StackFits(StackPanel stack,string label){
        var area=new Rect(stack.RenderSize);
        bool horizontal=stack.Orientation==Orientation.Horizontal;
        double end=0;
        foreach(FrameworkElement item in stack.Children){
            if(item.Visibility!=Visibility.Visible)continue;
            string name=AutomationProperties.GetName(item);
            string childLabel=string.IsNullOrEmpty(name)?label:label+" · "+name;
            var bounds=Fits(item,stack,area,childLabel);
            Check((horizontal?bounds.Left:bounds.Top)+LayoutTolerance>=end,childLabel+" overlaps the previous control");
            end=horizontal?bounds.Right:bounds.Bottom;
            var button=item as Button;
            var border=item as Border;
            var child=button!=null?button.Content as FrameworkElement:border!=null?border.Child as FrameworkElement:null;
            if(child==null)continue;
            Fits(child,item,new Rect(item.RenderSize),childLabel+" content");
            var childStack=child as StackPanel;
            if(childStack!=null)StackFits(childStack,childLabel);
        }
    }
    static void Layout(Editor editor,int width,int height){
        var window=Field<Window>(editor,"window");
        var root=(FrameworkElement)window.Content;
        // Flush a pending tool change at the previous width before resizing the disconnected visual tree.
        root.UpdateLayout();
        root.Measure(new Size(width,height));
        root.Arrange(new Rect(0,0,width,height));
        root.UpdateLayout();
        string size=" at "+width+"x"+height;
        var area=new Rect(0,0,width,height);
        var workspace=(DockPanel)window.FindName("workspace");
        var workBounds=Fits(workspace,root,area,"workspace"+size);
        var rail=(Border)window.FindName("rail");
        var railBounds=Fits(rail,root,workBounds,"tool rail"+size);
        var bar=(StackPanel)window.FindName("tools");
        var fold=Field<Button>(editor,"fold");
        bool compact=Field<bool>(editor,"compact");
        var tools=Fits(bar,root,railBounds,"tools"+size);
        var foldBounds=Fits(fold,root,railBounds,"fold button"+size);
        var viewport=Fits(Field<Canvas>(editor,"viewport"),root,workBounds,"canvas"+size);
        Check(rail.ActualWidth==(compact?48:140) && bar.ActualWidth==(compact?38:130) &&
            bar.Children.Count==6 && tools.Bottom<=foldBounds.Top && railBounds.Right<=viewport.Left,
            "side tools inside the workspace"+size);
        StackFits(bar,"tools"+size);
        var firstTool=(Button)bar.Children[0];
        var firstBounds=Fits(firstTool,root,railBounds,"first tool"+size);
        var firstBox=(Border)firstTool.Template.FindName("box",firstTool);
        Check(Math.Abs(firstBounds.Left-railBounds.Left-5)<1e-6 && Math.Abs(firstBounds.Top-railBounds.Top-5)<1e-6 &&
            Math.Abs(railBounds.Right-firstBounds.Right-5)<1e-6 && Math.Abs(railBounds.Bottom-foldBounds.Bottom-5)<1e-6 &&
            rail.CornerRadius.TopLeft-firstBox.CornerRadius.TopLeft==5,"even tool rail inset"+size);
        StackFits((StackPanel)window.FindName("railFooter"),"rail footer"+size);
        var copy=Field<Button[]>(editor,"exportButtons")[1];
        var copyBox=(Border)copy.Template.FindName("box",copy);
        Check(copyBox.Background==window.Resources["WaveAction"] && copy.Foreground==window.Resources["WaveActionInk"],
            "copy uses the shared primary action"+size);
        foreach(Button button in bar.Children){
            var content=(Grid)button.Content;
            var row=(StackPanel)content.Children[0];
            var caption=(TextBlock)row.Children[1];
            var name=AutomationProperties.GetName(button);
            string label="tool «"+name+"»"+size;
            Check(button.ActualHeight>=32 && button.Focusable && button.IsTabStop && !string.IsNullOrWhiteSpace(name) &&
                caption.Visibility==(compact?Visibility.Collapsed:Visibility.Visible) && !string.IsNullOrWhiteSpace(caption.Text),label);
            var icon=(Border)row.Children[0];
            Fits((FrameworkElement)icon.Child,icon,new Rect(icon.RenderSize),label+" glyph");
            var rowBounds=Fits(row,content,new Rect(content.RenderSize),label+" caption and glyph");
            StackFits(row,label);
            if(content.Children.Count>1){
                var corner=(System.Windows.Shapes.Path)content.Children[1];
                var caret=Fits(corner,content,new Rect(content.RenderSize),label+" variant corner");
                Check(corner.Stroke==button.Foreground && caret.Width<=7 && caret.Top>content.ActualHeight/2 &&
                    content.ActualWidth-caret.Right<=7,label+" lower right corner");
                Check(rowBounds.Right<=caret.Left+LayoutTolerance || rowBounds.Bottom<=caret.Top+LayoutTolerance,
                    label+" caption or glyph overlaps its variant caret");
            }
        }
        var footer=new Rect(0,workBounds.Bottom,width,height-workBounds.Bottom);
        var settings=(StackPanel)window.FindName("settings");
        var zoom=(StackPanel)window.FindName("zoomTools");
        var properties=Fits((Border)settings.Parent,root,footer,"properties"+size);
        Fits(settings,root,properties,"properties controls"+size);
        var stepper=Field<Border>(editor,"sizeGroup");
        if(stepper.Visibility==Visibility.Visible){
            var box=Fits(stepper,root,properties,"stepper"+size);
            var visible=settings.Children.OfType<FrameworkElement>().Where(c=>c.Visibility==Visibility.Visible);
            Check(Math.Abs(box.Top-properties.Top-4)<1e-6 && Math.Abs(properties.Bottom-box.Bottom-4)<1e-6 &&
                (visible.First()!=stepper || Math.Abs(box.Left-properties.Left-4)<1e-6) &&
                (visible.Last()!=stepper || Math.Abs(properties.Right-box.Right-4)<1e-6) &&
                ((Border)settings.Parent).CornerRadius.TopLeft-stepper.CornerRadius.TopLeft==4,
                "equal nested insets with and without the tool label"+size);
        }
        var zoomBounds=Fits(zoom,root,footer,"zoom"+size);
        var imageSize=(TextBlock)window.FindName("size");
        Check(properties.Right<=zoomBounds.Left+LayoutTolerance && zoom.Children.Count==4,"properties or zoom overlap"+size);
        if(imageSize.Visibility==Visibility.Visible)
            Check(Fits(imageSize,root,footer,"image size"+size).Right<=properties.Left+LayoutTolerance,
                "image size overlaps properties"+size);
        StackFits(settings,"properties"+size);
        StackFits(zoom,"zoom"+size);

        var title=(DockPanel)window.FindName("title");
        var header=Fits(title,root,new Rect(0,0,width,workBounds.Top),"title"+size);
        Check(window.FindName("brand")==null && window.FindName("sky")==null,"unbranded editor header");
        var actions=(StackPanel)window.FindName("actions");
        var history=(StackPanel)window.FindName("history");
        var historyBounds=Fits(history,root,header,"history"+size);
        var actionsBounds=Fits(actions,root,header,"actions"+size);
        Check(historyBounds.Right<=actionsBounds.Left+LayoutTolerance &&
            history.Children.OfType<Button>().Count()==3 && actions.Children.OfType<Button>().Count()==7,
            "history and actions fit"+size);
        StackFits(history,"history"+size);
        StackFits(actions,"actions"+size);
        var gallery=(StackPanel)window.FindName("gallery");
        var tabs=gallery.Children.OfType<Button>().ToArray();
        if(tabs.Length>0){
            var galleryBounds=Fits(gallery,root,header,"gallery"+size);
            Check(historyBounds.Right<=galleryBounds.Left+LayoutTolerance && galleryBounds.Right<=actionsBounds.Left+LayoutTolerance,
                "gallery fits between history and actions"+size);
            StackFits(gallery,"gallery"+size);
            for(int i=0;i<tabs.Length;i++){
                var tab=tabs[i];
                string label="Снимок "+(i+1);
                Check(tab.Focusable && tab.IsTabStop && AutomationProperties.GetName(tab)==label,"keyboard tab "+label);
                var body=(Grid)tab.Content;
                var tabArea=new Rect(tab.RenderSize);
                var thumbnail=Fits(body.Children.OfType<Image>().Single(),tab,tabArea,label+" thumbnail"+size);
                var number=body.Children.OfType<TextBlock>().Single();
                if(number.Visibility==Visibility.Visible)
                    Check(Fits(number,tab,tabArea,label+" number"+size).Right<=thumbnail.Left+LayoutTolerance,
                        "snapshot number overlaps its thumbnail"+size);
                var dirty=body.Children.OfType<Border>().Single();
                if(dirty.Visibility==Visibility.Visible)Fits(dirty,tab,tabArea,label+" dirty indicator"+size);
            }
        }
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
    static byte[] ButtonPixels(Button button){
        var rendered=new RenderTargetBitmap((int)Math.Ceiling(button.ActualWidth),(int)Math.Ceiling(button.ActualHeight),
            96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen())context.DrawRectangle(new VisualBrush(button),null,new Rect(button.RenderSize));
        rendered.Render(visual);
        var pixels=new byte[rendered.PixelWidth*rendered.PixelHeight*4];
        rendered.CopyPixels(pixels,rendered.PixelWidth*4,0);
        return pixels;
    }
    static void EditorMotionStates(BitmapSource image){
        string previous=Shots.Theme;
        try{
            foreach(string theme in new[]{"light","dark"}){
                Shots.Theme=theme;
                var editor=new Editor(new[]{new Shots.Shot(image)});
                Layout(editor,1060,740);
                var copy=Field<Button[]>(editor,"exportButtons")[1];
                var box=(Border)copy.Template.FindName("box",copy);
                var undo=Field<Button>(editor,"undo");
                var undoBox=(Border)undo.Template.FindName("box",undo);
                var picture=Field<FrameworkElement>(editor,"picture");
                var stage=Field<Canvas>(editor,"stage");
                byte[] ready=ButtonPixels(copy);
                Check(ready.Any(value=>value!=0),"copy pixel test has visible content");
                int copies=Clipboard.Copies;
                bool captured=false;
                var edge=new Point(.25,.25);
                Check(picture.Clip==null && stage.ClipToBounds,"entire photo with stable stage bounds");
                for(int i=0;i<30;i++){
                    Call(editor,"BeginStroke",edge,new Func<bool>(()=>{captured=true;return true;}),false);
                    Check(captured && Field<bool>(editor,"drawing") && picture.Clip==null &&
                        !copy.IsEnabled && box.Opacity==1 && !undo.IsEnabled,"edge stroke and stable blocked commands");
                    Check(undoBox.Opacity==(i==0?.4:1),"unavailable history remains dim");
                    if(i==0 || i==29)Check(ButtonPixels(copy).SequenceEqual(ready),"entire copy button keeps its pixels");
                    Call(editor,"Copy");
                    Call(editor,"HandleKey",Key.C,ModifierKeys.Control,false);
                    if(i%2==0)Call(editor,"FinishStroke",new Point(8,6));
                    else Call(editor,"Cancel");
                    Check(copy.IsEnabled && box.Opacity==1 && copies==Clipboard.Copies,"no blocked export was delivered");
                }
                var before=Current(editor).Marks.Count;
                Call(editor,"BeginStroke",edge,new Func<bool>(()=>false),false);
                Check(!Field<bool>(editor,"drawing") && copy.IsEnabled && Current(editor).Marks.Count==before,
                    "failed mouse capture restores state and adds no mark");
                var viewport=Field<Canvas>(editor,"viewport");
                Call(editor,"ZoomAt",new Point(70,60),2d);
                for(int i=0;i<10;i++){
                    typeof(Editor).GetField("panning",Private).SetValue(editor,true);
                    Call(editor,"UpdateActions");
                    Check(!copy.IsEnabled && box.Opacity==1 && ButtonPixels(copy).SequenceEqual(ready),"pan has no dimming");
                    Call(editor,"EndPan",false);
                }
                var bar=(StackPanel)Field<Window>(editor,"window").FindName("tools");
                var root=(FrameworkElement)Field<Window>(editor,"window").Content;
                var icon=(FrameworkElement)((Border)((StackPanel)((Grid)((Button)bar.Children[0]).Content).Children[0]).Children[0]).Child;
                var x=icon.TranslatePoint(new Point(),root).X;
                Call(editor,"FoldRail");
                Layout(editor,1060,740);
                Check(Math.Abs(icon.TranslatePoint(new Point(),root).X-x)<.1 &&
                    Field<FrameworkElement>(editor,"picture").Clip==null && viewport.ActualWidth<1060,
                    "fold preserves the tool glyph anchor and full image");
            }
        }finally{Shots.Theme=previous;}
        Console.WriteLine("PASS first edge stroke, copy pixels in both themes, disabled command protection and anchored tools");
    }
    static void TabPanAcrossRail(){
        var image=BitmapSource.Create(1600,900,96,96,PixelFormats.Bgr32,null,new byte[1600*900*4],1600*4);
        image.Freeze();
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image)});
        var docs=Field<Array>(editor,"docs");
        var viewport=Field<Canvas>(editor,"viewport");
        var window=Field<Window>(editor,"window");
        Func<Point> center=()=>new Point(viewport.ActualWidth/2,viewport.ActualHeight/2);
        Func<Point> focus=()=>(Point)Call(editor,"ImagePoint",center());
        Layout(editor,960,740);
        var fold=Field<Button>(editor,"fold");
        var glyph=((Panel)fold.Content).Children[0];
        double x=glyph.TranslatePoint(new Point(),viewport.Parent as FrameworkElement).X;
        Call(editor,"ZoomAt",center()+new Vector(-200,0),2d);
        var first=focus();
        Call(editor,"Select",docs.GetValue(1));
        Check((focus()-new Point(800,450)).Length<.001,"first display of inactive tab starts centered");
        Call(editor,"ZoomAt",center()+new Vector(130,0),2d);
        var second=focus();
        Call(editor,"FoldRail");
        Layout(editor,960,740);
        Check((focus()-second).Length<.001 && fold.ActualWidth==((StackPanel)window.FindName("tools")).ActualWidth &&
            Math.Abs(glyph.TranslatePoint(new Point(),viewport.Parent as FrameworkElement).X-x)<.001,
            "expanded rail keeps the active tab’s center and the full-width fold button’s glyph anchor");
        Call(editor,"Select",docs.GetValue(0));
        Check((focus()-first).Length<.001,"hidden tab keeps the same image point after expanding the rail");
        Call(editor,"FoldRail");
        Layout(editor,960,740);
        Check((focus()-first).Length<.001,"visible tab keeps the same image point after collapsing the rail");
        Call(editor,"Select",docs.GetValue(1));
        Check((focus()-second).Length<.001,"hidden tab keeps the same image point after collapsing the rail");
        var doc=docs.GetValue(1);
        doc.GetType().GetField("Pan").SetValue(doc,new Vector(5000,-5000));
        Call(editor,"UpdateView");
        var matrix=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        Check(Math.Abs(matrix.OffsetX)<.001 &&
            Math.Abs(matrix.OffsetY-Math.Min(0,viewport.ActualHeight-900*matrix.M22))<.001,
            "manual pan still clamps at the visible edges");
        window.Close();
        Console.WriteLine("PASS per-tab pan, initial center, rail width and pan bounds");
    }
    static void EditorThemes(BitmapSource image){
        string prior=Shots.Theme;
        Shots.Theme="dark";
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image)});
        var window=Field<Window>(editor,"window");
        try{
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            Layout(editor,1060,740);
            var menu=(ContextMenu)Call(editor,"Choices",Field<Button[]>(editor,"modes")[1],
                System.Windows.Controls.Primitives.PlacementMode.Right);
            menu.ApplyTemplate();
            var menuBody=(Border)VisualTreeHelper.GetChild(menu,0);
            Call(editor,"Mode",1);
            Call(editor,"Tint",3);
            Drag(editor,new Point(12,12),new Point(95,52));
            Call(editor,"ZoomAt",new Point(180,170),2d);
            var matrix=Field<MatrixTransform>(editor,"viewTransform").Matrix;
            var frame=Current(editor);
            var swatch=(Border)Field<List<Button>>(editor,"swatches")[3].Content;
            var initial=window.Background;
            if(!SystemParameters.HighContrast){
                Shots.Theme="light";
                Layout(editor,1060,740);
                Check(((SolidColorBrush)initial).Color.R<64 && ((SolidColorBrush)window.Background).Color.R>200 &&
                    ((SolidColorBrush)window.Foreground).Color.R<64,"editor light theme");
                Check(menuBody.Background==window.FindResource("EditorBar") &&
                    ((SolidColorBrush)swatch.BorderBrush).Color.R<64,"open menu and white swatch on light background");
                Check(Current(editor)==frame && Field<MatrixTransform>(editor,"viewTransform").Matrix==matrix,
                    "theme preserves drawing and zoom");
            }
            Call(editor,"Mode",2);
            Call(editor,"TextAt",new Point(8,64));
            var input=Field<TextBox>(editor,"entry");
            input.Text="Черновик";
            Shots.Theme="dark";
            Check(Field<TextBox>(editor,"entry")==input && input.Text=="Черновик" && Current(editor)==frame,
                "theme preserves uncommitted text");
            Shots.Theme="system";
            Check(Field<bool>(editor,"lightTheme")==Shots.LightTheme,"editor follows Windows");
            Call(editor,"ApplyTheme",false,true);
            Check(window.Background==SystemColors.WindowBrush && window.Foreground==SystemColors.WindowTextBrush &&
                menuBody.Background==SystemColors.WindowBrush,"high contrast editor and menu");
            Call(editor,"ApplyTheme",true,false);
            Check(((SolidColorBrush)window.Background).Color.R>200,"return from high contrast");
        }finally{
            typeof(Editor).GetField("closing",Private).SetValue(editor,true);
            window.Close();
            Shots.Theme=prior;
        }
        Console.WriteLine("PASS editor theme switch, menu, swatch, high contrast, zoom and caption draft");
    }
    static void LayoutTransitions(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image),new Shots.Shot(image)});
        var window=Field<Window>(editor,"window");
        var tabs=((StackPanel)window.FindName("gallery")).Children.OfType<Button>().ToArray();
        Check(tabs.Length==3,"three snapshot tabs");
        Check(window.FindName("rail") is ScreenPick.SmoothBorder && Field<bool>(editor,"compact"),"compact rail on first open");
        var menu=(ContextMenu)Call(editor,"Choices",Field<Button[]>(editor,"modes")[3],System.Windows.Controls.Primitives.PlacementMode.Right);
        menu.ApplyTemplate();
        Check(VisualTreeHelper.GetChild(menu,0) is ScreenPick.SmoothBorder,"tool menu uses the same outer curve");
        Layout(editor,1060,740);
        var frames=new Editor.Frame[tabs.Length];
        for(int i=0;i<tabs.Length;i++){
            tabs[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(i==1){
                Call(editor,"Mode",2);
                Call(editor,"TextAt",new Point(12,24));
                Field<TextBox>(editor,"entry").Text="Подпись";
                Check(!(bool)Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control,false) &&
                    Field<TextBox>(editor,"entry").Text=="Подпись","tab shortcuts leave the text editor alone");
                Check((bool)Call(editor,"CommitText"),"commit caption fixture");
            }
            frames[i]=Current(editor);
        }
        Check((bool)Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control,false) && Current(editor)==frames[0],
            "Ctrl+Tab cycles back to the first image");
        Check((bool)Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control,true) && Current(editor)==frames[0],
            "held Ctrl+Tab does not skip shots");
        Check((bool)Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control|ModifierKeys.Shift,false) && Current(editor)==frames[2],
            "Ctrl+Shift+Tab goes back across the first image");
        int[] variants={10,2,3};
        foreach(int width in new[]{680,759,760,849,850,864,865,879,880,959,960,1060,1366,1920,680}){
            for(int i=0;i<tabs.Length;i++){
                tabs[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Call(editor,"PickVariant",variants[i]);
                Layout(editor,width,420);
                Check(Current(editor)==frames[i] && tabs.Single(tab=>Equals(tab.Tag,"current"))==tabs[i],
                    "tab selection survives resize to "+width);
                if(i==1){
                    Check(PictureDrawing(editor,"Selection")==frames[i].Marks.Single() &&
                        Field<List<Button>>(editor,"swatches").Count(b=>b.Visibility==Visibility.Visible)==6 &&
                        Field<Button>(editor,"backdrop").Visibility==Visibility.Visible &&
                        Field<Button>(editor,"editLabel").Visibility==Visibility.Visible &&
                        Field<Button>(editor,"remove").Visibility==Visibility.Visible,"selected caption properties fit at "+width);
                }
            }
        }
        foreach(int count in new[]{1,2}){
            var few=new Editor(Enumerable.Range(0,count).Select(i=>new Shots.Shot(image)).ToArray());
            int offset=count==1?150:46;
            foreach(int width in new[]{680,Math.Max(680,760-offset),865-offset,959,960,1440})Layout(few,width,420);
            Check(((Border)Field<Window>(few,"window").FindName("strip")).Visibility==
                (count==1?Visibility.Collapsed:Visibility.Visible),"hide empty filmstrip");
        }
        var portrait=BitmapSource.Create(100,500,96,96,PixelFormats.Bgr32,null,
            Enumerable.Repeat((byte)255,100*500*4).ToArray(),400);
        var tall=new Editor(new[]{new Shots.Shot(portrait),new Shots.Shot(image)});
        var thumbnail=Field<Window>(tall,"window").FindName("gallery") as StackPanel;
        var preview=((Grid)((Button)thumbnail.Children[0]).Content).Children.OfType<Image>().Single();
        Call(tall,"Add",Editor.Frame.Cover(new Rect(8,8,52,52)));
        var tile=(BitmapSource)preview.Source;
        Check(tile.PixelWidth>=24 && tile.PixelWidth<=38 && tile.PixelHeight==28 &&
            Pixel(tile,10,10)[0]==0 && Pixel(tile,23,10)[0]==255,"tall thumbnail crops after opaque redaction");
        Console.WriteLine("PASS three tabs and tool properties across editor layout thresholds");
    }
    [STAThread] static void Main(string[] args){
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pixels=Enumerable.Repeat((byte)255,120*100*4).ToArray();
        for(int i=3;i<pixels.Length;i+=4)pixels[i]=0;
        var image=BitmapSource.Create(120,100,96,96,PixelFormats.Bgr32,null,pixels,120*4);
        image.Freeze();
        if(args.Length==1 && args[0]=="--popup"){PopupLayout(image);return;}
        if(args.Length==1 && args[0]=="--layout"){LayoutTransitions(image);return;}
        if(args.Length==1 && args[0]=="--tab-pan"){TabPanAcrossRail();return;}
        if(args.Length>0){
            var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ScreenPick-regression-"+Guid.NewGuid().ToString("N"))).FullName;
            try{
                if(args[0]=="--auto"){AutoExports(image,folder);AutoPartial(image);}
                else if(args[0]=="--retry")RetryRedacted(image,folder);
                else if(args[0]=="--recovery")Recovery(image,folder);
                else if(args[0]=="--editor"){HeldMask(image,folder);ZoomAndText(image);}
                else if(args[0]=="--objects"){EditArrows(image);EditCaptions(image);ToolChoices(image);EditMarks(image);EditBlur();EditCovers(image);}
                else throw new ArgumentException(args[0]);
            }finally{Directory.Delete(folder,true);}
            return;
        }
        PopupLayout(image);
        EditorThemes(image);
        LayoutTransitions(image);
        EditorMotionStates(image);
        TabPanAcrossRail();
        var group=new[]{new Shots.Shot(image),new Shots.Shot(image),new Shots.Shot(image)};
        var editor=new Editor(group);
        Layout(editor,1060,740);
        CheckLiveStroke(image);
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
        AutoPartial(image);
        var regressions=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ScreenPick-regression-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            Shots.SortByApp=false;
            AutoExports(image,regressions);
            RetryRedacted(image,regressions);
            Recovery(image,regressions);
            HeldMask(image,regressions);
            ZoomAndText(image);
            EditArrows(image);
            EditCaptions(image);
            ToolChoices(image);
            EditMarks(image);
            EditBlur();
            EditCovers(image);
        }finally{Directory.Delete(regressions,true);}
    }
}
#endif
