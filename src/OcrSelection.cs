using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class OcrSelection {
    sealed class Row {
        internal readonly List<OcrWord> Words=new List<OcrWord>();
        internal Rect Bounds=Rect.Empty;
        internal void Add(OcrWord word){
            Words.Add(word);Bounds.Union(word.Bounds);
        }
    }

    sealed class Layout {
        internal readonly List<Row> Rows=new List<Row>();
        internal readonly Dictionary<OcrWord,Row> ByWord=new Dictionary<OcrWord,Row>();
        internal Layout(IList<OcrWord> words){
            foreach(var line in words.Where(w=>!string.IsNullOrEmpty(w.Text) && !w.Bounds.IsEmpty && w.Bounds.Width>0 &&
                w.Bounds.Height>0).GroupBy(w=>w.Line)){
                Row row=null;
                foreach(var word in line.OrderBy(w=>w.Bounds.Left)){
                    var b=word.Bounds;
                    if(row==null || b.Left-row.Bounds.Right>Math.Max(16,1.8*Math.Max(b.Height,row.Bounds.Height)) ||
                        Math.Min(row.Bounds.Bottom,b.Bottom)-Math.Max(row.Bounds.Top,b.Top)<.3*Math.Min(row.Bounds.Height,b.Height)){
                        row=new Row();Rows.Add(row);
                    }
                    row.Add(word);ByWord[word]=row;
                }
            }
            Rows.Sort((a,b)=>{
                int y=a.Bounds.Top.CompareTo(b.Bounds.Top);
                return y!=0?y:a.Bounds.Left.CompareTo(b.Bounds.Left);
            });
        }
    }

    sealed class Range : List<OcrWord> {
        internal readonly List<Row> Sources=new List<Row>();
        internal readonly List<List<OcrWord>> Parts=new List<List<OcrWord>>();
        internal bool CrossesDisplay;
        internal void AddPart(Row row,List<OcrWord> part){
            if(part.Count==0)return;
            Sources.Add(row);Parts.Add(part);AddRange(part);
        }
    }

    static readonly ConditionalWeakTable<IList<OcrWord>,Layout> layouts=new ConditionalWeakTable<IList<OcrWord>,Layout>();
    static Layout GetLayout(IList<OcrWord> words){return layouts.GetValue(words,w=>new Layout(w));}
    internal static void Prepare(IList<OcrWord> words){GetLayout(words);}

    internal static IEnumerable<List<OcrWord>> Rows(IList<OcrWord> words){
        var range=words as Range;
        return range==null?GetLayout(words).Rows.Select(r=>r.Words):range.Parts;
    }

    static double Outside(double p,double min,double max){return Math.Max(0,Math.Max(min-p,p-max));}
    static bool InScreen(Rect? screen,Rect bounds){return !screen.HasValue || screen.Value.Contains(bounds);}
    static bool InScreen(Rect screen,Point p){return screen.Contains(p) && p.X<screen.Right && p.Y<screen.Bottom;}

    public static int Hit(IList<OcrWord> words,Point p,Rect? screen=null,bool nearText=false) {
        if(words==null || screen.HasValue && !InScreen(screen.Value,p))return -1;
        int hit=-1;
        double best=double.PositiveInfinity;
        for(int i=0;i<words.Count;i++){
            var b=words[i].Bounds;
            if(b.IsEmpty || b.Width<=0 || b.Height<=0 || !InScreen(screen,b))continue;
            double x=Outside(p.X,b.Left,b.Right),y=Outside(p.Y,b.Top,b.Bottom);
            // Leave the horizontal photo boundary intact in the ordinary mode.
            if(x>(nearText?Math.Min(5,b.Height*.26):0) || y>Math.Min(nearText?5:3,b.Height*.26))continue;
            double score=x+2*y;
            if(score<best){hit=i;best=score;}
            if(score==0)break;
        }
        return hit;
    }

    static bool SameColumn(Rect a,Rect b){
        double h=Math.Min(a.Height,b.Height);
        double overlap=Math.Min(a.Right,b.Right)-Math.Max(a.Left,b.Left);
        return Math.Abs(a.Left-b.Left)<=h || overlap>=Math.Min(a.Width,b.Width)*.55;
    }

    static double MidY(Rect r){return r.Y+r.Height*.5;}

    static bool FollowsPointer(Row row,Point a,Point b){
        var r=row.Bounds;
        if(r.Bottom<Math.Min(a.Y,b.Y) || r.Top>Math.Max(a.Y,b.Y))return false;
        double y=b.Y-a.Y;
        if(Math.Abs(y)<1)return r.Right>Math.Min(a.X,b.X) && r.Left<Math.Max(a.X,b.X);
        double t0=Math.Max(0,Math.Min(1,(r.Top-a.Y)/y)),t1=Math.Max(0,Math.Min(1,(r.Bottom-a.Y)/y));
        double x0=a.X+(b.X-a.X)*t0,x1=a.X+(b.X-a.X)*t1;
        return r.Right>Math.Min(x0,x1)-r.Height*.35 && r.Left<Math.Max(x0,x1)+r.Height*.35;
    }

    static Row EndRow(IList<OcrWord> words,Layout layout,Row start,Point p,Rect? screen,bool crossing,Rect? pointerScreen){
        var target=crossing?pointerScreen:screen;
        int hit=Hit(words,p,target);
        Row exact;
        if(hit>=0 && layout.ByWord.TryGetValue(words[hit],out exact) &&
            (!crossing || !InScreen(screen,exact.Bounds)))return exact;
        Row nearest=start;
        double best=double.PositiveInfinity;
        foreach(var row in layout.Rows){
            var b=row.Bounds;
            if(!InScreen(target,b) || crossing && InScreen(screen,b))continue;
            double dx=Outside(p.X,b.Left,b.Right);
            double dy=Outside(p.Y,b.Top,b.Bottom);
            bool lane=SameColumn(start.Bounds,b);
            double score=dy*8+(lane?Math.Min(dx,b.Height):dx+b.Height);
            if(score<best){nearest=row;best=score;}
        }
        return nearest;
    }

    public static List<OcrWord> Select(IList<OcrWord> words,Point anchor,Point pointer,bool byWords,Rect? screen=null,
        Rect? pointerScreen=null,bool nearText=false,bool? click=null) {
        var selected=new Range();
        int hit=Hit(words,anchor,screen,nearText);
        if(hit<0)return selected;
        var word=words[hit];
        var layout=GetLayout(words);
        Row start;
        if(!layout.ByWord.TryGetValue(word,out start))return selected;
        if(click??((anchor-pointer).Length<3)){
            var group=word.Text.Any(char.IsDigit)?LocalOcr.Objects(start.Words).FirstOrDefault(g=>g.Contains(word)):null;
            selected.AddPart(start,group??new List<OcrWord>{word});
            return selected;
        }
        bool crossing=screen.HasValue && !InScreen(screen.Value,pointer) &&
            (!pointerScreen.HasValue || pointerScreen!=screen && InScreen(pointerScreen.Value,pointer));
        selected.CrossesDisplay=crossing;
        var end=EndRow(words,layout,start,pointer,screen,crossing,pointerScreen);
        if(start==end){
            double left=Math.Min(anchor.X,pointer.X),right=Math.Max(anchor.X,pointer.X);
            if(left==right)right+=.001;
            selected.AddPart(start,Slice(start,left,right,byWords));
            return selected;
        }

        bool lane=!crossing && SameColumn(start.Bounds,end.Bounds);
        bool horizontal=!lane && Math.Abs(anchor.Y-pointer.Y)<.5*Math.Min(start.Bounds.Height,end.Bounds.Height);
        bool reverse=horizontal?start.Bounds.Left>end.Bounds.Left:MidY(start.Bounds)>MidY(end.Bounds);
        if(reverse){
            var swap=start;start=end;end=swap;
            var p=anchor;anchor=pointer;pointer=p;
        }
        double laneLeft=double.NegativeInfinity,laneRight=double.PositiveInfinity;
        if(lane){
            var extent=Rect.Union(start.Bounds,end.Bounds);
            double h=Math.Max(start.Bounds.Height,end.Bounds.Height);
            foreach(var row in layout.Rows){
                var b=row.Bounds;
                if(b.Top>extent.Bottom+h)break;
                if(b.Bottom<extent.Top-h || !InScreen(screen,b))continue;
                if(b.Right<extent.Left-h*.5)laneLeft=Math.Max(laneLeft,b.Right);
                if(b.Left>extent.Right+h*.5)laneRight=Math.Min(laneRight,b.Left);
            }
        }
        var middle=layout.Rows.Where(r=>r!=start && r!=end &&
            (lane?InScreen(screen,r.Bounds) && MidY(r.Bounds)>MidY(start.Bounds) && MidY(r.Bounds)<MidY(end.Bounds) &&
                SameColumn(start.Bounds,r.Bounds) && SameColumn(end.Bounds,r.Bounds) &&
                r.Bounds.Left>=laneLeft-1 && r.Bounds.Right<=laneRight+1:
                FollowsPointer(r,anchor,pointer) &&
                (horizontal?r.Bounds.Left>start.Bounds.Left && r.Bounds.Right<end.Bounds.Right:
                    MidY(r.Bounds)>MidY(start.Bounds) && MidY(r.Bounds)<MidY(end.Bounds))));
        selected.AddPart(start,Slice(start,anchor.X,double.PositiveInfinity,byWords));
        foreach(var row in horizontal?middle.OrderBy(r=>r.Bounds.Left):middle){
            if(lane){selected.AddPart(row,row.Words);continue;}
            var a=row.Bounds;
            double ratio0=horizontal?0:Math.Max(0,(a.Top-anchor.Y)/(pointer.Y-anchor.Y));
            double ratio1=horizontal?1:Math.Min(1,(a.Bottom-anchor.Y)/(pointer.Y-anchor.Y));
            double x0=anchor.X+ratio0*(pointer.X-anchor.X),x1=anchor.X+ratio1*(pointer.X-anchor.X);
            selected.AddPart(row,Slice(row,Math.Min(x0,x1)-a.Height*.35,Math.Max(x0,x1)+a.Height*.35,byWords));
        }
        selected.AddPart(end,Slice(end,double.NegativeInfinity,pointer.X,byWords));
        return selected;
    }

    internal static List<OcrWord> SelectArea(IList<OcrWord> words,Rect area,Rect? screen=null){
        var selected=new Range();
        if(area.IsEmpty || area.Width<=0 || area.Height<=0)return selected;
        if(screen.HasValue)area.Intersect(screen.Value);
        if(area.IsEmpty || area.Width<=0 || area.Height<=0)return selected;
        foreach(var row in GetLayout(words).Rows){
            if(!InScreen(screen,row.Bounds) || !row.Bounds.IntersectsWith(area))continue;
            selected.AddPart(row,Slice(row,area.Left,area.Right,false,area));
        }
        return selected;
    }

    static List<OcrWord> Slice(Row row,double from,double to,bool whole,Rect? area=null){
        var part=new List<OcrWord>();
        foreach(var word in row.Words){
            var b=word.Bounds;
            if(b.Right<=from || b.Left>=to || area.HasValue &&
                (Math.Min(b.Bottom,area.Value.Bottom)-Math.Max(b.Top,area.Value.Top)<Math.Min(2,b.Height*.28) ||
                Math.Min(b.Right,to)-Math.Max(b.Left,from)<Math.Min(1,b.Width*.15)))continue;
            if(whole || from<=b.Left && to>=b.Right){part.Add(word);continue;}
            var indices=StringInfo.ParseCombiningCharacters(word.Text);
            if(indices.Length==0)continue;
            var edges=word.GlyphEdges;
            int left=0,right=indices.Length;
            double x0=(from-b.X)/b.Width,x1=(to-b.X)/b.Width;
            while(left+1<right && Edge(edges,left+1,indices.Length)<=x0)left++;
            while(right>left+1 && Edge(edges,right-1,indices.Length)>=x1)right--;
            double l=Edge(edges,left,indices.Length),r=Edge(edges,right,indices.Length);
            int stop=right==indices.Length?word.Text.Length:indices[right];
            part.Add(new OcrWord{Text=word.Text.Substring(indices[left],stop-indices[left]),Line=word.Line,
                Bounds=new Rect(b.X+l*b.Width,b.Y,(r-l)*b.Width,b.Height),SliceSource=word,SliceOffset=indices[left]});
        }
        return part;
    }

    static double Edge(double[] edges,int i,int count){return edges!=null && edges.Length==count+1?edges[i]:(double)i/count;}

    internal static bool Agreed(IList<OcrWord> words){
        return words.Count>0 && words.All(w=>{
            var source=w.SliceSource??w;
            return source.Agreed && source.Alternative==null && source.PeerText==null && source.Text.All(char.IsLetter);
        });
    }

    internal static bool NeedsConfirmation(IList<OcrWord> words){
        return words.Any(w=>CanConfirm(w) || Whole(w) && OcrAgreement.EdgeCandidate(w.SliceSource??w)!=null) ||
            HasJoin(words) || CanReadLine(words);
    }

    static bool CanConfirm(OcrWord word){
        var source=word.SliceSource??word;
        return source.Alternative!=null && source.Alternative.Text.Length==source.Text.Length &&
            OcrAgreement.CanConfirm(source,source.Alternative) &&
            string.CompareOrdinal(source.Alternative.Text,word.SliceOffset,word.Text,0,word.Text.Length)!=0;
    }

    static readonly Regex technical=new Regex(@"(?<!\w)(?:https?://\S+|www\.\S+|[a-z]:[\\/]\S+|\\\\\S+|`[^`]+`|"+
        @"[\w.%+\-]+@[\w.\-]+|[@#][\w.-]+|[\w.-]+(?:[/\\_][\w.-]+)+|[\w-]+(?:\.[\w-]+)*\.[a-z][a-z0-9]{0,9})",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    static bool IsTechnical(IList<OcrWord> row,OcrWord word){
        int index=row.IndexOf(word);
        if(index<0)return false;
        int[] offsets;
        string whole=Join(row,out offsets);
        int start=offsets[index],end=start+word.Text.Length;
        return technical.Matches(whole).Cast<Match>().Any(match=>match.Index<end && match.Index+match.Length>start);
    }

    static bool Whole(OcrWord word){return word.SliceSource==null || word.SliceSource.Text.Length==word.Text.Length;}

    internal static bool HasNumericGap(List<OcrWord> words){
        var range=words as Range;
        if(range==null || range.CrossesDisplay || range.Parts.Count<2 || words.Count>12)return false;
        bool number=false;
        for(int i=0;i<words.Count;i++){
            var word=words[i].SliceSource??words[i];
            if(!Whole(words[i]) || word.Rotated || word.Line!=words[0].Line)return false;
            if(i+1<words.Count && word.GapAfter!=null && word.GapAfter.Count(char.IsDigit)>=2)number=true;
        }
        return number;
    }

    static bool CanReadLine(IList<OcrWord> words){
        if(words.Count==1){
            var source=words[0].SliceSource??words[0];
            return Whole(words[0]) && !CanConfirm(words[0]) &&
                (source.ZeroCandidate!=null || OcrAgreement.LineCandidate(source));
        }
        if(words.Count==0 || words.Count>12)return false;
        int line=words[0].Line;
        var range=words as Range;
        if(range!=null && range.Parts.Count!=1 || words.Any(w=>w.Line!=line || (w.SliceSource??w).RasterSpaceBefore))return false;
        return range!=null && words.All(Whole) && !Agreed(words) || words.Any(w=>OcrAgreement.LineCandidate(w.SliceSource??w));
    }

    static string JoinCandidate(OcrWord left,OcrWord right){
        var source=left.SliceSource??left;
        if(left.SliceOffset+left.Text.Length!=source.Text.Length || right.SliceSource!=null)return null;
        return OcrAgreement.JoinCandidate(source,right);
    }

    static bool HasJoin(IList<OcrWord> words){
        for(int i=1;i<words.Count;i++)if(JoinCandidate(words[i-1],words[i])!=null)return true;
        return false;
    }

    static OcrWord Changed(OcrWord word,string result){
        var source=word.SliceSource??word;
        if(!Whole(word)){
            if(result.Length!=source.Text.Length)return word;
            result=result.Substring(word.SliceOffset,word.Text.Length);
        }
        return result==word.Text?word:new OcrWord{Text=result,Line=word.Line,Bounds=word.Bounds,
            GlyphEdges=result.Length==word.Text.Length?word.GlyphEdges:null,Rotated=word.Rotated,
            RasterSpaceBefore=word.RasterSpaceBefore};
    }

    static List<OcrWord> ConfirmLine(BitmapSource frozen,List<OcrWord> selected,Row row,CancellationToken token,Func<OcrWord,string,bool> checkedAlone){
        var sources=selected.Select(w=>w.SliceSource??w).ToList();
        var bounds=sources.Aggregate(Rect.Empty,(area,w)=>Rect.Union(area,w.Bounds));
        if(bounds.Width>780 || bounds.Height>60 || sources.Any(w=>w.Text.Any(char.IsWhiteSpace)) ||
            sources.Any(w=>w.Rotated) && bounds.Height>1.5*sources.Max(w=>w.Bounds.Height))return selected;
        // Leave the model some background above capitals and below descenders, without taking neighbouring words.
        bounds.Inflate(0,Math.Min(2,Math.Round(bounds.Height*.18)));
        var line=PaddleOcr.ReadLine(frozen,bounds,token);
        if(line==null || line.Confidence<.90f || line.Glyphs.Length!=line.Text.Length)return selected;
        var tokens=Regex.Matches(line.Text,@"\S+").Cast<Match>().ToList();
        if(tokens.Count>sources.Count || tokens.Count==0)return selected;
        var latinWords=tokens.Where(t=>t.Length>=2 && latin.IsMatch(t.Value) && !script.IsMatch(t.Value)).ToList();
        bool latinContext=latinWords.Count>=2 || latinWords.Any(t=>sources.Any(w=>w.Text==t.Value));
        var output=new List<OcrWord>();
        int start=0;
        foreach(var item in tokens){
            if(start>=sources.Count)return selected;
            var first=line.Glyphs[item.Index];var last=line.Glyphs[item.Index+item.Length-1];
            var box=sources[start].Bounds;
            int end=start+1;
            while(end<sources.Count && last.Center>=(box.Right+sources[end].Bounds.Left)/2 && last.Center>box.Right+1){
                box.Union(sources[end++].Bounds);
            }
            double margin=Math.Max(7,line.ContentBounds.Height*.65);
            if(Math.Abs(first.Center-box.Left)>margin || Math.Abs(last.Center-box.Right)>margin)return selected;
            float confidence=1;
            for(int k=item.Index;k<item.Index+item.Length;k++)confidence=Math.Min(confidence,line.Glyphs[k].Confidence);
            var word=sources[start];
            if(end==start+1){
                var picked=selected[start];
                string value=item.Value;
                if(word.Text!=value){
                    bool protect=IsTechnical(row.Words,word);
                    // Reuse the same label and shape checks when only the line model sees the Latin ID.
                    bool latinId=!protect && line.Confidence>=.96f && confidence>=.75f && value.Contains("-") &&
                        LocalOcr.LatinToken(row.Words,row.Words.IndexOf(word),value);
                    // A low score on a mixed-script line can hide a clean reading in the isolated word.
                    if(!protect && word.PeerText!=null && word.PeerText!=value && confidence<.9f &&
                        (!word.Text.Any(char.IsDigit) || script.IsMatch(word.Text) && !latin.IsMatch(word.Text)) &&
                        word.PeerText.Length>=3 && word.PeerText.All(char.IsLetter) &&
                        latin.IsMatch(word.PeerText)!=script.IsMatch(word.PeerText) &&
                        Math.Abs(word.PeerText.Length-value.Length)<=1 && checkedAlone(word,word.PeerText)){
                        value=OcrAgreement.CheckStems(frozen,word,word.PeerText);
                    }else if(!latinId)value=OcrAgreement.LineToken(frozen,word,value,confidence,protect,
                        latinContext,()=>checkedAlone(word,item.Value));
                    picked=Changed(picked,value);
                }
                output.Add(picked);
            }else{
                var group=sources.GetRange(start,end-start);
                if(!selected.GetRange(start,end-start).All(Whole) || confidence<.96f ||
                    !LocalOcr.CompactToken(group,item.Value,checkedAlone))return selected;
                output.Add(new OcrWord{Text=item.Value,Line=word.Line,Bounds=box});
            }
            start=end;
        }
        return start==sources.Count?output:selected;
    }

    internal static List<OcrWord> Confirm(BitmapSource frozen,List<OcrWord> selected,CancellationToken token,int limit=4){
        if(!NeedsConfirmation(selected))return selected;
        var clock=Stopwatch.StartNew();
        int attempts=0;
        var range=selected as Range;
        var layout=range==null?GetLayout(selected):null;
        bool checkLine=CanReadLine(selected) && !HasJoin(selected) && (range!=null || layout.Rows.Count==1);
        Func<OcrWord,Row,OcrWord> confirm=(word,row)=>{
            token.ThrowIfCancellationRequested();
            var source=word.SliceSource??word;
            if(attempts>=limit || !checkLine && clock.ElapsedMilliseconds>=100)return word;
            string edge=Whole(word)?OcrAgreement.EdgeCandidate(source):null;
            if((edge==null && !CanConfirm(word)) || row!=null && IsTechnical(row.Words,source))return word;
            if(edge!=null){
                string verified=OcrAgreement.ConfirmEdge(frozen,source,edge,token,ref attempts);
                return verified==null?word:Changed(word,verified);
            }
            attempts++;
            string result=OcrAgreement.Confirm(frozen,source,source.Alternative,token);
            return result==null || result.Length!=source.Text.Length?word:Changed(word,result);
        };
        Func<List<OcrWord>,Row,List<OcrWord>> refine=(part,row)=>{
            if(checkLine){
                attempts++;
                part=ConfirmLine(frozen,part,row??layout.Rows[0],token,(word,value)=>{
                    if(attempts>=Math.Min(3,limit))return false;
                    attempts++;
                    var read=PaddleOcr.ReadLine(frozen,word.Bounds,token);
                    return read!=null && read.Confidence>=.94f && read.Text==value;
                });
            }
            var result=new List<OcrWord>(part.Count);
            for(int i=0;i<part.Count;i++){
                var word=part[i];
                string joined=i+1<part.Count?JoinCandidate(word,part[i+1]):null;
                if(joined!=null && attempts<limit && clock.ElapsedMilliseconds<100){
                    var tail=part[i+1];var source=word.SliceSource??word;
                    var area=Rect.Union(source.Bounds,tail.Bounds);
                    attempts++;
                    if(PaddleOcr.Read(frozen,area,token)==joined){
                        result.Add(new OcrWord{Text=joined.Substring(word.SliceOffset),Line=word.Line,
                            Bounds=Rect.Union(word.Bounds,tail.Bounds)});
                        i++;
                        continue;
                    }
                }
                Row sourceRow=row;
                if(sourceRow==null)layout.ByWord.TryGetValue(word.SliceSource??word,out sourceRow);
                result.Add(confirm(word,sourceRow));
            }
            return result;
        };
        if(range!=null){
            var refined=new Range{CrossesDisplay=range.CrossesDisplay};
            for(int i=0;i<range.Parts.Count;i++){
                var row=range.Sources[i];
                refined.AddPart(row,refine(range.Parts[i],row));
            }
            return refined;
        }
        return refine(selected,null);
    }

    internal static async Task<List<OcrWord>> PrepareScreenTranslation(BitmapSource frame,List<OcrWord> words,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(frame==null || !frame.IsFrozen || words.Count==0)return words;
        var prepared=words;
        using(var budget=CancellationTokenSource.CreateLinkedTokenSource(token)){
            try{
                var changes=new Dictionary<OcrWord,OcrWord>();
                var groups=Rows(words).SelectMany(row=>{
                    int prose=row.Count(w=>w.Text.Length>=2 && w.Text.All(OcrAgreement.TranslationLatin));
                    // A Latin alternative for every word is common in a fully Cyrillic sentence.
                    // Require positive Latin context before correcting individual words in it.
                    if(prose<2 && row.Count(w=>script.Matches(w.Text).Count>=2)>=2 ||
                        row.Any(w=>script.IsMatch(w.Text) && w.PeerText==null && w.Text.Count(char.IsLetter)>=2))
                        return Enumerable.Empty<OcrWord>();
                    int numeric=row.Count(w=>w.Text.Any(char.IsDigit));
                    return row.Where(w=>OcrAgreement.TranslationPeer(w,prose) && !IsTechnical(row,w) &&
                        (numeric==1 || !OcrAgreement.TranslationZeroPeer(w)));
                }).GroupBy(word=>new{word.Text,word.PeerText})
                  .OrderByDescending(group=>OcrAgreement.TranslationStemPeer(group.First()) || OcrAgreement.TranslationZeroPeer(group.First()))
                  .ThenByDescending(group=>Math.Min(3,group.Count())+
                      2*Math.Abs(group.Key.Text.Length-group.Key.PeerText.Length) +
                      (group.Key.Text.Contains("-")?2:0) -
                      (group.Key.Text.Any(char.IsDigit)?2:0)).Take(4).ToList();
                // A short caption can have several competing readings. One crop checks the whole row.
                var captions=new List<Tuple<Row,bool>>(2);
                foreach(var row in GetLayout(words).Rows){
                    if(row.Words.Count<3 || row.Words.Count>6 || row.Bounds.Width>400 ||
                        row.Bounds.Height<8 || row.Bounds.Height>32)continue;
                    bool fused;
                    if(CaptionCandidate(row.Words,out fused))captions.Add(Tuple.Create(row,fused));
                    if(captions.Count==2)break;
                }
                // Loading the reader must not consume the time reserved for checking the words.
                if(captions.Count>0 || groups.Count>0)PaddleOcr.Warm(token);
                // Give several competing readings the same two-window cap regardless of their order.
                const int windowMs=260;
                budget.CancelAfter(groups.Count>1 ? 2*windowMs : windowMs);
                int checks=0;
                foreach(var caption in captions){
                    var row=caption.Item1;
                    bool fused=caption.Item2;
                    if(checks>=2 || fused && checks>0)break;
                    budget.Token.ThrowIfCancellationRequested();
                    checks++;
                    var read=PaddleOcr.ReadLine(frame,row.Bounds,budget.Token);
                    if(read==null || read.Confidence<.97f || read.Glyphs.Any(g=>g.Confidence<.80f))continue;
                    var parts=CaptionWords(row.Words,read.Text,fused);
                    if(parts==null)continue;
                    if(fused){
                        var bounds=row.Bounds;bounds.Inflate(2,1);
                        checks++;
                        var second=PaddleOcr.ReadLine(frame,bounds,budget.Token);
                        if(second==null || second.Text!=read.Text || second.Confidence<.97f)continue;
                    }
                    for(int i=0;i<parts.Length;i++){
                        var w=row.Words[i];
                        if(w.Text!=parts[i])changes[w]=Changed(w,parts[i]);
                    }
                    prepared=words.Select(item=>changes.ContainsKey(item)?changes[item]:item).ToList();
                }
                var recheck=new List<OcrWord>();
                foreach(var word in groups.Select(group=>group.First())
                    .Concat(groups.SelectMany(group=>group.Skip(1))).Take(4)){
                    if(checks>=5)break;
                    if(changes.ContainsKey(word))continue;
                    budget.Token.ThrowIfCancellationRequested();
                    var bounds=word.Bounds;bounds.Inflate(2,2);
                    var reading=PaddleOcr.ReadLine(frame,bounds,budget.Token);
                    checks++;
                    bool stem=OcrAgreement.TranslationStemPeer(word);
                    bool zero=OcrAgreement.TranslationZeroPeer(word);
                    if(!OcrAgreement.ConfirmedTranslationPeer(word,reading)){
                        if(!stem && !OcrAgreement.LargeTranslationWord(word) && !word.Text.Any(char.IsDigit) &&
                            (reading==null || reading.Confidence<.91f))recheck.Add(word);
                        continue;
                    }
                    if(stem || zero && word.Text.Length==2){
                        checks++;
                        if(zero? !LocalOcr.VerifyTinyPeer(frame,word.Bounds,word.PeerText,budget.Token):
                            await LocalOcr.TranslationRegion(frame,word.Bounds,false,budget.Token)!=word.PeerText)continue;
                    }
                    // A second screen location can have the same two OCR guesses and different ink.
                    var corrected=Changed(word,reading.Text);
                    corrected.RasterSpaceBefore=word.RasterSpaceBefore;
                    changes[word]=corrected;
                    prepared=words.Select(item=>changes.ContainsKey(item)?changes[item]:item).ToList();
                }
                if(checks<5 && recheck.Count>0){
                    var word=recheck[0];
                    checks++;
                    if(await LocalOcr.TranslationRegion(frame,word.Bounds,word.PeerText.Any(c=>"äöüÄÖÜßẞ".Contains(c)),budget.Token)==word.PeerText){
                        var corrected=Changed(word,word.PeerText);
                        corrected.RasterSpaceBefore=word.RasterSpaceBefore;
                        changes[word]=corrected;
                        prepared=words.Select(item=>changes.ContainsKey(item)?changes[item]:item).ToList();
                    }
                }
                prepared=RecoverFusedProse(frame,prepared,budget.Token,ref checks);
                int fragments=Math.Min(2,6-checks);
                if(fragments>0){
                    int attempts;
                    prepared=RecoverScreenFragments(frame,prepared,budget.Token,fragments,out attempts);
                    if(checks>0 && attempts<fragments)
                        prepared=RecoverTinyLabels(frame,prepared,budget.Token,fragments-attempts);
                }
                if(checks+fragments<6)prepared=Confirm(frame,prepared,budget.Token,6-checks-fragments);
            }catch(OperationCanceledException){
                token.ThrowIfCancellationRequested();
                // Keep revisions already supported by the current raster.
            }
        }
        token.ThrowIfCancellationRequested();
        return prepared;
    }

    // Reuse the fragment budget on Latin pages with isolated, misread Cyrillic labels.
    // Leave mixed-language prose, acronyms and technical tokens alone.
    internal static List<OcrWord> RecoverTinyLabels(BitmapSource frame,List<OcrWord> words,CancellationToken token,int limit){
        if(limit<=0 || !words.Any(OcrAgreement.TinyLabelPeer))return words;
        int anchors=words.Count(w=>w.Text.Length>=3 && w.Text.All(OcrAgreement.TranslationLatin));
        if(anchors<8 || anchors<3*words.Count(w=>script.IsMatch(w.Text)))return words;
        List<OcrWord> result=null;
        foreach(var row in GetLayout(words).Rows.Where(r=>r.Words.Count<=2 && r.Words.Any(OcrAgreement.TinyLabelPeer))
            .OrderByDescending(r=>r.Words.Max(w=>w.Text.Length))){
            foreach(var w in row.Words){
                if(!OcrAgreement.TinyLabelPeer(w) || IsTechnical(row.Words,w) ||
                    row.Words.Any(other=>other!=w && (other.Text.Length<3 || !other.Text.All(OcrAgreement.TranslationLatin))))continue;
                token.ThrowIfCancellationRequested();
                var area=w.Bounds;area.Inflate(2,2);
                var read=PaddleOcr.ReadLine(frame,area,token);
                if(read!=null && read.Text==w.PeerText && read.Confidence>=.98f &&
                    read.Glyphs.Length==read.Text.Length && read.Glyphs.All(g=>g.Confidence>=.92f)){
                    if(result==null)result=new List<OcrWord>(words);
                    result[words.IndexOf(w)]=Changed(w,read.Text);
                }
                if(--limit==0)return result??words;
            }
        }
        return result??words;
    }

    internal static bool CaptionCandidate(List<OcrWord> row,out bool fused){
        var tail=row[row.Count-1];
        fused=tail.PeerText!=null && tail.Text.Length>=9 && tail.Text!=tail.PeerText &&
            tail.Text.Count(char.IsUpper)>=3 && tail.Text.Any(char.IsLower) &&
            tail.Text.All(OcrAgreement.TranslationLatin);
        if(!fused && row.Count(w=>w.PeerText!=null && script.IsMatch(w.Text))<2)return false;
        foreach(var w in row){
            if(w.Rotated)return false;
            if(fused && w==tail)continue;
            string reading=w.PeerText??w.Text;
            if(reading.Length<2 || !reading.All(OcrAgreement.TranslationLatin) ||
                !w.Text.All(c=>char.IsLetter(c) || c=='-' || c=='\''))return false;
        }
        return true;
    }

    internal static string[] CaptionWords(List<OcrWord> row,string reading,bool fused){
        var parts=reading.Split(' ');
        if(parts.Length<row.Count || parts.Any(p=>p.Length<2 || !p.All(OcrAgreement.TranslationLatin)))return null;
        int count=fused?row.Count-1:row.Count;
        for(int i=0;i<count;i++)
            if(parts[i]!=row[i].Text && parts[i]!=row[i].PeerText)return null;
        if(!fused)return parts.Length==row.Count?parts:null;
        // Preserve identifiers. Require several new words, two neighbouring anchors and a stable ending.
        var tail=row[count].Text;
        if(parts.Length<count+3 || parts[0].Length<3 || parts[count][0]!=tail[0] ||
            !parts.Last().EndsWith(tail.Substring(tail.Length-4),StringComparison.Ordinal) ||
            Math.Abs(parts.Skip(count).Sum(s=>s.Length)-tail.Length)>3)return null;
        return parts.Take(count).Concat(new[]{string.Join(" ",parts.Skip(count))}).ToArray();
    }

    internal static string FusedWords(string reading,string anchor,string peer,string ending,out string last){
        last=null;
        var parts=reading.Split(' ');
        if(parts.Length<4 || parts[0]!=anchor || !parts.Last().EndsWith(ending,StringComparison.Ordinal) ||
            parts.Last().Length>ending.Length+1 || parts.Any(s=>s.Length<2 || !s.All(OcrAgreement.TranslationLatin)))return null;
        string fused=string.Join(" ",parts.Skip(1).Take(parts.Length-2));
        string core=fused.Replace(" ","");
        if(core.Length!=peer.Length || core.Where((c,n)=>c!=peer[n]).Skip(1).Any())return null;
        last=parts.Last();
        return fused;
    }

    // A condensed font can turn several words into a single apparent measurement.
    // Keep every digit unless two crops agree, including an intact word beside the damaged run.
    static List<OcrWord> RecoverFusedProse(BitmapSource frame,List<OcrWord> words,CancellationToken token,ref int checks){
        if(checks>4)return words;
        foreach(var row in Rows(words)){
            if(row.Count<4)continue;
            for(int i=1;i+1<row.Count;i++){
                var word=row[i];
                if(word.PeerText==null || word.Text.Length<4 || word.Rotated || word.PeerText.Length!=word.Text.Length ||
                    !word.PeerText.All(OcrAgreement.TranslationLatin) || word.Text.Count(char.IsDigit)<2 ||
                    !word.Text.All(c=>OcrAgreement.TranslationLatin(c) || "015".Contains(c)) ||
                    word.Text.StartsWith("0x",StringComparison.OrdinalIgnoreCase) || IsTechnical(row,word))continue;
                var anchor=row[i-1];var tail=row[i+1];
                string ending=tail.PeerText??tail.Text;
                if(anchor.Rotated || tail.Rotated || anchor.Text.Length<3 || !anchor.Text.All(OcrAgreement.TranslationLatin) ||
                    !ending.All(OcrAgreement.TranslationLatin) || ending.Length<2 || !tail.Text.All(char.IsLetter) ||
                    IsTechnical(row,anchor) || IsTechnical(row,tail) || row.Any(w=>w!=word && w.Text.Any(char.IsDigit)))continue;
                var area=Rect.Union(anchor.Bounds,tail.Bounds);
                if(area.Width>480 || area.Height<8 || area.Height>42)continue;
                area.Inflate(1,1);
                checks+=2;
                var first=PaddleOcr.ReadLine(frame,area,token);
                if(first==null || first.Confidence<.98f || first.Glyphs.Any(g=>g.Text!=" " && g.Confidence<.94f))return words;
                string last;
                string fused=FusedWords(first.Text,anchor.Text,word.PeerText,ending,out last);
                if(fused==null)return words;
                area.Inflate(2,2);
                var second=PaddleOcr.ReadLine(frame,area,token);
                if(second==null || second.Text!=first.Text || second.Confidence<.98f)return words;
                var result=new List<OcrWord>(words);
                result[words.IndexOf(word)]=Changed(word,fused);
                result[words.IndexOf(tail)]=Changed(tail,last);
                return result;
            }
        }
        return words;
    }

    static readonly Regex brokenTail=new Regex(@"^\p{Ll}{1,3}•\p{Ll}{1,3}$");

    internal static List<OcrWord> RecoverScreenFragments(BitmapSource frame,List<OcrWord> words,CancellationToken token,int limit=2){
        int attempts;
        return RecoverScreenFragments(frame,words,token,limit,out attempts);
    }

    static List<OcrWord> RecoverScreenFragments(BitmapSource frame,List<OcrWord> words,CancellationToken token,int limit,out int attempts){
        var rows=GetLayout(words).Rows;
        List<OcrWord> result=null;
        attempts=0;
        for(int i=0;i<rows.Count && attempts<limit;i++){
            token.ThrowIfCancellationRequested();
            var left=rows[i];
            if(left.Words.Count!=1)continue;
            var start=left.Words[0];
            if(start.Rotated || start.Text.Length<3 || start.Text.Length>10 || !char.IsUpper(start.Text[0]) ||
                !start.Text.Skip(1).All(char.IsLower) || result!=null && !result.Contains(start))continue;
            double h=start.Bounds.Height;
            if(h<8 || h>34)continue;
            int first=i;
            while(first>0 && rows[first-1].Bounds.Top>=left.Bounds.Top-.5*h)first--;
            for(int j=first;j<rows.Count && rows[j].Bounds.Top<left.Bounds.Bottom && attempts<limit;j++){
                var right=rows[j];
                if(right.Words.Count!=2 || right.Words.Any(w=>w.Rotated))continue;
                var tail=right.Words[0];var next=right.Words[1];
                if(!brokenTail.IsMatch(tail.Text) || next.Text.Length<3 || !next.Text.All(char.IsLower) ||
                    result!=null && !result.Contains(tail))continue;
                double gap=tail.Bounds.Left-start.Bounds.Right;
                double space=next.Bounds.Left-tail.Bounds.Right;
                if(tail.Bounds.Height<.55*h || tail.Bounds.Height>h ||
                    gap<0 || gap>Math.Min(3,.22*h) || Math.Abs(start.Bounds.Bottom-tail.Bounds.Bottom)>Math.Max(1,.15*h) ||
                    Math.Abs(next.Bounds.Bottom-tail.Bounds.Bottom)>.25*h || space<.15*h || space>.85*h)continue;
                var area=Rect.Union(left.Bounds,right.Bounds);area.Inflate(1,2);
                if(area.Width>240 || rows.Any(row=>row!=left && row!=right && row.Bounds.IntersectsWith(area)) ||
                    HasIsolatedMark(frame,tail.Bounds))continue;
                attempts++;
                var read=PaddleOcr.ReadLine(frame,area,token);
                if(read==null || read.Glyphs.Length!=read.Text.Length || read.Glyphs.Any(g=>g.Text!=" " && g.Confidence<.94f))continue;
                string compact=tail.Text.Replace("•",""),following=" "+next.Text;
                if(read.Text.Length!=start.Text.Length+compact.Length+following.Length ||
                    !read.Text.StartsWith(start.Text,StringComparison.Ordinal) || !read.Text.EndsWith(following,StringComparison.Ordinal))continue;
                string ending=read.Text.Substring(start.Text.Length,compact.Length);
                if(!ending.All(char.IsLower) || ending.Where((c,k)=>c!=compact[k]).Skip(1).Any() ||
                    script.IsMatch(ending)!=script.IsMatch(tail.Text) || latin.IsMatch(ending)!=latin.IsMatch(tail.Text))continue;
                if(result==null)result=new List<OcrWord>(words);
                result[result.IndexOf(tail)]=new OcrWord{Text=start.Text+ending,Line=tail.Line,Bounds=Rect.Union(start.Bounds,tail.Bounds),JoinedFrom=start};
                result.Remove(start);
                break;
            }
        }
        return result??words;
    }

    // A genuine bullet can be omitted by the model. Keep short, isolated ink in the disputed fragment.
    static bool HasIsolatedMark(BitmapSource frame,Rect bounds){
        if(frame==null || !frame.IsFrozen)return true;
        int x=(int)Math.Floor(bounds.Left),y=(int)Math.Floor(bounds.Top)-1;
        int width=(int)Math.Ceiling(bounds.Right)-x,height=(int)Math.Ceiling(bounds.Bottom)+1-y;
        if(x<0 || y<0 || width<3 || height<5 || x+width>frame.PixelWidth || y+height>frame.PixelHeight)return true;
        var gray=new FormatConvertedBitmap(new CroppedBitmap(frame,new Int32Rect(x,y,width,height)),PixelFormats.Gray8,null,0);
        var pixels=new byte[width*height];gray.CopyPixels(pixels,width,0);
        int top=height,bottom=0,runs=0;
        for(int col=0;col<=width;col++){
            int first=height,last=0;
            if(col<width){
                int bg=(pixels[col]+pixels[(height-1)*width+col])/2;
                for(int row=1;row<height-1;row++){
                    if(Math.Abs(pixels[row*width+col]-bg)<36)continue;
                    first=Math.Min(first,row);last=row+1;
                }
            }
            if(last>0){top=Math.Min(top,first);bottom=Math.Max(bottom,last);continue;}
            if(bottom==0)continue;
            if(bottom-top<.65*(height-2))return true;
            runs++;top=height;bottom=0;
        }
        return runs<2;
    }

    // A slashed zero has two closed sides and a rising stroke between two holes.
    // Require all three ink runs in the central columns, with the middle run moving up.
    static bool SlashedZero(byte[] gray,int stride,int left,int right,int top,int bottom,int threshold,bool letter,out bool round){
        round=false;
        int upper=Math.Max(0,top-2)*stride,lower=Math.Min(gray.Length/stride-1,bottom+1)*stride;
        Func<int,int,int> contrast=(x,y)=>Math.Abs(gray[y*stride+x]-(gray[upper+x]+gray[lower+x])/2);
        Func<int,int,bool> ink=(x,y)=>contrast(x,y)>=threshold;
        int x0=right,x1=left,y0=bottom,y1=top;
        for(int x=left;x<right;x++)for(int y=top;y<bottom;y++){
            if(!ink(x,y))continue;
            x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
        }
        int w=x1-x0+1,h=y1-y0+1;
        if(w<6 || h<9 || w<.5*h || w>1.1*h)return false;
        for(int y=y0+h/4;y<=y1-h/4;y++){
            bool l=false,r=false;
            for(int i=0;i<=w/5;i++){l|=ink(x0+i,y);r|=ink(x1-i,y);}
            if(!l || !r)return false;
        }
        // A wide, hollow ring is evidence against overriding an existing О.
        // Never use it to turn a digit into a letter.
        if(letter){
            // A single antialiased edge can add a whole column at UI sizes.
            // Compare the ink projections instead of rounding both diameters.
            int across=0,down=0;
            for(int x=left;x<right;x++){
                int peak=0;
                for(int y=y0;y<=y1;y++)peak=Math.Max(peak,contrast(x,y));
                across+=peak;
            }
            for(int y=top;y<bottom;y++){
                int peak=0;
                for(int x=x0;x<=x1;x++)peak=Math.Max(peak,contrast(x,y));
                down+=peak;
            }
            round=4*across>=3*down;
            for(int y=y0+h/3;y<=y1-h/3 && round;y++)
                for(int x=x0+w/3;x<=x1-w/3;x++)if(ink(x,y)){round=false;break;}
            return false;
        }
        if(w>.88*h)return false;
        double first=0,last=0;
        int inset=(int)Math.Round((w-1)*.35);
        for(int x=x0+inset;x<=x1-inset;x++){
            int runs=0,sum=0,count=0;
            bool prev=false;
            for(int y=y0;y<=y1;y++){
                bool on=ink(x,y);
                if(on && !prev)runs++;
                if(on && runs==2){sum+=y-y0;count++;}
                prev=on;
            }
            if(runs!=3)return false;
            double center=(double)sum/count;
            if(x==x0+inset)first=center;
            else if(center>last+.5)return false;
            last=center;
        }
        double middle=(h-1)*.5;
        // Compare the stroke displacement at the resolution of the pixel grid.
        return first-last>=Math.Max(1,Math.Round(.09*h)) && first>middle && last<middle;
    }

    static void CheckZeros(OcrWord word,byte[] gray,int stride,double sx,int top,int bottom,int threshold){
        var text=word.Text;
        // Windows reports rotation for the whole page, even on horizontal UI labels.
        // Use the individually separated strokes of this word.
        if(text.Length!=word.GlyphEdges.Length-1 || text.Length>40 || bottom-top>60 ||
            !text.Any(char.IsDigit) && !(text.Length>=10 && "xXхХ".IndexOf(text[1])>=0))return;
        char[] corrected=null;
        bool needsPeer=false;
        for(int i=0;i<text.Length;i++){
            bool letter=text[i]=='О' && text.LastIndexOf('-',i)>=0;
            if(!letter && "еe69".IndexOf(text[i])<0)continue;
            int x0=Math.Max(0,(int)Math.Round((word.Bounds.X+word.Bounds.Width*word.GlyphEdges[i])/sx));
            int x1=Math.Min(stride,(int)Math.Round((word.Bounds.X+word.Bounds.Width*word.GlyphEdges[i+1])/sx));
            bool round;
            bool slashed=SlashedZero(gray,stride,x0,x1,top,bottom,threshold,letter,out round);
            if(letter){word.RoundLetter|=round;continue;}
            // Antialiasing can join the slash to the outer ring. Check the darker
            // core of the strokes too, without relaxing the shape requirements.
            if(!slashed && !char.IsDigit(text[i]))
                slashed=SlashedZero(gray,stride,x0,x1,top,bottom,threshold*3/2,false,out round);
            if(!slashed)continue;
            if(corrected==null)corrected=text.ToCharArray();
            corrected[i]='0';
            needsPeer|=char.IsDigit(text[i]);
        }
        if(corrected==null)return;
        if(needsPeer)word.ZeroCandidate=new string(corrected);
        else word.Text=new string(corrected);
    }

    // Cache only geometries with one clearly separated ink run per grapheme.
    internal static void MeasureGlyphs(IList<OcrWord> words,byte[] gray,int width,int height,double sx,double sy){
        var contrast=new int[width];
        foreach(var word in words){
            var b=word.Bounds;
            int count=StringInfo.ParseCombiningCharacters(word.Text).Length;
            int left=Math.Max(0,(int)Math.Floor(b.Left/sx)),right=Math.Min(width,(int)Math.Ceiling(b.Right/sx));
            int top=Math.Max(0,(int)Math.Floor(b.Top/sy)),bottom=Math.Min(height,(int)Math.Ceiling(b.Bottom/sy));
            if(count<2 || right-left<count*2 || bottom-top<5)continue;
            int upper=Math.Max(0,top-2)*width,lower=Math.Min(height-1,bottom+1)*width;
            int peak=0,inkTop=bottom,inkBottom=top;
            for(int x=left;x<right;x++){
                int bg=(gray[upper+x]+gray[lower+x])/2;
                int strength=0;
                for(int y=top;y<bottom;y++){
                    int difference=Math.Abs(gray[y*width+x]-bg);
                    strength=Math.Max(strength,difference);
                    if(word.Rotated && difference>=35){inkTop=Math.Min(inkTop,y);inkBottom=Math.Max(inkBottom,y+1);}
                }
                contrast[x-left]=strength;peak=Math.Max(peak,strength);
            }
            if(peak<40)continue;
            var edges=new double[count+1];edges[count]=1;
            // A higher threshold can separate antialiased strokes without guessing a source font.
            for(int threshold=Math.Max(24,peak/8);threshold<=peak*.68;threshold+=Math.Max(12,peak/6)){
                int runs=0,lastInk=-1;
                for(int x=0;x<right-left;x++){
                    if(contrast[x]<threshold)continue;
                    if(x!=lastInk+1 || runs==0){
                        if(runs==count){runs++;break;}
                        if(runs>0)edges[runs]=((left+(lastInk+x+1)*.5)*sx-b.Left)/b.Width;
                        runs++;
                    }
                    lastInk=x;
                }
                if(runs!=count)continue;
                bool valid=true;
                for(int i=1;i<=count;i++){
                    double advance=(edges[i]-edges[i-1])*count;
                    if(advance<.2 || advance>2.65){valid=false;break;}
                }
                if(valid){
                    word.GlyphEdges=edges;
                    CheckZeros(word,gray,width,sx,top,bottom,peak*2/5);
                    if(word.Rotated && inkBottom-inkTop>=Math.Max(4,(bottom-top)*.3)){
                        double y=Math.Max(b.Top,(inkTop-.5)*sy),stop=Math.Min(b.Bottom,(inkBottom+.5)*sy);
                        word.Bounds=new Rect(b.X,y,b.Width,stop-y);
                    }
                    break;
                }
            }
        }
    }

    internal sealed class Block {
        internal string Text;
        internal Rect Bounds;
        internal double RowHeight;
        internal int Rows;
        internal bool CheckedItem;
        internal List<OcrWord> Words;
    }

    static readonly Regex endsSentence=new Regex(@"[.!?:;…{}]$");
    static readonly Regex startsList=new Regex(@"^(?:[•●▪*–—-]|\d+[.)])\s");
    static readonly Regex script=new Regex(@"[А-Яа-яЁё]");
    static readonly Regex latin=new Regex(@"[A-Za-z]");
    static readonly Regex continuation=new Regex(@"^(?:and|or|with|from|for|of|to|in|on|as|that|which|by|at|и|или|на|в|во|из|для|с|со|по|что|от|до|за|при|без)\b");
    static readonly Regex incomplete=new Regex(@"\b(?:and|or|with|from|for|of|to|in|on|a|an|the|as|that|by|at|и|или|на|в|во|из|для|с|со|по|что|от|до|за|при|без)$");
    static readonly Regex incompleteGerman=new Regex(@"\b(?:und|oder|für|mit|von|auf|aus|zum|zur|bei|im|in|zu|das|den|dem|die|der|ein|eine|einen|einem)$");
    static readonly Regex citedStop=new Regex(@"[.!?](?:\s*\[\d{1,4}\])+$");
    internal static bool CenteredContinuation(Block a,Block b){
        double h=Math.Max(a.RowHeight,b.RowHeight),gap=b.Bounds.Top-a.Bounds.Bottom;
        double inset=b.Bounds.Left-a.Bounds.Left;
        if(h<1 || Math.Min(a.RowHeight,b.RowHeight)<.76*h || gap<0 || gap>1.12*h ||
            inset<.45*h || a.Bounds.Right-b.Bounds.Right<.45*h ||
            Math.Abs(inset-(a.Bounds.Right-b.Bounds.Right))>.8*h ||
            a.Bounds.Width<8*h || b.Bounds.Width<Math.Max(3*h,.28*a.Bounds.Width) ||
            a.Text.Count(c=>c==' ')<3 || b.Text.Length<4 || endsSentence.IsMatch(a.Text) || startsList.IsMatch(b.Text))return false;
        return char.IsLower(b.Text[0]) ||
            (incompleteGerman.IsMatch(a.Text) || a.Words!=null &&
             a.Words.Any(word=>((word.PeerText??"")+word.Text).Any(c=>"äöüÄÖÜßẞ".Contains(c)))) &&
            Regex.IsMatch(b.Text,@"^\p{Lu}[\p{Ll}-]{2,}(?:[,.!?]?$| +\p{Ll})");
    }
    static bool AlignedRows(Block a,Block b,bool paragraphs){
        double h=Math.Max(a.RowHeight,b.RowHeight);
        double inset=a.Bounds.Left-b.Bounds.Left;
        if(Math.Abs(inset)<=.85*h)return true;
        // A centred subtitle can wrap onto a slightly narrower second row.
        if(paragraphs && CenteredContinuation(a,b))return true;
        if(paragraphs && a.Bounds.Width>=18*h && Math.Abs(inset)<=2*h &&
            Math.Abs(inset+a.Bounds.Right-b.Bounds.Right)<=.5*h && b.Text.Length>0 && char.IsLower(b.Text[0]))return true;
        // The first row can be indented by a reference or a dropped initial. Check the other edge too.
        return paragraphs && inset>0 && inset<=4*h && a.Bounds.Width>=18*h &&
            Math.Abs(a.Bounds.Right-b.Bounds.Right)<=1.5*h && incomplete.IsMatch(a.Text);
    }
    static readonly Regex compactScript=new Regex(@"[\u3041-\u30ff\u3400-\u9fff\uf900-\ufaff]");
    static bool Wraps(Block a,Block b,bool paragraphs){
        double h=Math.Max(a.RowHeight,b.RowHeight);
        double gap=b.Bounds.Top-a.Bounds.Bottom;
        // Text without spaces still wraps at the column edge. Do not join separate labels.
        if(paragraphs && (compactScript.IsMatch(a.Text) || compactScript.IsMatch(b.Text)))
            return compactScript.Matches(a.Text).Count>=4 && compactScript.Matches(b.Text).Count>=2 &&
                h>=1 && gap>=-.2*h && gap<=(a.Bounds.Width>=15*h?1.4:.95)*h && Math.Min(a.RowHeight,b.RowHeight)>=.65*h &&
                a.Bounds.Width>=12*h && b.Bounds.Width<=a.Bounds.Width+3*h &&
                Math.Abs(a.Bounds.Left-b.Bounds.Left)<=.85*h && !endsSentence.IsMatch(a.Text) &&
                !Regex.IsMatch(a.Text,"[。！？…]$") && !startsList.IsMatch(b.Text);
        // Body text on a web page often uses much more leading than UI labels.
        bool prose=paragraphs && a.Text.Length>=36 && a.Bounds.Width>=18*h &&
            a.Text.Count(c=>c==' ')>=5;
        bool centered=paragraphs && CenteredContinuation(a,b);
        if(h<1 || Math.Min(a.RowHeight,b.RowHeight)<.65*h || gap<-.2*h || gap>(prose || centered?1.2:.82)*h ||
           a.Bounds.Width<7.5*h || a.Text.Length<14 ||
           a.Text.Count(c=>c==' ')<2 || b.Text.Length==0 || b.Bounds.Width>a.Bounds.Width+(prose?4:1.5)*h ||
           endsSentence.IsMatch(a.Text) || paragraphs && citedStop.IsMatch(a.Text) || startsList.IsMatch(b.Text) ||
           b.Text.IndexOf(' ')<0 && b.Text.IndexOfAny(new[]{'@','.',':','/','\\','+'})>=0 &&
               !((prose || centered) && Regex.IsMatch(b.Text,@"^\p{L}{2,}[.!?]$")))return false;
        bool aCyrillic=script.Matches(a.Text).Count>(paragraphs?a.Text.Count(OcrAgreement.TranslationLatin):latin.Matches(a.Text).Count);
        bool bCyrillic=script.Matches(b.Text).Count>(paragraphs?b.Text.Count(OcrAgreement.TranslationLatin):latin.Matches(b.Text).Count);
        return aCyrillic==bCyrillic && (centered ||
            prose && (char.IsLower(b.Text[0]) || b.Text[0]=='[' ||
            b.Text.IndexOf(' ')>0 && b.Bounds.Width>=.65*a.Bounds.Width ||
            // A short final line may start with an acronym followed by the rest of the sentence.
            Regex.IsMatch(b.Text,@"^\p{Lu}{2,} +\p{Ll}[\p{L}-]* +\p{Ll}") &&
                (endsSentence.IsMatch(b.Text) || endsSentence.IsMatch(b.Words.Last().PeerText??""))) ||
            a.Text.EndsWith(",") || a.Text.EndsWith("-") ||
            char.IsLower(b.Text[0]) && (gap<.26*h || continuation.IsMatch(b.Text) ||
                incomplete.IsMatch(a.Text) || endsSentence.IsMatch(b.Text)));
    }

    // OCR can split one printed line at a superscript. Require an adjacent line spanning the same column.
    static List<Row> ArticleRows(List<Row> rows){
        var result=new List<Row>(rows.Count);
        for(int i=0;i<rows.Count;i++){
            var row=rows[i];
            var a=row.Bounds;
            if(i+1<rows.Count && row.Words.Count>=2 && endsSentence.IsMatch(row.Words.Last().Text)){
                var next=rows[i+1];
                var b=next.Bounds;
                double h=Math.Max(a.Height,b.Height);
                if(next.Words.Count>=4 && Math.Abs(a.Bottom-b.Bottom)<=.25*h && Math.Abs(a.Top-b.Top)<=.35*h &&
                    b.Left>=a.Right && b.Left-a.Right<=2.5*h && b.Right-a.Left>=22*h &&
                    result.Any(r=>r.Bounds.Bottom<=a.Top && a.Top-r.Bounds.Bottom<=1.3*h &&
                        Math.Abs(r.Bounds.Left-a.Left)<=.5*h && Math.Abs(r.Bounds.Right-b.Right)<=2*h)){
                    var joined=new Row();
                    foreach(var w in row.Words)joined.Add(w);
                    foreach(var w in next.Words)joined.Add(w);
                    row=joined;
                    i++;
                }
            }
            result.Add(row);
        }
        return result;
    }

    static Block MakeBlock(List<OcrWord> words,Rect bounds){
        return new Block{Text=Join(words),Bounds=bounds,RowHeight=bounds.Height,Rows=1,Words=words};
    }

    static bool ClearWrap(IList<Row> rows,int next,List<Block> chains,Block chain,Rect union,double maxHeight){
        int first=next;
        while(first>0 && rows[first-1].Bounds.Top>union.Top-maxHeight)first--;
        for(int i=first;i<rows.Count && rows[i].Bounds.Top<union.Bottom;i++){
            if(i==next || i<chains.Count && chains[i]==chain)continue;
            var overlap=Rect.Intersect(rows[i].Bounds,union);
            if(!overlap.IsEmpty && overlap.Width>1 && overlap.Height>1)return false;
        }
        return true;
    }
    internal static List<Block> Blocks(IList<OcrWord> words,Func<Block,Block,bool> allowWrap=null,bool paragraphs=false){
        var all=new List<Block>();
        var range=words as Range;
        var rows=range==null?GetLayout(words).Rows:range.Sources;
        if(paragraphs && range==null)rows=ArticleRows(rows);
        var sourceRows=new List<Block>();
        var chains=new List<Block>();
        double maxHeight=rows.Count==0?0:rows.Max(r=>r.Bounds.Height);
        for(int i=0;i<rows.Count;i++){
            var row=rows[i];
            var source=MakeBlock(row.Words,row.Bounds);
            if(paragraphs)source.Text=source.Text.Replace(Environment.NewLine," ");
            var item=range==null?new Block{Text=source.Text,Bounds=source.Bounds,RowHeight=source.RowHeight,Rows=1,Words=source.Words}:
                MakeBlock(range.Parts[i],range.Parts[i].Aggregate(Rect.Empty,(box,w)=>Rect.Union(box,w.Bounds)));
            Block merged=null;
            for(int n=sourceRows.Count-1;n>=0 && (range==null || !range.CrossesDisplay);n--){
                var prior=sourceRows[n];
                if(source.Bounds.Top-prior.Bounds.Top>(paragraphs?2.4:2)*maxHeight)break;
                if(!AlignedRows(prior,source,paragraphs) || MidY(prior.Bounds)>=MidY(source.Bounds))continue;
                var union=Rect.Union(chains[n].Bounds,item.Bounds);
                if(Wraps(prior,source,paragraphs) && (allowWrap==null || allowWrap(prior,source)) &&
                    (range!=null || ClearWrap(rows,i,chains,chains[n],union,maxHeight))){
                    merged=chains[n];
                    bool tight=paragraphs && Regex.IsMatch(merged.Text,@"[\u3041-\u30ff\u3400-\u9fff，、：；。]$") &&
                        compactScript.IsMatch(item.Text.Substring(0,1));
                    merged.Text+=(tight || merged.Text.EndsWith("-")?"":" ")+item.Text;
                    merged.Bounds=union;
                    merged.RowHeight=Math.Max(merged.RowHeight,item.RowHeight);
                    if(merged.Rows==1)merged.Words=new List<OcrWord>(merged.Words);
                    merged.Words.AddRange(item.Words);
                    merged.Rows++;
                }
                break;
            }
            if(merged==null)all.Add(item);
            chains.Add(merged??item);sourceRows.Add(source);
        }
        return all;
    }

    internal static string Readable(IList<OcrWord> words){
        return string.Join(Environment.NewLine,Blocks(words).Select(line=>line.Text));
    }

    static string Separator(OcrWord previous,OcrWord word){
        if(previous.Line!=word.Line)return Environment.NewLine;
        if((word.SliceSource??word).RasterSpaceBefore)return " ";
        double h=Math.Min(previous.Bounds.Height,word.Bounds.Height);
        double gap=word.Bounds.Left-previous.Bounds.Right;
        char a=previous.Text[previous.Text.Length-1],b=word.Text[0];
        if(gap<=Math.Max(1.5,h*.12) &&
            (".+-/:=@_?#&%\\~".IndexOf(a)>=0 || ".+-/:=@_?#&%\\~".IndexOf(b)>=0 ||
                a==',' && char.IsDigit(b) && previous.Text.Length>1 && char.IsDigit(previous.Text[previous.Text.Length-2])))return "";
        if(gap<=h*.5 && (word.Text.Length==1 && ".,;!?)]}".IndexOf(b)>=0 ||
            previous.Text.Length==1 && "([{".IndexOf(a)>=0))return "";
        double unit=Math.Max(5,.39*Math.Max(previous.Bounds.Height,word.Bounds.Height));
        if(gap<=Math.Max(13,unit*2.5))return " ";
        // A space in a wide monospaced face can exceed the height of the ink.
        // Bound the estimate so that genuine column gaps stay wide.
        double advance=(previous.Bounds.Width+word.Bounds.Width)/(previous.Text.Length+word.Text.Length);
        if(gap<=Math.Min(unit*3.8,advance*1.8))return " ";
        return new string(' ',Math.Min(6,(int)Math.Round(gap/unit)));
    }

    public static string Join(IList<OcrWord> words){return Compose(words,null);}
    internal static string Join(IList<OcrWord> words,out int[] offsets){
        offsets=new int[words.Count];return Compose(words,offsets);
    }
    static string Compose(IList<OcrWord> words,int[] offsets){
        var text=new StringBuilder();
        OcrWord previous=null;
        for(int i=0;i<words.Count;i++){
            var word=words[i];
            if(previous!=null && !string.IsNullOrEmpty(word.Text))text.Append(Separator(previous,word));
            if(offsets!=null)offsets[i]=text.Length;
            if(string.IsNullOrEmpty(word.Text))continue;
            text.Append(word.Text);previous=word;
        }
        return text.ToString();
    }
}
