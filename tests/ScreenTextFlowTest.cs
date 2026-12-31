using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;

#if !SCREEN_TEXT_TEST || !UPDATE_WINDOW_TEST
#error This test must use isolated settings and output sinks
#endif

static class ScreenTextFlowTest {
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Dispatcher.BeginInvoke((Action)(async delegate{
            try{
                if(args.Length==1 && args[0]=="--translation-options")Motion.CheckTranslationOptions();
                else if(args.Length==1 && args[0]=="--install-translation")await Motion.CheckTranslationInstall();
                else if(args.Length==2 && args[0]=="--local-translation")await Motion.CheckLocalTranslation(args[1]);
                else if(args.Length==2 && args[0]=="--local-dense")await Motion.CheckDenseTranslation(args[1]);
                else if(args.Length==1 && args[0]=="--single-ocr")await Motion.CheckSingleScreenLanguage();
                else if(args.Length==2 && args[0]=="--script-sample")await Motion.CheckScriptSample(args[1]);
                else if(args.Length==2 && args[0]=="--script-grid")await Motion.MeasureScriptGrid(args[1]);
                else if(args.Length==1 && args[0]=="--line-quality")await Motion.MeasureScreenLines();
                else if(args.Length>=1 && args[0]=="--gesture-quality")await Motion.MeasureGestures(args.ElementAtOrDefault(1));
                else if(args.Length==1 && args[0]=="--raster-flow")await Motion.CheckRasterFlow();
                else{
                    bool hold=args.Length==2 && args[0]=="--sample-hold";
                    await Motion.CheckScreenTextFlow(args.FirstOrDefault(),args.Length==2 && (args[0]=="--sample" || hold)?args[1]:null,hold);
                    if(args.Length==0)Motion.CheckTranslationOptions();
                }
                app.Shutdown(0);
            }
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        }));
        return app.Run();
    }
}

sealed partial class Motion {
    Action<string> testClipboard;
    Func<string,byte[],Task> testNavigation;
    Func<string,Task<string>> testSourceText;
    int testEngineRequests;

    static void FlowCheck(bool condition,string message){if(!condition)throw new Exception(message);}
    static OcrWord FlowWord(string text,int line,double x,double y,double width){
        return new OcrWord{Text=text,Line=line,Bounds=new Rect(x,y,width,30)};
    }
    static BitmapSource FlowFixture(bool dark,out Point first,out Point last){
        var visual=new DrawingVisual();
        var pen=dark?Brushes.White:Brushes.Black;
        const string text="Windows Search";
        var caption=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),32,pen,1.0);
        var details=new FormattedText("Save changes and close",CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),24,pen,1.0);
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,920,460));
            dc.DrawText(caption,new Point(50,174));
            dc.DrawText(details,new Point(480,174));
            dc.DrawEllipse(Brushes.CornflowerBlue,null,new Point(650,332),35,29);
        }
        first=new Point(caption.BuildHighlightGeometry(new Point(50,174),0,1).Bounds.Left+7,195);
        last=new Point(caption.BuildHighlightGeometry(new Point(50,174),text.Length-1,1).Bounds.Right-5,195);
        var bitmap=new RenderTargetBitmap(920,460,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }
    void FlowClick(string caption){
        caption=Ui.T(caption);
        var pill=tips.Children.OfType<Border>().Last();
        var panel=(WrapPanel)pill.Child;
        var button=panel.Children.OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==caption);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    void FlowDrag(Point first,Point last,bool whole=false,bool savedModifiers=false){
        bool? captured=savedModifiers?(bool?)false:null;
        BeginDrag(MouseButton.Right,first,whole,capturedAlt:captured,capturedCtrl:captured);
        pointer=last;MarkDrag();ReleaseDrag(last);
    }
    TaskCompletionSource<List<OcrWord>> FlowDelay(BitmapSource bitmap){
        StartFrame(bitmap);CancelRecognition();
        var result=new TaskCompletionSource<List<OcrWord>>(TaskCreationOptions.RunContinuationsAsynchronously);
        recognition=result.Task;ReadWords(version,recognition);return result;
    }
    static string FlowParameter(string url,string key){
        var pair=new Uri(url).Query.Substring(1).Split('&').Select(part=>part.Split(new[]{'='},2)).Single(p=>p[0]==key);
        return Uri.UnescapeDataString(pair[1]);
    }
    static async Task FlowUntil(Func<bool> ready,string scenario){
        for(int i=0;i<200 && !ready();i++)await Task.Delay(10);
        FlowCheck(ready(),scenario+" timed out");
    }

    void RenderFlowFixture(BitmapSource frame,string file){
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawImage(frame,new Rect(0,0,frame.PixelWidth,frame.PixelHeight));
            dc.DrawGeometry(marks.Fill,null,marks.Data);
        }
        var bitmap=new RenderTargetBitmap(frame.PixelWidth,frame.PixelHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))png.Save(stream);
    }

    internal static void CheckTranslationOptions(){
        var ui=new Motion(false){desktop=true,translator=null};
        ui.InitGestures();
        var rows=new StackPanel();
        Func<CheckBox> visible=delegate{
            var group=(Panel)rows.Children.OfType<Border>().Single().Child;
            var active=group.Children.OfType<CheckBox>().SingleOrDefault(box=>box.Visibility==Visibility.Visible);
            FlowCheck(active!=null,"translation preference disappeared");
            return active;
        };
        Func<CheckBox> reopen=delegate{
            rows.Children.Clear();
            ui.TranslationOptions(rows);
            return visible();
        };
        Action<CheckBox,bool> click=(box,on)=>{
            FlowCheck(box.IsEnabled,"translation preference disabled");
            box.IsChecked=on;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        };
        try{
            ui.useGoogleTranslation=false;
            click(reopen(),true);
            var online=reopen();
            FlowCheck(online.IsChecked==true && !ui.NeedsTranslationPack,"Google preference lost on re-entry");
            ui.useGoogleTranslation=null;
            online=reopen();
            FlowCheck(online.IsChecked==true && ui.useGoogleTranslation==null,"default online translation");
            using(var download=new CancellationTokenSource())
            using(var request=new CancellationTokenSource()){
                ui.translationDownload=download;
                ui.refreshPack();
                ui.translationWork=request;
                click(online,false);
                FlowCheck(ui.NeedsTranslationPack && request.IsCancellationRequested && ui.translationWork==null &&
                    !download.IsCancellationRequested,"revoking Google during download");
                ui.translationDownload=null;
                ui.refreshPack();
            }
            ui.useGoogleTranslation=null;ui.LoadSettings();
            online=reopen();
            FlowCheck(online.IsChecked==false && ui.NeedsTranslationPack,"offline choice lost after restart");
            ui.SetTranslationPack(new LocalTranslator(TranslationFolder));
            ui.refreshPack();
            var local=visible();
            FlowCheck(local!=online && local.IsChecked==true && ui.UseLocalTranslation,"local option after installation");
            click(local,false);
            ui.SetTranslationPack(null);
            ui.refreshPack();
            FlowCheck(visible()==online && online.IsChecked==true && !ui.NeedsTranslationPack,
                "online choice after removing languages");
            ui.offline=true;
            FlowCheck(ui.NeedsTranslationPack &&
                System.Windows.Automation.AutomationProperties.GetHelpText(reopen()).Contains(ui.TranslationRestriction),
                "privacy override must be visible despite the saved Google choice");
            ui.offline=false;
            ui.translator=new LocalTranslator(TranslationFolder);
            ui.useGoogleTranslation=null;
            FlowCheck(ui.UseLocalTranslation,"default local translation");
            ui.CreatePreferences();
            ui.Persist();
            Directory.CreateDirectory(TranslationFolder);
            var marker=Path.Combine(TranslationFolder,"ScreenPick.pack");
            File.WriteAllText(marker,"test");
            using(File.Open(settingsFile,FileMode.Open,FileAccess.Read,FileShare.None)){
                ui.RemoveConfirmedTranslation();
                FlowCheck(ui.saveFailed && ui.UseLocalTranslation && File.Exists(marker),
                    "removal must keep languages until the offline preference is saved");
            }
            ui.RemoveConfirmedTranslation();
            ui.useGoogleTranslation=null;
            ui.LoadSettings();
            FlowCheck(!ui.saveFailed && !File.Exists(marker) && ui.NeedsTranslationPack && reopen().IsChecked==false,
                "default local removal opted into Google after restart");
            ui.ClosePrefs();
            Console.WriteLine("PASS translation settings, download-time revocation, reload, installation and removal");
        }finally{ui.host.Close();}
    }
    internal static async Task CheckTranslationInstall(){
        var ui=new Motion(false){desktop=true,offline=true};
        ui.InitGestures();
        string parent=Path.GetDirectoryName(TranslationFolder);
        FlowCheck(!Directory.Exists(parent) && ui.translator==null,"requires a fresh test profile");
        var window=ui.CreatePreferences();
        var menu=(ListBox)window.FindName("sections");
        var rows=(StackPanel)window.FindName("rows");
        Action page=delegate{menu.SelectedItem=menu.Items.Cast<ListBoxItem>().Single(item=>(int)item.Tag==3);};
        try{
            page();
            Func<Button> action=()=>FindPackButton(rows);
            var button=action();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            FlowCheck(ui.translationDownload!=null && (string)button.Content==Ui.T("Отменить"),"download UI");
            var first=Stopwatch.StartNew();
            while(ui.translationDownload!=null && ui.packPercent<1 && first.Elapsed.TotalSeconds<90)await Task.Delay(50);
            FlowCheck(ui.translationDownload!=null && ui.packPercent>=1,"no live progress: "+ui.packError);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await FlowUntil(()=>ui.translationDownload==null,"cancel install");
            FlowCheck(!Directory.Exists(TranslationFolder) && !Directory.EnumerateFileSystemEntries(parent).Any() &&
                ui.translator==null && ui.offline,"cancel changed the user profile");
            Console.WriteLine("PASS cancel from preferences without activation");
            // Interrupt the real second model after the first has passed verification.
            var drop=new IOException("test interruption");
            try{
                await Task.Run(()=>TranslationPack.Install(TranslationFolder,p=>{if(p>=56)throw drop;},CancellationToken.None));
                throw new Exception("test interruption missed");
            }catch(IOException ex){if(ex!=drop)throw;}
            FlowCheck(!Directory.Exists(TranslationFolder) && TranslationPack.CanResume(TranslationFolder),
                "interrupted download was activated or discarded");
            menu.SelectedIndex=0;
            page();
            FlowCheck((string)action().Content==Ui.T("Продолжить загрузку"),"resume unavailable after reopening");
            Console.WriteLine("PASS interrupted the second model, ready to resume");
            action().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            menu.SelectedIndex=0;
            page();
            FlowCheck((string)action().Content==Ui.T("Отменить"),"progress lost on navigation");
            var clock=Stopwatch.StartNew();
            while(ui.translationDownload!=null && clock.Elapsed.TotalMinutes<6)await Task.Delay(100);
            FlowCheck(!TranslationPack.CanResume(TranslationFolder) && ui.packError==null && ui.translator!=null && ui.offline && ui.UseLocalTranslation &&
                (string)action().Content==Ui.T("Удалить"),"activation: "+ui.packError);
            var restored=new Motion(false);
            restored.LoadSettings();
            FlowCheck(restored.UseLocalTranslation && restored.offline && restored.useGoogleTranslation==false,
                "installation and privacy after restarting");
            restored.host.Close();
            Console.WriteLine("PASS download, worker verification, selection and restart in "+clock.ElapsedMilliseconds+" ms");
            await CheckLocalTranslation(TranslationFolder);
            await ui.translator.Translate("ru",new[]{"Open the window."},CancellationToken.None);
            FlowCheck(ui.translator.TryStopWorker(),"worker still active");
            TranslationPack.Remove(TranslationFolder);
            FlowCheck(!Directory.EnumerateFileSystemEntries(parent).Any(),"package files remained after removal");
            var missing=new Motion(false);
            missing.LoadSettings();
            missing.offline=false;
            FlowCheck(missing.NeedsTranslationPack && !missing.CanRetryTranslation,"absent files allowed Google");
            missing.host.Close();
            Console.WriteLine("PASS missing pack after restart does not silently switch to Google");
        }finally{
            window.Close();ui.host.Close();
        }
    }
    static Button FindPackButton(DependencyObject parent){
        if(parent is Button && System.Windows.Automation.AutomationProperties.GetAutomationId(parent)=="TranslationPack")
            return (Button)parent;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
            var b=FindPackButton(VisualTreeHelper.GetChild(parent,i));
            if(b!=null)return b;
        }
        return null;
    }

    internal static async Task CheckDenseTranslation(string pack){
        var ui=new Motion(false){desktop=true,translator=new LocalTranslator(Path.GetFullPath(pack)),lang="ru"};
        try{
            ui.host.Width=1500;ui.host.Height=900;ui.InitGestures();
            var desk=new Drawing.Rectangle(0,0,1500,900);
            ui.frozen=BitmapSource.Create(1500,900,96,96,PixelFormats.Bgr32,null,new byte[1500*900*4],1500*4);
            ui.frozen.Freeze();ui.still.Source=ui.frozen;
            ui.LayoutDisplays(desk,new[]{desk},new Drawing.Point(100,110));
            var blocks=Enumerable.Range(0,240).Select(i=>new OcrSelection.Block{
                Text="Do not disconnect the device until the backup is complete. Check the settings and restart the application before continuing with step "+i+"."
            }).ToList();
            var results=new string[blocks.Count];
            var clock=Stopwatch.StartNew();
            await ui.TranslateLocal(blocks,results,"ru",CancellationToken.None);
            int done=results.Count(x=>x!=null);
            Console.WriteLine("Dense page from cold start: {0}/240 in {1} ms",done,clock.ElapsedMilliseconds);
            FlowCheck(done==240 && ui.testEngineRequests==0,"dense page lost a block");
        }finally{ui.host.Close();}
    }

    internal static async Task CheckLocalTranslation(string pack){
        var ui=new Motion(false){desktop=true,translator=new LocalTranslator(Path.GetFullPath(pack)),lang="ru"};
        var copies=new List<string>();
        int navigations=0;
        ui.testNavigation=(url,png)=>{navigations++;return Task.CompletedTask;};
        ui.testClipboard=copies.Add;
        ui.animate.IsChecked=ui.preload.IsChecked=false;
        ui.host.Width=920;ui.host.Height=460;ui.InitGestures();
        var desk=new Drawing.Rectangle(0,0,920,460);
        ui.LayoutDisplays(desk,new[]{desk},new Drawing.Point(15,15));
        Point a,b;
        var frame=FlowFixture(false,out a,out b);
        try{
            ui.privateMode=true;
            ui.ApplyPrivacy();
            ui.useGoogleTranslation=true;
            FlowCheck(ui.UseLocalTranslation,"private session must override the online setting");
            var clock=Stopwatch.StartNew();
            ui.StartFrame(frame);
            ui.SelectMode("translate");
            await FlowUntil(()=>ui.translatedLines!=null && ui.translationWork==null,"local screen");
            var full=ui.TranslationText();
            FlowCheck(full.Contains("Сохран") && !full.Contains("Save changes") && ui.ink.Children.Count>0,
                "real OCR to offline overlay failed: "+full);
            Console.WriteLine("PASS Windows OCR to offline overlay {0} ms, {1} cards",clock.ElapsedMilliseconds,ui.ink.Children.Count);
            ui.translationOriginalButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            FlowCheck(ui.TranslationText().Contains("Save changes"),"lost original");
            ui.translationResultButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            FlowCheck(ui.TranslationText()==full,"original toggle");
            ui.ClearSelection();
            ui.privateMode=false;
            ui.useGoogleTranslation=false;
            ui.ApplyPrivacy();
            var page=ui.FlowDelay(frame);
            page.SetResult(new List<OcrWord>{FlowWord("Open the window.",0,48,76,240),FlowWord("Unrelated text",1,540,176,250)});
            await FlowUntil(()=>ui.words.Count==2,"source");
            ui.FlowDrag(new Point(58,91),new Point(278,91),true,true);
            await FlowUntil(()=>ui.picked!=null,"phrase gesture");
            ui.FlowClick("Перевести");
            await FlowUntil(()=>ui.phraseTranslation!=null,"phrase result");
            string answer=ui.phraseTranslation;
            FlowCheck(answer.Contains("окно") && !answer.Contains("текст"),"translated the wrong selection: "+answer);
            ui.testClipboard=s=>{throw new InvalidOperationException();};
            ui.FlowClick("Копировать перевод");
            FlowCheck(ui.phraseTranslation==answer && copies.Count==0,"clipboard error lost translation");
            ui.testClipboard=copies.Add;
            ui.FlowClick("Копировать перевод");
            FlowCheck(copies.Single()==answer,"copied source or changed clipboard payload");

            page=ui.FlowDelay(frame);
            page.SetResult(new List<OcrWord>{FlowWord("Откройте окно.",0,48,76,240)});
            await FlowUntil(()=>ui.words.Count==1,"reverse source");
            ui.FlowDrag(new Point(58,91),new Point(278,91),true,true);
            await FlowUntil(()=>ui.picked!=null,"reverse gesture");
            ui.FlowClick("Перевести");
            await FlowUntil(()=>ui.phraseTranslation!=null,"reverse translation");
            FlowCheck(ui.phraseTranslation.Contains("window") && ui.lang=="ru","reverse direction changed preferences");
            ui.FlowClick("Оригинал");
            FlowCheck(ui.picked=="Откройте окно." && ui.phraseTranslation==null,"return to selected original");
            ui.ClearSelection();
            ui.words=new List<OcrWord>{FlowWord("Settings",0,50,180,130),FlowWord("Settings",1,570,180,130),
                FlowWord("https://example.org",2,50,280,160)};
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork==null,"duplicate mapping");
            FlowCheck(ui.translatedLines.SequenceEqual(new[]{"Настройки","Настройки","https://example.org"}),
                "duplicate captions or preserved URL: "+string.Join(" | ",ui.translatedLines));
            ui.host.Width=1500;ui.host.Height=900;
            var large=new Drawing.Rectangle(0,0,1500,900);
            ui.frozen=BitmapSource.Create(1500,900,96,96,PixelFormats.Bgr32,null,new byte[1500*900*4],1500*4);
            ui.frozen.Freeze();ui.still.Source=ui.frozen;
            ui.LayoutDisplays(large,new[]{large},new Drawing.Point(100,110));
            ui.words=Enumerable.Range(0,40).Select(i=>FlowWord("Open panel "+i,i,40+350*(i/10),150+53*(i%10),185)).ToList();
            clock.Restart();
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork==null,"forty local captions");
            FlowCheck(ui.translatedLines.Length==40 && ui.translatedLines.All(v=>v!=null) &&
                ui.ink.Children.OfType<Border>().Count()==40,"missing local cards: "+ui.translatedLines.Length+
                " ready "+ui.translatedLines.Count(v=>v!=null)+" cards "+ui.ink.Children.Count+" panel "+ui.PanelArea+
                " last "+ui.View(ui.translatedBlocks.Last().Bounds)+" missed "+
                string.Join(",",ui.translatedBlocks.Where((block,index)=>ui.translatedLines[index]==null).Select(block=>block.Text)));
            Console.WriteLine("PASS 40/40 local captions with numbers in {0} ms",clock.ElapsedMilliseconds);
            ui.words=new List<OcrWord>{FlowWord("Ne débranchez jamais le disque pendant la sauvegarde.",0,40,150,700),
                FlowWord("Save changes",1,40,230,200)};
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork==null,"unsupported language");
            FlowCheck(ui.translatedLines.Length==2 && ui.translatedLines[0]==null && ui.translatedLines[1]!=null &&
                ui.TranslationText().Contains("Ne débranchez"),"unsupported language replaced or neighbouring phrase lost");
            ui.words=Enumerable.Range(0,120).Select(i=>FlowWord("Open panel "+i,i,20+(i/12)*145,135+(i%12)*55,130)).ToList();
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork!=null && ui.translatedLines!=null &&
                ui.translatedLines.Any(x=>x!=null) && ui.translatedLines.Any(x=>x==null),"partial translation action");
            ui.StopScreenTranslation();
            int ready=ui.translatedLines.Count(x=>x!=null);
            FlowCheck(ready>0 && ready<ui.translatedLines.Length && ui.TranslationText().Contains("Open panel "),"lost pending originals");
            await Task.Delay(160);
            FlowCheck(ui.translatedLines.Count(x=>x!=null)==ready && ui.translationWork==null,"late partial translation");
            Console.WriteLine("PASS unsupported French preserved, partial results {0}/{1} on request",ready,ui.translatedLines.Length);
            FlowCheck(Preserved("Open doc.txt at 18:30","Открыть doc.txt в 18:30") &&
                !Preserved("Open doc.txt at 18:30","Открыть doc.txt в 18:50") &&
                !Preserved("Read log.txt","Читать log.doc"),"changed literal accepted");
            ui.words=Enumerable.Range(0,32).Select(i=>FlowWord("This screen has a long message "+i,i,48,22+i*12,340)).ToList();
            ui.TranslatePage("ru");
            await Task.Delay(45);ui.ClearSelection();
            await Task.Delay(140);
            FlowCheck(ui.translatedLines==null && ui.translationWork==null,"cancelled screen leaked");
            ui.words=new List<OcrWord>{FlowWord("Settings",0,50,180,130)};
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork==null,"restart after cancellation");
            FlowCheck(ui.translatedLines.Single()=="Настройки","worker did not recover");
            FlowCheck(ui.translator.TryStopWorker(),"stop worker before simulating a missing folder");
            ui.translator=new LocalTranslator(Path.Combine(pack,"missing-folder"));
            ui.TranslatePage("ru");
            await FlowUntil(()=>ui.translationWork==null,"missing pack");
            FlowCheck(ui.translationStatus!=null && ui.translatedLines.Single()==null && ui.TranslationText()=="Settings",
                "missing pack hid original");
            FlowCheck(ui.testEngineRequests==0 && navigations==0,"local translation invoked WebView or submitted a request");
            Console.WriteLine("PASS local phrase both ways, copy, duplicate mapping, protected data, cancellation, missing model, zero web requests");
        }finally{ui.host.Close();}
    }

    internal static async Task CheckScreenTextFlow(string image,string sample=null,bool hold=false){
        var ui=new Motion(false){desktop=true};
        var requests=new List<Tuple<string,byte[]>>();
        var copies=new List<string>();
        ui.testNavigation=(url,png)=>{requests.Add(Tuple.Create(url,png));return Task.CompletedTask;};
        ui.testClipboard=copies.Add;
        ui.animate.IsChecked=false;ui.preload.IsChecked=false;
        ui.host.Width=920;ui.host.Height=460;
        ui.InitGestures();
        var desk=new Drawing.Rectangle(-920,-80,920,460);
        ui.LayoutDisplays(desk,new[]{new Drawing.Rectangle(0,0,920,460)},new Drawing.Point(-700,0));
        try{
            if(sample!=null){
                BitmapSource raster;
                using(var file=File.OpenRead(sample))raster=BitmapFrame.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                FlowCheck(raster.PixelWidth==1197 && raster.PixelHeight==1079,"Unexpected replay dimensions");
                raster=new FormatConvertedBitmap(raster,PixelFormats.Bgr32,null,0);raster.Freeze();
                var detached=Crop(raster,new Rect(0,0,raster.PixelWidth,raster.PixelHeight));
                ui.host.Width=raster.PixelWidth;ui.host.Height=raster.PixelHeight;
                var screen=new Drawing.Rectangle(0,0,raster.PixelWidth,raster.PixelHeight);
                ui.LayoutDisplays(screen,new[]{screen},new Drawing.Point(15,15));
                const string expected="иск Google работает Wind";
                int accepted=0;
                ui.testRegionAccepted=area=>{
                    FlowCheck(area.Width*area.Height<raster.PixelWidth*raster.PixelHeight,"ROI accepted a full-size frame");
                    accepted++;
                };
                foreach(var fixture in new[]{raster,detached})
                for(int i=0;i<4;i++){
                    int previousRegions=accepted;
                    if(ui.frozen!=null)ui.Dismiss(false);
                    ui.StartFrame(fixture);
                    if(i%2!=0)ui.SelectMode("type");
                    if(i>=2)await ui.recognition;
                    var watch=Stopwatch.StartNew();
                    var a=ui.View(new Point(171,384));var b=ui.View(new Point(375,384));
                    var from=i%2==0?a:b;var to=i%2==0?b:a;
                    if(hold){
                        ui.BeginDrag(MouseButton.Right,from,false,capturedAlt:false,capturedCtrl:false);ui.pointer=to;ui.MarkDrag();
                        await Task.Delay(175);watch.Restart();ui.ReleaseDrag(to);
                    }else ui.FlowDrag(from,to,savedModifiers:true);
                    try{await FlowUntil(()=>ui.picked!=null,"private replay partial selection");}
                    catch{
                        Console.WriteLine("Replay state: mode {0}, full {1}, accepted ROI {2}, ready word count {3}, pending release {4}",
                            ui.mode,ui.recognition.Status,accepted-previousRegions,ui.words.Count,ui.waitingForDrag);
                        throw;
                    }
                    FlowCheck(ui.picked==expected && !ui.marks.Data.Bounds.IsEmpty,"Unexpected text in private replay round "+(i+1)+": "+ui.picked);
                    if(!hold && i<2)FlowCheck(accepted==previousRegions+1,"Expected a regional reading in private replay round "+(i+1));
                    if(i<2)ui.FlowClick("Найти");else ui.FlowClick("Копировать");
                    Console.WriteLine("{0}, {1}, round {2}: {3} ms",fixture==raster?"Decoder":"Detached Bgr32",accepted>previousRegions?"ROI":"full",i+1,watch.ElapsedMilliseconds);
                }
                FlowCheck((hold || accepted>=4) && copies.Count==4 && copies.All(copy=>copy==expected) && requests.Count==4 &&
                    requests.All(r=>r.Item2==null && FlowParameter(r.Item1,"q")==expected) && ui.testEngineRequests==0,
                    "Private replay sinks disagreed with the selection");
                Console.WriteLine("PASS private raster: eight exact partial selections, {0} ROI accepted, four copy and four search sinks, no images or WebView",accepted);
                var controls=new[]{Tuple.Create(new Point(609,200),new Point(668,200),"Goog1e"),
                    Tuple.Create(new Point(712,353),new Point(763,353),"Goog1e"),
                    Tuple.Create(new Point(209,384),new Point(251,384),"Google")};
                foreach(bool fullReady in new[]{false,true})
                for(int i=0;i<controls.Length;i++){
                    var control=controls[i];
                    ui.Dismiss(false);ui.StartFrame(detached);
                    if(fullReady)await ui.recognition;
                    ui.FlowDrag(ui.View(fullReady?control.Item2:control.Item1),ui.View(fullReady?control.Item1:control.Item2),true,true);
                    await FlowUntil(()=>ui.picked!=null,"digit or letter control "+(i+1));
                    if(ui.picked!=control.Item3 && ui.pickedWords!=null)
                        Console.WriteLine("Control geometry: "+string.Join(" | ",ui.pickedWords.Select(word=>word.Text+":"+word.PeerText+":"+word.Bounds)));
                    FlowCheck(ui.picked==control.Item3,"Wrong digit or letter control "+(i+1)+": "+ui.picked);
                    ui.FlowClick("Найти");
                    FlowCheck(requests.Last().Item2==null && FlowParameter(requests.Last().Item1,"q")==control.Item3,
                        "Digit or letter control changed on submit");
                }
                Console.WriteLine("PASS six early/full controls: real 1 retained in query and link, real l restored in prose");
                return;
            }
            FlowCheck(Immediate.RepeatClick(40,44,41,44,42,44,170,new Drawing.Size(4,4),500) &&
                !Immediate.RepeatClick(40,44,48,44,42,44,170,new Drawing.Size(4,4),500) &&
                !Immediate.RepeatClick(40,44,41,44,42,44,501,new Drawing.Size(4,4),500),"cold click thresholds");
            Point first,last;
            var frame=FlowFixture(false,out first,out last);
            if(LocalOcr.Languages!=""){
                for(int pass=0;pass<4;pass++){
                    var fixture=FlowFixture(pass%2!=0,out first,out last);
                    var watch=Stopwatch.StartNew();
                    ui.StartFrame(fixture);
                    if(pass%2!=0)ui.SelectMode("type");
                    ui.FlowDrag(pass%2==0?first:last,pass%2==0?last:first,true);
                    try{await FlowUntil(()=>ui.picked!=null,"real OCR gesture");}
                    catch{
                        var output=ui.recognition.Status.ToString();
                        if(ui.recognition.IsFaulted)output+=" "+ui.recognition.Exception;
                        Console.WriteLine("OCR {0}, pointer {1}..{2}, photo {3}, forced {4}, frame hits {5}, words {6}",
                            output,first,last,ui.photo,ui.forced,ui.WordAt(first),string.Join(" | ",ui.words.Select(w=>w.Text+" "+w.Bounds)));
                        throw;
                    }
                    long usable=watch.ElapsedMilliseconds;
                    FlowCheck(ui.picked=="Windows Search" && !ui.marks.Data.Bounds.IsEmpty,"raster selection and highlight: "+ui.picked);
                    if(pass==0 && image!=null)ui.RenderFlowFixture(fixture,image);
                    if(pass==0)ui.FlowClick("Копировать");
                    if(pass==1)FlowCheck(ui.TextShortcut(Key.C,ModifierKeys.Control),"Ctrl+C route");
                    if(pass==2)ui.FlowClick("Найти");
                    if(pass==3)ui.FlowClick("Перевести");
                    Console.WriteLine("Raster {0}: {1} ms start to selection (mouse-up immediately)",pass+1,usable);
                }
                FlowCheck(copies.SequenceEqual(new[]{"Windows Search","Windows Search"}) && requests.Count==2 &&
                    requests.All(r=>r.Item2==null) && FlowParameter(requests[0].Item1,"q")=="Windows Search" &&
                    FlowParameter(requests[1].Item1,"text")=="Windows Search","raster copy/search/phrase output");
                Console.WriteLine("PASS real Windows OCR and WPF selection 4/4, clipboard sink 2/2, Google address sink 2/2");
            }else Console.WriteLine("SKIP real raster path, Windows OCR languages unavailable");

            int before=requests.Count;
            var start=new Point(55,90);var end=new Point(238,96);
            foreach(string query in new[]{"C++ & C#","50% + НДС","a?b=c&d=1#x","\\ \"цитата\"","first\nsecond",new string('a',1501),new string('q',4500),new string('q',4501)}){
                var supplied=ui.FlowDelay(frame);
                supplied.SetResult(new List<OcrWord>{FlowWord(query,0,48,76,200)});
                await FlowUntil(()=>ui.words.Count==1,"fixture search text");
                ui.FlowDrag(start,end,true);ui.FlowClick("Найти");
                if(query.Length<=4500){
                    before++;
                    FlowCheck(requests.Count==before && requests.Last().Item2==null &&
                        FlowParameter(requests.Last().Item1,"q")==query,"wrong Google query for length "+query.Length);
                }else FlowCheck(requests.Count==before,"over-length query sent");
            }
            Console.WriteLine("PASS exact query 7/7 with reserved characters, Unicode, newline and lengths to 4500; rejected 4501");
            var delay=ui.FlowDelay(frame);
            ui.SelectMode("translate");
            ui.FlowDrag(start,end,true);
            delay.SetResult(new List<OcrWord>{FlowWord("50% + НДС",0,48,76,200),FlowWord("MENU",1,540,76,90)});
            await FlowUntil(()=>requests.Count>before,"late phrase intent");
            FlowCheck(requests.Count==before+1 && ui.testEngineRequests==0 && requests.Last().Item2==null &&
                FlowParameter(requests.Last().Item1,"text")=="50% + НДС","late OCR sent screen translation or wrong phrase");
            ui.lang="ru";ui.picked="Поиск G009le в Windows";
            ui.Lookup(true);
            await FlowUntil(()=>requests.Count==before+2,"mixed selection translation");
            FlowCheck(FlowParameter(requests.Last().Item1,"tl")=="en" && ui.lang=="ru" &&
                FlowParameter(requests.Last().Item1,"text")==ui.picked,"translated a Russian phrase to Russian or altered the selection");

            delay=ui.FlowDelay(frame);ui.SelectMode("type");ui.FlowDrag(start,end,true);
            ui.zoom=2;ui.panX=-20;ui.panY=-60;ui.UpdateZoom();ui.RepaintSelection();
            delay.SetResult(new List<OcrWord>{FlowWord("same selection",0,48,76,200),FlowWord("wrong",1,88,120,110)});
            await FlowUntil(()=>ui.picked!=null,"late zoom selection");
            FlowCheck(ui.picked=="same selection" && ui.marks.Data.Bounds.Top>85,"late OCR reinterpreted pointer under zoom");
            ui.BeginDrag(MouseButton.Middle,new Point(400,200),false);
            ui.panX+=35;ui.panY+=24;ui.UpdateZoom();ui.RepaintSelection(true);
            ui.ReleaseDrag(new Point(435,224));
            FlowCheck(ui.picked=="same selection" && ui.marks.Data.Bounds.Top>109,"pan lost the selection or marks");
            ui.testClipboard=s=>{throw new InvalidOperationException();};ui.FlowClick("Копировать");
            FlowCheck(ui.picked=="same selection" && !ui.marks.Data.Bounds.IsEmpty,"clipboard failure lost selection");
            ui.testClipboard=copies.Add;ui.FlowClick("Копировать");
            FlowCheck(copies.Last()=="same selection","copy retry");

            before=requests.Count;
            foreach(string cancellation in new[]{"mode","new frame","close","privacy","engine error","partial OCR"}){
                delay=ui.FlowDelay(frame);
                ui.FlowDrag(start,end);
                if(cancellation=="mode")ui.SelectMode("type");
                if(cancellation=="new frame")ui.FlowDelay(frame);
                if(cancellation=="close")ui.CloseOverlay();
                if(cancellation=="privacy"){
                    ui.privateMode=true;ui.ApplyPrivacy();ui.privateMode=false;ui.ApplyPrivacy();
                }
                if(cancellation=="engine error")delay.SetException(new InvalidOperationException("OCR"));
                else if(cancellation=="partial OCR")delay.SetResult(new IncompleteOcrPage(new[]{FlowWord("Known word",0,548,76,180)}));
                else delay.SetResult(new List<OcrWord>());
                if(cancellation=="partial OCR")await FlowUntil(()=>ui.words.Count==1 && !ui.waitingForDrag,"partial OCR delivery");
                else await Task.Delay(45);
                FlowCheck(requests.Count==before && ui.picked==null,"stale/failed gesture: "+cancellation);
            }
            ui.FlowDrag(new Point(550,90),new Point(721,96),true);
            await FlowUntil(()=>!ui.waitingForDrag,"partial OCR selection");
            FlowCheck(ui.picked=="Known word" && requests.Count==before,"partial OCR hid an available word");
            Console.WriteLine("PASS late OCR intent, zoom and pan, retryable copy and 6 cancelled/failed gestures; known text survived partial OCR");

            var after=ui.FlowDelay(frame);
            after.SetResult(new List<OcrWord>{FlowWord("copy",0,48,76,200)});
            await FlowUntil(()=>ui.words.Count==1,"photo scene");
            var imageStart=new Point(610,306);var imageEnd=new Point(698,364);
            ui.SelectMode("type");ui.FlowDrag(imageStart,imageEnd);
            FlowCheck(requests.Count==before,"text mode miss used Lens");
            ui.SelectMode("frame");ui.FlowDrag(imageStart,imageEnd);
            await FlowUntil(()=>requests.Count==before+1,"automatic Lens image classification");
            FlowCheck(requests.Last().Item1==GoogleLens.Upload && requests.Last().Item2.Length>8,"Lens expected only after successful OCR miss");
            ui.BeginDrag(MouseButton.Right,start,false);ui.forced=true;
            ui.ReleaseDrag(end+new Vector(0,40));
            await FlowUntil(()=>requests.Count==before+2,"forced Alt+right over text");
            ui.BeginDrag(MouseButton.Right,imageStart,false);ui.confirmBox=true;
            ui.ReleaseDrag(imageEnd);
            FlowCheck(requests.Count==before+2 && ui.modifying,"Ctrl+right photo adjustment");
            ui.FlowClick("Искать");
            await FlowUntil(()=>requests.Count==before+3,"confirmed Lens");
            FlowCheck(requests.Last().Item2!=null,"confirmed Lens PNG");
            Console.WriteLine("PASS picture routing, local text miss, forced photo and confirmation; network blocked in harness");

            int checks=0;
            ui.previous=(IntPtr)1;ui.checkLetters=true;ui.translator=null;
            var corrected=new TaskCompletionSource<string>();
            ui.testSourceText=s=>{checks++;return corrected.Task;};
            ui.LayoutDisplays(desk,new[]{new Drawing.Rectangle(0,0,460,460),new Drawing.Rectangle(460,0,460,460)},new Drawing.Point(-700,0));
            ui.StartFrame(frame);ui.CancelRecognition();
            var panel=ui.PanelPixels;var other=new Rect(460,0,460,460);
            var panelReady=new TaskCompletionSource<List<OcrWord>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var otherReady=new TaskCompletionSource<List<OcrWord>>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.recognition=panelReady.Task;ui.displayRecognition[panel]=panelReady.Task;ui.displayRecognition[other]=otherReady.Task;
            ui.ReadWords(ui.version,panelReady.Task,panel);ui.ReadWords(ui.version,otherReady.Task,other);
            ui.SelectMode("type");
            panelReady.SetResult(new List<OcrWord>{FlowWord("cСa",0,48,76,200)});
            await FlowUntil(()=>ui.words.Count==1,"panel became usable before the second display");
            ui.FlowClick("Выделить всё");
            FlowCheck(ui.picked=="cСa" && checks==0,"all button crossed monitor or invoked UIA");
            otherReady.SetResult(new List<OcrWord>{FlowWord("Other screen",0,88,76,180)});
            await FlowUntil(()=>ui.words.Count==2,"second display ready");
            FlowCheck(ui.TextShortcut(Key.A,ModifierKeys.Control) && ui.picked=="cСa" && checks==0,"Ctrl+A invoked UIA");
            ui.FlowDrag(start,end,true);
            FlowCheck(checks==1 && ui.picked=="cСa","manual local letter correction");
            ui.privateMode=true;ui.ApplyPrivacy();
            var privateActions=(WrapPanel)ui.tips.Children.OfType<Border>().Last().Child;
            var captions=privateActions.Children.OfType<Button>()
                .Select(System.Windows.Automation.AutomationProperties.GetName).ToArray();
            FlowCheck(captions.SequenceEqual(new[]{Ui.T("Копировать"),Ui.T("Настроить перевод")}) && privateActions.Children.OfType<TextBlock>()
                .Any(label=>label.Text.Contains(Ui.T("Google отключён до выхода из ScreenPick."))) && ui.picked=="cСa","private text affordances");
            ui.privateMode=false;ui.ApplyPrivacy();
            var publicActions=(WrapPanel)ui.tips.Children.OfType<Border>().Last().Child;
            FlowCheck(publicActions.Children.OfType<Button>().Any(button=>
                System.Windows.Automation.AutomationProperties.GetName(button)==Ui.T("Найти")) &&
                ui.picked=="cСa","search did not return to the existing text selection");
            ui.privateMode=true;ui.ApplyPrivacy();
            ui.Lookup(false);
            FlowCheck(requests.Count==before+3,"private search");
            int oldCopies=copies.Count;
            ui.FlowClick("Копировать");
            await FlowUntil(()=>copies.Count==oldCopies+1,"clipboard fallback after letter-check budget");
            corrected.SetResult("сCа");
            FlowCheck(copies.Last()=="cСa","late letter correction replaced clipboard");
            ui.LayoutDisplays(desk,new[]{new Drawing.Rectangle(0,0,920,460)},new Drawing.Point(-700,0));
            ui.privateMode=false;ui.ApplyPrivacy();
            var ready=ui.FlowDelay(frame);
            ready.SetResult(new List<OcrWord>{FlowWord("cСa",0,48,76,200)});
            await FlowUntil(()=>ui.words.Count==1,"letter check fixture");
            corrected=new TaskCompletionSource<string>();
            ui.FlowDrag(start,end,true);ui.FlowClick("Найти");ui.FlowClick("Копировать");
            oldCopies=copies.Count;
            FlowCheck(ui.copyingText,"copy did not wait for the bounded letter check");
            ui.TextShortcut(Key.C,ModifierKeys.Control);
            corrected.SetResult("сCа");
            await FlowUntil(()=>copies.Count==oldCopies+1,"confirmed letter check copied exactly once");
            FlowCheck(checks==2 && copies.Last()=="сCа" && requests.Count==before+4 &&
                FlowParameter(requests.Last().Item1,"q")=="cСa","ready letter correction leaked into query or did not reach local copy");
            corrected=new TaskCompletionSource<string>();
            var later=ui.FlowDelay(frame);
            later.SetResult(new List<OcrWord>{FlowWord("cСa",0,48,76,200)});
            await FlowUntil(()=>ui.words.Count==1,"cancelled copy fixture");
            ui.FlowDrag(start,end,true);oldCopies=copies.Count;ui.FlowClick("Копировать");
            ui.SelectMode("type");corrected.SetResult("сCа");await Task.Delay(35);
            FlowCheck(copies.Count==oldCopies,"cancelled UIA copy reached the sink");
            Console.WriteLine("PASS limit to panel monitor, wait for local letter check, timeout and cancellation, no private navigation");
        }finally{ui.host.Close();}
    }

    internal static async Task CheckSingleScreenLanguage(){
        foreach(var language in LocalOcr.Languages.Split(new[]{", "},StringSplitOptions.RemoveEmptyEntries)){
            if(!language.StartsWith("ru",StringComparison.Ordinal) && !language.StartsWith("en",StringComparison.Ordinal))continue;
            string expected=language.StartsWith("ru",StringComparison.Ordinal)?"Параметры записи":"Windows Search";
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()){
                dc.DrawRectangle(Brushes.White,null,new Rect(0,0,400,108));
                dc.DrawText(new FormattedText(expected,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"),26,Brushes.Black,1.0),new Point(30,34));
            }
            var bitmap=new RenderTargetBitmap(400,108,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);bitmap.Freeze();
            var page=await LocalOcr.Read(bitmap,CancellationToken.None,true,language);
            FlowCheck(!(page is IncompleteOcrPage) && page.All(w=>w.Alternative==null) &&
                OcrSelection.Readable(page)==expected,"One-engine OCR fallback failed for "+language);
            Console.WriteLine("PASS single Windows engine {0}, usable text and no second hypothesis",language);
        }
    }

    internal static async Task CheckRasterFlow(){
        var ui=new Motion(false){desktop=true};
        ui.animate.IsChecked=false;ui.preload.IsChecked=false;
        ui.host.Width=700;ui.host.Height=360;ui.InitGestures();
        var screen=new Drawing.Rectangle(0,0,700,360);
        ui.LayoutDisplays(screen,new[]{screen},new Drawing.Point(250,181));
        ui.testUseRasterWithMock=true;
        var empty=new List<OcrWord>();
        ui.testGestureOcr=(frame,area,token)=>Task.FromResult(empty);
        int raster=0;
        ui.testRasterAccepted=()=>raster++;
        var sent=new List<Tuple<string,byte[]>>();
        var copied=new List<string>();
        ui.testNavigation=(url,png)=>{sent.Add(Tuple.Create(url,png));return Task.CompletedTask;};
        ui.testClipboard=copied.Add;
        const string caption="Recover this line";
        var typeface=new Typeface("Segoe UI");
        var at=new Point(210,165);
        var label=new FormattedText(caption,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,typeface,23,Brushes.White,1);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24,28,38)),null,new Rect(0,0,700,360));
            dc.DrawText(label,at);
            dc.DrawEllipse(Brushes.CornflowerBlue,null,new Point(485,270),26,22);
        }
        var bitmap=new RenderTargetBitmap(700,360,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);bitmap.Freeze();
        var a=label.BuildHighlightGeometry(at,2,1).Bounds;
        var b=label.BuildHighlightGeometry(at,caption.Length-2,1).Bounds;
        var first=new Point(a.Left+a.Width/3,a.Top+a.Height/2);
        var last=new Point(b.Right-b.Width/3,b.Top+b.Height/2);
        const string selected="cover this lin";
        try{
            await Task.Run(()=>PaddleOcr.Warm(CancellationToken.None));
            for(int i=0;i<2;i++){
                var full=ui.FlowDelay(bitmap);
                if(i==1)ui.SelectMode("type");
                full.SetResult(empty);
                var start=i==0?first:last;var end=i==0?last:first;
                ui.BeginDrag(MouseButton.Right,start,false,capturedAlt:false,capturedCtrl:false);
                var active=ui.gestureRead;int activeId=ui.requestId;
                ui.pointer=end;ui.MarkDrag();ui.ReleaseDrag(end);
                try{await FlowUntil(()=>ui.picked!=null,"selection with no Windows words");}
                catch{
                    var area=GestureArea(first,first,ui.PanelPixels,true);
                    var candidates=Task.Run(()=>ReadVisualArea(bitmap,area,first,false,Task.FromResult(empty),CancellationToken.None)).GetAwaiter().GetResult();
                    Console.WriteLine("Raster cue {0}; target {1} to {2}; aligned {3}",candidates.FoundBand,first,last,
                        string.Join(" | ",candidates.Words.Select(w=>w.Text+" "+w.Bounds)));
                    Console.WriteLine("Gesture {0}, request {1}/{2}, start {3}, end {4}, viewport {5}, task {6}",i,activeId,ui.requestId,
                        ui.anchor,end,ui.PanelPixels,active==null?"none":active.Visual.Status.ToString());
                    if(active!=null && active.Visual.Status==TaskStatus.RanToCompletion)
                        Console.WriteLine("Gesture aligned: "+string.Join(" | ",active.Visual.Result.Words.Select(w=>w.Text+" "+w.Bounds)));
                    throw;
                }
                FlowCheck(ui.picked==selected && ui.marks.Data.Bounds.Contains(first) && ui.marks.Data.Bounds.Contains(last),
                    "raster-only forward/reverse substring differs: "+ui.picked);
                if(i==0)ui.FlowClick("Найти");else ui.FlowClick("Копировать");
            }
            FlowCheck(raster==2 && sent.Count==1 && sent[0].Item2==null && FlowParameter(sent[0].Item1,"q")==selected &&
                copied.SequenceEqual(new[]{selected}),"raster-only searches and copies must use the highlighted substring");

            var wrong=ui.FlowDelay(bitmap);
            wrong.SetResult(new List<OcrWord>{FlowWord("Reccver",0,212,173,79),FlowWord("this",0,297,173,35),
                FlowWord("line",0,341,173,34)}.Select(w=>{
                    w.Bounds=new Rect(w.Bounds.X,w.Bounds.Y,w.Bounds.Width,17);
                    return w;
                }).ToList());
            await FlowUntil(()=>ui.words.Count==3,"whole frame with a wrong Windows reading");
            ui.FlowDrag(first,last,savedModifiers:true);
            await FlowUntil(()=>ui.picked!=null,"ready Windows reading compared with the raster");
            FlowCheck(raster==3 && ui.picked==selected,"ready Windows words overruled the correct raster range: "+ui.picked);
            ui.FlowClick("Копировать");

            var ready=ui.FlowDelay(bitmap);ready.SetResult(empty);
            ui.FlowDrag(new Point(471,259),new Point(497,278),savedModifiers:true);
            await FlowUntil(()=>sent.Count==2,"verified clean image miss");
            FlowCheck(sent[1].Item1==GoogleLens.Upload && sent[1].Item2!=null,"ordinary image missed by both local text paths");
            var cancelled=ui.FlowDelay(bitmap);cancelled.SetResult(empty);
            ui.FlowDrag(first,last,savedModifiers:true);ui.ClearSelection();
            await Task.Delay(90);
            FlowCheck(ui.picked==null && copied.Count==2 && sent.Count==2,"cancelled raster read restored the range or dispatched");
            Console.WriteLine("PASS independent raster text with empty and incorrect ready Windows OCR, clipped forward/reverse range, search/copy, cancellation and ordinary picture routing");
        }finally{ui.host.Close();}
    }

    // Original 920x628 bilingual screen crop. Exercise actual gesture refinement and
    // compare Unicode at each output sink without sending requests or changing the clipboard.
    internal static async Task CheckScriptSample(string path){
        var frame=new FormatConvertedBitmap(BitmapFrame.Create(new Uri(Path.GetFullPath(path))),PixelFormats.Bgr32,null,0);
        frame.Freeze();
        FlowCheck(frame.PixelWidth==920 && frame.PixelHeight==628,"Expected the original OCR sample");
        string[] expected={"The last train leaves at 7:45 PM.","Съешь ещё этих мягких французских булок.",
            "Error 0x80070005: Access denied.","Invoice AB-1739 / 4.75 kg",
            "Press and hold the button for three seconds.","Не закрывайте окно до окончания загрузки."};
        int[] centers={75,157,239,316,501,565};
        var ui=new Motion(false){desktop=true,checkLetters=true,lang="ru"};
        var requests=new List<Tuple<string,byte[]>>();
        var copies=new List<string>();
        ui.testNavigation=(url,png)=>{requests.Add(Tuple.Create(url,png));return Task.CompletedTask;};
        ui.testClipboard=copies.Add;
        ui.animate.IsChecked=ui.preload.IsChecked=false;
        ui.host.Width=frame.PixelWidth;ui.host.Height=frame.PixelHeight;ui.InitGestures();
        var screen=new Drawing.Rectangle(0,0,frame.PixelWidth,frame.PixelHeight);
        ui.LayoutDisplays(screen,new[]{screen},new Drawing.Point(80,70));
        try{
            foreach(string action in new[]{"Копировать","Найти","Перевести"})
            for(int i=0;i<expected.Length;i++){
                requests.Clear();copies.Clear();ui.StartFrame(frame);
                var words=await ui.recognition;
                int y=centers[i];
                var row=words.Where(w=>w.Bounds.Top<=y && w.Bounds.Bottom>=y).ToList();
                FlowCheck(row.Count>=2,"Missing words on row "+i);
                ui.FlowDrag(ui.View(new Point(row.Min(w=>w.Bounds.Left)+1,y)),
                    ui.View(new Point(row.Max(w=>w.Bounds.Right)-1,y)),savedModifiers:true);
                await FlowUntil(()=>ui.picked!=null || requests.Count>0,"script selection "+i);
                FlowCheck(ui.picked==expected[i],"Row "+i+" selected ["+ui.picked+"] expected ["+expected[i]+"]");
                ui.FlowClick(action);
                await FlowUntil(()=>requests.Count+copies.Count>0,"script output "+i);
                FlowCheck(ui.testEngineRequests==0 && (action=="Копировать"?
                    requests.Count==0 && copies.Single()==expected[i]:
                    copies.Count==0 && requests.Single().Item2==null &&
                    FlowParameter(requests[0].Item1,action=="Найти"?"q":"text")==expected[i]),action+" row "+i);
            }
            Console.WriteLine("Bilingual sample: 6 rows x copy/search/translate passed.");
        }finally{ui.host.Close();}
    }

    internal static async Task MeasureScriptGrid(string folder){
        var rows=File.ReadAllLines(Path.Combine(folder,"rows.tsv")).Select(s=>s.Split('\t')).ToList();
        FlowCheck(rows.Count==468 && rows.All(r=>r.Length==6),"Expected 18 images × 26 drag ranges");
        var ui=new Motion(false){desktop=true,checkLetters=true,lang="ru"};
        var outputs=new List<string>();
        ui.testNavigation=(url,png)=>{outputs.Add(png==null?"search "+FlowParameter(url,"q"):"<IMAGE>");return Task.CompletedTask;};
        ui.testClipboard=text=>outputs.Add("copy "+text);
        ui.animate.IsChecked=ui.preload.IsChecked=false;
        var screen=new Drawing.Rectangle(0,0,1100,1330);
        ui.host.Width=screen.Width;ui.host.Height=screen.Height;ui.InitGestures();
        ui.LayoutDisplays(screen,new[]{screen},new Drawing.Point(80,70));
        try{
            foreach(bool smooth in new[]{false,true}){
                int exact=0,total=0;
                foreach(var group in rows.GroupBy(r=>int.Parse(r[0]))){
                    if(smooth && group.Key!=0 && group.Key!=8 && group.Key!=16)continue;
                    var file=Path.GetFullPath(Path.Combine(folder,group.Key+".png"));
                    var frame=new FormatConvertedBitmap(BitmapFrame.Create(new Uri(file)),PixelFormats.Bgr32,null,0);
                    frame.Freeze();
                    foreach(var r in group){
                        outputs.Clear();ui.StartFrame(frame);
                        var page=await ui.recognition;
                        int line=int.Parse(r[1]),y=int.Parse(r[3]);
                        var first=ui.View(new Point(int.Parse(r[2]),y));
                        var last=ui.View(new Point(int.Parse(r[4]),y));
                        if(smooth){
                            ui.BeginDrag(MouseButton.Right,first,false,capturedAlt:false,capturedCtrl:false);
                            for(int j=1;j<=12;j++){
                                await Task.Delay(15);
                                ui.pointer=first+(last-first)*(j/12.0);ui.MarkDrag();
                            }
                            ui.ReleaseDrag(last);
                        }else ui.FlowDrag(first,last,savedModifiers:true);
                        await FlowUntil(()=>ui.picked!=null || outputs.Count>0 || !ui.waitingForDrag,"grid selection");
                        string sent=ui.picked;
                        if(sent!=null){
                            ui.FlowClick(smooth?"Найти":"Копировать");
                            await FlowUntil(()=>outputs.Count>0,"grid output");
                            FlowCheck(outputs.Single()==(smooth?"search ":"copy ")+sent,"Output differs from selection");
                        }else sent=outputs.SingleOrDefault()??"<NO TEXT>";
                        FlowCheck(ui.testEngineRequests==0,"Unexpected browser request");
                        string raw=string.Join(" ",page.Where(w=>Math.Floor((w.Bounds.Top-10)/50)==line)
                            .OrderBy(w=>w.Bounds.Left).Select(w=>w.Text));
                        if(sent==r[5])exact++;
                        total++;
                        Console.WriteLine("{0}\t{1}\t{2}\t{3}\t{4}\t{5}",smooth?"search":"copy",group.Key,line,r[5],
                            raw,sent.Replace("\r","").Replace("\n","|"));
                        ui.CancelRecognition();
                    }
                }
                Console.WriteLine("{0} exact {1}/{2}",smooth?"Search":"Copy",exact,total);
            }
        }finally{ui.host.Close();}
    }

    internal static async Task MeasureGestures(string suite){
        var ui=new Motion(false){desktop=true};
        var requests=new List<Tuple<string,byte[]>>();
        var copies=new List<string>();
        ui.testNavigation=(url,png)=>{requests.Add(Tuple.Create(url,png));return Task.CompletedTask;};
        ui.testClipboard=copies.Add;
        ui.animate.IsChecked=ui.preload.IsChecked=false;
        ui.InitGestures();
        try{
            var labels=new[]{"Новые вкладки в браузере","Показать окно настроек","Открыть папку загрузок","Расписание на пятницу",
                "Найти похожие товары","Select a different folder","Copy this link","Keep the window open",
                "Search results","Visual Studio Code","Обновить Telegram Desktop","Перезапустить Chrome",
                "Скачать Blender сегодня","Страница Apple Support","Платформа Linux доступна","Отключить Bluetooth",
                "Проверить WiFi адаптер","Команда git pull","Проект Kotlin работает","Настроить Cloudflare",
                "Ошибка в строке 128","Цена 1790 рублей","Файл report_2026.pdf","support@example.org",
                "Приложение v2.18.1","Настройки Alt+Enter","Сборка R1.8.0","Метка Play1ist",
                "Профиль user101","Нет подключения к сети","Фильтр для таблицы","How to install Node.js"};
            string[] fonts={"Segoe UI","Consolas","Arial","Cascadia Mono"};
            if(suite=="extra")labels=new[]{"Войти в систему","Рабочая область","Подключить устройство","Управление паролями",
                "Доступ к микрофону","Установить обновления","Быстрый запуск","Завершить сеанс",
                "Save changes","New private window","Share this page","About this app",
                "Go to definition","Open link in new tab","Show hidden files","Find next occurrence",
                "Настроить GitHub Copilot","Экспорт в Excel","Встреча в Zoom","Открыть Firefox",
                "Удалить Microsoft Edge","Включить Wi-Fi","Добавить в Steam","Загрузка через PowerShell",
                "Перейти к строке 320","Версия v1.0.4","Нажмите Ctrl+Shift+P","Архив notes_052.zip",
                "Пользователь dev007","name@domain.com","Порт 8080","Метка B1ueberry"};
            else if(suite=="holdout"){
                fonts=new[]{"Segoe UI","Tahoma","Calibri","Consolas"};
                labels=new[]{"Recent documents","Sign out of account","Clear browsing data","View all downloads",
                    "Open containing folder","Restore previous session","Paste as plain text","Manage profiles",
                    "Create an account","Related searches","Keyboard shortcuts","Edit display name",
                    "Отправить сообщение","Показать уведомления","Очистить историю","Свойства файла",
                    "Установить приложение","Восстановить пароль","Домашняя страница","Узнать подробнее",
                    "Добавить в избранное","Поиск по сайту","Скрыть подсказки","Добавить новый адрес",
                    "Публикация в Discord","Настройки Steam Deck","Обновление Windows","Установить Python",
                    "Сервис Apple Music","Формат JSON","Синхронизация с OneDrive","Голосовой ввод Google",
                    "Написать в WhatsApp","Подключить Bluetooth","Включить режим HDR","Расписание встреч Zoom",
                    "Вход в 18:35","Итого 1234 рубля","Build 19.0.7","Урок номер 77",
                    "Группа alpha302","Скопировать Ctrl+C","Shift+Tab","Письмо user@site.net",
                    "Документ index.html","Версия 3.0.1","Часть 12 из 39","Тестовая строка p1ugin"};
            }else if(suite!=null)throw new ArgumentException("Unknown gesture suite");
            const int width=1250,height=380,left=352,top=178;
            ui.host.Width=width;ui.host.Height=height;
            var rect=new Drawing.Rectangle(0,0,width,height);
            ui.LayoutDisplays(rect,new[]{rect},new Drawing.Point(15,15));
            int exact=0;
            var times=new List<long>();
            for(int i=0;i<labels.Length;i++){
                int font=14+i%4*2;
                var face=new Typeface(fonts[(i/3)%4]);
                for(int round=0;round<4;round++){
                    bool reverse=round%2!=0;
                    var fg=reverse?Brushes.Black:new SolidColorBrush(Color.FromRgb(185,187,200));
                    var bg=reverse?Brushes.White:new SolidColorBrush(Color.FromRgb(26,28,36));
                    var caption=new FormattedText(labels[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,font,fg,1);
                    var details=new FormattedText("Отчёт   Assembly  136.42    Изменено вчера в 19:08",CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,new Typeface("Segoe UI"),16,fg,1);
                    var visual=new DrawingVisual();
                    using(var dc=visual.RenderOpen()){
                        dc.DrawRectangle(bg,null,new Rect(0,0,width,height));
                        dc.DrawText(details,new Point(left,top-31));
                        dc.DrawText(caption,new Point(left,top));
                        dc.DrawText(details,new Point(left,top+31));
                        dc.DrawText(details,new Point(876,top));
                    }
                    var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                    bitmap.Render(visual);bitmap.Freeze();
                    var frame=new FormatConvertedBitmap(bitmap,PixelFormats.Bgr32,null,0);frame.Freeze();
                    requests.Clear();copies.Clear();ui.StartFrame(frame);
                    if(reverse)ui.SelectMode("type");
                    if(round>=2)await ui.recognition;
                    var a=ui.View(new Point(left+1.2,top+font*.66));
                    var b=ui.View(new Point(left+caption.Width-1.2,top+font*.66));
                    var timer=Stopwatch.StartNew();
                    ui.FlowDrag(reverse?b:a,reverse?a:b,savedModifiers:true);
                    await FlowUntil(()=>ui.picked!=null || requests.Count>0 || !ui.waitingForDrag,"gesture "+i);
                    times.Add(timer.ElapsedMilliseconds);
                    string value=ui.picked;
                    if(value==null){
                        Console.WriteLine("MISS {0} {1} {2}px {3} -> {4}",round,face.FontFamily.Source,font,labels[i],
                            requests.Count==0?"NO OUTPUT":"IMAGE");
                        FlowCheck(ui.testEngineRequests==0 && copies.Count==0,"unexpected dispatch "+i);
                        ui.CancelRecognition();await Task.Delay(35);continue;
                    }
                    FlowCheck(!ui.marks.Data.Bounds.IsEmpty,"missing text selection "+i);
                    if(round==0){await ui.recognition;await Task.Delay(25);}
                    FlowCheck(value==ui.picked,"late page changed selection "+i);
                    ui.FlowClick(round<2?"Найти":"Копировать");
                    await FlowUntil(()=>copies.Count+requests.Count>0,"dispatch "+i);
                    FlowCheck(ui.testEngineRequests==0 && (round<2?
                        requests.Count==1 && requests[0].Item2==null && FlowParameter(requests[0].Item1,"q")==value && copies.Count==0:
                        requests.Count==0 && copies.Count==1 && copies[0]==value),"action did not match selection "+i);
                    if(value==labels[i])exact++;
                    else Console.WriteLine("MISS {0} {1} {2}px {3} -> {4}",round,face.FontFamily.Source,font,labels[i],value);
                    ui.CancelRecognition();await Task.Delay(35);
                }
            }
            long first=times[0];times.RemoveAt(0);times.Sort();
            Console.WriteLine("Gesture exact {0}/{1}, first {2}ms, warm p50 {3}ms p95 {4}ms",
                exact,labels.Length*4,first,times[times.Count/2],times[(int)Math.Ceiling(times.Count*.95)-1]);
        }finally{ui.host.Close();}
    }

    internal static async Task MeasureScreenLines(){
        string[] phrases={
            "Approve access request", "Choose another output device", "Open notification preferences",
            "Keep current workspace", "Send a copy of the draft", "Scroll to the source table",
            "Dismiss the calendar entry", "Save the discussion locally", "Screen reader settings",
            "Проверь точность координат", "Сделай окно немного шире", "Выбери другую папку",
            "Найди строку состояния", "Убери отметку рядом с полем", "Запусти другую версию меню",
            "Новый раздел Video settings"
        };
        foreach(var group in new[]{Tuple.Create("Segoe UI",14),Tuple.Create("Corbel",16),Tuple.Create("Consolas",20)}){
            int total=0,before=0,after=0,gained=0,lost=0,checkedLines=0;
            foreach(bool dark in new[]{false,true}){
                const int width=560,step=38;
                int height=step*phrases.Length+25;
                var visual=new DrawingVisual();
                var starts=new List<Point>();var ends=new List<Point>();
                using(var dc=visual.RenderOpen()){
                    dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,width,height));
                    for(int i=0;i<phrases.Length;i++){
                        var origin=new Point(28,11+step*i);
                        var label=new FormattedText(phrases[i],CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                            new Typeface(group.Item1),group.Item2,dark?Brushes.WhiteSmoke:Brushes.Black,1);
                        dc.DrawText(label,origin);
                        var start=label.BuildHighlightGeometry(origin,0,1).Bounds;
                        var end=label.BuildHighlightGeometry(origin,phrases[i].Length-1,1).Bounds;
                        starts.Add(new Point(start.Left+start.Width*.5,start.Top+start.Height*.5));
                        ends.Add(new Point(end.Left+end.Width*.5,end.Top+end.Height*.5));
                    }
                }
                var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
                bitmap.Render(visual);bitmap.Freeze();
                var page=await LocalOcr.Read(bitmap,CancellationToken.None,true);
                for(int i=0;i<phrases.Length;i++){
                    var words=OcrSelection.Select(page,starts[i],ends[i],true,nearText:true,click:false);
                    var original=OcrSelection.Readable(words);
                    if(OcrSelection.NeedsConfirmation(words))checkedLines++;
                    var improved=OcrSelection.Readable(await Task.Run(()=>OcrSelection.Confirm(bitmap,words,CancellationToken.None)));
                    total++;
                    if(original==phrases[i])before++;
                    if(improved==phrases[i])after++;
                    if(original!=phrases[i] && improved==phrases[i])gained++;
                    if(original==phrases[i] && improved!=phrases[i])lost++;
                }
            }
            Console.WriteLine("{0} {1}px: Windows {2}/{3}, hybrid {4}/{3}, +{5} -{6}, confirmation eligible {7}",
                group.Item1,group.Item2,before,total,after,gained,lost,checkedLines);
        }
    }
}
