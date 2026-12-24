using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

// Only correct visually ambiguous letters in an explicit selection. Never read the document range.
internal static class ScreenText {
    const string Cyrillic="АВЕКМНОРСТХаеорсухіІ";
    const string Latin="ABEKMHOPCTXaeopcyxiI";
    static int busy;

    static char Fold(char c){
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

    internal static Task<string> Check(IntPtr window,Point first,Point last,string visible){
        if(window==IntPtr.Zero || visible.Length==0 || visible.Length>1200 ||
            !visible.Any(c=>Cyrillic.IndexOf(c)>=0 || Latin.IndexOf(c)>=0) ||
            Interlocked.CompareExchange(ref busy,1,0)!=0)return null;
        var clock=Stopwatch.StartNew();
        return Task.Run(delegate{
            try{
                string answer=Read(window,first,last,visible,clock);
                return clock.ElapsedMilliseconds<=120?answer:null;
            }catch(Exception){return null;}
            finally{Interlocked.Exchange(ref busy,0);}
        });
    }

    static string Read(IntPtr window,Point first,Point last,string visible,Stopwatch clock){
        var element=AutomationElement.FromHandle(window);
        var cache=new CacheRequest();
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.IsPasswordProperty);
        for(int depth=0;depth<9 && element!=null && clock.ElapsedMilliseconds<120;depth++){
            var state=depth==0?element.Current:element.Cached;
            if(state.IsPassword || state.IsOffscreen || !state.BoundingRectangle.Contains(first) ||
                !state.BoundingRectangle.Contains(last))return null;
            object pattern;
            if(element.TryGetCurrentPattern(TextPattern.Pattern,out pattern)){
                var text=(TextPattern)pattern;
                var range=text.RangeFromPoint(first);
                var end=text.RangeFromPoint(last);
                range.ExpandToEnclosingUnit(TextUnit.Word);
                end.ExpandToEnclosingUnit(TextUnit.Word);
                range.MoveEndpointByRange(TextPatternRangeEndpoint.End,end,TextPatternRangeEndpoint.End);
                var boxes=range.GetBoundingRectangles();
                if(clock.ElapsedMilliseconds>=120 || !boxes.Any(b=>b.Contains(first)) ||
                    !boxes.Any(b=>b.Contains(last)))return null;
                return Match(visible,range.GetText(visible.Length*2+16));
            }
            if(clock.ElapsedMilliseconds>=120 || element.Current.ControlType==ControlType.Document)return null;
            using(cache.Activate()){
                var children=element.FindAll(TreeScope.Children,System.Windows.Automation.Condition.TrueCondition);
                element=null;
                foreach(AutomationElement child in children){
                    var info=child.Cached;
                    if(!info.IsOffscreen && info.BoundingRectangle.Contains(first) && info.BoundingRectangle.Contains(last)){
                        element=child;break;
                    }
                }
            }
        }
        return null;
    }
}
