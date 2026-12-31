using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;

static class GesturePriorityTest {
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Dispatcher.BeginInvoke((Action)(async delegate{
            try{await Motion.CheckGesturePriority(args);app.Shutdown(0);}
            catch(Exception error){Console.Error.WriteLine(error);app.Shutdown(1);}
        }));
        return app.Run();
    }
}

sealed partial class Motion {
    static TaskCompletionSource<List<OcrWord>> PendingWords(){
        return new TaskCompletionSource<List<OcrWord>>(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    internal static async Task CheckGesturePriority(string[] args){
        var russianId=new[]{FlowWord("АВ-1739",0,20,20,80)};
        var latinId=new[]{FlowWord("AB-1739",0,20,20,80)};
        FlowCheck(!UseRasterReading(latinId,russianId) && !UseRasterReading(latinId,russianId,true) &&
            UseRasterReading(latinId,null) && UseRasterReading(latinId,latinId,true),
            "Do not switch an isolated serial to Latin on glyph shapes alone");
        var ui=new Motion(false){desktop=true};
        var requests=new List<Tuple<string,byte[]>>();
        var copies=new List<string>();
        ui.testNavigation=(url,png)=>{requests.Add(Tuple.Create(url,png));return Task.CompletedTask;};
        ui.testClipboard=copies.Add;
        ui.animate.IsChecked=false;ui.preload.IsChecked=false;
        ui.InitGestures();
        try{
            if(args.Length!=0){
                if(args.Length!=3 || args[0]!="--measure")throw new ArgumentException("--measure <1080|2160> <region|full>");
                int h=int.Parse(args[1],CultureInfo.InvariantCulture);
                if((h!=1080 && h!=2160) || (args[2]!="region" && args[2]!="full"))throw new ArgumentException("Unsupported measurement");
                await ui.MeasureGesturePriority(h,args[2]=="full");return;
            }
            Point first,last;
            var frame=FlowFixture(false,out first,out last);
            ui.SetTestScreen(frame.PixelWidth,frame.PixelHeight);
            FlowCheck(RecognitionDelay(true,true,2)==LightProfile.Lifetime &&
                RecognitionDelay(true,true,2,700)==LightProfile.Lifetime-700 &&
                RecognitionDelay(true,true,2,LightProfile.Lifetime)==380 &&
                RecognitionDelay(true,true,4)==RecognitionDelay(true,true,2) &&
                RecognitionDelay(true,true,8)==380 && RecognitionDelay(true,false,2)==380 &&
                RecognitionDelay(false,true,2)==95,"respect the remaining wave only on constrained systems");
            ui.activationKey="Win+Shift+S";ui.fromShortcut=true;ui.animate.IsChecked=true;
            ui.StartFrame(frame);
            var opening=ui.recognition;
            FlowCheck(opening!=null && !ui.ocrDemand.Task.IsCompleted,"opening capture must not force OCR");
            ui.SelectMode("type");
            FlowCheck(ui.recognition==opening && ui.ocrDemand.Task.IsCompleted,
                "explicit text request should bypass the wave without a second read");
            ui.Dismiss(false);
            ui.StartFrame(frame);
            ui.Btn("translate").RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=Mouse.MouseEnterEvent});
            FlowCheck(ui.ocrDemand.Task.IsCompleted==(MinWorkers<=4) && ui.mode=="frame" &&
                !ui.warmedOcr && !ui.translateScreenRequested && ui.translationWork==null && requests.Count==0,
                "anticipating text should only release a constrained local read");
            ui.Dismiss(false);
            ui.animate.IsChecked=false;
            ui.activationKey="Win+Shift+R";ui.fromShortcut=true;
            ui.StartFrame(frame);
            ui.activationKey=null;ui.fromShortcut=false;
            FlowCheck(ui.recognition==null && ui.ocrCancellation==null && ui.displayRecognition==null &&
                ui.mode=="video" && ui.videoBar.Visibility==Visibility.Visible,"video should not queue OCR");
            ui.SelectMode("type");
            var resumed=ui.recognition;
            FlowCheck(ui.frozen==frame && resumed!=null && ui.ocrDemand.Task.IsCompleted,
                "text after video should read the same frame immediately");
            ui.SelectMode("video");ui.SelectMode("frame");
            FlowCheck(ui.recognition==resumed,"switching modes should reuse a pending read");
            ui.Dismiss(false);
            FlowCheck(ui.recognition==null && ui.ocrCancellation==null,"dismiss should release pending video-to-text OCR");
            ui.StartFrame(frame);
            ui.privateMode=true;ui.useGoogleTranslation=true;
            ui.PrepareTranslationPress();
            FlowCheck(!ui.ocrDemand.Task.IsCompleted && !ui.warmedOcr,"private mode started a speculative read");
            ui.privateMode=false;
            ui.PrepareTranslationPress();
            FlowCheck(ui.ocrDemand.Task.IsCompleted && ui.warmedOcr && ui.mode=="frame" &&
                !ui.translateScreenRequested && ui.translationWork==null && ui.web==null && requests.Count==0,
                "press without a click must stay local and keep capture mode");
            ui.warmedOcr=false;
            var firstPass=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.translationOcrGate=firstPass;
            ui.recognition=PendingWords().Task;
            ui.PrepareTranslationPress();
            ui.PrepareTranslationPress();
            FlowCheck(!ui.warmedOcr && ui.translationWarmQueued && ui.mode=="frame" &&
                ui.translationWork==null && requests.Count==0,"large-frame press must wait for the first OCR pass");
            firstPass.SetResult(true);
            await FlowUntil(()=>ui.warmedOcr,"model startup after the first OCR pass");
            FlowCheck(ui.mode=="frame" && ui.translationWork==null && requests.Count==0,"model startup changed capture mode");
            var start=new Point(52,90);var end=new Point(124,90);
            var full=ui.FlowDelay(frame);var near=PendingWords();
            int reads=0;
            ui.testGestureOcr=(f,r,t)=>{
                FlowCheck(ReferenceEquals(f,frame) && r.Contains(start) && r.Width*r.Height<frame.PixelWidth*frame.PixelHeight,
                    "gesture must read a smaller area of the same frozen bitmap");
                ++reads;return near.Task;
            };
            ui.BeginDrag(MouseButton.Right,start,true);
            for(int i=0;i<25;i++){ui.pointer=end+new Vector(i*.1,0);ui.MarkDrag();}
            ui.pointer=end;ui.MarkDrag();
            near.SetResult(new List<OcrWord>{FlowWord("earlier",0,48,76,100)});
            await FlowUntil(()=>ui.marks.Data!=null && !ui.marks.Data.Bounds.IsEmpty,"regional highlight");
            var preview=ui.marks.Data.Bounds;
            full.SetResult(new List<OcrWord>{FlowWord("later",0,49,76,97)});
            await FlowUntil(()=>ui.words.Count==1,"full recognition completed during gesture");
            FlowCheck(ui.marks.Data.Bounds==preview && reads==1,"full OCR changed preview or movement started another recognition");
            ui.ReleaseDrag(end);
            FlowCheck(ui.picked=="earlier", "release changed the range already highlighted");
            ui.FlowClick("Копировать");
            FlowCheck(copies.SequenceEqual(new[]{"earlier"}) && requests.Count==0,"fast literal copy");

            full=ui.FlowDelay(frame);near=PendingWords();
            ui.SelectMode("type");ui.FlowDrag(end,start,true);
            near.SetResult(new List<OcrWord>{FlowWord("regional",0,48,76,100)});
            await FlowUntil(()=>ui.picked=="regional","backward regional release before display OCR");
            FlowCheck(!full.Task.IsCompleted && requests.Count==0,"ready range should not await the entire display");
            full.SetResult(new List<OcrWord>{FlowWord("different",0,48,75,104)});
            await FlowUntil(()=>ui.words.Count==1,"late full recognition published for future gestures");
            FlowCheck(ui.picked=="regional","late OCR changed accepted text");

            full=ui.FlowDelay(frame);near=PendingWords();
            var photoStart=new Point(650,305);var photoEnd=new Point(694,351);
            ui.testGestureOcr=(f,r,t)=>near.Task;
            ui.ocrCancellation=new CancellationTokenSource();
            ui.FlowDrag(photoStart,photoEnd,savedModifiers:true);
            near.SetResult(new List<OcrWord>());
            await Task.Delay(35);
            FlowCheck(requests.Count==0 && ui.waitingForDrag && !ui.warmedOcr,"empty nearby crop incorrectly confirmed Lens or warmed the model");
            FlowCheck(!ui.TextShortcut(Key.C,ModifierKeys.Control),"copy must not be queued for a pending miss");
            full.SetResult(new List<OcrWord>());
            await FlowUntil(()=>requests.Count==1,"authoritative automatic Lens miss");
            FlowCheck(requests[0].Item1==GoogleLens.Upload && requests[0].Item2!=null && !ui.warmedOcr,
                "Lens must require a ready full-display miss and must not warm the OCR model");

            full=ui.FlowDelay(frame);near=PendingWords();
            var nearToken=CancellationToken.None;
            ui.testGestureOcr=(f,r,t)=>{nearToken=t;return near.Task;};
            ui.FlowDrag(start,end,true);
            ui.SelectMode("type");
            FlowCheck(nearToken.IsCancellationRequested,"mode switch did not cancel nearby work");
            near.SetResult(new List<OcrWord>{FlowWord("obsolete",0,48,76,100)});
            full.SetResult(new List<OcrWord>());
            await Task.Delay(30);
            FlowCheck(ui.picked==null && requests.Count==1,"cancelled work changed selection or sent a request");

            full=ui.FlowDelay(frame);
            var areas=new List<Rect>();var extended=PendingWords();near=PendingWords();
            ui.testGestureOcr=(f,r,t)=>{areas.Add(r);return areas.Count==1?near.Task:extended.Task;};
            var distant=new Point(705,90);
            ui.FlowDrag(start,distant,true);
            FlowCheck(areas.Count==2 && !areas[0].Contains(distant) && areas[1].Contains(start) && areas[1].Contains(distant),
                "long drag should expand once to cover both endpoints");
            string[] terms={"near", "each", "other", "across", "the", "whole", "line"};
            extended.SetResult(terms.Select((term,index)=>FlowWord(term,0,48+index*103,76,98)).ToList());
            await FlowUntil(()=>ui.picked==string.Join(" ",terms),"extended region selection without full OCR");
            FlowCheck(!full.Task.IsCompleted,"extended region waited for full display");
            near.SetResult(new List<OcrWord>());full.SetResult(new List<OcrWord>());

            full=ui.FlowDelay(frame);ui.testGestureOcr=null;
            full.SetResult(new List<OcrWord>{FlowWord("alpha",0,48,76,100)});
            await FlowUntil(()=>ui.words.Count==1,"whole display for zoom test");
            ui.zoom=3;ui.UpdateZoom();
            Point a=ui.View(new Point(51,90)),b=a+new Vector(4,0);
            ui.FlowDrag(a,b);FlowCheck(ui.picked=="a","four DIPs must remain a drag even below three source pixels");
            ui.FlowDrag(b,a);FlowCheck(ui.picked=="a","reversed four DIP drag at high zoom");
            ui.FlowDrag(a,a+new Vector(2,0));FlowCheck(ui.picked=="alpha","two DIPs must remain a click");

            full=ui.FlowDelay(frame);near=PendingWords();
            var cropStart=new Point(393,90);var cropEnd=new Point(423,96);
            ui.testGestureOcr=(f,r,t)=>near.Task;
            ui.FlowDrag(cropStart,cropEnd,savedModifiers:true);
            near.SetResult(new List<OcrWord>{FlowWord("clipped at left side",0,136,76,360)});
            await Task.Delay(30);
            FlowCheck(ui.waitingForDrag && ui.picked==null,"partial selection accepted a word crossing the nearby crop safety margin");
            full.SetResult(new List<OcrWord>());
            await FlowUntil(()=>requests.Count==2,"full OCR settles ambiguous crop-edge gesture");

            var total=new Drawing.Rectangle(-460,0,920,460);
            ui.LayoutDisplays(total,new[]{new Drawing.Rectangle(0,0,460,460),new Drawing.Rectangle(460,0,460,460)},new Drawing.Point(-447,20));
            ui.StartFrame(frame);ui.CancelRecognition();
            var left=new Rect(0,0,460,460);var right=new Rect(460,0,460,460);
            var leftWords=PendingWords();var rightWords=PendingWords();near=PendingWords();
            ui.recognition=leftWords.Task;ui.displayRecognition[left]=leftWords.Task;ui.displayRecognition[right]=rightWords.Task;
            ui.ReadWords(ui.version,leftWords.Task,left);ui.ReadWords(ui.version,rightWords.Task,right);
            ui.FlowDrag(new Point(438,90),new Point(485,90),true);
            near.SetResult(new List<OcrWord>{FlowWord("near-left",0,431,76,25)});
            leftWords.SetResult(new List<OcrWord>{FlowWord("left",0,430,76,27)});
            await FlowUntil(()=>ui.words.Count==1,"first display ready");
            FlowCheck(ui.picked==null,"crossing the seam selected the first display alone");
            rightWords.SetResult(new List<OcrWord>{FlowWord("right",0,2,76,33)});
            await FlowUntil(()=>ui.picked!=null,"seam range ready");
            FlowCheck(ui.pickedWords.Select(w=>w.Text).SequenceEqual(new[]{"left","right"}) && requests.Count==2,
                "screen seam must keep physical coordinates and both words");

            ui.SetTestScreen(frame.PixelWidth,frame.PixelHeight);
            full=ui.FlowDelay(frame);near=PendingWords();
            ui.BeginDrag(MouseButton.Right,start,false);
            near.SetResult(new List<OcrWord>{FlowWord("alpha",0,48,76,100)});
            await FlowUntil(()=>ui.textDragSeen,"nearby text marked before endpoint leaves the word");
            var pastWord=new Point(310,96);
            ui.pointer=pastWord;ui.MarkDrag();
            full.SetResult(new List<OcrWord>());
            ui.ReleaseDrag(pastWord);
            await FlowUntil(()=>!ui.waitingForDrag,"full OCR miss after known text");
            FlowCheck(ui.picked==null && requests.Count==2,"a text gesture became an automatic Lens request after the endpoint left its known word");

            full=ui.FlowDelay(frame);ui.testGestureOcr=null;
            full.SetResult(new List<OcrWord>{FlowWord("alpha",0,48,76,100)});
            await FlowUntil(()=>ui.words.Count==1,"word at exact hit boundary");
            ui.FlowDrag(new Point(148,90),new Point(180,96));
            await FlowUntil(()=>!ui.waitingForDrag,"empty slice from a true word-edge hit");
            FlowCheck(ui.picked==null && requests.Count==2,"exact hit edge with an empty slice should never upload a PNG");

            full=ui.FlowDelay(frame);ui.SelectMode("type");
            var windowsWord=FlowWord("Fi1e",0,48,76,100);
            var confirmedWord=FlowWord("File",0,48,76,100);
            windowsWord.Alternative=confirmedWord;
            full.SetResult(new List<OcrWord>{windowsWord});
            await FlowUntil(()=>ui.words.Count==1,"select-all candidate ready");
            var textActions=ui.tips.Children[0];
            ui.FlowClick("QR-код");
            await FlowUntil(()=>ui.tips.Children.OfType<Border>().Select(pill=>pill.Child).OfType<WrapPanel>()
                .SelectMany(p=>p.Children.OfType<TextBlock>()).Any(t=>t.Text==Ui.T("QR-код не найден")),"QR miss on a text fixture");
            FlowCheck(ui.tips.Children.Contains(textActions),"QR miss removed text tools");
            ui.input.Text="typed search";
            FlowCheck(!ui.TextShortcut(Key.A,ModifierKeys.Control),"Ctrl+A intercepted a typed query");
            ui.input.Clear();
            await Task.Delay(2500);
            FlowCheck(ui.tips.Children.Count==1 && ui.tips.Children[0]==textActions,"expired QR notice removed text actions");
            ui.checkLetters=true;ui.previous=new IntPtr(1);
            int sourceChecks=0,modelChecks=0;
            ui.testSourceText=s=>{sourceChecks++;return Task.FromResult(s);};
            var confirmed=PendingWords();
            var modelToken=CancellationToken.None;
            ui.testGestureConfirm=(f,selected,t)=>{
                FlowCheck(ReferenceEquals(f,frame) && selected.Single()==windowsWord,"all-text confirmation replaced geometry inputs");
                ++modelChecks;modelToken=t;return confirmed.Task;
            };
            ui.FlowClick("Выделить всё");
            FlowCheck(ui.waitingForDrag && ui.picked==null && modelChecks==1,"all button should wait asynchronously for candidate confirmation");
            confirmed.SetResult(new List<OcrWord>{confirmedWord});
            await FlowUntil(()=>ui.picked=="File","confirmed button selection");
            FlowCheck(sourceChecks==0,"select all should not invoke UI Automation");
            confirmed=PendingWords();
            FlowCheck(ui.TextShortcut(Key.A,ModifierKeys.Control) && ui.waitingForDrag && modelChecks==2,"Ctrl+A uses the all-text confirmation path");
            ui.SelectMode("frame");
            FlowCheck(modelToken.IsCancellationRequested,"mode switch must cancel all-text confirmation");
            confirmed.SetResult(new List<OcrWord>{confirmedWord});
            await Task.Delay(30);
            FlowCheck(ui.picked==null && sourceChecks==0 && requests.Count==2,"obsolete all-text confirmation must not publish text or side effects");

            int copiesBefore=copies.Count;
            ui.checkLetters=false;ui.previous=IntPtr.Zero;
            confirmed=PendingWords();
            ui.FlowDrag(start,end,true);
            FlowCheck(ui.waitingForDrag && ui.marks.Data!=null && ui.picked==null,"mouse-up should show the confirmed range before the model completes");
            ui.input.Text="typed search";ui.input.SelectAll();
            FlowCheck(!ui.TextShortcut(Key.C,ModifierKeys.Control),"the selected search field owns Ctrl+C");
            ui.input.Clear();
            FlowCheck(ui.TextShortcut(Key.C,ModifierKeys.Control) && ui.TextShortcut(Key.C,ModifierKeys.Control) &&
                copies.Count==copiesBefore,"repeated Ctrl+C should queue one pending copy");
            confirmed.SetResult(new List<OcrWord>{confirmedWord});
            await FlowUntil(()=>copies.Count>copiesBefore,"copy queued after mouse-up");
            FlowCheck(copies.Count==copiesBefore+1 && copies.Last()=="File","copy should use the accepted model result once");

            full=ui.FlowDelay(frame);
            full.SetResult(new List<OcrWord>{windowsWord});
            await FlowUntil(()=>ui.words.Count==1,"candidate for cancelled queued copy");
            confirmed=PendingWords();
            ui.FlowDrag(start,end,true);
            FlowCheck(ui.TextShortcut(Key.C,ModifierKeys.Control),"copy queue for cancellation fixture");
            ui.ClearSelection();
            confirmed.SetResult(new List<OcrWord>{confirmedWord});
            await Task.Delay(30);
            FlowCheck(copies.Count==copiesBefore+1 && !ui.waitingForDrag && ui.picked==null,"cancelled model must not copy later");

            var keys=ModifierKeys.Alt|ModifierKeys.Control;
            FlowCheck(!GestureModifier(false,true,keys,ModifierKeys.Alt) && !GestureModifier(false,true,keys,ModifierKeys.Control) &&
                GestureModifier(true,false,ModifierKeys.None,ModifierKeys.Alt) && GestureModifier(true,false,ModifierKeys.None,ModifierKeys.Control) &&
                GestureModifier(null,true,keys,ModifierKeys.Alt) && !GestureModifier(null,false,keys,ModifierKeys.Control),
                "cold handoff needs recorded Alt/Ctrl, ordinary gestures need current modifiers");
            ui.BeginDrag(MouseButton.Right,start,false,capturedAlt:true,capturedCtrl:false);
            FlowCheck(ui.forced && !ui.confirmBox,"cold Alt without Ctrl should force an image without confirmation");
            ui.ClearSelection();
            ui.BeginDrag(MouseButton.Right,start,false,capturedAlt:false,capturedCtrl:true);
            FlowCheck(!ui.forced && ui.confirmBox,"cold Ctrl without Alt should preserve OCR and ask before an image");
            ui.ClearSelection();

            int beforePreview=requests.Count;
            ui.region=new Rect(120,80,160,90);
            ui.EditRegion(true);
            ui.privateMode=true;ui.ApplyPrivacy();
            var actions=(WrapPanel)ui.tips.Children.OfType<Border>().Last().Child;
            FlowCheck(actions.Children.OfType<Button>().Select(System.Windows.Automation.AutomationProperties.GetName)
                .SequenceEqual(new[]{Ui.T("Очистить")}) && actions.Children.OfType<TextBlock>().Any(t=>t.Text.Contains("Google")),
                "private preview offered search");
            FlowCheck(!ui.RecognitionFailure(false).Contains("Alt") && !ui.RecognitionFailure(true).Contains("Alt"),
                "private OCR suggested Lens");
            ui.FlowClick("Очистить");
            ui.privateMode=false;ui.ApplyPrivacy();
            FlowCheck(ui.region.IsEmpty && requests.Count==beforePreview && ui.RecognitionFailure(false).Contains("Alt"),
                "private preview sent an image or disabled ordinary Lens");

            full=ui.FlowDelay(frame);
            ui.ocrCancellation=new CancellationTokenSource();
            var hoverToken=ui.ocrCancellation.Token;
            full.SetResult(new List<OcrWord>{FlowWord("alpha",0,48,76,100)});
            await FlowUntil(()=>ui.words.Count==1,"published hover word");
            ui.UpdateHover(ui.View(start));
            FlowCheck(!ui.warmedOcr,"publishing OCR should not start a model warmup");
            var nextToWord=new Point(start.X,75);
            FlowCheck(ui.WordAt(nextToWord)==0,"hover fixture must be inside the selection tolerance");
            ui.UpdateHover(ui.View(nextToWord),true);
            FlowCheck(!ui.warmedOcr,"pointer outside word bounds should not warm the model");
            ui.UpdateHover(ui.View(start),true);
            FlowCheck(ui.warmedOcr,"idle pointer movement inside the word should warm the model");
            ui.CancelRecognition();
            FlowCheck(hoverToken.IsCancellationRequested,"closing recognition should cancel pending warmup");
            ui.SelectMode("type");
            ui.FlowDrag(photoStart,photoEnd,savedModifiers:true);
            await FlowUntil(()=>!ui.waitingForDrag,"empty area in text mode");
            FlowCheck(ui.tips.Children.OfType<Border>().Select(pill=>pill.Child).OfType<WrapPanel>()
                .SelectMany(p=>p.Children.OfType<Button>()).Any(button=>System.Windows.Automation.AutomationProperties.GetName(button)==Ui.T("QR-код")),
                "empty area removed text tools");
            ui.SelectMode("frame");
            var origin=new Point(100,140);
            ui.StepRegion(Key.Right,ModifierKeys.Shift,origin);
            ui.StepRegion(Key.Down,ModifierKeys.Shift|ModifierKeys.Control,origin);
            FlowCheck(ui.region==new Rect(100,140,1,10),"keyboard step must be one or ten pixels");
            ui.ZoomAt(new Point(400,200),120);
            ui.StepRegion(Key.Right,ModifierKeys.Shift,origin);
            FlowCheck(ui.region==new Rect(100,140,2,10),"keyboard region after zoom="+ui.region);
            ui.BeginDrag(MouseButton.Middle,photoStart,false);ui.ReleaseDrag(photoStart);
            ui.StepRegion(Key.Left,ModifierKeys.Shift|ModifierKeys.Control,origin);
            FlowCheck(ui.region==new Rect(92,140,8,10),"pan reset keyboard anchor");
            ui.ClearSelection();
            var edge=ui.View(new Point(3.2,12.2));
            ui.StepRegion(Key.Left,ModifierKeys.Shift|ModifierKeys.Control,edge);
            ui.StepRegion(Key.Right,ModifierKeys.Shift,edge);
            ui.StepRegion(Key.Up,ModifierKeys.Shift,edge);
            FlowCheck(ui.region==new Rect(1,11,2,1),"keyboard reversal at the screen edge="+ui.region);

            // Windows sees only the end of a line. The user drags backwards across the missing prefix.
            full=ui.FlowDelay(frame);
            full.SetResult(new List<OcrWord>{FlowWord("Code",0,142,76,65)});
            await FlowUntil(()=>ui.words.Count==1,"partial Windows line");
            var delayed=new TaskCompletionSource<RasterTextResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            ui.gestureRead=new GestureRead(new Rect(0,0,350,170),full.Task,delayed.Task,new CancellationTokenSource(),false);
            await ui.gestureRead.VisualLead;
            var from=new Point(201,90);
            var waiting=ui.EarlyGestureWords(from,start,ui.WordScreen(from),ui.WordScreen(start),false);
            FlowCheck(!waiting.IsCompleted,"the 45ms preview deadline must not truncate an unfinished line");
            var complete=new RasterTextResult();
            complete.Words.Add(FlowWord("Read",0,48,76,80));
            complete.Words.Add(FlowWord("Code",0,142,76,65));
            delayed.SetResult(complete);
            var recovered=await waiting;
            FlowCheck(recovered!=null && OcrSelection.Readable(recovered)=="Read Code","recover both ends on release");
            ui.CancelGestureRecognition();
            Console.WriteLine("PASS QR and OCR miss recovery, query focus, keyboard crop after zoom, pan and edge reversal");
            Console.WriteLine("PASS regional preview, late full OCR, both directions, bounded expansion, cancellation, Lens miss, click threshold, screen seam, select-all confirmation, pending copy and hover warmup");
        }finally{ui.host.Close();}
    }
    void SetTestScreen(int w,int h){
        host.Width=w;host.Height=h;
        var screen=new Drawing.Rectangle(0,0,w,h);
        LayoutDisplays(screen,new[]{screen},new Drawing.Point(2,2));
    }
    async Task MeasureGesturePriority(int height,bool full){
        if(LocalOcr.Languages=="")throw new InvalidOperationException("Windows OCR is required for measurement");
        int width=height*16/9;
        var visual=new DrawingVisual();
        var face=new Typeface("Segoe UI");
        var target=new Point(width/3.0+30,height/2.0+9);
        const string expected="Archive Search";
        var text=new FormattedText(expected,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,22,Brushes.White,1.0);
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(Brushes.Black,null,new Rect(0,0,width,height));
            for(int y=24;y<height-24;y+=38){
                if(Math.Abs(y-target.Y)<33)continue;
                for(int x=30;x<width-340;x+=410){
                    string line=y%3==0?"Экран Options Архив 09:42":y%2==0?"Address api/v3 status 200":"Settings panels and clipboard";
                    dc.DrawText(new FormattedText(line,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,20,Brushes.LightGray,1.0),new Point(x,y));
                }
            }
            dc.DrawText(text,target);
        }
        var fixture=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        fixture.Render(visual);fixture.Freeze();
        SetTestScreen(width,height);testFullDisplayOcr=full;
        var times=new List<long>();
        for(int i=0;i<9;i++){
            var watch=Stopwatch.StartNew();
            StartFrame(fixture);
            FlowDrag(View(target+new Vector(14,18)),View(target+new Vector(text.Width-14,18)),true,savedModifiers:true);
            for(int spin=0;spin<600 && picked==null;spin++)await Task.Delay(10);
            if(picked==null){
                Console.WriteLine("OCR {0}, photo {1}, forced {2}, localWaiting {3}, point {4}, anchor {5}, near {6}",recognition.Status,photo,
                    forced,waitingForDrag,target,anchor,string.Join(" | ",words.Where(w=>Math.Abs(w.Bounds.Y-target.Y)<40 &&
                        Math.Abs(w.Bounds.X-target.X)<350).Select(w=>w.Text+" "+w.Bounds)));
                if(recognition.IsFaulted)Console.WriteLine(recognition.Exception);
                throw new Exception("timed OCR gesture did not yield a range");
            }
            var elapsed=watch.ElapsedMilliseconds;
            bool entireReady=recognition.IsCompleted;
            FlowCheck(picked==expected,"timed fixture selected " + picked);
            times.Add(elapsed);
            Console.WriteLine("{0}x{1} {2} {3} {4}ms fullReady={5}",width,height,full?"full":"region",i,elapsed,entireReady);
            Dismiss(false);await Task.Delay(180);
        }
        var warm=times.Skip(1).OrderBy(n=>n).ToArray();
        Console.WriteLine("Cold {0}ms, warm median {1}ms, warm p95 {2}ms",times[0],(warm[3]+warm[4])/2,warm.Last());
    }
}
