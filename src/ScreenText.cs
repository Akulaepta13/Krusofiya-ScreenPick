using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

// Only correct visually ambiguous letters in an explicit selection. Never read the document range.
internal static class ScreenText {
    const string Cyrillic="АВЕКМНОРСТХаеорсухіІ";
    const string Latin="ABEKMHOPCTXaeopcyxiI";
    internal const int Budget=120;
    static int busy;
    internal static bool IsReading {get{return Volatile.Read(ref busy)!=0;}}
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);

    static char Fold(char c){
        if(c=='1' || c=='l')return 'I';
        if(c=='0')return 'O';
        int i=Cyrillic.IndexOf(c);
        return i<0?c:Latin[i];
    }
    internal static string Match(string visible,string source){
        if(string.IsNullOrWhiteSpace(source))return null;
        var result=visible.ToCharArray();
        int next=0;
        for(int i=0;i<result.Length;i++){
            if(char.IsWhiteSpace(result[i]))continue;
            while(next<source.Length && char.IsWhiteSpace(source[next]))next++;
            if(next==source.Length || Fold(result[i])!=Fold(source[next]))return null;
            result[i]=source[next++];
        }
        while(next<source.Length && char.IsWhiteSpace(source[next]))next++;
        return next==source.Length?new string(result):null;
    }

    // Bound the clipboard wait even if a provider blocks inside a COM call.
    internal static async Task<string> WithinBudget(Task<string> pending){
        if(pending==null)return null;
        try{
            if(!pending.IsCompleted && await Task.WhenAny(pending,Task.Delay(Budget)).ConfigureAwait(false)!=pending)return null;
            return await pending.ConfigureAwait(false);
        }catch(Exception){return null;}
    }

    internal static Task<string> Check(IntPtr window,Rect[] boxes,string[] tokens,string visible){
        if(window==IntPtr.Zero || string.IsNullOrEmpty(visible) || visible.Length>1200 ||
            boxes==null || tokens==null || boxes.Length==0 || boxes.Length>32 || boxes.Length!=tokens.Length ||
            !visible.Any(c=>Cyrillic.IndexOf(c)>=0 || Latin.IndexOf(c)>=0 || "10l".IndexOf(c)>=0) ||
            Interlocked.CompareExchange(ref busy,1,0)!=0)return Task.FromResult<string>(null);
        var clock=Stopwatch.StartNew();
        return WithinBudget(Task.Run(delegate{
            try{
                string answer=Read(window,boxes,tokens,visible,clock);
                return clock.ElapsedMilliseconds<=Budget?answer:null;
            }catch(Exception){return null;}
            finally{Interlocked.Exchange(ref busy,0);}
        }));
    }

    static string Read(IntPtr window,Rect[] boxes,string[] tokens,string visible,Stopwatch clock){
        if(clock.ElapsedMilliseconds>=Budget)return null;
        var area=Rect.Empty;
        foreach(var box in boxes){
            if(box.IsEmpty || box.Width<1 || box.Height<1)return null;
            area.Union(box);
        }
        var element=AutomationElement.FromHandle(window);
        var cache=new CacheRequest();
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.IsPasswordProperty);
        for(int depth=0;depth<9 && element!=null && clock.ElapsedMilliseconds<Budget;depth++){
            var state=depth==0?element.Current:element.Cached;
            if(state.IsPassword || state.IsOffscreen || !state.BoundingRectangle.Contains(area))return null;
            object pattern;
            if(element.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                // WPF TextPattern may return device-independent offsets relative to the control.
                double scale=element.Current.FrameworkId=="WPF"?GetDpiForWindow(window)/96d:1;
                if(scale<=0)return null;
                var origin=state.BoundingRectangle.TopLeft;
                var result=visible.ToCharArray();
                int pos=0;
                for(int i=0;i<boxes.Length;i++){
                    while(pos<visible.Length && char.IsWhiteSpace(visible[pos]))pos++;
                    var word=tokens[i];
                    if(string.IsNullOrEmpty(word) || word.Length>visible.Length-pos ||
                        string.CompareOrdinal(visible,pos,word,0,word.Length)!=0 || clock.ElapsedMilliseconds>=Budget)return null;
                    var b=boxes[i];
                    if(scale!=1)b=new Rect(origin+(b.TopLeft-origin)/scale,origin+(b.BottomRight-origin)/scale);
                    var exact=ReadWord((TextPattern)pattern,b,word,clock);
                    if(exact==null)return null;
                    exact.CopyTo(0,result,pos,word.Length);
                    pos+=word.Length;
                }
                return pos==visible.Length?new string(result):null;
            }
            if(clock.ElapsedMilliseconds>=Budget || element.Current.ControlType==ControlType.Document)return null;
            using(cache.Activate()){
                var children=element.FindAll(TreeScope.Children,System.Windows.Automation.Condition.TrueCondition);
                element=null;
                foreach(AutomationElement child in children){
                    var info=child.Cached;
                    if(info.IsOffscreen || !info.BoundingRectangle.Contains(area))continue;
                    if(element!=null || info.IsPassword)return null;
                    element=child;
                }
            }
        }
        return null;
    }

    static string ReadWord(TextPattern text,Rect box,string word,Stopwatch clock){
        // RangeFromPoint returns a caret. Check the extent before requesting any characters.
        double y=box.Top+box.Height*.5;
        var range=text.RangeFromPoint(new Point(box.Left,y));
        var end=text.RangeFromPoint(new Point(box.Right,y));
        range.MoveEndpointByRange(TextPatternRangeEndpoint.End,end,TextPatternRangeEndpoint.Start);
        var boxes=range.GetBoundingRectangles();
        if(boxes.Length!=1 || !Aligned(box,boxes[0]) || clock.ElapsedMilliseconds>=Budget)return null;
        object hidden=range.GetAttributeValue(TextPattern.IsHiddenAttribute);
        if(hidden==TextPattern.MixedAttributeValue || true.Equals(hidden))return null;
        var owner=range.GetEnclosingElement();
        if(owner==null || owner.Current.IsPassword || owner.Current.IsOffscreen || clock.ElapsedMilliseconds>=Budget)return null;
        var source=range.GetText(word.Length+1);
        return source!=null && source.Length==word.Length?Match(word,source):null;
    }

    internal static bool Aligned(Rect ink,Rect text){
        if(ink.IsEmpty || text.IsEmpty || ink.Width<=0 || ink.Height<=0)return false;
        double margin=Math.Max(2,Math.Min(.32*ink.Height,.25*ink.Width));
        return Math.Abs(ink.Left-text.Left)<=margin && Math.Abs(ink.Right-text.Right)<=margin &&
            text.Top<=ink.Top+ink.Height*.3 && text.Bottom>=ink.Bottom-ink.Height*.3 &&
            text.Height<=ink.Height*3+2;
    }
}
