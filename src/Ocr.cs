using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using System.Threading;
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
    public double[] GlyphEdges;
    public bool Rotated;
    internal bool ScreenLine;
    internal OcrWord Alternative,SliceSource,JoinedFrom;
    internal string PeerText,ZeroCandidate,GapAfter;
    internal int SliceOffset;
    internal bool RasterSpaceBefore,Agreed,RoundLetter;
}

internal sealed class IncompleteOcrPage : List<OcrWord> {
    internal IncompleteOcrPage(IEnumerable<OcrWord> words) : base(words) {}
}

internal static class LocalOcr {
    internal const int SequentialFramePixels=6*1024*1024;
    static readonly Regex Cyrillic=new Regex(@"[А-Яа-яЁё]",RegexOptions.Compiled);
    static readonly Regex LatinLookalikes=new Regex(@"^[АВЕКМНОРСТУХаеорсухкмтнп]+[.,!?;:]?$",RegexOptions.Compiled);
    static readonly Regex LatinWord=new Regex(@"^[A-Za-z]{2,}[.,!?;:]?$",RegexOptions.Compiled);
    internal static readonly Regex Percent=new Regex(@"^\d+(?:[.,]\d+)?[%‰]$",RegexOptions.Compiled);
    static readonly Regex DistinctLatinCaps=new Regex(@"^(?=[A-Z]*[DFGIJLNQRSVWZ])[A-Z]{4,8}$",RegexOptions.Compiled);
    static readonly Regex Email=new Regex(@"^[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}$",RegexOptions.Compiled);
    static readonly Regex Url=new Regex(@"^https?://[A-Za-z0-9.-]+\.[A-Za-z]{2,}(?:[/?#][!-~]*)?$",RegexOptions.Compiled|RegexOptions.IgnoreCase);
    static readonly Regex Host=new Regex(@"^[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}$",RegexOptions.Compiled);
    static readonly Regex Shortcut=new Regex(@"^(?:(?:Ctrl|Alt|Shift|Win)\+)+(?:[A-Z0-9]|F[1-9][0-9]?|Esc|Enter|Space|Tab|Del)$",RegexOptions.Compiled);

    static List<Windows.Globalization.Language> Installed(string exact=null) {
        var all=OcrEngine.AvailableRecognizerLanguages;
        if(exact!=null)return all.Where(l=>l.LanguageTag.Equals(exact,StringComparison.OrdinalIgnoreCase)).ToList();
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
        return Read(frozen,CancellationToken.None);
    }

    public static Task<List<OcrWord>> Read(BitmapSource frozen,CancellationToken token) {
        return Read(frozen,token,false);
    }

    internal static Task<List<OcrWord>> Read(BitmapSource frozen,CancellationToken token,bool fast,string language=null,Action firstPassReady=null) {
        if(frozen==null || !frozen.IsFrozen) throw new ArgumentException("A frozen bitmap is required.","frozen");
        return Task.Run(async delegate {
            var installed=Installed(language);
            var engines=installed.Select(CreateEngine).Where(e=>e!=null).ToList();
            if(engines.Count==0) throw new InvalidOperationException("Windows OCR is unavailable.");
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
            List<OcrWord>[] pages;
            using(var bitmap=GrayBitmap(pixels,w,h)) {
                // Large rasters make each Windows recognizer allocate its own full-size scratch images.
                Task<List<OcrWord>>[] reads;
                if(!fast && pixels.Length>=SequentialFramePixels && engines.Count>1) {
                    reads=new Task<List<OcrWord>>[engines.Count];
                    for(int i=0;i<reads.Length;i++) {
                        if(i>0) {
                            // SuccessfulPages observes every outcome even if the first language fails.
                            await Task.WhenAny(reads[i-1]);
                            token.ThrowIfCancellationRequested();
                            if(i==1 && firstPassReady!=null)firstPassReady();
                        }
                        reads[i]=Recognize(engines[i],bitmap,sx,sy,token);
                    }
                } else {
                    if(firstPassReady!=null)firstPassReady();
                    reads=engines.Select(engine=>Recognize(engine,bitmap,sx,sy,token)).ToArray();
                }
                pages=await SuccessfulPages(reads,token);
            }
            var words=pages[0];
            if(pages.Length==2) {
                // The primary page can omit a whole literal. Check the other reading
                // against the pixels before deciding whether it can fill that gap.
                // Measuring a tilted word also adjusts its box. Do that only after alignment.
                var codes=pages[1].Where(item=>!item.Rotated && item.Text.Length>=10 && "xX".IndexOf(item.Text[1])>=0)
                    .Concat(words.Where(item=>!item.Rotated && item.Text.Contains("-") && item.Text.Contains("О"))).ToList();
                if(codes.Count>0)OcrSelection.MeasureGlyphs(codes,pixels,w,h,sx,sy);
                words=Merge(words,pages[1]);
                if(!fast)await Refine(frozen,engines[0],engines[1],words,pages[1],token);
            }
            token.ThrowIfCancellationRequested();
            OcrSelection.MeasureGlyphs(words,pixels,w,h,sx,sy);
            NormalizeHexPrefixes(words);
            foreach(var word in words)
                if(word.Alternative==null)word.Alternative=OcrAgreement.ScriptCandidate(word);
            token.ThrowIfCancellationRequested();
            return pages.Length<installed.Count?new IncompleteOcrPage(words):words;
        },token);
    }

    static OcrEngine CreateEngine(Windows.Globalization.Language language) {
        try { return OcrEngine.TryCreateFromLanguage(language); }
        catch(System.Runtime.InteropServices.COMException) { return null; }
    }

    internal static async Task<List<OcrWord>[]> SuccessfulPages(Task<List<OcrWord>>[] reads,CancellationToken token) {
        try { return await Task.WhenAll(reads); }
        catch {
            token.ThrowIfCancellationRequested();
            var pages=reads.Where(read=>read.Status==TaskStatus.RanToCompletion).Select(read=>read.Result).ToArray();
            if(pages.Length==0) throw;
            return pages;
        }
    }

    static SoftwareBitmap GrayBitmap(byte[] pixels,int w,int h) {
        // .NET Framework and split system WinMD files project the same IBuffer differently.
        var buffer=(Windows.Storage.Streams.IBuffer)(object)pixels.AsBuffer();
        return SoftwareBitmap.CreateCopyFromBuffer(buffer,BitmapPixelFormat.Gray8,w,h,BitmapAlphaMode.Ignore);
    }

    static async Task<List<OcrWord>> Recognize(OcrEngine engine,SoftwareBitmap bitmap,double sx,double sy,CancellationToken token) {
        token.ThrowIfCancellationRequested();
        var done=new TaskCompletionSource<OcrResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operation=engine.RecognizeAsync(bitmap);
        operation.Completed=(op,status)=>{
            try {
                if(status==Windows.Foundation.AsyncStatus.Canceled) done.TrySetCanceled();
                else done.TrySetResult(op.GetResults());
            }
            catch(Exception ex) { done.TrySetException(ex); }
        };
        OcrResult result;
        using(token.Register(()=>{
            try { operation.Cancel(); }
            catch(System.Runtime.InteropServices.COMException) { }
        })) result=await done.Task;
        token.ThrowIfCancellationRequested();
        var words=new List<OcrWord>();
        var rotation=Matrix.Identity;
        double angle=result.TextAngle.GetValueOrDefault();
        if(angle!=0)rotation.RotateAt(angle,bitmap.PixelWidth/2.0,bitmap.PixelHeight/2.0);
        var image=new Rect(0,0,bitmap.PixelWidth,bitmap.PixelHeight);
        int line=0;
        foreach(var row in result.Lines) {
            foreach(var word in row.Words) {
                var r=word.BoundingRect;
                var bounds=new Rect(r.X,r.Y,r.Width,r.Height);
                bounds.Transform(rotation);
                bounds.Intersect(image);
                if(!bounds.IsEmpty && bounds.Width>0 && bounds.Height>0 && !string.IsNullOrWhiteSpace(word.Text))
                    words.Add(new OcrWord{Text=word.Text,Line=line,Rotated=Math.Abs(angle)>.1,
                        Bounds=new Rect(bounds.X*sx,bounds.Y*sy,bounds.Width*sx,bounds.Height*sy)});
            }
            ++line;
        }
        return words;
    }

    static bool SameBand(Rect a,Rect b) {
        return Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top)>=.55*Math.Min(a.Height,b.Height) &&
            Math.Abs((a.Top+a.Bottom-b.Top-b.Bottom)/2)<=.48*Math.Max(a.Height,b.Height);
    }

    static double OverlapX(Rect a,Rect b) {
        return Math.Max(0,Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left));
    }

    static Rect WordBounds(IEnumerable<OcrWord> words) {
        return words.Aggregate(Rect.Empty,(bounds,w)=>Rect.Union(bounds,w.Bounds));
    }

    // Compare hypotheses only inside the same band and horizontal span. WinRT supplies no confidence.
    internal static List<OcrWord> Merge(List<OcrWord> bilingual,List<OcrWord> english) {
        if(bilingual.Count==0)return english;
        var alternatives=english.GroupBy(w=>w.Line).Select(row=>new { Words=row.OrderBy(w=>w.Bounds.Left).ToList(), Bounds=WordBounds(row) }).ToList();
        bool englishPage=false;
        if(bilingual.Count(w=>Cyrillic.IsMatch(w.Text))==1) {
            var englishWords=new HashSet<string>(english.Where(w=>LatinWord.IsMatch(w.Text)).Select(w=>w.Text));
            englishPage=bilingual.Select(w=>w.Text).Where(englishWords.Contains).Distinct().Take(3).Count()==3;
        }
        var result=new List<OcrWord>(bilingual.Count);
        foreach(var group in bilingual.GroupBy(w=>w.Line)) {
            var row=group.OrderBy(w=>w.Bounds.Left).ToList();
            var bounds=WordBounds(row);
            var alternative=alternatives.Where(item=>SameBand(bounds,item.Bounds) && OverlapX(bounds,item.Bounds)>0)
                .OrderByDescending(item=>OverlapX(bounds,item.Bounds)).FirstOrDefault();
            if(alternative!=null) MergeRow(row,alternative.Words,group.Key,englishPage,bilingual);
            result.AddRange(row);
        }
        return result;
    }

    static void MergeRow(List<OcrWord> row,List<OcrWord> alternatives,int line,bool englishPage,List<OcrWord> page) {
        int latin=row.Count(w=>LatinWord.IsMatch(w.Text));
        int cyrillic=row.Count(w=>Cyrillic.IsMatch(w.Text));
        for(int n=0;n<alternatives.Count;n++) {
            var alt=alternatives[n];
            var a=alt.Bounds;
            int start=row.FindIndex(w=>SameBand(w.Bounds,a) && OverlapX(w.Bounds,a)>=.45*Math.Min(a.Width,w.Bounds.Width));
            if(start<0) {
                var tail=row[row.Count-1];
                if(!alt.Rotated && !tail.Rotated && SameBand(tail.Bounds,a) && a.Left>=tail.Bounds.Right &&
                    a.Left-tail.Bounds.Right<=1.4*Math.Min(a.Height,tail.Bounds.Height) &&
                    Regex.IsMatch(alt.Text,@"^0[xX](?:[0-9A-Fa-f]{8}){1,2}[.,;:!?]?$") &&
                    CodeLabel.IsMatch(tail.Text) && !page.Any(w=>w.Line!=line && w.Bounds.IntersectsWith(a))){
                    row.Add(new OcrWord{Text=alt.Text,Bounds=a,Line=line});
                    continue;
                }
                // Keep a hint, never insert an unconfirmed word into a blank column.
                int next=row.FindIndex(w=>w.Bounds.Left>=a.Right);
                if(next>0 && !alt.Rotated && alt.Text.Length>=3 && SameBand(row[next-1].Bounds,a) &&
                    SameBand(row[next].Bounds,a) && a.Left>=row[next-1].Bounds.Right &&
                    Math.Max(a.Left-row[next-1].Bounds.Right,row[next].Bounds.Left-a.Right)<=1.4*a.Height)
                    row[next-1].GapAfter=alt.Text;
                // Recover a missing word between agreeing neighbors. Broader gaps can contain icons or other columns.
                if(n==0 || n==alternatives.Count-1 || latin<cyrillic)continue;
                bool percent=Percent.IsMatch(alt.Text);
                if(!percent && !LatinWord.IsMatch(alt.Text))continue;
                var previous=alternatives[n-1];
                int before=row.FindIndex(w=>Agrees(w,previous) || percent && w.PeerText==previous.Text &&
                    SameBand(w.Bounds,previous.Bounds) && OverlapX(w.Bounds,previous.Bounds)>=.85*Math.Max(w.Bounds.Width,previous.Bounds.Width));
                if(before<0 || before+1>=row.Count || !Agrees(row[before+1],alternatives[n+1]))continue;
                var left=row[before].Bounds;
                var right=row[before+1].Bounds;
                if(a.Left>=left.Right && a.Right<=right.Left && a.Left-left.Right<.85*a.Height && right.Left-a.Right<.85*a.Height)
                    row.Insert(before+1,new OcrWord{Text=alt.Text,Bounds=a,Line=line,Rotated=alt.Rotated});
                continue;
            }
            int end=start+1;
            while(end<row.Count && SameBand(row[end].Bounds,a) &&
                OverlapX(row[end].Bounds,a)>=.45*Math.Min(a.Width,row[end].Bounds.Width))++end;
            var original=row[start];
            var b=original.Bounds;
            for(int i=start+1;i<end;i++)b.Union(row[i].Bounds);
            if(OverlapX(a,b)<.82*Math.Max(a.Width,b.Width))continue;
            string text=end-start==1?original.Text:string.Join(" ",row.GetRange(start,end-start).Select(w=>w.Text));
            var overlap=Rect.Intersect(a,b);
            bool sameWord=end-start==1 && !overlap.IsEmpty && overlap.Width>=.85*Math.Max(a.Width,b.Width) &&
                overlap.Height>=.72*Math.Max(a.Height,b.Height);
            if(sameWord && text==alt.Text){original.Agreed=true;continue;}
            if(sameWord){
                text=OcrAgreement.IdDigits(original,alt.Text);
                if(text!=original.Text)
                    row[start]=original=new OcrWord{Text=text,Bounds=b,Line=line,Rotated=original.Rotated,PeerText=alt.Text};
            }
            if(end-start==1 && OcrAgreement.IsAmbiguous(original,alt)){
                row[start]=new OcrWord{Text=original.Text,Bounds=b,Line=line,Rotated=original.Rotated,
                    PeerText=alt.Text,Alternative=new OcrWord{Text=alt.Text,Bounds=a,Line=line}};
                continue;
            }
            bool alignedCaps=englishPage && end-start==1 && text.All(char.IsUpper) && LatinLookalikes.IsMatch(text) &&
                DistinctLatinCaps.IsMatch(alt.Text) && OverlapX(a,b)>=.92*Math.Max(a.Width,b.Width);
            if(!alignedCaps && !(sameWord && LatinToken(row,start,alt.Text)) &&
                !BetterLatin(text,alt.Text,latin,cyrillic)){
                if(sameWord && text!=alt.Text)original.PeerText=alt.Text;
                continue;
            }
            row.RemoveRange(start,end-start);
            row.Insert(start,new OcrWord{Text=alt.Text,Bounds=end-start==1?b:a,Line=line,
                Rotated=end-start==1?original.Rotated:alt.Rotated,PeerText=sameWord?text:null});
        }
    }

    internal static void NormalizeHexPrefixes(List<OcrWord> words){
        OcrWord previous=null;
        foreach(var word in words){
            word.Text=HexPrefix(word.Text,previous!=null && previous.Line==word.Line &&
                word.Bounds.Left-previous.Bounds.Right<=word.Bounds.Height*1.5?previous.Text:null);
            previous=word;
        }
    }

    static readonly Regex CodeLabel=new Regex(@"^(?:code|error|status|hresult|hex|код|ошибка|ошибки):?$",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    // Windows can omit a code in its English pass over a Russian sentence. Only fix
    // the prefix of a complete 32/64-bit literal, never infer digits from letters.
    internal static string HexPrefix(string text,string label=null){
        if(text.Length<10 || "xXхХ".IndexOf(text[1])<0)return text;
        if(text[0]=='0'){
            if(text[1]=='x' || text[1]=='X')return text;
        }else if((text[0]!='O' && text[0]!='О') || label==null || !CodeLabel.IsMatch(label))return text;
        if(!Regex.IsMatch(text,@"^.[хХxX](?:[0-9A-Fa-f]{8}){1,2}[.,;:!?]?$"))return text;
        return (char.IsLower(text[1])?"0x":"0X")+text.Substring(2);
    }

    // Only accept a second reading of the same glyphs. In isolation АВ-1739 can be Russian.
    internal static bool LatinToken(List<OcrWord> row,int at,string peer){
        if(at<0)return false;
        var word=row[at];
        if(!OcrAgreement.SameLatinShapes(word.Text,peer))return false;
        if(Regex.IsMatch(peer,@"^0[xX][0-9A-Fa-f]{6,16}[.,;:!?]?$"))return true;
        if(at==0)return false;
        var left=row[at-1];
        if(word.Bounds.Left-left.Bounds.Right>word.Bounds.Height*1.5 ||
            row.Any(w=>w!=word && Regex.IsMatch(w.Text,@"[А-Яа-яЁё]{3}")))return false;
        if(Regex.IsMatch(peer,@"^[AP]M[.,;:!?]?$"))
            return Regex.IsMatch(left.Text,@"^(?:0?[1-9]|1[0-2]):[0-5][0-9]$") &&
                row.Any(w=>w!=word && LatinWord.IsMatch(w.Text));
        if(!Regex.IsMatch(peer,@"^[A-Z]{2,6}-[0-9]{3,}[.,;:!?]?$") ||
            left.Text.Length<3 || !LatinWord.IsMatch(left.Text))return false;
        // An initial lowercase l and uppercase I can disagree in an otherwise identical label.
        return left.Agreed || left.Text[0]=='l' && left.PeerText=="I"+left.Text.Substring(1);
    }

    static bool Agrees(OcrWord w,OcrWord alternative) {
        return w.Text==alternative.Text && SameBand(w.Bounds,alternative.Bounds) &&
            OverlapX(w.Bounds,alternative.Bounds)>=.82*Math.Max(w.Bounds.Width,alternative.Bounds.Width);
    }

    internal static bool CompactToken(List<OcrWord> group,string text,Func<OcrWord,string,bool> checkedAlone=null){
        if(group.Count<2)return false;
        bool email=Email.IsMatch(text);
        if(!email && !Shortcut.IsMatch(text) && !Host.IsMatch(text) &&
            !Regex.IsMatch(text,@"^[\w.-]+\.[a-zA-Z]{2,8}$"))return false;
        var joined=string.Concat(group.Select(w=>w.Text));
        if(email && (joined.IndexOf('@')!=text.IndexOf('@') || joined!=text && Email.IsMatch(joined)))return false;
        double maxGap=Math.Max(3,group.Max(w=>w.Bounds.Height)*.45);
        int offset=0;
        for(int i=0;i<group.Count;i++){
            var word=group[i];
            if(i>0 && word.Bounds.Left-group[i-1].Bounds.Right>maxGap)return false;
            var part=word.Text;
            if(string.CompareOrdinal(text,offset,part,0,part.Length)!=0){
                if(i==group.Count-1 && group[i-1].Text.EndsWith(".") && !email &&
                    text.Substring(offset).Equals(part,StringComparison.OrdinalIgnoreCase)){
                    part=text.Substring(offset);
                }else if(!email && checkedAlone!=null && part.EndsWith(".") && offset+part.Length<=text.Length &&
                    OcrAgreement.NumericSuffix(part.TrimEnd('.'),text.Substring(offset,part.Length).TrimEnd('.')) &&
                    checkedAlone(word,text.Substring(offset,part.Length))){
                    part=text.Substring(offset,part.Length);
                }else{
                    if(word.PeerText==null || !word.Text.Where(char.IsDigit).SequenceEqual(word.PeerText.Where(char.IsDigit)))return false;
                    part=word.PeerText;
                    if(string.CompareOrdinal(text,offset,part,0,part.Length)!=0)return false;
                }
            }
            offset+=part.Length;
            if(offset>text.Length)return false;
        }
        return offset==text.Length;
    }

    static bool BetterLatin(string text,string alt,int latin,int cyrillic) {
        if(text==alt)return false;
        if(Shortcut.IsMatch(alt)) {
            return text.Contains("+") && (!Shortcut.IsMatch(text) || text.Equals(alt,StringComparison.OrdinalIgnoreCase));
        }
        if(Email.IsMatch(alt) || Url.IsMatch(alt)) {
            return !Email.IsMatch(text) && !Url.IsMatch(text) && (text.Contains("@") || text.Contains("://"));
        }
        if(Host.IsMatch(alt) && text.Contains(".") && !Regex.IsMatch(text,@"^[\p{L}\d-]+(?:\.[\p{L}\d-]+)*\.\p{L}{2,}$"))return true;
        if(!LatinWord.IsMatch(alt) || text.Contains(" "))return false;
        if(Cyrillic.IsMatch(text)) {
            if(!Regex.IsMatch(alt,@"^[A-Z]?[a-z]{2,}[.,!?;:]?$"))return false;
            return latin>cyrillic && text.Any(char.IsDigit) || latin>=2 && cyrillic<=1 && LatinLookalikes.IsMatch(text) ||
                latin>=1 && cyrillic<=1 && Regex.IsMatch(alt,@"^[A-Z][a-z]{3,}$") && Math.Abs(alt.Length-text.Length)<=1 &&
                "АНОРСТУХВЕКМ".IndexOf(text[0])>=0;
        }
        if(Regex.IsMatch(text,@"[A-Za-z][\[\]|•]") && Regex.IsMatch(alt,@"[a-z]{2}"))return true;
        if(latin<=cyrillic)return false;
        // The two models can disagree on whether a narrowly spaced i/l is present.
        int i=0;
        while(i<text.Length && i<alt.Length && text[i]==alt[i])++i;
        return alt.Length==text.Length+1 && i>0 && i<alt.Length-1 && "il".Contains(alt[i]) && alt.Remove(i,1)==text;
    }

    static async Task Refine(BitmapSource source,OcrEngine russian,OcrEngine english,List<OcrWord> words,List<OcrWord> alternatives,CancellationToken token) {
        // Limit extra OCR to a few short areas where a technical token has visible structural evidence.
        int budget=4;
        int nextLine=words.Count>0?words.Max(w=>w.Line)+1:0;
        foreach(var row in words.GroupBy(w=>w.Line).Select(group=>group.OrderBy(w=>w.Bounds.Left).ToList()).ToList()) {
            for(int i=0;i<row.Count && budget>0;i++) {
                var word=row[i];
                bool url=word.Bounds.Height<=24 && Url.IsMatch(word.Text) && word.Text.Contains("?") && !word.Text.Contains("&") &&
                    (word.Text.EndsWith("=") || !word.Text.Contains("="));
                bool splitMail=i>0 && Email.IsMatch(word.Text) && Regex.IsMatch(row[i-1].Text,@"^[A-Za-z0-9._+-]+$") &&
                    word.Bounds.Left-row[i-1].Bounds.Right<=.6*word.Bounds.Height;
                bool splitCyrillic=i+1<row.Count && word.Bounds.Height<=22 && Regex.IsMatch(word.Text,@"^[гдеёзйлмнпртфхцчшщэю]$") &&
                    Regex.IsMatch(row[i+1].Text,@"^[а-яё]{1,3}$") &&
                    row[i+1].Bounds.Left-word.Bounds.Right<=.8*word.Bounds.Height;
                if(!url && !splitMail && !splitCyrillic)continue;
                int first=splitMail?i-1:i;
                int last=splitCyrillic?i+1:i;
                while(url && last+1<row.Count && row[last+1].Bounds.Left-row[last].Bounds.Right<.85*word.Bounds.Height &&
                    Regex.IsMatch(row[last+1].Text,@"^[\w&%#=?.-]+$") && !LatinWord.IsMatch(row[last+1].Text))++last;
                var original=row.GetRange(first,last-first+1);
                Rect bounds=WordBounds(original);
                string compact=string.Concat(original.Select(w=>w.Text));
                var refined=await ReadRegion(source,splitCyrillic?russian:english,bounds,url?3.5:.5,token);
                budget--;
                if(url) refined=UrlCandidates(refined,bounds);
                if(splitMail) AddJoinedEmails(refined);
                var better=refined.FirstOrDefault(w=>SameBand(w.Bounds,bounds) && OverlapX(w.Bounds,bounds)>=.8*bounds.Width &&
                    (url ? Url.IsMatch(w.Text) && w.Text.Contains("&") &&
                        w.Text.Replace("=","").StartsWith(compact.Replace("=",""),StringComparison.Ordinal) && w.Text.Length>compact.Length
                    : splitMail ? Email.IsMatch(w.Text) && w.Text.Length==compact.Length+1 &&
                        "_.-".Contains(w.Text[original[0].Text.Length]) && w.Text.Remove(original[0].Text.Length,1)==compact
                    : Regex.IsMatch(w.Text,@"^[а-яё]+$") && w.Text.Length==compact.Length+1 &&
                        w.Text[0]==compact[0] && w.Text.Substring(2)==compact.Substring(1)));
                if(better==null)continue;
                if(words.Any(w=>!original.Contains(w) && SameBand(w.Bounds,better.Bounds) &&
                    OverlapX(w.Bounds,better.Bounds)>.2*w.Bounds.Width))continue;
                int index=words.IndexOf(row[first]);
                foreach(var part in original)words.Remove(part);
                better.Line=word.Line;
                words.Insert(index,better);
                i=last;
            }
            if(budget==0)return;
        }
        foreach(var group in alternatives.GroupBy(w=>w.Line)) {
            var row=group.OrderBy(w=>w.Bounds.Left).ToList();
            for(int i=0;i<row.Count && budget>0;i++) {
                var word=row[i];
                var bounds=word.Bounds;
                if(!Email.IsMatch(word.Text) || words.Any(w=>SameBand(w.Bounds,bounds) && OverlapX(w.Bounds,bounds)>0))continue;
                var refined=await ReadRegion(source,english,bounds,.5,token);
                budget--;
                if(!refined.Any(w=>Agrees(word,w)))continue;
                var adjacent=i>0 && bounds.Left-row[i-1].Bounds.Right<bounds.Height*1.3
                    ? words.FirstOrDefault(w=>Agrees(w,row[i-1])) : null;
                int index=adjacent==null?words.Count:words.IndexOf(adjacent)+1;
                words.Insert(index,new OcrWord{Text=word.Text,Bounds=bounds,Line=adjacent==null?nextLine++:adjacent.Line,
                    Rotated=word.Rotated});
            }
            if(budget==0)return;
        }
    }

    static void AddJoinedEmails(List<OcrWord> words) {
        var joined=new List<OcrWord>();
        foreach(var line in words.GroupBy(w=>w.Line)) {
            var row=line.OrderBy(w=>w.Bounds.Left).ToList();
            for(int i=1;i<row.Count;i++) {
                var prefix=row[i-1];
                var address=row[i];
                if("_.-".Contains(prefix.Text[prefix.Text.Length-1]) && Email.IsMatch(address.Text) &&
                    address.Bounds.Left-prefix.Bounds.Right<=address.Bounds.Height*.55)
                    joined.Add(new OcrWord{Text=prefix.Text+address.Text,Bounds=Rect.Union(prefix.Bounds,address.Bounds),
                        Line=address.Line,Rotated=prefix.Rotated || address.Rotated});
            }
        }
        words.AddRange(joined);
    }

    static List<OcrWord> UrlCandidates(List<OcrWord> words,Rect bounds) {
        var candidates=new List<OcrWord>();
        foreach(var line in words.GroupBy(w=>w.Line)) {
            var row=line.OrderBy(w=>w.Bounds.Left).ToList();
            int first=row.FindIndex(w=>w.Text.StartsWith("http",StringComparison.OrdinalIgnoreCase) &&
                OverlapX(w.Bounds,bounds)>=.7*bounds.Width);
            if(first<0)continue;
            var candidate=new OcrWord{Text=row[first].Text,Bounds=row[first].Bounds};
            for(int i=first+1;i<row.Count;i++) {
                var next=row[i];
                if(next.Bounds.Left-candidate.Bounds.Right>.55*bounds.Height ||
                    !Regex.IsMatch(next.Text,@"^[A-Za-z0-9_%&=?+.-]+$") ||
                    (LatinWord.IsMatch(next.Text) && !candidate.Text.EndsWith("=")))break;
                candidate.Text+=next.Text;
                candidate.Bounds.Union(next.Bounds);
            }
            candidates.Add(candidate);
        }
        return candidates;
    }

    internal static bool VerifyTinyPeer(BitmapSource source,Rect bounds,string text,CancellationToken token) {
        return Task.Run(async delegate {
            var language=Installed().FirstOrDefault(l=>l.LanguageTag.Split('-')[0]=="ru");
            var engine=language==null?null:CreateEngine(language);
            if(engine==null)return false;
            bounds.Inflate(3,3);
            bounds.Intersect(new Rect(0,0,source.PixelWidth,source.PixelHeight));
            if(bounds.IsEmpty)return false;
            var crop=new Int32Rect((int)Math.Floor(bounds.X),(int)Math.Floor(bounds.Y),
                (int)Math.Ceiling(bounds.Right)-(int)Math.Floor(bounds.X),
                (int)Math.Ceiling(bounds.Bottom)-(int)Math.Floor(bounds.Y));
            var read=await ReadRegion(source,engine,crop,3,token);
            return read.Count==1 && read[0].Text==text;
        },token).GetAwaiter().GetResult();
    }

    internal static async Task<string> TranslationRegion(BitmapSource source,Rect bounds,bool german,CancellationToken token){
        var all=OcrEngine.AvailableRecognizerLanguages;
        var language=(german?all.FirstOrDefault(item=>item.LanguageTag.Split('-')[0]=="de"):null) ??
            all.FirstOrDefault(item=>item.LanguageTag.Split('-')[0]=="en");
        var engine=language==null?null:CreateEngine(language);
        if(engine==null)return null;
        var reading=await ReadRegion(source,engine,bounds,.35,token);
        if(reading.Count!=1)return null;
        var word=reading[0];
        return SameBand(bounds,word.Bounds) && OverlapX(bounds,word.Bounds)>=.8*Math.Max(bounds.Width,word.Bounds.Width)
            ?word.Text:null;
    }

    static Task<List<OcrWord>> ReadRegion(BitmapSource source,OcrEngine engine,Rect bounds,double padding,CancellationToken token) {
        double h=bounds.Height;
        int x=(int)Math.Max(0,Math.Floor(bounds.Left-h*.6)), y=(int)Math.Max(0,Math.Floor(bounds.Top-h*.45));
        int right=(int)Math.Min(source.PixelWidth,Math.Ceiling(bounds.Right+h*padding));
        int bottom=(int)Math.Min(source.PixelHeight,Math.Ceiling(bounds.Bottom+h*.45));
        if(right-x>640 || bottom-y>80)return Task.FromResult(new List<OcrWord>());
        return ReadRegion(source,engine,new Int32Rect(x,y,right-x,bottom-y),2,token);
    }

    static async Task<List<OcrWord>> ReadRegion(BitmapSource source,OcrEngine engine,Int32Rect crop,int scale,CancellationToken token) {
        var region=new CroppedBitmap(source,crop);
        var larger=new TransformedBitmap(region,new ScaleTransform(scale,scale));
        var gray=new FormatConvertedBitmap(larger,PixelFormats.Gray8,null,0);
        int width=gray.PixelWidth,height=gray.PixelHeight;
        var pixels=new byte[width*height];
        gray.CopyPixels(pixels,width,0);
        try {
            using(var bitmap=GrayBitmap(pixels,width,height)) {
                var words=await Recognize(engine,bitmap,(double)region.PixelWidth/width,(double)region.PixelHeight/height,token);
                foreach(var word in words) word.Bounds.Offset(crop.X,crop.Y);
                return words;
            }
        } catch(System.Runtime.InteropServices.COMException) {
            token.ThrowIfCancellationRequested();
            return new List<OcrWord>();
        } catch(OperationCanceledException) {
            token.ThrowIfCancellationRequested();
            return new List<OcrWord>();
        }
    }

    internal static IEnumerable<List<OcrWord>> Objects(List<OcrWord> row) {
        int[] offsets;
        var matches=Regex.Matches(OcrSelection.Join(row,out offsets),@"\S+@\S+\.\S+|\b(?:\d{1,3}\.){3}\d{1,3}\b|\+?\d(?:[ ()\-]*\d){6,18}");
        foreach(Match match in matches) {
            var group=new List<OcrWord>();
            for(int i=0;i<row.Count;i++)
                if(offsets[i]<match.Index+match.Length && offsets[i]+row[i].Text.Length>match.Index) group.Add(row[i]);
            if(group.Count>0) yield return group;
        }
    }

    public static List<Rect> SensitiveBounds(IList<OcrWord> words) {
        var regions=new List<Rect>();
        foreach(var row in OcrSelection.Rows(words))
        foreach(var group in Objects(row)) {
            var bounds=Rect.Empty;
            foreach(var word in group) bounds.Union(word.Bounds);
            regions.Add(bounds);
        }
        return regions;
    }
}
