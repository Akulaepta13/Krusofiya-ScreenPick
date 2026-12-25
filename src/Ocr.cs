using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

internal sealed class OcrWord {
    public Rect Bounds;
    public string Text;
    public int Line;
}

internal static class LocalOcr {
    static List<Windows.Globalization.Language> Installed() {
        var all=OcrEngine.AvailableRecognizerLanguages;
        var chosen=new List<Windows.Globalization.Language>();
        foreach(string code in new[]{"ru","en"}) {
            var language=all.FirstOrDefault(l=>l.LanguageTag.Split('-')[0]==code);
            if(language!=null) chosen.Add(language);
        }
        if(chosen.Count==0 && all.Count>0) chosen.Add(all[0]);
        return chosen;
    }

    public static string Languages {
        get { return string.Join(", ", Installed().Select(l=>l.LanguageTag)); }
    }

    public static Task<List<OcrWord>> Read(BitmapSource frozen) {
        if(frozen==null || !frozen.IsFrozen) throw new ArgumentException("A frozen bitmap is required.","frozen");
        return Task.Run(async delegate {
            var engines=Installed().Select(OcrEngine.TryCreateFromLanguage).Where(e=>e!=null).ToList();
            if(engines.Count==0) return new List<OcrWord>();
            BitmapSource image=frozen;
            // Bound both dimensions and working memory on panoramic or very high-DPI captures.
            double scale=Math.Min((double)OcrEngine.MaxImageDimension/Math.Max(image.PixelWidth,image.PixelHeight),
                Math.Sqrt(16000000.0/image.PixelWidth/image.PixelHeight));
            if(scale<1) image=new TransformedBitmap(image,new ScaleTransform(scale,scale));
            if(image.Format!=PixelFormats.Gray8) image=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
            int w=image.PixelWidth,h=image.PixelHeight;
            double sx=(double)frozen.PixelWidth/w, sy=(double)frozen.PixelHeight/h;
            var pixels=new byte[checked(w*h)];
            image.CopyPixels(pixels,w,0);
            // .NET Framework and split system WinMD files project the same IBuffer differently.
            var buffer=(Windows.Storage.Streams.IBuffer)(object)pixels.AsBuffer();
            using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(buffer,BitmapPixelFormat.Gray8,w,h,BitmapAlphaMode.Ignore)) {
                var pages=await Task.WhenAll(engines.Select(engine=>Recognize(engine,bitmap,sx,sy)));
                if(pages.Length<2 || pages[0].Count==0) return pages.Last();
                PreferLatin(pages[0],pages[1]);
                return pages[0];
            }
        });
    }

    static async Task<List<OcrWord>> Recognize(OcrEngine engine,SoftwareBitmap bitmap,double sx,double sy) {
        var done=new TaskCompletionSource<OcrResult>();
        engine.RecognizeAsync(bitmap).Completed=(op,status)=>{
            try { done.TrySetResult(op.GetResults()); }
            catch(Exception ex) { done.TrySetException(ex); }
        };
        var result=await done.Task;
        var words=new List<OcrWord>();
        int line=0;
        foreach(var row in result.Lines) {
            foreach(var word in row.Words) {
                var r=word.BoundingRect;
                words.Add(new OcrWord { Text=word.Text,Line=line,Bounds=new Rect(r.X*sx,r.Y*sy,r.Width*sx,r.Height*sy) });
            }
            ++line;
        }
        return words;
    }

    // WinRT exposes no confidence scores. Keep the bilingual reading unless an aligned
    // English reading is a plausible Latin word or an address, never append a second page.
    static void PreferLatin(List<OcrWord> words,List<OcrWord> english) {
        var russian=new HashSet<int>(words.GroupBy(w=>w.Line)
            .Where(row=>row.Count(w=>Regex.IsMatch(w.Text,@"[А-Яа-яЁё]"))>row.Count()/2 && row.Count()>1)
            .Select(row=>row.Key));
        foreach(var alternative in english) {
            string s=alternative.Text;
            if(!Regex.IsMatch(s,@"^(?:[AaI]|[A-Z]?[a-z]{2,}[.,!?]?|[A-Za-z0-9_\-.:/@]+\.[A-Za-z]{2,}(?:/\S*)?)$")) continue;
            var a=alternative.Bounds;
            foreach(var word in words) {
                var b=word.Bounds;
                if(!a.IntersectsWith(b)) continue;
                var overlap=Rect.Intersect(a,b);
                if(overlap.Width*overlap.Height<.72*Math.Max(a.Width*a.Height,b.Width*b.Height)) continue;
                bool latinRow=!russian.Contains(word.Line);
                bool latinShape=latinRow && word.Text!=s && word.Text.Replace('I','l')==s.Replace('I','l');
                if(latinShape || ((latinRow || s.IndexOf('.')>0 && !s.EndsWith(".")) &&
                    Regex.IsMatch(word.Text,@"[А-Яа-яЁё]"))) {
                    word.Text=s;
                    word.Bounds=a;
                }
                break;
            }
        }
    }

    internal static IEnumerable<List<OcrWord>> Objects(List<OcrWord> row) {
        var matches=Regex.Matches(OcrSelection.Join(row),@"\S+@\S+\.\S+|\b(?:\d{1,3}\.){3}\d{1,3}\b|\+?\d(?:[ ()\-]*\d){6,18}");
        foreach(Match match in matches) {
            var group=new List<OcrWord>();
            int offset=0;
            foreach(var word in row) {
                if(offset<match.Index+match.Length && offset+word.Text.Length>match.Index) group.Add(word);
                offset+=word.Text.Length+1;
            }
            if(group.Count>0) yield return group;
        }
    }

    public static List<Rect> SensitiveBounds(IList<OcrWord> words) {
        var regions=new List<Rect>();
        foreach(var row in words.GroupBy(w=>w.Line))
        foreach(var group in Objects(row.ToList())) {
            var bounds=Rect.Empty;
            foreach(var word in group) bounds.Union(word.Bounds);
            regions.Add(bounds);
        }
        return regions;
    }
}

internal static class OcrSelection {
    public static int Hit(IList<OcrWord> words,Point p,Rect? screen=null) {
        if(words==null)return -1;
        int hit=-1;
        double best=double.PositiveInfinity;
        for(int i=0;i<words.Count;i++){
            var b=words[i].Bounds;
            if(p.X<b.Left || p.X>b.Right || screen.HasValue && !screen.Value.Contains(b))continue;
            // Short lowercase glyphs often leave a gap above or below the text baseline.
            double d=Math.Max(b.Top-p.Y,p.Y-b.Bottom);
            if(d<=0)return i;
            if(d<best && d<=Math.Min(3,b.Height*.26)){hit=i;best=d;}
        }
        return hit;
    }

    static int Closest(IList<OcrWord> words,Point p,Rect? screen) {
        int nearest=0;
        double distance=double.PositiveInfinity;
        for(int i=0;i<words.Count;i++) {
            var b=words[i].Bounds;
            if(screen.HasValue && !screen.Value.Contains(b))continue;
            double dx=Math.Max(0,Math.Max(b.Left-p.X,p.X-b.Right));
            double dy=Math.Max(0,Math.Max(b.Top-p.Y,p.Y-b.Bottom));
            // Keep the end on the current line when dragging past a short final word.
            double d=dx*dx+dy*dy*16;
            if(d<distance) {nearest=i;distance=d;}
        }
        return nearest;
    }

    public static List<OcrWord> Select(IList<OcrWord> words,Point anchor,Point pointer,bool byWords,Rect? screen=null) {
        var selected=new List<OcrWord>();
        int start=Hit(words,anchor,screen);
        if(start<0) return selected;
        // Don't snap across the seam until the pointer actually crosses it.
        if(screen.HasValue && (!screen.Value.Contains(pointer) || pointer.X>=screen.Value.Right || pointer.Y>=screen.Value.Bottom))screen=null;
        int end=Closest(words,pointer,screen);
        if(start==end && (anchor-pointer).Length<3) {
            var word=words[start];
            if(word.Text.Any(char.IsDigit)) {
                var row=words.Where(w=>w.Line==word.Line).ToList();
                foreach(var group in LocalOcr.Objects(row)) if(group.Contains(word)) return group;
            }
            return new List<OcrWord>{word};
        }
        if(start>end || (start==end && anchor.X>pointer.X)) {
            int swap=start;start=end;end=swap;
            var p=anchor;anchor=pointer;pointer=p;
        }
        for(int i=start;i<=end;i++) {
            var word=words[i];
            if(byWords || (i!=start && i!=end)) {selected.Add(word);continue;}
            // Windows OCR returns word boxes only. Interpolate graphemes, never split a surrogate pair.
            var b=word.Bounds;
            var indices=StringInfo.ParseCombiningCharacters(word.Text);
            if(indices.Length==0 || b.Width<=0) continue;
            double step=b.Width/indices.Length;
            int left=i==start?Math.Max(0,Math.Min(indices.Length-1,(int)Math.Floor((anchor.X-b.X)/step))):0;
            int right=i==end?Math.Max(left+1,Math.Min(indices.Length,(int)Math.Ceiling((pointer.X-b.X)/step))):indices.Length;
            int stop=right==indices.Length?word.Text.Length:indices[right];
            selected.Add(new OcrWord { Text=word.Text.Substring(indices[left],stop-indices[left]),Line=word.Line,
                Bounds=new Rect(b.X+step*left,b.Y,step*(right-left),b.Height) });
        }
        return selected;
    }

    internal sealed class Block {
        internal string Text;
        internal Rect Bounds;
        internal double RowHeight;
        internal int Rows;
    }

    static bool Wraps(Block a,Block b){
        double h=Math.Max(a.RowHeight,b.RowHeight);
        double gap=b.Bounds.Top-a.Bounds.Bottom;
        if(h<1 || Math.Min(a.RowHeight,b.RowHeight)<.55*h || gap<-.22*h || gap>1.12*h ||
           Math.Abs(a.Bounds.Left-b.Bounds.Left)>h || a.Bounds.Width<8*h || a.Text.Length<14)return false;
        if(Regex.IsMatch(a.Text,@"(?:[.!?:;…{}]|\.{2,})$") ||
           Regex.IsMatch(b.Text,@"^(?:[•●▪*–—-]|\d+[.)])\s") ||
           Regex.IsMatch(a.Text,@"[{}=]|://|\t"))return false;
        return b.Text.Length>0 && (char.IsLower(b.Text[0]) || char.IsDigit(b.Text[0]) ||
            a.Text.EndsWith(",") || a.Text.EndsWith("-") ||
            (a.Text.Length>=24 && b.Text.Contains(" ") && !b.Text.Contains("://")));
    }
    internal static List<Block> Blocks(IList<OcrWord> words){
        var all=new List<Block>();
        foreach(var group in words.GroupBy(w=>w.Line)){
            var row=group.ToList();
            var r=row.Aggregate(Rect.Empty,(box,w)=>Rect.Union(box,w.Bounds));
            var item=new Block{Text=Join(row),Bounds=r,RowHeight=r.Height,Rows=1};
            var last=all.LastOrDefault();
            if(last==null || !Wraps(last,item)){all.Add(item);continue;}
            last.Text+=(last.Text.EndsWith("-")?"":" ")+item.Text;
            last.Bounds=Rect.Union(last.Bounds,r);
            last.RowHeight=Math.Max(last.RowHeight,r.Height);
            last.Rows++;
        }
        return all;
    }
    internal static string Readable(IList<OcrWord> words){
        return string.Join(Environment.NewLine,Blocks(words).Select(line=>line.Text));
    }

    public static string Join(IList<OcrWord> words) {
        var text=new StringBuilder();
        for(int i=0;i<words.Count;i++) {
            if(i>0) text.Append(words[i].Line==words[i-1].Line?" ":Environment.NewLine);
            text.Append(words[i].Text);
        }
        return text.ToString();
    }
}
