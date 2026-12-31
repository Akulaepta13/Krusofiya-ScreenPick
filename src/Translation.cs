using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    // No preference follows the distribution. An explicit local choice survives a missing package.
    bool? useGoogleTranslation;
    static string TranslationFolder {get{return System.IO.Path.Combine(System.IO.Path.GetDirectoryName(settingsFile),"Translation","ru-en-v1");}}
    LocalTranslator translator=LocalTranslator.Find(TranslationFolder);
    bool UseLocalTranslation {get{return translator!=null && (privateMode || useGoogleTranslation!=true);}}
    bool NeedsTranslationPack {get{return translator==null && (privateMode || useGoogleTranslation==false);}}
    bool translationSetup;
    string TranslationRestriction {
        get{
            if(offline)return Ui.T("Google отключён в настройках приватности.");
            if(localSession)return Ui.T("Google отключён до выхода из ScreenPick.");
            if(localApps.Contains(sourceApp))return Ui.T("Google отключён для этого приложения.");
            return Ui.T("Выбран перевод на этом ПК.");
        }
    }
    void RefreshTranslationChoice(){
        if(closed || closingPanel || showing || frozen==null)return;
        if(translationSetup)ShowTranslationSetup();
        else if(!TranslationPanelBounds.IsEmpty)RefreshTranslationPanel(panelLanguage);
        else if(!string.IsNullOrEmpty(picked) && phraseTranslation==null)RefreshTextActions();
    }
    void ShowTranslationSetup(){
        translationSetup=true;
        translateScreenRequested=false;
        var point=new Point(PanelCenter,PanelArea.Bottom-24);
        if(NeedsTranslationPack){
            var reason=Label(TranslationRestriction+"\n"+(translationDownload!=null?Ui.T("Загружается локальный перевод."):Ui.T("Скачайте языки для перевода без интернета.")));
            reason.MaxWidth=Math.Max(1,PanelArea.Width-60);
            Strip(point,reason,ActionButton(Ui.T("Настроить перевод"),OpenTranslationOptions,true),
                ActionButton(Ui.T("Закрыть"),ClearSelection));
        }else{
            Strip(point,ActionButton(UseLocalTranslation?Ui.T("Перевести на этом ПК"):Ui.T("Перевести через Google"),delegate{
                string language=pendingTranslationLanguage??lang;
                ClearSelection();
                TranslatePage(language);
            },true),ActionButton(Ui.T("Закрыть"),ClearSelection));
        }
    }
    string phraseTranslation;
    void UpdateTranslationHint(){
        string hint=UseLocalTranslation?Ui.T("Перевести экран на этом ПК"):
            NeedsTranslationPack?Ui.T("Настроить перевод на этом ПК"):Ui.T("Перевести экран через Google");
        Btn("translate").ToolTip=hint;
        System.Windows.Automation.AutomationProperties.SetName(Btn("translate"),hint);
    }

    static bool LocalSource(string text,string target){
        return !text.Any(PaddleOcr.HanOrKana) && Regex.IsMatch(Prose(text),target=="ru"?"[a-zA-Z]":"[а-яА-ЯёЁ]");
    }

    static IEnumerable<int> TranslationOrder(List<OcrSelection.Block> blocks,string[] result){
        // Spend the first request on paragraphs before toolbars, retaining the source indices for display.
        return Enumerable.Range(0,blocks.Count).Where(i=>result[i]==null)
            .OrderByDescending(i=>blocks[i].Rows>1 || blocks[i].Text.Length>=55 && blocks[i].Text.Contains(" ") &&
                Prose(blocks[i].Text).Trim().Length>=55);
    }

    async Task TranslateLocal(List<OcrSelection.Block> blocks,string[] result,string language,CancellationToken token){
        var groups=TranslationOrder(blocks,result)
            .GroupBy(i=>TranslationGroupKey(blocks[i],i),StringComparer.Ordinal).ToArray();
        int start=0;
        while(start<groups.Length){
            int end=start,characters=0;
            while(end<groups.Length && end-start<48 && characters<3200)characters+=blocks[groups[end++].First()].Text.Length;
            var input=groups.Skip(start).Take(end-start).Select(g=>blocks[g.First()].Text).ToArray();
            var translations=await translator.Translate(language,input,token);
            token.ThrowIfCancellationRequested();
            bool changed=false;
            for(int i=start;i<end;i++){
                string value=translations[i-start];
                if(!Preserved(input[i-start],value))continue;
                foreach(int index in groups[i])result[index]=value;
                changed=true;
            }
            start=end;
            if(changed)ShowTranslation(blocks,result,language);
        }
    }

    async void TranslatePhrase(){
        CancelTranslation();
        string text=picked;
        int stamp=version,id=requestId;
        var work=new CancellationTokenSource();
        translationWork=work;
        string target=SelectionLanguage(text,lang);
        if(!LocalSource(text,target))target=target=="ru"?"en":"ru";
        var origin=new Point(PanelCenter,PanelArea.Bottom-20);
        Strip(origin,Label(Ui.T("Перевожу на этом ПК…")),ActionButton(Ui.T("Отменить"),ClearSelection));
        try{
            if(!LocalSource(text,target)){
                PhraseNotice(origin,Ui.T("Для локального перевода нужен русский или английский текст"));
                return;
            }
            var answer=await translator.Translate(target,new[]{text},work.Token);
            if(work!=translationWork || !GestureIsCurrent(stamp,id) || text!=picked)return;
            if(!Preserved(text,answer[0])){
                PhraseNotice(origin,Ui.T("Не удалось перевести фразу. Проверьте язык и исходный текст."));
                return;
            }
            phraseTranslation=answer[0];
            ShowPhrase();
        }catch(OperationCanceledException){}
        catch(Exception){
            if(work==translationWork && GestureIsCurrent(stamp,id))
                PhraseNotice(origin,Ui.T("Не удалось перевести на ПК. Проверьте языки в разделе «Поиск и перевод»."));
        }finally{
            if(translationWork==work)translationWork=null;
            work.Dispose();
        }
    }

    void PhraseNotice(Point point,string message){
        if(pickedWords!=null)SelectedTextActions(message);else TextActions(point,message);
    }

    void ShowPhrase(string status=null){
        var area=PanelArea;
        var label=Label(status==null?phraseTranslation:status+Environment.NewLine+phraseTranslation);
        label.MaxWidth=Math.Max(60,Math.Min(640,area.Width-80));
        var body=new ScrollViewer{Content=label,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(50,area.Height*.38)};
        var point=pickedWords!=null && pickedWords.Count>0?SelectionTip(View(pickedWords[0].Bounds),true)
            :new Point(PanelCenter,area.Bottom-20);
        Strip(point,body,ActionButton(Ui.T("Копировать перевод"),CopyText,true),ActionButton(Ui.T("Оригинал"),delegate{
            phraseTranslation=null;
            if(pickedWords!=null)SelectedTextActions();else TextActions(point);
        }),ActionButton(Ui.T("Закрыть"),ClearSelection));
    }

    List<OcrSelection.Block> translatedBlocks;
    // Reuse only the local read when changing target on this frozen monitor.
    sealed class PageRead {
        internal BitmapSource Frame;
        internal Rect Display;
        internal List<OcrWord> Words;
    }
    PageRead translationRead;
    PaddleOcr.PageResults recentScreen;
    System.Windows.Threading.DispatcherTimer screenExpiry;
    void RememberScreen(PaddleOcr.PageResults results){
        if(screenExpiry!=null)screenExpiry.Stop();
        recentScreen=results;
        if(results==null)return;
        if(screenExpiry==null){
            screenExpiry=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(30)};
            screenExpiry.Tick+=delegate{RememberScreen(null);};
        }
        screenExpiry.Start();
    }
    string[] translationReplies,translatedLines;
    string translatedSource,translatedLanguage;
    double translationX,translationY;
    bool showOriginal,translationDetails,translatedLocally;
    bool translationOverflow;
    string pendingTranslationLanguage;
    string translationStatus;
    CancellationTokenSource translationWork;
    bool translationPeek;
    UIElement translationPeekFocus;
    sealed class PlacedTranslation {
        internal Border Card;
        internal Rect Source,Original,Available,Bounds;
        internal string Text;
        internal double Font,CoveredEdge;
        internal TranslationStyle Style;
        internal List<Tuple<int,int,Color>> Colors;
    }
    readonly Dictionary<OcrSelection.Block,PlacedTranslation> translationCards=new Dictionary<OcrSelection.Block,PlacedTranslation>();
    void PeekTranslation(bool peek){
        if(translationPeek==peek)return;
        if(peek && ((translatedLines==null && TranslationPanelBounds.IsEmpty) || closingPanel || closed || showing || PrefsOpen))return;
        translationPeek=peek;
        // Move focus before hiding the search field so the window still receives F11 up.
        ink.Focusable=peek;
        if(peek && host.IsActive){translationPeekFocus=Keyboard.FocusedElement as UIElement;ink.Focus();}
        dock.Visibility=tips.Visibility=peek?Visibility.Hidden:Visibility.Visible;
        SetTranslationPanelPeek(peek);
        if(translatedLines!=null && !closed && !closingPanel && !showing)PaintTranslation(translatedLanguage);
        if(!peek){
            var previous=translationPeekFocus;
            translationPeekFocus=null;
            if(host.IsActive && !closingPanel && !showing &&
                (previous==null || !previous.IsVisible || !previous.IsEnabled || !previous.Focus()))input.Focus();
        }
    }
    void ForgetTranslation(bool keepPanel=false){
        ink.IsHitTestVisible=false;ink.RenderTransform=Transform.Identity;ink.Clip=null;
        if(translatedBlocks!=null && !showing && !closingPanel)Dim(.19);
        ClearTranslationAppearance(keepPanel);
        translationCards.Clear();
        translatedBlocks=null;translationReplies=translatedLines=null;translatedSource=null;
        translationRead=null;
        translationOverflow=false;pendingTranslationLanguage=null;
        phraseTranslation=translationStatus=null;showOriginal=translationDetails=translationSetup=false;
        if(!keepPanel)RemoveTranslationPanel();
        else RemoveTranslationDetails();
        PeekTranslation(false);
    }
    void StopScreenTranslation(){
        translateScreenRequested=false;
        CancelTranslation();
        translationStatus=Ui.T("Перевод остановлен");
        if(translatedLines!=null)PaintTranslation(translatedLanguage);
        else UpdateTranslationPanel(pendingTranslationLanguage??lang,false,false,CanRetryTranslation,translationStatus);
    }
    bool CanRetryTranslation {get{return !NeedsTranslationPack;}}
    void CopyScreenTranslation(){
        if(translatedLines==null || closingPanel)return;
        string text=TranslationDetailsSelection??TranslationText();
        if(string.IsNullOrEmpty(text))return;
        try{
#if BROWSER_TEST
            if(testScreenClipboard!=null)testScreenClipboard(text);else
#elif SCREEN_TEXT_TEST
            if(testClipboard!=null)testClipboard(text);else
#endif
            Clipboard.SetText(text);
        }catch(Exception){
            SetTranslationPanelStatus(Ui.T("Буфер недоступен. Попробуй ещё раз."));
        }
    }
    string translationAddress;
    void CancelTranslation(){
        if(translationWork==null)return;
        var work=translationWork;
        translationWork=null;work.Cancel();
        if(translationAddress==null)return;
        translationAddress=null;++serial;
        if(web!=null && web.Session!=null && !showing){
            web.Visibility=Visibility.Hidden;
            web.Session.Stop();ClearPage(serial);
        }
    }
    static string SelectionLanguage(string text,string language){
        // Only switch the one-off translation. A product name can be longer than the Russian sentence around it.
        string prose=Prose(text);
        if(language=="ru" && Regex.IsMatch(prose,@"[а-яА-ЯёЁ]{2}")){
            if(!NeedsTranslation(text,"ru") ||
               Regex.Matches(prose,@"\b[а-яА-ЯёЁ]+\b").Count>=2 &&
               !Regex.IsMatch(prose,@"\b[a-z]{2,}\b"))return "en";
        }
        if(language=="en" && !Regex.IsMatch(prose,@"[^\u0000-\u007f]") &&
           Regex.IsMatch(prose,@"(?i)\b(?:the|is|and|of|this|that|you|to|with|for|are|in|your|from)\b"))return "ru";
        return language;
    }
    static string TranslationQuery(string phrase){
        // Framework may leave apostrophes unescaped. WebView2 always escapes them in an HTTPS query.
        return Uri.EscapeDataString(phrase).Replace("'","%27");
    }
    static string TranslationUrl(string phrase,string language){
        return "https://translate.google.com/?sl=auto&tl="+language+"&text="+TranslationQuery(phrase)+"&op=translate";
    }
    // A missing leading I must have its own narrow, full-height stroke in the source.
    static bool LeadingStem(BitmapSource frame,OcrWord word){
        var bounds=word.Bounds;
        int x=(int)bounds.Left,y=(int)bounds.Top,h=(int)bounds.Height;
        int w=Math.Min((int)bounds.Width,h);
        if(!CanSampleTranslation(frame) || x<2 || y<0 || h<9 || h>60 || w<7 ||
            x+w>frame.PixelWidth || y+h>frame.PixelHeight)return false;
        var pixels=new int[(w+2)*h];
        frame.CopyPixels(new Int32Rect(x-2,y,w+2,h),pixels,(w+2)*4,0);
        int stem=0;
        for(int i=1;i<w;i++){
            int ink=0;
            for(int j=0;j<h;j++)if(PixelDistance(pixels[j*(w+2)],pixels[j*(w+2)+i])>140)ink++;
            if(ink>=h*.7)stem++;
            else if(stem>0)return stem<=h*.26 && ink<=h*.18;
            else if(i>3)break;
        }
        return false;
    }
    static IList<OcrWord> LatinProse(IList<OcrWord> source,BitmapSource frame=null){
        // The two Windows recognizers sometimes read a whole English word in different scripts.
        // Use the aligned alternative only in running text. Leave manual selection and literals intact.
        var names=new HashSet<string>(source.Select(w=>w.Text),StringComparer.Ordinal);
        var changes=new Dictionary<OcrWord,OcrWord>();
        foreach(var row in OcrSelection.Rows(source)){
            int latin=row.Count(w=>Regex.IsMatch(w.Text,@"^[a-zA-Z]{2,}[,.!?]?$"));
            if(latin<2 || !row.Any(w=>w.PeerText!=null) ||
                row.Any(w=>w.Text.IndexOfAny(new[]{'@','/','\\','`'})>=0) ||
                row.Any(w=>Regex.IsMatch(w.Text,@"[а-яё]{2,}",RegexOptions.IgnoreCase) && w.PeerText==null))continue;
            foreach(var word in row){
                string text=word.Text,peer=word.PeerText;
                if(word.Rotated || word.Agreed || peer==null || !Regex.IsMatch(peer,@"^[A-Za-z]+[,.!?]?$"))continue;
                bool initial=peer.Length==text.Length+1 && Regex.IsMatch(peer,@"^I[A-Z]{1,4}[,.!?]?$") &&
                    text.All(c=>"АВЕКМНОРСТУХ,.!?".Contains(c)) && ScreenText.Match(text,peer.Substring(1))!=null && LeadingStem(frame,word);
                if(!initial && text.Length!=peer.Length)continue;
                bool letters=Regex.IsMatch(text,@"^[АВЕКМНОРСТУХаеорсухкмтнпвгьиЬ'’]+[,.!?]?$") &&
                    char.IsLetter(text[0]) && (char.IsLetter(text.Last())?char.IsLetter(peer.Last()):text.Last()==peer.Last());
                bool stem=text.Contains("I") && text.Replace('I','l')==peer && Regex.IsMatch(peer,@"^[a-z]{3,}[,.!?]?$");
                bool name=text[0]=='0' && peer=="O"+text.Substring(1) && Regex.IsMatch(peer,@"^O[a-z]+[A-Z]") &&
                    names.Contains(peer.TrimEnd('.',',','!','?'));
                if(!initial && !name && (latin<3 || !letters && !stem))continue;
                changes[word]=new OcrWord{Text=peer,Line=word.Line,Bounds=word.Bounds,RasterSpaceBefore=word.RasterSpaceBefore};
            }
        }
        return changes.Count==0?source:source.Select(w=>changes.ContainsKey(w)?changes[w]:w).ToList();
    }
    static IEnumerable<OcrSelection.Block> SeparateLabels(List<OcrSelection.Block> blocks){
        foreach(var block in blocks){
            var row=block.Words;
            if(block.Rows!=1 || row==null || row.Count<2 || !block.Text.Contains("   ") ||
                !Regex.IsMatch(block.Text,@"   [>›»]$") &&
                !blocks.Any(b=>b!=block && Math.Abs(b.Bounds.Top-block.Bounds.Top)<block.RowHeight*.55)){
                yield return block;continue;
            }
            int[] offsets;
            OcrSelection.Join(row,out offsets);
            int start=0;
            for(int i=1;i<=row.Count;i++){
                if(i<row.Count && offsets[i]-offsets[i-1]-row[i-1].Text.Length<3)continue;
                var words=row.GetRange(start,i-start);
                var box=words.Aggregate(Rect.Empty,(r,w)=>Rect.Union(r,w.Bounds));
                yield return new OcrSelection.Block{Text=OcrSelection.Join(words),Bounds=box,RowHeight=box.Height,Rows=1,Words=words};
                start=i;
            }
        }
    }
    static List<OcrSelection.Block> TranslationBlocks(IList<OcrWord> source,string language,out string[] local,bool onDevice=false,
        BitmapSource frame=null,bool includeOriginal=false){
        if(language=="ru")source=LatinProse(source,frame);
        var all=frame!=null?TranslationListBlocks(frame,source):OcrSelection.Blocks(source,(a,b)=>!Technical(a.Text) && !Technical(b.Text),paragraphs:true);
        var separated=SeparateLabels(all).ToList();
        var privateBlocks=PrivateScreenBlocks(separated,frame);
        var kept=new List<OcrSelection.Block>();
        var labels=new List<string>();
        foreach(var block in separated){
            string s=block.Text;
            bool preserve=privateBlocks.Contains(block) || LayoutWordmark(frame,block);
            // A short OCR guess inside a Cyrillic heading can become a false translation.
            if(!preserve && language=="ru" && Regex.IsMatch(s,@"^[a-z]{1,3}[.!?]?$")){
                bool above=false,below=false;
                foreach(var near in all){
                    if(Math.Abs(near.Bounds.Left-block.Bounds.Left)>block.RowHeight ||
                       Math.Abs(near.Bounds.Top-block.Bounds.Top)>2.5*block.RowHeight ||
                       !Regex.IsMatch(near.Text,@"[а-яА-ЯёЁ]{3}"))continue;
                    above|=near.Bounds.Bottom<=block.Bounds.Top;
                    below|=near.Bounds.Top>=block.Bounds.Bottom;
                }
                if(above && below){
                    if(!includeOriginal)continue;
                    preserve=true;
                }
            }
            bool eligible=NeedsTranslation(s,language) && (!onDevice || LocalSource(s,language));
            if(!preserve && !eligible && !includeOriginal)continue;
            kept.Add(block);
            labels.Add(preserve || !eligible?s:null);
        }
        local=labels.ToArray();
        return kept;
    }
    void ShowTranslation(List<OcrSelection.Block> blocks,string[] result,string language){
        bool newBlocks=translatedBlocks!=blocks;
        if(newBlocks){
            translationStyles.Clear();
            if(captions.Ready.Count==0)captions.Pixels=0;
            translationCards.Clear();
            translatedSource=string.Join(Environment.NewLine,blocks.Select(b=>b.Text));
        }else if(translatedLanguage==language && translationReplies!=null && translationReplies.SequenceEqual(result)){
            RefreshTranslationPanel(language);
            return;
        }
        if(veil.Opacity!=0)Dim(0);
        translatedLocally=UseLocalTranslation;
        translatedBlocks=blocks;
        translationReplies=(string[])result.Clone();
        translatedLines=ScreenTerms(blocks,translationReplies,language);
        PaintTranslation(language);
    }
    static readonly Regex translationTag=new Regex(@"\[\[[0-9]{8}\]\]",RegexOptions.CultureInvariant);
    sealed class TranslationPart {
        internal int Block;
        internal string Text,Start,End,Value,Group;
        internal List<Tuple<int,int,Color>> SourceColors,TargetColors;
        internal string Wrapped {get{return Start+" "+Text+" "+End;}}
        internal Dictionary<string,string> Literals;
        internal string Restore(string value){
            if(string.IsNullOrWhiteSpace(value) || Text.Any(char.IsLetter) && !value.Any(char.IsLetter))return null;
            if(Literals.Count>0)value=NormalizeTags(value);
            if(!ValidProtectedTags(Text,value,Literals))return null;
            return translationTag.Replace(value,m=>Literals[m.Value]).Trim();
        }
    }
    static int CountTag(string value,string tag){
        int count=0;
        for(int i=0;(i=value.IndexOf(tag,i,StringComparison.Ordinal))>=0;i+=tag.Length)count++;
        return count;
    }
    static string NormalizeTags(string response){
        return Regex.Replace(response,@"\[\s*\[\s*(?:[0-9]\s*){8}\]\s*\]",m=>Regex.Replace(m.Value,@"\s",""));
    }
    sealed class TranslationBatch {
        internal TranslationPart[] Parts;
        internal string Source="auto";
        internal string Phrase {get{return string.Join("\n",Parts.Select(p=>p.Wrapped));}}
        internal string[] Match(string response,bool single=false){
            // The service can insert spaces into an otherwise unchanged delimiter.
            var value=NormalizeTags(response);
            if(single)return new[]{Parts[0].Restore(value)};
            var result=new string[Parts.Length];
            for(int i=0;i<Parts.Length;i++){
                var part=Parts[i];
                if(CountTag(value,part.Start)!=1 || CountTag(value,part.End)!=1)continue;
                int first=value.IndexOf(part.Start,StringComparison.Ordinal)+part.Start.Length;
                int last=value.IndexOf(part.End,StringComparison.Ordinal);
                if(last>first)result[i]=part.Restore(value.Substring(first,last-first));
            }
            return result;
        }
    }
    static bool FitsTranslation(string text){
        return text.Length<=4500 && TranslationQuery(text).Length<=12000;
    }
    static IEnumerable<string> TranslationChunks(string text,int reserve){
        string margin=new string(' ',reserve*3);
        if(FitsTranslation(text+margin)){yield return text;yield break;}
        var elements=StringInfo.ParseCombiningCharacters(text);
        int start=0;
        while(start<elements.Length){
            int low=start+1,high=Math.Min(start+4500,elements.Length),end=start;
            while(low<=high){
                int mid=(low+high)/2;
                int stop=mid==elements.Length?text.Length:elements[mid];
                if(FitsTranslation(text.Substring(elements[start],stop-elements[start])+margin)){end=mid;low=mid+1;}
                else high=mid-1;
            }
            // One exceptionally long grapheme cannot fit the request. Leave this block as original.
            if(end==start)yield break;
            if(end<elements.Length){
                int offset=elements[end],breakAt=offset;
                while(breakAt>elements[start]+(offset-elements[start])/2 && !BreakAfter(text[breakAt-1]))breakAt--;
                if(BreakAfter(text[breakAt-1])){
                    int index=Array.BinarySearch(elements,start,end-start,breakAt);
                    if(index>start)end=index;
                }
                int opening=text.LastIndexOf("[[",elements[end]-1,StringComparison.Ordinal);
                int closing=text.LastIndexOf("]]",elements[end]-1,StringComparison.Ordinal);
                if(opening>elements[start] && opening>closing){
                    int index=Array.BinarySearch(elements,start,end-start,opening);
                    if(index>start)end=index;
                }
            }
            int next=end==elements.Length?text.Length:elements[end];
            yield return text.Substring(elements[start],next-elements[start]);
            start=end;
        }
    }
    static List<TranslationBatch> TranslationBatches(List<OcrSelection.Block> blocks,string[] local,bool retry=false){
        // The visible source can contain marker-like text. Mask it just like other literal data.
        int id=10000000+(Guid.NewGuid().GetHashCode()&0x3ffffff);
        Func<string> marker=()=>"[["+(++id).ToString(CultureInfo.InvariantCulture)+"]]";
        var parts=new List<TranslationPart>();
        var unique=new HashSet<string>(StringComparer.Ordinal);
        foreach(int i in TranslationOrder(blocks,local)){
            if(!unique.Add(TranslationGroupKey(blocks[i],i)))continue;
            var literals=new Dictionary<string,string>(StringComparer.Ordinal);
            string masked=ProjectTranslation(blocks[i].Text,value=>marker(),literals);
            var chunks=TranslationChunks(masked,26).ToArray();
            if(chunks.Sum(chunk=>chunk.Length)!=masked.Length)continue;
            string group=TranslationSource(masked);
            foreach(var chunk in chunks)parts.Add(TranslationPiece(i,chunk,literals,group));
        }
        return PackTranslation(parts,retry?16:int.MaxValue);
    }
    static bool BreakAfter(char c){return char.IsWhiteSpace(c) || "。！？，；।".IndexOf(c)>=0;}
    static TranslationPart TranslationPiece(int block,string text,Dictionary<string,string> literals,string group){
        return new TranslationPart{Block=block,Text=text.Trim(),Group=group,
            Literals=literals.Where(p=>text.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal)};
    }
    static List<TranslationBatch> PackTranslation(IEnumerable<TranslationPart> parts,int maxParts){
        // Keep envelopes in a separate range from masked literals, including on a second pass.
        int id=80000000+(Guid.NewGuid().GetHashCode()&0xffffff);
        Func<string> marker=()=>"[["+(++id).ToString(CultureInfo.InvariantCulture)+"]]";
        var batches=new List<TranslationBatch>();
        var group=new List<TranslationPart>();
        int characters=0,encoded=0;
        foreach(var part in parts.GroupBy(p=>p.Group).SelectMany(g=>g)){
            part.Start=marker();part.End=marker();
            string wrapped=part.Wrapped;
            int bytes=TranslationQuery(wrapped).Length;
            // Count each newline as one character and three URL characters.
            if(group.Count>0 && (group[0].Group!=part.Group || characters+1+wrapped.Length>4500 ||
                encoded+3+bytes>12000 || group.Count>=maxParts)){
                batches.Add(new TranslationBatch{Parts=group.ToArray()});group.Clear();
                characters=encoded=0;
            }
            characters+=wrapped.Length+(group.Count==0?0:1);
            encoded+=bytes+(group.Count==0?0:3);
            group.Add(part);
        }
        if(group.Count>0)batches.Add(new TranslationBatch{Parts=group.ToArray()});
        return batches;
    }
    static IEnumerable<TranslationPart> SplitMissing(TranslationPart part){
        // Split masked prose only. Keep sentence boundaries where possible and never cut a token.
        var text=part.Text;
        int start=0;
        // A translator can move a year past a product name. Retry separate clauses
        // instead of trusting a reply whose protected markers changed order.
        if(part.Literals.Count>=2 && part.Literals.Count<=6 && text.Any(PaddleOcr.HanOrKana)){
            var separators="。！？；，,;".ToCharArray();
            Match previous=null;
            foreach(Match tag in translationTag.Matches(text)){
                if(previous!=null){
                    int after=previous.Index+previous.Length;
                    int cut=text.IndexOfAny(separators,after,tag.Index-after)+1;
                    if(cut==0 && tag.Index-after>=3 && text.Substring(after,tag.Index-after).Any(PaddleOcr.HanOrKana) &&
                        text.Substring(tag.Index+tag.Length).Any(PaddleOcr.HanOrKana))
                        cut=text[after]=='年' && part.Literals[previous.Value].All(char.IsDigit)?after+1:tag.Index;
                    if(cut>start && text.Substring(start,cut-start).Any(PaddleOcr.HanOrKana)){
                        yield return TranslationPiece(part.Block,text.Substring(start,cut-start),part.Literals,part.Group);
                        start=cut;
                    }
                }
                previous=tag;
            }
        }
        while(text.Length-start>160){
            int end=Math.Min(start+320,text.Length-32);
            int target=start+Math.Min(320,(text.Length-start)/2);
            int split=text.LastIndexOf(' ',target,target-start+1);
            for(int i=end;i>start+60;i--){
                if(text[i]==' ' && ".!?".IndexOf(text[i-1])>=0 || "。！？；।".IndexOf(text[i-1])>=0){split=i;break;}
                if(split<=start+32 && text[i-1]=='，')split=i;
            }
            if(split<=start+32)break;
            yield return TranslationPiece(part.Block,text.Substring(start,split-start),part.Literals,part.Group);
            start=text[split]==' '?split+1:split;
        }
        yield return start==0?part:TranslationPiece(part.Block,text.Substring(start),part.Literals,part.Group);
    }
    static string TranslationScript(string phrase,string language){
        return @"(()=>{const u=new URL(location.href),q=u.searchParams;
            if(u.origin!=='https://translate.google.com'||u.pathname!=='/'||q.get('sl')!=='auto'||q.get('op')!=='translate'||
               q.get('text')!==decodeURIComponent('"+TranslationQuery(phrase)+@"')||q.get('tl')!=='"+language+@"')return '';
            const selector='span[lang="+language+@"][jsname=jqKxS]';
            const output=Array.from(document.querySelectorAll(selector)).filter(n=>n.getClientRects().length&&
                getComputedStyle(n).visibility==='visible'&&!n.parentElement.closest(selector)&&!n.closest('[aria-busy=true]'));
            return encodeURIComponent(output.map(n=>n.innerText).filter(Boolean).join(' '));})()";
    }
    static async Task<T> WaitTranslation<T>(Task<T> task,Task deadline,CancellationToken token){
        if(await Task.WhenAny(task,deadline)==task)return await task;
        token.ThrowIfCancellationRequested();
        throw new TimeoutException();
    }
    async Task<string[]> ReceiveTranslation(BrowserSession core,TranslationBatch batch,string language,Task deadline,CancellationToken token,bool single=false){
        if(deadline.IsCompleted)throw new TimeoutException();
        string phrase=single?batch.Parts[0].Text:batch.Phrase;
        translationAddress=TranslationUrl(phrase,language);
        if(!await WaitTranslation(core.NavigateTranslation(translationAddress),deadline,token))return null;
        return await ReadTranslation(core,batch,TranslationScript(phrase,language),deadline,token,single);
    }
    static async Task<string[]> ReadTranslation(BrowserSession core,TranslationBatch batch,string script,Task deadline,CancellationToken token,bool single){
        string previous=null;
        string[] verified=null;
        int stable=0;
        try{
            while(!deadline.IsCompleted){
                await Task.Delay(80,token);
                var raw=await WaitTranslation(core.ExecuteScriptAsync(script),deadline,token);
                if(raw==null || raw.Length<=2 || raw.Length>240000 || raw[0]!='"' || raw[raw.Length-1]!='"'){
                    previous=null;verified=null;stable=0;continue;
                }
                string value=Uri.UnescapeDataString(raw.Substring(1,raw.Length-2));
                if(previous==value){
                    stable++;
                    if(stable==1)verified=batch.Match(value,single);
                    if((!single || stable>=2) && verified.All(part=>part!=null))return verified;
                    // A stable partial reply can contain a mangled delimiter. Keep the verified pairs.
                    if(stable>=8)return verified;
                }else{verified=null;stable=0;}
                previous=value;
            }
        }catch(TimeoutException){}
        return verified;
    }
    static List<OcrWord> CheckPercentages(BitmapSource frame,List<OcrWord> words,CancellationToken token){
        var result=words;
        int checks=0;
        for(int i=0;i<words.Count && checks<3;i++){
            var w=words[i];
            if(w.PeerText==null || !w.Text.Any(char.IsDigit) || w.Rotated ||
                !LocalOcr.Percent.IsMatch(w.PeerText) ||
                !Regex.IsMatch(w.Text,@"^[\d.,/]+$"))continue;
            // Require a second independent reading of the same pixels. A slash can be a real ratio.
            checks++;
            var read=PaddleOcr.ReadLine(frame,w.Bounds,token);
            if(read==null || read.Text!=w.PeerText || read.Glyphs.Any(g=>g.Confidence<.94f))continue;
            if(result==words)result=new List<OcrWord>(words);
            result[i]=new OcrWord{Text=read.Text,Bounds=w.Bounds,Line=w.Line};
        }
        return result;
    }
    // Immutable across worker reads. Only the last online page survives a capture in this UI process.
    Dictionary<string,SavedTranslation> recentTranslations;
    string recentLanguage;
    static bool OverlapDetection(BitmapSource frame){
        // Leave headroom for Windows OCR, the panel and the time-limited word checks.
        return MinWorkers>4 && (long)frame.PixelWidth*frame.PixelHeight<LocalOcr.SequentialFramePixels;
    }
    static async Task<Tuple<List<OcrSelection.Block>,string[],List<TranslationBatch>>> PrepareTranslation(
        BitmapSource frame,List<OcrWord> source,string language,CancellationToken token,bool onDevice=false,
        Dictionary<string,SavedTranslation> recent=null,bool includeOriginal=false,CaptionBatch samples=null,Rect display=default(Rect),
        PageRead page=null,PaddleOcr.PageResults previous=null,PaddleOcr.PageResults results=null,
        Task<List<OcrWord>> pendingWords=null){
        token.ThrowIfCancellationRequested();
        string[] local;
        var confirmed=page==null?null:page.Words;
        if(confirmed==null){
            bool detect=!onDevice && display.Width>0;
            var mapping=detect && OverlapDetection(frame)?
                Task.Run(()=>PaddleOcr.MapScreen(frame,display,token),token):null;
            if(pendingWords!=null){
                try{source=await pendingWords.ConfigureAwait(false);}
                catch(OperationCanceledException){throw;}
                catch(Exception){source=new List<OcrWord>();}
                token.ThrowIfCancellationRequested();
            }
            bool overlap=mapping!=null && previous==null;
            var checks=overlap?Task.Run(()=>OcrSelection.PrepareScreenTranslation(frame,source,token),token):
                OcrSelection.PrepareScreenTranslation(frame,source,token);
            var map=mapping==null?null:await mapping.ConfigureAwait(false);
            using(var prepared=overlap && !checks.IsCompleted?PaddleOcr.PrepareMain(map,source,token):null){
                confirmed=CheckPercentages(frame,await checks.ConfigureAwait(false),token);
                if(detect && mapping==null)map=PaddleOcr.MapScreen(frame,display,token);
                if(map!=null)confirmed=PaddleOcr.ScreenWords(frame,display,confirmed,token,previous,results,map,prepared);
            }
            token.ThrowIfCancellationRequested();
            if(page!=null)page.Words=confirmed;
        }
        var retained=TranslationBlocks(confirmed,language,out local,onDevice,frame,includeOriginal);
        if(!onDevice && recent!=null){
            for(int i=0;i<retained.Count;i++){
                SavedTranslation saved;
                if(local[i]==null && !ContextDependentTranslation(retained[i]) &&
                    recent.TryGetValue(retained[i].Text,out saved) && CanReuseTranslation(retained[i].Text,saved.Text))local[i]=saved.Text;
            }
        }
        token.ThrowIfCancellationRequested();
        if(samples!=null)samples.Prepare(frame,display,retained,local,token);
        return Tuple.Create(retained,local,onDevice?null:TranslationBatches(retained,local));
    }
#if BROWSER_TEST
    Func<string,string,CancellationToken,GoogleReply> testScreenDirect;
    Func<string,string,CancellationToken,Task<string>> testScreenWeb;
    Action<string> testScreenClipboard;
#endif
    async void TranslatePage(string language,bool retry=false,bool changeTarget=false,Task<List<OcrWord>> pendingWords=null){
        bool onDevice=UseLocalTranslation;
        if(closed || closingPanel || pending || showing || frozen==null)return;
        if(NeedsTranslationPack){
            pendingTranslationLanguage=language;
            ShowTranslationSetup();
            return;
        }
        if(words.Count==0 && pendingWords==null && (onDevice || recognition==null || !recognition.IsCompleted)){
            CancelTranslation();ForgetTranslation(true);
            pendingTranslationLanguage=language;
            translateScreenRequested=true;
            ShowWords();
            return;
        }
        var display=PanelPixels;
        var page=onDevice?null:translationRead;
        if(!onDevice && (page==null || page.Frame!=frozen || page.Display!=display || !changeTarget && !retry))
            page=new PageRead{Frame=frozen,Display=display};
        // Retain successful blocks only for an explicit retry on the still-open frame.
        var previousBlocks=retry && translatedLanguage==language && translatedLocally==onDevice?translatedBlocks:null;
        var previousLines=previousBlocks==null?null:(string[])translationReplies.Clone();
        var priorColors=previousBlocks==null?null:translatedAccents.ToArray();
        var priorCaptions=previousBlocks==null?null:captions;
        CancelTranslation();ForgetTranslation(true);ink.Children.Clear();
        if(priorCaptions!=null)captions=priorCaptions;
        translateScreenRequested=false;
        pendingTranslationLanguage=language;
        if(priorColors!=null)foreach(var pair in priorColors)translatedAccents.Add(pair.Key,pair.Value);
        int stamp=version;
        int id=serial;
        var work=new CancellationTokenSource();
        translationWork=work;
        var token=work.Token;
        Func<bool> current=()=>translationWork==work && id==serial && stamp==version && !token.IsCancellationRequested &&
            (onDevice || !privateMode) && !closingPanel && !closed && !pending && !showing;
        var source=previousBlocks==null && (page==null || page.Words==null)?PanelWords().ToList():null;var frame=frozen;
        List<OcrSelection.Block> lines=null;
        string[] resultLines=null;
        Dictionary<string,SavedTranslation> verified=null;
        try{
            var recent=language==recentLanguage && !onDevice?recentTranslations:null;
            if(onDevice)RememberScreen(null);
            var previous=recentScreen;
            var results=page!=null && page.Words==null && previousBlocks==null?new PaddleOcr.PageResults():null;
            CaptionBatch samples=null;
            if(previousBlocks==null && !SystemParameters.HighContrast){
                samples=captions;
                captions=new CaptionBatch();
            }
            var preparing=previousBlocks==null?
                Task.Run(()=>PrepareTranslation(frame,source,language,token,onDevice,recent,true,samples,display,page,previous,results,pendingWords),token):
                Task.Run(()=>Tuple.Create(previousBlocks,previousLines,onDevice?null:TranslationBatches(previousBlocks,previousLines,true)),token);
            if(previousLines!=null)ShowTranslation(previousBlocks,previousLines,language);
            else RefreshTranslationPanel(language);
            var plan=await preparing;
            if(!current())return;
            if(results!=null)RememberScreen(results.Count==0?null:results);
            translationRead=page;
            if(samples!=null)captions=samples;
            lines=plan.Item1;
            resultLines=plan.Item2;
            var batches=plan.Item3;
            if(lines.Count==0){
                translationStatus=Ui.T("Нет строк для перевода");
                return;
            }
            if(onDevice){
                MarkTranslationStarted();
                await TranslateLocal(lines,resultLines,language,token);
                if(current() && resultLines.All(line=>line==null))translationStatus=Ui.T("Проверьте текст. Поддерживаются русский и английский");
                return;
            }
            if(recent!=null){
                if(batches.Count>0)verified=new Dictionary<string,SavedTranslation>(StringComparer.Ordinal);
                for(int i=0;i<lines.Count;i++){
                    SavedTranslation saved;
                    var block=lines[i];
                    if(!recent.TryGetValue(block.Text,out saved) || saved.Text!=resultLines[i])continue;
                    if(verified!=null)verified[block.Text]=saved;
                    if(saved.Target!=null && !translatedAccents.ContainsKey(block)){
                        var now=SourceAccents(frame,block);
                        if(now!=null && saved.Source.All(now.Contains))translatedAccents[block]=saved.Target;
                    }
                }
            }
            if(batches.Count==0){
                if(resultLines.Any(line=>line==null))translationStatus=Ui.T("Фрагмент слишком длинный для перевода");
                else if(resultLines.SequenceEqual(lines.Select(block=>block.Text)))translationStatus=Ui.T("Нет строк для перевода");
                return;
            }
            if(verified==null)verified=new Dictionary<string,SavedTranslation>(StringComparer.Ordinal);
            if(resultLines.Any(line=>line!=null))ShowTranslation(lines,resultLines,language);
            MarkTranslationStarted();
            id=++serial;
            var limit=Task.Delay(10000,token);
            bool direct=directGoogle;
            BrowserSession core=null;
            BrowserHost view=null;
            var copies=Enumerable.Range(0,lines.Count).Where(i=>resultLines[i]==null)
                .ToLookup(i=>TranslationGroupKey(lines[i],i),StringComparer.Ordinal);
            var parts=batches.SelectMany(b=>b.Parts).ToList();
            var acceptedColors=new Dictionary<TranslationPart,SavedTranslation>();
            int extra=3;
            // First cover the screen, then regroup damaged replies, finally isolate remaining pairs.
            for(int pass=0;pass<3;pass++){
                var byBlock=parts.ToLookup(p=>p.Block);
                var missing=new HashSet<TranslationPart>();
                for(int batchIndex=0;batchIndex<batches.Count;batchIndex++){
                    if(!current() || core!=null && view!=web)return;
                    if(limit.IsCompleted){translationStatus=Ui.T("Истекло время ожидания");return;}
                    if(pass>0){if(extra<=0)break;extra--;}
                    var batch=batches[batchIndex];
                    bool single=pass>0 && batch.Parts.Length==1;
                    Task deadline=batchIndex+1==batches.Count?limit:Task.WhenAny(limit,Task.Delay(4800,token));
                    string[] result=null;
                    bool fromDirect=false;
                    if(direct){
                        using(var post=CancellationTokenSource.CreateLinkedTokenSource(token)){
                            var cancel=post.Token;
                            try{
                                result=await WaitTranslation(Task.Run(()=>DirectTranslation(batch,language,frame,lines,pass==0,cancel
#if BROWSER_TEST
                                    ,testScreenDirect
#endif
                                    ),cancel),
                                    Task.WhenAny(deadline,Task.Delay(4200,cancel)),token);
                            }catch(TimeoutException){post.Cancel();}
                            catch(GoogleUnavailable){translationStatus=Ui.T("Google отклонил запрос. Повторите позже");return;}
                        }
                        if(!current())return;
                        if(result!=null)fromDirect=true;
                        else{
                            direct=false;
                            if(extra<=0){translationStatus=Ui.T("Google не вернул перевод");continue;}
                            extra--;
                        }
                    }
                    if(!direct){
#if BROWSER_TEST
                        if(testScreenWeb!=null){
                            string reply=await testScreenWeb(single?batch.Parts[0].Text:batch.Phrase,language,token);
                            if(!current())return;
                            result=reply==null?null:batch.Match(reply,single);
                        }else
#endif
                        {
                            if(core==null){
                                priming=homeReady=false;primeNav=0;
                                translationAddress=TranslationUrl(batch.Phrase,language);
                                core=await WaitTranslation(Engine(),Task.WhenAny(limit,Task.Delay(8000,token)),token);
                                if(!current())return;
                                view=web;StageWeb();core.IsMuted=true;
                            }
                            try{result=await ReceiveTranslation(core,batch,language,deadline,token,single);}
                            catch(TimeoutException){translationStatus=Ui.T("Google не ответил вовремя");result=null;}
                            if(!current() || view!=web)return;
                        }
                    }
                    if(result==null){
                        if(translationStatus==null)translationStatus=Ui.T("Google не вернул перевод");
                        if(!single)missing.UnionWith(batch.Parts);
                        continue;
                    }
                    for(int i=0;i<result.Length;i++){
                        var part=batch.Parts[i];
                        part.Value=result[i];
                        if(part.Value!=null){
                            string sourceText=part.Restore(part.Text);
                            if(sourceText==null || UntranslatedProse(part,language) || !Preserved(sourceText,part.Value))part.Value=null;
                        }
                        if(part.Value!=null){
                            if(fromDirect && part.TargetColors!=null)acceptedColors[part]=new SavedTranslation{
                                Source=part.SourceColors,Target=part.TargetColors};
                            continue;
                        }
                        translationStatus=Ui.T("Google вернул неполные фрагменты");
                        if(!single)missing.Add(part);
                    }
                    bool changed=false;
                    foreach(int block in batch.Parts.Select(p=>p.Block).Distinct()){
                        if(byBlock[block].Any(p=>p.Value==null))continue;
                        string value=string.Join(" ",byBlock[block].Select(p=>p.Value));
                        string text=lines[block].Text;
                        if(!Preserved(text,value))continue;
                        foreach(int index in copies[TranslationGroupKey(lines[block],block)])resultLines[index]=value;
                        SavedTranslation colors;
                        if(acceptedColors.TryGetValue(byBlock[block].First(),out colors))translatedAccents[lines[block]]=colors.Target;
                        if(verified.Count<192 && !ContextDependentTranslation(lines[block]) && CanReuseTranslation(text,value))verified[text]=new SavedTranslation{
                            Text=value,Source=colors==null?null:colors.Source,Target=colors==null?null:colors.Target};
                        changed=true;
                    }
                    if(changed)ShowTranslation(lines,resultLines,language);
                }
                if(extra<=0 || missing.Count==0 || limit.IsCompleted)break;
                if(pass==0){
                    // Keep successful pieces in source order, even inside a multi-request paragraph.
                    var split=missing.ToDictionary(p=>p,p=>SplitMissing(p).ToArray());
                    parts=parts.SelectMany(p=>missing.Contains(p)?split[p]:new[]{p}).ToList();
                    missing=new HashSet<TranslationPart>(split.Values.SelectMany(group=>group));
                }
                batches=PackTranslation(parts.Where(missing.Contains),pass==0?6:1).Take(extra).ToList();
            }
        }catch(OperationCanceledException){}
        catch(Exception){
            if(current()){
                translationStatus=onDevice?Ui.T("Локальный перевод не завершён"):Ui.T("Не удалось запустить перевод");
                if(!onDevice && boot!=null && (boot.IsFaulted || !boot.IsCompleted))Reset();
            }
        }
        finally{
            if(translationWork==work){
                bool apply=current();
                CancelTranslation();
                if(apply && lines!=null && lines.Count>0){
                    if(verified!=null){recentLanguage=language;recentTranslations=verified.Count==0?null:verified;}
                    if(resultLines.All(line=>line!=null) && resultLines.Where((line,i)=>line!=lines[i].Text).Any())translationStatus=null;
                    ShowTranslation(lines,resultLines,language);
                }
                else if(apply)RefreshTranslationPanel(language);
            }
            work.Dispose();
        }
    }
    void MoveTranslation(){
        double x=panX-translationX,y=panY-translationY;
        var area=PanelArea;area.Offset(-x,-y);
        Geometry clip=new RectangleGeometry(area);
        foreach(var control in TranslationControls()){
            var reserved=control;
            reserved.Offset(-x,-y);
            double radius=reserved.Height*.5;
            clip=new CombinedGeometry(GeometryCombineMode.Exclude,clip,new RectangleGeometry(reserved,radius,radius));
        }
        ink.Clip=clip;
        ink.RenderTransform=x==0 && y==0?Transform.Identity:new TranslateTransform(x,y);
    }
    string TranslationText(){
        return showOriginal?translatedSource:string.Join(Environment.NewLine,translatedBlocks.Select((block,i)=>translatedLines[i]??block.Text));
    }
    static bool Cover(Rect a,Rect b){
        return a.Left<b.Right && a.Right>b.Left && a.Top<b.Bottom && a.Bottom>b.Top;
    }
    TextBlock TranslationLine(string text,double font,TranslationStyle style){
        var line=new TextBlock{FontFamily=style.Family??host.FontFamily,FontSize=font,Foreground=style.Ink,
            FontWeight=style.Bold?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center};
        if(style.Accents==null)line.Text=text;
        else{
            System.Windows.Automation.AutomationProperties.SetName(line,text);
            int start=0;
            foreach(var accent in style.Accents){
                if(accent.Key<start)continue;
                if(start<accent.Key)line.Inlines.Add(new System.Windows.Documents.Run(text.Substring(start,accent.Key-start)));
                int length=accent.Value.Item1;
                line.Inlines.Add(new System.Windows.Documents.Run(text.Substring(accent.Key,length)){Foreground=accent.Value.Item2});
                start=accent.Key+length;
            }
            if(start<text.Length)line.Inlines.Add(new System.Windows.Documents.Run(text.Substring(start)));
        }
        TextOptions.SetTextFormattingMode(line,TextOptions.GetTextFormattingMode(host));
        return line;
    }
    Border TranslationCard(Rect source,Rect panel,IList<Rect> obstacles,string text,double font,bool prose,bool list,TranslationStyle style,out Rect frame,double coveredEdge=0){
        frame=Rect.Empty;
        if(source.IsEmpty || source.Width<1 || source.Height<1 || obstacles.Any(r=>Cover(r,source)))return null;
        double left=panel.Left,right=panel.Right;
        foreach(var other in obstacles){
            if(other.Top>=source.Bottom || other.Bottom<=source.Top)continue;
            if(other.Right<=source.Left)left=Math.Max(left,Math.Min(source.Left,other.Right+1));
            if(other.Left>=source.Right){
                // Preserve the gutter before the next control, including its rounded edge.
                double gap=other.Left-source.Right;
                double inset=prose?1:Math.Max(1,Math.Min(2*font,gap*.35));
                right=Math.Min(right,Math.Max(source.Right,other.Left-inset));
            }
        }
        if(list && source.Height<font*1.3 && text.All(char.IsLetter)){
            left=Math.Max(left,source.Left-2);
            prose=false;
        }
        bool single=!prose && style.Flat && !style.HighContrast && right-source.Right<font*4 &&
            text.Length<=24 && text.All(char.IsLetter);
        double pad=single?2:4;
        double available=right-left;
        if(available<2*pad+1)return null;
        var line=TranslationLine(text,font,style);
        bool tinted=!prose && style.Flat && !style.HighContrast &&
            Chroma(((SolidColorBrush)style.Paper).Color)>75;
        bool button=tinted && source.Width>4*font;
        bool compactLabel=!prose && panel.Width<=source.Width+4*font && panel.Height<=4*font &&
            Math.Abs(source.Top+source.Bottom-panel.Top-panel.Bottom)<font;
        bool centered=Math.Abs(source.Left+source.Right-panel.Left-panel.Right)<font;
        bool buttonRow=button && centered && panel.Height<=4*font;
        if(button || !prose && centered && (compactLabel || source.Width>font*6 || tinted && panel.Height<=4*font))
            line.TextAlignment=TextAlignment.Center;
        double leading=list && source.Height<font*1.4?1.15:1.2;
        if(list){
            line.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            line.LineHeight=font*leading;
        }
        double width=Math.Min(available,source.Width+2*pad);
        if(!prose){
            // Measure the full label before wrapping. A two-line measurement can return a tiny first word.
            line.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double room=line.TextAlignment==TextAlignment.Center?available:Math.Min(available,right-source.Left+pad);
            double wanted=Math.Min(Math.Max(source.Width*2.5,280),line.DesiredSize.Width+1);
            // Borrow a small amount of clear space rather than splitting a short label.
            if(single && !button && wanted+2*pad>room)room=Math.Min(available,room+2.5*font);
            // Fit a coloured label around its original centre. Avoid painting over neighbouring controls.
            double fit=button && !buttonRow?source.Width:room-2*pad;
            if(wanted>fit && fit>0 && (button || compactLabel || fit>=wanted*.78 && (single || room<panel.Width*.45))){
                line.FontSize=Math.Max(Math.Min(font,10.5),Math.Floor(2*font*fit/wanted)*.5);
                line.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                if(button && !buttonRow && line.DesiredSize.Width>source.Width*1.12)return null;
                wanted=line.DesiredSize.Width+.5;
                if(!button && !style.HighContrast && wanted+2*pad>room && wanted<=available){
                    pad=1;
                    room=Math.Min(available,room+font*.25);
                }
            }
            width=Math.Min(room,Math.Max(source.Width,wanted)+2*pad);
            if(width<2*pad+1)return null;
        }
        double anchorX=line.TextAlignment==TextAlignment.Center?(source.Left+source.Right-width)*.5:source.Left-pad;
        double x=Math.Max(Math.Max(left,source.Right-width),Math.Min(anchorX,right-width));
        width=Math.Min(width,right-x);
        line.Measure(new Size(width-2*pad,double.PositiveInfinity));
        bool dense=style.Flat && !style.HighContrast && !list && (font<=14 || source.Height<=14 && source.Width>=12*font) &&
            (prose || source.Width>=font*6 || width<=source.Width+2*font || right-x-width>=font);
        double above=panel.Top,below=panel.Bottom;
        foreach(var other in obstacles){
            if(other.Left>=x+width || other.Right<=x)continue;
            if(other.Bottom<=source.Top)above=Math.Max(above,Math.Min(source.Top,other.Bottom+(dense?0.25:1)));
            if(other.Top>=source.Bottom)below=Math.Min(below,Math.Max(source.Bottom,other.Top-1));
        }
        if(prose){
            // Use spare leading for a wrapped line without widening into another column.
            above=Math.Max(above,source.Top-font*1.25);
            below=Math.Min(below,source.Bottom+font*(list?1.75:1.25));
        }
        if(coveredEdge>0)above=source.Top+coveredEdge;
        if(coveredEdge<0)below=source.Bottom+coveredEdge;
        double space=below-above;
        double extra=list?1:4;
        while(line.FontSize>12 && (line.DesiredSize.Height+extra>space || !prose && line.DesiredSize.Height>source.Height*2)){
            line.FontSize=Math.Max(12,Math.Floor(line.FontSize*.92));
            if(list)line.LineHeight=line.FontSize*leading;
            line.Measure(new Size(width-2*pad,double.PositiveInfinity));
        }
        if(line.DesiredSize.Height>space && dense && space>=10.5*1.1){
            // Keep at least 12 source pixels at normal zoom, even on compact rows.
            pad=1;
            TextOptions.SetTextFormattingMode(line,TextFormattingMode.Ideal);
            line.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;
            line.FontSize=Math.Max(10.5,Math.Min(line.FontSize,12*ScaleY));
            line.LineHeight=line.FontSize*1.1;
            line.Measure(new Size(width-2*pad,double.PositiveInfinity));
        }
        if(line.DesiredSize.Height>space)return null;
        double height=Math.Min(space,Math.Max(source.Height-Math.Abs(coveredEdge),line.DesiredSize.Height)+extra);
        double top=list?source.Top-1:source.Top+(source.Height-height)/2;
        double y=Math.Max(above,Math.Min(top,below-height));
        // The ink layer clips the toolbar itself. Erase the exposed part of the old heading beside it.
        double eraseTop=Math.Max(0,y-source.Top),eraseBottom=Math.Max(0,-coveredEdge);
        frame=new Rect(x,y-eraseTop,width,Math.Min(height,below-y)+eraseTop+eraseBottom);
        return new Border{ToolTip=text,Background=style.Paper,Child=line,Padding=new Thickness(pad,eraseTop,pad,eraseBottom),
            Width=frame.Width,Height=frame.Height,CornerRadius=new CornerRadius(style.Flat?0:4)};
    }
    IEnumerable<Rect> TranslationControls(){
        if(translationPeek)yield break;
        var lower=TranslationPanelBounds;
        if(!lower.IsEmpty)yield return lower;
        if(dock.ActualWidth>0 && dock.ActualHeight>0)
            yield return new Rect(dock.TranslatePoint(new Point(),host),dock.RenderSize);
    }
    Rect RefreshTranslationPanel(string language){
        bool hasResult=translatedLines!=null && translatedLines.Any(line=>line!=null);
        bool busy=translationWork!=null || translateScreenRequested;
        bool missing=translatedLines==null || translatedLines.Any(line=>line==null);
        string status=busy?null:translationStatus;
        if(!busy && missing && status==null)status=hasResult?Ui.T("Часть текста осталась без перевода"):Ui.T("Перевод недоступен");
        var bounds=UpdateTranslationPanel(language,busy,hasResult,!busy && missing && CanRetryTranslation,status);
        SetTranslationPanelOverflow(translationOverflow);
        return bounds;
    }
    void PaintTranslation(string language){
        translationX=panX;translationY=panY;
        translatedLanguage=language;
        ink.IsHitTestVisible=translatedLines!=null && !showOriginal && (!translationDetails || translationPeek);
        var area=PanelArea;
        RefreshTranslationPanel(language);
        MoveTranslation();
        if(translatedLines==null){ink.Children.Clear();return;}
        if(translationDetails && !translationPeek){
            ink.Children.Clear();
            string text=showOriginal?translatedSource:string.Join(Environment.NewLine+Environment.NewLine,
                translatedBlocks.Select((block,i)=>translatedLines[i]==null || translatedLines[i]==block.Text?
                    block.Text:block.Text+Environment.NewLine+translatedLines[i]));
            PlaceTranslationDetails(area,text);
            return;
        }
        if(!translationDetails)RemoveTranslationDetails();
        if(showOriginal){ink.Children.Clear();return;}
        int ready=translatedLines.Count(line=>line!=null),total=translatedLines.Length;
        int inline=0;
        var cards=new HashSet<Border>();
        var avoid=TranslationControls().ToList();
        int controls=avoid.Count;
        var wordsHere=PanelWords();
        var original=wordsHere.Select(word=>View(word.Bounds)).ToArray();
        var blocks=translatedBlocks.Select(block=>View(block.Bounds)).ToArray();
        // Detector margins can overlap on a single baseline. Share that margin for
        // layout only, otherwise each half of the line prevents painting the other.
        for(int i=1;i<blocks.Length;i++){
            var left=blocks[i-1];var right=blocks[i];
            if(!Cover(left,right) || translatedLines[i-1]==null || translatedLines[i]==null)continue;
            double h=Math.Min(left.Height,right.Height),overlap=left.Right-right.Left;
            if(overlap>.7*h || Math.Abs(left.Top-right.Top)>.2*h || Math.Abs(left.Bottom-right.Bottom)>.2*h ||
                Math.Min(left.Width,right.Width)<6*h)continue;
            var a=translatedBlocks[i-1];var b=translatedBlocks[i];
            if(a.Rows!=1 || b.Rows!=1 || a.Words==null || b.Words==null ||
                !a.Words.Any(w=>w.ScreenLine) || !b.Words.Any(w=>w.ScreenLine))continue;
            double edge=(left.Right+right.Left)*.5;
            blocks[i-1].Width=edge-left.Left;
            blocks[i]=new Rect(edge,right.Top,right.Right-edge,right.Height);
        }
        var obstacles=new List<Rect>(controls+wordsHere.Count+2*total);
        var ownWords=new HashSet<OcrWord>();
        for(int i=0;i<total;i++){
            if(translatedLines[i]==null)continue;
            var block=translatedBlocks[i];
            // An unchanged caption or logo is already visible in its original typeface.
            if(translatedLines[i]==block.Text){inline++;continue;}
            var source=Rect.Intersect(blocks[i],area);
            if(source.IsEmpty)continue;
            obstacles.Clear();
            obstacles.AddRange(avoid);
            // Positive offsets move the text below a control, negative ones above it.
            double coveredEdge=0;
            for(int j=0;j<controls && block.Rows==1;j++){
                var control=avoid[j];
                if(!Cover(control,source))continue;
                double middle=source.Top+source.Height*.5;
                if(control.Top<=source.Top && control.Bottom<middle)coveredEdge=control.Bottom-source.Top;
                else if(control.Bottom>=source.Bottom && control.Top>source.Bottom-source.Height*.25)coveredEdge=control.Top-source.Bottom;
                else continue;
                obstacles.RemoveAt(j);
                break;
            }
            ownWords.Clear();
            if(block.Words!=null)ownWords.UnionWith(block.Words);
            bool reread=ownWords.Any(w=>w.ScreenLine);
            for(int j=0;j<wordsHere.Count;j++){
                var word=wordsHere[j];
                // OCR may return a new word, or join two words, at the original line and position.
                bool belongs=block.Words==null?block.Bounds.Contains(word.Bounds):ownWords.Contains(word) ||
                    block.Bounds.Contains(word.Bounds) && block.Words.Any(w=>w.JoinedFrom==word ||
                        w.Line==word.Line && w.Bounds.Contains(word.Bounds));
                // Windows can guess a Latin word inside a line re-read by a different detector.
                // It has no shared word or line ID. Keep neighbouring labels as obstacles.
                if(!belongs && reread){
                    var overlap=Rect.Intersect(block.Bounds,word.Bounds);
                    belongs=!overlap.IsEmpty && overlap.Width>=.8*word.Bounds.Width &&
                        overlap.Height>=.6*word.Bounds.Height;
                }
                if(!belongs)obstacles.Add(original[j]);
            }
            for(int j=0;j<blocks.Length;j++)if(i!=j)obstacles.Add(blocks[j]);
            var style=StyleFor(block,translatedLines[i]);
            var available=area;
            var container=TranslationContainer(block);
            if(!container.IsEmpty)available.Intersect(View(container));
            if(!available.Contains(source))continue;
            double pixels=style.SourceFontPixels>0?style.SourceFontPixels:block.RowHeight+2;
            // Equal-height short headings on the same row share a baseline and type size.
            if(block.Rows==1 && block.RowHeight>=24 && block.Text.Length<=40 &&
                translatedBlocks.Any(b=>b!=block && b.Rows==1 && Math.Abs(b.RowHeight-block.RowHeight)<1 &&
                    Math.Abs(b.Bounds.Top-block.Bounds.Top)<block.RowHeight*.25))pixels=block.RowHeight+2;
            bool caption=style.Caption!=null && coveredEdge==0 && source==blocks[i];
            double font=caption?Math.Max(12,Math.Round(block.RowHeight*ScaleY)):
                Math.Min(56,Math.Max(12,Math.Round(pixels*ScaleY)));
            bool prose=block.Rows>1 || block.Text.Length>=44 && block.Bounds.Width>=12*block.RowHeight;
            // A long step in a stack of single-row labels can use the empty space to its right.
            if(prose && block.Rows==1 && source.Width<area.Width*.5 && blocks.Count(r=>Math.Abs(r.Left-source.Left)<font*.5 &&
                Math.Abs(r.Height-source.Height)<font*.4 && Math.Abs(r.Top-source.Top)<font*3.5)>=3)prose=false;
            if(block.CheckedItem){if(style.SourceFontPixels<=0)font=Math.Max(12,Math.Round(block.RowHeight*ScaleY*.94));prose=true;}
            string text=translatedLines[i];
            List<Tuple<int,int,Color>> colors;
            translatedAccents.TryGetValue(block,out colors);
            PlacedTranslation placed;
            if(!translationCards.TryGetValue(block,out placed) || placed.Source!=source || placed.Original!=blocks[i] || placed.Available!=available ||
                placed.Text!=text || placed.Font!=font || placed.Style!=style || placed.Colors!=colors || placed.CoveredEdge!=coveredEdge ||
                obstacles.Any(r=>Cover(r,placed.Bounds))){
                Rect bounds;
                var card=TranslationCard(source,available,obstacles,text,font,prose,block.CheckedItem,style,out bounds,coveredEdge);
                if(card==null)continue;
                if(caption && CaptionFits(style,bounds)){
                    // The new label may be longer. Anchor the image to the original pixels, not to the label.
                    Rect viewport=View(style.CaptionPixels);
                    viewport.Offset(-bounds.X,-bounds.Y);
                    var brush=new ImageBrush(style.Caption){ViewportUnits=BrushMappingMode.Absolute,Viewport=viewport};
                    brush.Freeze();
                    card.Background=brush;
                    card.CornerRadius=new CornerRadius(0);
                    ((TextBlock)card.Child).Foreground=style.CaptionInk;
                }
                placed=new PlacedTranslation{Card=card,Source=source,Original=blocks[i],Available=available,Bounds=bounds,
                    Text=text,Font=font,Style=style,Colors=colors,CoveredEdge=coveredEdge};
                translationCards[block]=placed;
            }
            inline++;
            avoid.Add(placed.Bounds);
            cards.Add(placed.Card);
            if(placed.Card.Parent!=ink)ink.Children.Add(placed.Card);
            Canvas.SetTop(placed.Card,placed.Bounds.Top);Canvas.SetLeft(placed.Card,placed.Bounds.Left);
        }
        for(int i=ink.Children.Count-1;i>=0;i--)if(!cards.Contains(ink.Children[i] as Border))ink.Children.RemoveAt(i);
        if(!translationPeek)translationOverflow=inline<ready;
        SetTranslationPanelOverflow(translationOverflow);
    }
}
