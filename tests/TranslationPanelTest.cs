using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using Drawing=System.Drawing;

static class TranslationPanelTest {
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        try{
            if(args.Length>0 && args[0]=="--measure")
                Motion.MeasureTranslationPanel(int.Parse(args[1],CultureInfo.InvariantCulture),
                    int.Parse(args[2],CultureInfo.InvariantCulture),args.Length>3);
            else
                Motion.CheckTranslationPanel(args.FirstOrDefault());
            return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
        finally{app.Shutdown();}
    }
}

sealed partial class Motion {
    static void PanelCheck(bool condition,string message){
        if(!condition)throw new InvalidOperationException("Translation panel: "+message);
    }

    static BitmapSource BuildPanelFixture(int width,int height,bool dark,
        out List<OcrSelection.Block> blocks,out List<OcrWord> page,out string[] replies){
        blocks=new List<OcrSelection.Block>();page=new List<OcrWord>();
        var answers=new List<string>();
        var drawing=new DrawingVisual();
        var paper=dark?ColorBrush(Color.FromRgb(34,42,56)):ColorBrush(Color.FromRgb(247,249,252));
        var card=dark?ColorBrush(Color.FromRgb(42,51,66)):Brushes.White;
        var writing=dark?Brushes.White:Brushes.Black;
        var accent=dark?Brushes.LightSkyBlue:Brushes.DarkBlue;
        using(var canvas=drawing.RenderOpen()){
            canvas.DrawRectangle(paper,null,new Rect(0,0,width,height));
            int cols=width>=1600?3:2;
            double gap=12,left=24,column=(width-48-gap*(cols-1))/cols;
            for(int k=0;k<cols;k++){
                double x=left+k*(column+gap);
                canvas.DrawRectangle(card,null,new Rect(x,120,column,Math.Min(704,height-130)));
                canvas.DrawRectangle(accent,null,new Rect(x+column-18,142,5,5));
                canvas.DrawRectangle(paper,null,new Rect(x+3,180,column-6,1));
                for(int row=0;row<14;row++){
                    double y=138+row*40;
                    if(y>height-14)break;
                    string source=row==0?"Workspace overview":row==1?"Public settings":
                        row%2==0?"Show activity for this section":"Read the selected network options";
                    string answer=row==0?"Обзор рабочего пространства":row==1?"Общие настройки":
                        row%2==0?"Показать действия в этом разделе":"Прочитать параметры выбранной сети";
                    double cursor=x+14;
                    var words=new List<OcrWord>();
                    foreach(string text in source.Split(' ')){
                        var line=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                            new Typeface(new FontFamily("Segoe UI"),FontStyles.Normal,
                                row==0?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal),
                            row==0?23:17,row==1?accent:writing,1.0);
                        var at=new Point(cursor,y);
                        canvas.DrawText(line,at);
                        words.Add(new OcrWord{Text=text,Bounds=line.BuildGeometry(at).Bounds,Line=blocks.Count});
                        cursor+=line.Width+5;
                    }
                    var bounds=words.Aggregate(Rect.Empty,(box,word)=>Rect.Union(box,word.Bounds));
                    page.AddRange(words);
                    blocks.Add(new OcrSelection.Block{Text=source,Words=words,Bounds=bounds,RowHeight=bounds.Height,Rows=1});
                    answers.Add(answer);
                }
            }
        }
        var image=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        image.Render(drawing);image.Freeze();replies=answers.ToArray();return image;
    }

    void SetPanelFixture(BitmapSource frame,List<OcrWord> page,double scale,bool second=false){
        desktop=true;
        animate.IsChecked=false;preload.IsChecked=false;
        host.Width=frame.PixelWidth/scale;host.Height=frame.PixelHeight/scale;
        var screen=new Drawing.Rectangle(0,0,frame.PixelWidth,frame.PixelHeight);
        int split=frame.PixelWidth/2;
        var screens=second?new[]{new Drawing.Rectangle(0,0,split,frame.PixelHeight),
            new Drawing.Rectangle(split,0,frame.PixelWidth-split,frame.PixelHeight)}:new[]{screen};
        LayoutDisplays(screen,screens,new Drawing.Point(second?split+40:40,40));
        StartFrame(frame);
        CancelRecognition();
        words=page;
        dock.Opacity=1;
        LayoutPanelFixture();
    }
    FrameworkElement LayoutPanelFixture(){
        var root=(FrameworkElement)host.Content;
        root.Measure(new Size(host.Width,host.Height));
        root.Arrange(new Rect(0,0,host.Width,host.Height));
        root.UpdateLayout();return root;
    }

    void RenderPanelFixture(string folder,string name){
        if(string.IsNullOrEmpty(folder))return;
        var root=LayoutPanelFixture();
        var raster=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
        raster.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(raster));
        using(var stream=File.Create(System.IO.Path.Combine(folder,name+".png")))encoder.Save(stream);
    }

#if !TRANSLATION_PANEL_BEFORE
    void CheckTranslationPopup(string folder,bool compact){
        var popup=CreateTranslationMenu(compact);
        StyleTranslationPopup(popup);
        popup.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        popup.Arrange(new Rect(popup.DesiredSize));
        popup.UpdateLayout();
        var choices=popup.Items.OfType<MenuItem>().ToList();
        var selected=choices.Last();
        PanelCheck(choices.Count==(compact?6:2) && choices.All(i=>i.ActualHeight>=34 && i.Focusable) &&
            choices[choices.Count-2].IsChecked && !selected.IsChecked &&
            ((FrameworkElement)selected.Template.FindName("tick",selected)).Visibility==Visibility.Hidden &&
            translationLanguageButton.FocusVisualStyle!=null,"menu geometry, selected language and keyboard focus");
        if(folder==null)return;
        var image=new RenderTargetBitmap((int)popup.ActualWidth,(int)popup.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(popup);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create(System.IO.Path.Combine(folder,compact?"more.png":"language.png")))encoder.Save(stream);
    }
#endif

    static OcrSelection.Block PanelTestCard(Rect box){
        return new OcrSelection.Block{Bounds=box,RowHeight=box.Height,Rows=1,Text="Caption"};
    }

    internal static void CheckTranslationPanel(string artifact){
        if(artifact!=null)Directory.CreateDirectory(artifact);
        var ui=new Motion(false);ui.InitGestures();
        try{
            List<OcrSelection.Block> blocks;
            List<OcrWord> page;
            string[] answers;
            var fixture=BuildPanelFixture(1220,760,false,out blocks,out page,out answers);
            ui.SetPanelFixture(fixture,page,1);
            ui.translator=null;
            ui.offline=true;
            ui.SelectMode("translate");
            PanelCheck(ui.CreateTranslationMenu(false).Items.OfType<MenuItem>().Count()==2,
                "unexpected offline language options");
            var setup=(WrapPanel)ui.tips.Children.OfType<Border>().Single().Child;
            PanelCheck(ui.translationWork==null && !ui.CanRetryTranslation && !ui.translateScreenRequested &&
                setup.Children.OfType<TextBlock>().Single().Text.Contains(Ui.T("Google отключён в настройках приватности.")) &&
                setup.Children.OfType<Button>().Any(b=>AutomationProperties.GetName(b)==Ui.T("Настроить перевод")),
                "offline screen must explain privacy and lead to the download");
            ui.RenderPanelFixture(artifact,"offline");
            ui.offline=false;
            ui.localSession=true;
            ui.ApplyPrivacy();
            PanelCheck(ui.TranslationRestriction==Ui.T("Google отключён до выхода из ScreenPick."),"session message");
            ui.localSession=false;
            ui.sourceApp="Example";ui.localApps.Add("Example");
            ui.ApplyPrivacy();
            PanelCheck(ui.TranslationRestriction==Ui.T("Google отключён для этого приложения.") && ui.NeedsTranslationPack,"app restriction");
            ui.localApps.Clear();
            ui.ApplyPrivacy();
            PanelCheck(ui.translationWork==null && ui.translationSetup && ui.CanRetryTranslation,
                "changing privacy must not send the current frame");
            ui.ClearSelection();
#if !TRANSLATION_PANEL_BEFORE
            ui.translateScreenRequested=true;
            ui.RefreshTranslationPanel("ru");
            PanelCheck(ui.translationStatusNote!=null && ui.translationStatusNote.Parent==ui.tips &&
                ui.translationStatusLabel.Text==Ui.T("Распознаю текст…") && !ui.translationStatusNote.IsHitTestVisible &&
                AutomationProperties.GetLiveSetting(ui.translationStatusLabel)==AutomationLiveSetting.Polite,
                "no visible, accessible OCR feedback while waiting for Windows");
            ui.MarkTranslationStarted();
            PanelCheck(ui.translationStatusNote.Parent==ui.tips && ui.translationStatusLabel.Text==Ui.T("Перевожу через Google…"),
                "the first request still shows OCR");
            ui.SetTranslationPanelPeek(true);
            PanelCheck(ui.translationStatusNote.Visibility==Visibility.Hidden,"status left on the original during peek");
            ui.SetTranslationPanelPeek(false);
            ui.localSession=true;
            ui.ApplyPrivacy();
            PanelCheck(!ui.panelRetry && !ui.translationLanguageButton.IsEnabled && !ui.translateScreenRequested &&
                ui.translationStatusLabel.Text==Ui.T("Перевод остановлен в локальном режиме"),
                "offline mode must stop translation before the first reply");
            ui.localSession=false;
            ui.ApplyPrivacy();
            PanelCheck(ui.panelRetry && ui.translationLanguageButton.IsEnabled &&
                ui.translationWork==null && !ui.translateScreenRequested,
                "re-enabling Google should restore retry on the same frame without sending text");
            ui.offline=true;ui.ApplyPrivacy();
            PanelCheck(!ui.panelRetry && !ui.translationLanguageButton.IsEnabled,
                "blocking Google again must disable retry on the stopped panel");
            ui.offline=false;ui.ApplyPrivacy();
            ui.ClearSelection();
#endif
            ui.mode="frame";
            var pending=new string[answers.Length];
            using(var work=new CancellationTokenSource()){
                ui.translationWork=work;
                ui.ShowTranslation(blocks,pending,"ru");
                ui.RenderPanelFixture(artifact,"pending");
#if !TRANSLATION_PANEL_BEFORE
                var bar=ui.translationPanel;
                var whole=ui.TranslationPanelBounds;
                PanelCheck(!whole.IsEmpty && ui.translationStopButton.Visibility==Visibility.Visible &&
                    ui.translationRetryButton.Visibility==Visibility.Hidden,"only the busy action should be visible");
                PanelCheck(AutomationProperties.GetAutomationId(ui.translationCloseButton)=="ScreenTranslation.Close" &&
                    !AutomationProperties.GetHelpText(ui.translationStopButton).Any(char.IsDigit),"accessible close and text-only state");
                ui.holdTranslationActivity=true;
                ui.UpdateTranslationPanel("ru",false,false,true);
                PanelCheck(ui.TranslationPanelBounds==whole && ui.translationRetryButton.Visibility==Visibility.Hidden,
                    "retry appeared under the resting pointer");
                ui.holdTranslationActivity=false;
                ui.UpdateTranslationPanel("ru",true,false,false);
                pending[0]=blocks[0].Text;
                ui.ShowTranslation(blocks,pending,"ru");
                PanelCheck(ui.translationStatusNote.Parent==ui.tips && ui.translationStatusLabel.Text==Ui.T("Перевожу через Google…"),
                    "an untranslated label hid the progress message");
#else
                Console.WriteLine("BASELINE counters on busy panel: "+ui.tips.Children.OfType<Border>()
                    .Select(b=>b.Child).OfType<WrapPanel>().SelectMany(p=>p.Children.OfType<TextBlock>())
                    .Any(t=>t.Text.Any(char.IsDigit)));
#endif
                pending[0]=answers[0];
                ui.ShowTranslation(blocks,pending,"ru");
                ui.RenderPanelFixture(artifact,"first");
#if !TRANSLATION_PANEL_BEFORE
                PanelCheck(ReferenceEquals(bar,ui.translationPanel) && whole==ui.TranslationPanelBounds &&
                    ui.translationCloseButton.IsEnabled && ui.translationStatusNote.Parent==null &&
                    ui.translationStopButton.Visibility==Visibility.Visible,"the first translation should replace the message and keep stop");
                var mark=ui.ink.Children.OfType<Border>().First();
                ui.ShowTranslation(blocks,pending,"ru");
                PanelCheck(ReferenceEquals(mark,ui.ink.Children.OfType<Border>().First()),"an unchanged answer recreated an overlay");
                var before=ui.TranslationPanelBounds;
                ui.SetTranslationPanelOverflow(true);
                PanelCheck(ui.TranslationPanelBounds==before &&
                    AutomationProperties.GetHelpText(ui.translationDetailsButton)==Ui.T("Часть перевода доступна во всём тексте"),
                    "overflow must be visible without expanding the toolbar");
#endif
                ui.translationWork=null;
            }
            ui.PaintTranslation("ru");
            ui.RenderPanelFixture(artifact,"partial");
            ui.ShowTranslation(blocks,answers,"ru");
            ui.RenderPanelFixture(artifact,"ready");
#if !TRANSLATION_PANEL_BEFORE
            ui.CheckTranslationPopup(artifact,false);
            ui.CheckTranslationPopup(artifact,true);
#endif
            ui.translationDetails=true;
            ui.PaintTranslation("ru");
            ui.RenderPanelFixture(artifact,"details");
#if !TRANSLATION_PANEL_BEFORE
            var field=ui.translationDetailsField;
            PanelCheck(ui.translationDetailsLabel.Text==(Ui.Russian?"К экрану":"On screen") && ui.translationDetailsButton.Tag==null &&
                field.ContextMenu.Items.Count==2 && field.ContextMenu.Template==ui.host.FindResource("TranslationMenu"),
                "details must have an unambiguous exit and themed context menu");
            PanelCheck(field!=null && answers.All(answer=>field.Text.Contains(answer)) &&
                field.Text.Contains(blocks[0].Text),"missing readable selected details");
            field.Select(0,Math.Min(8,field.Text.Length));
            string selection=field.SelectedText;
            ui.PaintTranslation("ru");
            PanelCheck(ReferenceEquals(field,ui.translationDetailsField) && ui.TranslationDetailsSelection==selection,
                "details selection was lost at a repaint");
            ui.SetTranslationPanelPeek(true);
            PanelCheck(ui.TranslationPanelBounds.IsEmpty && ui.TranslationDetailsSelection==null &&
                ui.translationPanel.Visibility==Visibility.Hidden && ui.translationDetailsPanel.Visibility==Visibility.Hidden,
                "hidden panels still reserve focus or geometry");
            ui.SetTranslationPanelPeek(false);
            PanelCheck(ui.TranslationDetailsSelection==selection,"peek lost the details selection");
            const string unique="Уникальный фрагмент для копии";
            ui.PlaceTranslationDetails(ui.PanelArea,unique);
            field.Select(0,unique.Length);
            ui.PlaceTranslationDetails(ui.PanelArea,"Новый перевод выше.\r\n"+unique);
            string copied=null;
            ui.testScreenClipboard=text=>copied=text;
            ui.CopyScreenTranslation();
            PanelCheck(copied==unique,"a partial reply changed which text the toolbar copies");
            ui.PlaceTranslationDetails(ui.PanelArea,unique+" — "+unique);
            PanelCheck(ui.TranslationDetailsSelection==null,"ambiguous moved detail selection stayed active");

            foreach(double scale in new[]{1.0,1.25,1.5,2.0}){
                ui.ForgetTranslation();
                ui.SetPanelFixture(fixture,page,scale,second:true);
                ui.ShowTranslation(blocks,answers,"ru");
                ui.LayoutPanelFixture();
                PanelCheck(ui.PanelArea.Contains(ui.TranslationPanelBounds),"toolbar outside active display at scale "+scale+
                    ": "+ui.TranslationPanelBounds+" vs "+ui.PanelArea+" compact="+ui.translationMoreButton.Visibility);
                PanelCheck(!ui.TranslationPanelBounds.IntersectsWith(new Rect(0,0,ui.PanelArea.Left-1,ui.host.Height)),
                    "toolbar crossed the display seam at scale "+scale);
                PanelCheck(ui.translationCloseButton.IsEnabled &&
                    (scale<1.5 || ui.translationMoreButton.Visibility==Visibility.Visible) &&
                    (scale!=1 || ui.translationFullActions.Visibility==Visibility.Visible),
                    "toolbar lacks close or uses the wrong action layout at scale "+scale);
            }
            ui.RenderPanelFixture(artifact,"compact");
            CheckPanelPaperBoundaries();
            ui.CheckPhotoCaptions();
            Console.WriteLine("PASS stable toolbar, accessible controls, details selection, peek, four scales and two displays");
#else
            ui.translationDetails=false;
            ui.SetPanelFixture(fixture,page,1.5,second:true);
            ui.ShowTranslation(blocks,answers,"ru");
            ui.RenderPanelFixture(artifact,"compact");
#endif
        }finally{ui.CancelRecognition();ui.host.Close();}
    }

#if !TRANSLATION_PANEL_BEFORE
    void CheckPhotoCaptions(){
        foreach(string tone in new[]{"dark","light","dusk"}){
            bool dark=tone=="dark";
            ForgetTranslation();
            var visual=new DrawingVisual();
            var words=new List<OcrWord>();
            var paper=dark?new LinearGradientBrush(Color.FromRgb(20,35,64),Color.FromRgb(76,90,105),0):
                tone=="dusk"?new LinearGradientBrush(Color.FromRgb(110,120,140),Color.FromRgb(175,186,207),0):
                new LinearGradientBrush(Colors.White,Color.FromRgb(168,185,197),0);
            var ink=dark?Brushes.White:Brushes.Black;
            using(var g=visual.RenderOpen()){
                g.DrawRectangle(paper,null,new Rect(0,0,1200,720));
                g.DrawRectangle(ink,null,new Rect(520,270,250,160));
                g.DrawRectangle(ink,null,new Rect(302,322,3,10));
                foreach(string text in new[]{"West","coast"}){
                    var line=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"),44,ink,1);
                    var at=new Point(words.Count==0?176:326,300);
                    g.DrawText(line,at);
                    words.Add(new OcrWord{Text=text,Bounds=line.BuildGeometry(at).Bounds,Line=1});
                }
            }
            var image=new RenderTargetBitmap(1200,720,96,96,PixelFormats.Pbgra32);
            image.Render(visual);image.Freeze();
            var area=Rect.Union(words[0].Bounds,words[1].Bounds);
            var block=new OcrSelection.Block{Text="West coast",Bounds=area,RowHeight=area.Height,Rows=1,Words=words};
            var blocks=new List<OcrSelection.Block>{block};
            SetPanelFixture(image,words,1.25);
            var prepared=new CaptionBatch();
            var display=PanelPixels;
            var pending=new string[blocks.Count];
            bool cancelled=false;
            try{prepared.Prepare(image,display,blocks,pending,new CancellationToken(true));}
            catch(OperationCanceledException){cancelled=true;}
            PanelCheck(cancelled && prepared.Ready.Count==0,"cancelled photo sampled");
            System.Threading.Tasks.Task.Run(()=>prepared.Prepare(image,display,blocks,pending,CancellationToken.None)).GetAwaiter().GetResult();
            PanelCheck(prepared.Ready[block].Caption!=null && prepared.Ready[block].Caption.IsFrozen,"missing or mutable caption on "+tone);
            var scratch=prepared.Small;
            captions=prepared;
            ShowTranslation(blocks,new[]{"Берег"},"ru");
            var style=translationStyles[block];
            var card=translationCards[block].Card;
            if(SystemParameters.HighContrast){
                PanelCheck(style.Caption==null && !(card.Background is ImageBrush),"high contrast lost the panel");
                continue;
            }
            PanelCheck(style==prepared.Ready[block] && card.Background is ImageBrush && ((TextBlock)card.Child).Foreground==ink,"caption contrast or worker result lost");
            var patch=style.Caption;
            var bounds=style.CaptionPixels;
            int w=patch.PixelWidth,h=patch.PixelHeight;
            var region=new Int32Rect((int)bounds.Left,(int)bounds.Top,w,h);
            var pixels=new int[w*h];var original=new int[w*h];
            image.CopyPixels(region,original,w*4,0);
            patch.CopyPixels(pixels,w*4,0);
            int marker=(326-region.Y)*w+303-region.X;
            PanelCheck(PixelDistance(pixels[marker],original[marker])==0,"icon between words was erased");
            int removed=0,ghosts=0;
            for(int i=0;i<pixels.Length;i++){
                if(PixelDistance(original[i],pixels[i])>200)removed++;
                if(i%w+region.X<295 && (dark?CaptionLight(pixels[i])>110:CaptionLight(pixels[i])<(tone=="dusk"?110:140)))ghosts++;
            }
            PanelCheck(removed>400 && ghosts==0,"old ink remains or the original changed");
            var extended=View(Rect.Union(bounds,new Rect(520,320,30,10)));
            PanelCheck(!CaptionFits(style,extended),"unreadable text beyond the original line");
            ShowTranslation(blocks,new[]{"Западное побережье страны"},"ru");
            var longer=translationCards[block];
            PanelCheck(translationStyles[block].Caption==patch && (longer.Bounds.Right<=View(new Point(520,320)).X ||
                !(longer.Card.Background is ImageBrush)),
                "extended label lost its contrast or regenerated the patch");
            ShowTranslation(blocks,new[]{"Берег"},"ru");
            PeekTranslation(true);PeekTranslation(false);
            PanelCheck(((ImageBrush)translationCards[block].Card.Background).ImageSource==patch,"peek regenerated the patch");
            ForgetTranslation(true);
            PanelCheck(scratch!=null && captions.Small==scratch && translationStyles.Count==0,"language change discarded scratch space or kept old labels");
            ForgetTranslation();
            PanelCheck(captions.Small==null && captions.Large==null && captions.Pixels==0 && captions.Ready.Count==0 &&
                translationStyles.Count==0,"caption buffer survived close");
        }
        Console.WriteLine("PASS gradient captions, old ink, icon, contrast beyond source, peek and cleanup");
    }

    static void CheckPanelPaperBoundaries(){
        foreach(bool dark in new[]{false,true}){
            var visual=new DrawingVisual();
            var paper=dark?ColorBrush(Color.FromRgb(37,45,52)):Brushes.White;
            var background=dark?ColorBrush(Color.FromRgb(27,34,41)):ColorBrush(Color.FromRgb(246,247,249));
            var trim=dark?Brushes.White:Brushes.Black;
            using(var canvas=visual.RenderOpen()){
                canvas.DrawRectangle(background,null,new Rect(0,0,420,180));
                canvas.DrawRectangle(paper,null,new Rect(30,26,196,110));
                canvas.DrawRectangle(trim,null,new Rect(138,43,1,77));
                canvas.DrawRectangle(trim,null,new Rect(70,75,22,5));
                canvas.DrawRectangle(trim,null,new Rect(50,96,162,1));
            }
            var image=new RenderTargetBitmap(420,180,96,96,PixelFormats.Pbgra32);
            image.Render(visual);image.Freeze();
            var source=PanelTestCard(new Rect(64,67,32,18));
            var box=FindTranslationContainer(image,source.Bounds,source.RowHeight,new int[320*60]);
            PanelCheck(!box.IsEmpty && box.Left==30 && box.Top==26 && box.Right==226 && box.Bottom==136,
                "nearby letters or a divider replaced an actual background boundary: "+box);
            PanelCheck(box.Contains(source.Bounds),"detected boundary intersected source text");
            var close=new Rect(150,63,75,17);
            Color tone=((SolidColorBrush)paper).Color;
            box=FindTranslationContainer(image,close,close.Height,new int[320*60],tone.R<<16 | tone.G<<8 | tone.B);
            PanelCheck(!box.IsEmpty && box.Right==226 && box.Contains(close),"one-pixel gutter lost the neighbouring card boundary");
        }
    }
#endif

    internal static void MeasureTranslationPanel(int width,int height,bool twoCores){
        using(var process=Process.GetCurrentProcess()){
            if(twoCores){
                long allowed=process.ProcessorAffinity.ToInt64(),selected=0;
                for(int i=0;i<63 && (selected==0 || (selected&(selected-1))==0);i++)
                    if((allowed&(1L<<i))!=0)selected|=1L<<i;
                if(selected!=0)process.ProcessorAffinity=new IntPtr(selected);
            }
            List<OcrSelection.Block> blocks;
            List<OcrWord> page;
            string[] replies;
            var frame=BuildPanelFixture(width,height,true,out blocks,out page,out replies);
            var ui=new Motion(false);ui.InitGestures();
            try{
                ui.SetPanelFixture(frame,page,1);
                var cpu=process.TotalProcessorTime;
                process.Refresh();
                long initial=process.PrivateMemorySize64,peak=initial;
                var timer=Stopwatch.StartNew();
                long initialAllocation=GC.GetAllocatedBytesForCurrentThread();
                var answer=new string[replies.Length];
                using(var work=new CancellationTokenSource()){
                    ui.translationWork=work;
                    ui.ShowTranslation(blocks,answer,"ru");
                    ui.LayoutPanelFixture();
                    long pending=timer.ElapsedTicks,first=0;
                    for(int end=0;end<replies.Length;end+=6){
                        int count=Math.Min(6,replies.Length-end);
                        Array.Copy(replies,end,answer,end,count);
                        ui.ShowTranslation(blocks,answer,"ru");
                        ui.LayoutPanelFixture();
                        if(end==0)first=timer.ElapsedTicks;
                        process.Refresh();peak=Math.Max(peak,process.PrivateMemorySize64);
                    }
                    ui.translationWork=null;
                    ui.PaintTranslation("ru");
                    ui.LayoutPanelFixture();
                    long final=timer.ElapsedTicks;
                    int readable=ui.ink.Children.OfType<Border>().Count();
                    PanelCheck(readable>0 && ui.translatedLines.SequenceEqual(replies),"paired fixture changed its controlled replies");
                    for(int i=0;i<12;i++){
                        ui.ShowTranslation(blocks,answer,"ru");
                        ui.LayoutPanelFixture();
                    }
                    long repeated=timer.ElapsedTicks-final;
                    long allocated=GC.GetAllocatedBytesForCurrentThread()-initialAllocation;
                    process.Refresh();peak=Math.Max(peak,process.PrivateMemorySize64);
                    double ticksToMs=1000d/Stopwatch.Frequency;
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0},{1},{2},{3:F2},{4:F2},{5:F2},{6:F2},{7:F2},{8},{9:F2},{10:F2},{11:F2},{12}",
                        width,height,readable,pending*ticksToMs,first*ticksToMs,final*ticksToMs,repeated*ticksToMs,
                        (process.TotalProcessorTime-cpu).TotalMilliseconds,allocated,initial/1048576d,peak/1048576d,
                        process.WorkingSet64/1048576d,twoCores));
                }
            }finally{ui.CancelRecognition();ui.host.Close();}
        }
    }
}
