using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

#if !UPDATE_WINDOW_TEST || !BROWSER_TEST
#error Isolated browser profile required
#endif

static class BrowserTest {
    [STAThread] static int Main(string[] args){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{
                Console.OutputEncoding=Encoding.UTF8;
                if(args.Length==2 && args[0]=="--video-preview"){
                    await Motion.CheckVideoPreview(Path.GetFullPath(args[1]));
                    app.Shutdown(0);
                    return;
                }
                if(args.Length>0 && args[0]=="--translation-first"){
                    if(args.Length!=2)throw new ArgumentException("Expected one local image");
                    await new Motion(false).CheckFirstTranslation(args[1]);
                    app.Shutdown(0);
                    return;
                }
                if(args.Length==1 && (args[0]=="--translation-live" || args[0]=="--translation-web")){
                    await new Motion(false).CheckLiveTranslation(args[0]=="--translation-live");
                    app.Shutdown(0);
                    return;
                }
                if(args.Length==1 && (args[0]=="--translation-auto" || args[0]=="--translation-screen-live")){
                    await new Motion(false).CheckAutomaticTranslation(args[0]=="--translation-screen-live");
                    app.Shutdown(0);
                    return;
                }
                if(args.Length==1 && args[0]=="--translation-short"){
                    await Motion.CheckShortLabels();
                    app.Shutdown(0);
                    return;
                }
                if(args.Length==1 && args[0]=="--translation-mixed"){
                    await Motion.CheckMixedScriptPage();
                    app.Shutdown(0);
                    return;
                }
                Motion.CheckTranslationPreparation();
                new Motion(false).CheckTranslationCanvas(args.FirstOrDefault(arg=>!arg.StartsWith("--",StringComparison.Ordinal)));
                await new Motion(false).CheckScreenTranslationTransports();
                if(args.Contains("--translation-ocr"))await Motion.CheckTranslationOcr();
                if(!args.Contains("--translation-offline"))await new Motion(true).CheckBrowser();
                app.Shutdown(0);
            }
            catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run();
    }
}

sealed partial class Motion {
    // Opt-in test with a local synthetic 16:9 MP4. No desktop capture, clipboard or external drop.
    internal static async Task CheckVideoPreview(string path){
        string old=Path.Combine(VideosRoot,"CircleSnip"),custom=Path.Combine(old,"Clips");
        var ui=new Motion(false);
        ui.LoadSettings(new[]{"videoFolder="+old+"\\"});
        if(ui.videoFolder!=Path.Combine(VideosRoot,"ScreenPick"))throw new Exception("Recording folder migration");
        ui.LoadSettings(new[]{"videoFolder="+custom});
        if(ui.videoFolder!=custom)throw new Exception("Custom recording folder");
        ui.LoadSettings(new[]{"videoFolder="+old,"videoFolderVersion=2"});
        if(ui.videoFolder!=old)throw new Exception("Explicitly reselected recording folder");
        var size=new System.Drawing.Size(640,360);
        Shots.PreviewMs=0;
        if(Shots.PreviewVideo(path,size,false))throw new Exception("Disabled previews");
        Shots.PreviewMs=10000;
        Shots.Animate=false;
        if(!Shots.PreviewVideo(path,size,false))throw new Exception("Video card missing");
        var stack=(Shots.ThumbStack)typeof(Shots).GetField("thumbnails",
            System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).GetValue(null);
        var card=stack.Cards.Single();
        var shot=card.Shot;
        var data=shot.DragData(shot.File);
        if(data.GetDataPresent(DataFormats.Bitmap) || !data.GetFileDropList().Cast<string>().SequenceEqual(new[]{path}))
            throw new Exception("Expected only the MP4 while loading");
        await shot.Pending;
        var poster=shot.Video.ImageSource as BitmapSource;
        if(poster==null || !poster.IsFrozen || poster.PixelWidth<100 || poster.PixelWidth<=poster.PixelHeight ||
            !Shots.Current(shot.File) || shot.DragData(shot.File).GetDataPresent(DataFormats.Bitmap))
            throw new Exception("Missing video frame");
        var screenshot=new Shots.Shot(poster);
        Shots.Preview(screenshot,false);
        if(stack.Cards.Count!=2 || stack.Group(stack.Cards.Last()).Single()!=screenshot ||
            !screenshot.DragData(null).GetDataPresent(DataFormats.Bitmap))throw new Exception("Mixed thumbnails");
        bool rejected=false;
        try{shot.DragData(null);}catch(FileNotFoundException){rejected=true;}
        if(!rejected)throw new Exception("Missing file was draggable");
        stack.FinishDrop(card,stack.Revision,DragDropEffects.None);
        if(!stack.Cards.Contains(card))throw new Exception("Cancelled drop");
        stack.FinishDrop(card,stack.Revision,DragDropEffects.Copy);
        if(stack.Cards.Contains(card) || !File.Exists(path))throw new Exception("Completed drop");
        Shots.Hide();
        Console.WriteLine("Video preview {0}x{1}, MP4 drop, mixed stack, cancel/copy and folder migration OK",poster.PixelWidth,poster.PixelHeight);
    }
    static async Task Until(Func<bool> condition,string message){
        var time=Stopwatch.StartNew();
        while(!condition()){
            if(time.ElapsedMilliseconds>7200)throw new TimeoutException(message);
            await Task.Delay(20);
        }
    }
    // Opt-in only. Fixed synthetic data, no screen capture, clipboard or user profile.
    internal async Task CheckLiveTranslation(bool direct){
        directGoogle=direct;
        desktop=true;primeHome=false;InitGestures();
        host.ShowActivated=false;host.ShowInTaskbar=false;host.Topmost=false;
        host.WindowStartupLocation=WindowStartupLocation.Manual;
        host.Left=-18000;host.Top=-14000;animate.IsChecked=false;
        try{
            host.Width=1440;host.Height=1000;
            var area=new System.Drawing.Rectangle(0,0,1440,1000);
            LayoutDisplays(area,new[]{area},new System.Drawing.Point(90,120));
            frozen=BitmapSource.Create(1440,1000,96,96,PixelFormats.Bgr32,null,new byte[1440*1000*4],1440*4);
            frozen.Freeze();
            host.Show();
            words=Enumerable.Range(0,65).Select(n=>TestTranslationWord("Reader's guide to garden birds, chapter "+(200+n),
                n,22+280*(n/13),130+(n%13)*55,246)).ToList();
            RequireTranslation(!UseLocalTranslation && !privateMode,"expected isolated online test");
            preload.IsChecked=true;lang="ru";
            var time=Stopwatch.StartNew();
            SelectMode("translate");
            while(translationWork!=null && time.ElapsedMilliseconds<16000)await Task.Delay(25);
            RequireTranslation(translationWork==null && translatedLines!=null && translatedLines.Length==65,
                "missing translation page: "+translationStatus);
            int received=translatedLines.Count(t=>t!=null);
            int linked=Enumerable.Range(0,65).Count(i=>translatedLines[i]!=null &&
                Regex.IsMatch(translatedLines[i],@"[а-яА-Я]") &&
                Regex.Match(translatedLines[i],@"\d+").Value==Regex.Match(translatedBlocks[i].Text,@"\d+").Value);
            Console.WriteLine("Google {3} synthetic page: received {0}/65, matching chapter {1}/65, {2} ms",received,linked,time.ElapsedMilliseconds,boot==null?"POST":"WebView2");
            if(direct)RequireTranslation(boot==null && web==null,"unexpected browser fallback");
            RequireTranslation(linked==65,"Google did not return every chapter in its own block");
            var correct=translatedLines;
            int before=serial;
            RequireTranslation(recentTranslations!=null && recentTranslations.Count==65,"not safe to cache every chapter");
            time.Restart();
            SelectMode("translate");
            await Until(()=>translationWork==null && translatedLines!=null,"cached live page");
            RequireTranslation(serial==before && translatedLines.SequenceEqual(correct),"cached page changed output or navigated");
            Console.WriteLine("PASS 65/65 cached captions in {0} ms",time.ElapsedMilliseconds);
        }finally{host.Close();}
    }

    internal async Task CheckBrowser(){
        desktop=true;primeHome=false;InitGestures();
        host.ShowActivated=false;host.ShowInTaskbar=false;host.Topmost=false;
        host.WindowStartupLocation=WindowStartupLocation.Manual;
        host.Left=-18000;host.Top=-14000;animate.IsChecked=true;
        try{
            host.Show();EnterBar();
            privateMode=true;input.Text="local";
            await Task.Delay(60);
            if(web!=null || boot!=null)throw new Exception("local mode started browser");
            input.Clear();privateMode=false;
            input.Text="hello";var early=boot;
            await Until(()=>web!=null,"controller not created");
            privateMode=true;ApplyPrivacy();
            await Until(()=>early.IsCompleted,"startup cancellation");
            if(web!=null || boot!=null || early.Status==TaskStatus.RanToCompletion)throw new Exception("late startup");
            Console.WriteLine("PASS local mode and cancellation during startup");
            privateMode=false;ApplyPrivacy();
            input.Clear();input.Text="abc";var original=boot;
            input.Clear();input.SelectedText="abc";
            await Until(()=>original.IsCompleted,"startup");
            var session=await original;
            if(boot!=original || live)throw new Exception("repeated preload or backdrop change");
            int main=Thread.CurrentThread.ManagedThreadId;
            const string url="https://screenpick.invalid/test";
            int requests=0,translationRequests=0,blocked=0;
            var sent=new List<string>();
            var browser=await session.Inspect(c=>{
                c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
                c.WebResourceRequested+=(s,e)=>{
                    e.Response=c.Environment.CreateWebResourceResponse(null,403,"Blocked by test","Cache-Control: no-store");
                    string html="<!doctype html><title>Test</title><body>Ready</body>";
                    if(e.ResourceContext==CoreWebView2WebResourceContext.Document && e.Request.Uri==url)Interlocked.Increment(ref requests);
                    else if(e.ResourceContext==CoreWebView2WebResourceContext.Document && e.Request.Uri.StartsWith("https://translate.google.com/?",StringComparison.Ordinal)){
                        string address=e.Request.Uri;
                        var fields=address.Substring(address.IndexOf('?')+1).Split('&').Select(v=>v.Split(new[]{'='},2))
                            .ToDictionary(pair=>pair[0],pair=>Uri.UnescapeDataString(pair[1]));
                        lock(sent)sent.Add(fields["text"]);
                        Interlocked.Increment(ref translationRequests);
                        html=TranslationFixture(fields["text"],fields["tl"]);
                    }else if(e.ResourceContext!=CoreWebView2WebResourceContext.Document || e.Request.Uri!=Home){
                        if(e.ResourceContext==CoreWebView2WebResourceContext.Document)Interlocked.Increment(ref blocked);
                        return;
                    }
                    var bytes=Encoding.UTF8.GetBytes(html);
                    e.Response=c.Environment.CreateWebResourceResponse(new MemoryStream(bytes),200,"OK","Content-Type: text/html\r\nCache-Control: no-store");
                };
                return Thread.CurrentThread.ManagedThreadId;
            });
            if(browser==main)throw new Exception("engine on overlay dispatcher");
            Console.WriteLine("PASS separate browser thread and reuse after retyping");
            primeHome=true;
            Prepare();
            await Until(()=>homeReady,"home preload");
            if(showing || pending || live || requests!=0 || input.Text!="abc" || session.Source!=Home)
                throw new Exception("preload changed search state");
            Console.WriteLine("PASS home preload leaves the query and overlay untouched");
            for(int i=0;i<3;i++){
                await Search(url,null);
                await Until(()=>revealed && sheet.IsHitTestVisible && exposure>=1,"page visible");
                if(!web.IsVisible || session.Source!=url || session!=web.Session || await session.ExecuteScriptAsync("document.body.textContent")!="\"Ready\"")
                    throw new Exception("missing document");
                Escape();await Task.Delay(i==0?50:430);
            }
            if(requests!=3 || web.IsVisible || showing || boot!=original)throw new Exception("repeated search");
            Console.WriteLine("PASS three searches, rapid reopen, script, Escape");
            await CheckTranslationBrowser(sent,()=>Volatile.Read(ref translationRequests));
            if(Volatile.Read(ref blocked)!=0)throw new Exception("unexpected document requests");
            Reset();await Task.Delay(70);
            input.Clear();input.Text="start";
            await Until(()=>web!=null,"second controller");
        }finally{host.Close();}
    }

    static void RequireTranslation(bool valid,string message){
        if(!valid)throw new Exception(message);
    }
    static OcrWord TestTranslationWord(string text,int n,double x,double y,double width,double height=18){
        return new OcrWord{Text=text,Line=n,Bounds=new Rect(x,y,width,height)};
    }
    static void CheckDirectResponse(){
        var sent=new[]{"A sentence. And another.","Next label"};
        var reply=new GoogleReply{sentences=new[]{
            new GoogleReply.Sentence{orig="A sentence. ",trans="Предложение. "},
            new GoogleReply.Sentence{orig="And another.\n",trans="И ещё одно.\n"},
            new GoogleReply.Sentence{orig="Next label",trans="Подпись"}}};
        RequireTranslation(GoogleLines(reply,sent).SequenceEqual(new[]{"Предложение. И ещё одно.","Подпись"}),"sentence alignment");
        RequireTranslation(GoogleLines(reply,sent.Reverse().ToArray())==null,"shifted source accepted");
        reply.sentences[1].orig="And another.";
        RequireTranslation(GoogleLines(reply,sent)==null,"lost boundary accepted");
        reply.sentences[2]=null;
        RequireTranslation(GoogleLines(reply,sent)==null,"missing sentence accepted");
        var prompts=new[]{"保存文件","明日の会議"};
        var joined=new GoogleReply.Sentence{orig=string.Join("\n",prompts),trans="Сохранить файл\nЗавтрашняя встреча"};
        var combined=new GoogleReply{sentences=new[]{joined}};
        RequireTranslation(GoogleLines(combined,prompts).SequenceEqual(new[]{"Сохранить файл","Завтрашняя встреча"}),
            "one response containing several aligned lines");
        RequireTranslation(GoogleLines(combined,prompts.Reverse().ToArray())==null,"shifted combined response accepted");
        joined.trans="Две строки оказались одной";
        RequireTranslation(GoogleLines(combined,prompts)==null,"missing translated newline accepted");
        var paragraph=new GoogleReply{sentences=new[]{
            new GoogleReply.Sentence{orig="甲。",trans="Один. "},
            new GoogleReply.Sentence{orig="乙。\n丙。",trans="Два.\nТри."}}};
        var lines=GoogleLines(paragraph,new[]{"甲。乙。","丙。"});
        RequireTranslation(lines!=null && lines.SequenceEqual(new[]{"Один. Два.","Три."}),
            "split sentence lost the following paragraph");
        var block=new OcrSelection.Block{Text="Open files near https://example.org and close windows"};
        var part=TranslationBatches(new List<OcrSelection.Block>{block},new string[1]).Single().Parts[0];
        var spans=new List<Tuple<int,int,Color>>{Tuple.Create(5,5,Colors.Blue),Tuple.Create(block.Text.Length-7,7,Colors.Green)};
        string tagged=MarkAccents(part,spans),url=part.Literals.Keys.Single();
        RequireTranslation(tagged.Contains(url) && !tagged.Contains("example.org") && tagged.Contains(AccentTag(2)+"files"+AccentTag(3)),
            "colour annotation leaked a protected literal");
        string raw="Закройте "+AccentTag(0)+"окна"+AccentTag(1)+" рядом с "+url+" и откройте "+AccentTag(2)+"файлы"+AccentTag(3)+".";
        string restored=RestoreColors(part,raw);
        RequireTranslation(restored=="Закройте окна рядом с https://example.org и откройте файлы." &&
            part.TargetColors.Count==2 && part.TargetColors[0].Item3==Colors.Green &&
            part.TargetColors[1].Item1==restored.IndexOf("файлы",StringComparison.Ordinal),"lost offsets after reordering or unmasking");
        RequireTranslation(RestoreColors(part,raw.Replace(AccentTag(2),""))==null &&
            RestoreColors(part,raw.Replace(AccentTag(0),AccentTag(2)))==null &&
            RestoreColors(part,raw.Replace(url,""))==null,"accepted damaged markup");
        var labels=new[]{TestTranslationWord("Plan",0,20,75,38),TestTranslationWord("Details",0,80,75,64),
            TestTranslationWord("Pricing",1,260,75,64)};
        RequireTranslation(SeparateLabels(OcrSelection.Blocks(labels.ToList())).Select(b=>b.Text).SequenceEqual(new[]{"Plan","Details","Pricing"}),
            "adjacent menu labels merged");
        Console.WriteLine("PASS direct sentence alignment, masked literals, reordered accents, malformed markers and menu labels");
    }
    static void CheckScreenTerms(){
        var blocks=new[]{"What is SASE?","What is IAM?","How does RAM work?","NATO","Use MIRA","MIRA and SASE",
            "Learn why SASE is used in larger business networks.",
            "This telescope uses MIRA for tracking moving objects.",
            "We have added more RAM to the computer.",
            "The RAM is grazing in a field.","How to use SASE with the existing network."}
            .Select(s=>new OcrSelection.Block{Text=s,Rows=1}).ToList();
        var replies=new[]{"Что такое САСЭ?","Что такое ИАМ?","Как работает РАМ?","НАТО","Использовать МИРА","МИРА и САСЭ",
            "Почему в больших сетях используют SASE.",
            "В телескопе применяется MIRA для слежения за движущимися объектами.",
            "В компьютер добавили RAM.","Баран пасётся в поле.",null};
        var view=ScreenTerms(blocks,replies);
        RequireTranslation(view[0]=="Что такое SASE?" && view[4]=="Использовать MIRA" &&
            view.Where((line,i)=>line!=replies[i]).Count()==2 && replies[0]=="Что такое САСЭ?" && view[10]==null,
            "context leaked, changed an unrelated term, or mutated a reply");
        replies[10]="Как использовать САСЭ в существующей сети.";
        RequireTranslation(ScreenTerms(blocks,replies)[0]==replies[0],"conflicting evidence on retry");
        blocks[10].Text="The reference is available at https://example.org/SASE only.";
        replies[10]="Запись находится по адресу https://example.org/SASE.";
        replies[6]=null;
        RequireTranslation(ScreenTerms(blocks,replies)[0]==replies[0],"URL supplied evidence");
        replies[6]="Описание SuperSASE в приложении.";
        RequireTranslation(ScreenTerms(blocks,replies)[0]==replies[0],"substring supplied evidence");
        replies[6]="Описание SASE в приложении.";
        replies[0]="Что такое САША?";
        RequireTranslation(ScreenTerms(blocks,replies)[0]==replies[0],"unrelated capital letters replaced");
        RequireTranslation(ScreenTerms(blocks.Take(6).ToList(),replies.Take(6).ToArray())[4]==replies[4],"context survived a new frame");
        Console.WriteLine("PASS local screen terms, partial reply, conflicting prose, URL, substring, unrelated capitals and new frame");
    }
    internal static void CheckTranslationPreparation(){
        CheckScreenTerms();
        CheckDirectResponse();
        CheckTranslationLists();
        var questions=new[]{"What is NATO?","How does the UN work?","What is an IP address?","How does a VPN work?",
            "The CPU needs more RAM.","Use Wi-Fi or TCP over SSH.","QZX","HTTP","SAVE","Новый API для ООН"}
            .Select(line=>new OcrSelection.Block{Text=line}).ToList();
        var byScript=TranslationBatches(questions,new string[questions.Count]);
        RequireTranslation(byScript.Count==2 && byScript[1].Parts.Single().Block==questions.Count-1,
            "the Russian caption was submitted with English labels");
        var parts=byScript.SelectMany(b=>b.Parts).ToArray();
        RequireTranslation(parts.Length==questions.Count && parts.All(p=>p.Text==questions[p.Block].Text && p.Literals.Count==0) &&
            NeedsTranslation("HTTP","ru") && NeedsTranslation("NATO","ru") && NeedsTranslation("QZX","ru") &&
            NeedsTranslation("ООН","en") && LocalSource("VPN","ru") &&
            Preserved("The CPU needs more RAM.","Процессору нужно больше ОЗУ.") &&
            CanReuseTranslation("NATO and the UN","НАТО и ООН"),"abbreviations lost context or were forced back into the result");
        RequireTranslation(!NeedsTranslation("Про API CSS HTML","ru") && !NeedsTranslation("Сеть QZX и LMO","ru") &&
            SelectionLanguage("Сеть QZX и LMO","ru")=="en" && NeedsTranslation("SAVE ALL CHANGES NOW","ru") &&
            NeedsTranslation("Enable the VPN","ru"),"mixed-language direction or uppercase command");
        var annotatedTerm=new OcrSelection.Block{Text=@"Run API via RiverPort with C:\apps\test.exe and Ctrl+T"};
        var term=TranslationBatches(new List<OcrSelection.Block>{annotatedTerm},new string[1]).Single().Parts.Single();
        var colored=MarkAccents(term,new List<Tuple<int,int,Color>>{Tuple.Create(4,3,Colors.Blue)});
        RequireTranslation(term.Literals.Count==3 && colored.Contains(AccentTag(0)+"API"+AccentTag(1)) &&
            !colored.Contains("RiverPort") && !colored.Contains("test.exe") && !colored.Contains("Ctrl+T") &&
            RestoreColors(term,colored.Replace("API","АПИ"))==annotatedTerm.Text.Replace("API","АПИ") &&
            term.TargetColors.Single().Item2==3,"abbreviation colour or embedded identifier changed");
        string[] local;
        var wrapped=new[]{TestTranslationWord("For a compact instrument the research team found that a smaller",0,18,8,552,16),
            TestTranslationWord("QZX works just as well.",1,18,38,180,16)};
        RequireTranslation(TranslationBlocks(wrapped,"ru",out local).Single().Text==wrapped[0].Text+" "+wrapped[1].Text &&
            OcrSelection.Blocks(wrapped).Count==2,"line break lost abbreviation context or changed manual text");
        var tail=TestTranslationWord("QZX works just as well",1,18,38,180,16);
        tail.PeerText=tail.Text+".";
        RequireTranslation(TranslationBlocks(new[]{wrapped[0],tail},"ru",out local).Single().Text.EndsWith(tail.Text),
            "lost wrap with an alternate final stop or changed the source");
        var nextHeading=TestTranslationWord("QZX Settings",1,18,38,102,16);
        RequireTranslation(TranslationBlocks(new[]{wrapped[0],nextHeading},"ru",out local).Count==2,"merged adjacent title");
        Console.WriteLine("PASS contextual abbreviations, mixed-language direction, uppercase commands, colour and identifiers");
        const string guide="Read the guide at https://example.org/help before Friday.";
        const string mail="Send it to Àlex at user_42@example.org before Friday.";
        var rows=new[]{"SAVE","Оpen",guide,mail,"Save changes and close","user_42@example.org","Ctrl+Alt+T",
            "Книга и Google Переводчик","C++ & C#","Fork","support 12@example.org","Книга ScreenPick"};
        var input=rows.Select((line,i)=>TestTranslationWord(line,i,24,20+31*i,330)).ToArray();
        var blocks=TranslationBlocks(input,"ru",out local);
        RequireTranslation(blocks.Select(b=>b.Text).SequenceEqual(new[]{rows[0],rows[1],guide,mail,rows[4],rows[9]}),"candidate or order");
        RequireTranslation(local.All(label=>label==null) && NeedsTranslation("Открыть настройки Google","en"),"context-free Fork or detection");
        var batch=TranslationBatches(blocks,local).Single();
        RequireTranslation(!batch.Phrase.Contains("example.org") && batch.Phrase.Contains("before Friday"),"private literal in request");
        var expected=new[]{"СОХРАНИТЬ","Открыть","Читай "+batch.Parts[2].Literals.Keys.Single()+" до пятницы.",
            "Отправь Алекс "+batch.Parts[3].Literals.Keys.Single()+" до пятницы.","Сохранить изменения и закрыть","Вилка"};
        string[] fake=batch.Parts.Select((part,i)=>part.Start+" "+expected[i]+" "+part.End).ToArray();
        var matched=batch.Match(string.Join(" ",fake.Reverse()).Replace("[[","[ [ ").Replace("]]"," ] ]"));
        RequireTranslation(matched.SequenceEqual(new[]{expected[0],expected[1],"Читай https://example.org/help до пятницы.",
            "Отправь Алекс user_42@example.org до пятницы.",expected[4],expected[5]}),"ID mapping or local masks");
        var bad=batch.Match(string.Join("\n",new[]{fake[0],fake[0],fake[1],expected[2],fake[3],fake[4],"wrong result"}));
        RequireTranslation(bad[0]==null && bad[1]==expected[1] && bad[2]==null && bad[3]==matched[3] && bad[4]==expected[4] && bad[5]==null,
            "duplicate/missing markers assigned to unrelated source");
        RequireTranslation(FitsTranslation(new string('a',4499)) && FitsTranslation(new string('a',4500)) &&
            !FitsTranslation(new string('a',4501)) && !FitsTranslation(new string('я',4499)),"request boundaries");
        RequireTranslation(SelectionLanguage("Книга по Python и Linux","ru")=="en" &&
            SelectionLanguage("Select a file","ru")=="ru" && SelectionLanguage("Use the search field","en")=="ru" &&
            SelectionLanguage("Pour télécharger un fichier","en")=="en" && SelectionLanguage("Открыть","en")=="en",
            "selected phrase language pair");
        const string punctuation="It's John's page (2023–present) & 100% + 'quotes' ? # %27";
        var encoded=TranslationQuery(punctuation);
        RequireTranslation(!encoded.Contains("'") && Uri.UnescapeDataString(encoded)==punctuation &&
            TranslationUrl(punctuation,"ru").Contains("&text="+encoded+"&op=translate") &&
            !FitsTranslation(new string((char)39,4001)),"browser changed query or URL limit ignored apostrophes");
        string longText=string.Concat(Enumerable.Repeat("Try this 🧪 вариан\u0301т. ",710));
        var longBlocks=new List<OcrSelection.Block>{new OcrSelection.Block{Text=longText}};
        var longBatches=TranslationBatches(longBlocks,new string[1]);
        RequireTranslation(longBatches.Count>2 && longBatches.All(group=>FitsTranslation(group.Phrase)) &&
            string.Concat(longBatches.SelectMany(group=>group.Parts).Select(p=>Regex.Replace(p.Text,@"\s","")))==Regex.Replace(longText,@"\s",""),
            "long block truncated, invalid surrogate or escaped URL budget");
        var annotated=new List<OcrSelection.Block>{new OcrSelection.Block{Text="Only 37% of visitors returned.[12]"}};
        var protectedBatch=TranslationBatches(annotated,new string[1]).Single();
        var annotatedPart=protectedBatch.Parts.Single();
        RequireTranslation(annotatedPart.Literals.Count==2 && !protectedBatch.Phrase.Contains("37%") &&
            !protectedBatch.Phrase.Contains("[12]") && protectedBatch.Match(annotatedPart.Wrapped)[0]==annotated[0].Text &&
            !Preserved("Up 37%","Рост 37") && !Preserved("Up 37%","Рост 370/0"),"lost percent or reference");
        var report=new[]{
            TestTranslationWord("The researchers counted birds in the valley and",0,70,120,555,16),
            TestTranslationWord("the hills through September. The number rose by",1,20,148,605,16),
            TestTranslationWord("17%",2,20,176,35,16),TestTranslationWord("overall.",2,60,176,61,16),
            TestTranslationWord("The next team",3,155,176,107,16),TestTranslationWord("visited",3,269,176,51,16),
            TestTranslationWord("the",3,326,176,25,16),TestTranslationWord("original wetland reserve.[3]",3,357,176,253,16),
            TestTranslationWord("This is a separate paragraph.",4,20,204,222,16),
            TestTranslationWord("Side column",5,680,176,130,16)
        };
        var articleBlocks=TranslationBlocks(report,"ru",out local);
        RequireTranslation(articleBlocks.Count==3 && articleBlocks[0].Rows==3 &&
            articleBlocks[0].Text.Contains("17% overall. The next team") && articleBlocks[0].Text.EndsWith("reserve.[3]") &&
            articleBlocks[1].Text=="Side column" && articleBlocks[2].Text=="This is a separate paragraph.",
            "citation split the line or moved text from a neighbouring column");
        var many=Enumerable.Range(0,40).Select(i=>new OcrSelection.Block{Text="Open panel "+i}).ToList();
        var groups=TranslationBatches(many,new string[many.Count]);
        RequireTranslation(groups.Count==1 && groups[0].Parts.Length==40,"40 short captions spread over "+groups.Count+" pages");
        var previous=new string[many.Count];previous[4]="Already translated";
        var smaller=TranslationBatches(many,previous,true);
        RequireTranslation(smaller.Count==3 && smaller.All(b=>b.Parts.Length<=16 && FitsTranslation(b.Phrase)) &&
            smaller.SelectMany(b=>b.Parts).Select(part=>part.Block).SequenceEqual(Enumerable.Range(0,40).Where(i=>i!=4)),
            "retry failed to partition the unresolved blocks");
        var marked=new List<OcrSelection.Block>{new OcrSelection.Block{Text="Look at [[12345678]] and [[87654321]] in the document."}};
        var protectedTags=TranslationBatches(marked,new string[1]).Single();
        RequireTranslation(protectedTags.Parts.Single().Literals.Count==2 && protectedTags.Match(protectedTags.Phrase)[0]==marked[0].Text,
            "source text treated as a delimiter");
        var prose=new[]{"Some","trails","тоге","often","Iead","through","the","valley."}
            .Select((s,i)=>TestTranslationWord(s,0,25+65*i,120,60)).ToList();
        prose[2].PeerText="more";prose[4].PeerText="lead";
        var english=TranslationBlocks(prose,"ru",out local).Single();
        RequireTranslation(english.Text.Contains("more often lead") && prose[2].Text=="тоге" && prose[4].Text=="Iead",
            "aligned alternatives not confined to translation");
        prose[2].Text="море";prose[2].PeerText="mope";
        prose[3].Text="слово";prose[4].Text="0lead";prose[4].PeerText="Olead";
        RequireTranslation(LatinProse(prose)==prose,"changed a mixed-language row or real number");
        var longMasked=new List<OcrSelection.Block>{new OcrSelection.Block{Text=
            string.Concat(Enumerable.Repeat("Read the latest report at https://example.org/news before Friday. ",9))}};
        var maskedPart=TranslationBatches(longMasked,new string[1]).Single().Parts.Single();
        var pieces=SplitMissing(maskedPart).ToList();
        RequireTranslation(pieces.Count>1 && pieces.All(p=>!p.Text.Contains("example.org") && p.Restore("…")==null) &&
            string.Join(" ",pieces.Select(p=>p.Restore(p.Text)))==longMasked[0].Text.Trim() &&
            PackTranslation(pieces,6).All(g=>FitsTranslation(g.Phrase) && g.Parts.Length<=6),
            "repair split a protected token, leaked raw text or lost a sentence");
        var isolated=PackTranslation(pieces.Take(1),1).Single();
        RequireTranslation(isolated.Match(pieces[0].Text.Replace("[[","[ [ ").Replace("]]"," ] ]"),true)[0]==pieces[0].Restore(pieces[0].Text) &&
            isolated.Match("Не хватает адреса",true)[0]==null,"unframed retry accepted a missing literal or lost a spaced tag");
        RequireTranslation(Technical(".config") && Technical(".ssh") && !Technical("Show .config here"),"standalone dotfile");
        Console.WriteLine("PASS translation eligibility 6/6, excluded 6/6, local literals 2/2, reversed mapping 6/6, invalid mappings rejected 3/3, long block {0} requests",longBatches.Count);
    }

    internal static async Task CheckTranslationOcr(){
        if(!LocalOcr.Languages.Contains("en")){Console.WriteLine("SKIP translation OCR: English OCR unavailable");return;}
        var labels=new[]{TestTranslationWord("SAVE",0,30,24,50),TestTranslationWord("HELP",0,180,24,52),
            TestTranslationWord("Read the guide at https://example.org/help",1,30,78,337),
            TestTranslationWord("user_42@example.org",2,30,117,188)};
        foreach(int size in new[]{18,26}){
            var visual=new DrawingVisual();
            using(var drawing=visual.RenderOpen()){
                drawing.DrawRectangle(Brushes.White,null,new Rect(0,0,560,180));
                foreach(var line in labels)drawing.DrawText(new FormattedText(line.Text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),size,Brushes.Black,1),line.Bounds.TopLeft);
            }
            var pixels=new RenderTargetBitmap(560,180,96,96,PixelFormats.Pbgra32);pixels.Render(visual);
            var bitmap=new FormatConvertedBitmap(pixels,PixelFormats.Bgr32,null,0);bitmap.Freeze();
            var watch=Stopwatch.StartNew();
            var recognized=await LocalOcr.Read(bitmap);
            string[] local;
            var blocks=TranslationBlocks(recognized,"ru",out local);
            var save=blocks.SingleOrDefault(b=>b.Text=="SAVE");
            var help=blocks.SingleOrDefault(b=>b.Text=="HELP");
            RequireTranslation(save!=null && blocks.Any(b=>b.Text==labels[2].Text) && (help==null || save.Bounds.Right<help.Bounds.Left),
                "real OCR mixed independent elements: "+string.Join(" | ",recognized.Select(w=>w.Text)));
            var range=OcrSelection.Select(recognized,new Point(49,33),new Point(57,35),true);
            RequireTranslation(OcrSelection.Readable(range)=="SAVE","selection from real OCR of two independent labels");
            var batch=TranslationBatches(blocks,local).Single();
            RequireTranslation(!batch.Phrase.Contains("example.org"),"real OCR literal should stay local");
            Console.WriteLine("Windows OCR holdout {0}px: {1}/3 exact isolated anchors, 1/1 private row excluded, 1/1 exact selection, {2} ms ({3}); words: {4}",
                size,help==null?2:3,watch.ElapsedMilliseconds,LocalOcr.Languages,string.Join(" | ",recognized.Select(w=>w.Text)));
        }
        var article=new DrawingVisual();
        var sample=new[]{"Researchers tracked the movement of birds in the mountains",
            "over several years and found that many birds travel much",
            "longer distances in the spring than in the autumn."};
        using(var dc=article.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,1200,260));
            var font=new Typeface("Arial");
            for(int row=0;row<3;row++)dc.DrawText(new FormattedText(sample[row],CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,font,20,Brushes.Black,1),new Point(230,80+32*row));
            dc.DrawText(new FormattedText("Contents",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,20,Brushes.Black,1),new Point(30,80));
            dc.DrawText(new FormattedText("Regional maps",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,20,Brushes.Black,1),new Point(963,80));
        }
        var paper=new RenderTargetBitmap(1200,260,96,96,PixelFormats.Pbgra32);paper.Render(article);paper.Freeze();
        var read=await LocalOcr.Read(paper);
        var paragraphs=await Task.Run(()=>PrepareTranslation(paper,read,"ru",CancellationToken.None));
        var first=paragraphs.Item3.First().Parts[0];
        Console.WriteLine("Article from Windows OCR: "+string.Join(" | ",paragraphs.Item1.Select(b=>b.Rows+" rows "+b.Bounds+" "+b.Text)));
        RequireTranslation(paragraphs.Item1.Count==3 && paragraphs.Item1[first.Block].Rows==3 &&
            first.Text.Contains("mountains") && first.Text.Contains("autumn") && !first.Text.Contains("Contents"),"article or request priority");
        var numbers=new DrawingVisual();
        using(var dc=numbers.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,840,220));
            for(int i=0;i<4;i++)dc.DrawText(new FormattedText("Last year 20% of the birds returned to this region.[17]",
                CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Arial"),16+i*2,Brushes.Black,1),new Point(35,20+46*i));
        }
        var digits=new RenderTargetBitmap(840,220,96,96,PixelFormats.Pbgra32);digits.Render(numbers);digits.Freeze();
        var scanned=await LocalOcr.Read(digits);
        var checkedNumbers=CheckPercentages(digits,scanned,CancellationToken.None);
        Console.WriteLine("Windows OCR with numeric checks {0}/4 percentages at 16–22 px",checkedNumbers.Count(w=>w.Text=="20%"));
        var disputed=new DrawingVisual();
        var candidates=new List<OcrWord>();
        using(var dc=disputed.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,530,130));
            foreach(string value in new[]{"37%","370/0"}){
                var point=new Point(25,12+candidates.Count*55);
                var number=new FormattedText(value,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Arial"),26,Brushes.Black,1);
                dc.DrawText(number,point);
                candidates.Add(new OcrWord{Text="370/0",PeerText="37%",Bounds=number.BuildGeometry(point).Bounds});
            }
        }
        var dispute=new RenderTargetBitmap(530,130,96,96,PixelFormats.Pbgra32);dispute.Render(disputed);dispute.Freeze();
        var verified=CheckPercentages(dispute,candidates,CancellationToken.None);
        if(PaddleOcr.ReadLine(dispute,candidates[0].Bounds,CancellationToken.None)!=null)
            RequireTranslation(verified[0].Text=="37%" && verified[1].Text=="370/0" && candidates[0].Text=="370/0",
                "incorrect percentage correction or changed original geometry");
        Console.WriteLine("Percentage vs ratio: "+string.Join(" | ",verified.Select(w=>w.Text)));
        var view=new DrawingVisual();
        var p=new Point(30,35);
        var caption=new FormattedText("Folder",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),26,Brushes.Black,1);
        using(var drawing=view.RenderOpen()){
            drawing.DrawRectangle(Brushes.White,null,new Rect(0,0,420,112));
            drawing.DrawText(caption,p);
        }
        var frame=new RenderTargetBitmap(420,112,96,96,PixelFormats.Pbgra32);frame.Render(view);frame.Freeze();
        var box=caption.BuildGeometry(p).Bounds;
        PaddleLine available;
        if(!PaddleOcr.TryReadLine(frame,box,CancellationToken.None,out available)){
            Console.WriteLine("SKIP translation hybrid fixture: local model unavailable");return;
        }
        var suspect=new OcrWord{Text="FOlder",Bounds=box,Alternative=new OcrWord{Text="Folder",Bounds=box}};
        var page=new List<OcrWord>{suspect};
        var plan=await Task.Run(()=>PrepareTranslation(frame,page,"ru",CancellationToken.None));
        RequireTranslation(plan.Item1.Single().Text=="Folder" && plan.Item3.Single().Phrase.Contains("Folder") &&
            suspect.Text=="FOlder","confirmed pixels did not reach the screen translation block and payload");
        bool cancelled=false;
        try{await PrepareTranslation(frame,page,"ru",new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
        RequireTranslation(cancelled,"cancelled translation prepared a payload");
        await CheckTranslationLiteralLookalikes();
        Console.WriteLine("PASS hybrid correction before translation grouping and cancellation before payload");
    }

    static async Task CheckTranslationLiteralLookalikes(){
        int correctedZeros=0;
        foreach(bool dark in new[]{false,true}){
            var font=new Typeface(dark?"Consolas":"Segoe UI");
            var ink=dark?Brushes.White:Brushes.Black;
            var attempts=new[]{
                new[]{"Available","AvaiIable","Available"},new[]{"Details","DetaiIs","Details"},
                new[]{"LoadItem","LoadItem","Loadltem"},new[]{"of","0f","of"},new[]{"0f","0f","of"},
                new[]{"320","320","32o"},new[]{"auth_0f","auth_0f","auth_of"}};
            foreach(var values in attempts){
                var words=new List<OcrWord>();
                var scene=new DrawingVisual();
                using(var dc=scene.RenderOpen()){
                    dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,540,100));
                    double x=30;
                    foreach(string raw in new[]{"Read","the","new",values[0],"section","today"}){
                        var origin=new Point(x,30);
                        var glyphs=new FormattedText(raw,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,23,ink,1);
                        dc.DrawText(glyphs,origin);
                        var bounds=glyphs.BuildGeometry(origin).Bounds;
                        var word=new OcrWord{Text=raw==values[0]?values[1]:raw,Bounds=bounds};
                        if(raw==values[0])word.PeerText=values[2];
                        words.Add(word);x+=glyphs.Width+10;
                    }
                }
                var pixels=new RenderTargetBitmap(540,100,96,96,PixelFormats.Pbgra32);pixels.Render(scene);pixels.Freeze();
                var plan=await PrepareTranslation(pixels,words,"ru",CancellationToken.None);
                var parts=plan.Item3.SelectMany(batch=>batch.Parts).ToArray();
                var restored=parts.Select(p=>p.Restore(p.Text)).Where(line=>line!=null).ToArray();
                bool exact=restored.Any(line=>line.Contains(" "+values[0]+" "));
                if(values[0]=="of" && exact)correctedZeros++;
                RequireTranslation((exact || values[0]=="of" && restored.Any(line=>line.Contains(" 0f "))) &&
                    words[3].Text==values[1] && (values[0]!="LoadItem" && values[0]!="auth_0f" ||
                    parts.Any(p=>p.Literals.ContainsValue(values[0]) && !p.Text.Contains(values[0]))),
                    "translation lookalike, numeric or identifier control failed for "+values[0]+" in "+font.FontFamily.Source);
            }
        }
        RequireTranslation(correctedZeros>0,"No font confirmed the leading zero correction");
        Console.WriteLine("PASS 14 pixel controls for stems, leading digits and protected identifiers, short correction {0}/2",correctedZeros);
    }

    static string TranslationFixture(string phrase,string language){
        var output=new List<string>();
        foreach(string part in phrase.Split('\n')){
            var frame=Regex.Match(part,@"^(\[\[\d{8}\]\]) (.+) (\[\[\d{8}\]\])$");
            if(!frame.Success || frame.Groups[2].Value=="Leave this source.")continue;
            string text=frame.Groups[2].Value,value;
            if(text=="SAVE")value="СОХРАНИТЬ";
            else if(text=="Open settings.")value="Открыть настройки.";
            else if(text.StartsWith("Garden birds "))value=text.Contains("Several families")?text:"Птицы возвращаются.";
            else if(text.StartsWith("Several families "))value="Семьи ведут наблюдения.";
            else if(text.StartsWith("Broken item "))value="…";
            else if(text=="Сохранить настройки.")value="Save settings.";
            else if(text=="Restore delimiters."){
                output.Add("Восстановить разделители.");
                continue;
            }
            else if(text.StartsWith("Read at ",StringComparison.Ordinal))value="Читайте "+text.Substring(8);
            else value="Готово "+text.Substring(Math.Max(0,text.Length-2));
            output.Add(frame.Groups[1].Value+" "+value+" "+frame.Groups[3].Value);
        }
        if(phrase=="Restore delimiters.")output.Add("Восстановить разделители.");
        if(phrase=="Leave this source.")output.Add("Оставьте этот исходник.");
        string selector=" lang='"+language+"' jsname='jqKxS'";
        string spans=string.Concat(output.SelectMany(line=>line.Contains("Читайте ")?line.Split(new[]{"Читайте "},2,StringSplitOptions.None)
            .Select((p,i)=>i==0?p+"Читайте":p):new[]{line}).Select(line=>"<span"+selector+">"+System.Net.WebUtility.HtmlEncode(line)+"</span>"));
        return "<!doctype html><meta charset='UTF-8'><span"+selector+" hidden>Out of view</span>"+
            "<section id='answer' aria-busy='true'><span"+selector+">Previous result</span></section>"+
            "<template id='final'>"+spans+"</template>"+
            "<script>setTimeout(()=>{answer.replaceChildren(final.content.cloneNode(true));answer.removeAttribute('aria-busy')},310)</script>";
    }

    // Synthetic images only. Stop before either Google transport is started.
    internal static async Task CheckShortLabels(){
        var samples=new[]{
            "시작", "이름", "화면", "검색", "안녕", "전송", "사진", "파일", "보내기", "메시지", "확인", "저장", "열기", "오늘", "어제", "닫기", "이전", "새 창", "다음", "초대",
            "ابدأ", "حفظ", "تفاصيل", "البحث", "رسالة", "إرسال", "صورة", "ملف", "مساعدة", "رجوع", "نعم", "اليوم", "افتح", "لا", "مسح", "وصل", "صباح", "بيانات", "تنزيل", "جديد",
            "खोज", "खोलें", "पढ़ें", "सहेजें", "आगे", "संदेश", "मदद", "वापस", "हाँ", "नहीं", "समय", "नाम", "पता", "चित्र", "सुरक्षा", "बंद करें", "फ़ाइल", "आज", "कल", "भाषा",
            "Entrée", "Archivo", "Cancelar", "Início", "Päivä", "Zapisz", "Příjem", "Đồng ý", "Añadir", "Edit A", "Profile X", "Résumé X", "Фото 7", "Привет", "Счёт 12", "通知12", "通知", "保存", "表示", "終了",
            "Код 135", "Nova Москва", "Archivo Инфо", "Screen A", "Año X", "Ação A", "Sí No", "Save As", "Plan С", "Escribir Á", "Konto löschen", "Wróć do menu", "Rok 2026", "Дата", "Неделя", "Буква Я", "주소 2027", "رسالة 88", "खोज 20", "语言設定"};
        var correct=new int[5];
        foreach(bool dark in new[]{false,true})foreach(double scale in new[]{.67,1.0,1.33}){
            for(int group=0;group<correct.Length;group++){
                var labels=samples.Skip(20*group).Take(20).ToArray();
                var image=DrawTranslationText(labels,Enumerable.Range(0,20).Select(i=>20+i*49).ToArray(),scale,dark,true);
                var words=await LocalOcr.Read(image);
                var display=new Rect(0,0,image.PixelWidth,image.PixelHeight);
                var result=await Task.Run(()=>PaddleOcr.ScreenWords(image,display,words,CancellationToken.None));
                for(int i=0;i<labels.Length;i++){
                    var row=result.Where(w=>Math.Abs((w.Bounds.Top+w.Bounds.Bottom)*.5/scale-35-49*i)<22);
                    string found=string.Join(" ",row.OrderBy(w=>w.Bounds.Left).Select(w=>w.Text));
                    if(found==labels[i])correct[group]++;
                    else Console.WriteLine("Miss {0} {1} {2} => {3}",dark,scale,labels[i],found);
                }
            }
        }
        Console.WriteLine("Short labels per 120 (Korean, Arabic, Hindi, controls A/B) "+string.Join(", ",correct));
        RequireTranslation(correct.Take(3).All(n=>n>=90) && correct[3]+correct[4]>=140,
            "missing short labels or damaged controls");
    }

    internal static async Task CheckMixedScriptPage(){
        // Windows and the primary reader agree except for a lookalike in the label.
        var label=DrawTranslationText(new[]{"Profile X"},new[]{40},1,false,true);
        var region=new Rect(0,0,label.PixelWidth,label.PixelHeight);
        var profile=new OcrWord{Text="Profile",Bounds=new Rect(32,44,68,22),Agreed=true};
        var suffix=new OcrWord{Text="Х",Bounds=new Rect(108,44,14,22)};
        var calls=new PaddleOcr.PageResults();
        var kept=await Task.Run(()=>PaddleOcr.ScreenWords(label,region,new List<OcrWord>{profile,suffix},
            CancellationToken.None,null,calls));
        RequireTranslation(calls.Count==1 && calls.Values.Single()!=null && calls.Values.Single().Text=="Profile X" &&
            kept.SequenceEqual(new[]{profile,suffix}),"unnecessary script checks or altered Windows label");
        // Replay the detected crop. Readers can agree on digits and miss the Korean word.
        var address=DrawTranslationText(new[]{"주소 2027"},new[]{804},.67,false,true);
        var digits=new OcrWord{Text="2027",Bounds=new Rect(56,544,34,16)};
        var addressMap=new PaddleOcr.PageMap{Crop=new Int32Rect(0,0,address.PixelWidth,address.PixelHeight),
            Boxes=new List<Rect>{new Rect(19.5,543.5,74,19)}};
        var restored=await Task.Run(()=>PaddleOcr.ScreenWords(address,new Rect(0,0,address.PixelWidth,address.PixelHeight),
            new List<OcrWord>{digits},CancellationToken.None,map:addressMap));
        RequireTranslation(restored.Any(w=>w.Text=="주소 2027"),"a numeric suffix hid a Korean label");
        var samples=new[]{
            "Откройте окно после сохранения документа.",
            "The train leaves from the next station.",
            "Mañana iremos al jardín con los niños.",
            "请在保存文件后关闭窗口。",
            "明日の会議は午後三時に始まります。",
            "Veuillez fermer la fenêtre après le déjeuner.",
            "Bitte schließen Sie das Fenster nach dem Essen.",
            "Você pode abrir a estação de manhã.",
            "Сьогодні гарна погода і світить сонце.",
            "내일 오후 세 시에 회의가 시작됩니다",
            "يرجى إغلاق النافذة بعد حفظ الملف",
            "कृपया फ़ाइल को सहेजने के बाद विंडो बंद करें",
            "Lütfen pencereyi kapatın ve ışığı açın.",
            "Použijte tlačítko pro uložení změn.",
            "Wróć do głównego okna aplikacji.",
            "Il treno arriverà tra due minuti.",
            "Hình ảnh được lưu trên máy tính.",
            "Państwo może zmienić ustawienia języka.",
            "Dacă vrei, îți trimit mâine fotografiile.",
            "Käynnistä tietokone uudelleen."
        };
        var mixed=DrawTranslationText(samples,Enumerable.Range(0,samples.Length).Select(i=>20+i*49).ToArray(),1,false,true);
        var clock=Stopwatch.StartNew();
        var words=await LocalOcr.Read(mixed);
        var plan=await Task.Run(()=>PrepareTranslation(mixed,words,"ru",CancellationToken.None,includeOriginal:true,
            display:new Rect(0,0,mixed.PixelWidth,mixed.PixelHeight)));
        var found=plan.Item1.Select(b=>b.Text).ToArray();
        Console.WriteLine("Mixed page, {0}/{1} exact, {2} batches, {3} ms",samples.Count(found.Contains),samples.Length,
            plan.Item3.Count,clock.ElapsedMilliseconds);
        foreach(string missing in samples.Except(found))Console.WriteLine("Missed exact text: "+missing);
        RequireTranslation(samples.Take(4).All(found.Contains) && plan.Item1.Count==samples.Length &&
            plan.Item2.Count(s=>s!=null)==1 && plan.Item2[0]==samples[0] &&
            found.Contains(samples[9]) &&
            found.Contains(samples[10]) && found.Contains(samples[11]) && found.Contains(samples[17]),
            "incomplete mixed page");
        var lines=new[]{
            "Документ сохранён на компьютере.",
            "Please close the door before you leave.",
            "Mañana viajaremos en tren a la ciudad.",
            "今天下午我们一起去公园散步，路上可以到",
            "附近的书店看看最近出版的书。如果下雨，",
            "我们就留在家里，等明天天气好了再出发。",
            "明日の朝は少し早く駅に着く予定なので、",
            "近くの店で朝ご飯を食べてから図書館に",
            "行きたいと思います。"};
        foreach(bool dark in new[]{false,true})foreach(double scale in new[]{1,1.25,1.5}){
            var image=DrawTranslationText(lines,new[]{40,95,150,220,247,274,335,362,389},scale,dark,false);
            clock.Restart();
            var read=await LocalOcr.Read(image);
            var original=string.Join(" ",read.Where(w=>w.Bounds.Top<70*scale).Select(w=>w.Text));
            var page=await Task.Run(()=>PrepareTranslation(image,read,"ru",CancellationToken.None,includeOriginal:true,
                display:new Rect(0,0,image.PixelWidth,image.PixelHeight)));
            var expected=new[]{original,lines[1],lines[2],string.Concat(lines.Skip(3).Take(3)),string.Concat(lines.Skip(6))};
            Console.WriteLine("Dark={0}, scale={1}, wrapped={2}, exact={3}/5, {4} ms",dark,scale,
                page.Item1.Count(b=>b.Rows==3),page.Item1.Count(b=>expected.Contains(b.Text) && b.Text!=original || b.Text==lines[0]),
                clock.ElapsedMilliseconds);
            RequireTranslation(page.Item1.Select(b=>b.Text).SequenceEqual(expected) && page.Item1.Count(b=>b.Rows==3)==2 &&
                page.Item2[0]==original && page.Item3.Count==4,"lost a paragraph or altered the Russian reading");
        }
    }
    static BitmapSource DrawTranslationText(string[] lines,int[] y,double scale,bool dark,bool sample){
        var drawing=new DrawingVisual();
        int width=sample?940:800,height=sample?1040:515;
        using(var canvas=drawing.RenderOpen()){
            canvas.PushTransform(new ScaleTransform(scale,scale));
            canvas.DrawRectangle(dark?new SolidColorBrush(Color.FromRgb(22,37,51)):Brushes.White,null,new Rect(0,0,width,height));
            for(int i=0;i<lines.Length;i++)
                canvas.DrawText(new FormattedText(lines[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),sample?24:i>=3?18:21,dark?Brushes.White:Brushes.Black,1),
                    new Point(sample?32:40,y[i]));
            canvas.Pop();
        }
        var frame=new RenderTargetBitmap((int)(width*scale),(int)(height*scale),96,96,PixelFormats.Pbgra32);
        frame.Render(drawing);frame.Freeze();
        var image=new FormatConvertedBitmap(frame,PixelFormats.Bgr32,null,0);image.Freeze();return image;
    }
    // Start a fresh process for each sample. Neither transport can leave the test.
    internal async Task CheckFirstTranslation(string path){
        desktop=true;InitGestures();
        try{
            directGoogle=true;useGoogleTranslation=true;lang="ru";animate.IsChecked=false;
            using(var input=File.OpenRead(path)){
                var frame=BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                frozen=new FormatConvertedBitmap(frame,PixelFormats.Bgr32,null,0);
                frozen.Freeze();
            }
            var screen=new System.Drawing.Rectangle(0,0,frozen.PixelWidth,frozen.PixelHeight);
            host.Width=screen.Width;host.Height=screen.Height;
            LayoutDisplays(screen,new[]{screen},new System.Drawing.Point(0,0));
            Get<Grid>("root").Measure(new Size(screen.Width,screen.Height));
            Get<Grid>("root").Arrange(new Rect(0,0,screen.Width,screen.Height));
            RequireTranslation(recognition==null && translationRead==null && recentScreen==null &&
                recentTranslations==null,"first read requires empty caches");
            var timer=new Stopwatch();
            long elapsed=0;
            testScreenDirect=(phrase,target,token)=>{
                Interlocked.CompareExchange(ref elapsed,timer.ElapsedMilliseconds,0);
                return null;
            };
            testScreenWeb=(phrase,target,token)=>Task.FromResult<string>(null);
            timer.Start();
            SelectMode("translate");
            while((translateScreenRequested || translationWork!=null) && timer.ElapsedMilliseconds<90000)
                await Task.Delay(15);
            RequireTranslation(translationWork==null && elapsed>0 && translatedBlocks!=null,
                "no translation request within 90 seconds");
            var content=string.Join("\n",translatedBlocks.Select(b=>b.Bounds.ToString(CultureInfo.InvariantCulture)+"\t"+b.Text));
            using(var sha=System.Security.Cryptography.SHA256.Create())
                Console.WriteLine("First request {0} ms, {1} blocks, text and bounds SHA256 {2}",elapsed,
                    translatedBlocks.Count,BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(content))).Replace("-",""));
        }finally{ClearSelection();host.Close();}
    }
    // The optional online check uses only this generated image, never a file or the desktop.
    internal async Task CheckAutomaticTranslation(bool live=false){
        desktop=true;InitGestures();
        try{
            directGoogle=true;useGoogleTranslation=true;lang="ru";animate.IsChecked=false;
            host.Width=1600;host.Height=600;
            var left=new System.Drawing.Rectangle(0,0,800,600);
            var right=new System.Drawing.Rectangle(800,0,800,600);
            LayoutDisplays(System.Drawing.Rectangle.Union(left,right),new[]{left,right},new System.Drawing.Point(900,100));
            var labels=new[]{"请在保存文件后关闭窗口","明日の会議は午後三時に始まります",
                "Please open the window","Mañana iremos al jardín"};
            var answers=new[]{"Закройте окно после сохранения файла","Завтрашняя встреча начнётся в три часа дня",
                "Пожалуйста, откройте окно","Завтра пойдём в сад"};
            var drawing=new DrawingVisual();
            using(var canvas=drawing.RenderOpen()){
                canvas.DrawRectangle(Brushes.White,null,new Rect(0,0,1600,600));
                Action<string,int,int> draw=(text,x,y)=>canvas.DrawText(new FormattedText(text,
                    CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Segoe UI"),28,Brushes.Black,1),
                    new Point(x,y));
                if(!live)draw("请不要发送这段文字",50,160);
                draw(labels[0],860,200);draw(labels[1],860,280);
                draw(labels[2],860,350);draw(labels[3],860,410);
            }
            var frame=new RenderTargetBitmap(1600,600,96,96,PixelFormats.Pbgra32);
            frame.Render(drawing);
            using(var png=new MemoryStream()){
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));encoder.Save(png);png.Position=0;
                var decoded=BitmapFrame.Create(png,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                frozen=new FormatConvertedBitmap(decoded,PixelFormats.Bgr32,null,0);frozen.Freeze();
            }
            Get<Grid>("root").Measure(new Size(1600,600));Get<Grid>("root").Arrange(new Rect(0,0,1600,600));
            if(live){
                RequireTranslation(recentScreen==null && recentTranslations==null && !UseLocalTranslation &&
                    !privateMode && recognition==null,"expected fresh online screen");
                var clock=Stopwatch.StartNew();
                SelectMode("translate");
                while((translateScreenRequested || translationWork!=null) && clock.ElapsedMilliseconds<30000)
                    await Task.Delay(15);
                Console.WriteLine("Generated screen to overlay {0} ms, cards {1}/4, affinity {2}, {3}",
                    clock.ElapsedMilliseconds,translationCards.Count,Process.GetCurrentProcess().ProcessorAffinity,translationStatus);
                if(translatedLines!=null)foreach(var lineText in translatedLines)Console.WriteLine(lineText);
                RequireTranslation(translationWork==null && translatedLines!=null && translationCards.Count==4 &&
                    translatedBlocks.Select(b=>b.Text).SequenceEqual(labels) &&
                    translatedLines.Length==4 && translatedLines.All(s=>s!=null && Regex.IsMatch(s,@"[а-яА-Я]")),
                    "expected all four recognized lines and Russian translations");
                return;
            }
            words=new List<OcrWord>();recognition=Task.FromResult(words);
            int requests=0;
            var sent=new List<string>();
            testScreenDirect=(phrase,target,token)=>{
                Interlocked.Increment(ref requests);
                var parts=phrase.Split('\n');sent.AddRange(parts);
                return new GoogleReply{sentences=new[]{new GoogleReply.Sentence{orig=phrase,
                    trans=string.Join("\n",parts.Select(p=>answers[Array.IndexOf(labels,p)]))}}};
            };
            testScreenWeb=(phrase,target,token)=>{throw new Exception("unexpected web fallback");};
            SelectMode("translate");
            await Until(()=>translationWork==null,"automatic screen translation");
            RequireTranslation(requests==4 && sent.OrderBy(s=>s).SequenceEqual(labels.OrderBy(s=>s)),
                "unexpected monitor, script or text: "+string.Join(" | ",sent)+" / "+translationStatus);
            RequireTranslation(translatedLines!=null && translatedLines.SequenceEqual(answers) &&
                translatedBlocks.All(b=>PanelPixels.Contains(b.Bounds)) && translationCards.Count==answers.Length,
                "screen translation did not reach the active display");
            var line=translatedBlocks[0].Bounds;
            words=new List<OcrWord>{TestTranslationWord("ABC",7,line.Left+20,line.Top,48,line.Height)};
            PaintTranslation("ru");
            RequireTranslation(ink.Children.Count==answers.Length,"a spurious Windows word hid the translation");
            ToggleTranslationDetails();
            RequireTranslation(answers.All(t=>translationDetailsField.Text.Contains(t)),"missing translation details");
            var firstRead=translationRead;
            var english=new[]{"Close the window after saving the file","Tomorrow's meeting starts in the afternoon",
                labels[2],"We will go to the garden tomorrow"};
            testScreenDirect=(phrase,target,token)=>{
                Interlocked.Increment(ref requests);
                return new GoogleReply{sentences=new[]{new GoogleReply.Sentence{orig=phrase,
                    trans=english[Array.IndexOf(labels,phrase)]}}};
            };
            ChooseTranslationLanguage("en");
            await Until(()=>translationWork==null,"second target");
            RequireTranslation(firstRead!=null && translationRead==firstRead && requests==7 &&
                translatedLines.SequenceEqual(english),"language switch lost the read or retransmitted native text");
            var previous=recentScreen;
            RequireTranslation(previous!=null && previous.Count>0,"missing per-line OCR results");
            // Replace one line with another at the same position. Leave the other three intact.
            var changed=new WriteableBitmap(frozen);
            var pixels=new byte[600*60*4];
            frozen.CopyPixels(new Int32Rect(40,150,600,60),pixels,600*4,0);
            changed.WritePixels(new Int32Rect(850,190,600,60),pixels,600*4,0);
            changed.Freeze();
            var display=PanelPixels;
            var next=new PaddleOcr.PageResults();
            var reused=await Task.Run(()=>PaddleOcr.ScreenWords(changed,display,new List<OcrWord>(),CancellationToken.None,previous,next));
            var fresh=await Task.Run(()=>PaddleOcr.ScreenWords(changed,display,new List<OcrWord>(),CancellationToken.None));
            RequireTranslation(next.Values.Any(v=>v!=null && previous.Values.Contains(v)) &&
                reused.Count>=4 && reused.All(w=>w.Text!=labels[0]) && reused.Any(w=>w.Text.Contains("发送")) &&
                reused.Select(w=>Tuple.Create(w.Text,w.Bounds)).SequenceEqual(fresh.Select(w=>Tuple.Create(w.Text,w.Bounds))),
                "reusing unchanged lines affected the replacement text or its geometry");
            sourceApp="fixture";
            SetApplication(IntPtr.Zero);
            RequireTranslation(recentScreen==null && !screenExpiry.IsEnabled,"OCR results survived an application change");
            RememberScreen(previous);
            ClearSelection();
            RequireTranslation(translationRead==null,"stale OCR survived selection reset");
            SelectMode("translate");
            RequireTranslation(translationWork!=null,"automatic recognition did not start");
            privateMode=true;ApplyPrivacy();
            await Task.Delay(200);
            RequireTranslation(translationWork==null && translatedLines==null && requests==7 && translationRead==null &&
                recentScreen==null && !screenExpiry.IsEnabled,
                "privacy did not cancel recognition");
            Console.WriteLine("PASS automatic translation, four languages, two displays, no Windows words, panel, details and privacy");
        }finally{ClearSelection();host.Close();}
    }
    internal async Task CheckScreenTranslationTransports(){
        desktop=true;InitGestures();
        try{
            var digits=new PaddleOcr.PageText{Text="12",Confidence=.99f};
            RequireTranslation(digits.ConfirmsCounter(new PaddleOcr.PageText{Text="+12"}) &&
                !digits.ConfirmsCounter(new PaddleOcr.PageText{Text="21"}) &&
                !digits.ConfirmsCounter(new PaddleOcr.PageText{Text="通知12"}) &&
                !digits.ConfirmsCounter(null),"numeric fallback needs matching evidence");
            var uncertain=new PaddleOcr.PageText{Text="7",Confidence=.70f};
            var second=new PaddleOcr.PageText{Text="2",Confidence=.98f};
            var third=new PaddleOcr.PageText{Text="+2",Confidence=.99f};
            RequireTranslation(third.ConfirmsCounter(uncertain,second) &&
                !third.ConfirmsCounter(new PaddleOcr.PageText{Text="字7"},second) &&
                !third.ConfirmsCounter(uncertain,new PaddleOcr.PageText{Text="2",Confidence=.60f}) &&
                !third.ConfirmsCounter(uncertain,digits) &&
                !new PaddleOcr.PageText{Text="2027",Confidence=.87f}.ConfirmsCounter(
                    new PaddleOcr.PageText{Text="址2027",Confidence=.94f}),
                "conflicting digits or partial readings of 주소 2027 require more evidence");
            var bilingual=new PaddleOcr.PageText{Text="N\u043evaМосква",Confidence=.90f};
            RequireTranslation(bilingual.ConfirmsMixedLabel("Nova Москва") &&
                !bilingual.ConfirmsMixedLabel("Nova Москва खोज") &&
                !bilingual.ConfirmsMixedLabel("Nova Москва 20") &&
                !bilingual.ConfirmsMixedLabel("Nova Москву"),
                "a bilingual prefix must not mask a third language or an extra number");
            var label=new PaddleOcr.PageText{Text="Report A",Confidence=.99f};
            RequireTranslation(label.ConfirmsAsciiLabel("Report А") && label.ConfirmsAsciiLabel("Report A") &&
                !label.ConfirmsAsciiLabel("Réport A") && !label.ConfirmsAsciiLabel("Report Д") &&
                !label.ConfirmsAsciiLabel("Report A通知") &&
                !new PaddleOcr.PageText{Text="Report A",Confidence=.75f}.ConfirmsAsciiLabel("Report А"),
                "only a strong reading of the whole ASCII label can bypass a script check");
            directGoogle=true;useGoogleTranslation=true;
            animate.IsChecked=false;
            host.Width=960;host.Height=560;
            var display=new System.Drawing.Rectangle(0,0,960,560);
            LayoutDisplays(display,new[]{display},new System.Drawing.Point(100,140));
            frozen=BitmapSource.Create(960,560,96,96,PixelFormats.Bgr32,null,new byte[960*560*4],960*4);
            frozen.Freeze();
            Get<Grid>("root").Measure(new Size(960,560));Get<Grid>("root").Arrange(new Rect(0,0,960,560));
            const string address="https://example.invalid/private-guide";
            const string original="Read the guide at "+address+" before proceeding.";
            const string rendered="Прочитайте инструкцию: "+address+".";
            var incoming=new TaskCompletionSource<List<OcrWord>>(TaskCreationOptions.RunContinuationsAsynchronously);
            words=new List<OcrWord>();recognition=incoming.Task;
            ReadWords(version,recognition);
            int directCount=0,webCount=0;
            testScreenDirect=(phrase,language,token)=>{
                RequireTranslation(language=="ru" && !phrase.Contains("private-guide"),"direct POST contained a structural address");
                var key=translationTag.Match(phrase).Value;
                Interlocked.Increment(ref directCount);
                return new GoogleReply{sentences=new[]{new GoogleReply.Sentence{
                    orig=phrase,trans="Прочитайте инструкцию: "+key+"."}}};
            };
            testScreenWeb=(phrase,language,token)=>{throw new InvalidOperationException("Successful direct request reached WebView2");};
            lang="ru";
            SelectMode("translate");
            RequireTranslation(directCount==0 && (OverlapDetection(frozen)?translationWork!=null:translateScreenRequested),
                "a new frame did not wait for Windows OCR");
            incoming.SetResult(new List<OcrWord>{TestTranslationWord(original,0,40,160,620)});
            await Until(()=>!translateScreenRequested && translationWork==null,"offline direct completion");
            RequireTranslation(directCount==1 && translatedLines!=null && translatedLines.SequenceEqual(new[]{rendered}),"direct restore or delivery");

            translationDetails=true;PaintTranslation("ru");
            var lower=translationPanel;
            RequireTranslation(translationDetailsField!=null && translationDetailsField.Text.Contains(rendered),"full text omitted the reply");
            ReleaseModifier(Key.F11);PeekTranslation(true);
            RequireTranslation(TranslationPanelBounds.IsEmpty && dock.Visibility==Visibility.Hidden,"F11 details view");
            ReleaseModifier(Key.F11);
            RequireTranslation(lower==translationPanel && !TranslationPanelBounds.IsEmpty && translationDetailsField.Text.Contains(rendered),
                "F11 rebuilt translation or discarded its details");
            string copied=null;
            testScreenClipboard=text=>copied=text;
            translationDetailsField.Select(translationDetailsField.Text.IndexOf(rendered,StringComparison.Ordinal),rendered.Length);
            CopyScreenTranslation();
            RequireTranslation(copied==rendered && lower==translationPanel,"copy did not retain the current translated view");
            testScreenClipboard=text=>{throw new InvalidOperationException("clipboard fixture");};
            CopyScreenTranslation();
            RequireTranslation(lower==translationPanel && translatedLines[0]==rendered,"clipboard failure erased translation");

            recentTranslations=null;
            testScreenDirect=(phrase,language,token)=>{Interlocked.Increment(ref directCount);return null;};
            var waiting=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            string lateFrame=null;
            testScreenWeb=(phrase,language,token)=>{
                RequireTranslation(!phrase.Contains("private-guide") && language=="ru","WebView2 envelope contained a structural address");
                Interlocked.Increment(ref webCount);
                var keys=translationTag.Matches(phrase);
                RequireTranslation(keys.Count==3,"wrong fallback envelope");
                lateFrame=keys[0].Value+" Прочитайте инструкцию: "+keys[1].Value+". "+keys[2].Value;
                return waiting.Task;
            };
            TranslatePage("ru");
            await Until(()=>webCount==1,"offline fallback reached its seam");
            privateMode=true;ApplyPrivacy();
            waiting.SetResult(lateFrame);
            await Task.Delay(35);
            RequireTranslation(translationWork==null && translatedLines==null && directCount==2 && webCount==1,
                "late reply published after privacy changed");
            ClearSelection();
            RequireTranslation(!translationPeek && TranslationPanelBounds.IsEmpty && dock.Visibility==Visibility.Visible,
                "clearing translation left stale controls");

            privateMode=false;ApplyPrivacy();
            words=new List<OcrWord>{TestTranslationWord("Please close this window.",0,40,105,265)};
            directCount=webCount=0;
            testScreenDirect=(phrase,target,token)=>new GoogleReply{sentences=new[]{new GoogleReply.Sentence{
                orig=Interlocked.Increment(ref directCount)==1?"Unrelated sentence.":phrase,trans="Закройте это окно."}}};
            testScreenWeb=(phrase,target,token)=>{webCount++;return Task.FromResult<string>(null);};
            TranslatePage("ru");
            await Until(()=>translationWork==null,"direct recovery after mismatched answer");
            RequireTranslation(directCount==2 && webCount==0 && translatedLines.Single()=="Закройте это окно.",
                "a mismatched reply loaded WebView or was assigned to the wrong paragraph");
            ClearSelection();
            words=new List<OcrWord>{TestTranslationWord("更新library/http2模块，支持Cloud/Maps查询。",0,40,150,550)};
            directCount=0;
            testScreenDirect=(phrase,target,token)=>{
                var tags=translationTag.Matches(phrase);
                RequireTranslation(tags.Count==2 && !phrase.Contains("library") && !phrase.Contains("Cloud"),"exposed a protected name");
                string answer=Interlocked.Increment(ref directCount)==1?
                    "Сначала "+tags[1].Value+", затем "+tags[0].Value+".":
                    "Обновили "+tags[0].Value+".\nПоиск через "+tags[1].Value+".";
                return new GoogleReply{sentences=new[]{new GoogleReply.Sentence{orig=phrase,trans=answer}}};
            };
            TranslatePage("ru");
            await Until(()=>translationWork==null,"retry a paragraph with reordered names");
            RequireTranslation(directCount==2 && webCount==0 &&
                translatedLines.Single()=="Обновили library/http2. Поиск через Cloud/Maps.","reordered names or lost clause");
            ClearSelection();
            words=Enumerable.Range(0,18).Select(i=>TestTranslationWord("The caption "+i+" stays visible.",i,40,105+i*24,265)).ToList();
            directCount=webCount=0;
            testScreenDirect=(phrase,language,token)=>{
                if(Interlocked.Increment(ref directCount)==4)return null;
                string[] lines=phrase.Split('\n');
                return new GoogleReply{sentences=lines.Select((line,i)=>new GoogleReply.Sentence{
                    orig=line+(i+1<lines.Length?"\n":""),trans=line}).ToArray()};
            };
            testScreenWeb=(phrase,language,token)=>{webCount++;return Task.FromResult<string>(null);};
            TranslatePage("ru");
            await Until(()=>translationWork==null,"offline retry limit");
            RequireTranslation(directCount==4 && webCount==0 && translationStatus!=null,
                "switching transports exceeded the three-retry budget");
            Console.WriteLine("PASS translation seams, masked address on both routes, F11, copy, privacy cancel and three-retry budget");
        }finally{ClearSelection();host.Close();}
    }

    async Task CheckTranslationBrowser(List<string> sent,Func<int> requests){
        frozen=BitmapSource.Create((int)host.Width,(int)host.Height,96,96,PixelFormats.Bgr32,null,
            new byte[(int)host.Width*(int)host.Height*4],(int)host.Width*4);
        frozen.Freeze();
        words=new[]{ "SAVE","Read at https://example.org/help","Open settings.","https://example.org/private" }
            .Select((line,i)=>TestTranslationWord(line,i,24,165+35*i,300)).ToList();
        var watch=Stopwatch.StartNew();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"translation did not complete");
        RequireTranslation(requests()==1 && translatedLines.SequenceEqual(new[]{"СОХРАНИТЬ","Читайте https://example.org/help","Открыть настройки."}),
            "hidden browser extraction, split output or compact batching: "+string.Join(" | ",translatedLines));
        lock(sent)RequireTranslation(!sent[0].Contains("example.org"),"literal was sent to browser");
        RequireTranslation(recentTranslations.Count==2 && !recentTranslations.Keys.Any(t=>t.Contains("example.org")),"cached address");
        int elapsed=(int)watch.ElapsedMilliseconds;
        showOriginal=true;PaintTranslation("ru");showOriginal=false;PaintTranslation("ru");
        RequireTranslation(requests()==1,"original toggle fetched a translation");
        var window=PresentationSource.FromVisual(host);
        host.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,window,0,Key.F11){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        RequireTranslation(translationPeek && dock.Visibility==Visibility.Hidden && tips.Visibility==Visibility.Hidden,"F11 did not hide panels");
        host.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,window,1,Key.F11){RoutedEvent=Keyboard.PreviewKeyUpEvent});
        RequireTranslation(!translationPeek && dock.Visibility==Visibility.Visible && tips.Visibility==Visibility.Visible && requests()==1,
            "F11 failed to restore panels or requested a second translation");
        words=new[]{TestTranslationWord("Restore delimiters.",0,24,165,250)}.ToList();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"fallback did not complete");
        RequireTranslation(requests()==3 && translatedLines.SequenceEqual(new[]{"Восстановить разделители."}),"unambiguous one-block fallback");

        words=new[]{ "Leave this source.","Open settings.","SAVE","Different." ,"Another.","First.","Next.",
            "East.","West.","North.","South.","Top.","Bottom." }
            .Select((line,i)=>TestTranslationWord(line,i,24,20+32*i,300)).ToList();
        watch.Restart();
        TranslatePage("ru");
        await Until(()=>requests()==5 && translatedLines!=null,"partial reply was hidden until retry");
        long partial=watch.ElapsedMilliseconds;
        RequireTranslation(translationWork!=null && translatedLines.Length==13 && translatedLines[0]==null &&
            translatedLines.Skip(1).All(line=>line!=null) && ink.Children.OfType<Border>().Any() &&
            TranslationText().StartsWith("Leave this source."+Environment.NewLine+"Открыть настройки.",StringComparison.Ordinal),
            "verified blocks were lost or a missing result was displayed");
        await Until(()=>translationWork==null,"partial translation did not complete");
        lock(sent)RequireTranslation(requests()==5 && sent.Last()=="Leave this source." &&
            translatedLines[0]=="Оставьте этот исходник." && translatedLines.All(line=>line!=null),"missing-only recovery");
        Console.WriteLine("PASS first 12/13 visible after {0} ms, 13/13 after {1} ms, one isolated retry",partial,watch.ElapsedMilliseconds);
        // Force a second navigation and toggle the original during loading.
        string repeated="Open settings.";
        words=new[]{repeated,new string('a',2400),new string('b',2400),repeated}
            .Select((line,i)=>TestTranslationWord(line,i,24,165+35*i,300)).ToList();
        TranslatePage("ru");
        await Until(()=>requests()==7,"second page not loaded");
        RequireTranslation(translationWork!=null && translatedLines.Any(line=>line!=null) && translatedLines.Any(line=>line==null) &&
            ink.Children.OfType<Border>().Any(),"first page not displayed");
        showOriginal=true;PaintTranslation("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"multi-page result did not complete");
        RequireTranslation(requests()==7 && translatedLines.SequenceEqual(new[]{"Открыть настройки.","Готово aa","Готово bb","Открыть настройки."}),
            "repeated captions or multi-page mapping");
        RequireTranslation(showOriginal && ink.Children.Count==0,"late update hid the original");
        showOriginal=false;PaintTranslation("ru");
        lock(sent)RequireTranslation(sent.Skip(5).All(phrase=>!phrase.Contains(repeated)),"cached duplicate sent again");

        const string prefix="It's a reader's guide (2025–2026) & panel ";
        words=Enumerable.Range(0,40).Select(n=>TestTranslationWord(prefix+n.ToString("D2"),n,
            24+350*(n/20),110+32*(n%20),220)).ToList();
        watch.Restart();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"forty captions did not complete");
        RequireTranslation(requests()==8 && translatedLines.Length==40 &&
            translatedLines.Select((line,i)=>line=="Готово "+translatedBlocks[i].Text.Substring(prefix.Length)).All(ok=>ok),
            "forty short captions expected in one page, in their original positions");
        Console.WriteLine("PASS 40/40 captions, one navigation, {0} ms",watch.ElapsedMilliseconds);
        RequireTranslation(recentTranslations==null,"cache accepted results with missing numbers");
        words=new[]{"SAVE","Open settings."}.Select((s,i)=>TestTranslationWord(s,i,40,170+45*i,210)).ToList();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"cache seed");
        var prior=translatedLines;
        words.Reverse();
        foreach(var w in words)w.Bounds=new Rect(w.Bounds.X+75,w.Bounds.Y+40,w.Bounds.Width,w.Bounds.Height);
        watch.Restart();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"cached page");
        RequireTranslation(requests()==9 && translatedLines.SequenceEqual(prior) && translatedBlocks[0].Bounds.Left==115,
            "repeat fetched again or reused old bounds");
        Console.WriteLine("PASS cache moved both translations, no navigation, {0} ms",watch.ElapsedMilliseconds);
        words.Add(TestTranslationWord("Added caption.",2,40,400,210));
        TranslatePage("ru");
        await Until(()=>requests()==10 && translatedLines!=null,"new caption did not start");
        lock(sent)RequireTranslation(translationWork!=null && translatedLines.Count(s=>s!=null)==2 &&
            sent.Last().Contains("Added caption.") && !sent.Last().Contains("SAVE") && !sent.Last().Contains("Open settings."),
            "partial cache did not paint or re-sent old captions");
        ClearSelection();
        words=new[]{TestTranslationWord("Сохранить настройки.",0,24,165,260)}.ToList();
        TranslatePage("en");
        await Until(()=>translationWork==null && translatedLines!=null,"next language did not complete");
        RequireTranslation(requests()==11 && translatedLines.SequenceEqual(new[]{"Save settings."}),"cancelled output or another request");
        privateMode=true;
        CancelTranslation();TranslatePage("ru");
        await Task.Delay(360);
        privateMode=false;ClearSelection();
        RequireTranslation(requests()==11,"private or cancelled translation sent another request");
        words=new List<OcrWord>{TestTranslationWord("SAVE",0,24,160,100),TestTranslationWord("Open settings.",1,24,220,220)};
        ShowTranslation(OcrSelection.Blocks(words),new[]{"Сохранить",null},"ru");
        translationRetryButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(()=>requests()==12 && translatedLines!=null,"manual retry not started");
        RequireTranslation(translationWork!=null && translatedLines[0]=="Сохранить" && ink.Children.Count>0,"manual retry blanked previous result");
        await Until(()=>translationWork==null && translatedLines!=null,"missing block retry");
        lock(sent)RequireTranslation(requests()==12 && sent.Last().Contains("Open settings.") && !sent.Last().Contains("SAVE") &&
            translatedLines.SequenceEqual(new[]{"Сохранить","Открыть настройки."}),"retry re-sent a completed block");
        Console.WriteLine("PASS retry sent only the missing block and kept the previous result");
        const string first="Garden birds return to the valley every spring and raise their young near the water.";
        const string last="Several families have watched the same birds for years and recorded their nests in the hills.";
        words=new[]{first+" "+last,"SAVE"}.Select((line,i)=>TestTranslationWord(line,i,24,165+85*i,470)).ToList();
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"split did not complete");
        lock(sent)RequireTranslation(requests()==14 && sent.Last().Contains("\n") && !sent.Last().Contains("SAVE") &&
            translatedLines.SequenceEqual(new[]{"Птицы возвращаются. Семьи ведут наблюдения.","СОХРАНИТЬ"}),"split/order after unchanged prose");
        words=new[]{ "Leave this source.","SAVE" }.Select((line,i)=>TestTranslationWord(line,i,24,165+35*i,300)).ToList();
        recentTranslations=null;
        TranslatePage("ru");
        await Until(()=>requests()==16 && translatedLines!=null,"stop during automatic repair");
        translationStopButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(600);
        RequireTranslation(translationWork==null && translatedLines[0]==null && translatedLines[1]=="СОХРАНИТЬ" &&
            ink.Children.Count>0 && requests()==16,"stop lost a result or allowed a late write");
        Console.WriteLine("PASS split unchanged prose, original toggle, stop with partial results, no private/stale requests, first full translation {0} ms",elapsed);
        words=Enumerable.Range(0,14).Select(i=>TestTranslationWord("Broken item "+i,i,24,120+32*i,240)).ToList();
        words.Add(TestTranslationWord("SAVE",14,24,598,85));
        TranslatePage("ru");
        await Until(()=>translationWork==null && translatedLines!=null,"retry limit");
        lock(sent)RequireTranslation(requests()==20 && sent.Skip(17).All(s=>!s.Contains("SAVE") && s.Split('\n').Length<=6) &&
            translatedLines.Count(s=>s==null)==14 && translatedLines.Last()=="СОХРАНИТЬ" &&
            TranslationText().Contains("Broken item 13") && !TranslationText().Contains("…"),"permanent failures lost originals or retried past budget");
        Console.WriteLine("PASS permanent missing results keep original, exactly three small retries, no verified caption resent");
        RequireTranslation(recentTranslations!=null && recentTranslations.Count==1 && recentTranslations.ContainsKey("SAVE"),
            "incomplete translations cached");
        privateMode=true;ApplyPrivacy();
        RequireTranslation(recentTranslations==null,"private mode retained screen text");
        privateMode=false;ApplyPrivacy();
    }

    void CheckLabelFit(){
        Rect card;
        var bounds=new Rect(0,0,1536,780);
        var background=new TranslationStyle{Flat=true,Paper=Brushes.BlueViolet,Ink=Brushes.White,Bold=true};
        var source=new Rect(1100,20,106,12);
        var text=TranslationCard(source,bounds,new Rect[0],"Получить новый ключ",12,false,false,background,out card);
        RequireTranslation(text!=null && Math.Abs(source.Left+source.Right-card.Left-card.Right)<1 &&
            card.Width<=source.Width*1.12+8 && card.Height<=22,"button background overran its source");
        var body=new TranslationStyle{Flat=true,Paper=Brushes.Black,Ink=Brushes.White};
        var obstacles=new List<Rect>{new Rect(265,591,214,11),new Rect(265,621,205,11)};
        RequireTranslation(TranslationCard(new Rect(265,562,183,14),bounds,obstacles,
            "Определить виртуальную частную сеть",13,true,true,body,out card)!=null,"first wrapped bullet");
        obstacles.Add(card);obstacles.RemoveAt(0);
        RequireTranslation(TranslationCard(new Rect(265,591,214,11),bounds,obstacles,
            "Описать некоторые варианты использования VPN.",12,true,true,body,out card)!=null &&
            obstacles.All(r=>!r.IntersectsWith(card)),"dense wrapped bullet collided with its neighbours");
        Console.WriteLine("PASS centered button, bounded overlay and dense two-line bullets");
    }
    internal void CheckTranslationCanvas(string artifact){
        desktop=true;InitGestures();
        CheckLabelFit();
        try{
            animate.IsChecked=false;host.Width=1600;host.Height=840;
            LayoutDisplays(new System.Drawing.Rectangle(-800,0,1600,840),
                new[]{new System.Drawing.Rectangle(0,0,800,840),new System.Drawing.Rectangle(800,0,800,840)},
                new System.Drawing.Point(-50,50));
            var fixture=new Dictionary<string,string>{
                {"SAVE","Сохранить изменения"}, {"Open settings","Открыть дополнительные настройки приложения"},
                {"Notifications","Уведомления"}, {"More","Дополнительные параметры"},
                {"Wrap","Длинная строка перевода, которую экран показывает целиком после открытия панели с полным текстом. Это продолжение."},
                {"Next","Далее"}
            };
            words=new List<OcrWord>{TestTranslationWord("SAVE",0,748,0,43),TestTranslationWord("Open settings",1,34,140,112),
                TestTranslationWord("Notifications",1,234,140,120),TestTranslationWord("More",1,692,140,44),
                TestTranslationWord("Wrap",2,34,240,115),TestTranslationWord("Next",3,34,259,115),
                TestTranslationWord("https://example.org/help",3,154,259,205),TestTranslationWord("Other monitor",4,850,140,125),
                TestTranslationWord("Independent",8,34,218,115)};
            var drawing=new DrawingVisual();
            using(var dc=drawing.RenderOpen()){
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(37,50,72)),null,new Rect(0,0,1600,840));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(26,36,53)),null,new Rect(800,0,800,840));
                foreach(var w in words){
                    if(w.Text=="Wrap" || w.Text=="Next" || w.Text=="SAVE")
                        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(60,79,110)),null,w.Bounds,4,4);
                    dc.DrawText(new FormattedText(w.Text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,host.FontFamily.GetTypefaces().First(),
                        14,Brushes.White,1),w.Bounds.TopLeft);
                }
            }
            var bitmap=new RenderTargetBitmap(1600,840,96,96,PixelFormats.Pbgra32);
            bitmap.Render(drawing);bitmap.Freeze();
            frozen=bitmap;still.Source=frozen;freeze.Visibility=Visibility.Visible;
            var panel=Get<Grid>("root");
            panel.Measure(new Size(1600,840));panel.Arrange(new Rect(0,0,1600,840));
            var blocks=words.Where(w=>fixture.ContainsKey(w.Text)).Select(w=>new OcrSelection.Block{Text=w.Text,Bounds=w.Bounds,
                RowHeight=w.Bounds.Height,Rows=1,Words=new List<OcrWord>{w}}).ToList();
            ShowTranslation(blocks,blocks.Select(b=>fixture[b.Text]).ToArray(),"ru");
            panel.UpdateLayout();
            var cards=ink.Children.OfType<Border>().ToArray();
            var rects=cards.Select(box=>new Rect(Canvas.GetLeft(box),Canvas.GetTop(box),box.Width,box.Height)).ToArray();
            RequireTranslation(cards.Length>=3 && rects.All(r=>PanelArea.Contains(r)) &&
                rects.SelectMany((r,i)=>rects.Skip(i+1).Select(other=>!Cover(r,other))).All(ok=>ok) &&
                cards.All(box=>((TextBlock)box.Child).FontSize>=12 && ((TextBlock)box.Child).ActualHeight<=box.Height+.1),
                "cards clip, overlap or leave their display");
            int inline=cards.Count(box=>((TextBlock)box.Child).Text!="…");
            RequireTranslation(cards.Where(box=>box.ToolTip.Equals(fixture["SAVE"])).All(box=>
                View(words[0].Bounds).Contains(new Rect(Canvas.GetLeft(box),Canvas.GetTop(box),box.Width,box.Height))),
                "top-right button translation crossed its colour boundary");
            if(artifact!=null)SaveTranslationCanvas(panel,artifact);
            translationDetails=true;PaintTranslation("ru");panel.UpdateLayout();
            var text=translationDetailsField;
            RequireTranslation(fixture.Values.All(value=>text.Text.Contains(value)), "full translations missing from details");
            if(artifact!=null)SaveTranslationCanvas(panel,Path.Combine(Path.GetDirectoryName(artifact),
                Path.GetFileNameWithoutExtension(artifact)+"-details.png"));
            translationDetails=false;
            zoom=1.5;panX=-32;panY=-46;PaintTranslation("ru");panel.UpdateLayout();
            RequireTranslation(ink.Children.OfType<Border>().All(box=>PanelArea.Contains(new Rect(Canvas.GetLeft(box),Canvas.GetTop(box),box.Width,box.Height))),
                "zoom moved card off its monitor");
            showOriginal=true;PaintTranslation("ru");
            RequireTranslation(ink.Children.Count==0 && TranslationText().Contains("Open settings"),"original cannot be read or copied");
            Console.WriteLine("PASS measured overlay {0}/{1} inline, {2}/{1} in full view, no overlaps, 150% zoom remains on panel display",inline,blocks.Count,blocks.Count-inline);
            zoom=1;panX=panY=0;showOriginal=false;
            words=Enumerable.Range(0,14).Select(i=>TestTranslationWord("Dense text",i,35+i/7*380,150+i%7*22,130)).ToList();
            var dense=words.Select(w=>new OcrSelection.Block{Text=w.Text,Bounds=w.Bounds,RowHeight=w.Bounds.Height,
                Rows=1,Words=new List<OcrWord>{w}}).ToList();
            var longLines=Enumerable.Range(0,14).Select(i=>"Строка "+(i+1)+". "+fixture["Wrap"]).ToArray();
            var cadence=new List<double>();
            for(int i=0;i<3;i++){
                var time=Stopwatch.StartNew();
                ShowTranslation(dense,longLines,"ru");panel.UpdateLayout();
                cadence.Add(time.Elapsed.TotalMilliseconds);
            }
            var denseRects=ink.Children.OfType<Border>().Select(box=>new Rect(Canvas.GetLeft(box),Canvas.GetTop(box),box.Width,box.Height)).ToArray();
            RequireTranslation(denseRects.All(r=>PanelArea.Contains(r)) &&
                ink.Children.OfType<Border>().All(c=>longLines.Contains(((TextBlock)c.Child).Text)) &&
                denseRects.SelectMany((r,i)=>denseRects.Skip(i+1).Select(other=>!Cover(r,other))).All(ok=>ok),"dense cards overlap or hide source behind dots");
            int hidden=longLines.Length-denseRects.Length;
            RequireTranslation(hidden>0 && translationOverflow && translationDetailsButton!=null &&
                System.Windows.Automation.AutomationProperties.GetAutomationId(translationDetailsButton)==TranslationPanelId+".Details" &&
                !Regex.IsMatch(System.Windows.Automation.AutomationProperties.GetName(translationDetailsButton),@"\d"),
                "overflow hint is missing or exposed a counter");
            translationDetails=true;PaintTranslation("ru");
            var allText=translationDetailsField;
            RequireTranslation(longLines.All(line=>allText.Text.Contains(line)), "dense details lost translations");
            Console.WriteLine("PASS dense layout 14/14 in full view, 0 overlaps, 3 WPF passes {0} ms",string.Join(", ",cadence.Select(t=>t.ToString("F1",CultureInfo.InvariantCulture))));

            translationDetails=false;
            words=new List<OcrWord>{TestTranslationWord("VPL",0,60,180,180,60),
                TestTranslationWord("This one line needs room to wrap below the heading.",1,80,380,410)};
            var subtitle="Это предложение должно занять две строки, сохранив исходную ширину абзаца.";
            ShowTranslation(OcrSelection.Blocks(words),new[]{"VPL",subtitle},"ru");panel.UpdateLayout();
            var wrapped=ink.Children.OfType<Border>().Single();
            RequireTranslation(((TextBlock)wrapped.Child).Text==subtitle && wrapped.Height>words[1].Bounds.Height+10 &&
                wrapped.Width<=words[1].Bounds.Width+8 && TranslationText().StartsWith("VPL"),
                "unchanged logo covered or wrapped translation clipped");
            var lower=TranslationPanelBounds;
            RequireTranslation(!lower.IsEmpty,"translation panel was not measured");
            var under=Pixel(new Point(lower.Left+lower.Width*.5-50,lower.Top+5));
            words=new List<OcrWord>{TestTranslationWord("Bottom row",0,under.X,under.Y,115)};
            ShowTranslation(OcrSelection.Blocks(words),new[]{"Нижняя строка"},"ru");panel.UpdateLayout();
            RequireTranslation(ink.Children.Count==0,"fixture must intersect the bottom toolbar");
            PeekTranslation(true);panel.UpdateLayout();
            RequireTranslation(ink.Children.OfType<Border>().Any(c=>((TextBlock)c.Child).Text=="Нижняя строка"),
                "peek failed to reveal a hidden table row");
            ReleaseModifier(Key.F11);
            RequireTranslation(ink.Children.Count==0 && !translationPeek,"peek left a card under the toolbar");
            PeekTranslation(true);ClearSelection();
            RequireTranslation(!translationPeek && tips.Visibility==Visibility.Visible && dock.Visibility==Visibility.Visible,
                "clear while peeking left the next activation without controls");
            Console.WriteLine("PASS translation behind controls, F11 release and selection reset");
            var top=TestTranslationWord("An independent paragraph",0,25,150,285);
            var bottom=TestTranslationWord("continues below.",1,25,183,160);
            var badge=TestTranslationWord("MENU",2,240,170,60,11);
            words=new List<OcrWord>{top,badge,bottom};
            var hiddenBadge=new OcrSelection.Block{Text=top.Text+" "+bottom.Text,Bounds=Rect.Union(top.Bounds,bottom.Bounds),
                RowHeight=18,Rows=2,Words=new List<OcrWord>{top,bottom}};
            ShowTranslation(new List<OcrSelection.Block>{hiddenBadge},new[]{fixture["Wrap"]},"ru");
            RequireTranslation(ink.Children.Count==0,"a translated paragraph obscures an independent badge in the same bounding box");
            var corrected=TestTranslationWord("Folder",0,25,150,105);
            words=new List<OcrWord>{TestTranslationWord("FOlder",0,25,150,105)};
            var confirmed=new OcrSelection.Block{Text=corrected.Text,Bounds=corrected.Bounds,
                RowHeight=18,Rows=1,Words=new List<OcrWord>{corrected}};
            ShowTranslation(new List<OcrSelection.Block>{confirmed},new[]{"Папка"},"ru");
            RequireTranslation(ink.Children.OfType<Border>().Count()==1,"corrected word blocked its own translation");
            words=new List<OcrWord>();
            var segments=new[]{TestTranslationWord("今天天气很好",0,42,280,204,16),TestTranslationWord("一起去公园",1,238,281,144,16)};
            foreach(var segment in segments)segment.ScreenLine=true;
            var halves=segments.Select(s=>new OcrSelection.Block{Text=s.Text,Bounds=s.Bounds,Rows=1,RowHeight=16,
                Words=new List<OcrWord>{s}}).ToList();
            ShowTranslation(halves,new[]{"Хорошая погода.","Идём в парк."},"ru");
            var visible=ink.Children.OfType<Border>().Select(c=>new Rect(Canvas.GetLeft(c),Canvas.GetTop(c),c.Width,c.Height)).ToArray();
            RequireTranslation(visible.Length==2 && !Cover(visible[0],visible[1]) && halves[0].Bounds.Right==246,
                "detector margins hid both translations or changed the OCR coordinates");
            CheckArticle(panel,artifact);
            CheckPageStyle(panel);
            CheckParagraphColors();
        }finally{host.Close();}
    }
    void CheckPageStyle(Grid panel){
        words=new List<OcrWord>{
            TestTranslationWord("Installing",0,62,155,117,26),TestTranslationWord("Ready",1,62,240,63,18),
            TestTranslationWord("Orange",2,62,320,79,18),TestTranslationWord("Unknown",3,62,398,90,19),
            TestTranslationWord("Read",4,62,490,44,18),TestTranslationWord("Atlas",4,112,490,45,18),
            TestTranslationWord("now",4,163,490,38,18)};
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,1600,840));
            dc.DrawRectangle(Brushes.Black,null,new Rect(20,300,600,65));
            dc.DrawRectangle(new LinearGradientBrush(Colors.DarkRed,Colors.SkyBlue,0),null,new Rect(60,390,100,48));
            var colors=new[]{Brushes.RoyalBlue,Brushes.Teal,Brushes.Orange};
            for(int i=0;i<3;i++)dc.DrawText(new FormattedText(words[i].Text,CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,new Typeface(host.FontFamily,FontStyles.Normal,i==0?FontWeights.Bold:FontWeights.Normal,
                    FontStretches.Normal),i==0?28:19,colors[i],1),new Point(62,words[i].Bounds.Top-(i==0?7:4)));
            for(int i=4;i<7;i++)dc.DrawText(new FormattedText(words[i].Text,CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,new Typeface(host.FontFamily,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),
                19,i==5?Brushes.Blue:Brushes.Black,1),new Point(words[i].Bounds.X,486));
        }
        var bitmap=new RenderTargetBitmap(1600,840,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();frozen=bitmap;still.Source=bitmap;
        var blocks=OcrSelection.Blocks(words);
        const string caption="Теперь прочтите Atlas.";
        ShowTranslation(blocks,new[]{"Установка","Готово","Оранжевый","Текст",caption},"ru");panel.UpdateLayout();
        var cards=ink.Children.OfType<Border>().ToArray();
        var labels=cards.Select(c=>(TextBlock)c.Child).ToArray();
        var inks=labels.Select(c=>((SolidColorBrush)c.Foreground).Color).ToArray();
        RequireTranslation(cards.Length==5 && labels[0].FontSize>labels[1].FontSize,"lost page hierarchy");
        if(!SystemParameters.HighContrast){
            RequireTranslation(labels[0].FontWeight==FontWeights.SemiBold && inks[0].B>inks[0].R+90 &&
                inks[1].G>inks[1].R+60 && inks[2].R>inks[2].B+120,"lost page colours or bold title");
            var runs=labels[4].Inlines.OfType<System.Windows.Documents.Run>();
            RequireTranslation(string.Concat(runs.Select(run=>run.Text))==caption &&
                System.Windows.Automation.AutomationProperties.GetName(labels[4])==caption && runs
                .Any(run=>run.Text=="Atlas" && ((SolidColorBrush)run.Foreground).Color.B>150),"lost accent or caption");
            RequireTranslation(StyleFor(blocks[4],"Atlas и Atlas").Accents==null &&
                StyleFor(blocks[4],"Откройте AtlasPro").Accents==null,"ambiguous accent");
        }
        RequireTranslation(veil.Opacity==0 && cards[3].Background==host.FindResource("Panel") &&
            labels[3].Foreground==host.FindResource("InkColor"),"texture fallback or dimming");
        var original=StyleFor(blocks[1],"Готово");PeekTranslation(true);ReleaseModifier(Key.F11);
        RequireTranslation(original==StyleFor(blocks[1],"Готово"),"same screen resampled on F11");
        ClearSelection();
        RequireTranslation(translationStyles.Count==0 && veil.Opacity>0,"stale colours after closing translation");
        Console.WriteLine("PASS title weight, status colour, dark accent, texture fallback, style reuse and reset");
    }
    void CheckArticle(Grid panel,string artifact){
        const string translated="Исследователи наблюдали за перелётными птицами в горах в течение нескольких лет. Они обнаружили, что весной птицы преодолевают намного большие расстояния, чем осенью.[13]";
        var rows=new[]{"Researchers tracked the movement of birds in the mountains",
            "over several years and found that many birds travel much",
            "longer distances in the spring than in the autumn.[13]"};
        words=rows.Select((s,i)=>TestTranslationWord(s,i,166,210+26*i,432-15*i,15)).ToList();
        words.Add(TestTranslationWord("Contents",3,18,204,78,16));
        words.Add(TestTranslationWord("Map",4,634,181,55,16));
        words.Add(TestTranslationWord("A different paragraph starts here.",5,166,303,302,15));
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(Brushes.White,null,new Rect(0,0,1600,840));
            dc.DrawRectangle(Brushes.LightSteelBlue,null,new Rect(609,203,155,111));
            foreach(var word in words)dc.DrawText(new FormattedText(word.Text,CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,new Typeface("Arial"),15,Brushes.Black,1),new Point(word.Bounds.X,word.Bounds.Y-1));
        }
        var image=new RenderTargetBitmap(1600,840,96,96,PixelFormats.Pbgra32);
        image.Render(visual);image.Freeze();frozen=image;still.Source=image;
        string[] local;
        var blocks=TranslationBlocks(words,"ru",out local);
        var body=blocks.Where(b=>b.Bounds.Left==166 && b.Bounds.Top<290).ToList();
        Console.WriteLine("Article rows 3, body requests {0}",body.Count);
        RequireTranslation(body.Count==1 && body[0].Text==string.Join(" ",rows) && blocks.Count==4,"broken article paragraph or columns");
        RequireTranslation(OcrSelection.Blocks(words).Count>blocks.Count,"translation changed manual selection");
        ShowTranslation(blocks,blocks.Select(b=>b==body[0]?translated:b.Text=="Contents"?"Содержание":
            b.Text=="Map"?"Карта":"Здесь начинается другой абзац.").ToArray(),"ru");
        panel.UpdateLayout();
        if(artifact!=null)SaveTranslationCanvas(panel,Path.Combine(Path.GetDirectoryName(artifact),"article.png"));
        var card=ink.Children.OfType<Border>().Single(c=>translated.Equals(c.ToolTip));
        var line=(TextBlock)card.Child;
            Console.WriteLine("Article bounds {0} x {1} at {2}, {3}, line height {4}, font {5}",card.Width,card.Height,
                Canvas.GetLeft(card),Canvas.GetTop(card),line.ActualHeight,line.FontSize);
            var column=View(body[0].Bounds);
            RequireTranslation(Canvas.GetLeft(card)>=column.Left-5 && Canvas.GetLeft(card)+card.Width<=column.Right+5 && line.Text==translated &&
            line.FontSize>=12 && line.ActualHeight<=card.Height+.1,"paragraph flew into another column or was clipped");
        RequireTranslation(((SolidColorBrush)card.Background).Color.R>170 && ((SolidColorBrush)line.Foreground).Color.R<80,
            "light article rendered as a dark label");
        Console.WriteLine("PASS three-column page, full paragraph, bounded overlay, unchanged selection");
    }
    static void SaveTranslationCanvas(Grid panel,string path){
        var drawing=new DrawingVisual();
        using(var canvas=drawing.RenderOpen())canvas.DrawRectangle(new VisualBrush(panel){ViewboxUnits=BrushMappingMode.Absolute,
            Viewbox=new Rect(0,0,800,840),Stretch=Stretch.Fill},null,new Rect(0,0,800,840));
        var image=new RenderTargetBitmap(800,840,96,96,PixelFormats.Pbgra32);
        image.Render(drawing);File.WriteAllBytes(path,Encode(image));
    }
}
