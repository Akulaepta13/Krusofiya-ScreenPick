using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    static void RequireParagraphColor(bool condition,string detail){
        if(!condition)throw new InvalidOperationException("Paragraph colors: "+detail);
    }

    static BitmapSource ParagraphColorFrame(string[] text,Brush[] colors,Brush paper,int rowSize,out OcrSelection.Block block,int tintedStop=-1,
        string family="Segoe UI",int font=20,FontWeight? weight=null){
        var visual=new DrawingVisual();
        var words=new List<OcrWord>();
        const int width=1200;
        int height=36+32*((text.Length+rowSize-1)/rowSize);
        using(var draw=visual.RenderOpen()){
            draw.DrawRectangle(paper,null,new Rect(0,0,width,height));
            double x=12;
            for(int i=0;i<text.Length;i++){
                int row=i/rowSize;
                if(i%rowSize==0)x=12;
                var position=new Point(x,12+row*32);
                var word=new FormattedText(text[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface(new FontFamily(family),FontStyles.Normal,weight??FontWeights.Normal,FontStretches.Normal),font,colors[i],1);
                if(i==tintedStop)word.SetForegroundBrush(Brushes.MidnightBlue,text[i].Length-1,1);
                var bounds=word.BuildGeometry(position).Bounds;
                draw.DrawText(word,position);
                words.Add(new OcrWord{Text=text[i],Line=row,Bounds=bounds});
                x+=word.Width+6;
            }
        }
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();
        block=new OcrSelection.Block{Text=string.Join(" ",text),Words=words,RowHeight=words[0].Bounds.Height,
            Bounds=words.Aggregate(Rect.Empty,(bounds,w)=>Rect.Union(bounds,w.Bounds))};
        return bitmap;
    }

    static BitmapSource DenseAccentStrokes(BitmapSource frame,OcrSelection.Block block,params int[] words){
        var visual=new DrawingVisual();
        var stripe=new[]{Brushes.White,Brushes.White,Brushes.White,Brushes.White,Brushes.Blue,Brushes.Blue,
            Brushes.Blue,Brushes.Blue,Brushes.MediumBlue,Brushes.DarkViolet};
        using(var draw=visual.RenderOpen()){
            draw.DrawImage(frame,new Rect(0,0,frame.PixelWidth,frame.PixelHeight));
            foreach(int i in words){
                var box=block.Words[i].Bounds;
                int left=(int)Math.Floor(box.Left),top=(int)Math.Floor(box.Top);
                for(int x=left;x<Math.Ceiling(box.Right);x++)
                    draw.DrawRectangle(stripe[(x-left)%stripe.Length],null,new Rect(x,top,1,Math.Ceiling(box.Bottom)-top));
            }
        }
        var bitmap=new RenderTargetBitmap(frame.PixelWidth,frame.PixelHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }

    void CheckOutlinedControls(){
        foreach(bool dark in new[]{false,true})
        foreach(int scale in new[]{1,2}){
            var paper=dark?Brushes.Black:Brushes.White;
            var edge=dark?Brushes.DarkSlateGray:Brushes.LightGray;
            var image=new DrawingVisual();
            using(var draw=image.RenderOpen()){
                draw.PushTransform(new ScaleTransform(scale,scale));
                draw.DrawRectangle(paper,null,new Rect(0,0,280,100));
                var pen=new Pen(edge,1);
                draw.DrawRoundedRectangle(null,pen,new Rect(28.5,20.5,112,46),23,23);
                draw.DrawEllipse(null,pen,new Point(168.5,43.5),23,23);
                draw.Pop();
            }
            var frame=new RenderTargetBitmap(280*scale,100*scale,96,96,PixelFormats.Pbgra32);
            frame.Render(image);frame.Freeze();
            var source=new Rect(46*scale,36*scale,77*scale,15*scale);
            var box=FindTranslationContainer(frame,source,source.Height,new int[320*60],dark?0:0xffffff);
            RequireParagraphColor(!box.IsEmpty && box.Contains(source) && box.Left>34*scale && box.Right<135*scale &&
                box.Top>21*scale && box.Bottom<66*scale,"outline lost or translated over the neighbouring icon");
            Rect placed;
            var style=new TranslationStyle{Flat=true,Paper=paper,Ink=dark?Brushes.White:Brushes.Black};
            var card=TranslationCard(source,box,new Rect[0],"Мой профиль",15*scale,false,false,style,out placed);
            RequireParagraphColor(card!=null && box.Contains(placed) &&
                ((System.Windows.Controls.TextBlock)card.Child).TextAlignment==TextAlignment.Center,
                "outlined label clipped or off centre");
        }
        var text=new Rect(110,34,38,14);
        var neighbours=new[]{new Rect(60,34,35,14),new Rect(162,34,40,14)};
        Rect label;
        var shortStyle=new TranslationStyle{Flat=true,Paper=Brushes.White,Ink=Brushes.Black};
        var translated=TranslationCard(text,new Rect(0,0,340,80),neighbours,"Платежи",12,false,false,shortStyle,out label);
        RequireParagraphColor(translated!=null && label.Height<26 && label.Contains(text) &&
            neighbours.All(r=>!r.IntersectsWith(label)),"split a single short caption or covered its neighbour");
        Console.WriteLine("PASS single words and outlined labels preserve adjacent controls at two scales and in both themes");
    }

    void CheckTightTranslations(){
        var style=new TranslationStyle{Flat=true,Paper=Brushes.White,Ink=Brushes.Black};
        var panel=new Rect(0,0,600,200);
        var source=new Rect(60,80,170,18);
        var next=new Rect(60,116,210,12);
        Rect bounds;
        var card=TranslationCard(source,panel,new[]{next},"Встреча гостей",23,false,false,style,out bounds,6);
        RequireParagraphColor(card!=null && bounds.Contains(source) && bounds.Top+card.Padding.Top>=source.Top+6 &&
            bounds.Bottom<next.Top,"partially obscured heading was lost or painted over the next line");
        card=TranslationCard(source,panel,new[]{next},"Календарь",20,false,false,style,out bounds,-3);
        RequireParagraphColor(card!=null && bounds.Contains(source) && bounds.Bottom-card.Padding.Bottom<=source.Bottom-3,
            "lower edge of a caption intersects the toolbar");
        var row=new Rect(24,100,410,10);
        var neighbours=new[]{new Rect(25,87,420,10),new Rect(25,112,420,10)};
        const string text="Короткие строки статьи и заголовки должны оставаться читаемыми.";
        card=TranslationCard(row,panel,neighbours,text,12,true,false,style,out bounds);
        RequireParagraphColor(card!=null && bounds.Contains(row) && neighbours.All(r=>!Cover(r,bounds)) &&
            card.Child.DesiredSize.Height<=card.Height && ((System.Windows.Controls.TextBlock)card.Child).FontSize>=10.5,
            "dense article lost a complete row despite sufficient room");
        RequireParagraphColor(TranslationCard(row,panel,neighbours,text+text,12,true,false,style,out bounds)==null,
            "oversized article clipped instead of remaining in full text");
        Console.WriteLine("PASS partially obscured heading and compact article without clipping");
    }

    void CheckColoredMenu(){
        var visual=new DrawingVisual();
        using(var draw=visual.RenderOpen()){
            draw.DrawRectangle(Brushes.White,null,new Rect(0,0,400,140));
            draw.DrawRectangle(Brushes.DarkBlue,null,new Rect(60,10,280,120));
            foreach(int y in new[]{50,90})draw.DrawRectangle(Brushes.White,null,new Rect(60,y,280,1));
        }
        var image=new RenderTargetBitmap(400,140,96,96,PixelFormats.Pbgra32);
        image.Render(visual);image.Freeze();
        var source=new Rect(162,64,76,12);
        var box=FindTranslationContainer(image,source,12,new int[320*60],Colors.DarkBlue.B);
        var style=new TranslationStyle{Flat=true,Paper=Brushes.DarkBlue,Ink=Brushes.White};
        Rect bounds;
        const string caption="Дополнительные инструменты для пользователей";
        var card=TranslationCard(source,box,new Rect[0],caption,14,false,false,style,out bounds);
        RequireParagraphColor(box==new Rect(60,51,280,39) && card!=null && box.Contains(bounds) &&
            bounds.Width>source.Width*1.5 && card.Child.DesiredSize.Height<=bounds.Height,
            "coloured menu ignored free space or covered a neighbouring row");
        RequireParagraphColor(TranslationCard(source,box,new[]{new Rect(252,60,80,24)},caption+caption,14,
            false,false,style,out bounds)==null,"long caption was clipped or covered its neighbour");
        Console.WriteLine("PASS coloured menu rows wrap between one-pixel separators");
    }

    void CheckParagraphTypography(){
        if(SystemParameters.HighContrast)return;
        var saved=frozen;
        var fixtures=new List<OcrSelection.Block>();
        string[] words={"Minimum","visible","pixel","widths","vary","quite","widely","when","rendered","onscreen"};
        try{
            foreach(string family in new[]{"Segoe UI","Consolas"})
            foreach(int size in new[]{16,24,31})
            foreach(bool bold in new[]{false,true}){
                OcrSelection.Block block;
                bool dark=size==24;
                frozen=ParagraphColorFrame(words,words.Select(w=>dark?Brushes.White:Brushes.Black).ToArray(),
                    dark?Brushes.Black:Brushes.White,10,out block,-1,family,size,bold?FontWeights.Bold:FontWeights.Normal);
                fixtures.Add(block);
                var style=StyleFor(block,"Переведённый текст абзаца");
                Console.WriteLine("TYPE {0} {1}px {2}: {3} {4:F1}px bold={5}",family,size,bold,
                    style.Family==null?"default":style.Family.Source,style.SourceFontPixels,style.Bold);
                RequireParagraphColor(bold==style.Bold,"weight "+family+" "+size+" expected "+bold);
                RequireParagraphColor(Math.Abs(style.SourceFontPixels-size)<=size*.12,"source size "+family+" "+size);
                if(family=="Consolas")RequireParagraphColor(style.Family!=null && style.Family.Source==family,"monospaced family");
            }

            OcrSelection.Block regular;
            var source=ParagraphColorFrame(words,words.Select(w=>Brushes.Black).ToArray(),
                Brushes.White,10,out regular,-1,"Segoe UI",20);
            var rule=new DrawingVisual();
            using(var draw=rule.RenderOpen()){
                draw.DrawImage(source,new Rect(0,0,source.PixelWidth,source.PixelHeight));
                draw.DrawRectangle(Brushes.Black,null,new Rect(regular.Bounds.Left,regular.Bounds.Top-7,320,6));
            }
            var decorated=new RenderTargetBitmap(source.PixelWidth,source.PixelHeight,96,96,PixelFormats.Pbgra32);
            decorated.Render(rule);decorated.Freeze();frozen=decorated;
            var bounds=regular.Bounds;bounds.Union(new Point(bounds.Left,bounds.Top-7));regular.Bounds=bounds;
            fixtures.Add(regular);
            var body=StyleFor(regular,"Абзац под линией");
            RequireParagraphColor(body.Flat && !body.Bold && body.SourceFontPixels>0,"a nearby thick rule made text bold");
            var clock=Stopwatch.StartNew();
            for(int i=0;i<20;i++)SampleTypography(regular,body);
            Console.WriteLine("PASS typography: 12 weight and size controls, monospace and regular text by a thick rule; 20 samples {0:F1} ms",
                clock.Elapsed.TotalMilliseconds);
        }finally{
            foreach(var block in fixtures)translationStyles.Remove(block);
            frozen=saved;
        }
    }

    void CheckParagraphColors(){
        var saved=frozen;
        var blue=Brushes.Blue;
        var green=Brushes.Green;
        OcrSelection.Block block;
        frozen=ParagraphColorFrame(new[]{"Open","research","team","with","secure","storage","Atlas","C++"},
            new[]{Brushes.Black,blue,blue,Brushes.Black,green,green,blue,blue},Brushes.White,8,out block);
        var current=frozen;
        try{
            // The raster snapshot is independent of the WPF host and is sampled on a worker.
            var source=Task.Run(()=>SourceAccents(current,block)).GetAwaiter().GetResult();
            RequireParagraphColor(source.Select(r=>block.Text.Substring(r.Item1,r.Item2))
                .SequenceEqual(new[]{"research team","secure storage","Atlas C++"}),"source offsets or contiguous runs");
            if(!SystemParameters.HighContrast){
                const string result="Хранилище защищено. Исследовательская группа открыла Atlas.";
                const string storage="Хранилище защищено",team="Исследовательская группа";
                var fallback=StyleFor(block,result);
                RequireParagraphColor(fallback.Accents!=null && fallback.Accents.Count==1 &&
                    fallback.Accents.ContainsKey(result.IndexOf("Atlas",StringComparison.Ordinal)),"exact fallback assigned a translated word");
                translatedAccents[block]=new List<Tuple<int,int,Color>>{
                    Tuple.Create(result.IndexOf(team,StringComparison.Ordinal),team.Length,source[0].Item3),
                    Tuple.Create(0,storage.Length,source[1].Item3),
                    Tuple.Create(result.IndexOf("Atlas",StringComparison.Ordinal),5,source[2].Item3)};
                var style=StyleFor(block,result);
                var line=TranslationLine(result,18,style);
                var runs=line.Inlines.OfType<Run>().ToList();
                Color first=((SolidColorBrush)runs[0].Foreground).Color;
                Color second=((SolidColorBrush)runs.Single(r=>r.Text==team).Foreground).Color;
                RequireParagraphColor(first.G>first.B+60 && second.B>second.G+120 &&
                    string.Concat(runs.Select(r=>r.Text))==result && AutomationProperties.GetName(line)==result,
                    "translated and reordered colors or accessible text");
                translatedAccents[block]=new List<Tuple<int,int,Color>>{
                    Tuple.Create(0,5,Colors.Blue),Tuple.Create(4,9,Colors.Green)};
                RequireParagraphColor(StyleFor(block,result).Accents.Count==1,"overlapping spans must fall back atomically");
                translatedAccents[block]=new List<Tuple<int,int,Color>>{Tuple.Create(1,1,Colors.Blue)};
                RequireParagraphColor(StyleFor(block,char.ConvertFromUtf32(0x1f426)+" текст").Accents==null,"split a Unicode glyph");
                translatedAccents.Remove(block);
                RequireParagraphColor(StyleFor(block,"Atlas и AtlasPro").Accents.Count==1 &&
                    StyleFor(block,"Atlas и Atlas").Accents==null && StyleFor(block,"AtlasPro").Accents==null,
                    "ambiguous or partial exact match");
                RequireParagraphColor(StyleFor(block,"Код C++").Accents.Count==1 &&
                    StyleFor(block,"Код C+++").Accents==null,"partial technical literal");

                const string pale="Светлая ссылка";
                translatedAccents[block]=new List<Tuple<int,int,Color>>{Tuple.Create(0,pale.Length,Colors.SkyBlue)};
                var adjusted=((SolidColorBrush)StyleFor(block,pale).Accents[0].Item2).Color;
                RequireParagraphColor(1.05/(Luminance(adjusted)+.05)>=4.5 && adjusted.B>adjusted.R+35,
                    "weak foreground was not made legible");
            }

            OcrSelection.Block dense;
            OcrSelection.Block tinted;
            var navy=Brushes.MidnightBlue;
            var tintedFrame=ParagraphColorFrame(new[]{"Most","words","are","navy","but","highlighted","phrases.","are","brighter","here"},
                new[]{navy,navy,navy,navy,navy,blue,blue,navy,green,navy},Brushes.White,5,out tinted,6);
            RequireParagraphColor(SourceAccents(tintedFrame,tinted).Select(r=>tinted.Text.Substring(r.Item1,r.Item2))
                .SequenceEqual(new[]{"highlighted phrases","brighter"}),"a tinted body became an accent");

            string[] phrase={"Review","the","following","older","notes","and","compare","public","and","private","endpoints","today."};
            OcrSelection.Block subpixel;
            var phraseInks=phrase.Select((word,index)=>index>=7 && index<=10?blue:Brushes.Black).ToArray();
            var soft=ParagraphColorFrame(phrase,phraseInks,Brushes.White,12,out subpixel);
            var sampled=SourceAccents(DenseAccentStrokes(soft,subpixel,7,9),subpixel);
            RequireParagraphColor(sampled.Select(r=>subpixel.Text.Substring(r.Item1,r.Item2))
                .SequenceEqual(new[]{"public and private endpoints"}),"dense strokes broke one accent");
            phraseInks[8]=Brushes.Black;
            soft=ParagraphColorFrame(phrase,phraseInks,Brushes.White,12,out subpixel);
            sampled=SourceAccents(DenseAccentStrokes(soft,subpixel,7,9),subpixel);
            RequireParagraphColor(sampled.Select(r=>subpixel.Text.Substring(r.Item1,r.Item2))
                .SequenceEqual(new[]{"public","private endpoints"}),"painted a real uncolored word between accents");

            string[] tokens=Enumerable.Range(0,60).Select(i=>"item"+i).ToArray();
            var tones=tokens.Select((word,index)=>index%3==0?blue:index%3==1?green:Brushes.Black).ToArray();
            var many=ParagraphColorFrame(tokens,tones,Brushes.White,10,out dense);
            var watch=Stopwatch.StartNew();
            for(int i=0;i<15;i++)
                RequireParagraphColor(SourceAccents(many,dense).Count==6,"six-accent cap or dense accents");
            Console.WriteLine("PASS paragraph colors: source ranges, reordered runs, exact fallback, contrast, dense strokes, neutral gaps and six-accent cap; 15 dense samples {0:F1} ms",
                watch.Elapsed.TotalMilliseconds);
            CheckParagraphTypography();
            CheckOutlinedControls();
            CheckTightTranslations();
            CheckColoredMenu();
        }finally{
            translatedAccents.Remove(block);translationStyles.Remove(block);frozen=saved;
        }
    }
}
