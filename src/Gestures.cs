using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;

sealed partial class Motion {
    Canvas ink,tips;
    bool mutedBar;
    readonly System.Windows.Shapes.Path marks=new System.Windows.Shapes.Path{Style=null,IsHitTestVisible=false};
    void MarkWords(IEnumerable<OcrWord> selected,byte alpha){
        var geometry=new StreamGeometry{FillRule=FillRule.Nonzero};
        using(var context=geometry.Open()){
            Rect row=Rect.Empty;int line=-1;
            foreach(var word in selected){
                var r=View(word.Bounds);
                if(!row.IsEmpty && (word.Line!=line || r.Left<row.Left || r.Top>=row.Bottom || r.Bottom<=row.Top ||
                    r.Left-row.Right>Math.Min(18,r.Height))){
                    MarkRow(context,row);row=Rect.Empty;
                }
                row.Union(r);line=word.Line;
            }
            if(!row.IsEmpty)MarkRow(context,row);
        }
        geometry.Freeze();marks.Data=geometry;
        var fill=marks.Fill as SolidColorBrush;
        if(fill==null || fill.Color.A!=alpha)marks.Fill=new SolidColorBrush(Color.FromArgb(alpha,107,220,213));
        if(marks.Parent==null)ink.Children.Add(marks);
    }
    static void MarkRow(StreamGeometryContext c,Rect b){
        b.Inflate(2,2);double r=Math.Min(4,Math.Min(b.Width,b.Height)*.5);
        Vector dx=new Vector(r,0),dy=new Vector(0,r);
        c.BeginFigure(b.TopLeft+dx,true,true);
        c.LineTo(b.TopRight-dx,true,false);c.QuadraticBezierTo(b.TopRight,b.TopRight+dy,true,true);
        c.LineTo(b.BottomRight-dy,true,false);c.QuadraticBezierTo(b.BottomRight,b.BottomRight-dx,true,true);
        c.LineTo(b.BottomLeft+dx,true,false);c.QuadraticBezierTo(b.BottomLeft,b.BottomLeft-dy,true,true);
        c.LineTo(b.TopLeft+dy,true,false);c.QuadraticBezierTo(b.TopLeft,b.TopLeft+dx,true,true);
    }
    readonly Selection selection=new Selection();
    readonly Border hover=new Border{Background=new SolidColorBrush(Color.FromArgb(62,132,229,223)),CornerRadius=new CornerRadius(4)};
    LinearGradientBrush rim;
    Grid freeze;
    Image still;
    BitmapSource frozen;
    Task<List<OcrWord>> recognition;
    CancellationTokenSource ocrCancellation;
    TaskCompletionSource<bool> ocrDemand,translationOcrGate;
    bool translationWarmQueued;
    sealed class GestureRead {
        internal readonly Rect Area;
        internal readonly Task<List<OcrWord>> Work;
        internal Task<RasterTextResult> Visual;
        internal readonly Task VisualLead;
        internal readonly CancellationTokenSource StopVisual;
        internal readonly bool WindowsCropped;
        internal bool? PreviewFromPixels;
        internal bool ReadEndpoint;
        internal GestureRead(Rect area,Task<List<OcrWord>> work,Task<RasterTextResult> visual,CancellationTokenSource stopVisual,bool windowsCropped){
            Area=area;Work=work;Visual=visual;StopVisual=stopVisual;WindowsCropped=windowsCropped;VisualLead=Task.Delay(45,stopVisual.Token);
        }
    }
    sealed class RasterTextResult {
        internal readonly List<OcrWord> Words=new List<OcrWord>();
        internal bool FoundBand;
    }
    GestureRead gestureRead;
    CancellationTokenSource gestureCancellation;
    bool warmedOcr,fullDragPreview,textDragSeen,confirmingText,copyAfterConfirmation;
    bool copyingText;
    int copyVersion;
#if SCREEN_TEXT_TEST
    Func<BitmapSource,Rect,CancellationToken,Task<List<OcrWord>>> testGestureOcr;
    Func<BitmapSource,List<OcrWord>,CancellationToken,Task<List<OcrWord>>> testGestureConfirm;
    Action<Rect> testRegionAccepted;
    Action testRasterAccepted;
    bool testUseRasterWithMock;
    bool testFullDisplayOcr;
#endif
    Dictionary<Rect,Task<List<OcrWord>>> displayRecognition;
    readonly HashSet<Rect> publishedDisplays=new HashSet<Rect>();
    List<OcrWord> words=new List<OcrWord>();
    List<OcrWord> pickedWords;
    string picked,qr;
    Point anchor,pointer;
    Rect region,original;
    MouseButton heldButton;
    bool ctrlReady,altReady,confirmBox,dragging,pan,photo,forced,byWord,editFirst,modifying,awaiting;
    bool translateScreenRequested,waitingForDrag;
    int grips,requestId;
    double zoom=1,panX,panY;
    const int Left=1,Right=2,Up=4,Down=8,Move=16;
    static double Clamp(double x,double limit){return Math.Max(0,Math.Min(x,limit));}
    double ScaleX {get{return host.Width*zoom/frozen.PixelWidth;}}
    double ScaleY {get{return host.Height*zoom/frozen.PixelHeight;}}
    Point Pixel(Point p){return new Point(Clamp((p.X-panX)/ScaleX,frozen.PixelWidth),Clamp((p.Y-panY)/ScaleY,frozen.PixelHeight));}
    Point View(Point p){return new Point(p.X*ScaleX+panX,p.Y*ScaleY+panY);}
    Rect View(Rect r){return new Rect(View(r.TopLeft),View(r.BottomRight));}
    static BitmapSource Crop(BitmapSource image,Rect box,Action copied=null){
        var r=Int32Rect.Empty;
        r.X=(int)Math.Floor(box.Left);r.Y=(int)Math.Floor(box.Top);
        r.Width=Math.Min(image.PixelWidth,(int)Math.Ceiling(box.Right))-r.X;
        r.Height=Math.Min(image.PixelHeight,(int)Math.Ceiling(box.Bottom))-r.Y;
        if(r.Width<1 || r.Height<1)throw new ArgumentException(Ui.T("Пустое выделение"));
        int stride=(r.Width*image.Format.BitsPerPixel+7)/8;
        byte[] bytes=new byte[checked(r.Height*stride)];
        image.CopyPixels(r,bytes,stride,0);
        if(copied!=null)copied();
        var part=BitmapSource.Create(r.Width,r.Height,96,96,image.Format,image.Palette,bytes,stride);
        part.Freeze();return part;
    }
    static byte[] Encode(BitmapSource image){
        using(var stream=new MemoryStream()){
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(image));
            enc.Save(stream);return stream.ToArray();
        }
    }
    void InitGestures(){
        ink=Get<Canvas>("ink");tips=Get<Canvas>("tips");
        freeze=Get<Grid>("freeze");still=Get<Image>("still");
        InitVideoPanel();
        host.PreviewMouseDown+=StartDrag;host.PreviewMouseMove+=MoveDrag;host.PreviewMouseUp+=EndDrag;
        host.PreviewMouseWheel+=Wheel;
        host.LostMouseCapture+=delegate{if(dragging && Mouse.Captured!=host)ClearSelection();};
        host.PreviewKeyUp+=(s,e)=>ReleaseModifier(e.Key==Key.System?e.SystemKey:e.Key);
        host.PreviewKeyDown+=GestureKeys;
        var translate=Btn("translate");
        Btn("type").MouseEnter+=AnticipateText;
        translate.MouseEnter+=AnticipateText;
        translate.PreviewMouseLeftButtonDown+=delegate{PrepareTranslationPress();};
        translate.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Space && !e.IsRepeat)PrepareTranslationPress();};
        host.Deactivated+=delegate{copyAfterConfirmation=false;CancelPendingCopy();PeekTranslation(false);};
        input.LostKeyboardFocus+=delegate{copyAfterConfirmation=false;};
        input.TextChanged+=delegate{copyAfterConfirmation=false;CancelPendingCopy();};
        Btn("manual").Click+=delegate{
            if(!showing || privateMode || web==null)return;
            Get<Border>("offline").Visibility=Visibility.Collapsed;
            loaded=revealed=checkingPaint=false;
            StageWeb();
            var hint=Get<StackPanel>("loadHint");
            Fade(hint,hint.Opacity,1,100);
            nav=0;pending=true;expected=GoogleLens.Manual;
            UpdateVideoBar();
            web.Session.Navigate(expected);
        };
    }
    void ReleaseModifier(Key key){
        if(key==Key.F11)PeekTranslation(false);
        if(key==Key.LeftShift || key==Key.RightShift)shiftReady=true;
        if(key==Key.LeftCtrl || key==Key.RightCtrl)ctrlReady=true;
        if(key==Key.LeftAlt || key==Key.RightAlt)altReady=true;
    }
    static bool GestureModifier(bool? captured,bool ready,ModifierKeys keys,ModifierKeys modifier){
        return captured??(ready && (keys&modifier)!=0);
    }
    bool ForcePhoto(ModifierKeys keys,bool? capturedAlt=null){
        return modifying || mode=="lens" || GestureModifier(capturedAlt,altReady,keys,ModifierKeys.Alt);
    }
    bool interfaceFrame;
    void StartFrame(BitmapSource frame,bool withInterface=false){
        ++version;frozen=frame;interfaceFrame=withInterface;
        LiveBackdrop(false);
        still.Source=frozen;freeze.Visibility=Visibility.Visible;
        freeze.BeginAnimation(UIElement.OpacityProperty,null);freeze.Opacity=1;
        Dim(.19);
        sheet.BeginAnimation(UIElement.OpacityProperty,null);sheet.Opacity=0;
        surface.Visibility=Visibility.Hidden;
        sheet.HorizontalAlignment=HorizontalAlignment.Center;sheet.VerticalAlignment=VerticalAlignment.Center;
        sheet.Margin=new Thickness(0);
        string gesture=activationGesture??activationKey??shortcut;
        ctrlReady=!fromShortcut || !gesture.Contains("Ctrl+") || (Keyboard.Modifiers&ModifierKeys.Control)==0;
        shiftReady=!fromShortcut || !ShortcutMap.IgnoreShift(activationKey,gesture) || (Keyboard.Modifiers&ModifierKeys.Shift)==0;
        altReady=!fromShortcut || !gesture.Contains("Alt+") || (Keyboard.Modifiers&ModifierKeys.Alt)==0;
        zoom=1;panX=panY=0;UpdateZoom();
        videoScreen=DefaultVideoScreen();
        qr=null;
        SelectMode(activationKey=="Win+Shift+R"?"video":"frame",newFrame:true);
    }
    static BitmapSource OcrFrame(BitmapSource frame,System.Drawing.Rectangle rect){
        return Crop(frame,ScreenRect(rect));
    }
    void CancelRecognition(){
        CancelGestureRecognition();
        if(ocrCancellation==null)return;
        ocrCancellation.Cancel();ocrCancellation.Dispose();ocrCancellation=null;
    }
    void AnticipateText(object sender,MouseEventArgs e){
        // Start only the local screen read. Hover never opens a tool or submits text.
        if(mode=="frame" && !dragging && !closingPanel && ocrDemand!=null && MinWorkers<=4)
            ocrDemand.TrySetResult(true);
    }
    static int RecognitionDelay(bool openingCapture,bool wave,int workers,double elapsed=0){
        if(!openingCapture)return 95;
        // Protect the panel clip (376 ms) and, with few workers, the whole wave.
        // Count time already spent in the native intro on a cold start.
        if(wave && workers<=4)return (int)Math.Max(380,LightProfile.Lifetime-elapsed);
        return 380;
    }
    void StartRecognition(bool openingCapture=false){
        CancelRecognition();
        words=new List<OcrWord>();publishedDisplays.Clear();displayRecognition=null;
        warmedOcr=false;
        translationWarmQueued=false;
        ocrCancellation=new CancellationTokenSource();
        ocrDemand=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var token=ocrCancellation.Token;
        var frame=frozen;
        translationOcrGate=(long)frame.PixelWidth*frame.PixelHeight>=LocalOcr.SequentialFramePixels?
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously):null;
        // Explicit text requests bypass the wait. Gesture crops run independently.
        int wait=RecognitionDelay(openingCapture,color,MinWorkers,fastEntry?LightProfile.Now-firstLight:0);
        var delay=Task.WhenAny(Task.Delay(wait,token),ocrDemand.Task);
        if(!Multiple){
            recognition=ReadDisplay(frame,null,delay,token);
            ReadWords(version,recognition);
            return;
        }
        displayRecognition=new Dictionary<Rect,Task<List<OcrWord>>>();
        Task previousDisplay=delay;
        foreach(var display in displays.OrderByDescending(r=>ScreenRect(r)==panelPixels)){
            var screen=ScreenRect(display);
            var work=ReadDisplay(frame,display,previousDisplay,token);
            displayRecognition.Add(screen,work);
            if(screen==panelPixels)recognition=work;
            previousDisplay=work;
            ReadWords(version,work,screen);
        }
    }
    async Task<List<OcrWord>> ReadDisplay(BitmapSource frame,System.Drawing.Rectangle? display,Task ready,CancellationToken token){
        var gate=translationOcrGate;
        try{await ready;}catch(Exception){token.ThrowIfCancellationRequested();}
        while(!token.IsCancellationRequested && dragging && !photo && !pan && mode=="frame")
            await Task.Delay(40,token);
        token.ThrowIfCancellationRequested();
        return await Task.Run(async delegate{
            var bitmap=display.HasValue?OcrFrame(frame,display.Value):frame;
            var page=await LocalOcr.Read(bitmap,token,false,firstPassReady:gate==null?(Action)null:()=>gate.TrySetResult(true));
            token.ThrowIfCancellationRequested();
            if(!display.HasValue)OcrSelection.Prepare(page);
            return page;
        },token);
    }
    Task<List<OcrWord>> RecognitionAt(Rect? screen){
        Task<List<OcrWord>> work;
        return screen.HasValue && displayRecognition!=null && displayRecognition.TryGetValue(screen.Value,out work)?work:recognition;
    }
    // Only local work on press. A cancelled click cannot change mode or start a request.
    void PrepareTranslationPress(){
        if(!desktop || frozen==null || showing || pending || closed || closingPanel || PrefsOpen ||
            recognition==null || ocrCancellation==null || ocrCancellation.IsCancellationRequested ||
            NeedsTranslationPack)return;
        if(!recognition.IsCompleted){
            ocrDemand.TrySetResult(true);
            WarmTranslationOcr();
        }else if(!warmedOcr && PanelWords().Any(w=>OcrAgreement.TranslationStemPeer(w) || OcrAgreement.TranslationZeroPeer(w)))
            WarmOcr();
    }

    async void WarmTranslationOcr(){
        if(warmedOcr || translationWarmQueued || ocrCancellation==null)return;
        var gate=translationOcrGate;
        if(gate==null || gate.Task.IsCompleted){WarmOcr();return;}
        // Let the first Windows pass start alone on a large frame, then overlap the second with model startup.
        translationWarmQueued=true;
        var token=ocrCancellation.Token;
        await Task.WhenAny(gate.Task,recognition);
        if(token.IsCancellationRequested)return;
        translationWarmQueued=false;
        if(!closed && !closingPanel && !showing && !pending && !PrefsOpen && !NeedsTranslationPack)WarmOcr();
    }

    void WarmOcr(){
        if(warmedOcr || ocrCancellation==null)return;
        warmedOcr=true;
        var token=ocrCancellation.Token;
        Task.Run(()=>PaddleOcr.Warm(token),token);
    }
    void CancelGestureRecognition(){
        var old=gestureRead;
        gestureRead=null;
        if(old!=null){old.StopVisual.Cancel();old.StopVisual.Dispose();}
        if(gestureCancellation==null)return;
        gestureCancellation.Cancel();gestureCancellation.Dispose();gestureCancellation=null;
    }
    static Rect GestureArea(Point start,Point end,Rect screen,bool seed,bool fullWidth=false){
        var area=new Rect(start,end);
        area.Inflate(seed?260:132,78);
        if(fullWidth)area=new Rect(screen.Left,area.Top,screen.Width,area.Height);
        area.Intersect(screen);
        if(area.IsEmpty || area.Width<1 || area.Height<1 || area.Width*area.Height>900000)return Rect.Empty;
        return new Rect(new Point(Math.Floor(area.Left),Math.Floor(area.Top)),new Point(Math.Ceiling(area.Right),Math.Ceiling(area.Bottom)));
    }
    void StartGestureRecognition(Rect area,bool readWindows=true){
        if(area.IsEmpty)return;
        if(gestureRead!=null){
            if(gestureRead.Area==area)return;
            CancelGestureRecognition();
        }
        if(gestureCancellation==null)gestureCancellation=new CancellationTokenSource();
        var token=gestureCancellation.Token;
        var frame=frozen;var start=anchor;bool explicitText=TextMode;
        var windows=readWindows?ReadGestureArea(frame,area,token):Task.FromResult(words);
        var stopVisual=CancellationTokenSource.CreateLinkedTokenSource(token);
        var visualToken=stopVisual.Token;
        bool readPixels=true;
#if SCREEN_TEXT_TEST
        readPixels=testGestureOcr==null || testUseRasterWithMock;
#endif
        var visual=readPixels?Task.Run(()=>ReadVisualArea(frame,area,start,explicitText,windows,visualToken),visualToken):
            Task.FromResult(new RasterTextResult());
        var read=new GestureRead(area,windows,visual,stopVisual,readWindows);
        gestureRead=read;
        WatchGestureRead(read,read.Work,version,requestId);
        WatchGestureRead(read,read.Visual,version,requestId);
        if(!read.Visual.IsCompleted)WatchGestureRead(read,read.VisualLead,version,requestId);
    }
    static async Task<RasterTextResult> ReadVisualArea(BitmapSource frame,Rect area,Point start,bool explicitText,
        Task<List<OcrWord>> windows,CancellationToken token){
        var result=new RasterTextResult();
        var bands=RasterText.Locate(frame,area,start,token);
        if(bands.Count==0)return result;
        if(!windows.IsCompleted)await Task.WhenAny(windows,Task.Delay(24,token));
        if(windows.Status==TaskStatus.RanToCompletion){
            var page=windows.Result;
            int hit=OcrSelection.Hit(page,start,null,explicitText);
            if(hit>=0 && OcrSelection.Rows(page).Any(row=>row.Contains(page[hit]) &&
                (OcrSelection.Agreed(row) || OcrSelection.NeedsConfirmation(row))))return result;
        }
        Rect last=Rect.Empty;int lineNumber=-1;
        foreach(var band in bands.Take(3)){
            token.ThrowIfCancellationRequested();
            var vicinity=band;vicinity.Inflate(8,4);
            if(result.Words.Count==0 && !vicinity.Contains(start))continue;
            if(!last.IsEmpty && Math.Min(last.Bottom,band.Bottom)-Math.Max(last.Top,band.Top)<.5*Math.Min(last.Height,band.Height))break;
            PaddleLine decoded;
            if(!PaddleOcr.TryReadLine(frame,band,token,out decoded)){result.FoundBand|=vicinity.Contains(start);continue;}
            if(decoded==null)continue;
            int letters=decoded.Text.Count(char.IsLetterOrDigit);
            if(decoded.Confidence<.88f || letters<(explicitText?1:2))continue;
            if(lineNumber<0)lineNumber=0;
            var aligned=RasterTextLayout.Words(frame,decoded,lineNumber);
            result.FoundBand|=vicinity.Contains(start);
            if(aligned.Count==0)continue;
            result.Words.AddRange(aligned);last=band;
        }
        result.Words.Sort((a,b)=>a.Bounds.Left.CompareTo(b.Bounds.Left));
        LocalOcr.NormalizeHexPrefixes(result.Words);
        OcrSelection.Prepare(result.Words);
        return result;
    }
    Task<List<OcrWord>> ReadGestureArea(BitmapSource frame,Rect area,CancellationToken token){
#if SCREEN_TEXT_TEST
        if(testGestureOcr!=null)return testGestureOcr(frame,area,token);
#endif
        return Task.Run(async delegate{
            var box=new System.Drawing.Rectangle((int)area.X,(int)area.Y,(int)area.Width,(int)area.Height);
            var page=await LocalOcr.Read(OcrFrame(frame,box),token,true);
            token.ThrowIfCancellationRequested();
            OffsetWords(page,area.X,area.Y,0);
            OcrSelection.Prepare(page);
            return page;
        },token);
    }
    async void WatchGestureRead(GestureRead read,Task ready,int stamp,int id){
        try{
            await ready;
            if(read==gestureRead && dragging && GestureIsCurrent(stamp,id))MarkDrag();
        }catch(OperationCanceledException){}
        catch(Exception){ /* The full-display result remains authoritative on a local miss. */ }
    }
    static void OffsetWords(List<OcrWord> page,double x,double y,int line){
        foreach(var word in page){
            word.Bounds.Offset(x,y);
            word.Line+=line;
            if(word.Alternative!=null)word.Alternative.Bounds.Offset(x,y);
        }
    }
    void PublishWords(List<OcrWord> result,Rect? screen){
        if(!screen.HasValue){words=result;return;}
        if(!publishedDisplays.Add(screen.Value))return;
        int line=words.Count==0?0:words.Max(w=>w.Line)+1;
        OffsetWords(result,screen.Value.X,screen.Value.Y,line);
        words=words.Concat(result).ToList();
    }
    async void ReadWords(int stamp,Task<List<OcrWord>> work,Rect? screen=null){
        try{
            var result=await work;
            if(stamp!=version || closingPanel || closed || work!=RecognitionAt(screen))return;
            PublishWords(result,screen);
            if(showing || pending || PrefsOpen)return;
            if(dragging && photo && !pan && !forced && grips==0)MarkDrag();
            else if(!dragging && !waitingForDrag){
                if(picked==null && (mode=="type" || translateScreenRequested))ShowWords();
                UpdateHover(Mouse.GetPosition(host));
            }
        }catch(OperationCanceledException){}
        catch(Exception){
            if(stamp==version && !closingPanel && !showing && !dragging && !waitingForDrag && !PrefsOpen &&
                work==recognition && picked==null && (mode=="type" || translateScreenRequested))ShowWords();
        }
    }
    void ClearSelection(){
        CancelTranslation();
        translateScreenRequested=false;
        InvalidateGesture();dragging=false;pan=false;
        if(mutedBar){QuietBar(false);mutedBar=false;}
        marks.Data=null;ForgetTranslation();
        if(Mouse.Captured==host)Mouse.Capture(null);
        confirmBox=modifying=false;grips=0;region=Rect.Empty;picked=null;pickedWords=null;sourceText=null;
        selection.Clear();selection.BeginAnimation(UIElement.OpacityProperty,null);selection.Opacity=1;
        ink.Children.Clear();tips.Children.Clear();host.Cursor=null;rim=null;
        if(!showing)Dim(.19);
    }
    void ShowWords(){
        if(frozen==null || closingPanel || (mode=="translate" && !translateScreenRequested))return;
        if(mode=="translate" && NeedsTranslationPack){ShowTranslationSetup();return;}
        if(ocrDemand!=null)ocrDemand.TrySetResult(true);
        if(mode=="type")WarmOcr();
        else if(mode=="translate" && recognition!=null && !recognition.IsCompleted)WarmTranslationOcr();
        ink.Children.Clear();
        if(mode=="type")MarkWords(words,42);
        var panel=PanelWords();
        bool incomplete=recognition!=null && recognition.Status==TaskStatus.RanToCompletion && recognition.Result is IncompleteOcrPage;
        if(mode=="translate"){
            string language=pendingTranslationLanguage??lang;
            if(panel.Count!=0 || !UseLocalTranslation && recognition!=null && recognition.IsCompleted){
                TranslatePage(language);return;
            }
            // On a single display the pending Windows result is already in frame coordinates.
            if(!Multiple && !UseLocalTranslation && recognition!=null && OverlapDetection(frozen)){
                TranslatePage(language,pendingWords:recognition);return;
            }
            if(recognition!=null && recognition.IsCompleted){
                translateScreenRequested=false;
                translationStatus=recognition.IsFaulted?Ui.T("Распознавание недоступно"):incomplete?
                    Ui.T("Распознана только часть экрана"):Ui.T("Текст на мониторе не найден");
            }
            RefreshTranslationPanel(language);
            return;
        }
        if(panel.Count==0){
            var status=recognition==null || !recognition.IsCompleted?Ui.T("Распознаю текст…"):recognition.IsFaulted?
                Ui.T("Распознавание недоступно. Проверь языки Windows."):incomplete?
                Ui.T("Распознавание завершилось не для всех языков"):Ui.T("Текст на мониторе не найден");
            Strip(new Point(PanelCenter,PanelArea.Top+146),Label(status),ActionButton(Ui.T("QR-код"),ReadCode));return;
        }
        var actions=new List<FrameworkElement>{ActionButton(Ui.T("Выделить всё"),SelectAllText),
            ActionButton(Ui.T("QR-код"),ReadCode),ActionButton(Ui.T("Доступные языки"),delegate{Notice(Ui.T("На устройстве   ")+LocalOcr.Languages);})};
        if(incomplete)actions.Add(Label(Ui.T("Распознана часть текста")));
        Strip(new Point(PanelCenter,PanelArea.Top+146),actions.ToArray());
    }
    async void ReadCode(){
        InvalidateGesture();
        int stamp=version,id=requestId;
        translateScreenRequested=false;CancelTranslation();ForgetTranslation();
        try{
            var result=await LocalQr.Read(Multiple?Crop(frozen,PanelPixels):frozen);
            if(!GestureIsCurrent(stamp,id))return;
            if(result==null){Notice(Ui.T("QR-код не найден"));return;}
            ink.Children.Clear();qr=result;picked=qr;pickedWords=null;sourceText=null;TextActions(new Point(PanelCenter,PanelArea.Top+148));
        }catch{if(GestureIsCurrent(stamp,id))Notice(Ui.T("Не удалось прочитать QR-код"));}
    }
    void Strip(Point center,params FrameworkElement[] children){
        tips.Children.Clear();
        AddStrip(center,children);
    }
    Border AddStrip(Point center,params FrameworkElement[] children){
        var area=TipScreen(center);
        var panel=new WrapPanel{MaxWidth=Math.Max(1,area.Width-46),VerticalAlignment=VerticalAlignment.Center};
        foreach(var item in children){
            var button=item as Button;
            if(button!=null){button.Background=Brushes.Transparent;button.Margin=new Thickness(0);button.Height=35;}
            panel.Children.Add(item);
        }
        var pill=new Border{Background=(Brush)host.FindResource("Panel"),Padding=new Thickness(4),
            BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Color.FromRgb(68,96,103)),CornerRadius=new CornerRadius(22),Child=panel};
        pill.Measure(new Size(Math.Max(1,area.Width-18),area.Height));
        var size=pill.DesiredSize;
        Canvas.SetLeft(pill,Math.Max(area.Left+8,Math.Min(center.X-size.Width*.5,area.Right-size.Width-8)));
        double top=Math.Max(area.Top+6,Math.Min(center.Y-size.Height,area.Bottom-size.Height-8));
        if(area==PanelArea && top+size.Height+6>dock.Margin.Top && top<dock.Margin.Top+dock.ActualHeight+6 &&
           Math.Abs(center.X-PanelCenter)<(dock.ActualWidth+size.Width)*.5)
            top=Math.Min(dock.Margin.Top+dock.ActualHeight+8,Math.Max(area.Top+6,area.Bottom-size.Height-8));
        Canvas.SetTop(pill,top);
        tips.Children.Add(pill);
        if(animate.IsChecked!=true)return pill;
        var move=new TranslateTransform();pill.RenderTransform=move;
        move.BeginAnimation(TranslateTransform.YProperty,Glide(frozen!=null && center.Y<anchor.Y*ScaleY+panY?5:-5,0,152));
        pill.BeginAnimation(UIElement.OpacityProperty,Glide(0,1,132));
        return pill;
    }
    Border captureNotice;
    async void Notice(string message){
        if(!desktop || tips==null)return;
        if(captureNotice!=null)tips.Children.Remove(captureNotice);
        var child=captureNotice=AddStrip(new Point(PanelCenter,PanelArea.Bottom-48),Label(message));
        child.IsHitTestVisible=false;
        await Task.Delay(2350);
        if(captureNotice!=child)return;
        captureNotice=null;
        tips.Children.Remove(child);
    }
    void UpdateZoom(){
        RenderOptions.SetBitmapScalingMode(still,zoom<1?BitmapScalingMode.LowQuality:BitmapScalingMode.NearestNeighbor);
        still.RenderTransform=new MatrixTransform(zoom,0,0,zoom,panX,panY);
    }
    void RepaintSelection(bool moving=false){
        if(translatedLines!=null){
            if(moving)MoveTranslation();
            else PaintTranslation(translatedLanguage);
        }else if(pickedWords!=null){
            MarkWords(pickedWords,111);
            if(!moving && translationWork==null){
                if(phraseTranslation!=null)ShowPhrase();else SelectedTextActions();
            }
        }else if(!region.IsEmpty)DrawFrame();
        else if(!moving && mode=="type" && picked==null)ShowWords();
        else if(moving && mode=="type" && picked==null)MarkWords(words,42);
        else if(hover.Parent!=null)ink.Children.Remove(hover);
    }
    void Wheel(object sender,MouseWheelEventArgs e){
        if(showing || closingPanel || frozen==null || dragging || PrefsOpen || dock.IsMouseOver || (videoBar!=null && videoBar.IsMouseOver) || tips.IsMouseOver)return;
        e.Handled=true;
        ZoomAt(e.GetPosition(host),e.Delta);
    }
    void ZoomAt(Point p,int delta){
        Point a=Pixel(p);
        zoom=Math.Max(.55,Math.Min(5,zoom*Math.Pow(1.14,delta/120.0)));
        panX=p.X-a.X*ScaleX;panY=p.Y-a.Y*ScaleY;
        if(Math.Abs(1-zoom)<.001){zoom=1;panX=panY=0;}
        UpdateZoom();
        RepaintSelection();
    }
    int HitGrip(Point point){
        if(region.IsEmpty || !modifying)return 0;
        var b=View(region);var hit=b;hit.Inflate(10,10);
        if(!hit.Contains(point))return 0;
        int v=Math.Abs(point.X-b.Left)<10?Left:Math.Abs(point.X-b.Right)<10?Right:0;
        v|=Math.Abs(point.Y-b.Top)<10?Up:Math.Abs(point.Y-b.Bottom)<10?Down:0;
        return v==0?Move:v;
    }
    Rect DragBounds(Point p){
        if(grips==0)return new Rect(anchor,p);
        if(grips==Move)return new Rect(Clamp(original.X+p.X-anchor.X,frozen.PixelWidth-original.Width),Clamp(original.Y+p.Y-anchor.Y,frozen.PixelHeight-original.Height),original.Width,original.Height);
        return new Rect(new Point((grips&Left)!=0?p.X:original.Left,(grips&Up)!=0?p.Y:original.Top),
            new Point((grips&Right)!=0?p.X:original.Right,(grips&Down)!=0?p.Y:original.Bottom));
    }
    void StartDrag(object sender,MouseButtonEventArgs e){
        if(translationPeek){PeekTranslation(false);e.Handled=true;return;}
        if(dragging || closingPanel){e.Handled=true;return;}
        if(frozen==null || awaiting || tips.IsMouseOver)return;
        if(showing){
            if(sheet.IsMouseOver || !sheet.IsHitTestVisible)return;
            e.Handled=true;
            if(e.ChangedButton!=MouseButton.Right){if(e.ChangedButton==MouseButton.Left)CloseOverlay();return;}
            Escape(true);
            if(frozen==null || showing || Mouse.RightButton!=MouseButtonState.Pressed)return;
        }
        if(dock.IsMouseOver || (videoBar!=null && videoBar.IsMouseOver))return;
        e.Handled=true;
        if(PrefsOpen){ExitPrefs();return;}
        BeginDrag(e.ChangedButton,e.GetPosition(host),e.ClickCount>=2);
    }
    bool EditHeld(){
        bool shift=ButtonState(0x10)<0;
        if(!shift)shiftReady=true;
        return shift && shiftReady && ButtonState(0x5b)>=0 && ButtonState(0x5c)>=0;
    }
    void BeginDrag(MouseButton button,Point point,bool twice,bool? capturedAlt=null,bool? capturedCtrl=null){
        if(frozen==null || closingPanel || closed)return;
        input.Focus();
        pan=button==MouseButton.Middle;
        if(!pan && button!=MouseButton.Left && button!=MouseButton.Right)return;
        InvalidateGesture();dragging=true;heldButton=button;
        pointer=point;
        if(pan){
            if(pickedWords!=null)tips.Children.Clear();
            Mouse.Capture(host);return;
        }
        anchor=Pixel(point);
        translateScreenRequested=false;CancelTranslation();ForgetTranslation();
        byWord=twice;
        tips.Children.Clear();ink.Children.Clear();
        grips=HitGrip(point);original=region;
        modifying=grips!=0;
        photo=mode!="video" && (modifying || mode!="frame" || button==MouseButton.Right);
        var modifiers=Keyboard.Modifiers;
        forced=ForcePhoto(modifiers,capturedAlt);
        if(photo && !forced){
            int hit=WordAt(anchor);
            if(TextMode || hit>=0 && !words[hit].Agreed)WarmOcr();
            var screen=WordScreen(anchor);
            var full=RecognitionAt(screen);
            bool canRead=ocrCancellation!=null;
#if SCREEN_TEXT_TEST
            canRead=!testFullDisplayOcr && (canRead || testGestureOcr!=null);
#endif
            if(canRead && full!=null && (!full.IsCompleted || hit<0 || words[hit].Bounds.Height<=18))
                StartGestureRecognition(GestureArea(anchor,anchor,screen??PanelPixels,true),!full.IsCompleted);
        }
        if(photo && !pan && !modifying)
            confirmBox=button==MouseButton.Right && GestureModifier(capturedCtrl,ctrlReady,modifiers,ModifierKeys.Control);
        editFirst=EditHeld();
        picked=null;pickedWords=null;qr=null;sourceText=null;
        if(photo && !pan){
            Edges(.25);
            Dim(.31,animate.IsChecked==true?125:1);
            if(color && animate.IsChecked==true){
                rim=((LinearGradientBrush)host.FindResource("Spectrum")).Clone();
                var shift=new TranslateTransform();
                rim.RelativeTransform=shift;
                shift.BeginAnimation(TranslateTransform.XProperty,Ease(0,-.08,820));
            }
        }
        if(!photo && !pan)Edges(.25);
        Mouse.Capture(host);
        if(!pan)MarkDrag();
    }
    void MoveDrag(object sender,MouseEventArgs e){
        if(showing || closingPanel || frozen==null)return;
        Point p=e.GetPosition(host);
        if(!dragging){
            UpdateHover(p,e.LeftButton==MouseButtonState.Released && e.RightButton==MouseButtonState.Released);
            return;
        }
        if(pan){
            panX=Math.Max(-host.Width*zoom+44,Math.Min(host.Width-44,panX+p.X-pointer.X));
            panY=Math.Max(-host.Height*zoom+44,Math.Min(host.Height-44,panY+p.Y-pointer.Y));
            UpdateZoom();pointer=p;
            RepaintSelection(true);
            return;
        }
        if(!mutedBar && (p-View(anchor)).LengthSquared>=9){QuietBar(true);mutedBar=true;}
        if(!photo && EditHeld())editFirst=true;
        pointer=p;MarkDrag();
    }
    bool TextMode {get{return mode=="type" || mode=="translate";}}
    int WordAt(Point p){return OcrSelection.Hit(words,p,WordScreen(p),TextMode);}
    void UpdateHover(Point p,bool pointerMoved=false){
        int grip=HitGrip(p);
        if(grip!=0)host.Cursor=grip==Move?Cursors.SizeAll:grip==Left||grip==Right?Cursors.SizeWE:grip==Up||grip==Down?Cursors.SizeNS:grip==5||grip==10?Cursors.SizeNWSE:Cursors.SizeNESW;
        else if(p.X<0 || p.Y<0 || p.X>=host.Width || p.Y>=host.Height || dock.IsMouseOver ||
            (videoBar!=null && videoBar.IsMouseOver) || tips.IsMouseOver || PrefsOpen)host.Cursor=null;
        else{
            int index=mode=="video" || ForcePhoto(Keyboard.Modifiers)?-1:WordAt(Pixel(p));
            host.Cursor=index>=0?Cursors.IBeam:Cursors.Cross;
            if(index>=0 && picked==null && mode=="frame" && region.IsEmpty){
                if(pointerMoved && !warmedOcr && words[index].Bounds.Contains(Pixel(p)))WarmOcr();
                var r=View(words[index].Bounds);r.Inflate(2,2);
                hover.Width=r.Width;hover.Height=r.Height;Canvas.SetLeft(hover,r.Left);Canvas.SetTop(hover,r.Top);
                if(hover.Parent==null)ink.Children.Add(hover);
                return;
            }
        }
        if(hover.Parent!=null)ink.Children.Remove(hover);
    }
    bool IsText(Point start){return photo && !forced && WordAt(start)>=0;}
    Point TextEnd(Point cursor){return (cursor-View(anchor)).LengthSquared<9?anchor:Pixel(cursor);}
    Rect? EndWordScreen(Point end,Rect? start){
        var screen=WordScreen(end);
        return screen.HasValue && screen.Value.Contains(end) && end.X<screen.Value.Right && end.Y<screen.Value.Bottom?screen:start;
    }
    List<OcrWord> DragWords(List<OcrWord> page,Point start,Point end,Rect? screen,Rect? endScreen,bool wholeWords){
        if(OcrSelection.Hit(page,start,screen,TextMode)>=0)
            return OcrSelection.Select(page,start,end,wholeWords,screen,endScreen,TextMode,click:start==end);
        return TextMode?OcrSelection.SelectArea(page,new Rect(start,end),screen==endScreen?screen:null):null;
    }
    static bool HasCropMargin(Rect box,Rect area,Rect screen){
        const int margin=12;
        return area.Contains(box) && (area.Left<=screen.Left || box.Left>=area.Left+margin) &&
            (area.Right>=screen.Right || box.Right<=area.Right-margin) &&
            (area.Top<=screen.Top || box.Top>=area.Top+margin) &&
            (area.Bottom>=screen.Bottom || box.Bottom<=area.Bottom-margin);
    }
    List<OcrWord> SelectInGestureArea(GestureRead read,List<OcrWord> page,Point start,Point end,Rect? screen,Rect? endScreen,bool wholeWords){
        if(page==null || page.Count==0)return null;
        var panel=screen??PanelPixels;
        int hit=OcrSelection.Hit(page,start,screen,TextMode);
        bool onWord=hit>=0;
        if(onWord && HasCropMargin(page[hit].Bounds,read.Area,panel))textDragSeen=true;
        if(fullDragPreview || screen!=endScreen || !HasCropMargin(new Rect(start,end),read.Area,panel))return null;
        if(onWord && end!=start && OcrSelection.Hit(page,end,screen,true)<0)return null;
        var selected=DragWords(page,start,end,screen,endScreen,wholeWords);
        if(selected==null || selected.Count==0 || !selected.All(w=>HasCropMargin((w.SliceSource??w).Bounds,read.Area,panel)))return null;
        // Intermediate rows are selected whole. A partial-width crop may truncate them.
        if(onWord && (read.Area.Left>panel.Left || read.Area.Right<panel.Right) && OcrSelection.Rows(selected).Skip(1).Any())return null;
        return selected;
    }
    static bool UseRasterReading(IList<OcrWord> visual,IList<OcrWord> windows,bool preview=false){
        if(windows==null)return true;
        // A preview of just the first letter cannot decide the alphabet of a whole serial.
        if(windows.Count==1 && visual.Count==1 && windows[0].Text.Contains("-") &&
            windows[0].Text.Any(char.IsDigit) && OcrAgreement.SameLatinShapes(windows[0].Text,visual[0].Text))return false;
        if(preview)return true;
        if(OcrSelection.NeedsConfirmation(windows))return false;
        string a=OcrSelection.Readable(windows),b=OcrSelection.Readable(visual);
        if(a==b)return true;
        if(a.IndexOfAny(new[]{'@','/','\\','_','='})>=0 || b.IndexOfAny(new[]{'@','/','\\','_','='})>=0 ||
            !a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit)))return false;
        return !visual.Any(w=>w.Text.Any(c=>c>='А' && c<='я' || c=='Ё' || c=='ё') &&
            w.Text.Any(c=>c>='A' && c<='Z' || c>='a' && c<='z'));
    }
    List<OcrWord> ReadyGestureWords(Point start,Point end,Rect? screen,Rect? endScreen,bool wholeWords){
        var read=gestureRead;
        if(read==null)return null;
        var windows=read.Work.Status==TaskStatus.RanToCompletion?
            SelectInGestureArea(read,read.Work.Result,start,end,screen,endScreen,wholeWords):null;
        if(windows!=null && read.PreviewFromPixels!=true && OcrSelection.Agreed(windows)){
            read.PreviewFromPixels=false;
            return windows;
        }
        if(read.PreviewFromPixels==false && windows!=null)return windows;
        var visual=read.Visual.Status==TaskStatus.RanToCompletion?
            SelectInGestureArea(read,read.Visual.Result.Words,start,end,screen,endScreen,wholeWords):null;
        if(visual!=null && windows==null && !read.Work.IsCompleted && !read.VisualLead.IsCompleted)return null;
        if(visual!=null && UseRasterReading(visual,windows,read.PreviewFromPixels==true)){
            read.PreviewFromPixels=true;
            return visual;
        }
        if(windows!=null && (read.Visual.IsCompleted || read.VisualLead.IsCompleted || OcrSelection.NeedsConfirmation(windows))){
            read.PreviewFromPixels=false;
            return windows;
        }
        return null;
    }
    void MarkDrag(){
        var end=TextEnd(pointer);
        var screen=WordScreen(anchor);var endScreen=EndWordScreen(end,screen);
        if(photo && !forced){
            var set=ReadyGestureWords(anchor,end,screen,endScreen,byWord);
            if(set==null && (gestureRead==null || gestureRead.VisualLead.IsCompleted || gestureRead.Visual.IsCompleted)){
                set=DragWords(words,anchor,end,screen,endScreen,byWord);
                if(set!=null && set.Count>0)fullDragPreview=true;
            }
            textDragSeen|=set!=null;
            if(set!=null && set.Count>0){
                if(!warmedOcr && !OcrSelection.Agreed(set))WarmOcr();
                region=Rect.Empty;selection.Clear();MarkWords(set,104);return;
            }
        }
        region=DragBounds(Pixel(pointer));DrawFrame();
    }
    void DrawFrame(){
        if(ink.Children.Count!=0)ink.Children.Clear();
        if(region.IsEmpty){selection.Clear();return;}
        selection.Show(frozen,new Rect(panX,panY,host.Width*zoom,host.Height*zoom),View(region),
            photo,photo && color?rim??(Brush)host.FindResource("Spectrum"):null,
            photo && !dragging && animate.IsChecked==true,dragging,View(anchor));
    }
    void EndDrag(object sender,MouseButtonEventArgs e){
        if(!dragging || frozen==null || e.ChangedButton!=heldButton)return;
        e.Handled=true;
        ReleaseDrag(e.GetPosition(host));
    }
    void InvalidateGesture(){
        ++requestId;
        waitingForDrag=awaiting=fullDragPreview=textDragSeen=confirmingText=copyAfterConfirmation=false;
        CancelPendingCopy();
        CancelGestureRecognition();
    }
    bool GestureIsCurrent(int stamp,int id){
        return stamp==version && id==requestId && frozen!=null && !closed && !showing && !closingPanel && !PrefsOpen;
    }
    void RecognitionNotice(string message){
        ink.Children.Clear();selection.Clear();region=Rect.Empty;
        if(mode=="type")ShowWords();
        Notice(message);
    }
    string RecognitionFailure(bool partial){
        if(privateMode || TextMode)return partial?Ui.T("Распознана только часть текста. Попробуйте выделить его точнее."):
            Ui.T("Распознавание недоступно. Проверь языки Windows.");
        return partial?Ui.T("Распознана часть текста. Для поиска по фото протяни Alt+ПКМ."):
            Ui.T("Распознавание недоступно. Для поиска по фото протяни Alt+ПКМ.");
    }
    void ReadRasterEndpoint(GestureRead read,Point start,Point end){
        if(read.ReadEndpoint || start==end || !read.Area.Contains(end) || read.Visual.Status!=TaskStatus.RanToCompletion)return;
        var existing=read.Visual.Result;
        int hit=OcrSelection.Hit(existing.Words,start,null,true);
        if(hit<0 || OcrSelection.Hit(existing.Words,end,null,true)>=0)return;
        var row=existing.Words[hit].Bounds;
        if(end.Y<row.Top-4 || end.Y>row.Bottom+4)return;
        read.ReadEndpoint=true;
        var frame=frozen;var explicitText=TextMode;
        var token=read.StopVisual.Token;
        read.Visual=Task.Run(async delegate{
            var extra=await ReadVisualArea(frame,read.Area,end,explicitText,Task.FromResult(new List<OcrWord>()),token);
            var combined=new RasterTextResult{FoundBand=existing.FoundBand || extra.FoundBand};
            combined.Words.AddRange(existing.Words);
            foreach(var word in extra.Words){
                var overlap=Math.Min(row.Bottom,word.Bounds.Bottom)-Math.Max(row.Top,word.Bounds.Top);
                if(overlap<.55*Math.Min(row.Height,word.Bounds.Height) || existing.Words.Any(known=>{
                    var intersection=Rect.Intersect(known.Bounds,word.Bounds);
                    return !intersection.IsEmpty && intersection.Width>.55*Math.Min(known.Bounds.Width,word.Bounds.Width);
                }))continue;
                combined.Words.Add(word);
            }
            combined.Words.Sort((a,b)=>a.Bounds.Left.CompareTo(b.Bounds.Left));
            OcrSelection.Prepare(combined.Words);
            return combined;
        },token);
    }
    async Task<List<OcrWord>> EarlyGestureWords(Point start,Point end,Rect? screen,Rect? endScreen,bool wholeWords){
        var selected=ReadyGestureWords(start,end,screen,endScreen,wholeWords);
        if(selected!=null || fullDragPreview || gestureRead==null || screen!=endScreen)return selected;
        var full=RecognitionAt(screen);
        var panel=screen??PanelPixels;
        bool acrossRows=Math.Abs(start.Y-end.Y)>10;
        if(!HasCropMargin(new Rect(start,end),gestureRead.Area,panel) || acrossRows){
            var wider=GestureArea(start,end,panel,false,acrossRows);
            if(wider.IsEmpty)return null;
            if(acrossRows && !textDragSeen && ocrDemand!=null)ocrDemand.TrySetResult(true);
            StartGestureRecognition(wider,full==null || !full.IsCompleted);
        }
        var read=gestureRead;
        try{
            while(read==gestureRead){
                selected=ReadyGestureWords(start,end,screen,endScreen,wholeWords);
                if(selected!=null)return selected;
                if(full!=null && full.Status==TaskStatus.RanToCompletion && WordAt(start)>=0 &&
                    (read.VisualLead.IsCompleted || read.Visual.IsCompleted) && read.PreviewFromPixels!=true){
                    // The display OCR can stop midway through a code. Only on a missed
                    // endpoint give the already running local read a bounded chance to finish.
                    if(!acrossRows && !read.Visual.IsCompleted && OcrSelection.Hit(words,end,screen,true)<0){
                        await Task.WhenAny(read.Visual,Task.Delay(90,read.StopVisual.Token));
                        if(read==gestureRead)return ReadyGestureWords(start,end,screen,endScreen,wholeWords);
                    }
                    return null;
                }
                ReadRasterEndpoint(read,start,end);
                var pending=new List<Task>{read.Work,read.Visual,read.VisualLead};
                pending.RemoveAll(task=>task.IsCompleted);
                if(pending.Count==0)break;
                if(full!=null && !full.IsCompleted)pending.Add(full);
                await Task.WhenAny(pending);
            }
        }catch(OperationCanceledException){return null;}
        catch(Exception){return null;}
        return read==gestureRead?ReadyGestureWords(start,end,screen,endScreen,wholeWords):null;
    }
    async Task CompleteTextGesture(List<OcrWord> selected,int stamp,int id,bool manual=true){
        if(selected.Count==0)return;
        bool copy=false;
        bool gap=OcrSelection.HasNumericGap(selected);
        if(gap || OcrSelection.NeedsConfirmation(selected)){
            region=Rect.Empty;selection.Clear();tips.Children.Clear();MarkWords(selected,104);
            confirmingText=mode!="translate";
            if(gestureCancellation==null)gestureCancellation=new CancellationTokenSource();
            var token=gestureCancellation.Token;
            var frame=frozen;
            try{
                var read=gestureRead;
                if(read!=null && !read.Visual.IsCompleted){
                    read.StopVisual.Cancel();
                    try{await read.Visual;}catch(OperationCanceledException){token.ThrowIfCancellationRequested();}
                }
#if SCREEN_TEXT_TEST
                if(testGestureConfirm!=null)selected=await testGestureConfirm(frame,selected,token);else
#endif
                selected=await Task.Run(()=>gap?RasterTextLayout.RecoverNumbers(frame,selected,token):
                    OcrSelection.Confirm(frame,selected,token),token);
            }
            catch(OperationCanceledException){return;}
            catch(Exception){ /* Keep the exact Windows range when the optional model is unavailable. */ }
            finally{
                if(id==requestId){
                    copy=copyAfterConfirmation;
                    confirmingText=copyAfterConfirmation=false;
                }
            }
        }else if(!OcrSelection.Agreed(selected))WarmOcr();
        if(!GestureIsCurrent(stamp,id))return;
        SelectText(selected,manual);
        if(copy && input.Text.Length==0 && input.SelectionLength==0)CopyText();
    }
    async void ReleaseDrag(Point end){
        dragging=false;Mouse.Capture(null);
        if(mutedBar){QuietBar(false);mutedBar=false;}
        if(pan){pan=false;RepaintSelection();if(modifying)EditRegion(confirmBox);return;}
        pointer=end;
        int id=requestId,stamp=version;
        var start=anchor;var pixel=Pixel(end);var finish=TextEnd(end);var bounds=DragBounds(pixel);
        var screen=WordScreen(start);var endScreen=EndWordScreen(finish,screen);
        bool wholeWords=byWord,edit=editFirst || EditHeld(),incomplete=false;
        if(photo && !forced){
            waitingForDrag=true;
            try{
                var selected=await EarlyGestureWords(start,finish,screen,endScreen,wholeWords);
                if(!GestureIsCurrent(stamp,id))return;
                if(selected!=null){
#if SCREEN_TEXT_TEST
                    if(gestureRead!=null){
                        if(testRegionAccepted!=null && (gestureRead.WindowsCropped || gestureRead.PreviewFromPixels==true))testRegionAccepted(gestureRead.Area);
                        if(gestureRead.PreviewFromPixels==true && testRasterAccepted!=null)testRasterAccepted();
                    }
#endif
                    await CompleteTextGesture(selected,stamp,id);return;
                }
                if(ocrDemand!=null)ocrDemand.TrySetResult(true);
                var work=RecognitionAt(screen);
                if(work!=null){
                    var result=await work;
                    if(!GestureIsCurrent(stamp,id))return;
                    PublishWords(result,screen);
                    incomplete=result is IncompleteOcrPage;
                }
                if((IsText(start) || TextMode) && screen!=endScreen){
                    work=RecognitionAt(endScreen);
                    if(work!=null){
                        var result=await work;
                        if(!GestureIsCurrent(stamp,id))return;
                        PublishWords(result,endScreen);
                        incomplete|=result is IncompleteOcrPage;
                    }
                }
                selected=DragWords(words,start,finish,screen,endScreen,wholeWords);
                if(selected!=null && selected.Count>0){await CompleteTextGesture(selected,stamp,id);return;}
                if(TextMode){
                    RecognitionNotice(incomplete?Ui.T("Распознавание завершилось не для всех языков"):Ui.T("В этом месте не найден текст"));
                    return;
                }
                if(textDragSeen || selected!=null || gestureRead!=null && (gestureRead.Visual.IsFaulted ||
                        gestureRead.Visual.Status==TaskStatus.RanToCompletion && gestureRead.Visual.Result.FoundBand)){
                    RecognitionNotice(Ui.T("Не удалось выделить текст в этом диапазоне."));
                    return;
                }
                if(RecognitionAt(screen)==null){
                    RecognitionNotice(RecognitionFailure(false));
                    return;
                }
            }catch(OperationCanceledException){return;}
            catch(Exception){
                if(GestureIsCurrent(stamp,id))RecognitionNotice(RecognitionFailure(false));
                return;
            }finally{if(id==requestId){waitingForDrag=false;CancelGestureRecognition();}}
        }
        if(!GestureIsCurrent(stamp,id))return;
        if(incomplete){RecognitionNotice(RecognitionFailure(true));return;}
        region=bounds;
        if(region.Width<3 || region.Height<3){
            ink.Children.Clear();selection.Clear();region=Rect.Empty;
            if(photo && (pixel-start).Length<6 && !privateMode){
                var image=frozen;var seed=start;
                Rect guess;
                try{guess=await Task.Run(()=>ObjectBounds.Suggest(image,seed));}
                catch(Exception){guess=Rect.Empty;}
                if(!GestureIsCurrent(stamp,id) || image!=frozen || privateMode)return;
                region=Rect.Intersect(guess.IsEmpty?ObjectBounds.Around(image,seed):guess,DisplayAt(seed));
                if(region.IsEmpty || region.Width<1 || region.Height<1)return;
                forced=true;DrawFrame();if(confirmBox)EditRegion(true);else await SendRegion(false);
            }
            return;
        }
        if(photo){DrawFrame();if(confirmBox)EditRegion(true);else await SendRegion(modifying);return;}
        FinishShot(edit,end);
    }
    void FinishShot(bool edit,Point? release=null){
        if(mode=="video"){BeginRecording();return;}
        Point? origin=host.IsVisible?(Point?)host.PointToScreen(release??View(region.BottomRight)):null;
        DeliverShot(frozen,region,edit,origin,IntPtr.Zero);
    }
    static bool ReviewShot(bool edit,bool editorFirst,bool local,HashSet<string> apps,string source){
        return edit || editorFirst || ReviewPrint(local,apps,source,null);
    }
    void DeliverShot(BitmapSource picture,Rect box,bool edit,Point? origin,IntPtr cover){
        bool open=ReviewShot(edit,editorFirst,localSession,localApps,sourceApp);
        Shots.Animate=animate.IsChecked==true;
        Shots.Origin=origin;
        if(cover==IntPtr.Zero || host.IsVisible)Dismiss(!open);
        if(cover!=IntPtr.Zero){
            fastEntry=false;
            host.ShowActivated=true;host.Topmost=true;
            if(!open && previous!=IntPtr.Zero && GetForegroundWindow()==cover)SetForegroundWindow(previous);
        }
        try{
            var saved=Crop(picture,box);
            if(open)Shots.Open(saved);
            else Shots.Save(saved,false,quiet);
        }catch(Exception ex){MessageBox.Show(ex.Message,Ui.T("Не удалось создать снимок"));}
    }
    Task<string> sourceText;
    async void SelectAllText(){
        InvalidateGesture();
        int id=requestId,stamp=version;
        picked=null;pickedWords=null;sourceText=null;
        waitingForDrag=true;
        try{await CompleteTextGesture(PanelWords(),stamp,id,false);}
        finally{if(id==requestId){waitingForDrag=false;CancelGestureRecognition();}}
    }
    void SelectText(List<OcrWord> selected,bool manual=true){
        if(selected.Count==0)return;
        ink.Children.Clear();selection.Clear();region=Rect.Empty;
        MarkWords(selected,111);
        if(animate.IsChecked==true)marks.BeginAnimation(UIElement.OpacityProperty,Glide(.82,1,88));
        pickedWords=selected;picked=OcrSelection.Readable(selected);qr=null;
        sourceText=null;
        if(checkLetters && manual && !interfaceFrame && mode!="translate" && previous!=IntPtr.Zero){
            var screen=desktopBounds;
#if SCREEN_TEXT_TEST
            if(testSourceText!=null)sourceText=ScreenText.WithinBudget(testSourceText(picked));else
#endif
            sourceText=ScreenText.Check(previous,selected.Select(w=>new Rect(screen.Left+w.Bounds.X,screen.Top+w.Bounds.Y,
                w.Bounds.Width,w.Bounds.Height)).ToArray(),selected.Select(w=>w.Text).ToArray(),picked);
        }
        if(mode=="translate"){Translate();return;}
        SelectedTextActions();
    }
    void SelectedTextActions(string status=null){
        var first=pickedWords[0].Bounds;
        var area=PanelArea;
        if(Multiple){
            var screen=DisplayAt(new Point(first.Left+first.Width/2,first.Top+first.Height/2));
            area=new Rect(screen.X*host.Width/desktopBounds.Width,screen.Y*host.Height/desktopBounds.Height,
                screen.Width*host.Width/desktopBounds.Width,screen.Height*host.Height/desktopBounds.Height);
        }
        TextActions(SelectionTip(View(first),area,true),status);
    }
    void CancelPendingCopy(){++copyVersion;copyingText=false;}
    async void CopyText(){
        string text=phraseTranslation??picked;
        if(string.IsNullOrEmpty(text) || closingPanel || copyingText)return;
        int copy=++copyVersion,stamp=version,id=requestId;
        copyingText=true;
        try{
            if(phraseTranslation==null && checkLetters && sourceText!=null)text=(await sourceText)??text;
            if(copy!=copyVersion || !GestureIsCurrent(stamp,id))return;
#if SCREEN_TEXT_TEST
            if(testClipboard!=null)testClipboard(text);else
#endif
            Clipboard.SetText(text);
            Dismiss();
        }catch(Exception){
            if(copy!=copyVersion || !GestureIsCurrent(stamp,id))return;
            string message=Ui.T("Буфер недоступен. Попробуй ещё раз.");
            if(phraseTranslation!=null)ShowPhrase(message);
            else if(pickedWords!=null)SelectedTextActions(message);
            else TextActions(new Point(PanelCenter,PanelArea.Top+148),message);
        }finally{if(copy==copyVersion)copyingText=false;}
    }
    void TextActions(Point point,string status=null){
        bool local=UseLocalTranslation;
        var items=new List<FrameworkElement>{ActionButton(Ui.T("Копировать"),CopyText,true)};
        if(!privateMode)items.Add(ActionButton(Ui.T("Найти"),()=>Lookup(false)));
        if(NeedsTranslationPack){
            items.Add(ActionButton(Ui.T("Настроить перевод"),OpenTranslationOptions));
            if(status==null)status=TranslationRestriction;
        }else{
            var translate=ActionButton(Ui.T("Перевести"),Translate);
            translate.ToolTip=local?Ui.T("Перевести на этом ПК"):Ui.T("Google получит выделенный текст");
            items.Add(translate);
        }
        if(privateMode && status==null)status=Ui.T("Поиск Google отключён в локальном режиме");
        var val=picked.Trim();
        if(Http(val))items.Add(ActionButton(Ui.T("Открыть"),delegate{OpenLink(val);}));
        else if(System.Text.RegularExpressions.Regex.IsMatch(val,@"^[\w. +\-]+@[\w\-]+(\.[\w\-]+)+$") && val.IndexOf(' ')<0)
            items.Add(ActionButton(Ui.T("Написать"),delegate{OpenLink("mailto:"+val);}));
        if(qr!=null && picked==qr)items.Insert(0,Label(qr.Substring(0,Math.Min(qr.Length,64))));
        if(status!=null)items.Add(Label(status));
        Strip(point,items.ToArray());
    }
    void RefreshTextActions(string status=null){
        if(pickedWords!=null)SelectedTextActions(status);
        else TextActions(new Point(PanelCenter,PanelArea.Top+148),status);
    }
    void OpenLink(string url){
        try{
            if(MessageBox.Show(host,url,Ui.T("Открыть в приложении по умолчанию?"),MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});Dismiss();
        }catch{Notice(Ui.T("Ссылка недоступна"));}
    }
    void Translate(){Lookup(true);}
    async void Lookup(bool translate){
        if(closingPanel || string.IsNullOrWhiteSpace(picked))return;
        if(translate && NeedsTranslationPack){RefreshTextActions();return;}
        if(translate && UseLocalTranslation && picked.Length<=4500){TranslatePhrase();return;}
        if(privateMode || picked.Length>4500){
            string status=picked.Length>4500?Ui.T("Выбери фрагмент до 4500 символов."):
                translate?Ui.T("Онлайн-перевод отключён в локальном режиме"):Ui.T("Поиск Google отключён в локальном режиме");
            RefreshTextActions(status);
            return;
        }
        side=true;
        var value=picked;
        settingText=true;input.Text=value;settingText=false;
        await Search(translate?TranslationUrl(value,SelectionLanguage(value,lang)):Destination(value),null);
    }
    async Task SendRegion(bool debounce){
        if(privateMode){Notice(Ui.T("В локальном режиме Google Объектив отключён"));return;}
        int request=++requestId;
        if(debounce)await Task.Delay(editDelay);
        if(frozen==null || request!=requestId || showing || closingPanel || privateMode || region.IsEmpty)return;
        confirmBox=false;
        var frame=frozen;var box=region;
        awaiting=true;
        try{
#if !SCREEN_TEXT_TEST
            if(boot==null)Prepare(false);
#endif
            var encoding=Task.Run(()=>Encode(Crop(frame,box)));
            LiveBackdrop(true);
            var png=await encoding;
            if(frozen!=frame || request!=requestId || showing || closingPanel || privateMode)return;
            side=true;await Search(GoogleLens.Upload,png);
        }catch(Exception ex){if(requestId==request && !closingPanel)Notice(Ui.T("Ошибка фрагмента   ")+ex.Message);}
        finally{if(requestId==request)awaiting=false;}
    }
    void EditRegion(bool confirm=false){
        if(frozen==null || region.IsEmpty)return;
        modifying=photo=forced=true;
        confirmBox=confirm;
        tips.Children.Clear();DrawFrame();
        var box=View(region);
        FrameworkElement action=privateMode?(FrameworkElement)Label(Ui.T("В локальном режиме Google Объектив отключён")):
            ActionButton(Ui.T("Искать"),async delegate{await SendRegion(false);});
        Strip(SelectionTip(box,false),action,ActionButton(Ui.T("Очистить"),ClearSelection));
    }
    void OfferManual(){
        web.Visibility=Visibility.Hidden;
        Btn("manual").Visibility=Visibility.Visible;
        Get<Border>("offline").Visibility=Visibility.Visible;
    }
    void BeforeSearch(){
        LiveBackdrop(true);
        InvalidateGesture();dragging=false;Mouse.Capture(null);
        ink.Children.Clear();tips.Children.Clear();host.Cursor=null;
        Fade(selection,selection.Opacity,0,animate.IsChecked==true?175:1);
        Fade(freeze,freeze.Opacity,0,animate.IsChecked==true?210:1);
        var edge=searchLeft?HorizontalAlignment.Left:HorizontalAlignment.Right;
        sheet.HorizontalAlignment=side?edge:HorizontalAlignment.Center;
        sheet.Margin=side?PanelMargin(searchLeft?18:0,0,searchLeft?0:18):PanelMargin();
        sheet.VerticalAlignment=VerticalAlignment.Center;
        sheet.Height=Math.Min(1100,PanelArea.Height-36);
        Edges(.36);
    }
    void AfterSearch(bool fresh){
        side=false;
        if(restoring){
            selection.BeginAnimation(UIElement.OpacityProperty,null);selection.Opacity=1;
            Fade(freeze,freeze.Opacity,1,animate.IsChecked==true?145:1);
            return;
        }
        if(frozen!=null && !fresh){
            SelectMode("frame");
            var fade=Ease(freeze.Opacity,1,animate.IsChecked==true?195:1);
            fade.Completed+=delegate{if(!closed && host.IsVisible && !showing && !pending && !awaiting)LiveBackdrop(false);};
            freeze.BeginAnimation(UIElement.OpacityProperty,fade);
            if(recognition!=null && (recognition.IsCanceled || recognition.IsFaulted)){
                StartRecognition();
            }
            return;
        }
        if(frozen!=null){
            host.Hide();FlushDesktop();
            try{
                var frame=Grab(desktopBounds);
                StartFrame(frame);
            }catch{freeze.BeginAnimation(UIElement.OpacityProperty,null);freeze.Opacity=1;ClearSelection();}
            host.Show();host.Activate();input.Focus();input.SelectAll();
        }
    }
    bool TextShortcut(Key key,ModifierKeys modifiers){
        if((modifiers&ModifierKeys.Control)==0 || input.Text.Length!=0 || input.SelectionLength!=0)return false;
        if(key==Key.C){
            if(!string.IsNullOrEmpty(picked)){CopyText();return true;}
            if(confirmingText){copyAfterConfirmation=true;return true;}
        }
        if(key==Key.A && mode=="type" && PanelWords().Count>0){SelectAllText();return true;}
        return false;
    }
    void GestureKeys(object sender,KeyEventArgs e){
        if(!e.Handled && e.Key==Key.F11 && Keyboard.Modifiers==ModifierKeys.None && !dragging && frozen!=null){
            if(!e.IsRepeat)PeekTranslation(true);
            if(translationPeek){e.Handled=true;return;}
        }
        if(e.Handled || showing || closingPanel || PrefsOpen || frozen==null || !input.IsKeyboardFocusWithin)return;
        if(dragging && !photo && (e.Key==Key.LeftShift || e.Key==Key.RightShift) && EditHeld())editFirst=true;
        if(TextShortcut(e.Key,Keyboard.Modifiers)){e.Handled=true;return;}
        if(e.Key==Key.Enter && !region.IsEmpty && !photo && !dragging && input.Text.Length==0){
            e.Handled=true;
            if(region.Width>0 && region.Height>0)FinishShot((Keyboard.Modifiers&ModifierKeys.Shift)!=0);
            return;
        }
        // Only the explicit action may send OCR content. A focused button handles its own Enter.
        if(e.Key==Key.Enter && !string.IsNullOrEmpty(picked) && input.Text.Length==0){e.Handled=true;return;}
        if(dragging || awaiting || modifying || photo && !region.IsEmpty || (Keyboard.Modifiers&ModifierKeys.Shift)==0 || input.Text.Length>0)return;
        if(e.Key!=Key.Right && e.Key!=Key.Left && e.Key!=Key.Up && e.Key!=Key.Down)return;
        e.Handled=true;
        StepRegion(e.Key,Keyboard.Modifiers,Mouse.GetPosition(host));
    }
    void StepRegion(Key key,ModifierKeys modifiers,Point cursor){
        if(region.IsEmpty){
            ClearSelection();
            var start=Pixel(cursor);
            anchor=new Point(Math.Round(start.X),Math.Round(start.Y));photo=false;
            region=new Rect(anchor,anchor);
        }
        // Keep both ends in source pixels. The view may have moved or zoomed between keys.
        var end=new Point(anchor.X==region.Left?region.Right:region.Left,
                          anchor.Y==region.Top?region.Bottom:region.Top);
        double step=(modifiers&ModifierKeys.Control)==0?1:10;
        end.X=Clamp(end.X+(key==Key.Left?-step:key==Key.Right?step:0),frozen.PixelWidth);
        end.Y=Clamp(end.Y+(key==Key.Up?-step:key==Key.Down?step:0),frozen.PixelHeight);
        region=new Rect(anchor,end);DrawFrame();
    }
}
