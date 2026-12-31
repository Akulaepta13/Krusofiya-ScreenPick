using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    static class TranslationPatterns {
        // Motion is initialized before capture. Parse these patterns at the first translation instead.
        static TranslationPatterns(){}

        // .NET sees no word boundary between Han or kana and an adjacent URL or number.
        const string cjk=@"\u3040-\u30ff\u3400-\u9fff\uf900-\ufaff";
        internal static readonly Regex translationLiteral=new Regex(
            @"(?ix: (?:\b|(?<=["+cjk+@"]))(?:https?\s*:\s*/\s*/\s*|www\.)[^\s<>'""]+
               | (?<=["+cjk+@"])(?:[a-z]+[-_]?)?\d+(?:[.,]\d+)*(?![a-z0-9])
               | (?<!\w)\d+(?:[.,]\d+)*(?=["+cjk+@"])
               | \b(?:mailto:)?(?:[\p{L}][\w.%+\-]{3,30}[ \t]+(?=\d))?[\w.%+\-]+\s*@\s*[\w.-]+\.[\p{L}]{2,}
               | ""(?:[a-z]:[\\/]|\\\\)[^""\r\n]+"" | (?<!\w)(?:[a-z]:[\\/]|\\\\)[^\s<>|'""]+
               | (?<![\w/])~?/[\w.-]+(?:/[\w.-]+)*/?
               | \b(?:win|ctrl|alt|shift)(?:\s*\+\s*[\w-]+)+
               | (?<!\w)\+?\d(?:[\d() \-]{5,})\d(?!\w)
               | \[[0-9]{1,4}\] | \[\s*\[\s*(?:[0-9]\s*){1,20}\]\s*\]
               | \b(?:v\d+(?:\.\d+)+|\d{1,2}(?::\d{2}){1,2})(?!\w)
               | (?<!\w)\.?[\w-]+(?:\.[\w-]+)*\.[a-z][a-z0-9]{1,6}(?!\w)(?::\d{1,5})?(?:[/?\#][^\s<>'""]*)?
               | (?<!\w)\.[\p{L}_][\w-]*\b
               | (?:\b|(?<=["+cjk+@"]))[a-z0-9_.-]+(?:/[\w.\--["+cjk+@"]]+)+
               | [']?[@#][a-z_][\w-]+ | \b[\p{L}\p{N}]+(?:_[\w.-]+)+\b
               | \b[\p{L}-["+cjk+@"]][\w.]*(?:[-_]\d+)(?:[-_][\w]+)*\b
               | \b[\p{L}-["+cjk+@"]]+\d[\w.\--["+cjk+@"]]* )
              | (?-i:\b[A-Z][a-z]{2,}[A-Z][A-Za-z]+\b|\bC(?:\+\+|\#)|\x60[^\x60\r\n]+\x60)
              | (?<!\w)(?:\d+[.,]\d+|[1-9]\d*)[\p{Zs}]+(?:[A-Z][a-z][A-Z]|[A-Z]{1,2})(?!\p{L})
              | (?<!\w)[+\-−]?(?:\p{Sc}[\p{Zs}]*)?\d+(?:[\p{Zs}]\d{3})*(?:[.,]\d+)*
                (?:[\p{Zs}]*[%‰\p{Sc}])?(?!\w)",
            RegexOptions.CultureInvariant|RegexOptions.IgnorePatternWhitespace);
        // Small monospaced digits and unit symbols are often recognized entirely as letters.
        // Only protect complete readouts. Keep the pixels rather than guessing the digits.
        internal static readonly Regex readout=new Regex(
            @"\A(?:[+\-−]?\d+[.,]\d+\s*\p{L}{1,2}(?:/\p{L}{1,2})?
                | (?:[\p{L}\p{S}]\s+)?(?:
                    (?=.*\d)[\p{L}\d]{1,3}[.,][\p{L}\d]{1,3}(?:\s+[\p{L}\d]{1,3}[.,][\p{L}\d]{1,3})+
                  | \p{L}[.,]\d{2,3}
                  | (?<glyph>\p{L})[.,]\k<glyph>{2,3}(?:\s+\k<glyph>[.,]\k<glyph>{2,3})+
                ))\z",RegexOptions.CultureInvariant|RegexOptions.IgnorePatternWhitespace|RegexOptions.IgnoreCase);
        internal static readonly Regex privateAddressee=new Regex(
            @"^\p{Lu}\p{Ll}+(?:[ \t]+\p{Lu}?\p{Ll}+){0,2},[ \t]+(?<name>[А-ЯЁ][а-яё]{1,30}(?:[ -][А-ЯЁ][а-яё]{1,30})?|[A-Z][a-zÀ-ž]{1,30}(?:[ -][A-Z][a-zÀ-ž]{1,30})?)[!? .]*$",
            RegexOptions.CultureInvariant);
        internal static readonly Regex markedNumber=new Regex(@"\[\s*\[\s*(?:[0-9]\s*){1,20}\]\s*\]",RegexOptions.CultureInvariant);
        internal static readonly Regex germanFunction=new Regex(@"\b(?:der|die|das|den|dem|des|ein|eine|einem|einen|und|oder|für|mit|auf|aus|von|ist|sind|wird|nicht|zum|zur)\b",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static readonly Regex addressBarValue=new Regex(
            @"^(?:https?\s*:\s*/\s*/\s*)?[\w](?:[\w.-]*\.)[\p{L}]{2,}(?::\d+)?(?:[/\?#]\S*)?$",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        internal static readonly Regex latinInitials=new Regex(@"\b[A-Z]{2,10}\b",RegexOptions.CultureInvariant);
        internal static readonly Regex russianInitials=new Regex(@"\b[А-ЯЁ]{2,10}\b",RegexOptions.CultureInvariant);
    }

    static string LiteralCore(string text){
        var core=text.TrimEnd('.',',',';',':');
        while(core.EndsWith(")",StringComparison.Ordinal) && core.Count(c=>c==')')>core.Count(c=>c=='('))
            core=core.Substring(0,core.Length-1);
        return core;
    }
    static string RemoveAddressee(string source,Func<string,string> replace){
        var match=TranslationPatterns.privateAddressee.Match(source);
        if(!match.Success)return source;
        var name=match.Groups["name"];
        if(IsCyrillic(source[0])==IsCyrillic(name.Value[0]))return source;
        return source.Substring(0,name.Index)+replace(name.Value)+source.Substring(name.Index+name.Length);
    }
    static string ProjectTranslation(string source,Func<string,string> marker,Dictionary<string,string> literals){
        // Resolve all source spans before inserting a marker. A user's bracketed number is ordinary data.
        var name=TranslationPatterns.privateAddressee.Match(source);
        var addressee=name.Success?name.Groups["name"]:null;
        Func<string,string> mask=value=>{
            var key=marker(value);
            literals.Add(key,value);
            return key;
        };
        if(addressee!=null && IsCyrillic(source[0])!=IsCyrillic(addressee.Value[0])){
            string before=source.Substring(0,addressee.Index);
            return ProjectLiterals(before,mask)+mask(addressee.Value)+source.Substring(addressee.Index+addressee.Length);
        }
        return ProjectLiterals(source,mask);
    }
    static string ProjectLiterals(string source,Func<string,string> mask){
        return TranslationPatterns.translationLiteral.Replace(source,match=>{
            string core=LiteralCore(match.Value);
            return core.Length==0?match.Value:mask(core)+match.Value.Substring(core.Length);
        });
    }
    static bool ValidProtectedTags(string masked,string reply,Dictionary<string,string> literals){
        if(string.IsNullOrWhiteSpace(reply))return false;
        var source=TranslationPatterns.markedNumber.Matches(masked).Cast<Match>().Select(m=>m.Value);
        var result=TranslationPatterns.markedNumber.Matches(reply).Cast<Match>().Select(m=>m.Value);
        return source.SequenceEqual(result) && result.All(literals.ContainsKey);
    }
    static bool JoinedLiteral(char edge,char neighbor){
        // Chinese and Japanese text can touch a Latin identifier without a space.
        return char.IsLetterOrDigit(edge) && char.IsLetterOrDigit(neighbor) &&
            !(edge<128 && PaddleOcr.HanOrKana(neighbor));
    }
    static bool Preserved(string source,string result){
        if(string.IsNullOrWhiteSpace(result))return false;
        int id=0;
        var literals=new Dictionary<string,string>(StringComparer.Ordinal);
        ProjectTranslation(source,_=> (++id).ToString(CultureInfo.InvariantCulture),literals);
        int offset=0;
        for(int i=1;i<=id;i++){
            var value=literals[i.ToString(CultureInfo.InvariantCulture)];
            int found=result.IndexOf(value,offset,StringComparison.Ordinal);
            if(found<0 || CountTag(source,value)!=CountTag(result,value) ||
               found>0 && JoinedLiteral(value[0],result[found-1]) ||
               found+value.Length<result.Length && JoinedLiteral(value[value.Length-1],result[found+value.Length]))return false;
            offset=found+value.Length;
        }
        var original=Regex.Matches(source,@"\d+");
        var translated=Regex.Matches(result,@"\d+");
        if(original.Count==0 && translated.Count!=0)return EquivalentHour(source,result);
        return original.Cast<Match>().Select(m=>m.Value).SequenceEqual(translated.Cast<Match>().Select(m=>m.Value));
    }
    // A written hour can be localized as a clock. Only accept one unambiguous whole hour
    // with an explicit day period and no other digits in either sentence.
    static bool EquivalentHour(string source,string result){
        var hours=Regex.Matches(source,@"(午前|上午|午後|下午)(十一|[一二两兩三四五六七八九十])(?:時|时|点|點)(?![一二三四五六七八九十零〇半刻間])");
        if(hours.Count!=1)return false;
        string period=hours[0].Groups[1].Value,number=hours[0].Groups[2].Value;
        int hour=number=="十一"?11:"〇一二三四五六七八九十".IndexOf(number.Replace('两','二').Replace('兩','二')[0]);
        bool pm=period=="午後" || period=="下午";
        int clock=pm?hour+12:hour;
        string full=(clock<10?"0?":"")+clock.ToString(CultureInfo.InvariantCulture)+":00";
        string shortHour=hour.ToString(CultureInfo.InvariantCulture)+@"(?::00)?\s*"+(pm?"p":"a")+@"\.?m\.?";
        return Regex.IsMatch(result,@"\A\D*(?<![\p{L}:+-])(?:"+full+@"(?!\s*[ap]\.?m)|"+shortHour+
            @")(?![\p{L}:])\D*\z",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
    }
    static string Prose(string text){return TranslationPatterns.translationLiteral.Replace(RemoveAddressee(text,_=>" ")," ");}
    static bool Technical(string text){return !Prose(text).Any(char.IsLetter);}
    static bool IsCyrillic(char c){return c>='а'&&c<='я'||c>='А'&&c<='Я'||c=='ё'||c=='Ё';}
    // Routing hints keep different languages out of the same source-language decision.
    // They are not forced on the service. A script can represent several languages.
    static string TranslationSource(string text){
        if(text.Any(PaddleOcr.HanOrKana))
            return Regex.IsMatch(text,@"[\u3041-\u30fa]")?"ja":"zh";
        if(Regex.IsMatch(text,@"[\uac00-\ud7a3]"))return "ko";
        if(Regex.IsMatch(text,@"[\u0600-\u06ff]"))return "arabic";
        if(Regex.IsMatch(text,@"[\u0900-\u097f]"))return "devanagari";
        if(Regex.IsMatch(text,@"[ІіЇїЄєҐґЎў]"))return "east-slavic";
        int cyr=text.Count(IsCyrillic),letters=text.Count(char.IsLetter);
        if(cyr>=4 && cyr*4>=letters*3)return "ru";
        if(Regex.IsMatch(text,@"[ğĞışŞİ]"))return "tr";
        if(Regex.IsMatch(text,@"[ĐđƠơƯư\u1ea0-\u1ef9]"))return "vi";
        if(Regex.IsMatch(text,@"[ȘșŢţȚțĂă]"))return "ro";
        if(Regex.IsMatch(text,@"[ŘřČčĚěŮůŽžŠš]"))return "central";
        if(Regex.IsMatch(text,@"(?i)[łźżęąśńć]"))return "pl";
        if(Regex.IsMatch(text,@"(?i)[ãõ]|\b(?:uma|não|você|com|dos)\b"))return "pt";
        if(Regex.IsMatch(text,@"(?i)[ñ¿¡]|\b(?:el|los|las|una|usted|para|pero|porque|hola|gracias|que|del)\b"))return "es";
        if(Regex.IsMatch(text,@"(?i)[œèêç]|\b(?:le|les|une|vous|pour|est|avec|merci|bonjour)\b"))return "fr";
        if(Regex.IsMatch(text,@"(?i)\b(?:gli|della|delle|nel|sono|il|grazie)\b"))return "it";
        int german=TranslationPatterns.germanFunction.Matches(text).Cast<Match>().Select(m=>m.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if(cyr==0 && (german>=2 && german*5>=Regex.Matches(text,@"\b\p{L}+\b").Count ||
            text.IndexOfAny(new[]{'ß','ẞ'})>=0 || german>0 && text.IndexOfAny(new[]{'ä','ö','ü','Ä','Ö','Ü'})>=0))return "de";
        if(text.Count(c=>c>127 && OcrAgreement.TranslationLatin(c))>=2)return "latin";
        return "auto";
    }
    static bool NeedsTranslation(string text,string language){
        if(text.Length<=80 && (text.Contains(".") || text.Contains(",")) &&
            TranslationPatterns.readout.IsMatch(text.Trim()))return false;
        string prose=Prose(text);
        int latin=0,cyrillic=0,other=0,accents=0;
        foreach(char c in prose){
            if(IsCyrillic(c))cyrillic++;
            else if(c>='a'&&c<='z'||c>='A'&&c<='Z')latin++;
            else if(c>=0x00c0&&c<=0x024f&&char.IsLetter(c)){latin++;if(char.IsLower(c))accents++;}
            else if(char.IsLetter(c))other++;
        }
        if(language=="ru" && cyrillic>0 && other==0 && (cyrillic>=latin ||
            Regex.IsMatch(prose,@"(?<!\p{L})[а-яА-ЯёЁ]{2,}(?!\p{L})") &&
            (!Regex.IsMatch(prose,"[a-z]") || Regex.IsMatch(prose,@"^(?:[^a-zA-Z]*[A-Z][a-zA-Z]+)?[^a-zA-Z]*$"))))return false;
        if(language=="en" && cyrillic+other<2 && latin>0 &&
            TranslationSource(prose)=="auto" && accents==0)return false;
        return latin+cyrillic+other>=2 || other==1 && PaddleOcr.MarkedDevanagari(text);
    }

    // OCR often drops a small '=' and returns the variable and literal as independent labels.
    static bool AssignmentGap(BitmapSource frame,OcrSelection.Block left,OcrSelection.Block right){
        var a=left.Bounds;var b=right.Bounds;
        int h=(int)Math.Max(a.Height,b.Height);
        double gap=b.Left-a.Right;
        if(h<7 || h>40 || gap<h || gap>4*h || Math.Abs(a.Bottom-b.Bottom)>.42*h)return false;
        int x=(int)Math.Ceiling(a.Right),y=(int)Math.Min(a.Top,b.Top),w=(int)b.Left-x;
        if(x<0 || w<6 || x+w>frame.PixelWidth || y<0 || y+h>frame.PixelHeight)return false;
        var pixels=new int[w*h];
        frame.CopyPixels(new System.Windows.Int32Rect(x,y,w,h),pixels,w*4,0);
        int stripes=0,last=-2;
        for(int i=0;i<h;i++){
            int start=i*w,ink=0;
            for(int j=w/3;j<w-w/3;j++)
                if(PixelDistance(pixels[start],pixels[start+j])>105)ink++;
            if(ink<Math.Max(2,w/6))continue;
            if(i!=last+1)stripes++;
            last=i;
        }
        return stripes==2;
    }

    static HashSet<OcrSelection.Block> PrivateScreenBlocks(List<OcrSelection.Block> blocks,BitmapSource frame){
        var result=new HashSet<OcrSelection.Block>();
        if(CanSampleTranslation(frame)){
            foreach(var right in blocks){
                if(right.Rows!=1 || !Regex.IsMatch(right.Text,@"^(?:[0-9]+(?:[.,][0-9]+)?|[""'“‘].*[""'”’“])$"))continue;
                foreach(var left in blocks){
                    if(left.Rows!=1 || left.Bounds.Right>=right.Bounds.Left ||
                        Math.Abs(left.Bounds.Bottom-right.Bounds.Bottom)>right.RowHeight ||
                        !Regex.IsMatch(left.Text,@"^[a-zA-Z_]\w*$") || !AssignmentGap(frame,left,right))continue;
                    result.Add(left);
                    result.Add(right);
                    break;
                }
            }
        }
        if(frame!=null && blocks.Count>=5){
            double top=blocks.Min(b=>b.Bounds.Top);
            double left=blocks.Min(b=>b.Bounds.Left);
            double width=blocks.Max(b=>b.Bounds.Right)-left;
            foreach(var address in blocks){
                double h=address.RowHeight;
                if(h<1 || address.Bounds.Top-top<.8*h || address.Bounds.Top-top>4.5*h ||
                   address.Bounds.Left-left>width*.42 || !TranslationPatterns.addressBarValue.IsMatch(address.Text.Trim()))continue;
                var tabs=blocks.Where(b=>b.Bounds.Bottom<=address.Bounds.Top+h*.15 &&
                    Math.Abs(b.Bounds.Height-h)<h*.75).OrderBy(b=>b.Bounds.Left).ToList();
                if(tabs.Count<2 || !tabs.Any(b=>b.Text.Any(char.IsLetter)) ||
                   !tabs.Any(b=>b.Bounds.Left-tabs[0].Bounds.Left>h*3 &&
                    Math.Abs(b.Bounds.Top-tabs[0].Bounds.Top)<h*.7) ||
                   !blocks.Any(b=>b.Bounds.Top>address.Bounds.Bottom+2*h))continue;
                foreach(var chrome in blocks.Where(b=>b.Bounds.Bottom<=address.Bounds.Bottom+h*.22))
                    result.Add(chrome);
                break;
            }
        }
        // A short titled value ending in a dropdown cue is a current selection, not the action that opens it.
        foreach(var block in blocks)
            if(Regex.IsMatch(block.Text,@"^(?:\p{Lu}\p{Ll}{1,24})(?:[ -]\p{Lu}\p{Ll}{1,24})?[ \t]+[⌄▾▿▼]$"))
                result.Add(block);
        return result;
    }

    static bool SameInitials(string source,string rendered){
        const string pairs="AА BБ CК CС DД EЕ EЭ FФ GГ HХ IИ KК LЛ MМ NН OО PП RР SС TТ UУ VВ WВ ZЗ";
        if(source.Length!=rendered.Length)return false;
        for(int i=0;i<source.Length;i++)
            if(pairs.IndexOf(source[i].ToString()+rendered[i],StringComparison.Ordinal)<0)return false;
        return true;
    }
    static bool SameArea(OcrSelection.Block a,OcrSelection.Block b,bool allowMissing){
        if(a.Bounds.IsEmpty || b.Bounds.IsEmpty || a.RowHeight<=0 || b.RowHeight<=0)return allowMissing;
        double h=Math.Max(a.RowHeight,b.RowHeight);
        double sameLeft=Math.Abs(a.Bounds.Left-b.Bounds.Left);
        double sameCenter=Math.Abs(a.Bounds.Left+a.Bounds.Width*.5-b.Bounds.Left-b.Bounds.Width*.5);
        return Math.Abs(a.Bounds.Top-b.Bounds.Top)<=8*h && Math.Min(sameLeft,sameCenter)<=2.5*h;
    }
    static int[] NavigationRail(List<OcrSelection.Block> blocks,int index){
        var anchor=blocks[index];
        double h=anchor.RowHeight;
        if(h<=0)return new int[0];
        var row=Enumerable.Range(0,blocks.Count).Where(i=>{
            var item=blocks[i];
            return item.Rows<=1 && item.Text.Length<=48 &&
                Math.Abs(item.Bounds.Top-anchor.Bounds.Top)<=h*.65 &&
                item.RowHeight>=h*.65 && item.RowHeight<=h*1.5;
        }).OrderBy(i=>blocks[i].Bounds.Left).ToArray();
        int low=Array.IndexOf(row,index),high=low;
        while(low>0 && blocks[row[low]].Bounds.Left-blocks[row[low-1]].Bounds.Right<=4*h)low--;
        while(high+1<row.Length && blocks[row[high+1]].Bounds.Left-blocks[row[high]].Bounds.Right<=4*h)high++;
        return high-low+1>=4?row.Skip(low).Take(high-low+1).ToArray():new int[0];
    }
    static bool RailContent(OcrSelection.Block item,OcrSelection.Block anchor,double left,double right){
        double h=anchor.RowHeight;
        double scale=Math.Max(h,Math.Min(item.RowHeight,1.8*h));
        return item.Bounds.Top>=anchor.Bounds.Bottom+1.2*h && item.Bounds.Top<=anchor.Bounds.Top+24*scale &&
            item.Bounds.Left>=left-2*h && item.Bounds.Left<right-5*h && item.Bounds.Width>=8*h;
    }
    static string[] ScreenTerms(List<OcrSelection.Block> blocks,string[] replies,string language="ru"){
        var sourcePattern=language=="ru"?TranslationPatterns.latinInitials:TranslationPatterns.russianInitials;
        var targetPattern=language=="ru"?TranslationPatterns.russianInitials:TranslationPatterns.latinInitials;
        Func<string,string,bool> equivalent=language=="ru"?(Func<string,string,bool>)SameInitials:(a,b)=>SameInitials(b,a);
        var candidates=new Match[blocks.Count][];
        var languageSeen=new Match[blocks.Count][];
        var retained=new Match[blocks.Count][];
        var prose=new bool[blocks.Count];
        var skeleton=new string[blocks.Count];
        for(int i=0;i<blocks.Count;i++){
            string source=blocks[i].Text,reply=replies[i];
            if(string.IsNullOrEmpty(reply) || reply==source)continue;
            string raw=Prose(source),answer=Prose(reply);
            candidates[i]=sourcePattern.Matches(raw).Cast<Match>().ToArray();
            if(candidates[i].Length==0)continue;
            languageSeen[i]=targetPattern.Matches(reply).Cast<Match>().ToArray();
            retained[i]=sourcePattern.Matches(answer).Cast<Match>().ToArray();
            bool translated=language=="ru"?answer.Any(IsCyrillic):Regex.IsMatch(answer,@"[a-zA-Z]");
            prose[i]=translated && Regex.Matches(raw,@"\b\p{Lu}?\p{Ll}{2,}\b").Count>=4;
            if(translated && source.Length<=48 && blocks[i].Rows<=1 && candidates[i].Length==1 &&
               !TranslationPatterns.translationLiteral.IsMatch(source) && Regex.Matches(raw,@"\p{L}+").Count<=5)
                skeleton[i]=Regex.Replace(sourcePattern.Replace(raw,"\0"),@"[\s!?.]+"," ").Trim();
        }
        var result=replies;
        for(int i=0;i<blocks.Count;i++){
            if(candidates[i]==null || candidates[i].Length==0)continue;
            string term=candidates[i][0].Value;
            if(candidates[i].Any(x=>x.Value!=term) || !prose[i] && skeleton[i]==null)continue;
            var replace=languageSeen[i].Where(m=>equivalent(term,m.Value)).ToArray();
            int already=retained[i].Count(m=>m.Value==term);
            if(replace.Length==0 || already+replace.Length!=candidates[i].Length)continue;
            bool witness=false,conflict=false;
            var parallel=new HashSet<string>(StringComparer.Ordinal);
            int[] rail=skeleton[i]==null?new int[0]:NavigationRail(blocks,i);
            double railLeft=0,railRight=0;
            if(rail.Length!=0){railLeft=blocks[rail[0]].Bounds.Left;railRight=blocks[rail[rail.Length-1]].Bounds.Right;}
            var railTerms=new HashSet<string>(StringComparer.Ordinal);
            for(int j=0;j<blocks.Count;j++){
                if(candidates[j]==null || candidates[j].Length==0)continue;
                bool railContent=rail.Length!=0 && RailContent(blocks[j],blocks[i],railLeft,railRight);
                if(prose[j] && (SameArea(blocks[i],blocks[j],true) || railContent)){
                    int occurrences=candidates[j].Count(m=>m.Value==term);
                    if(occurrences>0){
                        int holds=retained[j].Count(m=>m.Value==term);
                        int variants=languageSeen[j].Count(m=>equivalent(term,m.Value));
                        witness|=holds>0 && holds+variants==occurrences;
                        conflict|=holds==0 || holds+variants!=occurrences;
                    }
                    if(railContent)foreach(var group in candidates[j].GroupBy(m=>m.Value))
                        if(retained[j].Count(m=>m.Value==group.Key)==group.Count())railTerms.Add(group.Key);
                }
                if(i!=j && skeleton[i]!=null && skeleton[i]==skeleton[j] && SameArea(blocks[i],blocks[j],false) &&
                   Math.Abs(blocks[i].Bounds.Left-blocks[j].Bounds.Left)<=blocks[i].RowHeight*1.1 &&
                   candidates[j][0].Value!=term && retained[j].Any(m=>m.Value==candidates[j][0].Value))
                    parallel.Add(candidates[j][0].Value);
            }
            bool anchoredRail=railTerms.Count>=2 && rail.Any(j=>j!=i && skeleton[i]==skeleton[j] &&
                railTerms.Contains(candidates[j][0].Value));
            if(conflict || !witness && parallel.Count<2 && !anchoredRail)continue;
            if(result==replies)result=(string[])replies.Clone();
            string line=replies[i];
            for(int n=replace.Length-1;n>=0;n--){
                var slot=replace[n];
                line=line.Substring(0,slot.Index)+term+line.Substring(slot.Index+slot.Length);
            }
            result[i]=line;
        }
        return result;
    }

    static bool ContextDependentTranslation(OcrSelection.Block block){
        string text=block.Text;
        return TranslationPatterns.latinInitials.IsMatch(text) || TranslationPatterns.russianInitials.IsMatch(text) ||
            TranslationPatterns.privateAddressee.IsMatch(text) ||
            TranslationPatterns.translationLiteral.Matches(text).Cast<Match>().Any(m=>!Regex.IsMatch(m.Value,@"^[0-9]{1,4}$")) ||
            Regex.Matches(Prose(text),@"\b\p{L}+\b").Count<4 && text.Count(PaddleOcr.HanOrKana)<12;
    }
    static string TranslationGroupKey(OcrSelection.Block block,int index){
        return ContextDependentTranslation(block)?"\0"+index.ToString(CultureInfo.InvariantCulture):block.Text;
    }
    static bool CanReuseTranslation(string text,string value){
        return text!=value && value!=null && text.Length<=640 && value.Length<=1024 &&
            text.IndexOfAny(new[]{'@','/','\\',':'})<0 && !Regex.IsMatch(text,@"\d{5}|\w\.\w") &&
            Preserved(text,value);
    }
    static bool UntranslatedProse(TranslationPart part,string language){
        if(part.Value==null)return false;
        string source=Prose(part.Text),reply=Prose(part.Value);
        if(source.Count(PaddleOcr.HanOrKana)>=2 && reply.Any(PaddleOcr.HanOrKana) &&
            source.Where(PaddleOcr.HanOrKana).SequenceEqual(reply.Where(PaddleOcr.HanOrKana)))return true;
        var pattern=language=="en" && source.Count(IsCyrillic)>=2?@"\b[А-Яа-яЁё]{2,}\b":@"\b[A-Za-zÀ-ÖØ-öø-ž]+\b";
        var sent=Regex.Matches(source,pattern).Cast<Match>().Select(m=>m.Value).ToArray();
        // These scripts can form a whole label without any Latin or Cyrillic words.
        if(sent.Length<3 && !PaddleOcr.MarkedDevanagari(source) && source.Count(c=>char.IsLetter(c) &&
            (c>=0xac00 && c<=0xd7a3 || c>=0x600 && c<=0x6ff || c>=0x900 && c<=0x97f))<2)return false;
        if(Regex.Replace(source,@"\s+"," ").Trim().Equals(Regex.Replace(reply,@"\s+"," ").Trim(),StringComparison.OrdinalIgnoreCase))
            return true;
        var foreign=Regex.Matches(reply,pattern).Cast<Match>().Where(m=>m.Value.Any(char.IsLower)).Select(m=>m.Value).ToArray();
        if(foreign.Length<4 || foreign.Length*3<sent.Length)return false;
        var phrases=new HashSet<string>(ProseWindows(sent),StringComparer.OrdinalIgnoreCase);
        return ProseWindows(foreign).Any(phrases.Contains);
    }
    static IEnumerable<string> ProseWindows(string[] words){
        for(int i=0;i<=words.Length-4;i++){
            if((char.IsLower(words[i][0])?1:0)+(char.IsLower(words[i+1][0])?1:0)+
                (char.IsLower(words[i+2][0])?1:0)+(char.IsLower(words[i+3][0])?1:0)<2)continue;
            yield return words[i]+" "+words[i+1]+" "+words[i+2]+" "+words[i+3];
        }
    }
}
