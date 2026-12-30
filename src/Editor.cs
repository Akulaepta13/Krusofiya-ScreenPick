using System;
using ScreenPick;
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
    static bool IsBlur(Drawing mark){
        var note=MarkOf(mark);
        return note!=null && note.Tool==3;
    }
    internal sealed class Frame {
        internal Rect Bounds;
        internal Shots.FavoriteCopy Favorite;
        internal List<Drawing> Marks=new List<Drawing>();
        sealed class BlurCache {
            public Rect Area;
            public BitmapSource Source;
            public Drawing[] Layers;
            public Geometry Clip;
            public RenderTargetBitmap Surface,Blurred;
            public Task<RenderTargetBitmap> Sample;
            public int Through;
            public Dictionary<Tuple<int,int>,ImageBrush> Brushes=new Dictionary<Tuple<int,int>,ImageBrush>();
            public BlurCache Snapshot(){
                var copy=(BlurCache)MemberwiseClone();
                copy.Brushes=new Dictionary<Tuple<int,int>,ImageBrush>(Brushes);
                copy.Surface.Freeze();
                if(copy.Blurred!=null)copy.Blurred.Freeze();
                return copy;
            }
            public long Pixels;
            public ImageBrush Latest;
            public Tuple<int,int> LastKey;
            public ImageBrush Find(int index,int step){
                var key=Tuple.Create(index,step);
                if(key.Equals(LastKey))return Latest;
                ImageBrush hit;
                return Brushes.TryGetValue(key,out hit)?hit:null;
            }
            public void Drop(Tuple<int,int> key){
                var bitmap=(BitmapSource)Brushes[key].ImageSource;
                Pixels-=(long)bitmap.PixelWidth*bitmap.PixelHeight;
                Brushes.Remove(key);
            }
            public void Update(Drawing[] current){
                int shared=0;
                while(shared<Layers.Length && shared<current.Length && Layers[shared]==current[shared])shared++;
                // Undo with identical covers keeps the suffix usable on Redo.
                if(shared==current.Length)return;
                if(Through>shared){Surface=Blurred=null;Through=0;}
                if(LastKey!=null && LastKey.Item1>shared){Latest=null;LastKey=null;}
                if(shared<Layers.Length){
                    foreach(var key in Brushes.Keys.Where(k=>k.Item1>shared).ToArray())Drop(key);
                }
                Layers=current;
            }
        }
        BlurCache blurCache;
        internal Geometry BlurClip {get{return blurCache==null?null:blurCache.Clip;}}
        internal Frame(Rect area){ Bounds=area; }
        internal Frame(Frame old){ Bounds=old.Bounds;Marks=new List<Drawing>(old.Marks);blurCache=old.blurCache; }
        // History needs only the geometry. The active frame checks the layer order before reuse.
        internal void PassBlurTo(Frame next){
            next.blurCache=blurCache;
            blurCache=null;
        }
        internal static GeometryDrawing Cover(Rect box){
            var ink=new GeometryDrawing(Brushes.Black,null,new RectangleGeometry(box));
            Annotate(ink,new Annotation{Tool=Redact,Start=box.TopLeft,End=box.BottomRight});
            ink.Freeze();
            return ink;
        }
        internal static bool IsCover(Drawing mark){var note=MarkOf(mark);return note!=null && note.Tool==Redact;}
        internal bool CoveredAbove(int index,Point point){
            for(int i=index+1;i<Marks.Count;i++)if(IsCover(Marks[i]) && Marks[i].Bounds.Contains(point))return true;
            return false;
        }
        internal bool CoverNear(int index,Rect box){
            for(int i=index+1;i<Marks.Count;i++)if(IsCover(Marks[i]) && Marks[i].Bounds.IntersectsWith(box))return true;
            return false;
        }
        internal Brush EraserPreview(BitmapSource image){
            var layers=new DrawingGroup();
            using(var dc=layers.Open()){
                dc.DrawImage(image,new Rect(0,0,image.PixelWidth,image.PixelHeight));
                foreach(var mark in Marks){
                    var note=MarkOf(mark);
                    if(note==null || !note.IsStroke)dc.DrawDrawing(mark);
                }
            }
            var brush=new DrawingBrush(layers){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=Bounds,
                ViewportUnits=BrushMappingMode.Absolute,Viewport=Bounds};
            brush.Freeze();
            return brush;
        }
        internal void Paint(DrawingContext dc,BitmapSource image,Drawing preview=null,BitmapSource thumbnail=null,
            Drawing replaced=null,Drawing replacement=null,Action<DrawingContext> adorn=null,Drawing decoration=null,Drawing split=null){
            dc.PushTransform(new TranslateTransform(-Bounds.Left,-Bounds.Top));
            dc.DrawImage(thumbnail??image,thumbnail!=null?Bounds:new Rect(0,0,image.PixelWidth,image.PixelHeight));
            int end=split==null?-1:Marks.IndexOf(split);
            PaintMarks(dc,image,0,end<0?Marks.Count:end,thumbnail,replaced,IsCover(preview)?preview:replacement,adorn,decoration);
            if(preview!=null)dc.DrawDrawing(preview);
            dc.Pop();
        }
        internal void PaintMarks(DrawingContext dc,BitmapSource image,int start,int end,BitmapSource thumbnail=null,
            Drawing replaced=null,Drawing replacement=null,Action<DrawingContext> adorn=null,Drawing decoration=null){
            bool movingCover=IsCover(replacement) && replacement!=replaced;
            int moving=replaced!=null && replacement!=null && replaced!=replacement && !IsCover(replaced)?
                Marks.IndexOf(replaced):-1;
            BlurCache drag=null;
            var oldBox=moving<0?Rect.Empty:replaced.Bounds;
            var newBox=moving<0?Rect.Empty:replacement.Bounds;
            for(int i=start;i<end;i++){
                var mark=Marks[i];
                var shown=mark==replaced?replacement:mark;
                // While the cover moves its previous pixels remain protected at the same z.
                if(mark==replaced && IsCover(mark) && shown!=mark)dc.DrawDrawing(mark);
                var note=MarkOf(shown);
                if(note!=null && note.Tool==3){
                    int step=BlurStep(note.Kind);
                    // The source of a later pass includes the blurred pixels of all earlier passes.
                    if(drag==null && (movingCover || moving>=0 && moving<i)){
                        double padding=6*Math.Max(step,Math.Sqrt(Bounds.Width*Bounds.Height/(2*1024*1024)));
                        var reach=Rect.Inflate(shown.Bounds,padding,padding);
                        if(movingCover){
                            // Until the first affected stroke, the committed texture is still valid.
                            if(reach.IntersectsWith(replacement.Bounds))
                                drag=NewBlurCache(image,Marks.Concat(new[]{replacement}).ToArray());
                        }else if(reach.IntersectsWith(oldBox) || reach.IntersectsWith(newBox)){
                            EnsureBlurCache(image);
                            drag=new BlurCache{Clip=BlurClip,Source=image,Area=Bounds,Layers=Marks.ToArray()};
                            drag.Layers[moving]=replacement;
                        }
                    }
                    Brush ink;
                    try{ink=drag==null?Blur(image,step,i):Pass(drag,step,i);}
                    catch(Exception){ink=Brushes.Black;}
                    var drawing=(GeometryDrawing)shown;
                    var clip=drag==null?BlurClip:drag.Clip;
                    if(clip!=null)dc.PushClip(clip);
                    dc.DrawGeometry(drawing.Pen==null?ink:null,drawing.Pen==null?null:RoundPen(ink,drawing.Pen.Thickness),drawing.Geometry);
                    if(clip!=null)dc.Pop();
                }else if(shown!=null){
                    if(thumbnail!=null && IsCover(shown)){
                        var box=shown.Bounds;box.Offset(-Bounds.X,-Bounds.Y);
                        double x=thumbnail.PixelWidth/Bounds.Width,y=thumbnail.PixelHeight/Bounds.Height;
                        var pixel=Pixels(new Rect(box.X*x,box.Y*y,box.Width*x,box.Height*y),
                            new Rect(0,0,thumbnail.PixelWidth,thumbnail.PixelHeight));
                        if(!pixel.IsEmpty)dc.DrawRectangle(Brushes.Black,null,
                            new Rect(Bounds.X+pixel.X/x,Bounds.Y+pixel.Y/y,pixel.Width/x,pixel.Height/y));
                    }else dc.DrawDrawing(shown);
                }
                if(mark==decoration && adorn!=null)adorn(dc);
            }
        }
        void EnsureBlurCache(BitmapSource image){
            if(blurCache!=null && blurCache.Source==image && blurCache.Area==Bounds){
                if(Marks.SequenceEqual(blurCache.Layers))return;
                if(Marks.Where(IsCover).SequenceEqual(blurCache.Layers.Where(IsCover))){
                    blurCache.Update(Marks.ToArray());
                    return;
                }
            }
            blurCache=NewBlurCache(image,Marks.ToArray());
        }
        BlurCache NewBlurCache(BitmapSource image,Drawing[] layers){
            var cache=new BlurCache{Area=Bounds,Source=image,Layers=layers};
            var hidden=new GeometryGroup{FillRule=FillRule.Nonzero};
            foreach(var mask in layers.Where(IsCover))hidden.Children.Add(new RectangleGeometry(mask.Bounds));
            if(hidden.Children.Count!=0){
                cache.Clip=new CombinedGeometry(GeometryCombineMode.Exclude,new RectangleGeometry(Bounds),hidden);
                cache.Clip.Freeze();
            }
            return cache;
        }
        internal ImageBrush Blur(BitmapSource image,int step,int count=-1){
            EnsureBlurCache(image);
            return Pass(blurCache,step,count<0?Marks.Count:count);
        }
        void ProtectSamples(DrawingContext dc,BlurCache cache){
            if(cache.Clip==null)return;
            // Protect entire downsample cells, including antialiased edges of hidden annotations.
            double dx=Bounds.Width/cache.Surface.PixelWidth,dy=Bounds.Height/cache.Surface.PixelHeight;
            foreach(var mask in cache.Layers.Where(IsCover)){
                var box=mask.Bounds;
                double l=Math.Floor((box.Left-Bounds.Left)/dx)-1,t=Math.Floor((box.Top-Bounds.Top)/dy)-1;
                double r=Math.Ceiling((box.Right-Bounds.Left)/dx)+1,b=Math.Ceiling((box.Bottom-Bounds.Top)/dy)+1;
                dc.DrawRectangle(Brushes.Black,null,new Rect(Bounds.Left+l*dx,Bounds.Top+t*dy,(r-l)*dx,(b-t)*dy));
            }
        }
        // This worker only downsamples the frozen original. Masks and marks
        // are applied by Pass against the current frame on the UI thread.
        internal Task PrepareBlur(BitmapSource image){
            if(!image.IsFrozen || Bounds.Width*Bounds.Height<2000000)return Task.CompletedTask;
            EnsureBlurCache(image);
            if(blurCache.Surface!=null)return Task.CompletedTask;
            if(blurCache.Sample!=null)return blurCache.Sample;
            var area=Bounds;
            return blurCache.Sample=Task.Run(()=>{
                try{
                    var sample=new Frame(area).SampleSource(image);
                    sample.Freeze();
                    return sample;
                }catch(OutOfMemoryException){}
                catch(InvalidOperationException){}
                catch(ArgumentException){}
                catch(System.Runtime.InteropServices.COMException){}
                return null;
            });
        }
        // The last stroke is frozen. Advance the reduced image off the input thread
        // while the pointer is up. A fast next click never waits for this work.
        internal async Task PrepareNextBlur(BitmapSource image,int step){
            if(!image.IsFrozen || Bounds.Width*Bounds.Height<2000000)return;
            EnsureBlurCache(image);
            var cache=blurCache;
            int count=Marks.Count;
            if(count==0 || cache.Surface==null || cache.Through!=count-1 ||
                cache.Layers.Length!=count || cache.Find(count,step)!=null ||
                cache.Find(count-1,step)==null || !cache.Layers[count-1].IsFrozen || !IsBlur(cache.Layers[count-1]))return;
            try{
                var next=cache.Snapshot();
                await Task.Run(()=>{
                    new Frame(next.Area).Pass(next,step,count);
                    next.Surface.Freeze();
                    next.Blurred.Freeze();
                });
                if(blurCache==cache && cache.Layers==next.Layers && cache.Through==count-1)
                    blurCache=next;
            }catch(OutOfMemoryException){}
            catch(InvalidOperationException){}
            catch(ArgumentException){}
            catch(System.Runtime.InteropServices.COMException){}
        }
        RenderTargetBitmap SampleSource(BitmapSource image){
            double fit=Math.Min(.25,Math.Sqrt((2*1024*1024)/(Bounds.Width*Bounds.Height)));
            int w=Math.Max(1,(int)Math.Floor(Bounds.Width*fit)),h=Math.Max(1,(int)Math.Floor(Bounds.Height*fit));
            var small=new TransformedBitmap(Crop(image),new ScaleTransform(w/Bounds.Width,h/Bounds.Height));
            var surface=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            var visual=new DrawingVisual();
            using(var paint=visual.RenderOpen())paint.DrawImage(small,new Rect(0,0,w,h));
            surface.Render(visual);
            return surface;
        }
        // Advance one reduced working image in layer order. A stroke samples the
        // completed prefix once, so crossing itself during a drag has no extra cost.
        ImageBrush Pass(BlurCache cache,int step,int count){
            var hit=cache.Find(count,step);
            if(hit!=null)return hit;
            if(cache.Surface==null || cache.Through>count){
                var ready=cache.Sample;
                cache.Sample=null;
                var sample=ready!=null && ready.Status==TaskStatus.RanToCompletion?ready.Result:null;
                cache.Surface=sample!=null?(RenderTargetBitmap)sample.Clone():SampleSource(cache.Source);
                if(cache.Clip!=null){
                    // Hide source pixels even beneath covers higher in the layer stack.
                    var visual=new DrawingVisual();
                    using(var paint=visual.RenderOpen()){
                        paint.PushTransform(new ScaleTransform(cache.Surface.PixelWidth/Bounds.Width,cache.Surface.PixelHeight/Bounds.Height));
                        paint.PushTransform(new TranslateTransform(-Bounds.Left,-Bounds.Top));
                        ProtectSamples(paint,cache);
                        paint.Pop();paint.Pop();
                    }
                    cache.Surface.Render(visual);
                }
                cache.Through=0;cache.Blurred=null;
            }
            if(cache.Through<count && cache.Surface.IsFrozen)cache.Surface=(RenderTargetBitmap)cache.Surface.Clone();
            if(cache.Through<count && cache.Blurred!=null && cache.Blurred.IsFrozen)cache.Blurred=(RenderTargetBitmap)cache.Blurred.Clone();
            var target=cache.Surface;
            while(cache.Through<count){
                int i=cache.Through;
                bool blur=IsBlur(cache.Layers[i]);
                var visual=new DrawingVisual();
                using(var paint=visual.RenderOpen()){
                    paint.PushTransform(new ScaleTransform(target.PixelWidth/Bounds.Width,target.PixelHeight/Bounds.Height));
                    paint.PushTransform(new TranslateTransform(-Bounds.Left,-Bounds.Top));
                    if(blur && cache.Clip!=null)paint.PushClip(cache.Clip);
                    for(;i<count;i++){
                        // Match separate strokes at antialiased mask edges on history replay.
                        if(blur && cache.Clip!=null && i>cache.Through)break;
                        var mark=cache.Layers[i];
                        if(IsBlur(mark)!=blur)break;
                        var note=MarkOf(mark);
                        if(note==null || note.Tool!=3){paint.DrawDrawing(mark);continue;}
                        var previous=cache.Find(i,BlurStep(note.Kind));
                        if(previous==null){
                            if(i>cache.Through)break;
                            previous=Filtered(cache,BlurStep(note.Kind),i);
                        }
                        var shape=(GeometryDrawing)mark;
                        paint.DrawGeometry(shape.Pen==null?previous:null,shape.Pen==null?null:RoundPen(previous,shape.Pen.Thickness),shape.Geometry);
                    }
                    if(blur && cache.Clip!=null)paint.Pop();
                    if(!blur)ProtectSamples(paint,cache);
                    paint.Pop();paint.Pop();
                }
                target.Render(visual);cache.Through=i;
                if(blur){
                    if(cache.Blurred==null)cache.Blurred=new RenderTargetBitmap(target.PixelWidth,target.PixelHeight,96,96,PixelFormats.Pbgra32);
                    cache.Blurred.Render(visual);
                }else if(cache.Blurred!=null){
                    // Keep the accumulated footprint when an annotation is inserted between strokes.
                    // Mask just the new ink. Reapplying the whole image would mix the
                    // sharp background back into partially covered edge pixels.
                    var covered=new DrawingVisual();
                    using(var dc=covered.RenderOpen()){
                        var extent=new Rect(0,0,target.PixelWidth,target.PixelHeight);
                        dc.DrawImage(cache.Blurred,extent);
                        dc.PushOpacityMask(new ImageBrush(cache.Blurred){ViewportUnits=BrushMappingMode.Absolute,Viewport=extent});
                        dc.DrawDrawing(visual.Drawing);
                        dc.Pop();
                    }
                    cache.Blurred=new RenderTargetBitmap(target.PixelWidth,target.PixelHeight,96,96,PixelFormats.Pbgra32);
                    cache.Blurred.Render(covered);
                }
            }
            return Filtered(cache,step,count);
        }
        ImageBrush Filtered(BlurCache cache,int step,int count){
            BitmapSource small=cache.Surface;
            int w=Math.Min(small.PixelWidth,Math.Max(1,(int)Math.Round(Bounds.Width/step)));
            int h=Math.Min(small.PixelHeight,Math.Max(1,(int)Math.Round(Bounds.Height/step)));
            if(w!=small.PixelWidth || h!=small.PixelHeight)
                small=new TransformedBitmap(small,new ScaleTransform((double)w/small.PixelWidth,(double)h/small.PixelHeight));
            w=small.PixelWidth;h=small.PixelHeight;
            var pixels=new uint[checked(w*h)];
            var temp=new uint[pixels.Length];
            small.CopyPixels(pixels,4*w,0);
            Smooth(pixels,temp,w,h);
            if(cache.Blurred!=null){
                // At a stroke boundary, sample already blurred colours separately.
                // Otherwise a narrow second pass pulls sharp detail back into the first.
                BitmapSource prior=cache.Blurred;
                if(w!=prior.PixelWidth || h!=prior.PixelHeight)
                    prior=new TransformedBitmap(prior,new ScaleTransform((double)w/prior.PixelWidth,(double)h/prior.PixelHeight));
                var overlap=new uint[pixels.Length];
                prior.CopyPixels(overlap,4*w,0);
                var covered=new byte[w*h];
                for(int i=0;i<covered.Length;i++)covered[i]=(byte)(overlap[i]>>24);
                Smooth(overlap,temp,w,h);
                for(int i=0;i<covered.Length;i++){
                    if(covered[i]==0)continue;
                    uint sample=overlap[i],alpha=sample>>24;
                    if(alpha<12 || alpha==255)continue;
                    uint opacity=pixels[i]>>24;
                    uint color=opacity<<24;
                    for(int channel=0;channel<24;channel+=8)
                        color|=((((sample>>channel)&255)*opacity+alpha/2)/alpha)<<channel;
                    pixels[i]=color;
                }
            }
            var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,4*w);
            var brush=new ImageBrush(bitmap){ViewportUnits=BrushMappingMode.Absolute,Viewport=Bounds};
            brush.Freeze();
            var key=Tuple.Create(count,step);
            // Leave room for both working surfaces and a rolling last pass within 32 MiB.
            long reserve=3L*cache.Surface.PixelWidth*cache.Surface.PixelHeight;
            // Keep the passes near the active edit, even after the first 32 MiB of ink.
            while(cache.Pixels+reserve+(long)w*h>8*1024*1024 && cache.Brushes.Count>0){
                var oldest=cache.Brushes.Keys.Aggregate((a,b)=>a.Item1<=b.Item1?a:b);
                if(oldest.Item1>=count)break;
                cache.Drop(oldest);
            }
            if(cache.Pixels+reserve+(long)w*h<=8*1024*1024){
                cache.Pixels+=(long)w*h;
                cache.Brushes[key]=brush;
            }
            cache.LastKey=key;cache.Latest=brush;
            return brush;
        }
        static void Smooth(uint[] pixels,uint[] temp,int w,int h){
            Filter(pixels,temp,w,h);
            Filter(temp,pixels,h,w);
        }
        // A five-tap binomial kernel replaces two 1:2:1 passes. Accumulate
        // pairs of 8-bit channels in 16-bit lanes and round once per axis.
        static void Filter(uint[] source,uint[] target,int w,int h){
            const uint pair=0x00ff00ff,round=0x00080008;
            for(int y=0;y<h;y++){
                int start=y*w,end=start+w-1;
                for(int x=0,i=start;x<w;x++,i++){
                    uint a=source[Math.Max(start,i-2)],b=source[Math.Max(start,i-1)],c=source[i],
                        d=source[Math.Min(end,i+1)],e=source[Math.Min(end,i+2)];
                    uint rb=(a&pair)+4*((b&pair)+(d&pair))+6*(c&pair)+(e&pair)+round;
                    uint ga=((a>>8)&pair)+4*(((b>>8)&pair)+((d>>8)&pair))+6*((c>>8)&pair)+((e>>8)&pair)+round;
                    target[x*h+y]=((rb>>4)&pair)|(((ga>>4)&pair)<<8);
                }
            }
        }
        BitmapSource Crop(BitmapSource image){
            if(Bounds.Width!=image.PixelWidth || Bounds.Height!=image.PixelHeight)
                image=new CroppedBitmap(image,new Int32Rect((int)Bounds.X,(int)Bounds.Y,(int)Bounds.Width,(int)Bounds.Height));
            image.Freeze();return image;
        }
        internal BitmapSource Flatten(BitmapSource image){
            if(Marks.Count==0)return Crop(image);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())Paint(dc,image);
            var output=new RenderTargetBitmap((int)Bounds.Width,(int)Bounds.Height,96,96,PixelFormats.Pbgra32);
            output.Render(visual);output.Freeze();return output;
        }
        internal Task<BitmapSource> Export(BitmapSource image){
            if(!image.IsFrozen || !Marks.Any(IsBlur) || Marks.Any(m=>!m.IsFrozen))
                return Task.FromResult(Flatten(image));
            // Replay at full resolution without blocking input. Only frozen textures
            // and annotations are shared. The worker owns its rendering surfaces.
            EnsureBlurCache(image);
            var snapshot=new Frame(Bounds);
            snapshot.Marks.AddRange(Marks);
            snapshot.blurCache=new BlurCache{Area=Bounds,Source=image,Layers=snapshot.Marks.ToArray(),
                Clip=blurCache.Clip,Pixels=blurCache.Pixels,Latest=blurCache.Latest,LastKey=blurCache.LastKey,
                Brushes=new Dictionary<Tuple<int,int>,ImageBrush>(blurCache.Brushes)};
            return Task.Run(()=>snapshot.Flatten(image));
        }
    }
    sealed class Annotation {
        public readonly object Id=new object();
        public Point Start,End;
        public Brush Ink;
        public double Size,WrapWidth;
        public string Text;
        public bool Backdrop,Filled;
        public int Tool=1,Kind;
        public bool IsBox {get{return IsShape(Tool) || Tool==Redact;}}
        public bool IsStroke {get{return Tool==0 || Tool==Marker || Tool==3;}}
        public Rect Handles {get{return new Rect(Start,End);}}
        public bool IsText {get{return Text!=null;}}
        public int Variant {get{return Tool==1 && Kind!=0?DoubleArrow+Kind-1:Tool;}}
        public double MaxSize {get{return IsText?256:100;}}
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
        public Frame Current,Saved;
        public FileInfo SavedFile;
        public bool Dirty {get{return Saved!=Current && Current.Favorite==null;}}
        public double Zoom=1,FitScale=1;
        public Vector Pan;
        public object Selected;
        public Button Tab;
        public Image Thumbnail;
        public TextBlock TabNumber;
        public FrameworkElement DirtyDot;
        BitmapSource thumbnailBase,thumbnailComposite;
        Rect thumbnailBounds;
        Frame displayed;
        readonly Queue<Tuple<Frame,BitmapSource>> recentTiles=new Queue<Tuple<Frame,BitmapSource>>();
        public readonly Stack<Frame> Undo=new Stack<Frame>(),Redo=new Stack<Frame>();
        public Document(Shots.Shot source){
            Source=source;
            Current=Saved=new Frame(new Rect(0,0,source.Image.PixelWidth,source.Image.PixelHeight));
        }
        public void UpdateTab(){
            if(Tab==null)return;
            bool dirty=Dirty;
            DirtyDot.Visibility=dirty?Visibility.Visible:Visibility.Collapsed;
            Tab.ToolTip=AutomationProperties.GetName(Tab)+(dirty?Ui.T(" · Есть правки"):"")+Ui.T("\nCtrl+Tab — следующий снимок");
            AutomationProperties.SetItemStatus(Tab,dirty?Ui.T("Есть правки"):"");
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
            var cached=recentTiles.FirstOrDefault(t=>t.Item1==Current);
            var thumbnail=cached==null?thumbnailBase:cached.Item2;
            if(cached==null && Current.Marks.Count>0){
                int w=thumbnail.PixelWidth,h=thumbnail.PixelHeight;
                double sx=w/area.Width,sy=h/area.Height;
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen()){
                    // Reuse the uncropped tile only when every previous layer, including covers, is unchanged.
                    int last=Current.Marks.Count-1;
                    var note=MarkOf(Current.Marks[last]);
                    bool append=note!=null && note.Tool==3 && displayed!=null && displayed.Bounds==area &&
                        displayed.Marks.Count==last && Current.Marks.Take(last).SequenceEqual(displayed.Marks);
                    if(append)dc.DrawImage(thumbnailComposite,new Rect(0,0,w,h));
                    dc.PushTransform(new ScaleTransform(sx,sy));
                    if(append){
                        dc.PushTransform(new TranslateTransform(-area.X,-area.Y));
                        Current.PaintMarks(dc,Source.Image,last,last+1,thumbnail);
                        dc.Pop();
                    }else Current.Paint(dc,Source.Image,thumbnail:thumbnail);
                    dc.Pop();
                }
                var result=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                result.Render(visual);result.Freeze();thumbnail=result;
                if(recentTiles.Count>=12)recentTiles.Dequeue();
                recentTiles.Enqueue(Tuple.Create(Current,thumbnail));
            }
            Thumbnail.Source=thumbnail.PixelHeight>28?
                new CroppedBitmap(thumbnail,new Int32Rect(0,0,thumbnail.PixelWidth,28)):thumbnail;
            thumbnailComposite=thumbnail;
            displayed=Current;
        }
    }
    // A changing path on the photo's own visual dirties the entire 4K image on every move.
    sealed class StrokeLayer : FrameworkElement {
        public Drawing Ink;
        public Point Origin;
        public Geometry Protection;
        protected override void OnRender(DrawingContext dc){
            if(Ink==null)return;
            dc.PushTransform(new TranslateTransform(-Origin.X,-Origin.Y));
            if(Protection!=null)dc.PushClip(Protection);
            dc.DrawDrawing(Ink);
            if(Protection!=null)dc.Pop();
            dc.Pop();
        }
    }
    sealed class Picture : FrameworkElement {
        public readonly StrokeLayer Live=new StrokeLayer{IsHitTestVisible=false};
        public Document Doc;
        public Drawing Preview,Selection,Replaced,Replacement,Candidate,TextTarget;
        public void PreviewStroke(Drawing drawing){
            Preview=drawing;
            Live.Origin=Doc.Current.Bounds.TopLeft;
            var geometry=drawing as GeometryDrawing;
            Live.Protection=geometry!=null && (geometry.Brush is ImageBrush || geometry.Pen!=null && geometry.Pen.Brush is ImageBrush)?
                Doc.Current.BlurClip:null;
            Live.Ink=drawing;
            Live.InvalidateVisual();
        }
        readonly Brush selectionInk=new SolidColorBrush(Color.FromRgb(15,129,123));
        public double Scale=1;
        public Rect Crop;
        // Keep nearby undo checkpoints on the active view within an 8 MP total budget.
        RenderTargetBitmap composite,checkpoint,olderCheckpoint;
        Frame composed;
        BitmapSource source;
        int through,checkpointEnd,olderEnd;
        readonly System.Windows.Threading.DispatcherTimer refine=new System.Windows.Threading.DispatcherTimer{
            Interval=TimeSpan.FromMilliseconds(140)};
        bool refining;
        public Picture(){
            refine.Tick+=Refine;
            Unloaded+=delegate{refine.Stop();};
        }
        Size SurfaceSize(){
            var host=PresentationSource.FromVisual(this);
            var target=host==null?null:host.CompositionTarget;
            double scale=Math.Min(1,Scale*(target==null?1:target.TransformToDevice.M11));
            int w=Math.Max(1,(int)Math.Round(Width*scale)),h=Math.Max(1,(int)Math.Round(Height*scale));
            return w>16384 || h>16384 || (long)w*h>8*1024*1024?Size.Empty:new Size(w,h);
        }
        // During zoom use the last complete surface. Rasterize only the settled size,
        // with a frozen drawing so the worker never sees live edits or the frame's cache.
        async void Refine(object sender,EventArgs e){
            refine.Stop();
            var frame=composed;
            if(!IsLoaded || frame==null || frame!=Doc.Current || source!=Doc.Source.Image)return;
            var size=SurfaceSize();
            if(size.IsEmpty || size.Width==composite.PixelWidth && size.Height==composite.PixelHeight)return;
            if(refining)return;
            refining=true;
            try{
                var layers=new DrawingGroup();
                using(var paint=layers.Open()){
                    paint.PushTransform(new ScaleTransform(size.Width/frame.Bounds.Width,size.Height/frame.Bounds.Height));
                    frame.Paint(paint,source,split:through<frame.Marks.Count?frame.Marks[through]:null);
                    paint.Pop();
                }
                layers.Freeze();
                var result=await Task.Run(()=>{
                    var visual=new DrawingVisual();
                    using(var paint=visual.RenderOpen())paint.DrawDrawing(layers);
                    var next=new RenderTargetBitmap((int)size.Width,(int)size.Height,96,96,PixelFormats.Pbgra32);
                    next.Render(visual);next.Freeze();
                    return next;
                });
                if(!IsLoaded || composed==null)return;
                if(frame==composed && frame==Doc.Current && size==SurfaceSize()){
                    checkpoint=olderCheckpoint=null;composite=result;InvalidateVisual();
                }
                else refine.Start();
            }catch(OutOfMemoryException){return;} // Keep the usable surface if refinement cannot fit.
            catch(InvalidOperationException){return;}
            catch(System.Runtime.InteropServices.COMException){return;}
            finally{refining=false;}
        }
        bool PrepareComposite(Drawing selected){
            try{return Compose(selected);}
            catch(OutOfMemoryException){}
            catch(System.Runtime.InteropServices.COMException){}
            // A failed in-place append can leave a partial image. Fall back to the original drawing.
            composite=checkpoint=olderCheckpoint=null;composed=null;source=null;
            return false;
        }
        bool Compose(Drawing selected){
            var frame=Doc.Current;
            var area=frame.Bounds;
            int end=frame.Marks.FindLastIndex(IsBlur)+1;
            if(end==0){refine.Stop();composite=checkpoint=olderCheckpoint=null;composed=null;source=null;return false;}
            int selection=selected==null?-1:frame.Marks.IndexOf(selected);
            if(selection>=0 && selection<end || Replaced!=null && (frame.Marks.IndexOf(Replaced)<end || Frame.IsCover(Replaced)))return false;
            var pixels=SurfaceSize();
            if(pixels.IsEmpty)return false;
            int w=(int)pixels.Width,h=(int)pixels.Height;
            bool same=composite!=null && source==Doc.Source.Image && composed.Bounds==area;
            if(same && (composite.PixelWidth!=w || composite.PixelHeight!=h) && IsLoaded){
                refine.Stop();refine.Start();
                w=composite.PixelWidth;h=composite.PixelHeight;
            }
            same=same && composite.PixelWidth==w && composite.PixelHeight==h;
            if(!same || composed!=frame){
                int shared=0;
                if(same && frame.Marks.Where(Frame.IsCover).SequenceEqual(composed.Marks.Where(Frame.IsCover))){
                    while(shared<end && shared<through && frame.Marks[shared]==composed.Marks[shared])shared++;
                }
                if(shared<checkpointEnd){
                    checkpoint=shared>=olderEnd?olderCheckpoint:null;
                    checkpointEnd=olderEnd;
                    olderCheckpoint=null;
                }
                bool reuse=shared==through && same;
                if(!reuse || through!=end){
                    int start=checkpoint==null?0:checkpointEnd;
                    if(reuse && (long)w*h<=4*1024*1024 && through-start>=6 &&
                        frame.Marks.Skip(start).Take(through-start).Count(IsBlur)>=6){
                        olderCheckpoint=(long)w*h<=8*1024*1024/3?checkpoint:null;
                        olderEnd=checkpointEnd;
                        checkpoint=composite;
                        checkpointEnd=through;
                    }
                    var previous=reuse?composite:checkpoint;
                    var next=same && checkpoint!=composite && !composite.IsFrozen?composite:new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
                    if(!reuse && next==composite)next.Clear();
                    var visual=new DrawingVisual();
                    using(var paint=visual.RenderOpen()){
                        if(previous!=null && next!=previous)paint.DrawImage(previous,new Rect(0,0,w,h));
                        paint.PushTransform(new ScaleTransform(w/area.Width,h/area.Height));
                        if(previous!=null){
                            paint.PushTransform(new TranslateTransform(-area.Left,-area.Top));
                            frame.PaintMarks(paint,Doc.Source.Image,reuse?through:checkpointEnd,end);
                            paint.Pop();
                        }else frame.Paint(paint,Doc.Source.Image,split:end<frame.Marks.Count?frame.Marks[end]:null);
                        paint.Pop();
                    }
                    next.Render(visual);
                    composite=next;
                }
                through=end;composed=frame;source=Doc.Source.Image;
            }
            return true;
        }
        void DrawComposite(DrawingContext dc,Drawing selected){
            var frame=composed;
            var area=frame.Bounds;
            Action<DrawingContext> adorn=selected==null?null:(Action<DrawingContext>)DrawSelection;
            dc.DrawImage(composite,new Rect(0,0,area.Width,area.Height));
            dc.PushTransform(new TranslateTransform(-area.Left,-area.Top));
            if(through<frame.Marks.Count)frame.PaintMarks(dc,Doc.Source.Image,through,frame.Marks.Count,null,Replaced,Replacement,adorn,selected);
            if(Live.Ink==null && Preview!=null)dc.DrawDrawing(Preview);
            dc.Pop();
        }
        protected override void OnRender(DrawingContext dc){
            if(Doc==null)return;
            var selected=Candidate??Selection;
            if(TextTarget==null && !Frame.IsCover(Preview) && PrepareComposite(selected))DrawComposite(dc,selected);
            else Doc.Current.Paint(dc,Doc.Source.Image,Live.Ink==null?Preview:null,replaced:Replaced,replacement:Replacement,
                    adorn:TextTarget!=null || selected==null?null:(Action<DrawingContext>)DrawSelection,decoration:selected,split:TextTarget);
            var area=Doc.Current.Bounds;
            dc.PushTransform(new TranslateTransform(-area.Left,-area.Top));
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
            if(data.IsStroke){
                double radius=data.Backdrop?data.Size*.37+3/Scale:2/Scale;
                dc.DrawRoundedRectangle(null,rim,Rect.Inflate(mark.Bounds,3/Scale,3/Scale),radius,radius);
            }else{
                var outer=new Pen(SystemParameters.HighContrast?SystemColors.WindowTextBrush:Brushes.White,1.5/Scale);
                if(data.Tool!=1){
                    var frame=data.IsText?mark.Bounds:data.Handles;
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
    sealed class EntryLayers : FrameworkElement {
        public Document Doc;
        public Drawing Target;
        protected override void OnRender(DrawingContext dc){
            var frame=Doc.Current;
            var area=frame.Bounds;
            dc.PushTransform(new TranslateTransform(-area.X,-area.Y));
            frame.PaintMarks(dc,Doc.Source.Image,frame.Marks.IndexOf(Target)+1,frame.Marks.Count);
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
           <Path Width='13' Height='10' Margin='16,0,0,0' DockPanel.Dock='Right' Stretch='Uniform' Data='{x:Static sp:Tabler.Check}' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'
             Stroke='{TemplateBinding Foreground}' StrokeThickness='1.5' x:Name='check' Visibility='Hidden'/>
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
       <LinearGradientBrush x:Key='ToolSpectrum' StartPoint='0,0' EndPoint='0,1'>
        <GradientStop Color='#387AFF' Offset='.06'/><GradientStop Color='#4ACBFF' Offset='.26'/>
        <GradientStop Color='#4DF4AE' Offset='.45'/><GradientStop Color='#FFDE65' Offset='.67'/>
        <GradientStop Color='#FF7160' Offset='.87'/><GradientStop Color='#FFAF66' Offset='1'/>
       </LinearGradientBrush>
       <Style x:Key='KeyboardFocus' TargetType='Control'>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Control'>
         <sp:SmoothBorder Visibility='{DynamicResource KeyboardCue}' CornerRadius='7' BorderThickness='2' BorderBrush='{DynamicResource EditorToolAccent}'>
          <sp:SmoothBorder CornerRadius='5' BorderThickness='1' BorderBrush='{DynamicResource EditorBackground}'/>
         </sp:SmoothBorder>
        </ControlTemplate></Setter.Value></Setter>
       </Style>
       <Style TargetType='CheckBox'>
        <Setter Property='FocusVisualStyle' Value='{StaticResource KeyboardFocus}'/>
        <Setter Property='Cursor' Value='Hand'/>
        <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
         <StackPanel Orientation='Horizontal' Height='34' Background='Transparent'>
          <Border Name='box' Width='15' Height='15' Margin='0,0,6,0' CornerRadius='4' BorderThickness='1'
              BorderBrush='{DynamicResource EditorMuted}' Background='{DynamicResource EditorBackground}'>
           <Path Name='tick' Visibility='Hidden' Stretch='Uniform' Data='{x:Static sp:Tabler.Check}' Stroke='{DynamicResource WaveActionInk}'
               StrokeThickness='1.5' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round'
               HorizontalAlignment='Center' VerticalAlignment='Center' Width='11' Height='9'/>
          </Border>
          <ContentPresenter VerticalAlignment='Center'/>
         </StackPanel>
         <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource EditorToolAccent}'/></Trigger>
          <Trigger Property='IsChecked' Value='True'>
           <Setter TargetName='box' Property='BorderBrush' Value='Transparent'/>
           <Setter TargetName='box' Property='Background' Value='{DynamicResource WaveAction}'/>
           <Setter TargetName='tick' Property='Visibility' Value='Visible'/>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.4'/></Trigger>
         </ControlTemplate.Triggers>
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
       <Grid.RowDefinitions><RowDefinition Height='49'/><RowDefinition/><RowDefinition Height='44'/></Grid.RowDefinitions>
       <Border Background='{DynamicResource EditorBar}' BorderBrush='{DynamicResource EditorStroke}' BorderThickness='0,0,0,1'>
        <DockPanel Name='title' Background='Transparent' TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
         <StackPanel Name='actions' Orientation='Horizontal' DockPanel.Dock='Right' Margin='0,0,6,0'/>
         <StackPanel Name='history' Orientation='Horizontal' VerticalAlignment='Center' Margin='12,0,6,0'/>
         <Border Name='strip' HorizontalAlignment='Center' VerticalAlignment='Center'>
          <StackPanel Name='gallery' Orientation='Horizontal' VerticalAlignment='Center'/>
         </Border>
        </DockPanel>
       </Border>
       <Grid Grid.Row='1' Name='workspace'>
        <Grid Name='photoArea'>
         <Canvas Name='fit' Margin='70,14,14,12' ClipToBounds='True' Background='Transparent' RenderTransformOrigin='.5,.5'>
          <Canvas Name='stage' ClipToBounds='True' Background='{DynamicResource EditorStage}'/>
         </Canvas>
        </Grid>
        <sp:SmoothBorder Name='rail' Background='{DynamicResource EditorRail}' BorderBrush='{DynamicResource EditorRim}' BorderThickness='0,0,1,0'
            Padding='8,9,7,9' Width='56' HorizontalAlignment='Left'
            TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
         <DockPanel>
          <StackPanel Name='railFooter' DockPanel.Dock='Bottom'/>
          <Grid VerticalAlignment='Top'>
           <StackPanel Name='tools' KeyboardNavigation.DirectionalNavigation='Cycle'/>
           <Border Name='indicator' IsHitTestVisible='False' HorizontalAlignment='Left' VerticalAlignment='Top'
               Margin='-5,0,0,0' Width='3' Height='23' CornerRadius='1.5' Background='{DynamicResource ToolIndicator}'>
            <Border.RenderTransform><TranslateTransform/></Border.RenderTransform>
           </Border>
          </Grid>
         </DockPanel>
        </sp:SmoothBorder>
       </Grid>
       <Border Grid.Row='2' Background='{DynamicResource EditorTools}' BorderBrush='{DynamicResource EditorRim}' BorderThickness='0,1,0,0'>
       <Grid Margin='12,0' TextOptions.TextFormattingMode='Display' TextElement.FontFamily='Segoe UI Variable Text, Segoe UI'>
        <Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width='Auto'/><ColumnDefinition x:Name='zoomColumn' MinWidth='177'/></Grid.ColumnDefinitions>
        <TextBlock Name='size' FontSize='12' TextTrimming='CharacterEllipsis' VerticalAlignment='Center' Margin='4,0,4,0' Foreground='{DynamicResource EditorMuted}'/>
        <sp:SmoothBorder Name='properties' Grid.Column='1' VerticalAlignment='Center' Padding='4'>
         <StackPanel Name='settings' Height='35' Orientation='Horizontal' VerticalAlignment='Center'/>
        </sp:SmoothBorder>
        <StackPanel Name='zoomTools' Grid.Column='2' HorizontalAlignment='Right' Orientation='Horizontal' VerticalAlignment='Center'>
         <Slider Name='zoomSlider' Minimum='-3' Maximum='3' SmallChange='0.125' LargeChange='1' Width='96' Height='34'
            VerticalAlignment='Center' Cursor='Hand' IsMoveToPointEnabled='True' FocusVisualStyle='{StaticResource KeyboardFocus}'
            AutomationProperties.Name='Масштаб снимка' ToolTip='По центру — вписать в окно'>
          <Slider.Template><ControlTemplate TargetType='Slider'>
           <Grid Background='Transparent'>
            <Border Height='4' Margin='7,0' Background='{DynamicResource EditorStroke}' CornerRadius='2'/>
            <Border Width='2' Height='11' Background='{DynamicResource EditorMuted}' CornerRadius='1'/>
            <Track Name='PART_Track' Height='26'>
             <Track.DecreaseRepeatButton>
              <RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
               <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'>
                <Border Height='4' Margin='7,0,-7,0' Background='{DynamicResource EditorToolAccent}' CornerRadius='2'/>
               </ControlTemplate></RepeatButton.Template>
              </RepeatButton>
             </Track.DecreaseRepeatButton>
             <Track.Thumb><Thumb Width='16' Focusable='False'>
              <Thumb.Template><ControlTemplate TargetType='Thumb'>
               <Border Name='knob' Background='{DynamicResource EditorText}' Height='14' Width='14' CornerRadius='7'/>
               <ControlTemplate.Triggers>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='knob' Property='Background' Value='{DynamicResource EditorToolAccent}'/></Trigger>
               </ControlTemplate.Triggers>
              </ControlTemplate></Thumb.Template>
             </Thumb></Track.Thumb>
             <Track.IncreaseRepeatButton>
              <RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
               <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>
              </RepeatButton>
             </Track.IncreaseRepeatButton>
            </Track>
           </Grid>
          </ControlTemplate></Slider.Template>
         </Slider>
        </StackPanel>
       </Grid></Border>
       <Border Name='message' Grid.Row='1' HorizontalAlignment='Center' VerticalAlignment='Top' CornerRadius='6'
         Margin='12,8' Padding='14,7' MaxWidth='540' IsHitTestVisible='False' Visibility='Collapsed' Background='{DynamicResource EditorBar}'
         BorderBrush='{DynamicResource EditorStroke}' BorderThickness='1'>
        <TextBlock Name='tip' FontSize='13' TextWrapping='Wrap' MaxHeight='54' TextTrimming='CharacterEllipsis'/>
       </Border>
      </Grid></Window>";

    readonly Window window=(Window)WindowMarkup.Parse(Layout);
    readonly bool practice;
    BitmapSource practiceResult;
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
    readonly System.Windows.Threading.DispatcherTimer confirmation=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1800)};
    readonly Button undo,redo,favorite,thickness,smaller,larger,zoomReset,editLabel,remove,objectStyle,fold,objects,backdrop;
    readonly Slider zoomSlider;
    readonly Border sizeGroup;
    readonly CheckBox fillShape;
    readonly Button[] exportButtons=new Button[3],modes=new Button[Eraser+1],strengths=new Button[3],eraserModes=new Button[2];
    readonly TextBox diameterInput;
    int eraserDiameter=32;
    bool eraseObjects;
    Frame erasedObjects;
    Point lastErase;
    readonly List<Button> swatches=new List<Button>();
    readonly Button moreColors;
    int? activeInk;
    // Each pair has a deeper and a lighter shade. Keep the same ink in both editor themes.
    static readonly string[] inkNames={Ui.T("Кармин"),Ui.T("Роза"),Ui.T("Коралл"),Ui.T("Мёд"),Ui.T("Малахит"),Ui.T("Мята"),
        Ui.T("Кобальт"),Ui.T("Лёд"),Ui.T("Ирис"),Ui.T("Лаванда"),Ui.T("Чернила"),Ui.T("Белый")};
    readonly SolidColorBrush[] colors={
        Ink(0xDD294C),Ink(0xFF889B), Ink(0xFF7749),Ink(0xFFD35C), Ink(0x018479),Ink(0x5ADEC3),
        Ink(0x436CE2),Ink(0x77DBF6), Ink(0x8755CE),Ink(0xC2A1FF), Ink(0x192439),Brushes.White};
    static SolidColorBrush Ink(int rgb){
        return new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
    }
    const int Redact=7,Eraser=8,AutoFind=9,DoubleArrow=10,StraightLine=11,Marker=12,Star=13,Triangle=14,Diamond=15;
    static readonly int[] shapeChoices={6,5,Star,Triangle,Diamond};
    static bool IsShape(int kind){return kind==5 || kind==6 || kind>=Star && kind<=Diamond;}
    int tool,color,weight=1,blur=1,arrowKind;
    Point first;
    double strokeWidth;
    Pen stroke;
    PolyLineSegment line;
    List<Point> samples;
    int anchor;
    TextBox entry;
    EntryLayers entryLayers;
    Drawing entryTarget;
    Brush entryInk;
    double entryTop;
    bool busy,closing,drawing,strokeMoved,doubleClick,recoveryHeld,constrainShape;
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
    static Shape Glyph(Control owner,Geometry path,int size,bool fill=false){
        var glyph=Tabler.Symbol(path,size);
        glyph.SetBinding(Shape.StrokeProperty,new System.Windows.Data.Binding("Foreground"){Source=owner});
        if(fill)glyph.SetBinding(Shape.FillProperty,new System.Windows.Data.Binding("Foreground"){Source=owner});
        return glyph;
    }
    static Button Icon(Panel panel,string label,Geometry path,Action action,string caption=null,int size=19){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var button=ButtonAt(panel,label,row,action);
        if(size==24)button.Padding=new Thickness(4,0,4,0);
        row.Children.Add(Glyph(button,path,size));
        if(caption!=null)row.Children.Add(new TextBlock{Text=caption,Margin=new Thickness(7,0,1,0),VerticalAlignment=VerticalAlignment.Center});
        return button;
    }
    static readonly Geometry[] glyphs={
        Tabler.Brush,Tabler.ArrowUpRight,Tabler.Text,Tabler.Blur,Tabler.Crop,
        Tabler.Rectangle,Tabler.Circle,Tabler.Redact,Tabler.Eraser,Tabler.MagicWand,
        Tabler.DoubleArrow,Tabler.Line,Tabler.Highlight,Tabler.Star,Tabler.Triangle,Tabler.Rhombus};
    static readonly string[] names={Ui.T("Кисть"),Ui.T("Стрелка"),Ui.T("Текст"),Ui.T("Размытие"),Ui.T("Обрезать"),Ui.T("Прямоугольник"),Ui.T("Овал"),
        Ui.T("Чёрный прямоугольник"),Ui.T("Ластик"),Ui.T("Авто"),Ui.T("Двусторонняя стрелка"),Ui.T("Линия"),Ui.T("Маркер"),Ui.T("Звезда"),Ui.T("Треугольник"),Ui.T("Ромб")};
    int shapeKind=6,coverKind=3;
    bool marker,withBackdrop=true,withFill;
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
    Button dismissedOwner;
    MouseButton dismissedButton;
    int dismissedAt;
    bool InCorner(Button button,MouseButtonEventArgs e){
        return e.GetPosition(button).X>=button.ActualWidth+railCorner.X-(compact?13:24);
    }
    ContextMenu Choices(FrameworkElement owner,System.Windows.Controls.Primitives.PlacementMode placement){
        if(!window.Resources.Contains("Choices"))
            window.Resources.MergedDictionaries.Add((ResourceDictionary)WindowMarkup.Parse(MenuStyles));
        var menu=new ContextMenu{Style=(Style)window.FindResource("Choices"),PlacementTarget=owner,
            Placement=placement,HorizontalOffset=6,FontFamily=window.FontFamily,FontSize=13,HasDropShadow=false};
        menu.Resources.MergedDictionaries.Add(palette);
        // WPF dismisses the menu before routing the same press to the button underneath.
        menu.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent,new MouseButtonEventHandler(delegate(object s,MouseButtonEventArgs e){
            dismissedOwner=owner as Button;
            dismissedButton=e.ChangedButton;
            dismissedAt=e.Timestamp;
        }),true);
        return menu;
    }
    Border layers;
    StackPanel layerRows;
    Grid insertRow;
    FrameworkElement gripOwner;
    Point layerStart;
    bool insertAbove;

    void OpenObjects(){
        if(layers!=null){CloseLayers();return;}
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        var root=(Grid)window.Content;
        layerRows=new StackPanel();
        var scroll=new ScrollViewer{Content=layerRows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        layers=new ScreenPick.SmoothBorder{Child=scroll,Width=240,MaxHeight=LayerHeight(root.ActualHeight),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(Math.Max(4,Math.Min(root.ActualWidth-244,objects.TranslatePoint(new Point(),root).X)),47,0,0),
            CornerRadius=new CornerRadius(10),Padding=new Thickness(5),BorderThickness=new Thickness(1)};
        layers.SetResourceReference(Border.BackgroundProperty,"EditorBar");
        layers.SetResourceReference(Border.BorderBrushProperty,"EditorRim");
        AutomationProperties.SetName(layers,Ui.T("Слои"));
        Grid.SetRowSpan(layers,3);
        root.Children.Add(layers);
        RefreshLayers();
        if(layerRows.Children.Count==0){CloseLayers();Tell(Ui.T("В этой области нет слоёв."));return;}
        FocusLayer(SelectedMark,0);
    }
    static double LayerHeight(double height){return Math.Max(44,Math.Min(430,height-70));}
    bool VisibleLayer(Drawing mark){
        return MarkOf(mark)!=null && mark.Bounds.IntersectsWith(Doc.Current.Bounds);
    }
    void RefreshLayers(){
        if(layers==null)return;
        var focus=LayerFocus();
        CancelLayerDrag();
        PreviewObject(null);
        layerRows.Children.Clear();
        for(int i=Doc.Current.Marks.Count-1;i>=0;i--){
            var mark=Doc.Current.Marks[i];
            if(!VisibleLayer(mark))continue;
            var note=MarkOf(mark);
            var row=new Grid{Tag=mark};
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(32)});
            var name=note.Tool==Redact?Ui.T("Скрытие"):names[note.Variant];
            var label=new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center};
            var content=new DockPanel{LastChildFill=true};
            if(!highContrast && note.Ink is SolidColorBrush){
                var swatch=new Border{Width=9,Height=9,Margin=new Thickness(7,0,0,0),CornerRadius=new CornerRadius(3),Background=note.Ink};
                DockPanel.SetDock(swatch,Dock.Right);content.Children.Add(swatch);
            }
            var button=new Button{Content=content,Height=34,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                ToolTip=note.IsStroke?Ui.T("Закреплён · часть мазка можно стереть ластиком (E)"):Ui.T("Выбрать слой · Alt+↑/↓ меняет порядок")};
            AutomationProperties.SetName(button,note.IsStroke?name+Ui.T(" · закреплён"):name);
            button.IsTabStop=true;
            var glyph=Glyph(button,glyphs[note.Variant],16,note.Tool==Redact);
            if(note.Tool==Redact && !highContrast)glyph.Fill=Brushes.Black;
            glyph.Margin=new Thickness(0,0,8,0);
            content.Children.Add(glyph);content.Children.Add(label);
            button.Click+=delegate{
                if(!note.IsStroke)ChooseLayer(mark);
            };
            button.GotKeyboardFocus+=delegate{PreviewObject(mark);};
            row.MouseEnter+=delegate{if(gripOwner==null)PreviewObject(mark);};
            row.MouseLeave+=delegate{if(gripOwner==null)PreviewObject(null);};
            row.Children.Add(button);
            var handle=Glyph(button,note.IsStroke?Tabler.Lock:Tabler.Grip,14);
            if(!note.IsStroke)handle.StrokeThickness=2;
            var grip=new Border{Background=Brushes.Transparent,Height=34,Cursor=note.IsStroke?Cursors.Arrow:Cursors.SizeNS,Child=handle};
            Grid.SetColumn(grip,1);
            row.Children.Add(grip);
            if(!note.IsStroke){
                grip.ToolTip=Ui.T("Перетащить слой");
                grip.MouseLeftButtonDown+=(sender,e)=>{
                    e.Handled=true;
                    if(drawing || panning || busy || detection!=null || Frame.IsCover(mark) && !Doc.Source.Pending.IsCompleted)return;
                    gripOwner=grip;layerStart=e.GetPosition(layerRows);
                    if(!grip.CaptureMouse())CancelLayerDrag();
                };
                grip.MouseMove+=(sender,e)=>{
                    if(gripOwner!=grip || e.LeftButton!=MouseButtonState.Pressed)return;
                    var point=e.GetPosition(layerRows);
                    if(insertRow==null && (point-layerStart).LengthSquared<16)return;
                    var scroll=(ScrollViewer)layers.Child;
                    if(!new Rect(layers.RenderSize).Contains(e.GetPosition(layers))){ShowLayerInsert(null,false);return;}
                    double y=e.GetPosition(scroll).Y;
                    if(y<12)scroll.LineUp();
                    else if(y>scroll.ViewportHeight-12)scroll.LineDown();
                    Grid target=null;bool above=false;
                    foreach(Grid item in layerRows.Children){
                        target=item;
                        double top=item.TranslatePoint(new Point(),layerRows).Y;
                        above=point.Y<top+item.ActualHeight/2;
                        if(point.Y<top+item.ActualHeight)break;
                    }
                    ShowLayerInsert(target,above);
                };
                grip.MouseLeftButtonUp+=(sender,e)=>{
                    if(gripOwner!=grip)return;
                    e.Handled=true;
                    var target=new Rect(layers.RenderSize).Contains(e.GetPosition(layers))?insertRow:null;
                    bool above=insertAbove;
                    CancelLayerDrag();
                    if(target!=null)MoveLayer(mark,(Drawing)target.Tag,above);
                };
                grip.LostMouseCapture+=delegate{if(gripOwner==grip)CancelLayerDrag();};
            }
            var line=new Border{Height=2,IsHitTestVisible=false,Visibility=Visibility.Collapsed};
            line.SetResourceReference(Border.BackgroundProperty,"EditorToolAccent");
            Grid.SetColumnSpan(line,2);
            row.Children.Add(line);
            layerRows.Children.Add(row);
        }
        UpdateLayerSelection();
        if(focus!=null)FocusLayer(focus,0);
    }
    void ShowLayerInsert(Grid row,bool above){
        if(insertRow!=null)insertRow.Children[2].Visibility=Visibility.Collapsed;
        insertRow=row;insertAbove=above;
        if(row==null)return;
        var line=(Border)row.Children[2];
        line.VerticalAlignment=above?VerticalAlignment.Top:VerticalAlignment.Bottom;
        line.Visibility=Visibility.Visible;
    }
    void CancelLayerDrag(){
        var owner=gripOwner;gripOwner=null;
        ShowLayerInsert(null,false);
        if(owner!=null && owner.IsMouseCaptured)owner.ReleaseMouseCapture();
    }
    void CloseLayers(){
        if(layers==null)return;
        CancelLayerDrag();
        ((Grid)window.Content).Children.Remove(layers);
        layers=null;layerRows=null;
        PreviewObject(null);
    }
    Drawing LayerFocus(){
        foreach(Grid row in layerRows.Children)
            if(row.IsKeyboardFocusWithin)return (Drawing)row.Tag;
        return null;
    }
    void FocusLayer(Drawing mark,int delta){
        int index=0;
        for(int i=0;i<layerRows.Children.Count;i++)if(((Grid)layerRows.Children[i]).Tag==mark){index=i;break;}
        if(layerRows.Children.Count==0)return;
        var row=(Grid)layerRows.Children[Math.Max(0,Math.Min(layerRows.Children.Count-1,index+delta))];
        ((Button)row.Children[0]).Focus();row.BringIntoView();
    }
    void UpdateLayerSelection(){
        if(layerRows==null)return;
        var selected=SelectedMark;
        foreach(Grid row in layerRows.Children)((Button)row.Children[0]).Tag=row.Tag==selected?"current":null;
    }
    void ChooseLayer(Drawing mark){
        if(drawing || panning || busy || detection!=null || !VisibleLayer(mark) || MarkOf(mark).IsStroke)return;
        if(tool==Eraser)Mode(MarkOf(mark).Tool);
        SetSelection(mark);
        var visible=Rect.Intersect(Doc.Current.Bounds,mark.Bounds);
        if(Doc.Zoom>1){
            var center=visible.TopLeft+new Vector(visible.Width/2,visible.Height/2);
            Doc.Pan+=ViewCenter-viewTransform.Transform(center-new Vector(Doc.Current.Bounds.X,Doc.Current.Bounds.Y));
            UpdateView();
        }
    }
    bool MoveLayer(Drawing mark,Drawing target,bool above){
        if(drawing || panning || busy || detection!=null || entry!=null || mark==target || !VisibleLayer(mark) ||
            !VisibleLayer(target) || MarkOf(mark).IsStroke || Frame.IsCover(mark) && !Doc.Source.Pending.IsCompleted)return false;
        var marks=Doc.Current.Marks;
        int from=marks.IndexOf(mark),to=marks.IndexOf(target);
        if(from<0 || to<0)return false;
        if(above)to++;
        if(from<to)to--;
        int first=Math.Min(from,to),last=Math.Max(from,to);
        bool crossed=false;
        for(int i=first;i<=last;i++)if(i!=from && VisibleLayer(marks[i])){crossed=true;break;}
        if(!crossed)return false;
        var frame=new Frame(Doc.Current);
        frame.Marks.RemoveAt(from);frame.Marks.Insert(to,mark);
        Doc.Selected=MarkOf(mark).Id;
        Apply(frame);
        if(layers!=null)FocusLayer(mark,0);
        return true;
    }
    Drawing Neighbor(Drawing mark,int direction){
        var marks=Doc.Current.Marks;
        for(int i=marks.IndexOf(mark)+direction;i>=0 && i<marks.Count;i+=direction)
            if(VisibleLayer(marks[i]))return marks[i];
        return null;
    }
    bool LayerKey(Key key,ModifierKeys modifiers){
        if(key==Key.Escape && layers!=null){
            if(gripOwner!=null)CancelLayerDrag();
            else{CloseLayers();objects.Focus();}
            return true;
        }
        int step=key==Key.Up?-1:key==Key.Down?1:0;
        var focus=layers==null?null:LayerFocus();
        if(gripOwner!=null)return true;
        if(key==Key.Delete && layers!=null &&
            (focus!=null && focus!=SelectedMark || picture.Candidate!=null && picture.Candidate!=SelectedMark))return true;
        if(focus!=null && modifiers==ModifierKeys.None && (key==Key.Home || key==Key.End)){
            FocusLayer(null,key==Key.Home?0:layerRows.Children.Count-1);return true;
        }
        if(step==0)return false;
        if(modifiers==ModifierKeys.Alt){
            var mark=focus??SelectedMark;
            if(mark==null)return false;
            var neighbor=Neighbor(mark,-step);
            if(neighbor!=null)MoveLayer(mark,neighbor,step<0);
            return true;
        }
        if(focus!=null && modifiers==ModifierKeys.None){
            FocusLayer(focus,step);return true;
        }
        return false;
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
        int current=changeSelected?note.Variant:owner==modes[5]?shapeKind:Variant(variants[0]);
        var menu=Choices(owner,changeSelected?System.Windows.Controls.Primitives.PlacementMode.Top:System.Windows.Controls.Primitives.PlacementMode.Right);
        foreach(int variant in variants){
            int k=variant;
            string label=k==3?Ui.T("Размытие кистью"):k==AutoFind?Ui.T("Авто · Найти и закрыть личные данные"):names[k];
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
        var face=new Grid{Width=38,RenderTransform=railEntry};
        var content=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(7,0,0,0),
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center};
        face.Children.Add(content);
        var button=ButtonAt(tools,names[group],face,delegate{
            Mode(group==3?coverKind:group==5?shapeKind:group);
        });
        button.MinWidth=0;button.Padding=new Thickness(0);button.Margin=new Thickness(0,1,0,1);
        content.Children.Add(new Border{Width=24,Height=24});
        content.Children.Add(new TextBlock{FontSize=13,Margin=new Thickness(9,0,0,0),Visibility=Visibility.Collapsed,
            VerticalAlignment=VerticalAlignment.Center});
        modes[group]=button;
        if(variants.Length==0)return;
        var choices=group==5?shapeChoices:(new[]{group}).Concat(variants).ToArray();
        var corner=Glyph(button,Tabler.VariantCorner,5);
        corner.HorizontalAlignment=HorizontalAlignment.Right;
        corner.VerticalAlignment=VerticalAlignment.Bottom;
        corner.Margin=new Thickness(0,0,2,1);
        corner.RenderTransform=railCorner;
        corner.Opacity=SystemParameters.HighContrast?1:.8;
        face.Children.Add(corner);
        button.PreviewMouseRightButtonDown+=delegate(object s,MouseButtonEventArgs e){
            e.Handled=true;OpenVariants(button,choices);
        };
        button.PreviewMouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(!InCorner(button,e))return;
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
    const double NarrowRail=56,WideRail=148;
    readonly TranslateTransform railCorner=new TranslateTransform();
    readonly ScaleTransform railClip=new ScaleTransform();
    readonly ScaleTransform fitScale=new ScaleTransform();
    readonly TranslateTransform fitOffset=new TranslateTransform();
    // Move only the right clipping edge. Keep rounded highlights inset when
    // the full-width controls are exposed through a partially open rail.
    Geometry RailMask(double right,double height,double radius=0){
        return new RectangleGeometry(new Rect(-WideRail,0,WideRail+right,height),radius,radius){Transform=railCorner};
    }
    void RailLabels(bool show,bool moving=false){
        Get<Border>("rail").Width=show?WideRail:NarrowRail;
        // Captions start at 49 DIP and leave 20 DIP for the variant corner.
        var labelClip=moving?RailMask(WideRail-49-20,40):null;
        var buttonClip=moving?RailMask(WideRail-16,modes[0].Height,7):null;
        var caption=((Panel)fold.Content).Children[1];
        caption.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        caption.Clip=labelClip;
        fold.Clip=moving?RailMask(WideRail-16,fold.Height,7):null;
        foreach(var button in modes)if(button!=null){
            button.Clip=buttonClip;
            var face=(Grid)button.Content;
            face.Width=(show?WideRail:NarrowRail)-18;
            var row=(StackPanel)face.Children[0];
            row.Children[1].Visibility=show?Visibility.Visible:Visibility.Collapsed;
            row.Children[1].Clip=labelClip;
        }
    }
    void FinishFold(){
        var rail=Get<Border>("rail");
        if(rail.Clip==null)return;
        rail.Clip=null;
        viewport.ClipToBounds=true;
        Get<Grid>("photoArea").Clip=null;
        railClip.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        railCorner.BeginAnimation(TranslateTransform.XProperty,null);
        fitScale.BeginAnimation(ScaleTransform.ScaleXProperty,null);
        fitScale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
        fitOffset.BeginAnimation(TranslateTransform.XProperty,null);
        fitOffset.BeginAnimation(TranslateTransform.YProperty,null);
        RailLabels(!compact);
    }
    void FoldRail(){
        ToggleRail(MotionEnabled);
    }
    void ToggleRail(bool animate){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        FinishEntry();
        var rail=Get<Border>("rail");
        double from=rail.Clip==null?rail.Width:railClip.ScaleX;
        double oldLeft=viewport.Margin.Left,scale=Doc.FitScale*fitScale.ScaleX;
        var offset=new Vector(fitOffset.X,fitOffset.Y)+Doc.Pan*fitScale.ScaleX;
        compact=!compact;
        double to=compact?NarrowRail:WideRail;
        viewport.Margin=new Thickness(to+14,14,14,12);
        string label=compact?Ui.T("Показать названия инструментов"):Ui.T("Свернуть до значков");
        fold.ToolTip=label;
        AutomationProperties.SetName(fold,label);
        ((Shape)((Panel)fold.Content).Children[0]).Data=compact?Tabler.SidebarExpand:Tabler.SidebarCollapse;
        if(!animate || from==to){FinishFold();RailLabels(!compact);return;}
        // Refit once. Animate only the reveal and the change of scale, including a quick reversal.
        RailLabels(true,true);
        viewport.UpdateLayout();
        var clip=new RectangleGeometry(new Rect(0,0,1,rail.ActualHeight)){Transform=railClip};
        rail.Clip=clip;
        const int duration=150;
        var sweep=Shots.Arrive(from,to,duration);
        sweep.FillBehavior=FillBehavior.HoldEnd;
        sweep.Completed+=delegate{if(rail.Clip==clip)FinishFold();};
        Shots.StartMotion(railClip,ScaleTransform.ScaleXProperty,sweep);
        Shots.StartMotion(railCorner,TranslateTransform.XProperty,Shots.Arrive(from-WideRail,to-WideRail,duration));
        // At high zoom the image can fill both axes. Clip in window coordinates so
        // its top, right and bottom edges stay fixed while the left one follows the rail.
        var target=new Rect(viewport.Margin.Left,viewport.Margin.Top,viewport.ActualWidth,viewport.ActualHeight);
        var initial=new Rect(target.Left+from-to,target.Top,target.Width+to-from,target.Height);
        var bounds=new RectangleGeometry(target);
        Get<Grid>("photoArea").Clip=bounds;
        viewport.ClipToBounds=false;
        Shots.StartMotion(bounds,RectangleGeometry.RectProperty,new RectAnimation(initial,target,sweep.Duration){EasingFunction=sweep.EasingFunction});
        double ratio=scale/Doc.FitScale;
        var resize=Shots.Arrive(ratio,1,duration);
        Shots.StartMotion(fitScale,ScaleTransform.ScaleXProperty,resize);
        Shots.StartMotion(fitScale,ScaleTransform.ScaleYProperty,resize);
        offset-=Doc.Pan*ratio;
        Shots.StartMotion(fitOffset,TranslateTransform.XProperty,Shots.Arrive(offset.X+(oldLeft-viewport.Margin.Left)*.5,0,duration));
        Shots.StartMotion(fitOffset,TranslateTransform.YProperty,Shots.Arrive(offset.Y,0,duration));
    }
    void LayoutRail(){
        var tools=Get<StackPanel>("tools");
        FinishFold();
        double available=Get<Grid>("workspace").ActualHeight-26-fold.Height;
        double height=Math.Max(0,Math.Min(40,Math.Floor(available/tools.Children.Count)-2));
        foreach(Button button in tools.Children)button.Height=height;
        MoveIndicator(false);
    }
    void ShowTools(){
        for(int i=0;i<modes.Length;i++){
            var button=modes[i];if(button==null)continue;
            int kind=Variant(i);
            bool active=tool==i || i==5 && IsShape(tool) || i==3 && tool==Redact;
            button.Tag=active?"selected":null;
            var face=(Grid)button.Content;
            var row=(StackPanel)face.Children[0];
            var label=(TextBlock)row.Children[1];
            var disk=(Border)row.Children[0];
            label.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
            string title=kind==3?Ui.T("Размыть"):IsShape(kind)?Ui.T("Фигуры"):kind==7?Ui.T("Заливка"):kind==DoubleArrow?Ui.T("Двойная"):names[kind];
            if(Equals(disk.Tag,kind))continue;
            disk.Tag=kind;
            label.Text=title;
            var icon=Glyph(button,glyphs[kind],24,kind==Redact);
            if(kind==Redact && !SystemParameters.HighContrast)icon.Fill=Brushes.Black;
            disk.Child=icon;
            string hint=kind==Eraser?Ui.T("Ластик (E)\nСтирает мазки или целые объекты. Чёрная заливка останется."):
                kind==3?Ui.T("Размытие, заливка и автопоиск личных данных"):IsShape(kind)?Ui.T("Фигуры · ")+names[kind]:names[kind];
            button.ToolTip=hint+(face.Children.Count>1?Ui.T("\nВарианты · нажмите на уголок, ПКМ или →"):"")+
                (kind==3?Ui.T("\nДля личных данных используйте чёрную заливку."):"");
            AutomationProperties.SetHelpText(button,(string)button.ToolTip);
            AutomationProperties.SetName(button,IsShape(kind)?hint:names[kind]);
        }
        MoveIndicator(MotionEnabled);
    }
    bool MotionEnabled {get{return window.IsVisible && Shots.MotionAllowed &&
        !(InputManager.Current.MostRecentInputDevice is KeyboardDevice);}}
    void MoveIndicator(bool animate){
        var bar=Get<StackPanel>("tools");
        var selected=modes[tool==Redact?3:IsShape(tool)?5:tool];
        var indicator=Get<Border>("indicator");
        var offset=(TranslateTransform)indicator.RenderTransform;
        double step=selected.Height+2;
        double top=bar.Children.IndexOf(selected)*step+(step-indicator.Height)/2;
        double from=offset.Y;
        offset.Y=top;
        if(animate && from!=top && Math.Abs(from-top)<=step*1.5)
            Shots.StartMotion(offset,TranslateTransform.YProperty,Shots.Arrive(from,top,110));
        else offset.BeginAnimation(TranslateTransform.YProperty,null);
    }
    static void Reveal(FrameworkElement item,Visibility target,bool animate,double x=2,int ms=100){
        if(item.Visibility==target)return;
        item.Visibility=target;
        var content=item is Button?((Button)item).Content as FrameworkElement:item;
        if(content==null)return;
        if(!animate || target!=Visibility.Visible){Settle(content);return;}
        var shift=new TranslateTransform();
        content.RenderTransform=shift;
        Shots.StartMotion(shift,TranslateTransform.XProperty,Shots.Arrive(x,0,ms));
        Shots.StartMotion(content,UIElement.OpacityProperty,Shots.Arrive(.85,1,ms));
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
        FinishFold();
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
        palette["EditorBackground"]=paint("#E6E8EE","#121319",paper);
        SetEditorBackground();
        palette["EditorText"]=paint("#191B20","#F5F6F8",ink);
        palette["EditorMuted"]=paint("#51555E","#BABEC5",ink);
        palette["EditorStage"]=paint("#DBDEE7","#20212A",SystemColors.ControlBrush);
        palette["EditorStroke"]=paint("#37233446","#32EDF1FF",ink);
        palette["EditorSeparator"]=paint("#402C4053","#3ADEEBFF",ink);
        palette["EditorSwatchEdge"]=paint("#55233446","#4EFFFFFF",ink);
        palette["EditorUnsaved"]=paint("#BE4B18","#FFB18A",ink);
        palette["EditorRim"]=paint("#30233446","#26EDF1FF",ink);
        palette["EditorHover"]=paint("#11152A42","#15FFFFFF",paper);
        palette["EditorSelected"]=paint("#21152A42","#23FFFFFF",SystemColors.HighlightBrush);
        palette["EditorSelectedText"]=paint("#121922","#FFFFFF",SystemColors.HighlightTextBrush);
        palette["EditorToolAccent"]=paint("#155A78","#9AE9F4",SystemColors.HotTrackBrush);
        palette["ToolIndicator"]=high?ink:(Brush)window.Resources["ToolSpectrum"];
        if(high)palette["EditorBar"]=palette["EditorTools"]=palette["EditorRail"]=paper;
        else{
            // The same three stops as the capture panel, opaque over the canvas.
            var bar=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
            var stops=ScreenPick.WavePalette.GlassColors(light);
            for(int i=0;i<stops.Length;i++){
                var stop=(Color)ColorConverter.ConvertFromString(stops[i]);
                stop.A=255;
                bar.GradientStops.Add(new GradientStop(stop,i==1?.65:i/2));
            }
            bar.Freeze();
            palette["EditorBar"]=bar;
            var column=bar.Clone();
            column.EndPoint=new Point(0,1);
            column.Freeze();
            palette["EditorRail"]=column;
            var footer=bar.Clone();
            footer.StartPoint=new Point(1,0);
            footer.EndPoint=new Point(0,0);
            footer.Freeze();
            palette["EditorTools"]=footer;
        }
        if(Doc!=null){FinishToolMotion();UpdateObjectControls();}
    }
    void SetEditorBackground(){
        if(editorTarget!=null)editorTarget.BackgroundColor=((SolidColorBrush)palette["EditorBackground"]).Color;
    }
    internal static void Practice(Window owner,BitmapSource pixels,Action<BitmapSource> copied){
        if(owner==null)throw new ArgumentNullException("owner");
        if(pixels==null)throw new ArgumentNullException("pixels");
        if(copied==null)throw new ArgumentNullException("copied");
        if(!pixels.IsFrozen){pixels=pixels.CloneCurrentValue();pixels.Freeze();}
        var editor=new Editor(new[]{new Shots.Shot(pixels)},true);
        editor.ToggleRail(false);
        editor.Mode(1);
        editor.window.Owner=owner;
        editor.window.ShowInTaskbar=false;
        editor.window.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        if(editor.window.ShowDialog()==true && editor.practiceResult!=null)copied(editor.practiceResult);
    }
    static bool ClipboardCommand(ICommand command){
        return command==ApplicationCommands.Copy || command==ApplicationCommands.Cut || command==ApplicationCommands.Paste;
    }
    internal static void PracticeInput(TextBox input){
        input.AllowDrop=false;
        input.ContextMenu=null;
        CommandManager.AddPreviewCanExecuteHandler(input,(s,e)=>{
            if(ClipboardCommand(e.Command)){e.CanExecute=false;e.Handled=true;}
        });
        CommandManager.AddPreviewExecutedHandler(input,(s,e)=>{if(ClipboardCommand(e.Command))e.Handled=true;});
        // Dragging a selection out of a TextBox bypasses the Copy command.
        DataObject.AddCopyingHandler(input,(s,e)=>e.CancelCommand());
        DataObject.AddPastingHandler(input,(s,e)=>e.CancelCommand());
    }
    public Editor(Shots.Shot[] group):this(group,false){}
    Editor(Shots.Shot[] group,bool practice){
        this.practice=practice;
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
            if(practice){closing=true;CloseLayers();StopDetection();}
            confirmation.Stop();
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
        AutomationProperties.SetLiveSetting(tip,AutomationLiveSetting.Polite);
        confirmation.Tick+=delegate{Tell(ToolHint);};
        viewport=Get<Canvas>("fit");
        viewport.RenderTransform=new TransformGroup{Children={fitScale,fitOffset}};
        stage=Get<Canvas>("stage");
        stage.RenderTransform=viewTransform;
        stage.Focusable=true;KeyboardNavigation.SetIsTabStop(stage,false);
        picture.IsHitTestVisible=false;
        stage.Children.Add(picture);
        stage.Children.Add(picture.Live);
        stage.Children.Add(footprint);
        var gallery=Get<StackPanel>("gallery");
        if(practice){
            window.Title=Ui.T("Учебный снимок");
            var label=new TextBlock{Text=Ui.T("Тяните к вершине   ·   Ctrl + C для возврата"),TextTrimming=TextTrimming.CharacterEllipsis,
                VerticalAlignment=VerticalAlignment.Center};
            label.SetResourceReference(TextBlock.ForegroundProperty,"EditorMuted");
            gallery.Children.Add(label);
        }else if(docs.Length==1)Get<Border>("strip").Visibility=Visibility.Collapsed;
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
            doc.Tab=ButtonAt(gallery,Ui.T("Снимок ")+(i+1),tabBody,delegate{Select(doc);});
            doc.Tab.Padding=new Thickness(6,0,6,0);doc.Tab.Margin=new Thickness(1,0,1,0);doc.Tab.Height=36;
            doc.UpdateTab();
        }
        window.Icon=Logo();
        favorite=exportButtons[0]=Icon(actions,Ui.T("Сохранить копию в «Избранное»"),Tabler.Star,
            delegate{Save(false,true);},null,24);
        favorite.Margin=new Thickness(0,0,8,0);
        exportButtons[2]=Icon(actions,Ui.T("Сохранить как… (Ctrl+Shift+S)"),Tabler.Download,
            delegate{Save(true);},null,24);
        if(practice)favorite.Visibility=exportButtons[2].Visibility=Visibility.Collapsed;
        var copy=exportButtons[1]=Icon(actions,practice?Ui.T("Копировать в урок (Ctrl+C)"):Ui.T("Копировать (Ctrl+C)"),Tabler.Copy,
            Copy,null,24);
        foreach(var button in exportButtons){button.MinWidth=37;button.Height=34;}
        copy.Margin=new Thickness(5,0,2,0);
        copy.Tag="primary";
        Gap(actions);
        if(!practice)Icon(actions,Ui.T("Свернуть окно"),Tabler.Minus,delegate{window.WindowState=WindowState.Minimized;},null,11);
        var maximize=Icon(actions,Ui.T("Развернуть"),Tabler.Square,Maximize,null,11);
        window.StateChanged+=delegate{
            bool full=window.WindowState==WindowState.Maximized;
            ((Shape)((Panel)maximize.Content).Children[0]).Data=full?Tabler.Copy:Tabler.Square;
            maximize.ToolTip=full?Ui.T("Восстановить"):Ui.T("Развернуть");
            AutomationProperties.SetName(maximize,(string)maximize.ToolTip);
        };
        Icon(actions,Ui.T("Закрыть (Esc)"),Tabler.Close,window.Close,null,11);
        Get<DockPanel>("title").MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.ClickCount==2)Maximize();
            else if(e.LeftButton==MouseButtonState.Pressed)window.DragMove();
        };
        var history=Get<StackPanel>("history");
        undo=Icon(history,Ui.T("Отменить (Ctrl+Z)"),Tabler.Undo,delegate{History(false);},null,24);
        redo=Icon(history,Ui.T("Повторить (Ctrl+Y или Ctrl+Shift+Z)"),Tabler.Redo,delegate{History(true);},null,24);
        Gap(history);
        objects=Icon(history,Ui.T("Слои · наведите на строку, чтобы найти объект на снимке"),Tabler.Layers,
            OpenObjects,Ui.T("Слои"),24);
        AutomationProperties.SetName(objects,Ui.T("Слои"));
        var more=Glyph(objects,Tabler.ChevronDown,10);
        more.Margin=new Thickness(7,0,1,0);
        ((StackPanel)objects.Content).Children.Add(more);
        Rail(0,Marker);
        Rail(1,DoubleArrow,StraightLine);
        Rail(5,6);
        Rail(2);
        Rail(3,Redact,AutoFind);
        Rail(Eraser);
        AutomationProperties.SetAcceleratorKey(modes[Eraser],"E");
        Rail(4);
        fold=Icon(Get<StackPanel>("railFooter"),Ui.T("Показать названия инструментов"),Tabler.SidebarExpand,FoldRail,Ui.T("Свернуть"),15);
        var foldLabel=(TextBlock)((Panel)fold.Content).Children[1];
        foldLabel.Margin=new Thickness(13,0,0,0);
        foldLabel.Visibility=Visibility.Collapsed;
        fold.Padding=new Thickness(11.5,0,0,0);
        fold.HorizontalContentAlignment=HorizontalAlignment.Left;
        fold.Height=36;
        fold.SetResourceReference(Button.ForegroundProperty,"EditorMuted");
        var settings=Get<StackPanel>("settings");
        toolSettingsHint=new TextBlock{FontSize=13,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,10,0)};
        settings.Children.Add(toolSettingsHint);
        fillShape=new CheckBox{Content=Ui.T("Заполнить"),Margin=new Thickness(6,0,3,0),VerticalAlignment=VerticalAlignment.Center};
        fillShape.SetResourceReference(Control.ForegroundProperty,"EditorText");
        fillShape.Click+=delegate{SetShapeFill(fillShape.IsChecked==true);};
        settings.Children.Add(fillShape);
        for(int i=0;i<colors.Length;i++){
            int k=i;
            var ring=new Border{Child=InkDot(i),Padding=new Thickness(3),BorderThickness=new Thickness(1.5),CornerRadius=new CornerRadius(14)};
            var swatch=ButtonAt(settings,inkNames[i],ring,delegate{Tint(k);});
            swatch.MinWidth=29;swatch.Padding=new Thickness(0);
            swatches.Add(swatch);
        }
        moreColors=Icon(settings,Ui.T("Ещё оттенки"),Tabler.Dots,delegate{
            if(!busy && !drawing && !panning && detection==null)ColorMenu().IsOpen=true;
        },null,17);
        var sizes=new StackPanel{Orientation=Orientation.Horizontal};
        sizeGroup=new ScreenPick.SmoothBorder{Child=sizes,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(7)};
        sizeGroup.SetResourceReference(Border.BorderBrushProperty,"EditorStroke");
        sizeGroup.SetResourceReference(Border.BackgroundProperty,"EditorBackground");
        settings.Children.Add(sizeGroup);
        smaller=ButtonAt(sizes,Ui.T("Уменьшить размер"),null,delegate{AdjustSize(-1);});
        thickness=ButtonAt(sizes,Ui.T("Выбрать следующий размер"),"",delegate{AdjustSize(0);});
        var diameter=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        diameterInput=new TextBox{Width=32,MaxLength=3,FontSize=12,TextAlignment=TextAlignment.Center,
            Background=Brushes.Transparent,BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(0,3,0,3),
            ToolTip=Ui.T("Диаметр ластика от 1 до 256 пикселей")};
        if(practice)PracticeInput(diameterInput);
        diameterInput.SetResourceReference(Control.ForegroundProperty,"EditorText");
        diameterInput.SetResourceReference(Control.BorderBrushProperty,"EditorToolAccent");
        AutomationProperties.SetName(diameterInput,(string)diameterInput.ToolTip);
        diameterInput.GotKeyboardFocus+=delegate{diameterInput.SelectAll();};
        diameterInput.LostKeyboardFocus+=delegate{CommitDiameter();};
        diameter.Children.Add(diameterInput);
        diameter.Children.Add(new TextBlock{Text="px",FontSize=12,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(2,0,4,0)});
        sizes.Children.Add(diameter);
        larger=ButtonAt(sizes,Ui.T("Увеличить размер"),null,delegate{AdjustSize(1);});
        foreach(var button in new[]{smaller,thickness,larger}){
            button.MinWidth=button==thickness?52:27;
            button.Tag="step";button.Height=33;button.Padding=new Thickness(2,0,2,0);
            if(button==thickness){button.FontSize=12;continue;}
            var sign=Glyph(button,button==smaller?Tabler.Minus:Tabler.Plus,10);
            button.Content=sign;
        }
        for(int i=0;i<eraserModes.Length;i++){
            bool whole=i==1;
            var choice=ButtonAt(settings,whole?Ui.T("Удалить стрелки, линии, фигуры и текст целиком"):
                Ui.T("Стереть кисть, маркер и размытие. На месте размытия станет виден снимок."),
                new TextBlock{Text=whole?Ui.T("Объекты"):Ui.T("Мазки")},delegate{
                    if(drawing || panning || busy || detection!=null)return;
                    eraseObjects=whole;UpdateObjectControls();Tell(ToolHint);
                });
            choice.FontSize=13;
            eraserModes[i]=choice;
        }
        string[] levels={Ui.T("Слабо"),Ui.T("Средне"),Ui.T("Сильно")};
        for(int i=0;i<levels.Length;i++){
            int k=i;
            strengths[i]=ButtonAt(settings,Ui.T("Размытие · ")+levels[i],new TextBlock{Text=levels[i]},delegate{SetBlur(k);});
            strengths[i].Padding=new Thickness(8,0,8,0);
            strengths[i].FontSize=13;
        }
        objectStyle=Icon(settings,Ui.T("Вид объекта"),glyphs[1],delegate{
            var note=MarkOf(SelectedMark);
            if(note!=null)OpenVariants(objectStyle,note.Tool==1?new[]{1,DoubleArrow,StraightLine}:shapeChoices);
        },null,15);
        var caret=Glyph(objectStyle,Tabler.ChevronDown,9);
        caret.Margin=new Thickness(6,0,0,0);
        ((Panel)objectStyle.Content).Children.Add(caret);
        backdrop=Icon(settings,Ui.T("Фон подписи"),Tabler.TextSquare,ToggleBackdrop,null,18);
        editLabel=Icon(settings,Ui.T("Изменить подпись (Enter)"),Tabler.Pencil,delegate{EditSelectedText();},null,16);
        remove=Icon(settings,Ui.T("Удалить объект (Delete)"),Tabler.Trash,RemoveSelection,null,16);
        var status=Get<TextBlock>("size");
        status.SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            // Hidden retains the grid slot so the hint can reappear when the palette shrinks.
            status.Visibility=e.NewSize.Width<170?Visibility.Hidden:Visibility.Visible;
        };
        ((FrameworkElement)window.Content).SizeChanged+=delegate(object sender,SizeChangedEventArgs e){
            double w=e.NewSize.Width;
            if(layers!=null)layers.MaxHeight=LayerHeight(e.NewSize.Height);
            bool narrow=w<850;
            zoomSlider.Width=narrow?62:96;
            Get<ColumnDefinition>("zoomColumn").MinWidth=narrow?136:177;
            double room=w+(docs.Length==1?150:docs.Length==2?46:0);
            var wide=room>=760?Visibility.Visible:Visibility.Collapsed;
            ((StackPanel)objects.Content).Children[1].Visibility=more.Visibility=wide;
            foreach(var doc in docs)if(doc.Tab!=null){
                doc.TabNumber.Visibility=w<960?Visibility.Collapsed:Visibility.Visible;
                doc.Thumbnail.Margin=new Thickness(w<960?0:18,0,0,0);
                doc.Thumbnail.Width=w<760?24:38;
            }
            LayoutProperties(w);
        };
        Get<Grid>("workspace").SizeChanged+=delegate{LayoutRail();};
        var zoomBar=Get<StackPanel>("zoomTools");
        zoomSlider=Get<Slider>("zoomSlider");
        zoomSlider.ValueChanged+=delegate{
            double zoom=Math.Pow(2,zoomSlider.Value);
            if(Doc!=null && Math.Abs(zoom-Doc.Zoom)>.000001)
                ZoomAt(ViewCenter,zoom/Doc.Zoom);
        };
        zoomReset=Icon(zoomBar,Ui.T("Вписать снимок в окно (Ctrl+0)"),Tabler.Search,ResetView,null,15);
        zoomLevel=new TextBlock{Width=42,Margin=new Thickness(4,0,0,0),FontSize=12,VerticalAlignment=VerticalAlignment.Center,
            TextAlignment=TextAlignment.Center};
        ((StackPanel)zoomReset.Content).Children.Add(zoomLevel);
        zoomReset.Padding=new Thickness(4,0,4,0);
        viewport.SizeChanged+=delegate(object sender,SizeChangedEventArgs e){Refit(e.PreviousSize);};
        viewport.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
            if(entry!=null)return;
            ZoomAt(e.GetPosition(viewport),Math.Pow(2,e.Delta/960.0));e.Handled=true;
        };
        viewport.PreviewMouseDown+=StartPan;
        viewport.MouseMove+=MovePan;
        viewport.PreviewMouseUp+=delegate(object sender,MouseButtonEventArgs e){
            if(e.ChangedButton==MouseButton.Middle && panning){EndPan(false);e.Handled=true;}
        };
        viewport.LostMouseCapture+=delegate{if(panning && !viewport.IsMouseCaptured)EndPan(true);};
        stage.MouseLeftButtonDown+=Start;
        stage.MouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(tool==Eraser || entry!=null || drawing || panning || busy || detection!=null)return;
            ObjectPart part;
            var target=FindObject(Location(e),out part,false,true);
            if(target==null)return;
            var menu=ObjectMenu(target,false);
            if(menu==null)return;
            e.Handled=true;
            stage.Focus();
            menu.IsOpen=true;
        };
        stage.MouseMove+=Move;
        stage.MouseLeave+=delegate{footprint.Visibility=Visibility.Collapsed;};
        stage.MouseLeftButtonUp+=Finish;
        stage.LostMouseCapture+=delegate{if(drawing && !stage.IsMouseCaptured)Cancel();};
        window.Deactivated+=delegate{CloseLayers();if(drawing)Cancel();EndPan(true);clickedCover=null;};
        window.PreviewKeyDown+=Keys;
        window.Closing+=Closing;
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
        window.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs e){
            FinishEntry();
            if(layers!=null && !new Rect(layers.RenderSize).Contains(e.GetPosition(layers)) &&
                !new Rect(objects.RenderSize).Contains(e.GetPosition(objects)))CloseLayers();
            var owner=dismissedOwner;
            dismissedOwner=null;
            if(owner==null || e.Timestamp!=dismissedAt || e.ChangedButton!=dismissedButton)return;
            var hit=e.OriginalSource as Visual;
            if(hit!=owner && (hit==null || !owner.IsAncestorOf(hit)))return;
            if(e.ChangedButton==MouseButton.Right || e.ChangedButton==MouseButton.Left &&
                (owner==objectStyle || owner==moreColors || InCorner(owner,e)))e.Handled=true;
        };
    }
    public void Show(){window.Show();window.Activate();}
    internal void Close(){window.Close();}
    static bool MissingCopy(FileInfo file){
        try{return !Shots.Current(file);}
        catch(IOException){return true;}
        catch(UnauthorizedAccessException){return true;}
        catch(System.Security.SecurityException){return true;}
    }
    async Task<bool> VerifyCopies(FileInfo[] files){
        await Task.Yield(); // A second Close must run after the first Closing event returns.
        var read=Task.Run(()=>files.Where(MissingCopy).ToArray());
        if(await Task.WhenAny(read,Task.Delay(1500))!=read)return false;
        var missing=await read;
        if(missing.Length==0)return true;
        bool intact=true;
        foreach(var doc in docs){
            bool dirty=doc.Dirty;
            if(missing.Contains(doc.SavedFile)){doc.Saved=null;doc.SavedFile=null;}
            var copy=doc.Current.Favorite;
            if(copy!=null && missing.Contains(copy.File)){
                doc.Current.Favorite=null;
                Shots.FavoriteChanged(doc.Source,copy.File,null);
            }
            if(!dirty && doc.Dirty)intact=false;
            doc.UpdateTab();
        }
        Refresh();
        return intact;
    }
    async void Closing(object sender,System.ComponentModel.CancelEventArgs e){
        if(closing || practice)return;
        if(drawing || panning){Cancel();EndPan(true);e.Cancel=true;return;}
        if(busy){e.Cancel=true;return;}
        bool textReady=CommitText();
        // Recheck explicit saves even when another tab already requires confirmation.
        var files=docs.SelectMany(d=>new[]{d.Saved==d.Current?d.SavedFile:null,
            d.Current.Favorite==null?null:d.Current.Favorite.File}).Where(f=>f!=null).ToArray();
        bool verified=true;
        if(files.Length!=0){
            e.Cancel=true;
            StopDetection();
            Wait(true);
            try{verified=await VerifyCopies(files);}
            finally{Wait(false);}
        }
        if((!verified || !textReady || docs.Any(d=>d.Dirty)) && MessageBox.Show(window,
            (verified?Ui.T("Изменения не сохранены. "):Ui.T("Не удалось подтвердить сохранение всех правок. "))+
            Ui.T("Закрыть редактор и потерять правки?"),"ScreenPick",
            MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes){
            e.Cancel=true;
            return;
        }
        CloseLayers();StopDetection();closing=true;
        if(files.Length!=0)window.Close();
    }
    void Maximize(){window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;}
    void Tell(string text){
        confirmation.Stop();
        var hint=ToolHint;
        tip.Text=text;tip.ToolTip=text;
        Get<Border>("message").Visibility=text==hint?Visibility.Collapsed:Visibility.Visible;
        toolSettingsHint.ToolTip=hint;
        var status=Get<TextBlock>("size");
        var area=Doc.Current.Bounds;
        string dimensions=area.Width+" × "+area.Height+" px";
        bool editable=Doc.Current.Marks.Any(m=>VisibleLayer(m) && !MarkOf(m).IsStroke);
        status.Text=tool==Eraser?(eraseObjects?Ui.T("Чёрная заливка защищена"):Ui.T("Стирание раскроет детали")):
            editable?Ui.T("ПКМ по объекту — действия"):dimensions;
        status.ToolTip=dimensions+(Doc.Dirty?Ui.T(" · Есть правки"):"")+"\n"+hint;
    }
    void Select(Document item){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        CloseLayers();
        Cancel();
        picture.Doc=item;
        foreach(var doc in docs)if(doc.Tab!=null)doc.Tab.Tag=item==doc?"current":null;
        Refresh();
        if(tool==3 && window.IsVisible)Doc.Current.PrepareBlur(Doc.Source.Image);
    }
    void Mode(int index){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        FinishEntry();
        Cancel();tool=index;
        if(!MatchesTool(MarkOf(SelectedMark)))Doc.Selected=null;
        if(IsShape(tool))shapeKind=tool;
        coverKind=tool==Redact?Redact:3;
        ShowTools();
        footprint.Visibility=Visibility.Collapsed;
        stage.Cursor=tool==2?Cursors.IBeam:Cursors.Cross;
        UpdateObjectControls(MotionEnabled);
        Tell(ToolHint);
        if(tool==3 && window.IsVisible)Doc.Current.PrepareBlur(Doc.Source.Image);
    }
    string ToolHint {
        get {
            var mark=MarkOf(SelectedMark);
            if(mark!=null){
                if(mark.IsText)return Ui.T("Дважды щёлкните, чтобы изменить текст.");
                if(mark.Tool==1)return Ui.T("Потяните за линию или за конец стрелки.");
                if(mark.Tool==Redact)return Ui.T("При перемещении прежнее место откроется.");
                return Ui.T("Потяните за угол, чтобы изменить размер.");
            }
            if(tool==Eraser)return (string)eraserModes[eraseObjects?1:0].ToolTip;
            if(tool==Redact)return Ui.T("Обведите область. Двойной щелчок снимает заливку.");
            if(tool==3)return Ui.T("Для личных данных выберите заливку правой кнопкой мыши.");
            if(tool==2)return Ui.T("Enter завершает ввод. Shift+Enter добавляет строку.");
            if(tool==4)return Ui.T("Выделите область, которую хотите оставить.");
            if(tool==0)return Ui.T("E — стереть часть мазка. Ctrl+Z — отменить мазок.");
            if(tool==5 || tool==6)return Ui.T("Зажмите Shift перед рисованием для круга или квадрата.");
            return Ui.T("Чтобы выбрать другой объект, нажмите Ctrl и щёлкните по нему.");
        }
    }
    Border InkDot(int index){
        var dot=new Border{Width=18,Height=18,Background=colors[index],CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1)};
        dot.SetResourceReference(Border.BorderBrushProperty,"EditorSwatchEdge");
        return dot;
    }
    ContextMenu ColorMenu(){
        var menu=Choices(moreColors,System.Windows.Controls.Primitives.PlacementMode.Top);
        for(int i=0;i<swatches.Count;i++){
            if(swatches[i].Visibility==Visibility.Visible)continue;
            int k=i;
            var item=new MenuItem{Header=inkNames[k],Icon=InkDot(k),Style=(Style)window.FindResource("Choice"),
                MinWidth=150,Cursor=Cursors.Hand};
            AutomationProperties.SetName(item,inkNames[k]);
            item.Click+=delegate{Tint(k);};
            menu.Items.Add(item);
        }
        menu.Opened+=delegate{if(menu.Items.Count!=0)((MenuItem)menu.Items[0]).Focus();};
        return menu;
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
        return mark!=null && !mark.IsStroke && tool==mark.Tool;
    }
    Drawing SelectedMark {
        get {
            if(tool==Eraser || Doc.Selected==null)return null;
            return Doc.Current.Marks.Find(drawing=>{
                var mark=MarkOf(drawing);
                return mark!=null && !mark.IsStroke && mark.Id==Doc.Selected && drawing.Bounds.IntersectsWith(Doc.Current.Bounds);
            });
        }
    }
    void SetSelection(Drawing selected){
        var mark=MarkOf(selected);
        Doc.Selected=mark==null || mark.IsStroke?null:mark.Id;
        footprint.Visibility=Visibility.Collapsed;
        UpdateObjectControls(MotionEnabled);Tell(ToolHint);
        UpdateLayerSelection();
    }
    void CommitDiameter(){
        int number;
        if(int.TryParse(diameterInput.Text,out number))eraserDiameter=Math.Max(1,Math.Min(256,number));
        diameterInput.Text=eraserDiameter.ToString();
        if(tool==Eraser)UpdateObjectControls();
    }
    void AdjustSize(int direction){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        if(SelectedMark!=null){AdjustSelectionSize(direction==0?1:direction);return;}
        if(tool==Eraser)eraserDiameter=Math.Max(1,Math.Min(256,eraserDiameter+direction));
        else weight=direction==0?(weight+1)%3:Math.Max(0,Math.Min(2,weight+direction));
        UpdateObjectControls();
    }
    void LayoutProperties(double width,bool animate=false){
        bool needsLabel=sizeGroup.Visibility==Visibility.Collapsed || tool==Eraser;
        toolSettingsHint.Visibility=width<880 && !needsLabel?Visibility.Collapsed:Visibility.Visible;
        bool shape=fillShape.Visibility==Visibility.Visible;
        bool extra=shape || backdrop.Visibility==Visibility.Visible || remove.Visibility==Visibility.Visible;
        bool folded=activeInk.HasValue && extra && width<(shape?1024:940);
        for(int i=0;i<swatches.Count;i++){
            var button=swatches[i];
            // Keep the active shade on the bar, with its partner in the overflow menu.
            bool show=activeInk.HasValue && (!folded || (i%2==0?activeInk!=i+1:activeInk==i));
            button.Margin=new Thickness(!folded && i>0 && i%2==0?9:0,0,0,0);
            Reveal(button,show?Visibility.Visible:Visibility.Collapsed,animate);
            ((Border)button.Content).BorderBrush=i==activeInk?
                (highContrast?SystemColors.WindowTextBrush:(Brush)palette["EditorSelectedText"]):Brushes.Transparent;
        }
        Reveal(moreColors,folded?Visibility.Visible:Visibility.Collapsed,animate);
    }
    void UpdateObjectControls(bool animate=false){
        var selected=SelectedMark;
        picture.Selection=selected;
        picture.InvalidateVisual();
        var note=MarkOf(selected);
        int kind=note==null?Variant(tool):note.Variant;
        bool text=kind==2;
        bool erasing=kind==Eraser;
        bool hasInk=kind!=3 && kind!=4 && kind!=Redact && !erasing;
        toolSettingsHint.Text=erasing?(eraseObjects?Ui.T("Удалить целиком"):Ui.T("Кисть, маркер и размытие")):
            kind==3?Ui.T("Размытие"):kind==4?Ui.T("Выделите область обрезки"):
            kind==Redact?(selected==null?Ui.T("Двойной щелчок снимает заливку"):Ui.T("Перемещение откроет прежнее место")):
            kind==DoubleArrow?Ui.T("Двойная"):kind==5?Ui.T("Рамка"):names[kind];
        Reveal(objectStyle,selected!=null && (kind==1 || kind==DoubleArrow || kind==StraightLine || IsShape(kind))?
            Visibility.Visible:Visibility.Collapsed,animate);
        fillShape.Visibility=IsShape(kind)?Visibility.Visible:Visibility.Collapsed;
        fillShape.IsChecked=note==null?withFill:note.Filled;
        if(objectStyle.Visibility==Visibility.Visible && !Equals(objectStyle.Tag,kind)){
            objectStyle.Tag=kind;
            ((Shape)((Panel)objectStyle.Content).Children[0]).Data=glyphs[kind];
            objectStyle.ToolTip=Ui.T("Изменить вид · ")+names[kind];
            AutomationProperties.SetName(objectStyle,(string)objectStyle.ToolTip);
        }
        for(int i=0;i<strengths.Length;i++){
            Reveal(strengths[i],kind==3?Visibility.Visible:Visibility.Collapsed,animate);
            strengths[i].Tag=i==(note==null?blur:note.Kind)?"selected":null;
        }
        for(int i=0;i<eraserModes.Length;i++){
            Reveal(eraserModes[i],erasing?Visibility.Visible:Visibility.Collapsed,animate);
            eraserModes[i].Tag=eraseObjects==(i==1)?"selected":null;
        }
        Reveal(backdrop,text?Visibility.Visible:Visibility.Collapsed,animate);
        bool filled=note==null?withBackdrop:note.Backdrop;
        backdrop.Tag=filled?"selected":null;
        backdrop.ToolTip=filled?Ui.T("Убрать фон подписи"):Ui.T("Добавить фон подписи");
        AutomationProperties.SetName(backdrop,(string)backdrop.ToolTip);
        Reveal(editLabel,selected!=null && text?Visibility.Visible:Visibility.Collapsed,animate);
        Reveal(remove,selected!=null?Visibility.Visible:Visibility.Collapsed,animate);
        sizeGroup.Visibility=hasInk || kind==3 || erasing?Visibility.Visible:Visibility.Collapsed;
        thickness.Visibility=erasing?Visibility.Collapsed:Visibility.Visible;
        ((Panel)diameterInput.Parent).Visibility=erasing?Visibility.Visible:Visibility.Collapsed;
        if(erasing && !diameterInput.IsKeyboardFocused)diameterInput.Text=eraserDiameter.ToString();
        // Leave the shared inset untouched at either end of the properties bar.
        sizeGroup.Margin=new Thickness(hasInk || erasing?6:0,0,kind==3 || erasing || text || selected!=null?6:0,0);
        activeInk=hasInk?(note==null?color:Array.IndexOf<Brush>(colors,note.Ink)):(int?)null;
        LayoutProperties(((FrameworkElement)window.Content).ActualWidth,animate);
        thickness.ToolTip=text?Ui.T("Размер подписи"):kind==3?Ui.T("Диаметр размытия"):Ui.T("Толщина линии");
        double size=note!=null?note.Size:text?TextSize:Width;
        smaller.IsEnabled=erasing?eraserDiameter>1:note==null?weight>0:size>(text?7:1);
        larger.IsEnabled=erasing?eraserDiameter<256:note==null?weight<2:size<note.MaxSize;
        ShowThickness(size);
    }
    void ShowThickness(double size){
        thickness.Content=Math.Round(size,1)+" px";
        AutomationProperties.SetName(thickness,thickness.ToolTip+" · "+thickness.Content);
    }
    void ReplaceMark(Drawing previous,Drawing next){
        int index=Doc.Current.Marks.IndexOf(previous);
        if(index<0 || previous==next || next==null)return;
        next.Freeze();
        var frame=new Frame(Doc.Current);
        frame.Marks[index]=next;
        Apply(frame);
    }
    void SetShapeFill(bool filled){
        if(busy || drawing || panning || detection!=null || !CommitText())return;
        var selected=SelectedMark;
        var mark=MarkOf(selected);
        if(mark!=null && !IsShape(mark.Tool) || mark==null && !IsShape(tool))return;
        withFill=filled;
        if(mark!=null && mark.Filled!=filled){
            var note=mark.Copy();note.Filled=filled;
            ReplaceMark(selected,DrawMark(note));
        }else UpdateObjectControls();
    }
    void AdjustSelectionSize(int direction){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        if(selected==null)return;
        var note=MarkOf(selected).Copy();
        if(note.Tool==Redact)return;
        double step=note.IsText?2:1;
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
            if(bounds.Width>area.Width || bounds.Height>area.Height){Tell(Ui.T("Подпись этого размера не помещается."));return;}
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
        else if(IsShape(mark.Tool) && IsShape(kind))note.Tool=kind;
        else return;
        ReplaceMark(selected,DrawMark(note));
    }
    void SetBlur(int level){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        blur=level;Mode(3);
    }
    void RemoveSelection(){
        if(drawing || panning || busy || detection!=null || entry!=null)return;
        var selected=SelectedMark;
        if(selected==null || Frame.IsCover(selected) && !Doc.Source.Pending.IsCompleted)return;
        var frame=new Frame(Doc.Current);
        frame.Marks.Remove(selected);
        Apply(frame);
    }
    void Refresh(){
        var area=Doc.Current.Bounds;
        stage.Width=picture.Width=picture.Live.Width=area.Width;
        stage.Height=picture.Height=picture.Live.Height=area.Height;
        UpdateView();
        UpdateObjectControls();
        Doc.UpdateTab();
        bool marked=Doc.Current.Favorite!=null && Doc.Current.Favorite.Starred;
        favorite.Tag=marked?"selected":null;
        var star=(Shape)((Panel)favorite.Content).Children[0];
        if(marked)star.SetBinding(Shape.FillProperty,new System.Windows.Data.Binding("Foreground"){Source=favorite});
        else star.ClearValue(Shape.FillProperty);
        favorite.ToolTip=marked?Ui.T("Удалить из избранного и оставить в снимках"):Ui.T("Добавить в избранное");
        AutomationProperties.SetName(favorite,(string)favorite.ToolTip);
        AutomationProperties.SetItemStatus(favorite,marked?Ui.T("В избранном"):"");
        UpdateActions();
        Tell(ToolHint);
        RefreshLayers();
    }
    void UpdateActions(){
        bool idle=!busy && detection==null;
        bool dragging=drawing || panning;
        foreach(var button in exportButtons)SetAction(button,idle && (!practice || button==exportButtons[1]),dragging);
        Get<StackPanel>("tools").IsEnabled=idle;
        SetAction(fold,idle,dragging);
        SetAction(objects,idle && Doc.Current.Marks.Count>0,dragging);
        Get<StackPanel>("settings").IsEnabled=idle;
        Get<StackPanel>("gallery").IsEnabled=idle;
        SetAction(undo,idle && Doc.Undo.Count>0,dragging);
        SetAction(redo,idle && Doc.Redo.Count>0,dragging);
        zoomReset.IsEnabled=zoomSlider.IsEnabled=idle && !dragging;
        zoomSlider.Value=Math.Log(Doc.Zoom,2);
        zoomLevel.Text=(Doc.Zoom*100).ToString(Doc.Zoom<.2?"0.#":"0")+"%";
        AutomationProperties.SetItemStatus(zoomSlider,zoomLevel.Text);
    }
    static void SetAction(Button button,bool available,bool dragging){
        ScreenPick.EditorAppearance.SetKeepAvailableAppearance(button,available && dragging);
        button.IsEnabled=available && !dragging;
    }
    void Apply(Frame frame){
        if(Doc.Current.Bounds!=frame.Bounds){Doc.Zoom=1;Doc.Pan=new Vector();}
        Doc.Current.PassBlurTo(frame);
        Doc.Undo.Push(Doc.Current);Doc.Current=frame;Doc.Redo.Clear();
        if(!practice)Shots.Remember(Doc.Source,frame);
        Refresh();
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
        Doc.Current.PassBlurTo(frame);
        if(Doc.Current.Bounds!=frame.Bounds){Doc.Zoom=1;Doc.Pan=new Vector();}
        Doc.Current=frame;
        if(!practice)Shots.Remember(Doc.Source,Doc.Current);
        Refresh();
    }
    bool PracticeExportKey(Key key,ModifierKeys modifiers){
        return practice && (modifiers&ModifierKeys.Control)!=0 && (key==Key.C || key==Key.S);
    }
    void Keys(object sender,KeyEventArgs e){
        FinishToolMotion();
        if(diameterInput.IsKeyboardFocused && !PracticeExportKey(e.Key,Keyboard.Modifiers)){
            if(e.Key==Key.Escape || e.Key==Key.Enter){
                if(e.Key==Key.Escape)diameterInput.Text=eraserDiameter.ToString();
                stage.Focus();e.Handled=true;
            }
            return;
        }
        if(Keyboard.FocusedElement==stage && SelectedMark!=null && !drawing && !panning && !busy && detection==null &&
            (e.Key==Key.Apps || e.Key==Key.F10 && Keyboard.Modifiers==ModifierKeys.Shift)){
            var menu=ObjectMenu(SelectedMark,true);
            if(menu!=null){e.Handled=true;menu.IsOpen=true;return;}
        }
        if(e.Key==Key.Enter && Keyboard.FocusedElement is Button && !drawing && !panning && !busy && !e.IsRepeat)return;
        e.Handled=HandleKey(e.Key==Key.System?e.SystemKey:e.Key,Keyboard.Modifiers,e.IsRepeat);
    }
    bool HandleKey(Key key,ModifierKeys modifiers,bool repeat){
        if(busy){
            if(practice && key==Key.Escape && !repeat)window.Close();
            return true;
        }
        bool ctrl=(modifiers&ModifierKeys.Control)!=0;
        if(entry==null && !drawing && !panning && detection==null && LayerKey(key,modifiers))return true;
        if(PracticeExportKey(key,modifiers)){
            if(key==Key.C && modifiers==ModifierKeys.Control && !repeat)Copy();
            return true;
        }
        // A held key must not export when detection finishes, or close the editor after cancelling it.
        if(repeat && (key==Key.Escape || key==Key.Enter && !modifiers.HasFlag(ModifierKeys.Shift) ||
            ctrl && (key==Key.S || entry==null && (key==Key.C || key==Key.Z || key==Key.Y)) ||
            entry==null && (key==Key.Space || key==Key.Delete)))return true;
        if((drawing || panning) && key!=Key.Escape)return true;
        if(key==Key.E && modifiers==ModifierKeys.None && entry==null && detection==null){
            if(!repeat){
                CloseLayers();Mode(Eraser);
                if(stage.IsMouseOver)FootprintAt(ImagePoint(Mouse.GetPosition(viewport)));
            }
            return true;
        }
        if(entry==null && modifiers==ModifierKeys.Control && (key==Key.D0 || key==Key.NumPad0)){ResetView();return true;}
        if(entry==null && detection==null && !(Keyboard.FocusedElement is Button) && !zoomSlider.IsKeyboardFocusWithin && (modifiers&~ModifierKeys.Shift)==0 &&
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
        else if(entry==null && ctrl && (key==Key.Z || key==Key.Y))
            History(key==Key.Y || (modifiers&ModifierKeys.Shift)!=0);
        else return false;
        return true;
    }
    Point ViewCenter {get{return new Point(viewport.ActualWidth*.5,viewport.ActualHeight*.5);}}
    void UpdateView(){Refit(new Size());}
    void Refit(Size previous){
        if(Doc==null || viewport.ActualWidth<1 || viewport.ActualHeight<1)return;
        var area=Doc.Current.Bounds;
        double updatedFit=Math.Min(viewport.ActualWidth/area.Width,viewport.ActualHeight/area.Height);
        var pan=Doc.Pan;
        if(Doc.Zoom>1 && Doc.FitScale!=updatedFit)pan*=updatedFit/Doc.FitScale;
        Doc.FitScale=updatedFit;
        double scale=updatedFit*Doc.Zoom;
        var center=ViewCenter;
        double x=center.X-area.Width*scale*.5,y=center.Y-area.Height*scale*.5;
        double limitX=Math.Max(0,-x),limitY=Math.Max(0,-y);
        // Keep the same edge under the viewport when opening and closing the sidebar.
        if(previous.Width>0 && previous.Height>0 && Doc.Zoom>1){
            if(Doc.Pan.X!=0 && Math.Abs((area.Width*picture.Scale-previous.Width)/2-Math.Abs(Doc.Pan.X))<.001)
                pan.X=Math.Sign(Doc.Pan.X)*limitX;
            if(Doc.Pan.Y!=0 && Math.Abs((area.Height*picture.Scale-previous.Height)/2-Math.Abs(Doc.Pan.Y))<.001)
                pan.Y=Math.Sign(Doc.Pan.Y)*limitY;
        }
        Doc.Pan=new Vector(Math.Max(-limitX,Math.Min(limitX,pan.X)),Math.Max(-limitY,Math.Min(limitY,pan.Y)));
        viewTransform.Matrix=new Matrix(scale,0,0,scale,x+Doc.Pan.X,y+Doc.Pan.Y);
        if(picture.Scale!=scale && thickness!=null && SelectedMark==null)ShowThickness(tool==2?TextSize:Width);
        if(picture.Scale!=scale){picture.Scale=scale;picture.InvalidateVisual();}
    }
    void ZoomAt(Point anchor,double factor){
        if(drawing || panning || busy || detection!=null || viewport.ActualWidth<1 || viewport.ActualHeight<1)return;
        double zoom=Math.Max(.125,Math.Min(8,Doc.Zoom*factor));
        if(Math.Abs(zoom-1)<.000001)zoom=1;
        double ratio=zoom/Doc.Zoom;
        Doc.Pan=Doc.Pan*ratio+(anchor-ViewCenter)*(1-ratio);
        Doc.Zoom=zoom;
        clickedCover=null;
        UpdateView();UpdateActions();
        UpdateFootprint();
    }
    void ResetView(){
        if(drawing || panning || busy || detection!=null)return;
        Doc.Zoom=1;Doc.Pan=new Vector();
        clickedCover=null;
        UpdateView();UpdateActions();
        UpdateFootprint();
    }
    void UpdateFootprint(){
        if((tool==3 || tool==Eraser) && SelectedMark==null && stage.IsMouseOver)
            FootprintAt(ImagePoint(Mouse.GetPosition(viewport)));
        else footprint.Visibility=Visibility.Collapsed;
    }
    void StartPan(object sender,MouseButtonEventArgs e){
        if(e.ChangedButton!=MouseButton.Middle || drawing || panning || busy || detection!=null || Doc.Zoom<=1)return;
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
    // Opening the tool labels must not change the width of the next stroke.
    double Units {get{
        var area=Doc.Current.Bounds;
        double fit=compact || viewport.ActualWidth<1 || viewport.ActualHeight<1?Doc.FitScale:
            Math.Min((viewport.ActualWidth+WideRail-NarrowRail)/area.Width,viewport.ActualHeight/area.Height);
        return Math.Max(.35,Math.Min(6,1/fit));
    }}
    double Width {get{return tool==Eraser?eraserDiameter:
        Math.Max(1,Units*(tool==3 || tool==0 && marker?(weight==0?14:weight==1?32:64):(weight==0?2:weight==1?5:9)));}}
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
        if(tool==Redact && !Doc.Source.Pending.IsCompleted){Tell(Ui.T("Дождитесь окончания сохранения и копирования"));return;}
        stage.Focus();
        var at=Location(e);
        constrainShape=(Keyboard.Modifiers&ModifierKeys.Shift)!=0;
        if(tool!=Eraser && Keyboard.Modifiers==ModifierKeys.Control)BeginObject(at,stage.CaptureMouse,e.ClickCount==2,true);
        else BeginStroke(at,stage.CaptureMouse,e.ClickCount==2);
    }
    void BeginStroke(Point at,Func<bool> capture,bool secondClick){
        FinishEntry();
        first=at;
        strokeWidth=Width;
        if(tool==Eraser && eraseObjects){
            lastErase=at;
            EraseObjects(at);
            CaptureStroke(capture,false);
            return;
        }
        if(tool!=Eraser && (Doc.Selected!=null || tool==1 || tool==2 || IsShape(tool) || tool==Redact || secondClick) &&
            BeginObject(at,capture,secondClick,false))return;
        if(tool==2){TextAt(first);return;}
        // CaptureMouse synchronously raises MouseMove. Build the stroke before taking capture.
        if(tool==0 || tool==3 || tool==Eraser){
            Brush ink=colors[color];
            if(tool==Eraser)ink=Doc.Current.EraserPreview(Doc.Source.Image);
            if(tool==0 && marker)ink=new SolidColorBrush(colors[color].Color){Opacity=.42};
            if(tool==3){
                try{ink=Doc.Current.Blur(Doc.Source.Image,BlurStep(blur));}
                catch(Exception){Cancel();Tell(Ui.T("Не удалось размыть область."));return;}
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
        if(tool==Eraser)return false;
        ObjectPart part;
        var target=ObjectAt(at,out part,force);
        var note=MarkOf(target);
        // A different tool can start an annotation over existing ink.
        if(!force && target!=SelectedMark && !MatchesTool(note) && !(secondClick && note!=null && note.IsText))target=null;
        if(target==null){
            if(Doc.Selected!=null)SetSelection(null);
            return force;
        }
        if(Frame.IsCover(target) && !Doc.Source.Pending.IsCompleted){
            Tell(Ui.T("Дождитесь окончания сохранения и копирования"));return true;
        }
        SetSelection(target);
        if(MarkOf(target).IsText && secondClick){EditSelectedText();return true;}
        first=at;
        objectPart=part;
        picture.Replaced=picture.Replacement=target;
        footprint.Visibility=Visibility.Collapsed;
        CaptureStroke(capture,secondClick);
        return true;
    }
    ContextMenu ObjectMenu(Drawing mark,bool keyboard){
        var note=MarkOf(mark);
        if(note==null || note.IsStroke || Frame.IsCover(mark) && !Doc.Source.Pending.IsCompleted)return null;
        SetSelection(mark);
        var menu=Choices(stage,keyboard?System.Windows.Controls.Primitives.PlacementMode.Center:
            System.Windows.Controls.Primitives.PlacementMode.MousePoint);
        Action<string,Geometry,Action> add=(label,path,command)=>{
            var item=new MenuItem{Header=label,Style=(Style)window.FindResource("Choice"),Cursor=Cursors.Hand};
            item.Icon=Glyph(item,path,15);
            item.Click+=delegate{if(SelectedMark==mark && !busy && !drawing && !panning && entry==null && detection==null)command();};
            menu.Items.Add(item);
        };
        if(note.IsText)add(Ui.T("Изменить текст"),glyphs[2],delegate{EditSelectedText();});
        if(IsShape(note.Tool))add(note.Filled?Ui.T("Оставить контур"):Ui.T("Заполнить"),glyphs[note.Tool],()=>SetShapeFill(!note.Filled));
        if(note.Tool==1 && note.Kind==0)add(Ui.T("Развернуть стрелку"),Tabler.Swap,delegate{
            var reversed=note.Copy();reversed.Start=note.End;reversed.End=note.Start;
            ReplaceMark(mark,DrawArrow(reversed));
        });
        var above=Neighbor(mark,1);
        var below=Neighbor(mark,-1);
        if(above!=null)add(Ui.T("На слой выше"),Tabler.ArrowUp,()=>MoveLayer(mark,above,true));
        if(below!=null)add(Ui.T("На слой ниже"),Tabler.ArrowDown,()=>MoveLayer(mark,below,false));
        add(Frame.IsCover(mark)?Ui.T("Снять скрытие"):Ui.T("Удалить"),Tabler.Trash,RemoveSelection);
        if(keyboard)menu.Opened+=delegate{((MenuItem)menu.Items[0]).Focus();};
        return menu;
    }
    Drawing ObjectAt(Point at,out ObjectPart part,bool force){
        return FindObject(at,out part,force,false);
    }
    Drawing FindObject(Point at,out ObjectPart part,bool force,bool context){
        part=ObjectPart.Body;
        double tolerance=(context?4:force || tool==1 || tool==2 || SelectedMark!=null?8:1.25)/picture.Scale;
        var selected=SelectedMark;
        var frame=Doc.Current;
        var vicinity=new Rect(at.X-tolerance,at.Y-tolerance,2*tolerance,2*tolerance);
        var marks=frame.Marks;
        int count=marks.Count;
        if(count==0)return null;
        int floor=marks.FindLastIndex(m=>Frame.IsCover(m) && m.Bounds.Contains(at));
        floor=Math.Max(floor,0);
        int first=force && selected!=null?marks.IndexOf(selected)-1:count-1;
        int visible=count-floor;
        if(first<floor)first=count-1;
        Drawing near=null;
        for(int offset=0;offset<visible;offset++){
            int index=floor+(first-floor-offset+visible)%visible;
            var drawing=marks[index];
            var note=MarkOf(drawing);
            if(note==null || !drawing.Bounds.IntersectsWith(frame.Bounds))continue;
            if(note.IsStroke){
                if(context && drawing.Bounds.Contains(at)){
                    var ink=(GeometryDrawing)drawing;
                    if(ink.Pen==null?ink.Geometry.FillContains(at):ink.Geometry.StrokeContains(ink.Pen,at))return null;
                }
                continue;
            }
            if(drawing==selected && !force){
                var box=note.IsText?drawing.Bounds:note.Handles;
                var handles=note.Tool==1?new[]{note.Start,note.End}:new[]{box.TopLeft,box.BottomRight,box.TopRight,box.BottomLeft};
                double best=tolerance;
                for(int i=0;i<handles.Length;i++){
                    var point=handles[i];
                    double distance=(point-at).Length;
                    if(distance>best || !frame.Bounds.Contains(point) || frame.CoveredAbove(index,point))continue;
                    best=distance;part=(ObjectPart)(i+1);
                }
                if(part!=ObjectPart.Body)return selected;
            }
            if(!Rect.Inflate(drawing.Bounds,tolerance,tolerance).Contains(at))continue;
            if(note.IsText){
                if(drawing.Bounds.Contains(at))return drawing;
                continue;
            }
            var shape=(GeometryDrawing)drawing;
            if((shape.Brush!=null || note.IsBox && (force || selected==drawing)) && shape.Geometry.FillContains(at) ||
                shape.Pen!=null && shape.Geometry.StrokeContains(shape.Pen,at))return drawing;
            if(near==null && shape.Pen!=null && shape.Geometry.StrokeContains(RoundPen(Brushes.Black,note.Size+2*tolerance),at) &&
                !frame.CoverNear(index,vicinity))
                near=drawing;
        }
        return near;
    }
    static void ResizeBox(Annotation note,Vector delta,Rect area,ObjectPart part){
        bool left=part==ObjectPart.Start || part==ObjectPart.BottomLeft;
        bool top=part==ObjectPart.Start || part==ObjectPart.TopRight;
        var a=note.Start;
        var b=note.End;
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
        bool slide=preview && part==ObjectPart.Body && from.Tool!=Redact;
        var group=slide && picture.Replacement!=original?(DrawingGroup)picture.Replacement:null;
        var note=group==null?from.Copy():MarkOf(group);
        var area=Doc.Current.Bounds;
        if(note.Tool==Redact)delta=new Vector(Math.Round(delta.X),Math.Round(delta.Y));
        if(part!=ObjectPart.Body && note.IsText){
            var box=original.Bounds;
            var size=new Annotation{Start=box.TopLeft,End=box.BottomRight};
            ResizeBox(size,delta,area,part);
            var resized=size.Handles;
            note.Size=Math.Max(7,Math.Min(note.MaxSize,note.Size*resized.Height/box.Height));
            note.WrapWidth=Math.Max(3*note.Size,Math.Min(note.WrapWidth*resized.Width/box.Width,area.Right-resized.Left));
            note.Start=resized.TopLeft;
            var text=DrawMark(note);
            return area.Contains(text.Bounds)?text:original;
        }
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
    void FootprintAt(Point point){
        double diameter=drawing?strokeWidth:Width;
        double edge=Math.Min(diameter/4,1/picture.Scale);
        if(footprint.Width!=diameter || footprint.BorderThickness.Left!=edge){
            footprint.Height=footprint.Width=diameter;
            var inside=(Border)footprint.Child;
            inside.CornerRadius=footprint.CornerRadius=new CornerRadius(diameter/2);
            inside.BorderThickness=footprint.BorderThickness=new Thickness(edge);
        }
        var at=point-Doc.Current.Bounds.TopLeft;
        var offset=(TranslateTransform)footprint.RenderTransform;
        offset.X=at.X-diameter/2;offset.Y=at.Y-diameter/2;
        footprint.Visibility=Visibility.Visible;
    }
    void Move(object sender,MouseEventArgs e){
        if(!panning && (tool==3 || tool==Eraser) && SelectedMark==null && stage.IsMouseOver)FootprintAt(Location(e));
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
        if(tool==Eraser && eraseObjects){
            if(p!=lastErase)EraseObjects(p);
            return;
        }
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
        if(IsShape(tool)){
            if(constrainShape && (tool==5 || tool==6)){
                double side=Math.Min(Math.Abs(p.X-first.X),Math.Abs(p.Y-first.Y));
                p=first+new Vector(side*Math.Sign(p.X-first.X),side*Math.Sign(p.Y-first.Y));
            }
            var b=new Rect(first,p);
            picture.Preview=b.Width<1 || b.Height<1?null:DrawMark(new Annotation{Tool=tool,Start=b.TopLeft,
                End=b.BottomRight,Size=strokeWidth,Ink=colors[color],Filled=withFill});
        }
        picture.InvalidateVisual();
    }
    static Geometry StrokeArea(GeometryDrawing stroke){
        return stroke.Pen==null?stroke.Geometry:stroke.Geometry.GetWidenedPathGeometry(stroke.Pen,.1,ToleranceType.Absolute);
    }
    static bool TouchesObject(Drawing mark,Geometry cut){
        var shape=mark as GeometryDrawing;
        if(shape!=null)return shape.Brush!=null && shape.Geometry.FillContainsWithDetail(cut)!=IntersectionDetail.Empty ||
            shape.Pen!=null && shape.Geometry.StrokeContainsWithDetail(shape.Pen,cut)!=IntersectionDetail.Empty;
        // Caption paths and their optional backdrop are local to the text origin.
        var caption=(DrawingGroup)mark;
        var local=new GeometryGroup{Transform=caption.Transform.Inverse as Transform,Children={cut}};
        return caption.Children.Cast<GeometryDrawing>().Any(part=>part.Geometry.FillContainsWithDetail(local)!=IntersectionDetail.Empty);
    }
    static Frame Erase(Frame source,Geometry cut,bool whole){
        if(!source.Bounds.Contains(cut.Bounds))
            cut=Geometry.Combine(cut,new RectangleGeometry(source.Bounds),GeometryCombineMode.Intersect,null);
        var bounds=cut.Bounds;
        Frame next=null;
        for(int i=source.Marks.Count-1;i>=0 && !bounds.IsEmpty;i--){
            var mark=source.Marks[i];
            var note=MarkOf(mark);
            if(note==null || (note.IsStroke==whole && note.Tool!=Redact))continue;
            if(!mark.Bounds.IntersectsWith(bounds))continue;
            if(note.Tool==Redact){
                // A cover protects its own pixels and the layers underneath it.
                cut=Geometry.Combine(cut,new RectangleGeometry(mark.Bounds),GeometryCombineMode.Exclude,null);
                bounds=cut.Bounds;
                continue;
            }
            Drawing remaining=null;
            if(whole){
                if(!TouchesObject(mark,cut))continue;
            }else{
                var ink=(GeometryDrawing)mark;
                // A repeated pass can touch the boundary of its own hole without removing ink.
                if(ink.Pen==null?Geometry.Combine(ink.Geometry,cut,GeometryCombineMode.Intersect,null,.1,ToleranceType.Absolute).IsEmpty():
                    ink.Geometry.StrokeContainsWithDetail(ink.Pen,cut)==IntersectionDetail.Empty)continue;
                var rest=Geometry.Combine(StrokeArea(ink),cut,GeometryCombineMode.Exclude,null,.1,ToleranceType.Absolute);
                if(!rest.IsEmpty()){
                    remaining=Annotate(new GeometryDrawing(ink.Pen==null?ink.Brush:ink.Pen.Brush,null,rest),note.Copy());
                    remaining.Freeze();
                }
            }
            if(next==null)next=new Frame(source);
            if(remaining==null)next.Marks.RemoveAt(i);
            else next.Marks[i]=remaining;
        }
        return next;
    }
    void EraseObjects(Point point){
        double radius=strokeWidth/2;
        var cut=point==lastErase?(Geometry)new EllipseGeometry(point,radius,radius):
            new LineGeometry(lastErase,point).GetWidenedPathGeometry(RoundPen(Brushes.Black,strokeWidth));
        lastErase=point;
        var next=Erase(erasedObjects??Doc.Current,cut,true);
        if(next==null)return;
        // Replaying an object removal must not advance the live frame's blur cache on Escape.
        if(erasedObjects==null)next=new Frame(next.Bounds){Marks=next.Marks};
        erasedObjects=next;
        var preview=new DrawingGroup();
        using(var dc=preview.Open()){
            dc.PushTransform(new TranslateTransform(next.Bounds.X,next.Bounds.Y));
            next.Paint(dc,Doc.Source.Image);
            dc.Pop();
        }
        picture.PreviewStroke(preview);
    }
    void Cancel(){
        bool wasDrawing=drawing;drawing=false;clickedCover=null;
        erasedObjects=null;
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
    Task nextBlur=Task.CompletedTask;
    void FinishStroke(Point p){
        if(picture.Replaced==null)ExtendStroke(p);
        else picture.Replacement=Dragged(p,false);
        var preview=picture.Preview;
        var crop=picture.Crop;
        Drawing nextClick=null;
        try {
            var target=picture.Replaced;
            if(target!=null){
                if(picture.Replacement==target && !strokeMoved && Frame.IsCover(target) && p==first){
                    if(!Doc.Source.Pending.IsCompleted)return;
                    if(!doubleClick)nextClick=target;
                    else if(clickedCover==target){
                        var next=new Frame(Doc.Current);
                        next.Marks.Remove(target);Apply(next);
                    }
                }else ReplaceMark(target,picture.Replacement);
            } else if(tool==Eraser){
                if(eraseObjects){
                    if(erasedObjects!=null)Apply(erasedObjects);
                }else{
                    // Cut exactly the path the user saw. CanJoin bounds its deviation at the current zoom.
                    var next=Erase(Doc.Current,StrokeArea((GeometryDrawing)preview),false);
                    if(next!=null)Apply(next);
                }
            } else if(tool==4){
                if(!crop.IsEmpty && crop.Width>=2 && crop.Height>=2 && crop!=Doc.Current.Bounds)Apply(new Frame(Doc.Current){Bounds=crop});
            } else if(preview!=null){
                if(stroke!=null){
                    if(line!=null && line.Points.Count!=samples.Count)line.Points=new PointCollection(samples);
                    if(tool==3){
                        // Keep the path, not a copy of the sampled pixels for every previous set of masks.
                        var path=(GeometryDrawing)preview;
                        if(path.Pen==null)path.Brush=Brushes.Black;
                        else path.Pen=RoundPen(Brushes.Black,strokeWidth);
                    }
                    Annotate(preview,new Annotation{Tool=tool==3?3:marker?Marker:0,Kind=tool==3?blur:0,
                        Ink=tool==3?null:stroke.Brush,Size=strokeWidth});
                }
                var note=MarkOf(preview);
                Doc.Selected=note.IsStroke?null:note.Id;
                Add(preview);
                if(tool==3 && window.IsVisible && nextBlur.IsCompleted)
                    nextBlur=Doc.Current.PrepareNextBlur(Doc.Source.Image,BlurStep(blur));
            } else if(!strokeMoved){
                ObjectPart part;
                SetSelection(ObjectAt(first,out part,false));
            }
        } finally {Cancel();clickedCover=nextClick;}
    }
    void TextAt(Point at){BeginText(at,null);}
    bool EditSelectedText(){
        if(entry!=null || drawing || panning || busy || detection!=null)return false;
        var selected=SelectedMark;
        var note=MarkOf(selected);
        if(note==null || !note.IsText)return false;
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
        picture.TextTarget=target;
        bool filled=note==null?withBackdrop:note.Backdrop;
        var ink=contrast?SystemColors.WindowTextBrush:filled?CaptionInk(entryInk):entryInk;
        entry=new TextBox{FontSize=size,FontWeight=FontWeights.SemiBold,Foreground=ink,
            FontFamily=window.FontFamily,CaretBrush=ink,SelectionBrush=contrast?SystemColors.HighlightBrush:(Brush)window.Resources["EditorToolAccent"],BorderThickness=new Thickness(0),
            Background=contrast?SystemColors.WindowBrush:filled?entryInk:CaptionInk(entryInk),
            Padding=CaptionInset(size,filled),AcceptsReturn=true};
        if(practice)PracticeInput(entry);
        double left=Math.Max(0,Math.Min(note==null?area.Width-size*3:area.Width-1,at.X-area.Left));
        entryTop=at.Y-area.Top;
        entry.MaxWidth=note==null?area.Width-left:Math.Min(note.WrapWidth,area.Width-left);
        entry.MaxHeight=area.Height;
        entry.MinWidth=Math.Min(entry.MaxWidth,3*size);
        entry.TextWrapping=TextWrapping.Wrap;
        Canvas.SetLeft(entry,left);
        stage.Children.Add(entry);
        if(target!=null){
            entryLayers=new EntryLayers{Doc=Doc,Target=target,Width=area.Width,Height=area.Height,IsHitTestVisible=false};
            stage.Children.Add(entryLayers);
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
        entryTarget=null;picture.TextTarget=null;
        if(entryLayers!=null){stage.Children.Remove(entryLayers);entryLayers=null;}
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
        Tell(Ui.T("Подпись не помещается. Сократите текст или нажмите Esc и выберите меньший размер."));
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
        if(drawing.Bounds.Width>Doc.Current.Bounds.Width){Tell(Ui.T("Подпись не помещается. Выберите меньший размер."));return false;}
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
            Geometry shape=ShapeGeometry(note.Tool,box);
            return Annotate(note.Tool==Redact?new GeometryDrawing(Brushes.Black,null,shape):
                new GeometryDrawing(note.Filled?note.Ink:null,new Pen(note.Ink,note.Size),shape),note);
        }
        var font=new Typeface(window.FontFamily,FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);
        var pad=CaptionInset(note.Size,note.Backdrop);
        var text=new FormattedText(note.Text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,note.Size,note.Ink,1){
            MaxTextWidth=Math.Max(1,note.WrapWidth-2-pad.Left-pad.Right)};
        return TextDrawing(note,text.BuildGeometry(new Point(pad.Left,pad.Top)),text);
    }
    static Geometry ShapeGeometry(int tool,Rect box){
        if(tool==6)return new EllipseGeometry(box);
        if(tool==5 || tool==Redact)return new RectangleGeometry(box);
        var geometry=new StreamGeometry();
        using(var dc=geometry.Open()){
            int points=tool==Star?10:tool==Triangle?3:4;
            if(tool==Triangle){
                dc.BeginFigure(new Point(box.Left+box.Width/2,box.Top),true,true);
                dc.LineTo(box.BottomRight,true,false);dc.LineTo(box.BottomLeft,true,false);
            }else for(int i=0;i<points;i++){
                double angle=i*2*Math.PI/points;
                double radius=tool==Star && i%2!=0?.21:.5;
                var point=new Point(box.X+box.Width*(.5+Math.Sin(angle)*radius),box.Y+box.Height*(.5-Math.Cos(angle)*radius));
                if(i==0)dc.BeginFigure(point,true,true);
                else dc.LineTo(point,true,false);
            }
        }
        return geometry;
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
            if(!doc.Source.Pending.IsCompleted)Tell(Ui.T("Жду окончания сохранения и копирования… Esc — отмена"));
            await doc.Source.Pending;
            if(request!=detection)return;
            Tell(Ui.T("Распознаю текст на устройстве… Esc — отмена"));
            var bitmap=await frame.Export(doc.Source.Image);
            if(request!=detection)return;
            var words=await LocalOcr.Read(bitmap,request.Token);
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
            if(words is IncompleteOcrPage)Tell(Ui.T("Распознано частично. Проверьте снимок вручную. Скрыто областей — ")+count+".");
            else Tell(count==0?Ui.T("Ничего не распознано для скрытия. Проверьте снимок вручную"):
                Ui.T("Скрыто областей — ")+count+Ui.T(". Проверьте результат. Двойной щелчок вернёт исходный фрагмент."));
        }catch(OperationCanceledException){if(request==detection)Tell(Ui.T("Распознавание отменено. Проверьте снимок вручную"));}
        catch(Exception){if(request==detection)Tell(Ui.T("Ошибка распознавания. Проверьте снимок вручную."));}
        finally {
            if(request==detection){detection=null;BlockDetection(false);}
            request.Dispose();
        }
    }
    void BlockDetection(bool blocked){
        UpdateActions();
        stage.IsEnabled=!blocked;
        if(!practice)Shots.Preparing(Doc.Source,blocked);
    }
    void StopDetection(){
        var request=detection;
        if(request==null)return;
        detection=null;
        request.Cancel();
        BlockDetection(false);
        Tell(Ui.T("Распознавание отменено. Проверьте снимок вручную"));
    }
    void Wait(bool value){
        busy=value;
        ((UIElement)window.Content).IsEnabled=!value;
        UpdateActions();
        if(!practice)Shots.Preparing(Doc.Source,value);
    }
    async void Copy(){
        if(drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();Wait(true);
        try {
            await Doc.Source.Pending;
            var bitmap=await Doc.Current.Export(Doc.Source.Image);
            if(practice){
                if(!closing){practiceResult=bitmap;window.DialogResult=true;}
                return;
            }
            await Shots.Copy(bitmap);
            Shots.Remember(Doc.Source,Doc.Current,bitmap);
            Shots.Resolved(Doc.Source,false,true);
            Tell(Ui.T("Скопировано в буфер обмена"));
        }catch(Exception){Tell(Ui.T("Не удалось скопировать. Повторите Ctrl+C."));}
        finally{if(!practice || !closing)Wait(false);}
    }
    async Task ToggleFavorite(Shots.Shot shot){
        var frame=Doc.Current;
        var copy=frame.Favorite;
        var folder=Shots.Folder;
        if(copy==null){
            var bitmap=await frame.Export(shot.Image);
            copy=new Shots.FavoriteCopy(folder);
            copy.File=await Shots.WriteAsync(bitmap,copy.DirectoryName,null,null,copy);
            frame.Favorite=copy;
            Shots.Remember(shot,frame,bitmap);
            Shots.FavoriteChanged(shot,null,copy.File);
        }else{
            var previous=copy.File;
            var moved=await Task.Run(()=>copy.Move(folder));
            if(moved==null){
                frame.Favorite=null;
                Shots.FavoriteChanged(shot,previous,null);
                Refresh();
                Tell(Ui.T("Копия изменена или удалена. Нажмите звезду, чтобы сохранить новую."));
                return;
            }
            copy.File=moved;
            copy.Starred=!copy.Starred;
            Shots.FavoriteChanged(shot,previous,copy.Starred?moved:null);
        }
        Refresh();
        Tell(copy.Starred?Ui.T("Добавлено в избранное"):Ui.T("Удалено из избранного"));
        confirmation.Start();
    }
    async void Save(bool saveAs,bool toFavorites=false){
        if(practice || drawing || panning || busy || detection!=null)return;
        if(!CommitText())return;
        Cancel();
        Wait(true);
        try {
            var name=saveAs?Shots.PickFile(window):null;
            if(saveAs && name==null)return;
            var shot=Doc.Source;
            await shot.Pending;
            if(toFavorites){await ToggleFavorite(shot);return;}
            var bitmap=await Doc.Current.Export(shot.Image);
            var directory=name!=null?null:Shots.Destination(shot.App);
            var prior=Shots.SaveCopy?null:shot.File;
            var saved=await Shots.WriteAsync(bitmap,directory,prior,name);
            Shots.Remember(shot,Doc.Current,bitmap);
            shot.File=saved;
            Shots.Resolved(shot,true,false);
            Doc.Saved=Doc.Current;
            Doc.SavedFile=saved;
            Refresh();
            try {
                await Shots.Copy(bitmap);
                Shots.Resolved(shot,false,true);
                Tell(Ui.T("Сохранено и скопировано"));
            }catch(Exception){Tell(Ui.T("PNG сохранён. Повторите копирование через Ctrl+C."));}
        }catch(Exception){
            string hint=toFavorites?Ui.T("Не удалось изменить избранное. Для повтора нажмите звезду."):
                saveAs?Ui.T("Не удалось сохранить под новым именем. Для повтора нажмите Ctrl+Shift+S."):
                Ui.T("Не удалось сохранить PNG. Повторите Ctrl+S или выберите другую папку.");
            Tell(hint);
        }
        finally{Wait(false);}
    }
}
