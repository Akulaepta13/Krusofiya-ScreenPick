using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Shape=System.Windows.Shapes.Path;

namespace ScreenPick {
    public static class EditorAppearance {
        public static readonly DependencyProperty KeepAvailableAppearanceProperty=DependencyProperty.RegisterAttached(
            "KeepAvailableAppearance",typeof(bool),typeof(EditorAppearance),new PropertyMetadata(false));
        public static bool GetKeepAvailableAppearance(DependencyObject button){
            return (bool)button.GetValue(KeepAvailableAppearanceProperty);
        }
        public static void SetKeepAvailableAppearance(DependencyObject button,bool value){
            button.SetValue(KeepAvailableAppearanceProperty,value);
        }
    }
}

internal sealed partial class Editor {
    internal sealed class Frame {
        internal Rect Bounds;
        internal List<Drawing> Marks=new List<Drawing>();
        sealed class BlurCache {
            public Rect Area;
            public Drawing[] Covers;
            public readonly Dictionary<int,ImageBrush> Brushes=new Dictionary<int,ImageBrush>();
        }
        BlurCache blurCache;
        internal Drawing[] BlurCovers {get{return blurCache.Covers;}}
        internal Frame(Rect area){ Bounds=area; }
        internal Frame(Frame old){ Bounds=old.Bounds;Marks=new List<Drawing>(old.Marks);blurCache=old.blurCache; }
        internal static GeometryDrawing Cover(Rect box){
            var ink=new GeometryDrawing(Brushes.Black,null,new RectangleGeometry(box));
            Annotate(ink,new Annotation{Tool=Redact,Start=box.TopLeft,End=box.BottomRight});
            ink.Freeze();
            return ink;
        }
        internal static bool IsCover(Drawing mark){
            var d=mark as GeometryDrawing;
            return d!=null && d.Brush==Brushes.Black && d.Geometry is RectangleGeometry;
        }
        internal bool Covered(Point point){return Marks.Exists(mark=>IsCover(mark) && mark.Bounds.Contains(point));}
        internal bool Covered(Rect box){return Marks.Exists(mark=>IsCover(mark) && mark.Bounds.IntersectsWith(box));}
        internal void Paint(DrawingContext dc,BitmapSource image,Drawing preview=null,int step=1,bool thumbnail=false,
            Drawing replaced=null,Drawing replacement=null,Action<DrawingContext> adorn=null){
            dc.PushTransform(new TranslateTransform(-Bounds.Left,-Bounds.Top));
            dc.DrawImage(image,step>1 || thumbnail?Bounds:new Rect(0,0,image.PixelWidth,image.PixelHeight));
            foreach(var mark in Marks)if(!IsCover(mark)){
                // The blur texture must not retain a copy of a movable annotation.
                if(step>1 && MarkOf(mark)!=null)continue;
                var shown=mark==replaced?replacement:mark;
                if(shown!=null)dc.DrawDrawing(shown);
            }
            if(preview!=null)dc.DrawDrawing(preview);
            // Keep the original area opaque until the replacement is committed.
            if(IsCover(replacement))dc.DrawDrawing(replacement);
            if(adorn!=null)adorn(dc);
            if(!thumbnail)PaintCovers(dc,step);
            dc.Pop();
        }
        internal void PaintCovers(DrawingContext dc,int step=1){
            foreach(var mark in Marks)if(IsCover(mark)){
                if(step==1)dc.DrawDrawing(mark);
                else dc.DrawRectangle(Brushes.Black,null,Rect.Inflate(mark.Bounds,step,step));
            }
        }
        // Absolute mapping keeps the texture aligned to the pixels as the stroke grows.
        internal ImageBrush Blur(BitmapSource image,int step){
            if(blurCache==null || blurCache.Area!=Bounds || !Marks.Where(IsCover).SequenceEqual(blurCache.Covers))
                blurCache=new BlurCache{Area=Bounds,Covers=Marks.Where(IsCover).ToArray()};
            ImageBrush cached;
            if(blurCache.Brushes.TryGetValue(step,out cached))return cached;
            var small=Flatten(image,step);
            int w=small.PixelWidth,h=small.PixelHeight;
            var pixels=new byte[checked(w*h*4)];
            var temp=new byte[pixels.Length];
            if(small.Format!=PixelFormats.Pbgra32)small=new FormatConvertedBitmap(small,PixelFormats.Pbgra32,null,0);
            small.CopyPixels(pixels,4*w,0);
            for(int pass=0;pass<2;pass++){
                Filter(pixels,temp,w,h);
                Filter(temp,pixels,h,w);
            }
            var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,4*w);
            var brush=new ImageBrush(bitmap){ViewportUnits=BrushMappingMode.Absolute,Viewport=Bounds};
            brush.Freeze();
            return blurCache.Brushes[step]=brush;
        }
        static void Filter(byte[] source,byte[] target,int w,int h){
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int i=(y*w+x)*4,j=(x*h+y)*4;
                int a=x==0?i:i-4,b=x==w-1?i:i+4;
                for(int c=0;c<4;c++)target[j+c]=(byte)((source[a+c]+2*source[i+c]+source[b+c]+2)>>2);
            }
        }
        internal BitmapSource Flatten(BitmapSource image,int step=1){
            if(Marks.Count==0 || step>1){
                if(Bounds.Width!=image.PixelWidth || Bounds.Height!=image.PixelHeight)
                    image=new CroppedBitmap(image,new Int32Rect((int)Bounds.X,(int)Bounds.Y,(int)Bounds.Width,(int)Bounds.Height));
                if(step>1)image=new TransformedBitmap(image,new ScaleTransform(1.0/step,1.0/step));
                if(Marks.Count==0 || !Marks.Any(m=>IsCover(m) || MarkOf(m)==null)){image.Freeze();return image;}
            }
            int w=step>1?image.PixelWidth:(int)Bounds.Width,h=step>1?image.PixelHeight:(int)Bounds.Height;
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){
                if(step>1)dc.PushTransform(new ScaleTransform(w/Bounds.Width,h/Bounds.Height));
                Paint(dc,image,null,step);
                if(step>1)dc.Pop();
            }
            var output=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            output.Render(visual);output.Freeze();return output;
        }
    }
    sealed class Annotation {
        public readonly object Id=new object();
        public Point Start,End;
        public Brush Ink;
        public double Size,WrapWidth;
        public string Text;
        public bool Backdrop;
        public int Tool=1,Kind;
        public PathFigureCollection Figures;
        public Drawing[] BlurCovers;
        public Rect PathBounds;
        public bool IsBox {get{return Tool==5 || Tool==6 || Tool==Redact;}}
        public bool IsStroke {get{return Tool==0 || Tool==Marker || Tool==3;}}
        public Rect Handles {get{
            var box=new Rect(Start,End);
            return IsStroke?Rect.Inflate(box,Size/2,Size/2):box;
        }}
        public bool IsText {get{return Text!=null;}}
        public int Variant {get{return Tool==1 && Kind!=0?DoubleArrow+Kind-1:Tool;}}
        public double MaxSize {get{return IsText?256:IsStroke?512:100;}}
        public Annotation Copy(){return (Annotation)MemberwiseClone();}
    }
    static readonly DependencyProperty MarkProperty=DependencyProperty.RegisterAttached("Annotation",typeof(Annotation),typeof(Editor));
    static Annotation MarkOf(Drawing drawing){return drawing==null?null:(Annotation)drawing.GetValue(MarkProperty);}
    static Drawing Annotate(Drawing drawing,Annotation mark){
        if(drawing!=null)drawing.SetValue(MarkProperty,mark);
        return drawing;
    }
    sealed class Document {
        public readonly Shots.Shot Source;
        public Frame Current,Saved,Favorite;
        public FileInfo FavoriteFile;
        public double Zoom=1,FitScale=1;
        public Vector Pan;
        public object Selected;
        public Button Tab;
        public Image Thumbnail;
        public TextBlock TabNumber;
        public FrameworkElement DirtyDot;
        BitmapSource thumbnailBase;
        Rect thumbnailBounds;
        Frame displayed;
        public readonly Stack<Frame> Undo=new Stack<Frame>(),Redo=new Stack<Frame>();
        public Document(Shots.Shot source){
            Source=source;
            Current=Saved=new Frame(new Rect(0,0,source.Image.PixelWidth,source.Image.PixelHeight));
        }
        public void UpdateTab(){
            if(Tab==null)return;
            bool dirty=Saved!=Current;
            DirtyDot.Visibility=dirty?Visibility.Visible:Visibility.Collapsed;
            Tab.ToolTip=AutomationProperties.GetName(Tab)+(dirty?" · Есть правки":"")+"\nCtrl+Tab — следующий снимок";
            AutomationProperties.SetItemStatus(Tab,dirty?"Есть правки":"");
            if(Current==displayed)return;
            var area=Current.Bounds;
            Thumbnail.Source=null;
            if(thumbnailBase==null || thumbnailBounds!=area){
                var crop=Current.Bounds.Width==Source.Image.PixelWidth && Current.Bounds.Height==Source.Image.PixelHeight?
                    Source.Image:new CroppedBitmap(Source.Image,new Int32Rect((int)area.X,(int)area.Y,(int)area.Width,(int)area.Height));
                // For tall captures show the top portion. Bound the intermediate before applying covers.
                double fit=Math.Min(1,Math.Min(38/area.Width,(area.Height>area.Width?152:28)/area.Height));
                var sample=new TransformedBitmap(crop,new ScaleTransform(Math.Max(1,Math.Round(area.Width*fit))/area.Width,
                    Math.Max(1,Math.Round(area.Height*fit))/area.Height));
                var small=new FormatConvertedBitmap(sample,PixelFormats.Pbgra32,null,0);
                int stride=small.PixelWidth*4;
                var pixels=new byte[stride*small.PixelHeight];
                small.CopyPixels(pixels,stride,0);
                thumbnailBase=BitmapSource.Create(small.PixelWidth,small.PixelHeight,96,96,PixelFormats.Pbgra32,null,pixels,stride);
                thumbnailBase.Freeze();
                thumbnailBounds=area;
            }
            var thumbnail=thumbnailBase;
            if(Current.Marks.Count>0){
                int w=thumbnail.PixelWidth,h=thumbnail.PixelHeight;
                double sx=w/area.Width,sy=h/area.Height;
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen()){
                    dc.PushTransform(new ScaleTransform(sx,sy));
                    Current.Paint(dc,thumbnail,thumbnail:true);
                    dc.Pop();
                    // Round outwards so downsampling cannot expose pixels under a cover.
                    foreach(var mark in Current.Marks)if(Frame.IsCover(mark)){
                        var box=Rect.Intersect(mark.Bounds,area);
                        if(box.IsEmpty)continue;
                        box.Offset(-area.X,-area.Y);
                        dc.DrawRectangle(Brushes.Black,null,Pixels(new Rect(box.X*sx,box.Y*sy,box.Width*sx,box.Height*sy),new Rect(0,0,w,h)));
                    }
                }
                var result=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                result.Render(visual);result.Freeze();thumbnail=result;
            }
            Thumbnail.Source=thumbnail.PixelHeight>28?
                new CroppedBitmap(thumbnail,new Int32Rect(0,0,thumbnail.PixelWidth,28)):thumbnail;
            displayed=Current;
        }
    }
    // A changing path on the photo's own visual dirties the entire 4K image on every move.
    sealed class StrokeLayer : FrameworkElement {
        public Drawing Ink;
        public Point Origin;
        protected override void OnRender(DrawingContext dc){
            if(Ink==null)return;
            dc.PushTransform(new TranslateTransform(-Origin.X,-Origin.Y));
            dc.DrawDrawing(Ink);
            dc.Pop();
        }
    }
    sealed class Picture : FrameworkElement {
        public readonly StrokeLayer Live=new StrokeLayer{IsHitTestVisible=false};
        public Document Doc;
        public Drawing Preview,Selection,Replaced,Replacement,Candidate;
        public void PreviewStroke(Drawing drawing){
            Preview=drawing;
            // Keep the original paint order when covers or selection handles sit above the ink.
            if(Live.Ink==null && (Selection!=null || Doc.Current.Marks.Any(Frame.IsCover))){
                InvalidateVisual();
                return;
            }
            Live.Origin=Doc.Current.Bounds.TopLeft;
            Live.Ink=drawing;
            Live.InvalidateVisual();
        }
        readonly Brush selectionInk=new SolidColorBrush(Color.FromRgb(15,129,123));
        public double Scale=1;
        public Rect Crop;
        protected override void OnRender(DrawingContext dc){
            if(Doc==null)return;
            var selected=Candidate??Selection;
            Doc.Current.Paint(dc,Doc.Source.Image,Live.Ink==null?Preview:null,replaced:Replaced,replacement:Replacement,
                adorn:selected==null || Frame.IsCover(selected)?null:(Action<DrawingContext>)DrawSelection);
            var area=Doc.Current.Bounds;
            dc.PushTransform(new TranslateTransform(-area.Left,-area.Top));
            if(Frame.IsCover(selected))DrawSelection(dc);
            if(!Crop.IsEmpty && Crop.Width>0 && Crop.Height>0){
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(162,6,12,23)),null,
                    new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(area),new RectangleGeometry(Crop)));
                dc.DrawRectangle(null,new Pen(Brushes.White,Math.Max(1,area.Width/630)),Crop);
            }
            dc.Pop();
        }
        void DrawSelection(DrawingContext dc){
            var mark=Candidate??(Selection==Replaced?Replacement:Selection);
            if(mark==null || mark.Bounds.IsEmpty)return;
            var data=MarkOf(mark);
            var rim=new Pen(SystemParameters.HighContrast?SystemColors.HighlightBrush:selectionInk,1.4/Scale);
            if(data.IsText || data.IsStroke && data.Figures==null){
                double radius=data.Backdrop?data.Size*.37+3/Scale:2/Scale;
                dc.DrawRoundedRectangle(null,rim,Rect.Inflate(mark.Bounds,3/Scale,3/Scale),radius,radius);
            }else{
                var outer=new Pen(SystemParameters.HighContrast?SystemColors.WindowTextBrush:Brushes.White,1.5/Scale);
                if(data.Tool!=1){
                    var frame=data.Handles;
                    dc.DrawRectangle(null,outer,frame);
                    dc.DrawRectangle(null,rim,frame);
                    Handle(dc,outer,rim,frame.TopRight);
                    Handle(dc,outer,rim,frame.BottomLeft);
                    Handle(dc,outer,rim,frame.TopLeft);
                    Handle(dc,outer,rim,frame.BottomRight);
                }else{
                    Handle(dc,outer,rim,data.Start);
                    Handle(dc,outer,rim,data.End);
                }
            }
        }
        void Handle(DrawingContext dc,Pen outer,Pen rim,Point point){
            double r=3.5/Scale;
            dc.DrawRoundedRectangle(outer.Brush,rim,new Rect(point.X-r,point.Y-r,2*r,2*r),1.6/Scale,1.6/Scale);
        }
    }
    sealed class EntryCovers : FrameworkElement {
        public Frame Frame;
        protected override void OnRender(DrawingContext dc){
            var area=Frame.Bounds;
            dc.PushTransform(new TranslateTransform(-area.X,-area.Y));
            Frame.PaintCovers(dc);
            dc.Pop();
        }
    }
    internal static Rect Pixels(Rect box,Rect area){
        var result=new Rect(new Point(Math.Floor(box.Left),Math.Floor(box.Top)),
            new Point(Math.Ceiling(box.Right),Math.Ceiling(box.Bottom)));
        result.Intersect(area);
        return result;
    }

    const string MenuStyles=@"<ResourceDictionary xmlns:sp='clr-namespace:ScreenPick;assembly=@assembly'
        xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
       <Style x:Key='Choices' TargetType='ContextMenu'>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
         <sp:SmoothBorder Padding='4' Background='{DynamicResource EditorBar}' BorderBrush='{DynamicResource EditorStroke}'
          BorderThickness='1' CornerRadius='11'><ScrollViewer VerticalScrollBarVisibility='Auto'
            HorizontalScrollBarVisibility='Disabled' Focusable='False'><ItemsPresenter/></ScrollViewer></sp:SmoothBorder>
        </ControlTemplate></Setter.Value></Setter>
       </Style>
       <Style x:Key='Choice' TargetType='MenuItem'>
        <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
        <Setter Property='Foreground' Value='{DynamicResource EditorText}'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
         <sp:SmoothBorder x:Name='item' Background='Transparent' Padding='10,8' CornerRadius='6'>
          <DockPanel>
           <Path Width='13' Height='10' Margin='16,0,0,0' DockPanel.Dock='Right' Stretch='Uniform' Data='M1 5L5 9 13 1'
             Stroke='{TemplateBinding Foreground}' StrokeThickness='1.8' x:Name='check' Visibility='Hidden'/>
           <ContentPresenter ContentSource='Icon' Margin='0,0,12,0' VerticalAlignment='Center'/>
           <ContentPresenter ContentSource='Header' VerticalAlignment='Center'/>
          </DockPanel>
         </sp:SmoothBorder>
         <ControlTemplate.Triggers>
          <Trigger Property='IsChecked' Value='True'><Setter TargetName='check' Property='Visibility' Value='Visible'/></Trigger>
          <Trigger Property='IsHighlighted' Value='True'>
           <Setter TargetName='item' Property='Background' Value='{DynamicResource EditorSelected}'/>
           <Setter Property='Foreground' Value='{DynamicResource EditorSelectedText}'/>
          </Trigger>
         </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
       </Style>
    </ResourceDictionary>";
    const string Layout=@"<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:sp='clr-namespace:ScreenPick;assembly=@assembly'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Title='Редактор ScreenPick' Background='{DynamicResource EditorBackground}'
        WindowStyle='None' WindowStartupLocation='CenterScreen' Width='1060' Height='740' MinWidth='680' MinHeight='420'
        FontFamily='Segoe UI' FontSize='13' Foreground='{DynamicResource EditorText}' TextOptions.TextRenderingMode='Grayscale'>
      <Window.Resources>
       <Style x:Key='KeyboardFocus' TargetType='Control'>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Control'>
         <sp:SmoothBorder Visibility='{DynamicResource KeyboardCue}' CornerRadius='7' BorderThickness='2' BorderBrush='{DynamicResource EditorToolAccent}'>
          <sp:SmoothBorder CornerRadius='5' BorderThickness='1' BorderBrush='{DynamicResource EditorBackground}'/>
         </sp:SmoothBorder>
        </ControlTemplate></Setter.Value></Setter>
       </Style>
       <Style TargetType='Button'>
        <Setter Property='FocusVisualStyle' Value='{StaticResource KeyboardFocus}'/>
        <Setter Property='Foreground' Value='{DynamicResource EditorText}'/><Setter Property='Background' Value='Transparent'/>
        <Setter Property='Height' Value='35'/><Setter Property='MinWidth' Value='35'/>
        <Setter Property='HorizontalContentAlignment' Value='Center'/>
        <Setter Property='Padding' Value='7,0'/><Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
         <sp:SmoothBorder x:Name='box' CornerRadius='7' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'
            BorderThickness='1' BorderBrush='Transparent'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></sp:SmoothBorder>
         <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
           <Setter TargetName='box' Property='Background' Value='{DynamicResource EditorHover}'/>
          </Trigger>
          <Trigger Property='Tag' Value='step'>
           <Setter TargetName='box' Property='CornerRadius' Value='6'/>
          </Trigger>
          <Trigger Property='Tag' Value='primary'>
           <Setter TargetName='box' Property='CornerRadius' Value='8'/>
           <Setter TargetName='box' Property='Background' Value='{DynamicResource WaveAction}'/>
           <Setter Property='Foreground' Value='{DynamicResource WaveActionInk}'/>
          </Trigger>
          <MultiTrigger><MultiTrigger.Conditions><Condition Property='Tag' Value='primary'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions>
           <Setter TargetName='box' Property='Opacity' Value='.9'/>
          </MultiTrigger>
          <Trigger Property='Tag' Value='selected'>
           <Setter TargetName='box' Property='Background' Value='{DynamicResource EditorSelected}'/>
           <Setter Property='Foreground' Value='{DynamicResource EditorSelectedText}'/>
          </Trigger>
          <Trigger Property='Tag' Value='current'>
           <Setter TargetName='box' Property='Background' Value='{DynamicResource EditorSelected}'/>
           <Setter Property='Foreground' Value='{DynamicResource EditorSelectedText}'/>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='box' Property='Opacity' Value='.68'/></Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter TargetName='box' Property='Opacity' Value='.4'/></Trigger>
          <MultiTrigger>
           <MultiTrigger.Conditions><Condition Property='IsEnabled' Value='False'/><Condition Property='sp:EditorAppearance.KeepAvailableAppearance' Value='True'/></MultiTrigger.Conditions>
           <Setter TargetName='box' Property='Opacity' Value='1'/>
          </MultiTrigger>
         </ControlTemplate.Triggers>
        </ControlTemplate></Setter.Value></Setter>
       </Style>
      </Window.Resources>
      <Grid Background='{DynamicResource EditorBackground}'>
       <Grid.RowDefinitions><RowDefinition Height='49'/><RowDefinition/><RowDefinition Height='59'/></Grid.RowDefinitions>
       <Border Background='{DynamicResource EditorBar}' BorderBrush='{DynamicResource EditorStroke}' BorderThickness='0,0,0,1'>
        <DockPanel Name='title' Background='Transparent' TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
         <StackPanel Name='actions' Orientation='Horizontal' DockPanel.Dock='Right' Margin='0,0,6,0'/>
         <StackPanel Name='history' Orientation='Horizontal' VerticalAlignment='Center' Margin='12,0,6,0'/>
         <Border Name='strip' HorizontalAlignment='Center' VerticalAlignment='Center'>
          <StackPanel Name='gallery' Orientation='Horizontal' VerticalAlignment='Center'/>
         </Border>
        </DockPanel>
       </Border>
       <DockPanel Grid.Row='1' Name='workspace'>
        <sp:SmoothBorder Name='rail' Background='{DynamicResource EditorTools}' BorderBrush='{DynamicResource EditorRim}' BorderThickness='1'
            CornerRadius='12' Margin='12,0,0,0' Padding='4,3,4,4' Width='48' VerticalAlignment='Center'
            TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
         <StackPanel>
          <Grid>
           <StackPanel Name='tools' KeyboardNavigation.DirectionalNavigation='Cycle'/>
           <Border Name='indicator' IsHitTestVisible='False' HorizontalAlignment='Left' VerticalAlignment='Top'
               Margin='-5,0,0,0' Width='3' Height='17' CornerRadius='1.5' Background='{DynamicResource EditorToolAccent}'>
            <Border.RenderTransform><TranslateTransform/></Border.RenderTransform>
           </Border>
          </Grid>
          <Border Height='1' Margin='7,4' Background='{DynamicResource EditorStroke}'/>
          <StackPanel Name='railFooter'/>
         </StackPanel>
        </sp:SmoothBorder>
        <Canvas Name='fit' Margin='16,12,16,5' ClipToBounds='True' Background='Transparent'>
         <Canvas Name='stage' ClipToBounds='True' Background='{DynamicResource EditorStage}'/>
        </Canvas>
       </DockPanel>
       <Grid Grid.Row='2' Margin='15,0,15,6' TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
        <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/><ColumnDefinition MinWidth='146'/></Grid.ColumnDefinitions>
        <TextBlock Name='size' FontSize='12' TextWrapping='Wrap' VerticalAlignment='Center' Margin='4,0,0,0' Foreground='{DynamicResource EditorMuted}'/>
        <sp:SmoothBorder Name='properties' Grid.Column='1' VerticalAlignment='Center' Background='{DynamicResource EditorTools}' BorderBrush='{DynamicResource EditorRim}'
             BorderThickness='1' CornerRadius='11' Padding='3'>
         <StackPanel Name='settings' Height='35' Orientation='Horizontal' VerticalAlignment='Center'/>
        </sp:SmoothBorder>
        <StackPanel Name='zoomTools' Grid.Column='2' HorizontalAlignment='Right' Orientation='Horizontal' VerticalAlignment='Center'/>
       </Grid>
       <Border Name='message' Grid.Row='1' HorizontalAlignment='Center' VerticalAlignment='Top' CornerRadius='6'
         Margin='12,8' Padding='14,7' MaxWidth='540' IsHitTestVisible='False' Visibility='Collapsed' Background='{DynamicResource EditorBar}'
         BorderBrush='{DynamicResource EditorStroke}' BorderThickness='1'>
        <TextBlock Name='tip' FontSize='13' TextWrapping='Wrap' MaxHeight='54' TextTrimming='CharacterEllipsis'/>
       </Border>
      </Grid></Window>";

    static object ReadMarkup(string markup){return XamlReader.Parse(markup.Replace("@assembly",typeof(Editor).Assembly.GetName().Name));}
    readonly Window window=(Window)ReadMarkup(Layout);
    readonly ResourceDictionary palette=new ResourceDictionary();
    HwndTarget editorTarget;
    bool lightTheme,highContrast;
    readonly Picture picture=new Picture();
    readonly Border footprint=new Border{IsHitTestVisible=false,Visibility=Visibility.Collapsed,
        BorderBrush=Brushes.Black,Opacity=.84,RenderTransform=new TranslateTransform(),
        Child=new Border{BorderBrush=Brushes.White}};
    readonly Document[] docs;
    Document Doc {get{return picture.Doc;}}
    readonly Canvas stage,viewport;
    readonly MatrixTransform viewTransform=new MatrixTransform();
    readonly TranslateTransform railEntry=new TranslateTransform();
    readonly TextBlock tip,zoomLevel,toolSettingsHint;
    readonly Button undo,redo,favorite,thickness,smaller,larger,zoomOut,zoomIn,zoomReset,editLabel,remove,objectStyle,fold,objects,backdrop;
    readonly Border sizeGroup;
    readonly Button[] exportButtons=new Button[4],modes=new Button[6],strengths=new Button[3];
    readonly List<Button> swatches=new List<Button>();
    readonly SolidColorBrush[] colors={new SolidColorBrush(Color.FromRgb(223,49,71)),
        new SolidColorBrush(Color.FromRgb(255,198,57)),new SolidColorBrush(Color.FromRgb(93,200,255)),Brushes.White,
        new SolidColorBrush(Color.FromRgb(41,46,64)),new SolidColorBrush(Color.FromRgb(16,147,139))};
    const int Redact=7,AutoFind=9,DoubleArrow=10,StraightLine=11,Marker=12;
    int tool,color,weight=1,blur=1,arrowKind;
    Point first;
    double strokeWidth;
    Pen stroke;
    PolyLineSegment line;
    List<Point> samples;
    int anchor;
    TextBox entry;
    EntryCovers entryCovers;
    Drawing entryTarget;
    Brush entryInk;
    double entryTop;
    bool busy,closing,drawing,strokeMoved,doubleClick,recoveryHeld,clearingSelection;
    Drawing clickedCover;
    enum ObjectPart { Body, Start, End, TopRight, BottomLeft }
    ObjectPart objectPart;
    CancellationTokenSource detection;
    bool panning;
    Point panStart;
    Vector originalPan;
    T Get<T>(string key) where T:class {return (T)window.FindName(key);}
    static Button ButtonAt(Panel target,string label,object content,Action action){
        var button=new Button{Content=content,ToolTip=label};
        ToolTipService.SetInitialShowDelay(button,290);
        AutomationProperties.SetName(button,label);
        button.Click+=delegate{action();};
        target.Children.Add(button);
        return button;
    }
    static Shape Glyph(Control owner,string path,int size,bool fill=false){
        var glyph=new Shape{Data=Geometry.Parse(path),StrokeThickness=size>14?1.7:1.2,StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,Stretch=Stretch.Uniform,
            Width=size,Height=size,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        glyph.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=owner});
        if(fill)glyph.SetBinding(Shape.FillProperty,new System.Windows.Data.Binding("Foreground"){Source=owner});
        return glyph;
    }
    static Button Icon(Panel panel,string label,string path,Action action,string caption=null,int size=19){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var button=ButtonAt(panel,label,row,action);
        row.Children.Add(Glyph(button,path,size));
        if(caption!=null)row.Children.Add(new TextBlock{Text=caption,Margin=new Thickness(7,0,1,0),VerticalAlignment=VerticalAlignment.Center});
        return button;
    }
    static readonly string[] glyphs={
        "M7 13C9.4 9 14.5 4.6 19 2.4Q22.8 .6 21.4 4.8C19.6 9.7 15.8 14 11 17 M1.7 21.3C4.4 19 1.9 14.6 6.1 13.2C8.8 12.3 11.2 14.4 11 17.1C10.7 20.5 7.3 22.6 1.7 21.3Z",
        "M3 21L20.6 3.4 M9.5 3H19Q21 3 21 5V14.5",
        "M3 7.5V5Q3 3.5 4.5 3.5H19.5Q21 3.5 21 5V7.5 M12 3.5V20.5 M8.5 20.5H15.5",
        "M11 2A10 10 0 0 0 11 22 M7 8V16 M11 6.5v1.5 M11 11.2v1.6 M11 16v1.5 M15 2.5h.1 M15 7.3h.1 M15 12h.1 M15 16.7h.1 M15 21.5h.1 M19 5h.1 M19 9.7h.1 M19 14.3h.1 M19 19h.1 M22 12h.1",
        "M6 2V15.5Q6 18 8.5 18H22 M2 6H15.5Q18 6 18 8.5V22",
        "M6 4H18Q22 4 22 8V16Q22 20 18 20H6Q2 20 2 16V8Q2 4 6 4Z",
        "M2 12A10 8.4 0 1 0 22 12A10 8.4 0 1 0 2 12Z",
        "M3 6H21V18H3Z",
        null,
        "M2 8V5Q2 2 5 2H8 M16 2H19Q22 2 22 5V8 M22 16V19Q22 22 19 22H16 M8 22H5Q2 22 2 19V16 M12 6Q13 11 18 12Q13 13 12 18Q11 13 6 12Q11 11 12 6Z",
        "M3.4 20.6L20.6 3.4 M12 3H19Q21 3 21 5V12 M3 12V19Q3 21 5 21H12",
        "M6 18L18 6 M2 19.5A2.5 2.5 0 1 0 7 19.5A2.5 2.5 0 1 0 2 19.5Z M17 4.5A2.5 2.5 0 1 0 22 4.5A2.5 2.5 0 1 0 17 4.5Z",
        "M6 12L15 3Q16.5 1.5 18 3L21 6Q22.5 7.5 21 9L12 18Z M7.5 13.5L2 20H8L10.5 16.5 M12 22H22"};
    static readonly string[] names={"Кисть","Стрелка","Текст","Размытие","Обрезать","Прямоугольник","Овал",
        "Чёрный прямоугольник",null,"Авто","Двусторонняя стрелка","Линия","Маркер"};
    int shapeKind=5,coverKind=3;
    bool marker,withBackdrop=true;
    int Variant(int group){
        if(group==1)return arrowKind==0?1:arrowKind+DoubleArrow-1;
        if(group==0)return marker?Marker:0;
        if(group==5)return shapeKind;
        if(group==3)return coverKind;
        return group;
    }
    void PickVariant(int kind){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        if(kind==AutoFind){DetectText();return;}
        if(kind==1 || kind==DoubleArrow || kind==StraightLine){
            Doc.Selected=null;
            arrowKind=kind==1?0:kind-DoubleArrow+1;
            Mode(1);
        }else if(kind==0 || kind==Marker){
            marker=kind==Marker;Mode(0);
        }else Mode(kind);
    }
    ContextMenu Choices(Button owner,System.Windows.Controls.Primitives.PlacementMode placement){
        if(!window.Resources.Contains("Choices"))
            window.Resources.MergedDictionaries.Add((ResourceDictionary)ReadMarkup(MenuStyles));
        var menu=new ContextMenu{Style=(Style)window.FindResource("Choices"),PlacementTarget=owner,
            Placement=placement,HorizontalOffset=6,FontFamily=window.FontFamily,FontSize=13,HasDropShadow=false};
        menu.Resources.MergedDictionaries.Add(palette);
        return menu;
    }
    void OpenObjects(){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        var menu=Choices(objects,System.Windows.Controls.Primitives.PlacementMode.Bottom);
        menu.MaxHeight=Math.Min(430,Math.Max(window.MinHeight,window.ActualHeight)-100);
        var frame=Doc.Current;
        var selected=SelectedMark;
        for(int i=frame.Marks.Count-1;i>=0;i--){
            var mark=frame.Marks[i];
            var note=MarkOf(mark);
            if(note==null || !mark.Bounds.IntersectsWith(frame.Bounds))continue;
            string label=(i+1)+"   "+names[note.Variant];
            var item=new MenuItem{Header=label,Style=(Style)window.FindResource("Choice"),MinWidth=206,
                IsChecked=mark==selected,Cursor=Cursors.Hand};
            var glyph=Glyph(item,glyphs[note.Variant],16,note.Tool==Redact);
            if(note.Tool==Redact)glyph.Fill=Brushes.Black;
            if(!highContrast && note.Tool!=Redact && note.Tool!=3){
                // Keep the symbol readable even when the annotation matches the menu background.
                var sample=new Border{Width=11,Height=11,CornerRadius=new CornerRadius(6),Background=note.Ink,
                    Margin=new Thickness(8,0,0,0),BorderThickness=new Thickness(1)};
                sample.SetResourceReference(Border.BorderBrushProperty,"EditorSwatchEdge");
                DockPanel.SetDock(sample,Dock.Right);
                item.Header=new DockPanel{Children={sample,new TextBlock{Text=label}}};
            }
            item.Icon=glyph;
            AutomationProperties.SetName(item,label);
            item.MouseEnter+=delegate{PreviewObject(mark);};
            item.GotKeyboardFocus+=delegate{PreviewObject(mark);};
            item.Click+=delegate{
                if(frame!=Doc.Current || busy || drawing || panning || detection!=null)return;
                if(Frame.IsCover(mark) && !Doc.Source.Pending.IsCompleted){Tell("Дождитесь окончания сохранения и копирования");return;}
                SetSelection(mark);
                var visible=Rect.Intersect(frame.Bounds,mark.Bounds);
                if(Doc.Zoom>1 && !visible.IsEmpty){
                    var center=visible.TopLeft+new Vector(visible.Width/2,visible.Height/2);
                    Doc.Pan+=ViewCenter-viewTransform.Transform(center-new Vector(frame.Bounds.X,frame.Bounds.Y));
                    UpdateView();
                }
                stage.Focus();
            };
            menu.Items.Add(item);
        }
        if(menu.Items.Count==0){Tell("В этой области нет пометок.");return;}
        menu.Opened+=delegate{((MenuItem)menu.Items[0]).Focus();};
        menu.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key!=Key.Home && e.Key!=Key.End)return;
            var item=(MenuItem)menu.Items[e.Key==Key.Home?0:menu.Items.Count-1];
            item.Focus();item.BringIntoView();e.Handled=true;
        };
        menu.Closed+=delegate{PreviewObject(null);};
        menu.IsOpen=true;
    }
    void PreviewObject(Drawing mark){
        if(picture.Candidate==mark)return;
        picture.Candidate=mark;
        picture.InvalidateVisual();
    }
    void OpenVariants(Button owner,int[] variants,bool keyboard=false){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        bool changeSelected=owner==objectStyle;
        var note=changeSelected?MarkOf(SelectedMark):null;
        if(changeSelected && (note==null || note.IsText))return;
        int current=changeSelected?note.Variant:Variant(variants[0]);
        var menu=Choices(owner,changeSelected?System.Windows.Controls.Primitives.PlacementMode.Top:System.Windows.Controls.Primitives.PlacementMode.Right);
        foreach(int variant in variants){
            int k=variant;
            string label=k==3?"Размытие кистью":k==AutoFind?"Авто · Найти и закрыть личные данные":names[k];
            var item=new MenuItem{Header=label,Style=(Style)window.FindResource("Choice"),
                IsChecked=k==current,MinWidth=174,Cursor=Cursors.Hand};
            var glyph=Glyph(item,glyphs[k],16,k==Redact);
            if(k==Redact)glyph.Fill=Brushes.Black;
            item.Icon=glyph;
            AutomationProperties.SetName(item,label);
            item.Click+=delegate{
                if(changeSelected)SetVariant(k);
                else PickVariant(k);
            };
            menu.Items.Add(item);
        }
        if(keyboard)menu.Opened+=delegate{((MenuItem)menu.Items[0]).Focus();};
        menu.IsOpen=true;
    }
    void Rail(int group,params int[] variants){
        var tools=Get<StackPanel>("tools");
        var face=new Grid{Width=36,RenderTransform=railEntry};
        var content=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(5,0,0,0),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        face.Children.Add(content);
        var button=ButtonAt(tools,names[group],face,delegate{
            Mode(group==3?coverKind:group==5?shapeKind:group);
        });
        button.MinWidth=0;button.Padding=new Thickness(0);button.Margin=new Thickness(0,1,0,1);
        content.Children.Add(new Border{Width=23,Height=23});
        content.Children.Add(new TextBlock{FontSize=13,Margin=new Thickness(9,0,0,0),Visibility=Visibility.Collapsed,
            VerticalAlignment=VerticalAlignment.Center});
        modes[group]=button;
        if(variants.Length==0)return;
        var choices=(new[]{group}).Concat(variants).ToArray();
        var corner=Glyph(button,"M3 21H16Q21 21 21 16V3",5);
        corner.HorizontalAlignment=HorizontalAlignment.Right;
        corner.VerticalAlignment=VerticalAlignment.Bottom;
        corner.Margin=new Thickness(0,0,2,1);
        corner.Opacity=SystemParameters.HighContrast?1:.8;
        face.Children.Add(corner);
        button.PreviewMouseRightButtonUp+=delegate(object s,MouseButtonEventArgs e){
            e.Handled=true;OpenVariants(button,choices);
        };
        button.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.GetPosition(button).X<button.ActualWidth-(compact?13:24))return;
            e.Handled=true;OpenVariants(button,choices);
        };
        button.PreviewKeyDown+=delegate(object s,KeyEventArgs e){
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.Apps || key==Key.Right || key==Key.F10 && Keyboard.Modifiers==ModifierKeys.Shift){
                e.Handled=true;OpenVariants(button,choices,true);
            }
        };
    }
    bool compact=true;
    void FoldRail(){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        FinishEntry();
        compact=!compact;
        var rail=Get<Border>("rail");
        rail.Width=compact?48:140;
        string label=compact?"Показать названия инструментов":"Свернуть до значков";
        fold.ToolTip=label;
        AutomationProperties.SetName(fold,label);
        ((Shape)((Panel)fold.Content).Children[0]).Data=Geometry.Parse(compact?ExpandIcon:FoldIcon);
        foreach(var button in modes)if(button!=null){
            var face=(Grid)button.Content;
            face.Width=compact?36:128;
            var row=(StackPanel)face.Children[0];
            var name=(FrameworkElement)row.Children[1];
            Reveal(name,compact?Visibility.Collapsed:Visibility.Visible,MotionEnabled,4,125);
            if(face.Children.Count>1)((Shape)face.Children[1]).Margin=new Thickness(0,0,compact?2:6,1);
        }
    }
    const string FoldIcon="M3 4V20 M20 12H8 M14 6L8 12 14 18",ExpandIcon="M3 4V20 M8 12H20 M14 6L20 12 14 18";
    void LayoutRail(){
        var tools=Get<StackPanel>("tools");
        double available=Get<DockPanel>("workspace").ActualHeight-18-fold.Height;
        double height=Math.Max(0,Math.Min(37,Math.Floor(available/tools.Children.Count)-2));
        foreach(Button button in tools.Children)button.Height=height;
        MoveIndicator(false);
    }
    void ShowTools(){
        for(int i=0;i<modes.Length;i++){
            var button=modes[i];if(button==null)continue;
            int kind=Variant(i);
            bool active=tool==i || i==5 && tool==6 || i==3 && tool==Redact;
            button.Tag=active?"selected":null;
            var face=(Grid)button.Content;
            var row=(StackPanel)face.Children[0];
            var label=(TextBlock)row.Children[1];
            var disk=(Border)row.Children[0];
            label.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            string title=kind==3?"Размыть":kind==5?"Фигуры":kind==7?"Заливка":kind==DoubleArrow?"Двойная":names[kind];
            if(title==label.Text)continue;
            label.Text=title;
            var icon=Glyph(button,glyphs[kind],17,kind==Redact);
            if(kind==Redact && !SystemParameters.HighContrast)icon.Fill=Brushes.Black;
            disk.Child=icon;
            string hint=kind==3?"Размытие, заливка и автопоиск личных данных":names[kind];
            button.ToolTip=hint+(face.Children.Count>1?"\nВарианты · нажмите на уголок, ПКМ или →":"")+
                (kind==3?"\nДля личных данных используйте чёрную заливку.":"");
            AutomationProperties.SetHelpText(button,(string)button.ToolTip);
            AutomationProperties.SetName(button,names[kind]);
        }
        MoveIndicator(MotionEnabled);
    }
    bool MotionEnabled {get{return window.IsVisible && Shots.MotionAllowed &&
        !(InputManager.Current.MostRecentInputDevice is KeyboardDevice);}}
    void MoveIndicator(bool animate){
        var bar=Get<StackPanel>("tools");
        var selected=modes[tool==Redact?3:tool==6?5:tool];
        var indicator=Get<Border>("indicator");
        var offset=(TranslateTransform)indicator.RenderTransform;
        double step=selected.Height+2;
        double top=bar.Children.IndexOf(selected)*step+(step-indicator.Height)/2;
        double from=offset.Y;
        offset.Y=top;
        offset.BeginAnimation(TranslateTransform.YProperty,animate && from!=top && Math.Abs(from-top)<=step*1.5?
            Shots.Arrive(from,top,110):null);
    }
    static void Reveal(FrameworkElement item,Visibility target,bool animate,double x=2,int ms=100){
        if(item.Visibility==target)return;
        item.Visibility=target;
        var content=item is Button?((Button)item).Content as FrameworkElement:item;
        if(content==null)return;
        if(!animate || target!=Visibility.Visible){Settle(content);return;}
        var shift=new TranslateTransform();
        content.RenderTransform=shift;
        shift.BeginAnimation(TranslateTransform.XProperty,Shots.Arrive(x,0,ms));
        content.BeginAnimation(UIElement.OpacityProperty,Shots.Arrive(.85,1,ms));
    }
    static void Settle(FrameworkElement content){
        if(content.RenderTransform is TranslateTransform)content.RenderTransform=Transform.Identity;
        if(content.HasAnimatedProperties)content.BeginAnimation(UIElement.OpacityProperty,null);
    }
    void FinishEntry(){
        if(railEntry.Y==0 && !railEntry.HasAnimatedProperties)return;
        railEntry.BeginAnimation(TranslateTransform.YProperty,null);railEntry.Y=0;
    }
    void FinishToolMotion(){
        FinishEntry();
        MoveIndicator(false);
        foreach(var button in modes)if(button!=null){
            var panel=(StackPanel)((Grid)button.Content).Children[0];
            Settle((FrameworkElement)panel.Children[1]);
        }
        foreach(FrameworkElement item in Get<StackPanel>("settings").Children){
            var content=item is Button?((Button)item).Content as FrameworkElement:item;
            if(content!=null)Settle(content);
        }
    }
    static void Gap(Panel panel){
        var gap=new Border{Width=1,Height=22,Margin=new Thickness(8,0,8,0)};
        gap.SetResourceReference(Border.BackgroundProperty,"EditorSeparator");
        panel.Children.Add(gap);
    }
    static BitmapSource logo;
    static BitmapSource Logo(){
        if(logo!=null)return logo;
        using(var stream=typeof(Editor).Assembly.GetManifestResourceStream("Dove.png")){
            if(stream==null)return null;
            var image=new BitmapImage();
            image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.DecodePixelWidth=48;
            image.StreamSource=stream;
            image.EndInit();image.Freeze();
            return logo=image;
        }
    }
    void RefreshTheme(){
        if(!closing)ApplyTheme(Shots.LightTheme,SystemParameters.HighContrast);
    }
    void SystemThemeChanged(Windows.UI.ViewManagement.UISettings sender,object args){
        window.Dispatcher.BeginInvoke((Action)RefreshTheme);
    }
    void ApplyTheme(bool light,bool high){
        if(palette.Count!=0 && lightTheme==light && highContrast==high && !high)return;
        lightTheme=light;highContrast=high;
        ScreenPick.WavePalette.Apply(window,light,high);
        var converter=new BrushConverter();
        Func<string,string,Brush,Brush> paint=(day,night,system)=>high?system:(Brush)converter.ConvertFromString(light?day:night);
        var ink=SystemColors.WindowTextBrush;
        var paper=SystemColors.WindowBrush;
        palette["EditorBackground"]=paint("#DDE5EE","#0E141F",paper);
        SetEditorBackground();
        palette["EditorText"]=paint("#191B20","#F5F6F8",ink);
        palette["EditorMuted"]=paint("#51555E","#BABEC5",ink);
        palette["EditorStage"]=paint("#DCE4EE","#1F2C40",SystemColors.ControlBrush);
        palette["EditorStroke"]=paint("#C2CEDB","#344059",ink);
        palette["EditorSeparator"]=paint("#402C4053","#3ADEEBFF",ink);
        palette["EditorSwatchEdge"]=paint("#55233446","#4EFFFFFF",ink);
        palette["EditorUnsaved"]=paint("#BE4B18","#FFB18A",ink);
        palette["EditorTools"]=paint("#FBFDFF","#1A2B3B",paper);
        palette["EditorRim"]=paint("#C2CFDC","#34495E",ink);
        palette["EditorHover"]=paint("#DCE6F1","#2A394D",paper);
        palette["EditorSelected"]=paint("#C0E3F6","#21394F",SystemColors.HighlightBrush);
        palette["EditorSelectedText"]=paint("#121922","#FFFFFF",SystemColors.HighlightTextBrush);
        palette["EditorToolAccent"]=paint("#155A78","#9AE9F4",SystemColors.HotTrackBrush);
        if(high)palette["EditorBar"]=paper;
        else{
            var bar=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            var stops=light?new[]{"#CFEAFC","#F0F4FA","#FFDFD0"}:new[]{"#182D42","#191F32","#302536"};
            for(int i=0;i<stops.Length;i++)bar.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(stops[i]),i*.5));
            bar.Freeze();
            palette["EditorBar"]=bar;
        }
        var rail=Get<Border>("rail").Resources;
        rail["EditorSelected"]=window.Resources["ActiveMode"];
        rail["EditorSelectedText"]=high?SystemColors.HighlightTextBrush:Brushes.Black;
        if(Doc!=null){FinishToolMotion();UpdateObjectControls();}
    }
    void SetEditorBackground(){
        if(editorTarget!=null)editorTarget.BackgroundColor=((SolidColorBrush)palette["EditorBackground"]).Color;
    }
    public Editor(Shots.Shot[] group){
        window.Resources.MergedDictionaries.Add(palette);
        RefreshTheme();
        window.SourceInitialized+=delegate{
            var source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            editorTarget=source==null?null:source.CompositionTarget;
            SetEditorBackground();
            Shots.ThemeChanged+=RefreshTheme;
            Shots.SystemPalette.ColorValuesChanged+=SystemThemeChanged;
            Shots.WatchMotion(window,FinishToolMotion);
            RefreshTheme();
        };
        window.Closed+=delegate{
            editorTarget=null;
            Shots.ThemeChanged-=RefreshTheme;
            Shots.SystemPalette.ColorValuesChanged-=SystemThemeChanged;
        };
        ScreenPick.KeyboardCue.Track(window);
        WindowChrome.SetWindowChrome(window,new WindowChrome{CaptionHeight=0,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false});
        docs=group.Select(s=>new Document(s)).ToArray();
        var area=SystemParameters.WorkArea;
        window.Width=Math.Min(window.Width,area.Width*.92);window.Height=Math.Min(window.Height,area.Height*.94);
        var actions=Get<StackPanel>("actions");
        tip=Get<TextBlock>("tip");
        viewport=Get<Canvas>("fit");
        stage=Get<Canvas>("stage");
        stage.RenderTransform=viewTransform;
        stage.Focusable=true;KeyboardNavigation.SetIsTabStop(stage,false);
        picture.IsHitTestVisible=false;
        stage.Children.Add(picture);
        stage.Children.Add(picture.Live);
        stage.Children.Add(footprint);
        var gallery=Get<StackPanel>("gallery");
        if(docs.Length==1)Get<Border>("strip").Visibility=Visibility.Collapsed;
        if(docs.Length>1)for(int i=0;i<docs.Length;i++){
            var doc=docs[i];
            doc.Thumbnail=new Image{Width=38,Height=24,Stretch=Stretch.Uniform};
            var dot=new Border{Width=8,Height=8,CornerRadius=new CornerRadius(4),HorizontalAlignment=HorizontalAlignment.Right,
                VerticalAlignment=VerticalAlignment.Top,BorderThickness=new Thickness(1),Margin=new Thickness(0,-3,-3,0)};
            dot.SetResourceReference(Border.BackgroundProperty,"EditorUnsaved");
            dot.SetResourceReference(Border.BorderBrushProperty,"EditorBackground");
            doc.DirtyDot=dot;
            doc.TabNumber=new TextBlock{Text=(i+1).ToString(),Width=16,FontSize=12,FontWeight=FontWeights.SemiBold,
                HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center};
            var tabBody=new Grid{Children={doc.TabNumber,doc.Thumbnail,dot}};
            doc.Tab=ButtonAt(gallery,"Снимок "+(i+1),tabBody,delegate{Select(doc);});
            doc.Tab.Padding=new Thickness(6,0,6,0);doc.Tab.Margin=new Thickness(1,0,1,0);doc.Tab.Height=36;
            doc.UpdateTab();
        }
        window.Icon=Logo();
        favorite=exportButtons[0]=Icon(actions,"Сохранить копию в «Избранное»","M11 3Q12 1 13 3L15.7 8.3 21.5 9.2Q23.5 9.5 22 11L17.8 15.2 18.7 21Q19 23 17.2 22L12 19.3 6.8 22Q5 23 5.3 21L6.2 15.2 2 11Q.5 9.5 2.5 9.2L8.3 8.3Z",
            delegate{Save(false,true);},null,17);
        var save=exportButtons[2]=Icon(actions,"Сохранить PNG и скопировать (Ctrl+S)","M12 2V15 M6.6 9.7L11.2 14.3Q12 15.1 12.8 14.3L17.4 9.7 M2.5 15V18Q2.5 21.5 6 21.5H18Q21.5 21.5 21.5 18V15",
            delegate{Save(false);},"Сохранить",17);
        var saveAs=exportButtons[3]=Icon(actions,"Сохранить как… и скопировать (Ctrl+Shift+S)","M3 20V6Q3 3 6 3H15L21 9V12 M8 3V10H15V3 M3 20H8 M13 16L18 11Q19 10 20 11L22 13Q23 14 22 15L17 20L11 22Z",delegate{Save(true);},null,16);
        saveAs.MinWidth=32;saveAs.Padding=new Thickness(6,0,6,0);
        save.Padding=new Thickness(7,0,4,0);
        var copy=exportButtons[1]=Icon(actions,"Копировать (Ctrl+C)","M11 8H18.5Q22 8 22 11.5V18.5Q22 22 18.5 22H11Q7.5 22 7.5 18.5V11.5Q7.5 8 11 8Z M3.9 15.8Q2 15 2 12V5.5Q2 2 5.5 2H12.5Q15.5 2 16 4.1",
            Copy,"Копировать",16);
        copy.Margin=new Thickness(8,0,8,0);copy.Padding=new Thickness(13,0,13,0);
        copy.Height=32;copy.FontSize=13;
        copy.FontWeight=FontWeights.SemiBold;
        copy.Tag="primary";
        Gap(actions);
        Icon(actions,"Свернуть","M3 12H21",delegate{window.WindowState=WindowState.Minimized;},null,11);
        const string expandWindow="M5 3H19Q21 3 21 5V19Q21 21 19 21H5Q3 21 3 19V5Q3 3 5 3Z";
        var maximize=Icon(actions,"Развернуть",expandWindow,Maximize,null,11);
        window.StateChanged+=delegate{
            bool full=window.WindowState==WindowState.Maximized;
            ((Shape)((Panel)maximize.Content).Children[0]).Data=Geometry.Parse(full?"M4 7H15Q17 7 17 9V20Q17 22 15 22H4Q2 22 2 20V9Q2 7 4 7Z M7 2H20Q22 2 22 4V17":expandWindow);
            maximize.ToolTip=full?"Восстановить":"Развернуть";
            AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
        };
        Icon(actions,"Закрыть (Esc)","M4 4L20 20 M20 4L4 20",window.Close,null,11);
        Get<DockPanel>("title").MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.ClickCount==2)Maximize();
            else if(e.LeftButton==MouseButtonState.Pressed)window.DragMove();
        };
        var history=Get<StackPanel>("history");
        undo=Icon(history,"Отменить (Ctrl+Z)","M9 3.5L3.4 9.1Q2.5 10 3.4 10.9L9 16.5 M3.2 10H14C23.5 10 23.5 21 14 21H11",delegate{History(false);},null,16);
        redo=Icon(history,"Повторить (Ctrl+Y)","M15 3.5L20.6 9.1Q21.5 10 20.6 10.9L15 16.5 M20.8 10H10C.5 10 .5 21 10 21H13",delegate{History(true);},null,16);
        Gap(history);
        objects=Icon(history,"Наведите на пункт списка, чтобы найти пометку на снимке","M3.1 6.4L10.5 2.8Q12 2.1 13.5 2.8L20.9 6.4Q22.4 7.1 20.9 7.8L13.5 11.4Q12 12.1 10.5 11.4L3.1 7.8Q1.6 7.1 3.1 6.4Z M2.4 12L10.5 16Q12 16.7 13.5 16L21.6 12 M2.4 17L10.5 21Q12 21.7 13.5 21L21.6 17",
            OpenObjects,"Пометки",17);
        AutomationProperties.SetName(objects,"Пометки");
        var more=Glyph(objects,"M3 8L11 16Q12 17 13 16L21 8",10);
        more.Margin=new Thickness(7,0,1,0);
        ((StackPanel)objects.Content).Children.Add(more);
        Rail(1,DoubleArrow,StraightLine);
        Rail(2);
        Rail(0,Marker);
        Rail(5,6);
        Rail(3,Redact,AutoFind);
        Rail(4);
        fold=Icon(Get<StackPanel>("railFooter"),"Показать названия инструментов",ExpandIcon,FoldRail,null,15);
        fold.Padding=new Thickness(9.5,0,0,0);
        fold.HorizontalContentAlignment=HorizontalAlignment.Left;
        fold.Height=30;
        fold.SetResourceReference(Button.ForegroundProperty,"EditorMuted");
        var settings=Get<StackPanel>("settings");
        toolSettingsHint=new TextBlock{FontSize=13,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,10,0)};
        settings.Children.Add(toolSettingsHint);
        var labels=new[]{"Карминовый","Жёлтый","Голубой","Белый","Графитовый","Бирюзовый"};
        for(int i=0;i<colors.Length;i++){
            int k=i;
            var dot=new Border{Width=18,Height=18,Background=colors[k],CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1)};
            dot.SetResourceReference(Border.BorderBrushProperty,"EditorSwatchEdge");
            var ring=new Border{Child=dot,Padding=new Thickness(3),BorderThickness=new Thickness(1.5),CornerRadius=new CornerRadius(14)};
            var swatch=ButtonAt(settings,labels[i],ring,delegate{Tint(k);});
            swatch.MinWidth=31;swatch.Padding=new Thickness(1,0,1,0);
            swatches.Add(swatch);
        }
        var sizes=new StackPanel{Orientation=Orientation.Horizontal};
        sizeGroup=new ScreenPick.SmoothBorder{Child=sizes,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7)};
        sizeGroup.SetResourceReference(Border.BorderBrushProperty,"EditorStroke");
        sizeGroup.SetResourceReference(Border.BackgroundProperty,"EditorBackground");
        settings.Children.Add(sizeGroup);
        smaller=ButtonAt(sizes,"Уменьшить размер",null,delegate{AdjustSize(-1);});
        thickness=ButtonAt(sizes,"Выбрать следующий размер","",delegate{AdjustSize(0);});
        larger=ButtonAt(sizes,"Увеличить размер",null,delegate{AdjustSize(1);});
        foreach(var button in new[]{smaller,thickness,larger}){
            button.MinWidth=button==thickness?52:27;
            button.Tag="step";button.Height=33;button.Padding=new Thickness(2,0,2,0);
            if(button==thickness){button.FontSize=12;continue;}
            var sign=Glyph(button,button==smaller?"M2 6H10":"M2 6H10 M6 2V10",12);
            sign.Stretch=Stretch.None;
            button.Content=sign;
        }
        string[] levels={"Слабо","Средне","Сильно"};
        for(int i=0;i<levels.Length;i++){
            int k=i;
            strengths[i]=ButtonAt(settings,"Размытие · "+levels[i],new TextBlock{Text=levels[i]},delegate{SetBlur(k);});
            strengths[i].Padding=new Thickness(8,0,8,0);
            strengths[i].FontSize=13;
        }
        objectStyle=Icon(settings,"Вид объекта",glyphs[1],delegate{
            var note=MarkOf(SelectedMark);
            if(note!=null)OpenVariants(objectStyle,note.Tool==1?new[]{1,DoubleArrow,StraightLine}:note.IsBox?new[]{5,6}:new[]{0,Marker});
        },null,15);
        var caret=Glyph(objectStyle,"M3 8L11 16Q12 17 13 16L21 8",9);
        caret.Margin=new Thickness(6,0,0,0);
        ((Panel)objectStyle.Content).Children.Add(caret);
        backdrop=Icon(settings,"Фон подписи","M7 2H17Q22 2 22 7V17Q22 22 17 22H7Q2 22 2 17V7Q2 2 7 2Z M7.5 17L11.5 7Q12 6 12.5 7L16.5 17 M9 14H15",ToggleBackdrop,null,18);
        editLabel=Icon(settings,"Изменить подпись (Enter)","M3 21L4.5 15.4 16.4 3.5Q18.4 1.5 20.5 3.5Q22.5 5.6 20.5 7.6L8.6 19.5Z M14.5 5.4L18.6 9.5 M13 21H21",delegate{EditSelectedText();},null,16);
        remove=Icon(settings,"Удалить объект (Delete)","M3 6H21 M8.3 6V4.6Q8.3 2.5 10.5 2.5H13.5Q15.7 2.5 15.7 4.6V6 M5 6L6 18.8Q6.2 21.5 9 21.5H15Q17.8 21.5 18 18.8L19 6 M10 10.5V17 M14 10.5V17",RemoveSelection,null,16);
        ((FrameworkElement)window.Content).SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            double w=e.NewSize.Width;
            Get<TextBlock>("size").Visibility=w<850?Visibility.Collapsed:Visibility.Visible;
            double room=w+(docs.Length==1?150:docs.Length==2?46:0);
            var wide=room>=760?Visibility.Visible:Visibility.Collapsed;
            ((StackPanel)objects.Content).Children[1].Visibility=more.Visibility=wide;
            ((StackPanel)save.Content).Children[1].Visibility=room>=865?Visibility.Visible:Visibility.Collapsed;
            foreach(var doc in docs)if(doc.Tab!=null){
                doc.TabNumber.Visibility=w<960?Visibility.Collapsed:Visibility.Visible;
                doc.Thumbnail.Margin=new Thickness(w<960?0:18,0,0,0);
                doc.Thumbnail.Width=w<760?24:38;
            }
            ShowToolName(w);
        };
        Get<DockPanel>("workspace").SizeChanged+=delegate{LayoutRail();};
        var zoomBar=Get<StackPanel>("zoomTools");
        zoomOut=Icon(zoomBar,"Уменьшить масштаб","M4 12H20",delegate{ZoomAt(ViewCenter,1/1.25);},null,13);
        zoomLevel=new TextBlock{Width=44,FontSize=13,VerticalAlignment=VerticalAlignment.Center,TextAlignment=TextAlignment.Center,
            ToolTip="Масштаб относительно вписанного снимка"};
        zoomBar.Children.Add(zoomLevel);
        zoomIn=Icon(zoomBar,"Увеличить масштаб","M4 12H20 M12 4V20",delegate{ZoomAt(ViewCenter,1.25);},null,13);
        zoomReset=Icon(zoomBar,"Вписать снимок в окно","M9 3H6Q3 3 3 6V9 M15 3H18Q21 3 21 6V9 M9 21H6Q3 21 3 18V15 M15 21H18Q21 21 21 18V15",delegate{ResetView();},null,16);
        foreach(var button in new[]{zoomOut,zoomIn,zoomReset}){
            button.MinWidth=31;button.Padding=new Thickness(5,0,5,0);
        }
        viewport.SizeChanged+=delegate{UpdateView();};
        viewport.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
            if(entry!=null)return;
            ZoomAt(e.GetPosition(viewport),Math.Pow(1.25,e.Delta/120.0));e.Handled=true;
        };
        viewport.PreviewMouseDown+=StartPan;
        viewport.MouseMove+=MovePan;
        viewport.PreviewMouseUp+=delegate(object sender,MouseButtonEventArgs e){
            if(e.ChangedButton==MouseButton.Middle && panning){EndPan(false);e.Handled=true;}
        };
        viewport.LostMouseCapture+=delegate{if(panning && !viewport.IsMouseCaptured)EndPan(true);};
        stage.MouseLeftButtonDown+=Start;
        stage.MouseMove+=Move;
        stage.MouseLeave+=delegate{footprint.Visibility=Visibility.Collapsed;};
        stage.MouseLeftButtonUp+=Finish;
        stage.LostMouseCapture+=delegate{if(drawing && !stage.IsMouseCaptured)Cancel();};
        window.Deactivated+=delegate{if(drawing)Cancel();EndPan(true);clickedCover=null;};
        window.PreviewKeyDown+=Keys;
        window.Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(closing)return;
            if(drawing || panning){Cancel();EndPan(true);e.Cancel=true;return;}
            if(busy){e.Cancel=true;return;}
            if((!CommitText() || docs.Any(d=>d.Saved!=d.Current)) && MessageBox.Show(window,
                "Изменения не сохранены. Закрыть редактор и потерять их?","ScreenPick",
                MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
            if(!e.Cancel){StopDetection();closing=true;}
        };
        picture.Doc=docs[0];
        if(docs[0].Tab!=null)docs[0].Tab.Tag="current";
        stage.Cursor=Cursors.Cross;
        ShowTools();
        Refresh();
        if(Shots.MotionAllowed){
            window.SourceInitialized+=delegate{if(Shots.MotionAllowed)railEntry.Y=3;};
            EventHandler enter=null;
            enter=delegate{
                window.ContentRendered-=enter;
                if(!Shots.MotionAllowed || railEntry.Y==0){FinishEntry();return;}
                var lift=Shots.Arrive(railEntry.Y,0,120);
                lift.FillBehavior=FillBehavior.HoldEnd;
                lift.Completed+=delegate{FinishEntry();};
                railEntry.BeginAnimation(TranslateTransform.YProperty,lift);
            };
            window.ContentRendered+=enter;
        }
        window.PreviewMouseDown+=delegate{FinishEntry();};
    }
    public void Show(){window.Show();window.Activate();}
    internal void Close(){window.Close();}
    void Maximize(){window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    void Tell(string text){
        var hint=ToolHint;
        tip.Text=text;tip.ToolTip=text;
        Get<Border>("message").Visibility=text==hint?Visibility.Collapsed:Visibility.Visible;
        toolSettingsHint.ToolTip=hint;
        var status=Get<TextBlock>("size");
        var area=Doc.Current.Bounds;
        status.Text=tool==3 && Doc.Selected==null?"ПКМ → Заливка":area.Width+" × "+area.Height+" px"+(docs.Length==1 && Doc.Saved!=Doc.Current?"  •":"");
        status.ToolTip=text;
    }
    void Select(Document item){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();
        picture.Doc=item;
        foreach(var doc in docs)if(doc.Tab!=null)doc.Tab.Tag=item==doc?"current":null;
        Refresh();
    }
    void Mode(int index){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        FinishEntry();
        Cancel();tool=index;
        if(!MatchesTool(MarkOf(SelectedMark)))Doc.Selected=null;
        if(tool==5 || tool==6)shapeKind=tool;
        coverKind=tool==Redact?Redact:3;
        ShowTools();
        footprint.Visibility=Visibility.Collapsed;
        stage.Cursor=tool==2?Cursors.IBeam:Cursors.Cross;
        UpdateObjectControls(MotionEnabled);
        Tell(ToolHint);
    }
    string ToolHint {
        get {
            var mark=MarkOf(SelectedMark);
            if(mark!=null){
                if(mark.IsText)return "Дважды щёлкните, чтобы изменить текст.";
                if(mark.Tool==1)return "Потяните за линию или за конец стрелки.";
                if(mark.Tool==Redact)return "При перемещении прежнее место откроется.";
                if(mark.IsStroke && mark.Figures==null)return "Измените диаметр кнопками − и +.";
                return "Потяните за угол, чтобы изменить размер.";
            }
            if(tool==Redact)return "Обведите область. Двойной щелчок снимает заливку.";
            if(tool==3)return "Для личных данных выберите заливку правой кнопкой мыши.";
            if(tool==2)return "Enter завершает ввод. Shift+Enter добавляет строку.";
            if(tool==4)return "Выделите область, которую хотите оставить.";
            return "Щёлкните по пометке, чтобы изменить её. Ctrl + щелчок перебирает пометки.";
        }
    }
    void Tint(int index){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        var selected=SelectedMark;
        if(selected!=null){
            var note=MarkOf(selected).Copy();
            if(note.Tool==3 || note.Tool==Redact)return;
            if(note.Ink==colors[index])return;
            note.Ink=colors[index];
            ReplaceMark(selected,DrawMark(note));
            return;
        }
        color=index;
        UpdateObjectControls();
    }
    bool MatchesTool(Annotation mark){
        return mark!=null && (tool==1 || tool==2) && tool==mark.Tool;
    }
    Drawing SelectedMark {
        get {
            if(Doc.Selected==null)return null;
            return Doc.Current.Marks.Find(drawing=>{
                var mark=MarkOf(drawing);
                return mark!=null && mark.Id==Doc.Selected && drawing.Bounds.IntersectsWith(Doc.Current.Bounds);
            });
        }
    }
    void SetSelection(Drawing selected){
        var mark=MarkOf(selected);
        Doc.Selected=mark==null?null:mark.Id;
        footprint.Visibility=Visibility.Collapsed;
        UpdateObjectControls(MotionEnabled);Tell(ToolHint);
    }
    void AdjustSize(int direction){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        if(SelectedMark!=null){AdjustSelectionSize(direction==0?1:direction);return;}
        weight=direction==0?(weight+1)%3:Math.Max(0,Math.Min(2,weight+direction));
        UpdateObjectControls();
    }
    void ShowToolName(double width){
        bool needsLabel=sizeGroup.Visibility==Visibility.Collapsed;
        toolSettingsHint.Visibility=width<880 && !needsLabel?Visibility.Collapsed:Visibility.Visible;
    }
    void UpdateObjectControls(bool animate=false){
        var selected=SelectedMark;
        picture.Selection=selected;
        picture.InvalidateVisual();
        var note=MarkOf(selected);
        int kind=note==null?Variant(tool):note.Variant;
        bool text=kind==2;
        bool hasInk=kind!=3 && kind!=4 && kind!=Redact;
        toolSettingsHint.Text=kind==3?"Размытие":kind==4?"Выделите область обрезки":
            kind==Redact?(selected==null?"Двойной щелчок снимает заливку":"Перемещение откроет прежнее место"):
            kind==DoubleArrow?"Двойная":kind==5?"Рамка":names[kind];
        Reveal(objectStyle,selected!=null && hasInk && !text?Visibility.Visible:Visibility.Collapsed,animate);
        if(objectStyle.Visibility==Visibility.Visible && !Equals(objectStyle.Tag,kind)){
            objectStyle.Tag=kind;
            ((Shape)((Panel)objectStyle.Content).Children[0]).Data=Geometry.Parse(glyphs[kind]);
            objectStyle.ToolTip="Изменить вид · "+names[kind];
            AutomationProperties.SetName(objectStyle,(string)objectStyle.ToolTip);
        }
        for(int i=0;i<strengths.Length;i++){
            Reveal(strengths[i],kind==3?Visibility.Visible:Visibility.Collapsed,animate);
            strengths[i].Tag=i==(note==null?blur:note.Kind)?"selected":null;
        }
        Reveal(backdrop,text?Visibility.Visible:Visibility.Collapsed,animate);
        bool filled=note==null?withBackdrop:note.Backdrop;
        backdrop.Tag=filled?"selected":null;
        backdrop.ToolTip=filled?"Убрать фон подписи":"Добавить фон подписи";
        AutomationProperties.SetName(backdrop,(string)backdrop.ToolTip);
        Reveal(editLabel,selected!=null && text?Visibility.Visible:Visibility.Collapsed,animate);
        Reveal(remove,selected!=null?Visibility.Visible:Visibility.Collapsed,animate);
        sizeGroup.Visibility=hasInk || kind==3?Visibility.Visible:Visibility.Collapsed;
        // Leave the shared inset untouched at either end of the properties bar.
        sizeGroup.Margin=new Thickness(hasInk?6:0,0,kind==3 || text || selected!=null?6:0,0);
        ShowToolName(((FrameworkElement)window.Content).ActualWidth);
        thickness.ToolTip=text?"Размер подписи":kind==3?"Диаметр размытия":"Толщина линии";
        double size=note!=null?note.Size:text?TextSize:Width;
        smaller.IsEnabled=note==null?weight>0:size>(text?7:1);
        larger.IsEnabled=note==null?weight<2:size<note.MaxSize;
        thickness.Content=Math.Round(size,1)+" px";
        AutomationProperties.SetName(thickness,thickness.ToolTip+" · "+thickness.Content);
        for(int i=0;i<swatches.Count;i++){
            var button=swatches[i];
            Reveal(button,hasInk?Visibility.Visible:Visibility.Collapsed,animate);
            ((Border)button.Content).BorderBrush=(note==null?i==color:note.Ink==colors[i])?
                (highContrast?SystemColors.WindowTextBrush:(Brush)palette["EditorSelectedText"]):Brushes.Transparent;
        }
    }
    void ReplaceMark(Drawing previous,Drawing next){
        int index=Doc.Current.Marks.IndexOf(previous);
        if(index<0 || previous==next || next==null)return;
        next.Freeze();
        var frame=new Frame(Doc.Current);
        frame.Marks[index]=next;
        ApplyEdit(frame,previous);
    }
    void AdjustSelectionSize(int direction){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        if(selected==null)return;
        var note=MarkOf(selected).Copy();
        if(note.Tool==Redact)return;
        double step=note.IsText?2:note.Tool==3 || note.Tool==Marker?Math.Max(2,Math.Round(4*Units)):1;
        double size=Math.Max(note.IsText?7:1,Math.Min(note.MaxSize,note.Size+direction*step));
        if(size==note.Size)return;
        note.Size=size;
        ReplaceFitted(selected,note);
    }
    void ToggleBackdrop(){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        var selected=SelectedMark;
        if(selected==null){
            withBackdrop=!withBackdrop;UpdateObjectControls();return;
        }
        var note=MarkOf(selected).Copy();
        if(!note.IsText)return;
        note.Backdrop=!note.Backdrop;
        ReplaceFitted(selected,note);
    }
    void ReplaceFitted(Drawing selected,Annotation note){
        var next=DrawMark(note);
        if(note.IsText && !Doc.Current.Bounds.Contains(next.Bounds)){
            var area=Doc.Current.Bounds;
            var bounds=next.Bounds;
            if(bounds.Width>area.Width || bounds.Height>area.Height){Tell("Подпись этого размера не помещается.");return;}
            note.Start+=new Vector(Math.Max(area.Left-bounds.Left,Math.Min(0,area.Right-bounds.Right)),
                Math.Max(area.Top-bounds.Top,Math.Min(0,area.Bottom-bounds.Bottom)));
            next=DrawMark(note);
        }
        ReplaceMark(selected,next);
        Tell(ToolHint);
    }
    void SetVariant(int kind){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        var mark=MarkOf(selected);
        if(mark==null || mark.Variant==kind)return;
        var note=mark.Copy();
        if(mark.Tool==1 && (kind==1 || kind==DoubleArrow || kind==StraightLine))
            note.Kind=kind==1?0:kind-DoubleArrow+1;
        else if((mark.Tool==5 || mark.Tool==6) && (kind==5 || kind==6) ||
            (mark.Tool==0 || mark.Tool==Marker) && (kind==0 || kind==Marker))note.Tool=kind;
        else return;
        ReplaceMark(selected,DrawMark(note));
    }
    void SetBlur(int level){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        if(selected==null){blur=level;Mode(3);return;}
        var note=MarkOf(selected).Copy();
        if(note.Tool!=3 || note.Kind==level)return;
        note.Kind=level;
        try{note.Ink=Doc.Current.Blur(Doc.Source.Image,BlurStep(level));}
        catch(Exception ex){Tell("Не удалось размыть область. "+ex.Message);return;}
        note.BlurCovers=Doc.Current.BlurCovers;
        ReplaceMark(selected,DrawMark(note));
    }
    void RemoveSelection(){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        if(selected==null)return;
        var frame=new Frame(Doc.Current);
        frame.Marks.Remove(selected);
        ApplyEdit(frame,selected);
    }
    void Refresh(){
        var area=Doc.Current.Bounds;
        stage.Width=picture.Width=picture.Live.Width=area.Width;
        stage.Height=picture.Height=picture.Live.Height=area.Height;
        UpdateView();
        UpdateObjectControls();
        Doc.UpdateTab();
        bool marked=Doc.Favorite==Doc.Current;
        favorite.Tag=marked?"selected":null;
        favorite.ToolTip=marked?"Копия в «Избранном» · "+Doc.FavoriteFile.Name:"Сохранить копию в «Избранное»";
        UpdateActions();
        Tell(ToolHint);
    }
    void UpdateActions(){
        bool idle=!busy && detection==null;
        bool dragging=drawing || panning;
        foreach(var button in exportButtons)SetAction(button,idle,dragging);
        Get<StackPanel>("tools").IsEnabled=idle;
        SetAction(fold,idle,dragging);
        SetAction(objects,idle && Doc.Current.Marks.Count>0,dragging);
        Get<StackPanel>("settings").IsEnabled=idle;
        Get<StackPanel>("gallery").IsEnabled=idle;
        SetAction(undo,idle && Doc.Undo.Count>0,dragging);
        SetAction(redo,idle && Doc.Redo.Count>0,dragging);
        zoomOut.IsEnabled=zoomReset.IsEnabled=idle && Doc.Zoom>1;
        zoomIn.IsEnabled=idle && Doc.Zoom<8;
        zoomLevel.Text="×"+Doc.Zoom.ToString("0.##",CultureInfo.GetCultureInfo("ru-RU"));
    }
    static void SetAction(Button button,bool available,bool dragging){
        ScreenPick.EditorAppearance.SetKeepAvailableAppearance(button,available && dragging);
        button.IsEnabled=available && !dragging;
    }
    void ApplyEdit(Frame frame,Drawing previous){
        // A blur made over a cover contains black pixels. Rebuild only on commit, never on mouse move.
        if(Frame.IsCover(previous))for(int i=0;i<frame.Marks.Count;i++){
            var source=MarkOf(frame.Marks[i]);
            if(source==null || source.BlurCovers==null || !source.BlurCovers.Contains(previous))continue;
            var note=source.Copy();
            try{note.Ink=frame.Blur(Doc.Source.Image,BlurStep(note.Kind));}
            catch(Exception ex){Tell("Не удалось обновить размытие. "+ex.Message);return;}
            note.BlurCovers=frame.BlurCovers;
            frame.Marks[i]=DrawMark(note);
            frame.Marks[i].Freeze();
        }
        Apply(frame);
    }
    void Apply(Frame frame){
        if(Doc.Current.Bounds!=frame.Bounds){Doc.Zoom=1;Doc.Pan=new Vector();}
        Doc.Undo.Push(Doc.Current);Doc.Current=frame;Doc.Redo.Clear();
        Shots.Remember(Doc.Source,frame);Refresh();
    }
    void Add(Drawing mark){
        mark.Freeze();
        var next=new Frame(Doc.Current);next.Marks.Add(mark);Apply(next);
    }
    void History(bool forward){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();
        var from=forward?Doc.Redo:Doc.Undo;
        if(from.Count==0)return;
        (forward?Doc.Undo:Doc.Redo).Push(Doc.Current);
        var frame=from.Pop();
        if(Doc.Current.Bounds!=frame.Bounds){Doc.Zoom=1;Doc.Pan=new Vector();}
        Doc.Current=frame;
        Shots.Remember(Doc.Source,Doc.Current);
        Refresh();
    }
    void Keys(object sender,KeyEventArgs e){
        FinishToolMotion();
        if(e.Key==Key.Enter && Keyboard.FocusedElement is Button && !drawing && !panning && !busy && !e.IsRepeat)return;
        e.Handled=HandleKey(e.Key,Keyboard.Modifiers,e.IsRepeat);
    }
    bool HandleKey(Key key,ModifierKeys modifiers,bool repeat){
        if(busy)return true;
        bool ctrl=(modifiers&ModifierKeys.Control)!=0;
        // A held key must not export when detection finishes, or close the editor after cancelling it.
        if(repeat && (key==Key.Escape || key==Key.Enter && !modifiers.HasFlag(ModifierKeys.Shift) ||
            ctrl && (key==Key.S || entry==null && (key==Key.C || key==Key.Z || key==Key.Y)) ||
            entry==null && (key==Key.Space || key==Key.Delete)))return true;
        if((drawing || panning) && key!=Key.Escape)return true;
        if(entry==null && detection==null && !(Keyboard.FocusedElement is Button) && (modifiers&~ModifierKeys.Shift)==0 &&
           (key==Key.Left || key==Key.Right || key==Key.Up || key==Key.Down)){
            var mark=SelectedMark;
            if(mark==null)return false;
            var by=new Vector(key==Key.Left?-1:key==Key.Right?1:0,key==Key.Up?-1:key==Key.Down?1:0);
            if(!repeat)ReplaceMark(mark,MoveObject(mark,by*(modifiers==ModifierKeys.Shift?10:1),ObjectPart.Body));
            return true;
        }
        if(detection!=null && key==Key.Escape){StopDetection();return true;}
        if(key==Key.Tab && (modifiers&~ModifierKeys.Shift)==ModifierKeys.Control && entry==null && detection==null && docs.Length>1){
            int step=modifiers.HasFlag(ModifierKeys.Shift)?-1:1;
            if(!repeat){
                Select(docs[(Array.IndexOf(docs,Doc)+step+docs.Length)%docs.Length]);
                stage.Focus();
            }
            return true;
        }
        if(key==Key.Escape){
            if(entry!=null)RemoveText();
            else if(drawing)Cancel();
            else if(panning)EndPan(true);
            else if(SelectedMark!=null){SetSelection(null);Tell(ToolHint);}
            else window.Close();
        } else if(entry!=null && key==Key.Enter && !modifiers.HasFlag(ModifierKeys.Shift))CommitText();
        else if(key==Key.Enter && !ctrl && modifiers==ModifierKeys.None && EditSelectedText())return true;
        else if(entry==null && key==Key.Delete && SelectedMark!=null)RemoveSelection();
        else if(ctrl && key==Key.S)Save(modifiers.HasFlag(ModifierKeys.Shift));
        else if(entry==null && ctrl && key==Key.C)Copy();
        else if(entry==null && ctrl && (key==Key.Z || key==Key.Y))History(key==Key.Y);
        else return false;
        return true;
    }
    Point ViewCenter {get{return new Point(viewport.ActualWidth*.5,viewport.ActualHeight*.5);}}
    void UpdateView(){
        if(Doc==null || viewport.ActualWidth<1 || viewport.ActualHeight<1)return;
        var area=Doc.Current.Bounds;
        double updatedFit=Math.Min(viewport.ActualWidth/area.Width,viewport.ActualHeight/area.Height);
        if(Doc.Zoom>1 && Doc.FitScale!=updatedFit)Doc.Pan*=updatedFit/Doc.FitScale;
        Doc.FitScale=updatedFit;
        double scale=updatedFit*Doc.Zoom;
        var center=ViewCenter;
        double x=center.X-area.Width*scale*.5,y=center.Y-area.Height*scale*.5;
        double limitX=Math.Max(0,-x),limitY=Math.Max(0,-y);
        var pan=Doc.Pan;
        Doc.Pan=new Vector(Math.Max(-limitX,Math.Min(limitX,pan.X)),Math.Max(-limitY,Math.Min(limitY,pan.Y)));
        viewTransform.Matrix=new Matrix(scale,0,0,scale,x+Doc.Pan.X,y+Doc.Pan.Y);
        if(picture.Scale!=scale && thickness!=null && SelectedMark==null)thickness.Content=Math.Round(tool==2?TextSize:Width,1)+" px";
        if(picture.Scale!=scale){picture.Scale=scale;picture.InvalidateVisual();}
    }
    void ZoomAt(Point anchor,double factor){
        if(drawing || panning || busy || detection!=null || viewport.ActualWidth<1 || viewport.ActualHeight<1)return;
        double zoom=Math.Max(1,Math.Min(8,Doc.Zoom*factor));
        double ratio=zoom/Doc.Zoom;
        Doc.Pan=Doc.Pan*ratio+(anchor-ViewCenter)*(1-ratio);
        Doc.Zoom=zoom;
        clickedCover=null;
        footprint.Visibility=Visibility.Collapsed;
        UpdateView();UpdateActions();
    }
    void ResetView(){
        if(drawing || panning || busy || detection!=null)return;
        Doc.Zoom=1;Doc.Pan=new Vector();
        clickedCover=null;
        UpdateView();UpdateActions();
    }
    void StartPan(object sender,MouseButtonEventArgs e){
        if(e.ChangedButton!=MouseButton.Middle || drawing || panning || busy || detection!=null || Doc.Zoom==1)return;
        panStart=e.GetPosition(viewport);originalPan=Doc.Pan;
        if(!viewport.CaptureMouse())return;
        panning=true;viewport.ForceCursor=true;viewport.Cursor=Cursors.SizeAll;
        clickedCover=null;
        footprint.Visibility=Visibility.Collapsed;UpdateActions();e.Handled=true;
    }
    void MovePan(object sender,MouseEventArgs e){
        if(!panning)return;
        Doc.Pan=originalPan+(e.GetPosition(viewport)-panStart);
        UpdateView();
    }
    void EndPan(bool cancel){
        if(!panning)return;
        panning=false;viewport.ForceCursor=false;viewport.Cursor=null;
        if(viewport.IsMouseCaptured)viewport.ReleaseMouseCapture();
        if(cancel){Doc.Pan=originalPan;UpdateView();}
        UpdateActions();
    }
    double Units {get{return Math.Max(.35,Math.Min(6,1/Doc.FitScale));}}
    double Width {get{return Math.Max(1,Units*(tool==3 || tool==0 && marker?(weight==0?14:weight==1?32:64):(weight==0?2:weight==1?5:9)));}}
    static int BlurStep(int strength){return strength==0?4:strength==1?8:15;}
    double TextSize {get{return Math.Max(7,Math.Round(Units*(weight==0?16:weight==1?21:34)));}}
    Point ImagePoint(Point view){
        var inverse=viewTransform.Matrix;
        inverse.Invert();
        var at=inverse.Transform(view);
        var bounds=Doc.Current.Bounds;
        return new Point(Math.Max(0,Math.Min(at.X,bounds.Width))+bounds.Left,
            Math.Max(0,Math.Min(at.Y,bounds.Height))+bounds.Top);
    }
    Point Location(MouseEventArgs e){return ImagePoint(e.GetPosition(viewport));}
    void Start(object sender,MouseButtonEventArgs e){
        if(drawing || panning || busy || detection!=null || entry!=null && entry.IsMouseOver)return;
        if(!CommitText())return;
        if(tool==Redact && !Doc.Source.Pending.IsCompleted){Tell("Дождитесь окончания сохранения и копирования");return;}
        stage.Focus();
        var at=Location(e);
        if(Keyboard.Modifiers==ModifierKeys.Control)BeginObject(at,stage.CaptureMouse,e.ClickCount==2,true);
        else BeginStroke(at,stage.CaptureMouse,e.ClickCount==2);
    }
    void BeginStroke(Point at,Func<bool> capture,bool secondClick){
        FinishEntry();
        first=at;
        strokeWidth=Width;
        clearingSelection=Doc.Selected!=null;
        if((Doc.Selected!=null || tool==1 || tool==2) && BeginObject(at,capture,secondClick,false))return;
        if(tool==2){TextAt(first);return;}
        // CaptureMouse synchronously raises MouseMove. Build the stroke before taking capture.
        if(tool==0 || tool==3){
            Brush ink=colors[color];
            if(tool==0 && marker)ink=new SolidColorBrush(colors[color].Color){Opacity=.42};
            if(tool==3){
                try{ink=Doc.Current.Blur(Doc.Source.Image,BlurStep(blur));}
                catch(Exception ex){Cancel();Tell("Не удалось размыть область. "+ex.Message);return;}
            }
            stroke=RoundPen(ink,strokeWidth);
            picture.PreviewStroke(new GeometryDrawing(ink,null,new EllipseGeometry(first,stroke.Thickness/2,stroke.Thickness/2)));
        }
        CaptureStroke(capture,secondClick);
    }
    void CaptureStroke(Func<bool> capture,bool secondClick){
        drawing=true;strokeMoved=false;doubleClick=secondClick;
        if((tool==Redact || Frame.IsCover(picture.Replaced)) && Doc.Source.Recovery!=null){recoveryHeld=true;Shots.Preparing(Doc.Source,true);}
        if(!capture() || !drawing){Cancel();return;}
        UpdateActions();
        if(stroke==null)picture.InvalidateVisual();
    }
    bool BeginObject(Point at,Func<bool> capture,bool secondClick,bool force){
        ObjectPart part;
        var target=ObjectAt(at,out part,force);
        // A stroke may start on existing ink. Only grab the active object or a matching arrow or caption.
        if(!force && tool!=2 && target!=SelectedMark && !MatchesTool(MarkOf(target)))target=null;
        if(target==null){
            if(Doc.Selected!=null)SetSelection(null);
            return force;
        }
        if(Frame.IsCover(target) && !Doc.Source.Pending.IsCompleted){
            Tell("Дождитесь окончания сохранения и копирования");return true;
        }
        SetSelection(target);
        if(MarkOf(target).IsText && secondClick){EditSelectedText();return true;}
        first=at;picture.Clip=null;
        objectPart=part;
        picture.Replaced=picture.Replacement=target;
        footprint.Visibility=Visibility.Collapsed;
        CaptureStroke(capture,secondClick);
        return true;
    }
    Drawing ObjectAt(Point at,out ObjectPart part,bool force){
        part=ObjectPart.Body;
        double tolerance=(force || tool==1 || tool==2 || Doc.Selected!=null ? 8 : 1.25)/picture.Scale;
        var selected=SelectedMark;
        var data=MarkOf(selected);
        var area=Doc.Current.Bounds;
        var cover=Doc.Current.Marks.FindLast(m=>Frame.IsCover(m) && m.Bounds.Contains(at));
        bool cycle=force && selected!=null;
        if(!cycle && data!=null && !data.IsText && (!data.IsStroke || data.Figures!=null) &&
            (cover==null || cover==selected)){
            var box=data.Handles;
            var points=data.Tool==1?new[]{data.Start,data.End}:new[]{box.TopLeft,box.BottomRight,box.TopRight,box.BottomLeft};
            for(int i=0;i<points.Length;i++){
                var p=points[i];
                double distance=(p-at).Length;
                if(distance>tolerance || !area.Contains(p) || data.Tool!=Redact && Doc.Current.Covered(p))continue;
                part=(ObjectPart)(i+1);
                tolerance=distance;
            }
            if(part!=ObjectPart.Body)return selected;
        }
        if(cover!=null)return cover;
        Drawing nearest=null,inside=null;
        int count=Doc.Current.Marks.Count;
        int top=cycle?Doc.Current.Marks.IndexOf(selected)-1:count-1;
        for(int offset=0;offset<count;offset++){
            var drawing=Doc.Current.Marks[(top-offset+count)%count];
            var note=MarkOf(drawing);
            if(note==null || note.Tool==Redact || !drawing.Bounds.IntersectsWith(area) ||
                !Rect.Inflate(drawing.Bounds,tolerance,tolerance).Contains(at))continue;
            Point closest;
            double distance;
            if(note.IsText){
                var bounds=drawing.Bounds;
                closest=new Point(Math.Max(bounds.Left,Math.Min(bounds.Right,at.X)),Math.Max(bounds.Top,Math.Min(bounds.Bottom,at.Y)));
                distance=(closest-at).Length;
            }else if(note.Tool==1){
                var line=note.End-note.Start;
                double along=Math.Max(0,Math.Min(1,Vector.Multiply(at-note.Start,line)/line.LengthSquared));
                closest=note.Start+line*along;
                if(note.Kind!=2 && ((GeometryDrawing)drawing).Geometry.FillContains(at))return drawing;
                distance=(at-closest).Length-note.Size*.5;
            }else{
                var shape=(GeometryDrawing)drawing;
                if(shape.Pen==null){
                    closest=note.Start;
                    distance=(at-closest).Length-note.Size*.5;
                }else{
                    if(shape.Geometry.StrokeContains(shape.Pen,at))return drawing;
                    if((force || selected==drawing) && inside==null && note.IsBox && shape.Geometry.FillContains(at))inside=drawing;
                    if(nearest==null && shape.Geometry.StrokeContains(RoundPen(Brushes.Black,note.Size+2*tolerance),at))
                        nearest=drawing;
                    continue;
                }
            }
            if(!area.Contains(closest) || Doc.Current.Covered(closest))continue;
            if(distance<=0)return drawing;
            if(distance<tolerance){nearest=drawing;tolerance=distance;}
        }
        return nearest??inside;
    }
    static void ResizeBox(Annotation note,Vector delta,Rect area,ObjectPart part){
        bool left=part==ObjectPart.Start || part==ObjectPart.BottomLeft;
        bool top=part==ObjectPart.Start || part==ObjectPart.TopRight;
        var a=note.Start;
        var b=note.End;
        if(note.IsStroke && (a.X==b.X || a.Y==b.Y)){
            double by=a.X==b.X?(left?-delta.X:delta.X):(top?-delta.Y:delta.Y);
            note.Size=Math.Max(1,Math.Min(note.MaxSize,note.Size+by));
        }
        if(a.X!=b.X){
            if(left)a.X=Math.Min(b.X-1,Math.Max(area.Left,a.X+delta.X));
            else b.X=Math.Max(a.X+1,Math.Min(area.Right,b.X+delta.X));
        }
        if(a.Y!=b.Y){
            if(top)a.Y=Math.Min(b.Y-1,Math.Max(area.Top,a.Y+delta.Y));
            else b.Y=Math.Max(a.Y+1,Math.Min(area.Bottom,b.Y+delta.Y));
        }
        note.Start=a;note.End=b;
    }
    Drawing Dragged(Point p,bool preview){
        var delta=p-first;
        if(Frame.IsCover(picture.Replaced) && delta.Length*picture.Scale<3)return picture.Replaced;
        return MoveObject(picture.Replaced,delta,objectPart,preview);
    }
    Drawing MoveObject(Drawing original,Vector delta,ObjectPart part,bool preview=false){
        if(delta.LengthSquared==0)return original;
        var from=MarkOf(original);
        // Reuse the shape while dragging. Blur samples the destination and covers must remain opaque.
        bool slide=preview && part==ObjectPart.Body && from.Tool!=3 && from.Tool!=Redact;
        var group=slide && picture.Replacement!=original?(DrawingGroup)picture.Replacement:null;
        var note=group==null?from.Copy():MarkOf(group);
        var area=Doc.Current.Bounds;
        if(note.Tool==Redact)delta=new Vector(Math.Round(delta.X),Math.Round(delta.Y));
        if(part!=ObjectPart.Body && note.Tool!=1)ResizeBox(note,delta,area,part);
        else if(part!=ObjectPart.Body){
            var movedPoint=(part==ObjectPart.Start?note.Start:note.End)+delta;
            movedPoint=new Point(Math.Max(area.Left,Math.Min(area.Right,movedPoint.X)),Math.Max(area.Top,Math.Min(area.Bottom,movedPoint.Y)));
            if(part==ObjectPart.Start)note.Start=movedPoint;else note.End=movedPoint;
        }else{
            var bounds=original.Bounds;
            delta.X=Math.Max(Math.Min(0,area.Left-bounds.Left),Math.Min(Math.Max(0,area.Right-bounds.Right),delta.X));
            delta.Y=Math.Max(Math.Min(0,area.Top-bounds.Top),Math.Min(Math.Max(0,area.Bottom-bounds.Bottom),delta.Y));
            note.Start=from.Start+delta;note.End=from.End+delta;
            if(slide){
                if(group==null){
                    group=new DrawingGroup{Transform=new TranslateTransform(),Children={original}};
                    Annotate(group,note);
                }
                var offset=(TranslateTransform)group.Transform;
                offset.X=delta.X;offset.Y=delta.Y;
                return group;
            }
        }
        if(note.Start==from.Start && note.End==from.End && note.Size==from.Size)return original;
        if(!note.IsText)return DrawMark(note)??original;
        var moved=new DrawingGroup{Transform=new TranslateTransform(note.Start.X,note.Start.Y)};
        foreach(var child in ((DrawingGroup)original).Children)moved.Children.Add(child);
        return Annotate(moved,note);
    }
    internal static Drawing Arrow(Point from,Point end,double width,Brush ink){
        return DrawArrow(new Annotation{Start=from,End=end,Size=width,Ink=ink});
    }
    static Drawing DrawArrow(Annotation note){
        var from=note.Start;
        var end=note.End;
        double width=note.Size;
        var v=end-from;
        double length=v.Length;
        if(length<1)return null;
        if(note.Kind==2){
            var pen=new Pen(note.Ink,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            return Annotate(new GeometryDrawing(null,pen,new LineGeometry(from,end)),note);
        }
        v.Normalize();
        var n=new Vector(-v.Y,v.X);
        double head=Math.Min(note.Kind==1?length*.38:length*.56,width*3+7);
        var tip=end-v*head;
        var d=n*(width/2);
        var side=n*Math.Min(length*.29,width*1.42+2);
        var shape=new StreamGeometry();
        using(var dc=shape.Open()){
            if(note.Kind==1){
                var tail=from+v*head;
                dc.BeginFigure(from,true,true);
                dc.PolyLineTo(new[]{tail+side,tail+d,tip+d,tip+side,end,tip-side,tip-d,tail-d,tail-side},true,false);
            }else{
                dc.BeginFigure(from-d,true,true);
                dc.ArcTo(from+d,new Size(width/2,width/2),0,false,SweepDirection.Counterclockwise,true,true);
                dc.PolyLineTo(new[]{tip+d,tip+side,end,tip-side,tip-d},true,false);
            }
        }
        return Annotate(new GeometryDrawing(note.Ink,null,shape),note);
    }
    void Move(object sender,MouseEventArgs e){
        if(!panning && tool==3 && Doc.Selected==null && stage.IsMouseOver){
            double diameter=stroke==null?Width:stroke.Thickness;
            if(footprint.Width!=diameter){
                footprint.Height=footprint.Width=diameter;
                var inside=(Border)footprint.Child;
                inside.CornerRadius=footprint.CornerRadius=new CornerRadius(diameter/2);
                inside.BorderThickness=footprint.BorderThickness=new Thickness(Units);
            }
            var at=Location(e)-Doc.Current.Bounds.TopLeft;
            var offset=(TranslateTransform)footprint.RenderTransform;
            offset.X=at.X-diameter/2;offset.Y=at.Y-diameter/2;
            footprint.Visibility=Visibility.Visible;
        }
        if(drawing && stage.IsMouseCaptured)ExtendStroke(Location(e));
    }
    // Bound the preview error in both screen and image space. Always commit the sampled path.
    bool CanJoin(Point p){
        int count=samples.Count;
        if(count==0 || count-anchor>16)return false;
        var start=anchor<0?first:samples[anchor];
        var edge=p-start;
        double length=edge.LengthSquared;
        if(length==0)return false;
        double tolerance=Math.Min(.5,.25/picture.Scale);
        double limit=tolerance*tolerance*length,previous=0;
        for(int i=anchor+1;i<count;i++){
            var delta=samples[i]-start;
            double along=delta*edge,across=Vector.CrossProduct(delta,edge);
            if(along<previous || along>length || across*across>limit)return false;
            previous=along;
        }
        return true;
    }
    void ExtendStroke(Point p){
        if(!strokeMoved && (tool==Redact?p!=first:(p-first).LengthSquared*picture.Scale*picture.Scale>4))strokeMoved=true;
        if(picture.Replaced!=null){
            picture.Replacement=Dragged(p,true);
            picture.InvalidateVisual();
            return;
        }
        if(stroke!=null){
            var last=line==null?first:line.Points[line.Points.Count-1];
            if((p-last).LengthSquared<.36)return;
            if(line==null){
                line=new PolyLineSegment();
                samples=new List<Point>();anchor=-1;
                var path=new PathGeometry(new[]{new PathFigure(first,new PathSegment[]{line},false)});
                picture.PreviewStroke(new GeometryDrawing(null,stroke,path));
            }
            if(CanJoin(p))line.Points[line.Points.Count-1]=p;
            else {anchor=samples.Count-1;line.Points.Add(p);}
            samples.Add(p);
            return;
        }
        if(tool==1)picture.Preview=DrawArrow(new Annotation{Start=first,End=p,Size=strokeWidth,Ink=colors[color],Kind=arrowKind});
        if(tool==Redact){
            var box=Pixels(new Rect(first,p),Doc.Current.Bounds);
            picture.Preview=strokeMoved && box.Width>0 && box.Height>0?Frame.Cover(box):null;
        }
        if(tool==4)picture.Crop=Pixels(new Rect(first,p),Doc.Current.Bounds);
        if(tool==5 || tool==6){
            var b=new Rect(first,p);
            picture.Preview=b.Width<1 || b.Height<1?null:DrawMark(new Annotation{Tool=tool,Start=b.TopLeft,
                End=b.BottomRight,Size=strokeWidth,Ink=colors[color]});
        }
        picture.InvalidateVisual();
    }
    void Cancel(){
        bool wasDrawing=drawing;drawing=false;clickedCover=null;
        if(picture.Live.Ink!=null)picture.PreviewStroke(null);
        picture.Preview=null;picture.Crop=Rect.Empty;line=null;samples=null;stroke=null;
        picture.Replaced=picture.Replacement=null;
        if(stage.IsMouseCaptured)stage.ReleaseMouseCapture();
        if(recoveryHeld){recoveryHeld=false;Shots.Preparing(Doc.Source,false);}
        if(wasDrawing)UpdateActions();
        picture.InvalidateVisual();
    }
    void Finish(object sender,MouseButtonEventArgs e){
        if(drawing && stage.IsMouseCaptured)FinishStroke(Location(e));
    }
    void FinishStroke(Point p){
        if(picture.Replaced==null)ExtendStroke(p);
        else picture.Replacement=Dragged(p,false);
        var preview=picture.Preview;
        var crop=picture.Crop;
        var ink=stroke==null?null:stroke.Brush as ImageBrush;
        Drawing nextClick=null;
        try {
            if(!strokeMoved && tool!=4 && Doc.Current.Marks.Count!=0 && (p-first).LengthSquared*picture.Scale*picture.Scale<=4){
                ObjectPart part;
                var hit=picture.Replaced??ObjectAt(first,out part,false);
                if(hit!=null){
                    if(Frame.IsCover(hit)){
                        if(!Doc.Source.Pending.IsCompleted){Tell("Дождитесь окончания сохранения и копирования");return;}
                        if(tool==Redact && p==first){
                            if(!doubleClick)nextClick=hit;
                            else if(clickedCover==hit){
                                var next=new Frame(Doc.Current);
                                next.Marks.Remove(hit);ApplyEdit(next,hit);
                                return;
                            }
                        }
                    }
                    if(SelectedMark!=hit)SetSelection(hit);
                    return;
                }
                if(clearingSelection)return;
            }
            if(picture.Replaced!=null){
                ReplaceMark(picture.Replaced,picture.Replacement);
            } else if(tool==4){
                if(!crop.IsEmpty && crop.Width>=2 && crop.Height>=2 && crop!=Doc.Current.Bounds)Apply(new Frame(Doc.Current){Bounds=crop});
            } else if(preview!=null){
                if(stroke!=null){
                    if(line!=null && line.Points.Count!=samples.Count)line.Points=new PointCollection(samples);
                    var path=((GeometryDrawing)preview).Geometry as PathGeometry;
                    var bounds=path==null?new Rect(first,first):path.Bounds;
                    Annotate(preview,new Annotation{Tool=tool==3?3:marker?Marker:0,Kind=tool==3?blur:0,
                        Start=bounds.TopLeft,End=bounds.BottomRight,PathBounds=bounds,Figures=path==null?null:path.Figures,
                        BlurCovers=ink==null?null:Doc.Current.BlurCovers,
                        Ink=(Brush)ink??colors[color],Size=strokeWidth});
                }
                var note=MarkOf(preview);
                Doc.Selected=MatchesTool(note)?note.Id:null;
                Add(preview);
            }
        } finally {Cancel();clickedCover=nextClick;}
    }
    void TextAt(Point at){BeginText(at,null);}
    bool EditSelectedText(){
        if(entry!=null || drawing || panning || busy || detection!=null)return false;
        var selected=SelectedMark;
        var note=MarkOf(selected);
        if(note==null || !note.IsText)return false;
        if(Doc.Current.Covered(selected.Bounds)){
            Tell("Подпись перекрыта. Для правки переместите её в видимую область.");
            return true;
        }
        BeginText(note.Start,selected);
        return true;
    }
    void BeginText(Point at,Drawing target){
        var area=Doc.Current.Bounds;
        var note=MarkOf(target);
        double size=note==null?TextSize:note.Size;
        bool contrast=SystemParameters.HighContrast;
        entryTarget=target;
        entryInk=note==null?colors[color]:note.Ink;
        picture.Replaced=target;
        picture.Replacement=null;
        bool filled=note==null?withBackdrop:note.Backdrop;
        var ink=contrast?SystemColors.WindowTextBrush:filled?CaptionInk(entryInk):entryInk;
        entry=new TextBox{FontSize=size,FontWeight=FontWeights.SemiBold,Foreground=ink,
            FontFamily=window.FontFamily,CaretBrush=ink,SelectionBrush=contrast?SystemColors.HighlightBrush:(Brush)window.Resources["EditorToolAccent"],BorderThickness=new Thickness(0),
            Background=contrast?SystemColors.WindowBrush:filled?entryInk:CaptionInk(entryInk),
            Padding=CaptionInset(size,filled),AcceptsReturn=true};
        double left=Math.Max(0,Math.Min(note==null?area.Width-size*3:area.Width-1,at.X-area.Left));
        entryTop=at.Y-area.Top;
        entry.MaxWidth=note==null?area.Width-left:Math.Min(note.WrapWidth,area.Width-left);
        entry.MaxHeight=area.Height;
        entry.MinWidth=Math.Min(entry.MaxWidth,3*size);
        entry.TextWrapping=TextWrapping.Wrap;
        Canvas.SetLeft(entry,left);
        stage.Children.Add(entry);
        if(Doc.Current.Marks.Exists(Frame.IsCover)){
            entryCovers=new EntryCovers{Frame=Doc.Current,Width=area.Width,Height=area.Height,IsHitTestVisible=false};
            stage.Children.Add(entryCovers);
        }
        entry.TextChanged+=delegate{if(entry!=null)PositionText(entry,FormatText(entry));};
        entry.LostKeyboardFocus+=delegate{CommitText();};
        if(note!=null){entry.Text=note.Text;entry.CaretIndex=entry.Text.Length;}
        PositionText(entry,FormatText(entry));
        entry.Focus();
        picture.InvalidateVisual();
    }
    void RemoveText(){
        var control=entry;entry=null;
        entryTarget=null;picture.Replaced=picture.Replacement=null;
        if(entryCovers!=null){stage.Children.Remove(entryCovers);entryCovers=null;}
        stage.Children.Remove(control);
        picture.InvalidateVisual();Tell(ToolHint);
    }
    static Brush CaptionInk(Brush color){
        var c=((SolidColorBrush)color).Color;
        return c.R*299+c.G*587+c.B*114<145000?Brushes.White:Brushes.Black;
    }
    static Thickness CaptionInset(double size,bool filled){
        return filled?new Thickness(size*.46,size*.16,size*.46,size*.19):new Thickness();
    }
    FormattedText FormatText(TextBox input){
        var font=new Typeface(input.FontFamily,input.FontStyle,input.FontWeight,input.FontStretch);
        return new FormattedText(input.Text,CultureInfo.CurrentCulture,input.FlowDirection,font,input.FontSize,input.Foreground,1){
            MaxTextWidth=Math.Max(1,input.MaxWidth-2-input.Padding.Left-input.Padding.Right)};
    }
    bool PositionText(TextBox input,FormattedText text,Geometry shape=null){
        double inset=Math.Max(1,input.FontSize*.1);
        double height=Math.Max(input.FontSize*1.45,text.Height+inset)+input.Padding.Top+input.Padding.Bottom;
        if(shape!=null && !shape.Bounds.IsEmpty)height=Math.Max(height,shape.Bounds.Bottom+inset+input.Padding.Bottom);
        double available=Doc.Current.Bounds.Height-height;
        Canvas.SetTop(input,Math.Max(0,Math.Min(available,entryTop)));
        if(available>=0){Tell(ToolHint);return true;}
        Tell("Подпись не помещается. Сократите текст или нажмите Esc и выберите меньший размер.");
        return false;
    }
    bool CommitText(){
        if(entry==null)return true;
        var input=entry;
        var target=entryTarget;
        var previous=MarkOf(target);
        if(string.IsNullOrWhiteSpace(input.Text) || previous!=null && previous.Text==input.Text){RemoveText();return true;}
        var text=FormatText(input);
        if(!PositionText(input,text))return false;
        var shape=text.BuildGeometry(new Point(input.Padding.Left,input.Padding.Top));
        if(!PositionText(input,text,shape))return false;
        var at=new Point(Canvas.GetLeft(input)+Doc.Current.Bounds.X,Canvas.GetTop(input)+Doc.Current.Bounds.Y);
        var note=previous==null?new Annotation{Tool=2,Backdrop=withBackdrop}:previous.Copy();
        note.Start=at;note.Size=input.FontSize;note.WrapWidth=input.MaxWidth;note.Text=input.Text;note.Ink=entryInk;
        var drawing=TextDrawing(note,shape,text);
        if(drawing.Bounds.Width>Doc.Current.Bounds.Width){Tell("Подпись не помещается. Выберите меньший размер.");return false;}
        if(drawing.Bounds.Right>Doc.Current.Bounds.Right){
            note.Start-=new Vector(drawing.Bounds.Right-Doc.Current.Bounds.Right,0);
            drawing=TextDrawing(note,shape,text);
        }
        RemoveText();
        if(target!=null)ReplaceMark(target,drawing);
        else{Doc.Selected=note.Id;Add(drawing);}
        return true;
    }
    static Pen RoundPen(Brush brush,double size){
        return new Pen(brush,size){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
    }
    Drawing DrawMark(Annotation note){
        if(note.Tool==1)return DrawArrow(note);
        if(note.IsBox){
            var box=note.Handles;
            Geometry shape=note.Tool==6?(Geometry)new EllipseGeometry(box):new RectangleGeometry(box);
            return Annotate(note.Tool==Redact?new GeometryDrawing(Brushes.Black,null,shape):
                new GeometryDrawing(null,new Pen(note.Ink,note.Size),shape),note);
        }
        if(note.IsStroke){
            var ink=note.Ink;
            if(note.Tool==Marker)ink=new SolidColorBrush(((SolidColorBrush)ink).Color){Opacity=.42};
            if(note.Figures==null)
                return Annotate(new GeometryDrawing(ink,null,new EllipseGeometry(note.Start,note.Size/2,note.Size/2)),note);
            // Move the path, not the blur brush. Its viewport stays in source pixels.
            var bounds=note.PathBounds;
            double sx=bounds.Width==0?1:(note.End.X-note.Start.X)/bounds.Width;
            double sy=bounds.Height==0?1:(note.End.Y-note.Start.Y)/bounds.Height;
            var path=new PathGeometry{Figures=note.Figures,Transform=new MatrixTransform(sx,0,0,sy,
                note.Start.X-bounds.X*sx,note.Start.Y-bounds.Y*sy)};
            return Annotate(new GeometryDrawing(null,RoundPen(ink,note.Size),path),note);
        }
        var font=new Typeface(window.FontFamily,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
        var pad=CaptionInset(note.Size,note.Backdrop);
        var text=new FormattedText(note.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,note.Size,note.Ink,1){
            MaxTextWidth=Math.Max(1,note.WrapWidth-2-pad.Left-pad.Right)};
        return TextDrawing(note,text.BuildGeometry(new Point(pad.Left,pad.Top)),text);
    }
    static Drawing TextDrawing(Annotation note,Geometry shape,FormattedText text){
        var composite=new DrawingGroup{Transform=new TranslateTransform(note.Start.X,note.Start.Y)};
        if(note.Backdrop){
            var pad=CaptionInset(note.Size,true);
            var box=new Rect(0,0,Math.Max(pad.Left+text.Width,shape.Bounds.Right)+pad.Right,
                Math.Max(pad.Top+text.Height,shape.Bounds.Bottom)+pad.Bottom);
            double r=note.Size*.37;
            composite.Children.Add(new GeometryDrawing(note.Ink,null,new RectangleGeometry(box,r,r)));
        }
        composite.Children.Add(new GeometryDrawing(note.Backdrop?CaptionInk(note.Ink):note.Ink,null,shape));
        return Annotate(composite,note);
    }
    async void DetectText(){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Mode(Redact);
        var doc=Doc;
        var frame=doc.Current;
        var request=detection=new CancellationTokenSource();
        BlockDetection(true);
        try {
            if(!doc.Source.Pending.IsCompleted)Tell("Жду окончания сохранения и копирования… Esc — отмена");
            await doc.Source.Pending;
            if(request!=detection)return;
            Tell("Распознаю текст на устройстве… Esc — отмена");
            var words=await LocalOcr.Read(frame.Flatten(doc.Source.Image),request.Token);
            if(request!=detection)return;
            var next=new Frame(frame);
            foreach(var found in LocalOcr.SensitiveBounds(words)){
                if(found.IsEmpty)continue;
                var r=found;
                r.Inflate(3,3);r.Offset(frame.Bounds.X,frame.Bounds.Y);
                r=Pixels(r,frame.Bounds);
                if(!r.IsEmpty && r.Width>0 && r.Height>0)next.Marks.Add(Frame.Cover(r));
            }
            int count=next.Marks.Count-frame.Marks.Count;
            if(count>0)Apply(next);
            if(words is IncompleteOcrPage)Tell("Распознано частично. Проверьте снимок вручную. Скрыто областей — "+count+".");
            else Tell(count==0?"Ничего не распознано для скрытия. Проверьте снимок вручную":
                "Скрыто областей — "+count+". Проверьте результат. Двойной щелчок вернёт исходный фрагмент.");
        }catch(OperationCanceledException){if(request==detection)Tell("Распознавание отменено. Проверьте снимок вручную");}
        catch(Exception ex){if(request==detection)Tell("Ошибка распознавания. Проверьте снимок вручную. "+ex.Message);}
        finally {
            if(request==detection){detection=null;BlockDetection(false);}
            request.Dispose();
        }
    }
    void BlockDetection(bool blocked){
        UpdateActions();
        stage.IsEnabled=!blocked;
        Shots.Preparing(Doc.Source,blocked);
    }
    void StopDetection(){
        var request=detection;
        if(request==null)return;
        detection=null;
        request.Cancel();
        BlockDetection(false);
        Tell("Распознавание отменено. Проверьте снимок вручную");
    }
    void Wait(bool value){
        busy=value;
        ((UIElement)window.Content).IsEnabled=!value;
        UpdateActions();
        Shots.Preparing(Doc.Source,value);
    }
    async void Copy(){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();Wait(true);
        try {
            await Doc.Source.Pending;
            var bitmap=Doc.Current.Flatten(Doc.Source.Image);
            await Shots.Copy(bitmap);
            Shots.Remember(Doc.Source,Doc.Current,bitmap);
            Shots.Resolved(Doc.Source,false,true);
            Tell("Скопировано в буфер обмена");
        }catch(Exception ex){Tell("Не удалось скопировать. Повторите Ctrl+C. "+ex.Message);}
        finally{Wait(false);}
    }
    async void Save(bool saveAs,bool toFavorites=false){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();
        Wait(true);
        try {
            var name=saveAs?Shots.PickFile(window):null;
            if(saveAs && name==null)return;
            var shot=Doc.Source;
            await shot.Pending;
            if(toFavorites && Doc.Favorite==Doc.Current && Shots.Current(Doc.FavoriteFile)){
                Tell("Уже в «Избранном». "+Doc.FavoriteFile.FullName);return;
            }
            var bitmap=Doc.Current.Flatten(shot.Image);
            var directory=name!=null?null:toFavorites?Path.Combine(Shots.Folder,"Избранное"):Shots.Destination(shot.App);
            var prior=toFavorites || Shots.SaveCopy?null:shot.File;
            var saved=await Shots.WriteAsync(bitmap,directory,prior,name);
            Shots.Remember(shot,Doc.Current,bitmap);
            if(toFavorites){
                Doc.Favorite=Doc.Current;Doc.FavoriteFile=saved;
                Shots.Resolved(shot,false,false,saved);
            } else {
                shot.File=saved;
                Shots.Resolved(shot,true,false);
            }
            Doc.Saved=Doc.Current;
            Refresh();
            if(toFavorites){Tell("Копия в «Избранном». "+saved.FullName);return;}
            try {
                await Shots.Copy(bitmap);
                Shots.Resolved(shot,false,true);
                Tell("Сохранено и скопировано. "+shot.File.FullName);
            }catch(Exception ex){Tell("PNG сохранён. Повторите копирование через Ctrl+C. "+ex.Message);}
        }catch(Exception ex){
            string hint=toFavorites?"Не удалось сохранить в «Избранное». Для повтора нажмите звезду.":
                saveAs?"Не удалось сохранить под новым именем. Для повтора нажмите Ctrl+Shift+S.":
                "Не удалось сохранить PNG. Повторите Ctrl+S или выберите другую папку.";
            Tell(hint+" "+ex.Message);
        }
        finally{Wait(false);}
    }
}
