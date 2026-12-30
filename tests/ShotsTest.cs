#if SHOTS_TEST
using System;
using System.Collections.Generic;
using System.Globalization;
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
    static void BlurTabCache(BitmapSource source){
        var editor=new Editor(new[]{new Shots.Shot(source),new Shots.Shot(source),new Shots.Shot(source)});
        var gallery=(StackPanel)Field<Window>(editor,"window").FindName("gallery");
        var tile=((Grid)((Button)gallery.Children[0]).Content).Children.OfType<Image>().Single();
        Call(editor,"Apply",new Editor.Frame(new Rect(12,8,36,84)));
        Call(editor,"Add",Editor.Frame.Cover(new Rect(14,10,9,20)));
        Call(editor,"Add",Editor.Arrow(new Point(24,20),new Point(46,20),3,Brushes.Red));
        var before=(BitmapSource)tile.Source;
        Call(editor,"Mode",3);
        Drag(editor,new Point(13,20),new Point(47,20));
        Drag(editor,new Point(31,9),new Point(31,34));
        var fast=(BitmapSource)tile.Source;
        Call(editor,"Apply",new Editor.Frame(Current(editor)));
        Check(fast.PixelHeight==28 && Pixel(fast,6,12)[2]==0 && !SamePixels(fast,before) &&
            SamePixels(fast,(BitmapSource)tile.Source),"incremental blur matches a full tab render after crop");
        var changed=new Editor.Frame(Current(editor));
        changed.Marks[0]=Editor.Frame.Cover(new Rect(36,10,10,20));
        changed.Marks.Add(changed.Marks.Last());
        Call(editor,"Apply",changed);
        Check(Pixel(fast,29,5)[2]>0 && Pixel((BitmapSource)tile.Source,29,5)[2]==0,
            "changed cover invalidates the previous tab composite");
    }
    static void CheckLiveStroke(BitmapSource source){
        BlurTabCache(source);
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
        var onMask=sample(37);
        Check(onMask[2]>onMask[1]+40 && onMask[3]==255 && sample(22)[1]<175,
            "new live ink is painted above the opaque cover");
        Call(editor,"FinishStroke",new Point(86,40));
        var committed=Current(editor).Flatten(source);
        Check(sample(37).SequenceEqual(Pixel(committed,37,24)) &&
            Pixel(committed,37,17).SequenceEqual(new byte[]{0,0,0,255}),"commit retains cover underneath the stroke");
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
        Call(editor,"BeginObject",first,(Func<bool>)(()=>true),false,true);
        Check(PictureDrawing(editor,"Selection")==null && Current(editor)==before,"freehand cannot be picked with Ctrl");
        var blank=new Point(25,65);
        Drag(editor,blank,blank);
        Check(PictureDrawing(editor,"Selection")==null && Current(editor).Marks.Count==2,"empty space paints a new fixed dot");
        Call(editor,"History",false);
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
    static void BlurDisplay(BitmapSource source){
        var editor=new Editor(new[]{new Shots.Shot(source)});
        Call(editor,"Mode",3);
        Layout(editor,1060,740);
        var stage=Field<Canvas>(editor,"stage");
        stage.RenderTransform=Transform.Identity;
        var view=Field<FrameworkElement>(editor,"picture");
        Func<object> cache=()=>view.GetType().GetField("composite",Private).GetValue(view);
        Action<string> verify=message=>{
            stage.UpdateLayout();
            var area=Current(editor).Bounds;
            var display=new RenderTargetBitmap((int)area.Width,(int)area.Height,96,96,PixelFormats.Pbgra32);
            display.Render(stage);
            Check(SamePixels(display,Current(editor).Flatten(source)),message);
        };
        Drag(editor,new Point(30,24),new Point(120,24));
        verify("display matches first blur");
        var first=cache();
        Drag(editor,new Point(42,61),new Point(128,61));
        verify("display matches appended blur");
        Check(first!=null && first==cache(),"appending a blur reuses the display surface");
        Call(editor,"History",false);
        verify("undo discards appended blur");
        Call(editor,"History",true);
        verify("redo restores appended blur");
        for(int i=0;i<7;i++){
            Drag(editor,new Point(36,10+i*9),new Point(116,12+i*9));
            verify("overlapping strokes keep original colour and opacity");
        }
        for(int i=0;i<5;i++){
            Call(editor,"History",false);
            verify("undo within and beyond the retained prefix");
        }
        for(int i=0;i<5;i++){
            Call(editor,"History",true);
            verify("redo after crossing the retained prefix");
        }
        Call(editor,"Add",Editor.Frame.Cover(new Rect(72,12,15,60)));
        verify("new privacy cover invalidates the composite below it");
        var cropped=new Editor.Frame(Current(editor)){Bounds=new Rect(12,10,124,70)};
        Call(editor,"Apply",cropped);
        Layout(editor,1060,740);
        stage.RenderTransform=Transform.Identity;
        verify("crop updates covered blur in source coordinates");
    }
    static void AccumulateBlur(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image)});
        Call(editor,"Mode",3);
        typeof(Editor).GetField("weight",Private).SetValue(editor,2);
        var a=new Point(33,45);var b=new Point(130,45);
        Func<BitmapSource,int> contrast=p=>Pixel(p,89,45)[2]-Pixel(p,70,45)[2];
        var results=new List<BitmapSource>();
        for(int i=0;i<3;i++){
            Stroke(editor,a,delegate{return true;});
            Call(editor,"ExtendStroke",b);
            var live=new Editor.Frame(Current(editor));
            live.Marks.Add(Preview(editor));
            var shown=live.Flatten(image);
            Call(editor,"FinishStroke",b);
            var saved=Current(editor).Flatten(image);
            Check(SamePixels(shown,saved),"live and committed repeated blur match on pass "+i);
            Check(contrast(saved)<contrast(i==0?image:results.Last()),"another pass must soften the same edge "+i);
            Check(Pixel(saved,80,2).SequenceEqual(Pixel(image,80,2)),"no bleed beyond the brush");
            results.Add(saved);
        }
        Call(editor,"History",false);
        Check(SamePixels(Current(editor).Flatten(image),results[1]),"undo removes exactly one blur pass");
        Call(editor,"History",true);
        Check(SamePixels(Current(editor).Flatten(image),results[2]),"redo restores the third pass");
        Console.WriteLine("PASS repeated blur edge contrast "+string.Join(" > ",results.Select(contrast)));
        var narrow=new Editor(new[]{new Shots.Shot(image)});
        typeof(Editor).GetField("weight",Private).SetValue(narrow,0);
        int last=contrast(image);
        foreach(int strength in new[]{2,0,0,0}){
            Call(narrow,"SetBlur",strength);
            Drag(narrow,a,b);
            int now=contrast(Current(narrow).Flatten(image));
            Check(now<=last,"a weaker pass must not sharpen a narrow stroke "+last+" -> "+now);
            last=now;
            if(strength==2)Call(narrow,"Add",Editor.Arrow(new Point(3,4),new Point(26,4),2,Brushes.Red));
        }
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
        AccumulateBlur(image);
        BlurDisplay(image);
        var editor=new Editor(new[]{new Shots.Shot(image)});
        var window=(Window)typeof(Editor).GetField("window",Private).GetValue(editor);
        var button=((StackPanel)window.FindName("tools")).Children.OfType<Button>()
            .Single(b=>AutomationProperties.GetName(b)==(Ui.Russian?"Размытие":"Blur"));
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
        var liveTexture=(ImageBrush)live.Pen.Brush;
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
        Check(dot.Geometry is EllipseGeometry && dot.Brush==Brushes.Black && live.Pen.Brush==Brushes.Black &&
              Current(editor).Blur(image,8)!=liveTexture &&
              Pixel(Current(editor).Flatten(image),56,52)[0]>50,"blur tap advances the source and paints a dot");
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
        var nextTexture=frame.Blur(image,8);
        for(int size=0;size<3;size++){
            width.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Stroke(editor,at,delegate{return true;});
            var mark=Preview(editor);
            radii.Add(((EllipseGeometry)mark.Geometry).RadiusX);
            Check(mark.Brush==nextTexture,"unchanged prefix reuses its texture regardless of diameter");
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
        var croppedBlend=Pixel(cropped.Flatten(image),28,22);
        Check(croppedBlend[0]>25 && croppedBlend[2]>25 && croppedBlend[1]==0 && croppedBlend[3]==255,
            "crop keeps the blur aligned to the color edge");
        Call(editor,"Mode",3);
        Stroke(editor,new Point(80,44),delegate{return true;});
        var croppedBrush=(ImageBrush)Preview(editor).Brush;
        Check(croppedBrush!=liveTexture && croppedBrush.Viewport==cropped.Bounds,"crop invalidates blur cache");
        Call(editor,"Cancel");
        Call(editor,"Mode",0);
        Check(strengths.All(b=>b.Visibility==Visibility.Collapsed),"brush restored");
        var tiny=new Editor.Frame(new Rect(0,0,2,2));
        Check(tiny.Blur(image,15).IsFrozen,"tiny frame");
        return blurred;
    }
    static void Favorite(Editor editor,bool marked=true){
        var button=Field<Button>(editor,"favorite");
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
        Check(!EditingBusy(editor),"favorite finished");
        var star=(System.Windows.Shapes.Path)((Panel)button.Content).Children[0];
        Check(((string)button.Tag=="selected")==marked && (star.Fill!=null)==marked,
            "favorite action "+Field<TextBlock>(editor,"tip").Text);
        Check(AutomationProperties.GetName(button)==Ui.T(marked?"Удалить из избранного и оставить в снимках":"Добавить в избранное"),
            "favorite accessible name");
    }
    static void FavoriteToggle(BitmapSource image,string temp){
        string root=Directory.CreateDirectory(Path.Combine(temp,"private-user")).FullName;
        Shots.Folder=root;
        var shot=new Shots.Shot(image);
        shot.File=Shots.Write(image,root,null,null);
        var original=shot.File;
        shot.Recovery=new Shots.Failure{Shot=shot,Clipboard=true};
        var editor=new Editor(new[]{shot,new Shots.Shot(image)});
        var window=Field<Window>(editor,"window");
        var tabs=((StackPanel)window.FindName("gallery")).Children.OfType<Button>().ToArray();
        var star=Field<Button>(editor,"favorite");
        var tip=Field<TextBlock>(editor,"tip");
        Func<bool> dirty=()=>AutomationProperties.GetItemStatus(tabs[0])==Ui.T("Есть правки");
        Func<int> copies=()=>Directory.GetFiles(root,"*.png",SearchOption.AllDirectories).Length;
        Func<bool> discreet=()=>!new[]{tip.Text,(string)tip.ToolTip,(string)star.ToolTip}.Any(s=>s.Contains(root)||s.Contains(".png"));
        Call(editor,"Add",Editor.Frame.Cover(new Rect(2,2,14,14)));
        Check(dirty(),"edited tab");
        Favorite(editor);
        var file=Current(editor).Favorite.File;
        Check(tip.Text==(Ui.Russian?"Добавлено в избранное":"Added to Favorites") && discreet() && !dirty() && copies()==2 &&
            shot.Recovery.Favorite==file && Pixel(Read(file.FullName),5,5)[0]==0,"private favorite copy with cover");
        Favorite(editor,false);
        Check(tip.Text==(Ui.Russian?"Удалено из избранного":"Removed from Favorites") && discreet() && !dirty() && copies()==2 && !File.Exists(file.FullName) &&
            Current(editor).Favorite.File.DirectoryName==root && shot.Recovery.Favorite==null,"unstar moves copy, recovery cleared");
        Call(editor,"History",false);
        Check(!dirty() && Pixel(shot.Recovery.Edited(),5,5)[0]==0,"unstar and undo keep retry redacted");
        Call(editor,"History",true);
        Favorite(editor);
        Check(copies()==2 && shot.File==original && Pixel(Read(original.FullName),5,5)[0]==255,"no duplicate or overwritten original");
        file=Current(editor).Favorite.File;
        Call(editor,"Add",Editor.Frame.Cover(new Rect(22,2,14,14)));
        Check(dirty() && star.Tag==null,"edits do not inherit a favorite");
        Favorite(editor);
        Call(editor,"History",false);
        Check(!dirty() && (string)star.Tag=="selected" && Current(editor).Favorite.File==file,"undo restores favorite identity");
        Call(editor,"History",true);
        Check(!dirty() && (string)star.Tag=="selected" && Current(editor).Favorite.File!=file,"redo restores second favorite");
        tabs[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(star.Tag==null,"another tab is independent");
        tabs[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var current=Current(editor).Favorite.File;
        using(var locked=new FileStream(current.FullName,FileMode.Open,FileAccess.Read,FileShare.None)){
            Favorite(editor);
            Check(tip.Text==Ui.T("Не удалось изменить избранное. Для повтора нажмите звезду.") &&
                discreet() && !shot.Preparing,"denied move is retryable and discreet");
        }
        Shots.Folder=temp;
        Favorite(editor);
        Check(File.Exists(current.FullName) && discreet() && copies()==3,"folder change never redirects a move");
        Shots.Folder=root;
        Favorite(editor,false);
        Favorite(editor);
        current=Current(editor).Favorite.File;
        var bytes=File.ReadAllBytes(current.FullName);
        bytes[bytes.Length-1]^=1;
        File.WriteAllBytes(current.FullName,bytes);
        File.SetLastWriteTimeUtc(current.FullName,current.LastWriteTimeUtc);
        Favorite(editor,false);
        Check(File.ReadAllBytes(current.FullName).SequenceEqual(bytes) && dirty() && discreet() && shot.Recovery.Favorite==null,
            "modified copy with same size and timestamps is left alone");
        Favorite(editor);
        current=Current(editor).Favorite.File;
        var other=Path.Combine(root,"preserve.png");
        File.Move(current.FullName,other);
        File.Copy(other,current.FullName);
        File.SetCreationTimeUtc(current.FullName,current.CreationTimeUtc);
        File.SetLastWriteTimeUtc(current.FullName,current.LastWriteTimeUtc);
        Check(Shots.Current(current),"test replacement matches cached metadata");
        Favorite(editor,false);
        Check(File.Exists(other) && File.Exists(current.FullName) && dirty() && discreet(),"identical replacement is not ours");
        Favorite(editor);
        current=Current(editor).Favorite.File;
        File.Delete(current.FullName);
        Favorite(editor,false);
        Check(dirty() && discreet() && !File.Exists(current.FullName),"missing copy is not recreated or treated as saved");
        Favorite(editor);
        Until(()=>((Border)window.FindName("message")).Visibility==Visibility.Collapsed);
        Check(discreet() && !dirty() && !shot.Preparing,"confirmation dismissed");
        shot.Recovery.DiskError="Private path: "+root;
        var recovery=(StackPanel)typeof(Shots).GetMethod("RecoveryIssue",BindingFlags.NonPublic|BindingFlags.Static)
            .Invoke(null,new object[]{shot.Recovery,true});
        Check(recovery.Children.OfType<TextBlock>().All(t=>t.ToolTip==null && !t.Text.Contains(root) && !t.Text.Contains(".png")),
            "private retry notification");
        SaveFileDialog.Target=Path.Combine(root,"private-name.png");
        Call(editor,"Save",true,false);
        Until(()=>!EditingBusy(editor));
        Check(discreet() && shot.File.FullName==SaveFileDialog.Target,"Save As hides the path");
        Favorite(editor,false);
        Check(File.Exists(SaveFileDialog.Target) && !dirty(),"unstar cannot move a manual save");
        Console.WriteLine("PASS favorite toggle, history, tab, privacy, missing, replaced and locked PNG");
    }
    static bool EditingBusy(Editor editor){return (bool)typeof(Editor).GetField("busy",Private).GetValue(editor);}
    static void CloseAfterSave(BitmapSource image,string temp){
        Shots.Folder=Directory.CreateDirectory(Path.Combine(temp,"close-saved")).FullName;
        foreach(bool favorite in new[]{false,true}){
            var shot=new Shots.Shot(image);
            var editor=new Editor(new[]{shot,new Shots.Shot(image)});
            var gallery=(StackPanel)Field<Window>(editor,"window").FindName("gallery");
            Call(editor,"Add",Editor.Frame.Cover(new Rect(2,2,14,14)));
            Call(editor,"Save",false,favorite);
            Until(()=>!EditingBusy(editor));
            var file=favorite?Current(editor).Favorite.File:shot.File;
            if(favorite)File.Delete(file.FullName);
            else File.WriteAllText(file.FullName,"changed elsewhere");
            Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control,false);
            if(favorite)Call(editor,"Add",Editor.Frame.Cover(new Rect(20,2,14,14)));
            MessageBox.Default=MessageBoxResult.None;
            editor.Close();
            Until(()=>!EditingBusy(editor));
            Check(!Field<bool>(editor,"closing") && MessageBox.Default==MessageBoxResult.No &&
                AutomationProperties.GetItemStatus(gallery.Children[0])==Ui.T("Есть правки"),
                "a missing or replaced PNG on another tab must not silently discard edits");
            if(favorite){
                Check(AutomationProperties.GetItemStatus(gallery.Children[1])==Ui.T("Есть правки"),
                    "declining to discard keeps both tabs marked");
                Call(editor,"History",false);
            }
            Call(editor,"HandleKey",Key.Tab,ModifierKeys.Control,false);
            Check(Current(editor).Favorite==null && Field<Button>(editor,"favorite").Tag==null,
                "returning to the tab does not show a stale star");
            Call(editor,"Save",false,false);
            Until(()=>!EditingBusy(editor));
            Check(Pixel(Read(shot.File.FullName),5,5)[0]==0 && (favorite || File.ReadAllText(file.FullName)=="changed elsewhere"),
                "retry saves the edits and preserves a replaced file");
            MessageBox.Default=MessageBoxResult.None;
            editor.Close();
            Until(()=>!EditingBusy(editor));
            Check(Field<bool>(editor,"closing") && MessageBox.Default==MessageBoxResult.None,
                "current saved copy allows closing without another warning");
        }
        Console.WriteLine("PASS close checks manual and favorite saves on inactive tabs, keeps edits and external changes");
    }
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
            LocalOcr.Pending=ocr.Task;
            Clipboard.Image=null;
            SaveFileDialog.Target=Path.Combine(folder,"named.png");
            SaveFileDialog.Opens=0;
            int operation=index;
            Action export=delegate{
                if(operation==0)Call(editor,"Copy");
                else if(operation==3)Field<Button>(editor,"favorite").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else Call(editor,"Save",operation==2,false);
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
            Check(status==Ui.T("Распознано частично. Проверьте снимок вручную. Скрыто областей — ")+count+".",
                "partial OCR warning includes the number of found areas");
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
        Check(!shot.Preparing && Current(editor).Marks.Count==1 && AutomationProperties.GetItemStatus(firstTab)==Ui.T("Есть правки") &&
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
        Stroke(editor,new Point(64,62),delegate{return true;});
        Call(editor,"FinishStroke",new Point(26,28));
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
        Check(Field<TextBlock>(editor,"tip").Text==Ui.T("Не удалось изменить избранное. Для повтора нажмите звезду."),
            "Favorite error preserves its intent");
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
        Check((before-(Point)Call(editor,"ImagePoint",anchor)).Length<.001 && Field<TextBlock>(editor,"zoomLevel").Text=="250%",
            "wheel anchors image coordinates under the pointer");
        tabs[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var slider=Field<Slider>(editor,"zoomSlider");
        Check(Field<TextBlock>(editor,"zoomLevel").Text=="100%" && slider.Value==(slider.Maximum+slider.Minimum)/2,
            "new tab starts fitted at center even for a very thin capture");
        var natural=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        slider.Value=-1;
        var half=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        Check(Math.Abs(half.M11-natural.M11*.5)<.0001 && Field<TextBlock>(editor,"zoomLevel").Text=="50%" &&
            (half.Transform(new Point(strip.PixelWidth*.5,strip.PixelHeight*.5))-new Point(viewport.ActualWidth*.5,viewport.ActualHeight*.5)).Length<.01,
            "below-fit zoom is real and stays centered");
        slider.Value=Math.Log(1.73,2);
        Check(Field<TextBlock>(editor,"zoomLevel").Text=="173%" && (bool)Call(editor,"HandleKey",Key.D0,ModifierKeys.Control,false)
            && slider.Value==0,"continuous zoom with keyboard fit");
        tabs[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<MatrixTransform>(editor,"viewTransform").Matrix==fit,"tab keeps its own pan and zoom");
        Call(editor,"Mode",4);
        var transform=Field<MatrixTransform>(editor,"viewTransform").Matrix;
        var left=(Point)Call(editor,"ImagePoint",transform.Transform(new Point(9.3,11.2)));
        var right=(Point)Call(editor,"ImagePoint",transform.Transform(new Point(109.1,96.2)));
        Stroke(editor,right,delegate{return true;});
        Call(editor,"FinishStroke",left);
        Check(Current(editor).Bounds==new Rect(9,11,101,86) && Field<TextBlock>(editor,"zoomLevel").Text=="100%",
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
            Field<TextBlock>(editor,"tip").Text==Ui.T("Подпись не помещается. Сократите текст или нажмите Esc и выберите меньший размер."),
            "oversized text is preserved for editing");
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
    static void EraserChecks(BitmapSource image){
        string theme=Shots.Theme;
        try{
            foreach(string palette in new[]{"light","dark"}){
                Shots.Theme=palette;
                var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image)});
                Layout(editor,680,420);
                Call(editor,"Mode",0);
                Drag(editor,new Point(12,20),new Point(110,20));
                Call(editor,"PickVariant",12);
                Drag(editor,new Point(12,45),new Point(110,45));
                Call(editor,"SetBlur",2);
                Drag(editor,new Point(12,70),new Point(110,70));
                var mask=Editor.Frame.Cover(new Rect(8,10,22,72));
                Call(editor,"Add",mask);
                var original=Current(editor);
                Check((bool)Call(editor,"HandleKey",Key.E,ModifierKeys.None,false) &&
                    Equals(Field<Button[]>(editor,"modes")[8].Tag,"selected"),"eraser accelerator");
                Layout(editor,680,420);
                var input=Field<TextBox>(editor,"diameterInput");
                input.Text="0";Call(editor,"CommitDiameter");
                Check(!Field<Button>(editor,"smaller").IsEnabled && input.Text=="1","minimum eraser size");
                input.Text="999";Call(editor,"CommitDiameter");
                Check(!Field<Button>(editor,"larger").IsEnabled && input.Text=="256","maximum eraser size");
                input.Text="15";Call(editor,"CommitDiameter");Call(editor,"AdjustSize",1);
                Call(editor,"FoldRail");Layout(editor,1060,740);
                Call(editor,"ZoomAt",new Point(200,200),2.0);
                var start=new Point(54,12);
                var end=new Point(54,80);
                Call(editor,"FootprintAt",start);
                var ring=Field<Border>(editor,"footprint");
                Check(input.Text=="16" && ring.Width==16 && ((TranslateTransform)ring.RenderTransform).X==46,
                    "diameter stays in image pixels at zoom");
                Stroke(editor,start,()=>true);
                Call(editor,"ExtendStroke",end);
                var live=new Editor.Frame(original);
                live.Marks.Add(Preview(editor));
                Check(Preview(editor).Pen.Thickness==ring.Width && Pixel(live.Flatten(image),54,45)[0]==255 &&
                    Current(editor)==original,"preview erases locally without committing");
                Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
                Check(Current(editor)==original && Preview(editor)==null,"cancel leaves no trace");
                Drag(editor,start,end);
                var cut=Current(editor);
                Check(cut.Marks.Count==4 && cut.Marks.Last()==mask,"eraser keeps layer order");
                for(int i=0;i<3;i++){
                    var remaining=(GeometryDrawing)cut.Marks[i];
                    Check(remaining.Pen==null && remaining.IsFrozen && MarkField<object>(remaining,"Id")==MarkField<object>(original.Marks[i],"Id") &&
                        MarkField<int>(remaining,"Kind")==MarkField<int>(original.Marks[i],"Kind") &&
                        remaining.Geometry.FillContains(new Point(38,20+25*i)) &&
                        !remaining.Geometry.FillContains(new Point(54,20+25*i)),"split stroke retains style and identity "+i);
                }
                var pixels=cut.Flatten(image);
                Check(Pixel(pixels,54,45)[0]==255 && Pixel(pixels,38,45)[0]<255 &&
                    Pixel(pixels,96,70)[0]>200 && Pixel(pixels,18,45)[0]==0,"marker opacity, sampled blur and redaction");
                Drag(editor,start,end);
                Check(Current(editor)==cut,"repeating a finished pass does not add empty history");
                Drag(editor,new Point(80,12),new Point(80,80));
                foreach(var path in Current(editor).Marks.Take(3).Cast<GeometryDrawing>()){
                    var middle=path.Bounds.Y+path.Bounds.Height/2;
                    Check(!path.Geometry.FillContains(new Point(54,middle)) && !path.Geometry.FillContains(new Point(80,middle)) &&
                        path.Geometry.FillContains(new Point(68,middle)),"second pass follows the remaining filled geometry");
                }
                Call(editor,"History",false);
                Call(editor,"HandleKey",Key.Z,ModifierKeys.Control,false);
                var hidden=new Point(19,45);
                Drag(editor,hidden,hidden);
                Stroke(editor,hidden,()=>true,true);Call(editor,"FinishStroke",hidden);
                Check(!(bool)Call(editor,"BeginObject",hidden,(Func<bool>)(()=>true),true,true) && Current(editor)==original,
                    "hidden strokes, double clicks and Ctrl do not reveal a mask");
                Call(editor,"HandleKey",Key.Z,ModifierKeys.Control|ModifierKeys.Shift,false);
                Check(Current(editor)==cut,"one-step redo survives missed eraser");
                Call(editor,"Mode",3);
                Drag(editor,new Point(35,45),new Point(90,45));
                Check(Pixel(Current(editor).Flatten(image),54,45)[2]>150,"blur after erasing uses the updated drawing");
                Call(editor,"Mode",5);
                Drag(editor,new Point(40,14),new Point(98,85));
                var box=Current(editor).Marks.Last();
                var arrow=Editor.Arrow(new Point(36,45),new Point(104,45),3,Brushes.Red);
                Call(editor,"Add",arrow);
                Call(editor,"SetBlur",0);
                Drag(editor,new Point(36,45),new Point(104,45));
                var before=Current(editor);
                var beforePixels=before.Flatten(image);
                Call(editor,"Mode",8);
                Field<Button[]>(editor,"eraserModes")[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(editor,680,420);
                Layout(editor,850,500);
                var hollow=new Point(60,27);
                Drag(editor,hollow,hollow);
                Check(Current(editor)==before,"hollow shape interior is not ink");
                var to=new Point(54,66);
                Stroke(editor,hollow,()=>true);
                Call(editor,"ExtendStroke",to);
                Check(Current(editor)==before && !Field<Editor.Frame>(editor,"erasedObjects").Marks.Contains(arrow),
                    "a sparse swipe previews whole-object removal");
                Call(editor,"Cancel");
                Check(SamePixels(beforePixels,Current(editor).Flatten(image)),"cancel restores the original blur over the arrow");
                Drag(editor,hollow,to);
                Check(Current(editor).Marks.SequenceEqual(before.Marks.Where(m=>m!=arrow)) &&
                    !SamePixels(beforePixels,Current(editor).Flatten(image)),"object eraser preserves and resamples the upper blur");
                Drag(editor,new Point(45,14),new Point(12,14));
                Check(!Current(editor).Marks.Contains(box) && Current(editor).Marks.Contains(mask),"remove touched outline but never the cover");
                Call(editor,"History",false);Call(editor,"ChooseLayer",box);
                Check(PictureDrawing(editor,"Selection")==box,"restored shape remains editable");
                Call(editor,"Mode",2);
                Call(editor,"TextAt",new Point(60,31));
                Field<TextBox>(editor,"entry").Text="А";
                Call(editor,"CommitText");
                var caption=Current(editor).Marks.Last();
                Call(editor,"Mode",8);
                var inside=caption.Bounds.TopLeft+new Vector(6,6);
                Drag(editor,inside,inside);
                Check(!Current(editor).Marks.Contains(caption) && Current(editor).Marks.Contains(box),"tap on translated caption");
                Call(editor,"Apply",new Editor.Frame(new Rect(21,18,72,62)));
                Call(editor,"PickVariant",0);
                var dot=new Point(50,40);
                Drag(editor,dot,dot);
                Call(editor,"Mode",8);
                Field<Button[]>(editor,"eraserModes")[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Stroke(editor,dot,()=>true);
                var trial=new Editor.Frame(Current(editor));
                trial.Marks.Add(Preview(editor));
                Check(Pixel(trial.Flatten(image),29,22)[0]==255,"live dot erasure respects crop origin");
                Call(editor,"FinishStroke",dot);
                Check(Current(editor).Marks.Count==0,"fully erased dot leaves no empty layer");
                var under=Editor.Arrow(new Point(31,40),new Point(68,40),2,Brushes.Red);
                Call(editor,"Add",under);
                Call(editor,"Add",Editor.Frame.Cover(new Rect(26,25,50,30)));
                Field<Button[]>(editor,"eraserModes")[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var protectedFrame=Current(editor);
                Drag(editor,dot,dot);
                Check(Current(editor)==protectedFrame && Pixel(protectedFrame.Flatten(image),29,22)[2]==0,
                    "a solid cover protects objects underneath after a crop");
            }
        }finally{Shots.Theme=theme;}
        Console.WriteLine("PASS eraser diameter, themes, live cut, protected layers, undo, redo and object swipes");
    }
    static void ToolChoices(BitmapSource image){
        EraserChecks(image);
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
        Call(editor,"BeginObject",point,(Func<bool>)(()=>true),false,true);
        Call(editor,"FinishStroke",point);
        Check(PictureDrawing(editor,"Selection")==original.Marks[0],"direct hit beats nearby line");
        var small=Current(editor).Blur(image,4).ImageSource as BitmapSource;
        Check(Pixel(small,12,10)[1]<255,"blur samples the arrow below it");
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
        Call(editor,"BeginObject",overlap,(Func<bool>)(()=>true),false,true);
        Check(Current(editor)==frame && PictureDrawing(editor,"Selection")==null,
            "Ctrl+click skips both overlapping fixed strokes");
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
        Call(editor,"BeginObject",edge,(Func<bool>)(()=>true),false,true);
        Call(editor,"FinishStroke",edge);
        Check(Current(editor)==start && PictureDrawing(editor,"Selection")==start.Marks[0],"Ctrl can pick an editable shape under the marker tool");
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
        Check(AutomationProperties.GetName(fold)==Ui.T("Показать названия инструментов") && Current(editor)==frame &&
            PictureDrawing(editor,"Selection")==frame.Marks[0] && Field<Canvas>(editor,"viewport").ActualWidth==width+92,
            "compact rail gives space without editing or losing selection");
        Layout(editor,680,420);
        Call(editor,"BeginObject",new Point(48,82),(Func<bool>)(()=>true),false,true);
        Check(Current(editor)==frame && PictureDrawing(editor,"Selection")==null,"marker remains fixed");
        Call(editor,"Tint",1);Call(editor,"AdjustSize",1);
        Call(editor,"SetVariant",0);
        Call(editor,"RemoveSelection");
        Check(Current(editor)==frame && Current(editor).Marks[1]==marker &&
            ((GeometryDrawing)marker).Pen.Brush.Opacity==.42,"tint, resize, variant and delete leave the marker untouched");
        Call(editor,"Mode",0);
        var dot=new Point(38,84);
        Drag(editor,dot,dot);
        var fixedDot=Current(editor).Marks.Last();
        Call(editor,"BeginObject",dot,(Func<bool>)(()=>true),false,true);
        Check(PictureDrawing(editor,"Selection")==null &&
            ((EllipseGeometry)((GeometryDrawing)fixedDot).Geometry).Center==dot,"fixed brush dot");
        var dotFrame=Current(editor);
        width=Field<Canvas>(editor,"viewport").ActualWidth;
        fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(editor,680,420);
        Check(AutomationProperties.GetName(fold)==Ui.T("Свернуть до значков") && Current(editor)==dotFrame &&
            PictureDrawing(editor,"Selection")==null && Field<Canvas>(editor,"viewport").ActualWidth==width-92,
            "expanded rail restores its width without editing or losing selection at the minimum size");
        Console.WriteLine("PASS shape corners, marker, brush path, dot, style, compact rail and undo");
    }
    static BitmapSource TestSecret(Rect secret,bool alternate){
        int w=192,h=112;
        var pixels=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){
            int i=(y*w+x)*4;
            pixels[i+1]=130;
            if(secret.Contains(new Point(x+.5,y+.5))){
                pixels[i+1]=0;
                pixels[i+(alternate?0:2)]=255;
            }
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
        image.Freeze();return image;
    }
    static bool SamePixels(BitmapSource first,BitmapSource second){
        if(first.PixelWidth!=second.PixelWidth || first.PixelHeight!=second.PixelHeight)return false;
        int stride=first.PixelWidth*4;
        var a=new byte[stride*first.PixelHeight];var b=new byte[a.Length];
        first.CopyPixels(a,stride,0);second.CopyPixels(b,stride,0);
        return a.SequenceEqual(b);
    }
    static void RecentBlurHistory(){
        const int w=3840,h=2160;
        var data=new byte[w*h*4];
        new Random(120).NextBytes(data);
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,data,w*4);
        image.Freeze();
        var editor=new Editor(new[]{new Shots.Shot(image),new Shots.Shot(image)});
        var gallery=(StackPanel)Field<Window>(editor,"window").FindName("gallery");
        var tile=((Grid)((Button)gallery.Children[0]).Content).Children.OfType<Image>().Single();
        Call(editor,"Add",Editor.Frame.Cover(new Rect(802,785,195,340)));
        Call(editor,"SetBlur",0);
        for(int i=0;i<17;i++)Drag(editor,new Point(635,890+i),new Point(1450,905+i));
        var tab=tile.Source;
        var recent=Current(editor).Blur(image,4);
        for(int i=0;i<2;i++)Drag(editor,new Point(600,900+i),new Point(1350,911+i));
        Call(editor,"History",false);
        Call(editor,"History",false);
        Check(tile.Source==tab,"undo reuses a recent protected thumbnail");
        Check(Current(editor).Blur(image,4)==recent,"undo keeps recent 4K textures after older passes fill the cache");
        Call(editor,"History",true);
        Call(editor,"History",true);
        var frame=Current(editor);
        var clean=new Editor.Frame(frame.Bounds);
        clean.Marks.AddRange(frame.Marks);
        Check(SamePixels((BitmapSource)frame.Blur(image,4).ImageSource,(BitmapSource)clean.Blur(image,4).ImageSource),
            "a recent redo matches a fresh blur, including the cover edge");
    }
    static void PreparedBlur(){
        RecentBlurHistory();
        const int w=2048,h=1100;
        var data=new byte[w*h*4];
        new Random(120).NextBytes(data);
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,data,w*4);
        image.Freeze();
        var area=new Rect(7,13,2017,1051);
        var reference=new Editor.Frame(area);
        var prepared=new Editor.Frame(area);
        var cover=Editor.Frame.Cover(new Rect(50,48,150,160));
        reference.Marks.Add(cover);
        prepared.Marks.Add(cover);
        var job=prepared.PrepareBlur(image);
        Check(job==prepared.PrepareBlur(image) && job.Wait(5000),"reuse a single downsampling task for the same source");
        foreach(int step in new[]{8,4,15}){
            var normal=(BitmapSource)reference.Blur(image,step).ImageSource;
            var fast=(BitmapSource)prepared.Blur(image,step).ImageSource;
            Check(SamePixels(normal,fast) && Pixel(fast,110/step,110/step).Take(3).All(channel=>channel==0),
                "prepared blur keeps the crop, exact colors and protected sampling");
        }
        var other=new Editor.Frame(area);
        other.PrepareBlur(image);
        other.Bounds=new Rect(300,80,1200,710);
        var cropped=new Editor.Frame(other.Bounds);
        Check(SamePixels((BitmapSource)other.Blur(image,4).ImageSource,(BitmapSource)cropped.Blur(image,4).ImageSource),
            "discard pending blur sample when the crop changes");
        var editor=new Editor(new[]{new Shots.Shot(image)});
        Call(editor,"Apply",new Editor.Frame(area));
        Call(editor,"Add",cover);
        Call(editor,"SetBlur",0);
        var cache=typeof(Editor.Frame).GetField("blurCache",Private);
        for(int k=0;k<3;k++){
            Drag(editor,new Point(20,150),new Point(1700,150));
            var frame=Current(editor);
            var before=cache.GetValue(frame);
            var prepare=frame.PrepareNextBlur(image,4);
            if(k==2){
                // A fast new edit wins even if the worker has already queued its result.
                Call(editor,"Add",Editor.Frame.Cover(new Rect(700,110,280,240)));
                Current(editor).Blur(image,4);
            }
            Until(()=>prepare.IsCompleted);
            prepare.GetAwaiter().GetResult();
            if(k<2)Check(cache.GetValue(frame)!=before,"adopt prepared next pass");
            else Check(cache.GetValue(frame)==null,"stale pass must not reattach to history");
            var current=Current(editor);
            var clean=new Editor.Frame(area);
            clean.Marks.AddRange(current.Marks);
            Check(SamePixels((BitmapSource)current.Blur(image,4).ImageSource,(BitmapSource)clean.Blur(image,4).ImageSource),
                "progressive background strokes and changed masks match a clean replay");
            var exported=current.Export(image);
            Until(()=>exported.IsCompleted);
            Check(exported.Result.IsFrozen && SamePixels(clean.Flatten(image),exported.Result),
                "background export matches original pixels, including protected areas");
        }
    }
    static void BlurOverInk(){
        PreparedBlur();
        const int w=360,h=160;
        foreach(byte bg in new byte[]{25,246}){
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,Enumerable.Repeat(bg,w*h*4).ToArray(),4*w);
            image.Freeze();
            var editor=new Editor(new[]{new Shots.Shot(image)});
            Layout(editor,1060,740);
            Call(editor,"Mode",6);
            Call(editor,"SetShapeFill",true);
            Drag(editor,new Point(25,25),new Point(143,135));
            var oval=Current(editor).Marks.Single();
            var center=new Point(84,80);
            var before=Current(editor).Flatten(image);
            var red=Pixel(before,84,80);
            Check(red[2]>red[1]+100,"red oval fixture");
            Call(editor,"Mode",3);
            Stroke(editor,new Point(8,80),delegate{return true;});
            Call(editor,"ExtendStroke",new Point(345,80));
            var trial=new Editor.Frame(Current(editor));
            trial.Marks.Add(Preview(editor));
            var live=trial.Flatten(image);
            Call(editor,"FinishStroke",new Point(345,80));
            var frame=Current(editor);
            var stroke=frame.Marks.Last();
            var after=frame.Flatten(image);
            var edge=Pixel(after,25,80);
            Check(Pixel(after,84,80).SequenceEqual(red) && Pixel(live,84,80).SequenceEqual(red) &&
                edge.SequenceEqual(Pixel(live,25,80)) && !edge.SequenceEqual(red) && !edge.SequenceEqual(Pixel(image,25,80)),
                "blur keeps a solid interior and softens the boundary in preview and export");
            Check((bool)Call(editor,"MoveLayer",oval,stroke,true),"move oval above the blur");
            var raised=Current(editor).Flatten(image);
            foreach(int x in new[]{20,23,24,25,26,84,144,148})
                Check(Pixel(before,x,80).SequenceEqual(Pixel(raised,x,80)),"sharp oval edge above blur "+x);
            Call(editor,"History",false);
            Check(SamePixels(after,Current(editor).Flatten(image)),"undo restores the correct blur source");
            Call(editor,"SetSelection",oval);
            var committed=frame.Blur(image,8);
            var to=new Point(249,80);
            foreach(bool cancel in new[]{true,false}){
                Stroke(editor,center,delegate{return true;});
                int previous=(int)center.X;
                foreach(int x in new[]{263,147,(int)to.X}){
                    Call(editor,"ExtendStroke",new Point(x,80));
                    var moving=ObjectPreview(editor,image);
                    Check(Pixel(moving,previous,80)[0]==bg && Pixel(moving,x,80).SequenceEqual(red),
                        "blur tracks every drag position without ghosts at "+x);
                    previous=x;
                }
                if(cancel){
                    Call(editor,"Cancel");
                    Check(frame.Blur(image,8)==committed && SamePixels(after,Current(editor).Flatten(image)),
                        "cancelled drag keeps the committed blur intact");
                }else Call(editor,"FinishStroke",to);
            }
            var moved=Current(editor).Flatten(image);
            Check(Pixel(moved,84,80)[0]==bg && Pixel(moved,249,80).SequenceEqual(red),
                "moving a layer under blur leaves no ghost on release");
            Call(editor,"History",false);
            Call(editor,"Mode",0);
            var underlying=Current(editor).Blur(image,8);
            Call(editor,"Add",Editor.Arrow(new Point(30,80),new Point(130,80),6,Brushes.Blue));
            var sharp=Current(editor).Flatten(image);
            Check(Current(editor).Blur(image,8,frame.Marks.Count)==underlying,"adding an upper object reuses lower blur");
            Call(editor,"Mode",3);
            Drag(editor,new Point(100,50),new Point(100,110));
            var mixed=Current(editor).Flatten(image);
            Check(Pixel(mixed,60,80).SequenceEqual(Pixel(sharp,60,80)) &&
                Pixel(mixed,100,80)[0]>red[0] && Pixel(mixed,100,80)[0]<Pixel(sharp,100,80)[0],
                "equal-strength strokes on either side of an arrow use different sources");
        }
        Console.WriteLine("PASS blur over a filled oval and arrow, dark and light, preview, drag, layer order, undo and export");
    }
    static void ChainedBlurCover(){
        var box=new Rect(65,33,39,47);
        var a=TestSecret(box,false);var b=TestSecret(box,true);
        var editor=new Editor(new[]{new Shots.Shot(a)});
        foreach(int strength in new[]{2,2,0}){
            Call(editor,"SetBlur",strength);
            Drag(editor,new Point(12,56),new Point(170,56));
        }
        var cover=Editor.Frame.Cover(box);
        var frame=Current(editor);
        var initial=Editor.Frame.Cover(new Rect(8,8,20,20));
        Func<BitmapSource,bool,BitmapSource> preview=(source,moving)=>{
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){
                if(moving)frame.Paint(dc,source,replaced:initial,replacement:cover);
                else frame.Paint(dc,source,preview:cover);
            }
            var result=new RenderTargetBitmap(192,112,96,96,PixelFormats.Pbgra32);
            result.Render(visual);
            return result;
        };
        Check(SamePixels(preview(a,false),preview(b,false)),"new cover protects all preview passes");
        frame.Marks.Insert(0,initial);
        Check(SamePixels(preview(a,true),preview(b,true)),"moving cover protects all preview passes");
        frame.Marks.RemoveAt(0);
        frame.Marks.Add(cover);
        var clean=frame.Flatten(a);
        frame.Marks.Insert(0,new GeometryDrawing(Brushes.Red,null,new RectangleGeometry(box)));
        Check(SamePixels(clean,frame.Flatten(a)),"covered lower ink does not bleed into adjacent blur");
        Console.WriteLine("PASS chained blur under a new, moving and committed cover");
    }
    static void EditBlur(){
        ChainedBlurCover();
        BlurOverInk();
        var hidden=new Rect(44,32,64,48);
        var image=TestSecret(hidden,false);var other=TestSecret(hidden,true);
        var shot=new Shots.Shot(image);
        var editor=new Editor(new[]{shot,new Shots.Shot(image)});
        Layout(editor,1060,740);
        Call(editor,"Mode",3);
        Drag(editor,new Point(15,54),new Point(145,54));
        var oldBlur=Current(editor).Marks[0];
        var firstBlurFrame=Current(editor);
        var mask=Editor.Frame.Cover(hidden);
        Call(editor,"Add",mask);
        Check(typeof(Editor.Frame).GetField("blurCache",Private).GetValue(firstBlurFrame)==null,
            "undo does not retain a blur texture per mask edit");
        Check((bool)Call(editor,"MoveLayer",mask,oldBlur,false),"move cover below earlier blur");
        var covered=Current(editor);
        var result=covered.Flatten(image);
        Check(SamePixels(result,covered.Flatten(other)) &&
            Pixel(result,76,54).SequenceEqual(new byte[]{0,0,0,255}),"blur above a mask has no dependence on the hidden source");
        Call(editor,"BeginObject",new Point(125,54),(Func<bool>)(()=>true),false,true);
        Check(PictureDrawing(editor,"Selection")==null && Current(editor)==covered,"blur cannot be picked even outside the mask");
        Call(editor,"SetSelection",oldBlur);
        Call(editor,"Tint",1);Call(editor,"SetVariant",0);Call(editor,"RemoveSelection");Call(editor,"AdjustSelectionSize",1);
        Check(Current(editor)==covered,"fixed blur cannot be changed by property or deletion commands");
        Call(editor,"Mode",7);Call(editor,"SetSelection",mask);
        var center=new Point(75,54);
        Stroke(editor,center,delegate{return true;});
        Call(editor,"ExtendStroke",center+new Vector(54,0));
        Check(Pixel(ObjectPreview(editor,image),75,54)[2]==0 &&
            Pixel(ObjectPreview(editor,image),129,54).SequenceEqual(new byte[]{0,0,0,255}),
            "moving cover protects both locations even when old blur is on top");
        Call(editor,"Cancel");
        Call(editor,"Mode",4);
        Drag(editor,new Point(18,16),new Point(155,98));
        var crop=Current(editor);
        Check(SamePixels(crop.Flatten(image),crop.Flatten(other)) &&
            Pixel(crop.Flatten(image),58,38).SequenceEqual(new byte[]{0,0,0,255}),"cropping refreshes the safe texture");
        var job=new Shots.Failure{Shot=shot,Clipboard=true};
        shot.Recovery=job;
        Shots.Remember(shot,crop);
        var expected=job.Edited();
        Check(SamePixels(expected,crop.Flatten(image)),"recovery renders current ordered layers with the same safe blur");
        Call(editor,"DetectText");
        Until(()=>Field<object>(editor,"detection")==null);
        Check(Current(editor).Marks.Count==3 && Editor.Frame.IsCover(Current(editor).Marks.Last()) &&
            Pixel(Current(editor).Flatten(image),5,6).SequenceEqual(new byte[]{0,0,0,255}),"auto mask stays above existing blur");
        Console.WriteLine("PASS fixed blur, sanitized old texture above a cover, moving mask, crop, Auto and recovery");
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
    static void LayersAndShapes(BitmapSource image,string folder){
        var shot=new Shots.Shot(image);
        var editor=new Editor(new[]{shot,new Shots.Shot(image)});
        Layout(editor,680,420);
        var rail=Field<Button[]>(editor,"modes");
        rail[5].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<int>(editor,"tool")==6,"oval is the first shapes tool");
        var fill=Field<CheckBox>(editor,"fillShape");
        Check(fill.Visibility==Visibility.Visible && fill.IsChecked==false,"outline by default with a real fill checkbox");
        foreach(int kind in new[]{6,5,13,14,15}){
            Call(editor,"Mode",kind);
            Drag(editor,new Point(20,18),new Point(83,65));
            var outline=(GeometryDrawing)Current(editor).Marks.Single();
            Check(outline.Brush==null && outline.Geometry.FillContains(new Point(51,40)) &&
                PictureDrawing(editor,"Selection")==outline && MarkField<int>(outline,"Tool")==kind,"new outline and selection "+kind);
            var initial=Current(editor);
            Call(editor,"SetShapeFill",true);
            var solid=(GeometryDrawing)Current(editor).Marks.Single();
            Check(solid.Brush==solid.Pen.Brush && !Editor.Frame.IsCover(solid) && MarkField<bool>(solid,"Filled"),"solid figure "+kind);
            Call(editor,"History",false);
            Check(Current(editor)==initial && fill.IsChecked==false,"fill undo "+kind);
            Call(editor,"History",true);
            Check(Current(editor).Marks[0]==solid && fill.IsChecked==true,"fill redo "+kind);
            Call(editor,"SetShapeFill",false);
            Drag(editor,new Point(51,40),new Point(58,44));
            Check(MarkField<Point>(Current(editor).Marks[0],"Start")==new Point(27,22),"selected hollow figure moves from inside "+kind);
            Call(editor,"Apply",new Editor.Frame(new Rect(0,0,120,100)));
        }
        Call(editor,"Mode",5);
        Call(editor,"SetShapeFill",true);
        typeof(Editor).GetField("constrainShape",Private).SetValue(editor,true);
        Drag(editor,new Point(19,18),new Point(62,45));
        var square=(GeometryDrawing)Current(editor).Marks.Single();
        Check(square.Geometry.Bounds.Width==square.Geometry.Bounds.Height,"Shift constrains the rectangle");
        var ordinaryBlack=square.CloneCurrentValue();
        ordinaryBlack.Brush=Brushes.Black;
        Check(!Editor.Frame.IsCover(ordinaryBlack),"black filled geometry is classified by its tool, not by color");
        typeof(Editor).GetField("constrainShape",Private).SetValue(editor,false);
        Call(editor,"SetVariant",13);
        Check(MarkField<int>(Current(editor).Marks[0],"Tool")==13 && MarkField<bool>(Current(editor).Marks[0],"Filled"),"shape variant preserves fill");
        Call(editor,"History",false);
        Check(Current(editor).Marks.Single()==square,"variant has one undo step");
        Call(editor,"Apply",new Editor.Frame(new Rect(0,0,120,100)));

        Call(editor,"Mode",7);
        Drag(editor,new Point(16,15),new Point(101,79));
        var mask=Current(editor).Marks.Single();
        Check(PictureDrawing(editor,"Selection")==mask,"new privacy mask exposes resize handles immediately");
        Call(editor,"Mode",0);
        Drag(editor,new Point(22,72),new Point(90,72));
        var brush=Current(editor).Marks.Last();
        var hidden=Editor.Arrow(new Point(114,92),new Point(119,96),1,Brushes.Blue);
        Call(editor,"Add",hidden);
        Call(editor,"Mode",5);
        Drag(editor,new Point(25,27),new Point(86,63));
        var figure=Current(editor).Marks.Last();
        var above=new Editor.Frame(Current(editor)){Bounds=new Rect(0,0,108,85)};
        Call(editor,"Apply",above);
        Layout(editor,680,420);
        var label=Field<Button>(editor,"objects");
        Check(AutomationProperties.GetName(label)==Ui.T("Слои"),"layer command name");
        Call(editor,"OpenObjects");
        var rows=Field<StackPanel>(editor,"layerRows");
        Func<Drawing[]> order=()=>rows.Children.Cast<Grid>().Select(r=>(Drawing)r.Tag).ToArray();
        Check(order().SequenceEqual(new[]{figure,brush,mask}) &&
            AutomationProperties.GetName(((Grid)rows.Children[1]).Children[0]).EndsWith(Ui.T(" · закреплён")),
            "visible top-first rows and locked brush without a drag action");
        var targetRow=(Grid)rows.Children[2];
        Call(editor,"ChooseLayer",mask);
        Call(editor,"PreviewObject",brush);
        Check((bool)Call(editor,"HandleKey",Key.Delete,ModifierKeys.None,false) && Current(editor)==above &&
            Current(editor).Marks.Contains(mask),"Delete over the locked brush cannot remove the selected privacy cover");
        Call(editor,"PreviewObject",(Drawing)null);
        Call(editor,"ChooseLayer",figure);
        Call(editor,"ShowLayerInsert",targetRow,false);
        Check(targetRow.Children[2].Visibility==Visibility.Visible &&
            ((Border)targetRow.Children[2]).VerticalAlignment==VerticalAlignment.Bottom,"drop line identifies the lower slot");
        Call(editor,"CancelLayerDrag");
        Check(targetRow.Children[2].Visibility==Visibility.Collapsed && Current(editor)==above,"cancelled drop clears the indicator and history");
        Check(!(bool)Call(editor,"MoveLayer",figure,brush,true) && Current(editor)==above,
            "same visible slot across a cropped-out layer is a no-op");
        Check(!(bool)Call(editor,"MoveLayer",brush,mask,false),"fixed stroke cannot be reordered directly");
        var gallery=(StackPanel)Field<Window>(editor,"window").FindName("gallery");
        var tile=((Grid)((Button)gallery.Children[0]).Content).Children.OfType<Image>().Single();
        Func<byte[]> thumb=()=>{
            var bitmap=(BitmapSource)tile.Source;
            return Pixel(bitmap,bitmap.PixelWidth*55/108,bitmap.PixelHeight*45/85);
        };
        var sourceColor=new byte[]{0x4C,0x29,0xDD,0xFF}; // Carmine in BGRA order.
        byte[] black={0,0,0,255};
        Check(Pixel(above.Flatten(image),55,45).SequenceEqual(sourceColor) && thumb().SequenceEqual(sourceColor),
            "filled shape above mask looks the same in raster and thumbnail");
        Check((bool)Call(editor,"MoveLayer",figure,mask,false),"editable shape moves below a locked stroke and mask");
        var below=Current(editor);
        Check(below.Marks.SequenceEqual(new[]{figure,mask,brush,hidden}) && order().SequenceEqual(new[]{brush,mask,figure}) &&
            Pixel(below.Flatten(image),55,45).SequenceEqual(black) && thumb().SequenceEqual(black),
            "move updates the z-order through cropped indices and the open layer list");
        var copyCount=Clipboard.Copies;
        Call(editor,"Copy");Until(()=>!EditingBusy(editor));
        Check(Clipboard.Copies==copyCount+1 && Pixel(Clipboard.Image,55,45).SequenceEqual(black),"copy follows new order");
        Shots.Folder=folder;
        SaveFileDialog.Target=Path.Combine(folder,"ordered-layers.png");
        Call(editor,"Save",true,false);Until(()=>!EditingBusy(editor));
        Check(File.Exists(SaveFileDialog.Target) && Pixel(Read(SaveFileDialog.Target),55,45).SequenceEqual(black),"PNG follows new order");
        Call(editor,"CloseLayers");
        Check((bool)Call(editor,"HandleKey",Key.Up,ModifierKeys.Alt,false),"Alt+Up goes through the same frame operation");
        var middle=Current(editor);
        Check(Pixel(middle.Flatten(image),55,45).SequenceEqual(sourceColor),"keyboard raises the shape above the mask");
        Check((bool)Call(editor,"HandleKey",Key.Up,ModifierKeys.Alt,false),"raise shape above locked stroke");
        var top=Current(editor);
        Check(top.Marks.Last()==hidden && top.Marks[2]==figure,"cropped layer remains in the real order");
        var back=new[]{middle,below,above};
        var forward=new[]{below,middle,top};
        foreach(var frame in back){
            Call(editor,"HandleKey",Key.Z,ModifierKeys.Control,false);
            Check(Current(editor)==frame,"each reorder takes one undo step");
        }
        foreach(var frame in forward){
            Call(editor,"HandleKey",Key.Z,ModifierKeys.Control|ModifierKeys.Shift,false);
            Check(Current(editor)==frame,"three independent Ctrl+Shift+Z redo steps");
        }
        Call(editor,"HandleKey",Key.Down,ModifierKeys.Alt,false);
        Check(Current(editor).Marks.SequenceEqual(middle.Marks),"Alt+Down moves across the locked stroke in the other direction");
        Call(editor,"HandleKey",Key.Z,ModifierKeys.Control,false);
        Check(Current(editor)==top,"undo returns to the top layer");
        Call(editor,"HandleKey",Key.Z,ModifierKeys.Control,false);
        Call(editor,"Tint",2);
        var branched=Current(editor);
        Call(editor,"HandleKey",Key.Z,ModifierKeys.Control|ModifierKeys.Shift,false);
        Call(editor,"HandleKey",Key.Y,ModifierKeys.Control,false);
        Check(branched!=middle && Current(editor)==branched,"new edit clears the redo branch");

        Call(editor,"Mode",2);
        Call(editor,"TextAt",new Point(26,18));
        Field<TextBox>(editor,"entry").Text="Тест";
        Check(!(bool)Call(editor,"HandleKey",Key.Z,ModifierKeys.Control|ModifierKeys.Shift,false),
            "caption keeps its native text redo shortcut");
        Call(editor,"CommitText");
        var caption=Current(editor).Marks.Last();
        var point=new Point(caption.Bounds.Left+caption.Bounds.Width/2,caption.Bounds.Top+caption.Bounds.Height/2);
        Stroke(editor,point,delegate{return true;},true);
        Check(Field<TextBox>(editor,"entry")!=null && Current(editor).Marks.Contains(mask),
            "caption above a mask reopens without removing that mask");
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
        Check(Current(editor).Marks.Last()==caption && Current(editor).Marks.Contains(mask),"Escape preserves caption and mask");
        var edge=caption.Bounds.BottomRight;
        var fontSize=MarkField<double>(caption,"Size");
        Drag(editor,edge,edge+new Vector(4,3));
        Check(MarkField<double>(Current(editor).Marks.Last(),"Size")>fontSize &&
            Current(editor).Marks.Contains(mask),"caption corner resizes a caption above a mask");
        Console.WriteLine("PASS five shape varieties, fill and Shift, live layer list, crop indices, reorder, copy, PNG and redo branching");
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
        Call(editor,"Tint",11);
        caption=(DrawingGroup)Current(editor).Marks.Single();
        Check(((GeometryDrawing)caption.Children[1]).Brush==Brushes.Black,"light caption backgrounds use dark lettering");
        Call(editor,"History",false);
        Check((bool)Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false) &&
            Field<TextBox>(editor,"entry").Text=="Первая\nLine","Enter opens original multiline text");
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,true);
        Check(Field<TextBox>(editor,"entry")!=null && PictureDrawing(editor,"TextTarget")==original,"held Enter leaves one live text entry");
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
        Check(Field<TextBox>(editor,"entry")!=null && Field<FrameworkElement>(editor,"entryLayers")!=null,
            "partly covered caption can be edited below the cover");
        Call(editor,"HandleKey",Key.Escape,ModifierKeys.None,false);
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
        var overlay=Field<FrameworkElement>(editor,"entryLayers");
        Check(input!=null && input.Text=="Первая\nLine" && overlay!=null && !overlay.IsHitTestVisible &&
            stage.Children.IndexOf(overlay)>stage.Children.IndexOf(input),"double click reopens caption with black areas above the editable text");
        input.Text="Новый\nText";
        Call(editor,"HandleKey",Key.Enter,ModifierKeys.None,false);
        var edited=Current(editor).Marks[0];
        Check(MarkField<string>(edited,"Text")=="Новый\nText" && Current(editor).Marks[1]==cover &&
            Field<FrameworkElement>(editor,"entryLayers")==null,"committing text preserves order and removes the UI-only overlay");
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
        action=Ui.T(action);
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
            labels.Contains(Ui.T("Снимок скопирован в буфер")),"PNG failure reports successful clipboard and stays available");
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
        Check(Math.Abs(laptop.Height-laptop.Width*9/16)<.00001 &&
            Math.Abs(portrait.Width-portrait.Height*9/16)<.00001,"visible card follows the original image aspect ratio");
        foreach(var work in new[]{new Size(1024,536),new Size(720,1212),new Size(1536,816),new Size(2560,1392)}){
            foreach(var pixels in new[]{new Size(1,1),new Size(3840,1),new Size(1,3840),new Size(1024,2048)}){
                var size=Shots.ThumbSize(work.Width,work.Height,(int)pixels.Width,(int)pixels.Height);
                Check(size.Width>=48 && size.Height>=48 &&
                    size.Width+44<=work.Width && size.Height+8+40<=work.Height,"even extreme thumbnails have a usable short side");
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
        string message=Ui.T("Для записи звука нужны компоненты мультимедиа Windows. Выключите звук или откройте «Настройки → Запись видео».");
        string previousTheme=Shots.Theme;
        try{
            foreach(string theme in new[]{"light","dark"}){
                Shots.Theme=theme;
                var popup=(Border)status.Invoke(null,new object[]{"ScreenPick",message});
                var ink=((TextBlock)popup.Child).Foreground;
                Check(SystemParameters.HighContrast?ink==SystemColors.WindowTextBrush && popup.Background==SystemColors.WindowBrush:
                    (((SolidColorBrush)popup.Background).Color.R>((SolidColorBrush)ink).Color.R)==(theme=="light"),
                    "status follows readable foreground and paper in "+theme);
            }
        }finally{Shots.Theme=previousTheme;}
        var body=(Border)status.Invoke(null,new object[]{Ui.T("Запись недоступна"),message});
        var text=(TextBlock)body.Child;
        Check(text.TextWrapping==TextWrapping.Wrap && body.DesiredSize.Height>68,"recording help wraps beyond two lines");
        string path=new string('a',1024)+".mp4";
        body=(Border)status.Invoke(null,new object[]{Ui.T("Видео сохранено"),path});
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
    static void ThumbnailPins(BitmapSource image){
        var sizes=new[]{new Size(48,102),new Size(160,48),new Size(130,95)};
        for(int corner=0;corner<4;corner++){
            bool right=(corner&1)==0,bottom=corner<2;
            var plan=new Shots.ThumbLayout(sizes,corner,false);
            for(int i=0;i<sizes.Length;i++){
                var fold=plan.Folded[i];var spread=plan.Spread[i];var pin=plan.PinAt(spread);
                Check(fold.Size==sizes[0] && fold.X==plan.Folded[0].X+(right?-10:10)*i &&
                    fold.Y==plan.Folded[0].Y+(bottom?-10:10)*i,"real backs offset in both axes "+corner);
                Check(spread.Size==sizes[i] && (right?spread.Right:spread.Left)==0 &&
                    plan.Area.Contains(pin) && (right?spread.Left-pin.Right:pin.Left-spread.Right)==0,
                    "card and its separate pin fit the reserved surface "+corner);
                if(i!=0)Check((bottom?plan.Spread[i-1].Top-spread.Bottom:spread.Top-plan.Spread[i-1].Bottom)==10,
                    "expanded cards use stable physical edge and gap "+corner);
            }
            Check(plan.Folded[0]==plan.Spread[0],"expansion never moves the first shot");
            var pair=new Shots.ThumbLayout(sizes.Take(2).ToArray(),corner,false);
            var target=pair.Spread[1];
            Check(pair.Area.Contains(new Rect(right?target.Right-sizes[0].Width:target.Left,
                bottom?target.Bottom-sizes[0].Height:target.Top,sizes[0].Width,sizes[0].Height)),
                "the old tall crop is not clipped while fading into a wide card "+corner);
        }

        var work=new Rect(0,0,1536,816);
        var monitor=new System.Drawing.Rectangle(0,0,1920,1020);
        var body=new Canvas();
        var window=new Window{Content=body};
        var stack=new Shots.ThumbStack(window,monitor,work,.8,false,0);
        var pixels=new byte[3840*4];
        var wide=BitmapSource.Create(3840,1,96,96,PixelFormats.Bgr32,null,pixels,pixels.Length);
        var tall=BitmapSource.Create(1,3840,96,96,PixelFormats.Bgr32,null,pixels,4);
        wide.Freeze();tall.Freeze();
        var first=new Shots.ThumbCard(new Shots.Shot(tall),400);
        var second=new Shots.ThumbCard(new Shots.Shot(wide),1200);
        var third=new Shots.ThumbCard(new Shots.Shot(image),3600);
        stack.Cards.AddRange(new[]{first,second,third});
        bool animations=Shots.Animate;
        string theme=Shots.Theme;
        try{
            Shots.Theme="light";
            stack.Layout(0);
            Check(body.Background==null && body.Children.OfType<Grid>().Count()==3 &&
                body.Children.OfType<StackPanel>().Single().Visibility==Visibility.Collapsed &&
                first.Face.Width==48 && second.Face.Width==48 &&
                Panel.GetZIndex(first.Face)>Panel.GetZIndex(second.Face),"actual shots retained in one transparent window");
            var overlap=new Point(Canvas.GetLeft(first.Face)+16,Canvas.GetTop(first.Face)+30);
            var edge=new Point(Canvas.GetLeft(second.Face)+4,Canvas.GetTop(second.Face)+30);
            Check(stack.FaceAt(overlap)==first.Face && stack.FaceAt(edge)==second.Face,
                "an exposed edge resolves to the real shot behind the front card");
            first.Face.Opacity=.08;
            Check(stack.FaceAt(overlap)==second.Face,"an incoming face cannot steal the still-visible shot's press");
            first.Face.Opacity=1;
            var rim=(Border)first.Face.Children[first.Face.Children.Count-1];
            Check(Math.Abs(rim.BorderThickness.Left-.8)<.0001 && rim.CornerRadius.TopLeft==8 &&
                (SystemParameters.HighContrast?rim.BorderBrush==SystemColors.WindowTextBrush:
                    ((SolidColorBrush)rim.BorderBrush).Color==Color.FromArgb(51,27,34,43)),
                "one physical pixel, neutral light rim and high contrast");
            Shots.Theme="dark";
            if(!SystemParameters.HighContrast)Check(((SolidColorBrush)rim.BorderBrush).Color==Color.FromArgb(77,255,255,255),
                "dark rim follows the theme");
            var art=(ImageBrush)second.Face.Children.OfType<Border>().Single(b=>b.Background is ImageBrush).Background;
            Check(ReferenceEquals(art.ImageSource,wide) && art.Stretch==Stretch.UniformToFill && second.Shot.Image.PixelWidth==3840,
                "cropping applies only to the visible preview");
            stack.Expanded=true;
            if(Shots.MotionAllowed){
                // Use reflow clocks to exercise the real transfer without showing a test window.
                stack.Forget(third);
                stack.Layout(175,null,true);
                var layer=second.Ghost;
                var slide=second.Face.RenderTransform;
                stack.Cards.Add(third);
                stack.Layout(150,null,true);
                Check(layer!=null && second.Ghost==layer && body.Children.Contains(layer) &&
                    slide==second.Face.RenderTransform && !slide.Value.IsIdentity,
                    "the third card preserves the second card's moving cross-fade");
            }
            stack.Layout(175);
            Check(Panel.GetZIndex(first.Face)>Panel.GetZIndex(second.Face),
                "an expanding rear card cannot steal a press from the anchor");
            Check(second.Face.Width>second.Face.Height && first.Face.Width<first.Face.Height &&
                stack.Group(second).SequenceEqual(new[]{second.Shot,third.Shot,first.Shot}),
                "expanded proportions and clicked image first when opening");
            Check(!body.Children.OfType<Border>().Any() && body.Background==null,
                "expanded gaps add no hit-test surfaces");
            Func<Point> cornerPosition=()=>new Point(Math.Round(window.Left/.8)*.8+Canvas.GetLeft(first.Face),
                Math.Round(window.Top/.8)*.8+Canvas.GetTop(first.Face));
            var anchored=cornerPosition();
            stack.Cards.RemoveRange(1,2);
            stack.Layout(0);
            Check((cornerPosition()-anchored).Length<.001,"shrinking at 125% DPI keeps the corner shot on the same pixel");
            stack.Cards.AddRange(new[]{second,third});
            stack.Layout(0);
            Shots.Animate=false;
            Check(stack.Cards.All(c=>c.Ghost==null && c.Face.RenderTransform.Value.IsIdentity),
                "reduced motion settles every card");

            stack.Rendered=true;
            stack.Account(1000);
            stack.Account(1175);
            Check(first.Remaining==225 && second.Remaining==1025 && third.Remaining==3425,
                "separate deadlines start together only on the first display");
            stack.TogglePin(first);
            Check(stack.Group(second).SequenceEqual(new[]{second.Shot,third.Shot}) &&
                stack.Group(first).SequenceEqual(new[]{first.Shot,third.Shot,second.Shot}),
                "a retained pin never shares an editable file with a sibling tab, direct click opens it first");
            stack.Ticking=false;
            stack.Account(2000);stack.Account(2300);
            Check(first.Remaining==225 && second.Remaining==725 && third.Remaining==3125,
                "pin retains remaining time while other cards count down");
            stack.TogglePin(second);
            stack.Ticking=false;
            stack.Account(3000);stack.Account(3250);
            Check(first.Remaining==-25 && second.Remaining==725 && third.Remaining==2875,
                "moving the pin returns the former card to its prior deadline");
            stack.Expire();
            Check(stack.Cards.SequenceEqual(new[]{second,third}) && ReferenceEquals(second.Shot.Image,wide),
                "oldest expires alone and does not disturb the pinned capture");
            stack.OnlyPin=true;
            stack.Layout(0);
            Check(body.Children.OfType<Grid>().Single().Tag==second && stack.Group(second).SequenceEqual(new[]{second.Shot}),
                "a restored stack displays and opens only the current pin");
            stack.OnlyPin=false;
            stack.FinishDrop(second,stack.Revision,DragDropEffects.None);
            stack.FinishDrop(second,stack.Revision-1,DragDropEffects.Copy);
            Check(stack.Cards.SequenceEqual(new[]{second,third}),"cancelled and superseded drops retain both shots");
            stack.TogglePin(second);
            stack.FinishDrop(second,stack.Revision,DragDropEffects.Copy);
            Check(stack.Cards.SequenceEqual(new[]{third}),"an accepted drop removes only its source");
            stack.TogglePin(third);
            var moved=new Shots.ThumbCard(new Shots.Shot(wide),3600);
            stack.Cards.Add(moved);
            stack.Ticking=false;
            var remoteWindow=new Window{Content=new Canvas()};
            try{
                var remote=new Shots.ThumbStack(remoteWindow,new System.Drawing.Rectangle(1920,0,1920,1020),
                    new Rect(1536,0,1536,816),.8,false,0);
                stack.MoveUnpinnedTo(remote);
                Check(stack.Cards.SequenceEqual(new[]{third}) && remote.Cards.SequenceEqual(new[]{moved}) &&
                    moved.Remaining==moved.Duration && remote.Expanded,
                    "display switch carries the original unpinned shot and leaves the pin on its monitor");
            }finally{remoteWindow.Close();}
        }finally{
            window.Close();Shots.Theme=theme;Shots.Animate=animations;
        }

        var silent=new Window{Content=new Canvas()};
        try{
            var quiet=new Shots.ThumbStack(silent,monitor,work,.8,true,0);
            quiet.Cards.Add(new Shots.ThumbCard(new Shots.Shot(image),200));
            quiet.Layout(0);
            Check(!quiet.Window.IsHitTestVisible && quiet.Body.Children.OfType<Grid>().Count()==1 &&
                quiet.Body.Children.OfType<StackPanel>().Count()==0,"quiet preview has no input or pin");
        }finally{silent.Close();}
        Shots.RestorePinned();Shots.RestorePinned();
        Check(!Shots.PopupVisible,"isolated surfaces leave no visible state");
        Console.WriteLine("PASS four corners, real frames, neutral rim, extreme crops, independent deadlines, pin transfer, quiet and drop lifecycle");

        var surface=new Window{Content=new Canvas()};
        try{
            var motion=new Shots.ThumbStack(surface,monitor,work,.8,false,0){Expanded=true};
            var bottom=new Shots.ThumbCard(new Shots.Shot(image),1200);
            var middle=new Shots.ThumbCard(new Shots.Shot(image),1200);
            var top=new Shots.ThumbCard(new Shots.Shot(image),1200);
            motion.Cards.AddRange(new[]{bottom,middle,top});
            motion.Layout(0);
            var bounds=new Rect(surface.Left,surface.Top,surface.Width,surface.Height);
            Func<Shots.ThumbCard,double> screenY=c=>surface.Top+Canvas.GetTop(c.Face)+c.Face.RenderTransform.Value.OffsetY;
            var pinnedY=screenY(bottom);
            var wpfPin=motion.Body.Children.OfType<StackPanel>().Single();
            var button=wpfPin.Children.OfType<Button>().Single();
            wpfPin.Visibility=Visibility.Visible;
            button.ApplyTemplate();
            var clip=(Border)VisualTreeHelper.GetChild(button,0);
            var chrome=(Border)button.Content;
            motion.AnimatePin(true,true);
            Check(clip.ClipToBounds && clip.Background!=null && button.RenderTransform.Value.IsIdentity &&
                chrome.RenderTransform.Value.OffsetX==32 && chrome.Opacity==0,
                "right pin moves inside a clipped stationary click target");
            motion.AnimatePin(false,true);
            Check(chrome.RenderTransform.Value.OffsetX==-32 && chrome.Opacity==0,
                "left pin and consecutive entries replay the independent slide and fade");
            motion.AnimatePin(false,false);
            Check(chrome.RenderTransform.Value.IsIdentity && chrome.Opacity==1,"reduced motion shows the pin immediately");

            // This window is never shown, so simulate the hovered card without moving the mouse.
            var hovered=typeof(Shots.ThumbStack).GetField("hover",Private);
            hovered.SetValue(motion,bottom);
            var pinMark=(System.Windows.Shapes.Path)chrome.Child;
            motion.TogglePin(bottom);
            Check(pinMark.Data==ScreenPick.Tabler.PinFilled && pinMark.Fill!=null && pinMark.Stroke==null,
                "pinning switches to the filled glyph without a second outline");
            motion.TogglePin(bottom);
            Check(pinMark.Data==ScreenPick.Tabler.Pin && pinMark.Fill==null && pinMark.Stroke!=null,
                "unpinning restores the outline");
            hovered.SetValue(motion,null);
            wpfPin.Visibility=Visibility.Collapsed;
            motion.TogglePin(bottom);
            motion.BeginExit(middle,true);
            Check(middle.ExitDelay.Timeline.Duration.TimeSpan.TotalMilliseconds==80 &&
                middle.ExitFade.Timeline.Duration.TimeSpan.TotalMilliseconds==180 &&
                middle.CanPick && motion.Group(top).Contains(middle.Shot),"timeout starts with a reversible 180 ms fade");
            motion.RestoreFading(middle);
            Check(middle.CanPick && !middle.Expiring && middle.ExitDelay==null && middle.ExitFade==null &&
                middle.Remaining==Math.Min(650,middle.Duration),
                "hover cancels pending timeout and its reflow");
            int dragRevision=motion.Revision;
            motion.BeginExit(middle,false);
            Check(!middle.CanPick && !middle.Face.IsHitTestVisible && !motion.Group(top).Contains(middle.Shot),
                "manual exit immediately removes the fading shot from input and the editor group");
            if(Shots.MotionAllowed){
                var oldY=screenY(top);
                middle.ExitDelay.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(80),
                    System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
                Check(middle.ExitDelay==null && Math.Abs(screenY(top)-oldY)<.001 &&
                    Math.Abs(top.Face.RenderTransform.Value.OffsetY)>1 && Math.Abs(screenY(bottom)-pinnedY)<.001,
                    "delayed reflow starts from the same screen pixel and keeps the pinned anchor fixed");
                middle.ExitFade.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(180),
                    System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
                Check(!motion.Cards.Contains(middle) && Math.Abs(top.Face.RenderTransform.Value.OffsetY)>1 &&
                    Math.Abs(screenY(bottom)-pinnedY)<.001,"fade completion leaves the ongoing reflow intact");
                var inFlight=screenY(top);
                motion.BeginExit(top,true);
                top.ExitDelay.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(80),
                    System.Windows.Media.Animation.TimeSeekOrigin.BeginTime);
                Check(Math.Abs(screenY(top)-inFlight)<.001 && Math.Abs(screenY(bottom)-pinnedY)<.001,
                    "a second timeout keeps the displayed positions when it interrupts a reflow");
                motion.FinishDrop(top,dragRevision,DragDropEffects.Copy);
                Check(motion.Cards.SequenceEqual(new[]{bottom}) && top.ExitDelay==null && top.ExitFade==null,
                    "neighboring departures cannot invalidate a successful drop");
                var fading=new Shots.ThumbCard(new Shots.Shot(image),1200);
                motion.Cards.Add(fading);
                motion.Layout(0);
                motion.BeginExit(fading,true);
                motion.Prune();
                motion.Layout(0);
                Check(motion.Cards.SequenceEqual(new[]{bottom}) && fading.ExitDelay==null && fading.ExitFade==null &&
                    Math.Abs(screenY(bottom)-pinnedY)<.001,"pruning stops both clocks and keeps only the pin");
                Check(bounds==new Rect(surface.Left,surface.Top,surface.Width,surface.Height),
                    "a smaller layout keeps the original HWND bounds and DPI origin through the whole series, "+
                    bounds+" vs "+new Rect(surface.Left,surface.Top,surface.Width,surface.Height));
            }
        }finally{surface.Close();}
        Console.WriteLine("PASS clipped pin motion, reversible timeout, committed exit and delayed reflow"
            +(Shots.MotionAllowed?"":" (system motion disabled, reflow clock skipped)"));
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
        var workspace=(Grid)window.FindName("workspace");
        var workBounds=Fits(workspace,root,area,"workspace"+size);
        var rail=(Border)window.FindName("rail");
        var railBounds=Fits(rail,root,workBounds,"tool rail"+size);
        var bar=(StackPanel)window.FindName("tools");
        var fold=Field<Button>(editor,"fold");
        bool compact=Field<bool>(editor,"compact");
        var tools=Fits(bar,root,railBounds,"tools"+size);
        var foldBounds=Fits(fold,root,railBounds,"fold button"+size);
        var viewport=Fits(Field<Canvas>(editor,"viewport"),root,workBounds,"canvas"+size);
        Check(rail.ActualWidth==(compact?56:148) && bar.ActualWidth==(compact?40:132) &&
            bar.Children.Count==7 && tools.Bottom<=foldBounds.Top && railBounds.Right<=viewport.Left,
            "side tools inside the workspace"+size);
        StackFits(bar,"tools"+size);
        var modes=Field<Button[]>(editor,"modes");
        Check(bar.Children.Cast<Button>().SequenceEqual(new[]{modes[0],modes[1],modes[5],modes[2],modes[3],modes[8],modes[4]}),
            "brush, arrow, shapes, text, blur, eraser and crop in visual and keyboard order"+size);
        var firstTool=(Button)bar.Children[0];
        var firstBounds=Fits(firstTool,root,railBounds,"first tool"+size);
        Check(Math.Abs(firstBounds.Left-railBounds.Left-8)<1e-6 && Math.Abs(firstBounds.Top-railBounds.Top-10)<1e-6 &&
            Math.Abs(railBounds.Right-firstBounds.Right-8)<1e-6 && Math.Abs(railBounds.Bottom-foldBounds.Bottom-9)<1e-6 &&
            railBounds.Height==workBounds.Height && railBounds.Left==workBounds.Left,"full-height rail and anchored tools"+size);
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
                ((Border)settings.Parent).Background==null,
                "equal nested insets with and without the tool label"+size);
        }
        var zoomBounds=Fits(zoom,root,footer,"zoom"+size);
        var imageSize=(TextBlock)window.FindName("size");
        Check(properties.Right<=zoomBounds.Left+LayoutTolerance && zoom.Children.Count==2 && zoom.Children[0] is Slider,
            "properties or zoom overlap"+size);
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
            history.Children.OfType<Button>().Count()==3 && actions.Children.OfType<Button>().Count()==6 &&
            Field<Button[]>(editor,"exportButtons").All(b=>((Panel)b.Content).Children.Count==1),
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
                string label=Ui.T("Снимок ")+(i+1);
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
        var root=(FrameworkElement)window.Content;
        var rail=(Border)window.FindName("rail");
        var area=(Grid)window.FindName("photoArea");
        var stage=(Canvas)window.FindName("stage");
        Func<Point> origin=()=>stage.TranslatePoint(new Point(),root);
        var start=origin();
        var aperture=new Rect(viewport.TranslatePoint(new Point(),area),viewport.RenderSize);
        Call(editor,"ToggleRail",true);
        root.UpdateLayout();
        Check(Math.Abs(rail.Clip.Bounds.Width-56)<.001 && (origin()-start).Length<.001 &&
            !viewport.ClipToBounds && area.Clip.Bounds==aperture,
            "before the first animation tick the old rail, zoom and viewport are still on screen");
        Call(editor,"FinishToolMotion");
        Layout(editor,960,740);
        var wide=origin();
        Call(editor,"ToggleRail",true);
        root.UpdateLayout();
        Check(Math.Abs(rail.Clip.Bounds.Width-148)<.001 && (origin()-wide).Length<.001,
            "closing a zoomed rail starts at the expanded position");
        Call(editor,"ToggleRail",true);
        Layout(editor,960,740);
        Check(rail.Clip==null && area.Clip==null && viewport.ClipToBounds && (origin()-wide).Length<.001,
            "immediate reversal clears the temporary clip without a jump");
        Call(editor,"FoldRail");
        Layout(editor,960,740);
        Check((origin()-start).Length<.001,"opening and closing the rail preserves a zoomed image corner");
        Call(editor,"Mode",3);
        Call(editor,"FootprintAt",focus());
        Call(editor,"ResetView");
        Check(Field<Border>(editor,"footprint").Visibility==Visibility.Collapsed,
            "reset without pointer hover clears a stale brush preview");
        window.Close();
        Console.WriteLine("PASS per-tab pan, rail first frame, reversal, edge alignment and zoom reset");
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
            Call(editor,"Tint",11);
            Drag(editor,new Point(12,12),new Point(95,52));
            Call(editor,"ZoomAt",new Point(180,170),2d);
            var matrix=Field<MatrixTransform>(editor,"viewTransform").Matrix;
            var frame=Current(editor);
            var swatch=(Border)Field<List<Button>>(editor,"swatches")[11].Content;
            var initial=window.Background;
            if(!SystemParameters.HighContrast){
                Shots.Theme="light";
                Layout(editor,1060,740);
                Check(((SolidColorBrush)initial).Color.R<64 && ((SolidColorBrush)window.Background).Color.R>200 &&
                    ((SolidColorBrush)window.Foreground).Color.R<64,"editor light theme");
                Check(menuBody.Background==window.FindResource("EditorBar") &&
                    ((SolidColorBrush)swatch.BorderBrush).Color.R<64,"open menu and white swatch on light background");
                var column=(LinearGradientBrush)((Border)window.FindName("rail")).Background;
                var bar=(LinearGradientBrush)menuBody.Background;
                Check(column.EndPoint==new Point(0,1) && column.GradientStops[0].Color==bar.GradientStops[0].Color &&
                    column.GradientStops[2].Color==bar.GradientStops[2].Color,"full-height capture gradient in the editor");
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
    static void BrushPalette(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image)});
        var dots=Field<List<Button>>(editor,"swatches");
        string[] expected="DD294C FF889B FF7749 FFD35C 018479 5ADEC3 436CE2 77DBF6 8755CE C2A1FF 192439 FFFFFF".Split(' ');
        Check(dots.Count==expected.Length,"six pairs of ink colors");
        var more=Field<Button>(editor,"moreColors");
        var inks=Field<SolidColorBrush[]>(editor,"colors");
        Layout(editor,680,420);
        Call(editor,"Mode",0);
        for(int i=0;i<dots.Count;i++){
            var dot=(Border)((Border)dots[i].Content).Child;
            Check(inks[i].Color.ToString()=="#FF"+expected[i] &&
                dot.Background==inks[i] && AutomationProperties.GetName(dots[i]).Length>0,"ink "+i);
            dots[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Field<int>(editor,"color")==i,"select ink "+i);
        }
        foreach(int kind in new[]{0,12,6,5,13,14,15,1,2}){
            Call(editor,"PickVariant",kind);
            foreach(int width in new[]{680,849,850,879,880,940,1023,1024,1060,680}){
                Layout(editor,width,420);
                var count=dots.Count(b=>b.Visibility==Visibility.Visible);
                Check(count==(more.Visibility==Visibility.Visible?6:12) && dots[11].Visibility==Visibility.Visible,
                    "active white remains available at "+width);
                Check((kind!=0 && kind!=12 && width<1024) || count==12,"full brush palette "+width);
            }
        }
        Call(editor,"Mode",5);
        Drag(editor,new Point(8,8),new Point(98,62));
        foreach(int width in new[]{1024,1023,940,880,850,820,680})Layout(editor,width,420);
        Check(more.Visibility==Visibility.Visible,"more colors with a selected shape");
        for(int i=0;i<inks.Length;i++){
            int next=i%2==0?i+1:i-1;
            var menu=(ContextMenu)Call(editor,"ColorMenu");
            Check(menu.Items.Count==6,"one additional shade per pair");
            var item=(MenuItem)menu.Items[i/2];
            Check((string)item.Header==AutomationProperties.GetName(dots[next]),"partner name "+next);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Layout(editor,680,420);
            Check(MarkField<Brush>(Current(editor).Marks.Single(),"Ink")==inks[next] &&
                dots[next].Visibility==Visibility.Visible && dots[next^1].Visibility==Visibility.Collapsed,"apply shade "+next);
        }
        Call(editor,"History",false);
        Check(dots[11].Visibility==Visibility.Visible,"undo restores compact selection");
        foreach(int shape in new[]{6,13,14,15}){
            Call(editor,"SetVariant",shape);
            foreach(int width in new[]{680,850,880,1023,1024,1060})Layout(editor,width,420);
        }
        Call(editor,"Mode",3);
        Check(more.Visibility==Visibility.Collapsed && dots.All(b=>b.Visibility==Visibility.Collapsed),"no ink on blur");
        Console.WriteLine("PASS 12 Tide shades, compact palette, object color, undo and all editor widths");
    }
    static void MenuToggle(BitmapSource image){
        var editor=new Editor(new[]{new Shots.Shot(image)});
        var window=Field<Window>(editor,"window");
        var rail=Field<Button[]>(editor,"modes")[1];
        var layers=Field<Button>(editor,"objects");
        var style=Field<Button>(editor,"objectStyle");
        foreach(var button in new[]{style,rail,Field<Button>(editor,"moreColors")}){
            var key=button==rail?MouseButton.Right:MouseButton.Left;
            var menu=(ContextMenu)Call(editor,"Choices",button,PlacementMode.Right);
            Action outside=delegate{
                menu.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,42,key){
                    RoutedEvent=Mouse.PreviewMouseDownOutsideCapturedElementEvent});
            };
            Func<Button,int,bool> press=(target,time)=>{
                var e=new MouseButtonEventArgs(Mouse.PrimaryDevice,time,key){
                    RoutedEvent=Mouse.PreviewMouseDownEvent,Source=target};
                window.RaiseEvent(e);
                return e.Handled;
            };
            outside();
            Check(press(button,42),"menu anchor reopened on the dismissing press");
            Check(!press(button,43),"next quick press suppressed");
            outside();
            Check(!press(button==layers?style:layers,42),"other menu anchor suppressed");
            outside();
            Check(!press(button,43),"outside click blocked a later press");
        }
        Console.WriteLine("PASS repeated editor menu press and switching anchors");
        Layout(editor,1060,740);
        var mask=Editor.Frame.Cover(new Rect(24,20,68,45));
        Call(editor,"Add",mask);
        var arrow=Editor.Arrow(new Point(10,40),new Point(105,40),3,Brushes.Red);
        Call(editor,"Add",arrow);
        Call(editor,"Mode",0);
        Call(editor,"OpenObjects");
        var layerPanel=Field<Border>(editor,"layers");
        Layout(editor,680,420);
        Check(layerPanel.MaxHeight==350,"layers leave room below after shrinking the editor");
        Layout(editor,1060,740);
        Check(layerPanel.MaxHeight==430,"layers can grow again after expanding the editor");
        Call(editor,"CloseLayers");
        Func<double,double,Drawing> hit=(x,y)=>(Drawing)Call(editor,"FindObject",new Point(x,y),null,false,true);
        Action<Drawing,string> invoke=(drawing,label)=>{
            var commands=(ContextMenu)Call(editor,"ObjectMenu",drawing,false);
            var item=commands.Items.Cast<MenuItem>().Single(m=>(string)m.Header==Ui.T(label));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        };
        Check(hit(50,40)==arrow && hit(50,27)==mask && hit(115,94)==null,"right click chooses top object with brush active");
        invoke(arrow,"Развернуть стрелку");
        var reversed=Current(editor).Marks.Last();
        Check(MarkField<Point>(reversed,"Start")==new Point(105,40) && hit(50,40)==reversed,
            "context never cycles below the currently selected arrow");
        invoke(reversed,"На слой ниже");
        Check(hit(50,40)==mask,"context cannot reach through a cover");
        invoke(mask,"На слой ниже");
        Check(hit(50,40)==reversed,"moving a cover preserves stacking hit order");
        Call(editor,"Mode",0);
        Drag(editor,new Point(12,40),new Point(98,40));
        Check(hit(50,40)==null && Call(editor,"ObjectMenu",Current(editor).Marks.Last(),false)==null,
            "locked strokes block the context menu of objects below");
        Console.WriteLine("PASS context actions, reversal, layer order, locked strokes and empty space");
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
                        Field<List<Button>>(editor,"swatches").Count(b=>b.Visibility==Visibility.Visible)==
                            (Field<Button>(editor,"moreColors").Visibility==Visibility.Visible?6:12) &&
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
        if(args.Contains("--english")){
            var english=CultureInfo.GetCultureInfo("en-US");
            CultureInfo.DefaultThreadCurrentUICulture=english;
            Thread.CurrentThread.CurrentUICulture=english;
            args=args.Where(arg=>arg!="--english").ToArray();
        }
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var pixels=Enumerable.Repeat((byte)255,120*100*4).ToArray();
        for(int i=3;i<pixels.Length;i+=4)pixels[i]=0;
        var image=BitmapSource.Create(120,100,96,96,PixelFormats.Bgr32,null,pixels,120*4);
        image.Freeze();
        if(args.Length==0 || args.Length==1 && args[0]=="--palette"){
            try{BrushPalette(image);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;return;}
            if(args.Length==1)return;
        }
        if(args.Length==1 && args[0]=="--menu"){
            try{MenuToggle(image);}catch(Exception e){Console.WriteLine(e);Environment.ExitCode=1;}
            return;
        }
        if(args.Length==1 && args[0]=="--popup"){PopupLayout(image);ThumbnailPins(image);return;}
        if(args.Length==1 && args[0]=="--layout"){LayoutTransitions(image);return;}
        if(args.Length==1 && args[0]=="--tab-pan"){TabPanAcrossRail();return;}
        if(args.Length>0){
            var folder=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"ScreenPick-regression-"+Guid.NewGuid().ToString("N"))).FullName;
            try{
                if(args[0]=="--auto"){AutoExports(image,folder);AutoPartial(image);}
                else if(args[0]=="--favorite"){FavoriteToggle(image,folder);CloseAfterSave(image,folder);}
                else if(args[0]=="--retry")RetryRedacted(image,folder);
                else if(args[0]=="--recovery")Recovery(image,folder);
                else if(args[0]=="--editor"){HeldMask(image,folder);ZoomAndText(image);}
                else if(args[0]=="--objects"){EditArrows(image);EditCaptions(image);ToolChoices(image);EditMarks(image);EditBlur();EditCovers(image);}
                else if(args[0]=="--layers"){LayersAndShapes(image,folder);EditBlur();}
                else throw new ArgumentException(args[0]);
            }finally{Directory.Delete(folder,true);}
            return;
        }
        PopupLayout(image);
        ThumbnailPins(image);
        MenuToggle(image);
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
        string favorites=Path.Combine(temp,Ui.Russian?"Избранное":"Favorites");
        string appFolder=Path.Combine(temp,"Geometry Dash");
        string legacy=Path.Combine(temp,"legacy");
        string existing=Path.Combine(legacy,Ui.Russian?"Favorites":"Избранное");
        try {
            Directory.CreateDirectory(existing);
            Check(new Shots.FavoriteCopy(legacy).DirectoryName==existing,"preserve the existing Favorites path after a language change");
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
            Favorite(editor);Favorite(editor,false);Favorite(editor);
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
            foreach(var folder in new[]{favorites,appFolder,existing,legacy}){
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
            FavoriteToggle(image,regressions);
            CloseAfterSave(image,regressions);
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
            LayersAndShapes(image,regressions);
        }finally{Directory.Delete(regressions,true);}
    }
}
#endif
