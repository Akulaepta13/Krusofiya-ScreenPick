using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class RasterTextLayoutTest {
    sealed class Fixture {
        internal string Text;
        internal BitmapSource Frame;
        internal Rect Ink;
        internal Rect[] Cells;
    }

    static Fixture Render(string text,string font,int size,bool dark){
        var visual=new DrawingVisual();
        var foreground=dark?Brushes.Snow:Brushes.Black;
        var position=new Point(21,16);
        var layout=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(font),size,foreground,1);
        using(var drawing=visual.RenderOpen()){
            var background=dark?new SolidColorBrush(Color.FromRgb(29,33,41)):new SolidColorBrush(Color.FromRgb(249,249,245));
            drawing.DrawRectangle(background,null,new Rect(0,0,820,80));
            drawing.DrawText(layout,position);
        }
        var frame=new RenderTargetBitmap(820,80,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();
        return new Fixture{Text=text,Frame=frame,Ink=layout.BuildGeometry(position).Bounds,
            Cells=Enumerable.Range(0,text.Length).Select(i=>layout.BuildHighlightGeometry(position,i,1).Bounds).ToArray()};
    }

    static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}

    static Point Center(Rect bounds,double y){return new Point(bounds.Left+bounds.Width/2,y);}

    static void CheckWithKnownGlyphs(){
        var fixture=Render("Wi Wi","Arial",29,true);
        var source=new Rect(0,0,100,62);
        var glyphs=fixture.Cells.Select((cell,i)=>new PaddleGlyph(fixture.Text.Substring(i,1),cell.Left+2,
            cell.Left+cell.Width/2+2,cell.Right+2,i,i+1,.99f)).ToArray();
        var line=new PaddleLine(fixture.Ink,source,glyphs);
        var words=RasterTextLayout.Words(fixture.Frame,line,3);
        Check(words.Count==2 && words.All(w=>w.Line==3) && words[1].RasterSpaceBefore,"Aligned line and spacing metadata");
        Check(OcrSelection.Readable(words)==fixture.Text,"The decoded space must survive selection formatting");
        foreach(int offset in new[]{0,1,3,4})Check(TryPartial(fixture,words,offset,offset),"Narrow and wide letters must stay individually selectable");
        var blank=new RenderTargetBitmap(120,70,96,96,PixelFormats.Pbgra32);blank.Freeze();
        Check(RasterTextLayout.Words(blank,line,0).Count==0,"Never place a decoded line on blank pixels");
    }

    static void CheckMissingNumber(){
        var sample=Render("Temp 48126 units","Consolas",24,false);
        var left=new OcrWord{Text="Temp",Bounds=Rect.Union(sample.Cells[0],sample.Cells[3]),GapAfter="48126"};
        var right=new OcrWord{Text="units",Bounds=Rect.Union(sample.Cells[11],sample.Cells[15])};
        var pair=new List<OcrWord>{left,right};
        var filled=RasterTextLayout.RecoverNumbers(sample.Frame,pair,CancellationToken.None);
        Check(OcrSelection.Readable(filled)==sample.Text,"Restore a missing number between two selected words");
        left.GapAfter="48125";
        Check(RasterTextLayout.RecoverNumbers(sample.Frame,pair,CancellationToken.None)==pair,"Never override a conflicting digit");
        left.GapAfter="48126";
        right.Text="items";
        Check(RasterTextLayout.RecoverNumbers(sample.Frame,pair,CancellationToken.None)==pair,"Both anchors must match");
    }

    static bool TryPartial(Fixture fixture,List<OcrWord> words,int first,int last){
        var start=Center(fixture.Cells[first],fixture.Ink.Top+fixture.Ink.Height/2);
        var end=Center(fixture.Cells[last],start.Y);
        string expected=fixture.Text.Substring(first,last-first+1);
        var left=OcrSelection.Select(words,start,end,false,click:false);
        var right=OcrSelection.Select(words,end,start,false,click:false);
        return OcrSelection.Readable(left)==expected && OcrSelection.Readable(right)==expected;
    }

    static void CheckPositions(Fixture fixture,List<OcrWord> words,List<double> edgeErrors,ref int exact,ref int tested){
        int input=0;
        foreach(var word in words){
            while(fixture.Text[input]==' ')input++;
            int count=word.Text.Length;
            Check(word.GlyphEdges!=null && word.GlyphEdges.Length==count+1,"Missing grapheme boundaries for "+word.Text);
            for(int i=1;i<count;i++){
                double edge=word.Bounds.Left+word.Bounds.Width*word.GlyphEdges[i];
                edgeErrors.Add(Math.Abs(edge-fixture.Cells[input+i].Left));
            }
            exact+=TryPartial(fixture,words,input,input)?1:0;tested++;
            if(count>2){
                exact+=TryPartial(fixture,words,input+1,input+count-2)?1:0;tested++;
                exact+=TryPartial(fixture,words,input+count-1,input+count-1)?1:0;tested++;
            }
            input+=count;
        }
    }

    static bool MixedToken(string text){
        foreach(string token in text.Split(' ')){
            if(token.Any(c=>c>='a' && c<='z' || c>='A' && c<='Z') && token.Any(c=>c>='\u0400' && c<='\u052f'))return true;
        }
        return false;
    }

    static List<OcrWord> Detected(Fixture fixture,Point point,Dictionary<Rect,List<OcrWord>> cache){
        var area=new Rect(0,0,fixture.Frame.PixelWidth,fixture.Frame.PixelHeight);
        var bands=RasterText.Locate(fixture.Frame,area,point,CancellationToken.None);
        if(bands.Count==0)return new List<OcrWord>();
        var band=bands[0];
        List<OcrWord> words;
        if(cache.TryGetValue(band,out words))return words;
        var line=PaddleOcr.ReadLine(fixture.Frame,band,CancellationToken.None);
        words=RasterTextLayout.Words(fixture.Frame,line,0);
        cache.Add(band,words);return words;
    }

    static void CheckWindowsMisses(Fixture fixture,List<OcrWord> windows,List<OcrWord> local,Dictionary<Rect,List<OcrWord>> cache,
        ref int misses,ref int recovered,ref int detectedRecovery){
        for(int start=0;start<fixture.Text.Length;){
            if(fixture.Text[start]==' '){start++;continue;}
            int end=fixture.Text.IndexOf(' ',start);
            if(end<0)end=fixture.Text.Length;
            Rect cell=Rect.Union(fixture.Cells[start],fixture.Cells[end-1]);
            if(!windows.Any(w=>cell.Left<=w.Bounds.Left+w.Bounds.Width*.5 && cell.Right>=w.Bounds.Left+w.Bounds.Width*.5)){
                misses++;
                string token=fixture.Text.Substring(start,end-start);
                if(local.Any(w=>w.Text==token && cell.IntersectsWith(w.Bounds))){
                    recovered++;
                    if(recovered<=5)Console.WriteLine("Paddle recovered a Windows-missed box [{0}]",token);
                }
                var center=Center(cell,fixture.Ink.Top+fixture.Ink.Height/2);
                var detected=Detected(fixture,center,cache);
                if(detected.Any(w=>w.Text==token && w.Bounds.Contains(center)))detectedRecovery++;
            }
            start=end+1;
        }
    }

    static void CheckArt(){
        var visual=new DrawingVisual();
        var band=new Rect(20,20,205,34);
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(Brushes.MidnightBlue,null,new Rect(0,0,260,80));
            dc.DrawEllipse(Brushes.Tomato,new Pen(Brushes.Orange,3),new Point(37,35),17,15);
            dc.DrawRectangle(Brushes.Turquoise,new Pen(Brushes.SlateBlue,5),new Rect(72,21,34,29));
            dc.DrawLine(new Pen(Brushes.Snow,5),new Point(145,21),new Point(175,50));
            dc.DrawLine(new Pen(Brushes.Snow,5),new Point(175,21),new Point(145,50));
            dc.DrawEllipse(Brushes.Goldenrod,null,new Point(200,35),24,9);
        }
        var raster=new RenderTargetBitmap(260,80,96,96,PixelFormats.Pbgra32);
        raster.Render(visual);raster.Freeze();
        var line=PaddleOcr.ReadLine(raster,band,CancellationToken.None);
        var words=RasterTextLayout.Words(raster,line,0);
        Console.WriteLine("Icon only, a deliberately forced model crop: [{0}], confidence {1:F3}, placed {2}",line==null?"":line.Text,
            line==null?0:line.Confidence,words.Count);
        Check(words.Count==0,"A deliberately forced icon band must not produce a text selection");
        int detected=0,placed=0;
        foreach(int x in new[]{37,90,160,200}){
            var candidates=RasterText.Locate(raster,new Rect(0,0,raster.PixelWidth,raster.PixelHeight),new Point(x,35),CancellationToken.None);
            detected+=candidates.Count;
            foreach(var box in candidates){
                var candidate=PaddleOcr.ReadLine(raster,box,CancellationToken.None);
                placed+=RasterTextLayout.Words(raster,candidate,0).Count;
            }
        }
        Console.WriteLine("Icon only, four cursor positions: {0} detected bands, {1} placed words",detected,placed);
        Check(placed==0,"Photo and ordinary icons must remain outside local text selection");
    }

    static double Percentile(List<double> sorted,double percentile){return sorted[(int)Math.Ceiling(sorted.Count*percentile)-1];}

    static void Raster(bool compareWindows){
        string[] samples={"Close the cabin door","Trout swims upstream","Северный ветер ослаб","Проверить SHA256 записи",
            "Экран показывал Scene7","Скоро North Star появится","Display Task 41, затем stop","Ротор CTRL+F2 ещё работает",
            "Пройти по пути /data/agent42","I. l 1 O 0 — код","R++ | D#","x++ & y--","When spelling office makes a pair"};
        string[] fonts={"Segoe UI","Cascadia Mono","Arial","Georgia"};
        var edgeErrors=new List<double>();
        int total=0,modelRecognized=0,modelExact=0,aligned=0,layoutExact=0,absoluteExact=0,gestures=0,gesturesExact=0;
        int windowsExact=0,windowsMisses=0,modelRecovered=0,detectedRecovery=0,mixed=0;
        var minConfidence=new[]{.90,.95,.98};
        var highExact=new int[minConfidence.Length];var highWrong=new int[minConfidence.Length];
        var unmixedExact=new int[minConfidence.Length];var unmixedWrong=new int[minConfidence.Length];
        var modelTimes=new List<double>();var placementTimes=new List<double>();
        double firstModel=0;int detectedTests=0,detectedExact=0,detectedFirst=0;
        foreach(int px in new[]{13,17,23})
        foreach(bool dark in new[]{false,true}){
            for(int i=0;i<samples.Length;i++){
                string family=fonts[(i+(dark?1:0))%fonts.Length];
                var fixture=Render(samples[i],family,px,dark);
                total++;
                var windows=compareWindows?LocalOcr.Read(fixture.Frame).GetAwaiter().GetResult():null;
                if(compareWindows && OcrSelection.Readable(windows)==fixture.Text)windowsExact++;
                var clock=Stopwatch.StartNew();
                var decoded=PaddleOcr.ReadLine(fixture.Frame,fixture.Ink,CancellationToken.None);
                if(total==1)firstModel=clock.Elapsed.TotalMilliseconds;
                else modelTimes.Add(clock.Elapsed.TotalMilliseconds);
                if(decoded==null)continue;
                modelRecognized++;
                if(decoded.Text==fixture.Text)modelExact++;
                bool isMixed=MixedToken(decoded.Text);
                if(isMixed)mixed++;
                for(int level=0;level<minConfidence.Length;level++){
                    if(decoded.Confidence<minConfidence[level])continue;
                    if(decoded.Text==fixture.Text)highExact[level]++;else highWrong[level]++;
                    if(!isMixed){if(decoded.Text==fixture.Text)unmixedExact[level]++;else unmixedWrong[level]++;}
                }
                if(!isMixed && decoded.Confidence>=.98 && decoded.Text!=fixture.Text)
                    Console.WriteLine("High-confidence same-script error {0:F3}: [{1}] -> [{2}]",decoded.Confidence,fixture.Text,decoded.Text);
                clock.Restart();
                var words=RasterTextLayout.Words(fixture.Frame,decoded,0);
                placementTimes.Add(clock.Elapsed.TotalMilliseconds);
                var cache=new Dictionary<Rect,List<OcrWord>>();
                if(px==17){
                    detectedTests++;
                    var point=Center(fixture.Cells[0],fixture.Ink.Top+fixture.Ink.Height/2);
                    var detected=Detected(fixture,point,cache);
                    if(OcrSelection.Readable(detected)==fixture.Text)detectedExact++;
                    if(detected.Any(w=>w.Text==fixture.Text.Split(' ')[0] && w.Bounds.Contains(point)))detectedFirst++;
                }
                if(compareWindows)CheckWindowsMisses(fixture,windows,words,cache,ref windowsMisses,ref modelRecovered,ref detectedRecovery);
                if(words.Count==0){
                    Console.WriteLine("UNALIGNED {0} {1}px: [{2}] -> [{3}]",family,px,fixture.Text,decoded.Text);
                    continue;
                }
                aligned++;
                string value=OcrSelection.Readable(words);
                if(value==decoded.Text)layoutExact++;
                if(value==fixture.Text){
                    absoluteExact++;
                    CheckPositions(fixture,words,edgeErrors,ref gesturesExact,ref gestures);
                }else Console.WriteLine("NONEXACT {0} {1}px: [{2}] -> [{3}]",family,px,fixture.Text,value);
            }
        }
        Check(modelRecognized>0,"A real local recognizer did not return any lines");
        Check(gestures>0 && edgeErrors.Count>0,"There are no raster glyph boundaries to measure");
        edgeErrors.Sort();
        Console.WriteLine("Neutral raster: decoded {0}/{1}, text exact {2}/{1}, aligned {3}/{1}, preserves decoded text {4}/{3}, copy exact {5}/{1}",
            modelRecognized,total,modelExact,aligned,layoutExact,absoluteExact);
        Console.WriteLine("Glyph cuts n={0} p50={1:F2}px p95={2:F2}px; exact partial forward and reverse {3}/{4}",
            edgeErrors.Count,edgeErrors[edgeErrors.Count/2],edgeErrors[(int)Math.Ceiling(edgeErrors.Count*.95)-1],gesturesExact,gestures);
        if(compareWindows)Console.WriteLine("Windows exact {0}/{1}; absent word boxes {2}, recovered by model {3}, detector→model→word {4}",
            windowsExact,total,windowsMisses,modelRecovered,detectedRecovery);
        Console.WriteLine("Lines with internally mixed token {0}",mixed);
        for(int i=0;i<minConfidence.Length;i++)Console.WriteLine("Confidence ≥{0:F2}: {1} exact, {2} wrong; without mixed tokens {3} exact, {4} wrong",
            minConfidence[i],highExact[i],highWrong[i],unmixedExact[i],unmixedWrong[i]);
        modelTimes.Sort();placementTimes.Sort();
        Console.WriteLine("Independent model cold {0:F1} ms, warm p50/p95 {1:F1}/{2:F1} ms; placement p95 {3:F2} ms; detector→model exact row {4}/{5}, first word at cursor {6}/{5} at 17px",
            firstModel,Percentile(modelTimes,.5),Percentile(modelTimes,.95),Percentile(placementTimes,.95),detectedExact,detectedTests,detectedFirst);
    }

    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        try{CheckWithKnownGlyphs();Raster(!args.Contains("--raster-only"));CheckMissingNumber();CheckArt();return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
