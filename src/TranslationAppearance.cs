using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    sealed class TranslationStyle {
        internal Brush Paper,Ink;
        internal BitmapSource Caption;
        internal Rect CaptionPixels,CaptionStrokes;
        internal Brush CaptionInk;
        internal bool Bold,Flat,HighContrast;
        internal double SourceFontPixels;
        internal FontFamily Family;
        internal string Text;
        internal SortedDictionary<int,Tuple<int,Brush>> Accents;
        internal List<Tuple<int,int,Color>> Source,Mapping;
    }

    // Keep the sample independent of zoom, translation language and network response order.
    readonly Dictionary<OcrSelection.Block,TranslationStyle> translationStyles=new Dictionary<OcrSelection.Block,TranslationStyle>();
    readonly Dictionary<OcrSelection.Block,List<Tuple<int,int,Color>>> translatedAccents=new Dictionary<OcrSelection.Block,List<Tuple<int,int,Color>>>();
    readonly Dictionary<OcrSelection.Block,Rect> translationContainers=new Dictionary<OcrSelection.Block,Rect>();
    // During preparation this object belongs exclusively to the worker. The dispatcher
    // adopts it only if the frame and translation request are still current.
    sealed class CaptionBatch {
        internal readonly Dictionary<OcrSelection.Block,TranslationStyle> Ready=new Dictionary<OcrSelection.Block,TranslationStyle>();
        internal int[] Small,Large;
        internal int[] Scratch {get{return Small??(Small=new int[320*60]);}}
        internal int Pixels;

        internal void Prepare(BitmapSource frame,Rect display,List<OcrSelection.Block> blocks,string[] results,CancellationToken token){
            if(!CanSampleTranslation(frame))return;
            for(int i=0;i<blocks.Count;i++){
                token.ThrowIfCancellationRequested();
                var b=blocks[i];
                if(results[i]==b.Text || b.Rows!=1 || b.CheckedItem || b.Bounds.Height<12 ||
                    !display.Contains(b.Bounds) || b.Bounds.Width*b.Bounds.Height<4096)continue;
                var scratch=Scratch;
                var style=SampleStyle(frame,b.Bounds,b.RowHeight,scratch);
                SampleCaption(frame,display,b,style,scratch,this,token);
                // Cache rejected backgrounds too. A partial response must not retry the scan on the UI thread.
                Ready[b]=style;
            }
        }
    }
    CaptionBatch captions=new CaptionBatch();

    void ClearTranslationAppearance(bool sameFrame=false){
        translationStyles.Clear();
        translatedAccents.Clear();
        translationContainers.Clear();
        captions=sameFrame?new CaptionBatch{Small=captions.Small,Large=captions.Large}:new CaptionBatch();
    }

    Rect TranslationContainer(OcrSelection.Block block){
        Rect result;
        if(translationContainers.TryGetValue(block,out result))return result;
        result=Rect.Empty;
        if(CanSampleTranslation(frozen) && !block.Bounds.IsEmpty){
            TranslationStyle style;
            int? paper=null;
            if(translationStyles.TryGetValue(block,out style) && style.Flat){
                var color=((SolidColorBrush)style.Paper).Color;
                paper=color.R<<16 | color.G<<8 | color.B;
            }
            result=FindTranslationContainer(frozen,block.Bounds,block.RowHeight,captions.Scratch,paper);
        }
        translationContainers.Add(block,result);
        return result;
    }

    static Rect FindTranslationContainer(BitmapSource frame,Rect source,double rowHeight,int[] pixels,int? paper=null){
        var bounds=new Rect(0,0,frame.PixelWidth,frame.PixelHeight);
        if(rowHeight<5 || !bounds.Contains(source))return Rect.Empty;
        bool tinted=paper.HasValue && Saturated(paper.Value);
        int horizontal=(int)Math.Max(38,Math.Min(176,rowHeight*(tinted?12:8)));
        int vertical=(int)Math.Max(24,Math.Min(96,rowHeight*4));
        int? l,r,t,b;
        int? left=TranslationPaperEdge(frame,source,true,false,horizontal,pixels,paper,out l);
        int? right=TranslationPaperEdge(frame,source,true,true,horizontal,pixels,paper,out r);
        int? top=TranslationPaperEdge(frame,source,false,false,vertical,pixels,paper,out t);
        int? bottom=TranslationPaperEdge(frame,source,false,true,vertical,pixels,paper,out b);
        // A coloured menu often uses a single-pixel separator between centred rows.
        if(tinted && left.HasValue && right.HasValue && t.HasValue && b.HasValue &&
            Math.Abs(left.Value+right.Value-source.Left-source.Right)<rowHeight &&
            Math.Abs(t.Value+b.Value-source.Top-source.Bottom)<rowHeight && b-t<=4*rowHeight)
            return new Rect(new Point(left.Value,t.Value),new Point(right.Value,b.Value));
        // A single rule can be a divider. Four close, centred edges bound an outlined button.
        if(source.Height<=rowHeight*1.4 && l.HasValue && r.HasValue && t.HasValue && b.HasValue &&
            left!=l && right!=r && top!=t && bottom!=b &&
            r-l-source.Width<=5*rowHeight && b-t-source.Height<=3*rowHeight &&
            Math.Abs(l.Value+r.Value-source.Left-source.Right)<rowHeight*.6 &&
            Math.Abs(t.Value+b.Value-source.Top-source.Bottom)<rowHeight*.6){
            double inset=Math.Max(0,Math.Min(rowHeight*.75,Math.Min(source.Left-l.Value,r.Value-source.Right)));
            double verticalInset=Math.Max(0,Math.Min(rowHeight*.125,Math.Min(source.Top-t.Value,b.Value-source.Bottom)));
            return new Rect(new Point(l.Value+inset,t.Value+verticalInset),new Point(r.Value-inset,b.Value-verticalInset));
        }
        if(!left.HasValue && !right.HasValue && !top.HasValue && !bottom.HasValue)return Rect.Empty;
        return new Rect(new Point(left??0,top??0),new Point(right??frame.PixelWidth,bottom??frame.PixelHeight));
    }

    static int? TranslationPaperEdge(BitmapSource frame,Rect source,bool across,bool forward,int depth,int[] pixels,int? knownPaper,out int? outline){
        outline=null;
        int along=across?frame.PixelWidth:frame.PixelHeight;
        int cross=across?frame.PixelHeight:frame.PixelWidth;
        double edge=across?(forward?source.Right:source.Left):(forward?source.Bottom:source.Top);
        int outside=forward?(int)Math.Ceiling(edge):(int)Math.Floor(edge)-1;
        int start=forward?outside:Math.Max(0,outside-depth+1);
        int length=forward?Math.Min(depth,along-start):outside-start+1;
        double extent=across?source.Height:source.Width;
        double middle=across?(source.Top+source.Bottom)*.5:(source.Left+source.Right)*.5;
        int crossStart=Math.Max(0,(int)Math.Floor(middle-Math.Min(20,extent*.4)));
        int span=Math.Min(cross-crossStart,(int)Math.Ceiling(2*Math.Min(20,extent*.4))+1);
        if(length<10 || span<5)return null;
        var band=across?new Int32Rect(start,crossStart,length,span):new Int32Rect(crossStart,start,span,length);
        frame.CopyPixels(band,pixels,band.Width*4,0);
        int paper=knownPaper.GetValueOrDefault(),stable=knownPaper.HasValue?3:0,changed=0,changeAt=0,foreign=0;
        for(int distance=0;distance<length;distance++){
            int position=forward?distance:length-1-distance;
            int a=TranslationStripPixel(pixels,band.Width,across,position,0);
            int b=TranslationStripPixel(pixels,band.Width,across,position,(span-1)/4);
            int c=TranslationStripPixel(pixels,band.Width,across,position,(span-1)/2);
            int d=TranslationStripPixel(pixels,band.Width,across,position,3*(span-1)/4);
            int e=TranslationStripPixel(pixels,band.Width,across,position,span-1);
            if(stable<3){
                int tone=SimilarPaper(c,a,b,d,e,12)>=3?c:SimilarPaper(b,a,c,d,e,12)>=3?b:-1;
                if(tone<0 || stable>0 && PixelDistance(tone,paper)>12)stable=0;
                if(tone>=0){
                    if(stable==0)paper=tone;
                    stable++;
                }
                if(distance>=7 && stable<3)return null;
                continue;
            }
            int matching=SimilarPaper(paper,a,b,d,e,16)+(PixelDistance(paper,c)<=16?1:0);
            if(!outline.HasValue && distance>=2 && matching<=2 && PixelDistance(paper,c)>20 &&
                PixelDistance(paper,b)>16 && PixelDistance(paper,d)>16)
                outline=forward?outside+distance:outside-distance+1;
            if(matching>=2){changed=0;continue;}
            // A divider or a glyph should not look like a second background plateau.
            if(changed==0){
                if(PixelDistance(c,paper)<21 || SimilarPaper(c,a,b,d,e,16)<3)continue;
                changeAt=distance;
                foreign=c;
            }else if(PixelDistance(c,foreign)>18 || SimilarPaper(foreign,a,b,d,e,18)<3){
                changed=0;
                continue;
            }
            if(++changed>=6)return forward?outside+changeAt:outside-changeAt+1;
        }
        return null;
    }

    static int TranslationStripPixel(int[] pixels,int stride,bool across,int position,int lane){
        return (across?pixels[lane*stride+position]:pixels[position*stride+lane])&0xffffff;
    }

    static int SimilarPaper(int reference,int a,int b,int c,int d,int range){
        return (PixelDistance(reference,a)<=range?1:0)+(PixelDistance(reference,b)<=range?1:0)+
            (PixelDistance(reference,c)<=range?1:0)+(PixelDistance(reference,d)<=range?1:0);
    }

    static readonly string[] typographyFamilies={"Segoe UI","Arial","Georgia","Consolas"};
    static readonly Lazy<GlyphTypeface[,]> typographyFaces=new Lazy<GlyphTypeface[,]>(delegate{
        var faces=new GlyphTypeface[typographyFamilies.Length,2];
        for(int n=0;n<typographyFamilies.Length;n++)
        for(int weight=0;weight<2;weight++){
            var type=new Typeface(new FontFamily(typographyFamilies[n]),FontStyles.Normal,
                weight==0?FontWeights.Normal:FontWeights.Bold,FontStretches.Normal);
            type.TryGetGlyphTypeface(out faces[n,weight]);
        }
        return faces;
    });

    static double Typical(List<double> values){
        values.Sort();
        int mid=values.Count/2;
        return (values[mid]+values[(values.Count-1)/2])*.5;
    }

    static double FontFit(List<OcrWord> words,GlyphTypeface face,out double error){
        error=double.PositiveInfinity;
        if(face==null)return 0;
        var sizes=new List<double>(words.Count);
        var map=face.CharacterToGlyphMap;
        var advances=face.AdvanceWidths;
        var left=face.LeftSideBearings;
        var right=face.RightSideBearings;
        foreach(var word in words){
            double width=0;
            ushort glyph=0;
            for(int i=0;i<word.Text.Length;i++){
                if(!map.TryGetValue(word.Text[i],out glyph)){width=0;break;}
                width+=advances[glyph];
                if(i==0)width-=left[glyph];
                if(i==word.Text.Length-1)width-=right[glyph];
            }
            if(width>0)sizes.Add(word.Bounds.Width/width);
        }
        if(sizes.Count<2)return 0;
        double size=Typical(sizes);
        error=sizes.Average(value=>Math.Abs(value-size))/size;
        return size;
    }

    static double StrokeRatio(BitmapSource frame,Rect bounds,Color paper,int[] pixels){
        var rect=TranslationSampleRect(frame,bounds,112,42,true);
        int w=rect.Width,h=rect.Height;
        if(w<10 || h<10)return 0;
        frame.CopyPixels(rect,pixels,w*4,0);
        int background=paper.R<<16 | paper.G<<8 | paper.B,peak;
        int flat=FlatPixels(pixels,w*h,background,out peak);
        if(peak<100 || flat<w*h*.27)return 0;
        int threshold=(int)(peak*.53),maxStroke=Math.Max(3,h/3);
        var widths=new List<double>(32);
        for(int row=h/5;row<h-h/5;row+=Math.Max(1,h/8)){
            int run=0;
            double coverage=0;
            for(int col=0;col<=w;col++){
                int contrast=col==w?0:PixelDistance(pixels[row*w+col],background);
                if(contrast>=threshold){run++;coverage+=(double)contrast/peak;continue;}
                if(run>0 && run<=maxStroke)widths.Add(coverage);
                run=0;coverage=0;
            }
        }
        return widths.Count<8?0:Typical(widths)/Math.Max(h,bounds.Height);
    }

    void SampleTypography(OcrSelection.Block block,TranslationStyle style){
        if(!style.Flat || block.Words==null)return;
        var words=block.Words.Where(w=>!w.Rotated && w.Bounds.Height>=10 && w.Bounds.Height<=65 && !string.IsNullOrEmpty(w.Text) &&
            w.Text.Length>=3 && w.Text.Length<=24 && w.Text.All(c=>char.IsLetterOrDigit(c) || c=='\'' || c=='.' || c=='-')).ToList();
        if(words.Count==0)return;
        int count=Math.Min(8,words.Count);
        if(count<words.Count)words=Enumerable.Range(0,count).Select(i=>words[i*(words.Count-1)/(count-1)]).ToList();
        var translationSample=captions.Scratch;
        var paper=((SolidColorBrush)style.Paper).Color;
        var strokes=words.Select(w=>StrokeRatio(frozen,w.Bounds,paper,translationSample)).Where(value=>value>0).ToList();
        if(strokes.Count!=0)style.Bold=Typical(strokes)>=.145;
        if(words.Count<2)return;
        double error;
        int faceWeight=style.Bold?1:0;
        var faces=typographyFaces.Value;
        double size=FontFit(words,faces[0,faceWeight],out error);
        int family=0;
        if(words.Count>=5){
            int best=0;
            double bestError=error,next=double.PositiveInfinity,bestSize=size;
            for(int i=1;i<typographyFamilies.Length;i++){
                double fitError;
                double candidate=FontFit(words,faces[i,faceWeight],out fitError);
                if(fitError<bestError){next=bestError;best=i;bestError=fitError;bestSize=candidate;}
                else next=Math.Min(next,fitError);
            }
            if(best!=0 && bestError<=.055 && next>=Math.Max(.072,bestError*1.7)){
                size=bestSize;error=bestError;
                family=best;
            }
        }
        double height=Typical(words.Select(w=>w.Bounds.Height).ToList());
        if(error<=.12 && size>=height && size<=1.75*height){
            style.SourceFontPixels=size;
            if(family!=0)style.Family=new FontFamily(typographyFamilies[family]);
        }
    }

    static bool CanSampleTranslation(BitmapSource frame){
        return frame!=null && frame.IsFrozen && (frame.Format==PixelFormats.Bgr32 ||
            frame.Format==PixelFormats.Bgra32 || frame.Format==PixelFormats.Pbgra32);
    }

    static int ColorDistance(Color a,Color b){return Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B);}
    static int PixelDistance(int a,int b){
        return Math.Abs((a>>16&255)-(b>>16&255))+Math.Abs((a>>8&255)-(b>>8&255))+Math.Abs((a&255)-(b&255));
    }
    static int CaptionLight(int pixel){
        return (54*(pixel>>16&255)+183*(pixel>>8&255)+19*(pixel&255))>>8;
    }
    static bool CaptionContrast(int p,bool white){
        byte r=(byte)(p>>16),g=(byte)(p>>8),b=(byte)p;
        if(white?r<=116 && g<=116 && b<=116:r>=117 && g>=117 && b>=117)return true;
        double light=Luminance(Color.FromRgb(r,g,b));
        return white?light<=.183:light>=.175;
    }

    // Blend across a run of ink using the nearest clear pixels on this scanline.
    static void BlendCaptionRun(int[] p,int left,int right){
        int a=p[left],b=p[right],increment=65536/(right-left);
        for(int i=left+1;i<right;i++){
            int t=(i-left)*increment>>8,s=256-t;
            int r=((a>>16&255)*s+(b>>16&255)*t+128)>>8;
            int g=((a>>8&255)*s+(b>>8&255)*t+128)>>8;
            int blue=((a&255)*s+(b&255)*t+128)>>8;
            p[i]=r<<16|g<<8|blue;
        }
    }

    // Only for a single high-contrast line on a quiet, non-uniform background.
    static void SampleCaption(BitmapSource frozen,Rect display,OcrSelection.Block block,TranslationStyle style,
        int[] scratch,CaptionBatch batch,CancellationToken token){
        Rect b=block.Bounds;
        if(style.Flat || style.HighContrast || !CanSampleTranslation(frozen) || block.Rows!=1 ||
            block.CheckedItem || block.Words==null || block.Words.Count==0 || block.Words.Count>48 || b.IsEmpty ||
            b.Height<12 || b.Height>240 || b.Width<b.Height || b.Width>2400)return;
        int pad=Math.Max(4,Math.Min(8,(int)Math.Round(b.Height*.06)));
        int x=(int)Math.Floor(b.X)-pad,y=(int)Math.Floor(b.Y)-pad;
        int w=(int)Math.Ceiling(b.Right)-x+pad,h=(int)Math.Ceiling(b.Bottom)-y+pad;
        var region=new Rect(x,y,w,h);
        int count=w*h;
        // Bound both rejected work and retained bitmaps per translation, including at 4K.
        if(count>384*1024 || batch.Pixels+count>1024*1024 || !display.Contains(region))return;
        batch.Pixels+=count;
        // The last two rows store edge brightness, reused by every scanline.
        int[] p=scratch;
        if(p.Length<count+2*w){
            if(batch.Large==null || batch.Large.Length<count+2*w)batch.Large=new int[count+2*w];
            p=batch.Large;
        }
        frozen.CopyPixels(new Int32Rect(x,y,w,h),p,w*4,0);
        int last=(h-1)*w,low=255,high=0;
        for(int i=0;i<w+h;i++){
            int a=i<w?i:(i-w)*w,bottom=a+(i<w?last:w-1);
            int step=i<w?1:w;
            if(i!=0 && i!=w && (PixelDistance(p[a],p[a-step])>72 || PixelDistance(p[bottom],p[bottom-step])>72))return;
            int u=CaptionLight(p[a]),v=CaptionLight(p[bottom]);
            if(i<w){p[count+i]=u;p[count+w+i]=v;}
            low=Math.Min(low,Math.Min(u,v));high=Math.Max(high,Math.Max(u,v));
        }
        if(high-low>72)return;
        // Choose polarity here. The contrast grid below checks the actual colours,
        // including mid-tones which can be quite legible under black text.
        bool lightInk=low+high<234,alpha=frozen.Format!=PixelFormats.Bgr32;
        // WPF may round a fully opaque glyph edge down to 254.
        if(alpha)for(int i=0;i<count;i++)if(((uint)p[i]>>24)<254)return;
        int strokes=0,changed=0,minX=w,minY=h,maxX=0,maxY=0;
        int scanned=0;
        foreach(var word in block.Words){
            token.ThrowIfCancellationRequested();
            var box=word.Bounds;
            if(box.IsEmpty || !b.Contains(box))return;
            int start=(int)Math.Floor(box.Left)-x-2,end=(int)Math.Ceiling(box.Right)-x+2;
            int top=(int)Math.Floor(box.Top)-y-2,bottom=(int)Math.Ceiling(box.Bottom)-y+2;
            scanned+=(end-start)*(bottom-top);
            if(scanned>2*count)return;
            int before=strokes;
            for(int row=top;row<bottom;row++){
                int offset=row*w,left=-1,right=-1;
                int t=row*256/(h-1);
                for(int col=start;col<end+2;col++){
                    int light=CaptionLight(p[offset+col]);
                    int paper=(p[count+col]*(256-t)+p[count+w+col]*t)>>8;
                    int contrast=lightInk?light-paper:paper-light;
                    if(col<end && contrast>=12){
                        if(contrast>=52)strokes++;
                        if(left<0)left=col-2;
                        right=col+2; // include antialiasing on both sides
                        continue;
                    }
                    if(left<0 || col<right)continue;
                    // A small ripple at the word boundary isn't a clipped letter.
                    if(contrast>=52 || PixelDistance(p[offset+left],p[offset+right])>90)return;
                    BlendCaptionRun(p,offset+left,offset+right);
                    minX=Math.Min(minX,left+1);maxX=Math.Max(maxX,right);
                    minY=Math.Min(minY,row);maxY=Math.Max(maxY,row+1);
                    changed+=right-left-1;
                    left=-1;
                }
            }
            if(strokes==before)return;
        }
        if(strokes<count/40 || changed>count*.55)return;
        // Bright detail inside the line may not be visible at the four outer edges.
        int stride=Math.Max(1,h/8);
        for(int row=0;row<h;row+=stride)
            for(int col=0;col<w-stride;col+=stride)
                if(!CaptionContrast(p[row*w+col],lightInk) && !CaptionContrast(p[row*w+col+stride],lightInk))return;
        token.ThrowIfCancellationRequested();
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,p,w*4);
        image.Freeze();
        style.Caption=image;
        style.CaptionPixels=region;
        style.CaptionStrokes=new Rect(x+minX,y+minY,maxX-minX,maxY-minY);
        style.CaptionInk=lightInk?Brushes.White:Brushes.Black;
    }

    // A longer translation can extend onto a different background. Check the uncovered
    // part when placing the label, without sampling or stretching the original letters.
    bool CaptionFits(TranslationStyle style,Rect label){
        if(!label.Contains(View(style.CaptionStrokes)))return false;
        var box=new Rect(Pixel(label.TopLeft),Pixel(label.BottomRight));
        Rect patch=style.CaptionPixels;
        if(!PanelPixels.Contains(box) || box.Height>patch.Height*2 || box.Width>patch.Width*3)return false;
        if(patch.Contains(box))return true;
        int x=(int)Math.Floor(box.X),width=(int)Math.Ceiling(box.Right)-x;
        int step=Math.Max(1,(int)patch.Height/8);
        var translationSample=captions.Scratch;
        for(int y=(int)box.Y;y<box.Bottom;y+=step){
            frozen.CopyPixels(new Int32Rect(x,y,width,1),translationSample,width*4,0);
            for(int i=0;i<width;i+=step){
                if(patch.Contains(x+i,y))continue;
                if(!CaptionContrast(translationSample[i],style.CaptionInk==Brushes.White))return false;
            }
        }
        return true;
    }

    static int Chroma(Color color){return Math.Max(color.R,Math.Max(color.G,color.B))-Math.Min(color.R,Math.Min(color.G,color.B));}

    static double LinearLight(byte channel){
        double v=channel/255d;
        return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);
    }

    static double Luminance(Color color){return .2126*LinearLight(color.R)+.7152*LinearLight(color.G)+.0722*LinearLight(color.B);}

    static Color ReadableInk(Color color,Color paper){
        double light=Luminance(paper);
        double ink=Luminance(color);
        if((Math.Max(light,ink)+.05)/(Math.Min(light,ink)+.05)>=4.5)return color;
        int end=light>=.179?0:255;
        for(int step=1;step<16;step++){
            var mixed=Color.FromRgb((byte)((color.R*(16-step)+end*step)/16),
                (byte)((color.G*(16-step)+end*step)/16),(byte)((color.B*(16-step)+end*step)/16));
            ink=Luminance(mixed);
            if((Math.Max(light,ink)+.05)/(Math.Min(light,ink)+.05)>=4.5)return mixed;
        }
        return end==0?Colors.Black:Colors.White;
    }

    static Brush ColorBrush(Color color){
        var brush=new SolidColorBrush(color);
        brush.Freeze();return brush;
    }

    static Int32Rect TranslationSampleRect(BitmapSource frame,Rect bounds,int maxWidth,int maxHeight,bool center){
        if(bounds.IsEmpty)return Int32Rect.Empty;
        int x=Math.Max(0,(int)Math.Floor(bounds.Left)),y=Math.Max(0,(int)Math.Floor(bounds.Top));
        int width=Math.Min(frame.PixelWidth,(int)Math.Ceiling(bounds.Right))-x;
        int height=Math.Min(frame.PixelHeight,(int)Math.Ceiling(bounds.Bottom))-y;
        if(width<4 || height<3)return Int32Rect.Empty;
        int w=Math.Min(maxWidth,width),h=Math.Min(maxHeight,height);
        return center?new Int32Rect(x+(width-w)/2,y+(height-h)/2,w,h):new Int32Rect(x,y,w,h);
    }

    static bool WhiteSpace(string text,int first,int last){
        for(int i=first;i<last;i++)if(!char.IsWhiteSpace(text[i]))return false;
        return true;
    }

    static bool WordCharacter(char c){
        var category=char.GetUnicodeCategory(c);
        return char.IsLetterOrDigit(c) || category==UnicodeCategory.NonSpacingMark ||
            category==UnicodeCategory.SpacingCombiningMark || category==UnicodeCategory.EnclosingMark;
    }
    static bool AccentCharacter(char c){return WordCharacter(c) || c=='+' || c=='#' || c=='_';}
    static readonly Regex accentWord=new Regex(@"[\p{L}\p{M}\p{Nd}]+(?:[.'’_/-][\p{L}\p{M}\p{Nd}]+)*(?:\+\+|#)?");

    struct WordPaint {
        internal int Word,Start,End;
        internal Color Ink;
    }

    static List<Tuple<int,int,Color>> SourceAccents(BitmapSource frame,OcrSelection.Block block){
        var accents=new List<Tuple<int,int,Color>>();
        if(!CanSampleTranslation(frame) || block.Words==null || block.Words.Count<2 || block.Words.Count>180 ||
            block.Bounds.IsEmpty || block.RowHeight<=0 || string.IsNullOrEmpty(block.Text) || block.Text.Length>2048)return accents;

        const int width=72,height=10,maxWords=48;
        var pixels=new int[width*height];
        Color paper,ink;
        var firstLine=new Rect(block.Bounds.X,block.Bounds.Y,block.Bounds.Width,Math.Min(block.Bounds.Height,block.RowHeight));
        if(!SampleColors(frame,TranslationSampleRect(frame,firstLine,width,height,false),pixels,out paper,out ink))return accents;

        string text=block.Text;int seek=0,sampled=0;
        int probes=Math.Min(maxWords,block.Words.Count);
        var tones=new List<WordPaint>(probes);
        for(int i=0;i<block.Words.Count;i++){
            var word=block.Words[i];
            bool probe=sampled<probes && i==sampled*(block.Words.Count-1)/(probes-1);
            if(probe)sampled++;
            if(string.IsNullOrEmpty(word.Text))continue;
            int at=text.IndexOf(word.Text,seek,StringComparison.Ordinal);
            if(at<0)return new List<Tuple<int,int,Color>>();
            for(int gap=seek;gap<at;gap++)if(WordCharacter(text[gap]))return new List<Tuple<int,int,Color>>();
            seek=at+word.Text.Length;
            if(!probe || word.Rotated)continue;
            int start=at,end=seek;
            while(start<end && !AccentCharacter(text[start]))start++;
            while(end>start && !AccentCharacter(text[end-1]))end--;
            if(end-start<2)continue;
            Color background;
            if(!SampleColors(frame,TranslationSampleRect(frame,word.Bounds,width,height,true),pixels,out background,out ink,paper))continue;
            tones.Add(new WordPaint{Word=i,Start=start,End=end,Ink=ink});
        }

        if(!tones.Any(tone=>Chroma(tone.Ink)>=48))return accents;
        Color? body=null;
        int strongest=tones.Count/2;
        foreach(var tone in tones){
            int count=0;
            foreach(var other in tones)if(ColorDistance(tone.Ink,other.Ink)<=48)count++;
            if(count>strongest){body=tone.Ink;strongest=count;}
        }

        int lastAccent=-2;
        foreach(var tone in tones){
            var color=tone.Ink;
            if(Chroma(color)<48 || ColorDistance(color,paper)<100 || body.HasValue && ColorDistance(color,body.Value)<=48)continue;
            var previous=accents.Count==0?null:accents[accents.Count-1];
            if(previous!=null && tone.Word==lastAccent+1 && ColorDistance(previous.Item3,color)<=48 &&
                WhiteSpace(text,previous.Item1+previous.Item2,tone.Start)){
                accents[accents.Count-1]=Tuple.Create(previous.Item1,tone.End-previous.Item1,previous.Item3);
                lastAccent=tone.Word;
            }else if(accents.Count<6){
                accents.Add(Tuple.Create(tone.Start,tone.End-tone.Start,color));
                lastAccent=tone.Word;
            }
        }
        return accents;
    }

    static int FlatPixels(int[] pixels,int count,int background,out int peak){
        int r=background>>16,g=background>>8&255,b=background&255;
        int flat=0;peak=0;
        for(int i=0;i<count;i++){
            int c=pixels[i];
            int difference=Math.Abs((c>>16&255)-r)+Math.Abs((c>>8&255)-g)+Math.Abs((c&255)-b);
            if(difference<=12)flat++;
            if(difference>peak)peak=difference;
        }
        return flat;
    }
    TranslationStyle StyleFor(OcrSelection.Block block,string text){
        TranslationStyle style;
        List<Tuple<int,int,Color>> mapping;
        translatedAccents.TryGetValue(block,out mapping);
        bool highContrast=SystemParameters.HighContrast;
        if(!translationStyles.TryGetValue(block,out style) || style.HighContrast!=highContrast){
            if(highContrast || !CanSampleTranslation(frozen) || block.Bounds.IsEmpty)
                style=new TranslationStyle{HighContrast=highContrast};
            else if(!captions.Ready.TryGetValue(block,out style)){
                var translationSample=captions.Scratch;
                style=SampleStyle(frozen,block.Bounds,block.RowHeight,translationSample);
                int sampled=captions.Pixels;
                SampleCaption(frozen,PanelPixels,block,style,translationSample,captions,CancellationToken.None);
                if(captions.Pixels!=sampled)captions.Ready[block]=style;
            }
            if(!style.Flat){
                style.Paper=(Brush)host.FindResource("Panel");
                style.Ink=(Brush)host.FindResource("InkColor");
            }
            SampleTypography(block,style);
            translationStyles[block]=style;
        }
        if(style.Text==text && style.Mapping==mapping)return style;
        style.Text=text;style.Mapping=mapping;style.Accents=null;
        if(!style.Flat || string.IsNullOrEmpty(text) || text.Length>4096)return style;

        var paper=((SolidColorBrush)style.Paper).Color;
        if(mapping!=null)style.Accents=MappedAccents(mapping,text,paper);
        if(style.Accents!=null || string.IsNullOrEmpty(block.Text))return style;
        if(style.Source==null){
            if(!accentWord.Matches(text).Cast<Match>().Any(m=>m.Length>=3 && m.Value.Any(char.IsLetter) &&
                block.Text.IndexOf(m.Value,StringComparison.Ordinal)>=0))return style;
            style.Source=SourceAccents(frozen,block);
        }
        foreach(var accent in style.Source){
            foreach(Match match in accentWord.Matches(block.Text.Substring(accent.Item1,accent.Item2))){
                string name=match.Value;
                if(name.Length<3 || !name.Any(char.IsLetter) || UniqueWord(block.Text,name)<0)continue;
                int pos=UniqueWord(text,name);
                if(pos<0)continue;
                if(style.Accents==null)style.Accents=new SortedDictionary<int,Tuple<int,Brush>>();
                style.Accents[pos]=Tuple.Create(name.Length,ColorBrush(ReadableInk(accent.Item3,paper)));
                if(style.Accents.Count==6)return style;
            }
        }
        return style;
    }

    static int UniqueWord(string text,string word){
        int result=-1;
        for(int at=text.IndexOf(word,StringComparison.Ordinal);at>=0;at=text.IndexOf(word,at+word.Length,StringComparison.Ordinal)){
            int end=at+word.Length;
            if(at>0 && AccentCharacter(text[at-1]) || end<text.Length && AccentCharacter(text[end]))continue;
            if(result>=0)return -1;
            result=at;
        }
        return result;
    }

    static SortedDictionary<int,Tuple<int,Brush>> MappedAccents(List<Tuple<int,int,Color>> mapping,string text,Color paper){
        if(mapping.Count==0 || mapping.Count>6 || mapping.Any(range=>range==null))return null;
        var result=new SortedDictionary<int,Tuple<int,Brush>>();
        var starts=StringInfo.ParseCombiningCharacters(text);
        int previous=0;
        foreach(var range in mapping.OrderBy(r=>r.Item1)){
            int at=range.Item1,length=range.Item2;
            if(at<previous || length<=0 || at>text.Length || length>text.Length-at)return null;
            int end=at+length;
            if(range.Item3.A!=255 || WhiteSpace(text,at,end) || Array.BinarySearch(starts,at)<0 ||
                end!=text.Length && Array.BinarySearch(starts,end)<0 || Chroma(range.Item3)<48)return null;
            result.Add(at,Tuple.Create(length,ColorBrush(ReadableInk(range.Item3,paper))));
            previous=end;
        }
        return result;
    }

    static TranslationStyle SampleStyle(BitmapSource frozen,Rect bounds,double rowHeight,int[] scratch){
        var style=new TranslationStyle();
        bounds.Height=Math.Min(bounds.Height,rowHeight);
        var rect=TranslationSampleRect(frozen,bounds,320,60,false);
        Color paper,ink;
        if(rect.Width<8 || !SampleColors(frozen,rect,scratch,out paper,out ink))return style;
        style.Flat=true;style.Paper=ColorBrush(paper);
        style.Ink=ColorBrush(ReadableInk(ink,paper));
        return style;
    }

    static bool SampleColors(BitmapSource frame,Int32Rect rect,int[] pixels,out Color paper,out Color inkColor,Color? knownPaper=null){
        paper=Colors.White;inkColor=Colors.Black;
        if(rect.IsEmpty)return false;
        int x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height;
        frame.CopyPixels(rect,pixels,4*w,0);
        int count=w*h,background=0;
        if(knownPaper.HasValue){
            var color=knownPaper.Value;
            background=color.R<<16 | color.G<<8 | color.B;
        }else{
            int votes=0;
            for(int i=0;i<count;i++){
                int color=pixels[i]&0xffffff;
                if(votes==0)background=color;
                votes+=background==color?1:-1;
            }
        }
        int peak,flat=FlatPixels(pixels,count,background,out peak);
        // Dense subpixel text can leave only a minority of background pixels inside its word box.
        if(flat<count*(knownPaper.HasValue?.30:.48)){
            // Dense bold text may cover much of the row. Check the strip immediately above it.
            if(knownPaper.HasValue || y==0)return false;
            var edge=new int[w];
            frame.CopyPixels(new Int32Rect(x,y-1,w,1),edge,w*4,0);
            int votes=0;
            foreach(int pixel in edge){
                int c=pixel&0xffffff;
                if(votes==0)background=c;
                votes+=background==c?1:-1;
            }
            int matching=0;
            foreach(int pixel in edge)if((pixel&0xffffff)==background)matching++;
            if(matching<w*.72)return false;
            if(FlatPixels(pixels,count,background,out peak)<count*.30)return false;
        }
        int r=background>>16,g=background>>8&255,b=background&255;
        paper=Color.FromRgb((byte)r,(byte)g,(byte)b);
        int light=3*r+6*g+b;
        inkColor=light>1250?Colors.Black:Colors.White;
        if(peak<100)return true;
        // Sample stroke interiors rather than the coloured antialiasing at the edges.
        int red=0,green=0,blue=0,solid=0;
        int candidate=0,core=0,vote=0,threshold=Math.Max(100,(int)(peak*.42));
        for(int i=0;i<count;i++){
            int c=pixels[i],cr=c>>16&255,cg=c>>8&255,cb=c&255;
            int distance=Math.Abs(cr-r)+Math.Abs(cg-g)+Math.Abs(cb-b);
            if(knownPaper.HasValue && distance>=threshold){
                if(vote==0)candidate=c;
                vote+=PixelDistance(c,candidate)<=36?1:-1;
                core++;
            }
            if(distance<peak*.89)continue;
            red+=cr;green+=cg;blue+=cb;solid++;
        }
        if(vote>0){
            // A dark punctuation mark must not outweigh the ink filling most of a word.
            int mr=0,mg=0,mb=0,matches=0;
            for(int i=0;i<count;i++){
                int c=pixels[i];
                if(PixelDistance(c,candidate)>36 || PixelDistance(c,background)<threshold)continue;
                mr+=c>>16&255;mg+=c>>8&255;mb+=c&255;matches++;
            }
            if(matches*2>core){red=mr;green=mg;blue=mb;solid=matches;}
        }
        if(solid<Math.Max(4,count/100))return true;
        red/=solid;green/=solid;blue/=solid;
        var sampled=Color.FromRgb((byte)red,(byte)green,(byte)blue);
        if(Math.Abs(light-3*red-6*green-blue)<850 && Chroma(sampled)<48)return true;
        inkColor=sampled;
        return true;
    }
}
