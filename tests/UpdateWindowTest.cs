#if !UPDATE_WINDOW_TEST
#error Run with an isolated settings profile.
#endif
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;

static class UpdateWindowTest {
    [STAThread] static void Main(string[] args){
        string language=args.Length==0?"ru-RU":args[0];
        if(args.Length>1 || (language!="ru-RU" && language!="en-US"))
            throw new ArgumentException("Expected ru-RU or en-US");
        var culture=CultureInfo.GetCultureInfo(language);
        CultureInfo.DefaultThreadCurrentUICulture=culture;
        System.Threading.Thread.CurrentThread.CurrentUICulture=culture;
        if(Ui.Russian!=(language=="ru-RU"))throw new Exception("Wrong UI culture: "+language);
        Console.WriteLine("Testing ScreenPick UI in "+language);
        var app=new Application();
        new Motion(false).CheckUpdateWindow();
        app.Shutdown();
    }
}

internal sealed partial class GuideLesson {
    static void Verify(bool ok,string label){if(!ok)throw new Exception("guide: "+label);}
    static void Press(Panel area,string title){
        foreach(UIElement child in area.Children){
            var row=child is Border?((Border)child).Child as Panel:child as Panel;
            if(row==null)continue;
            foreach(UIElement element in row.Children){
                var button=element as Button;
                if(button==null || System.Windows.Automation.AutomationProperties.GetName(button)!=title)continue;
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                return;
            }
        }
        throw new Exception("guide: missing action "+title);
    }
    void CheckLessonBar(double center){
        overlay.UpdateLayout();
        var bar=(Border)overlay.Children[overlay.Children.Count-1];
        Verify(bar.ActualWidth>0 && Math.Abs(Canvas.GetLeft(bar)+bar.ActualWidth/2-center)<1,"localized actions centered over the practice target");
    }
    internal void CheckLessons(){
        var content=(FrameworkElement)view.Content;
        content.Measure(new Size(view.Width,view.Height));
        content.Arrange(new Rect(0,0,view.Width,view.Height));
        CheckLessonBar(265.5);
        var bottom=new Point(230,scene.ActualHeight-1);
        Verify(bottom.Y>516 && Limit(bottom)==bottom && VideoFrame.Bottom==bottom.Y,"full practice area reaches the lesson bar");
        var top=new Point(230,148);
        var word=new Point(151,470);
        string nextShot=Ui.Russian?"Далее · Снимок":"Next · Screenshot";
        Verify(tab=="search" && nav.Children.Count==6 && !VideoBusy,"search first");
        Verify(((TextBlock)panel.Children[0]).Text==(Ui.Russian?"Поиск в один клик":"One-click search") &&
            position.Text==(Ui.Russian?"Урок 1 из 6":"Lesson 1 of 6"),"localized first lesson");
        Search(Ui.Russian?"северное сияние":"northern lights");
        CheckLessonBar(265.5);
        Press(overlay,Ui.Russian?"Попробовать Google Lens":"Try Google Lens");
        Verify(triedWords && triedLens && lens,"both searches without restarting the lesson");
        Press(panel,nextShot);
        Verify(tab=="shot","both searches advance to snapshot");
        Open("search");
        Finish(top,top,MouseButton.Right,ModifierKeys.Control);
        Verify(confirm && lens,"review before Lens");
        Lens(peak);
        Verify(!confirm && lens && selection.Width==382,"offline Lens results");
        Verify(((TextBlock)panel.Children[0]).Text==(Ui.Russian?"Похожие фотографии":"Similar photos"),"Lens headline");
        foreach(string name in new[]{"Денали на закате","Массив Аннапурна","Денали с высоты"}){
            Press(panel,Ui.T(name));
            Verify(lens && query.Text=="" && back!=null && selection.Visibility==Visibility.Hidden,"expand in Lens");
        }
        back();
        Verify(lens && selection.Visibility==Visibility.Visible,"return to Lens");
        Press(panel,nextShot);
        Verify(tab=="shot" && !lens,"never repeat search after Lens");
        Lens(peak);
        Finish(word,word,MouseButton.Right,ModifierKeys.None);
        Verify(lens && lessonText==null,"explicit Lens wins on a word");
        Search(example);
        Verify(query.Text==example && !lens,"typed search");
        Search(Ui.Russian?"  северное сияние ":"  NORTHERN lights ");
        Verify(((TextBlock)panel.Children[0]).Text==(Ui.Russian?"Северное сияние":"Northern lights"),"case insensitive example");
        Search("Где эта гора?");
        Verify(query.Text=="Где эта гора?","query text stays in the user's language");
        Press(panel,nextShot);
        Verify(tab=="shot","unprepared query can continue");
        Open("search");
        Finish(new Point(380,470),word,MouseButton.Right,ModifierKeys.None);
        Verify(tab=="text" && lessonText=="Northern lights","reverse selection");
        Search(lessonText,()=>PickWords(new Point(380,470),word,true));
        Verify(tab=="text","search in selection stays in lesson");
        Press(panel,Ui.T("К выделению"));
        Paste();
        Verify(lessonText=="Northern lights" && pendingText==null,"selection alone is not a copy");
        CopyText(lessonText);
        Verify(pendingText=="Northern lights","local copy");
        Paste();
        Verify(pendingText==null,"local paste");
        Press(panel,Ui.Russian?"Далее · Перевод":"Next · Translation");
        Verify(tab=="translate","paste advances to translation");
        WordResult(new[]{practiceWords[4]},false,compared:true);
        Verify(tab=="translate" && lessonText=="Northern","original keeps phrase in translation");
        Open("text");
        SelectAllWords();
        Verify(lessonText=="FIELD NOTES / 01\r\nNorthern lights","all lines");
        Open("translate");
        CheckLessonBar(289.5);
        Verify(((TextBlock)panel.Children[0]).Text==(Ui.Russian?"Перевод на фото":"English → Russian"),"translation direction");
        Verify(lessonText=="ПОЛЕВЫЕ ЗАМЕТКИ / 01\r\nСеверное сияние","both translations");
        Finish(word,word,MouseButton.Right,ModifierKeys.Alt);
        Verify(lens && tab=="search","Alt selects photo");
        Open("shot");
        Finish(top,new Point(111,82),MouseButton.Left,ModifierKeys.None);
        Verify(pendingShot.PixelWidth==119 && pendingShot.PixelHeight==66,"crop backwards");
        var fragment=pendingShot;
        Result(fragment,true);
        Verify(overlay.Background==null,"a stray click cannot replace the edited shot");
        Options();Resume();
        Verify(tab=="edit" && pendingShot==fragment,"setup roundtrip preserves the edited screenshot");
        Press(panel,Ui.Russian?"Далее · Текст":"Next · Text");
        Verify(tab=="text" && pendingShot==null,"no second paste required");
        Open("edit");
        Verify(pendingShot==null && overlay.Children.Count>0,"clear previous example");
        Open("translate");
        Press(panel,Ui.Russian?"Далее · Запись":"Next · Record");
        Verify(tab=="video","translation advances to video");
        VideoRegion(new Rect(0,0,2,2));
        Verify(!VideoBusy,"tiny area rejected");
        videoMic=true;
        VideoRegion(peak);
        Verify(VideoBusy,"video countdown");
        EndVideo();
        Verify(!VideoBusy && videoMic,"cancel preserves choices");
        VideoRegion(VideoFrame);
        Verify(VideoBusy,"full-screen practice recording");
        Open("search");
        Verify(!VideoBusy && !videoMic && !lens && query.Text=="","leaving video releases timer");
        VideoLesson();
        VideoRegion(peak);
        videoLive=true;
        EndVideo();
        Verify(start.Visibility==Visibility.Collapsed && !VideoBusy,"one finish action");
        Press(panel,Ui.Russian?"К настройке":"Set up");
        Verify(options.Visibility==Visibility.Visible && nav.Visibility==Visibility.Collapsed,"setup replaces lesson navigation");
        Resume();
        Verify(tab=="video" && nav.Visibility==Visibility.Visible && start.Visibility==Visibility.Collapsed && !VideoBusy,"return to completed lesson");
        Console.WriteLine("PASS interactive guide, search, OCR, translation, snapshot and recording lifecycle");
    }
}

sealed partial class Motion {
    static void ExpectWindow(bool ok,string label){if(!ok)throw new Exception(label);}
    sealed partial class Immediate {
        internal void CheckPanelCursor(){
            if(sprites[0]==null)return; // High contrast goes straight to WPF.
            left=12;top=20;fieldWidth=IdleSearchWidth;modes=3;motion=true;
            using(var surface=new Dib(1200,220)){
                foreach(double scale in new[]{1,1.25,2}){
                    dpi=scale;
                    DrawPanel(surface.DC,100,100);
                    CheckPointer(DockInset+22,Forms.Cursors.Cross);
                    DrawPanel(surface.DC,300,300);
                    for(int i=0;i<6;i++)
                        CheckPointer(DockInset+DockStep*i+22,Forms.Cursors.Hand);
                    CheckPointer(DockFieldX+16,Forms.Cursors.Hand);
                    CheckPointer(DockFieldX+60,Forms.Cursors.IBeam);
                    CheckPointer(DockFieldX-5,Forms.Cursors.Arrow);
                    int options=DockFieldX+IdleSearchWidth+DockDivider;
                    CheckPointer(options+22,Forms.Cursors.Hand);
                    CheckPointer(options+66,Forms.Cursors.Hand);
                    CheckPointer(options+100,Forms.Cursors.Cross);
                    button=1;
                    CheckPointer(options+22,Forms.Cursors.Cross);
                    button=0;
                }
            }
            Console.WriteLine("PASS native toolbar cursors during entry at 100, 125 and 200 percent");
        }
        void CheckPointer(int offset,Forms.Cursor expected){
            ExpectWindow(PanelCursor(D(left+offset),D(top+28))==expected,"native cursor at "+offset+" scale "+dpi);
        }
    }
    static void CheckSelectionReturn(){
        var marker=new Selection();
        var area=new Rect(0,0,200,90);
        var pixels=new System.Windows.Media.Imaging.WriteableBitmap(200,90,96,96,PixelFormats.Bgr32,null);
        var sample=new byte[16];
        marker.Measure(area.Size);marker.Arrange(area);
        foreach(int x in new[]{180,140,84,68,50,47,112}){
            var start=new Point(50,15);
            marker.Show(pixels,area,new Rect(start,new Point(x,75)),false,null,false,true,start);
            marker.UpdateLayout();
            var frame=new System.Windows.Media.Imaging.RenderTargetBitmap(200,90,96,96,PixelFormats.Pbgra32);
            frame.Render(marker);
            frame.CopyPixels(new Int32Rect(x-2,40,4,1),sample,16,0);
            ExpectWindow(Math.Max(sample[4],sample[8])>=120,"missing WPF edge at "+x);
        }
        marker.Clear();
    }
    static void CheckTranslationFiles(){
        var bytes=new byte[]{97,98,99};
        const string hash="BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD";
        foreach(int size in new[]{2,3,4}){
            bool rejected=false;
            try{TranslationPack.CopyVerified(new MemoryStream(bytes),Stream.Null,size,hash,_=>{},System.Threading.CancellationToken.None);}
            catch(InvalidDataException){rejected=true;}
            ExpectWindow(rejected==(size!=3),"package size");
        }
        bytes[2]++;
        try{
            TranslationPack.CopyVerified(new MemoryStream(bytes),Stream.Null,3,hash,_=>{},System.Threading.CancellationToken.None);
            throw new Exception("accepted changed package");
        }catch(InvalidDataException){}
    }
    void CheckEditorThemes(Window view){
        var image=new System.Windows.Media.Imaging.WriteableBitmap(32,24,96,96,PixelFormats.Bgra32,null);
        theme="dark";
        new Editor(new[]{new Shots.Shot(image)});
        Window editor=null;
        foreach(Window w in Application.Current.Windows)if(w.FindName("stage")!=null)editor=w;
        ExpectWindow(editor!=null,"editor created before changing preferences");
        new System.Windows.Interop.WindowInteropHelper(editor).EnsureHandle();
        try{
            ((ListBox)view.FindName("sections")).SelectedIndex=5;
            var rows=(StackPanel)view.FindName("rows");
            var root=(FrameworkElement)view.Content;
            var size=new Size(936,680);
            foreach(string name in new[]{"Светлая","Тёмная","Windows"}){
                root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
                FindAction<RadioButton>(rows,Ui.T("Тема")+" · "+Ui.T(name)).IsChecked=true;
                string expected=name=="Светлая"?"light":name=="Тёмная"?"dark":"system";
                ExpectWindow(theme==expected && Array.IndexOf(File.ReadAllLines(settingsFile),"theme="+expected)>=0,
                    "settings persisted "+expected);
                ExpectWindow(((SolidColorBrush)editor.Foreground).Color==((SolidColorBrush)view.Foreground).Color &&
                    (SystemParameters.HighContrast || ((SolidColorBrush)editor.Background).Color.R>128==lightTheme),
                    "open editor and settings follow "+expected);
            }
        }finally{editor.Close();}
        Console.WriteLine("PASS settings controls switch the existing editor through light, dark and Windows");
    }
    void CheckDockPalette(){
        foreach(bool light in new[]{true,false}){
            var stops=Palette(host,light,false).GradientStops;
            var first=stops[0].Color;
            var last=stops[stops.Count-1].Color;
            ExpectWindow(first.B-first.R>=25 && last.R-last.G>=10,"visible cool to warm dock");
            foreach(string name in new[]{"frame","video","lens","whole","type","translate"})
                ExpectWindow(Get<Button>(name).FindResource("InkColor")==host.Resources["InkColor"],
                    "capture tool inherits neutral ink "+name);
        }
        Palette(host,lightTheme,contrastTheme);
    }
    void CheckKeyboardCue(Window view){
        var source=System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(host).EnsureHandle());
        Action<Key> press=key=>view.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,key){
            RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Func<bool> visible=()=>Equals(view.Resources["KeyboardCue"],Visibility.Visible);
        ExpectWindow(!visible(),"no ring on open");
        press(Key.A);
        ExpectWindow(!visible(),"typing does not start navigation");
        foreach(var key in new[]{Key.Tab,Key.Down}){
            press(key);
            ExpectWindow(visible(),"keyboard cue "+key);
            view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){
                RoutedEvent=Mouse.PreviewMouseDownEvent});
            ExpectWindow(!visible(),"pointer clears cue without moving focus");
        }
        foreach(bool light in new[]{true,false}){
            PreferencePalette(view,light,false);
            ExpectWindow(view.Resources["Focus"] is Brush && view.Resources["SelectedInk"]==view.Resources["Ink"],
                "neutral selection text and separate focus brush");
            ExpectWindow(view.Resources["NavSelection"]==view.Resources["Selection"],"themed navigation");
        }
        PreferencePalette(view,false,true);
        var current=(ListBoxItem)((ListBox)view.FindName("sections")).SelectedItem;
        var root=(FrameworkElement)view.Content;
        var size=new Size(936,680);
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
        var row=(Border)current.Template.FindName("item",current);
        var icon=(System.Windows.Shapes.Path)((Panel)current.Content).Children[0];
        ExpectWindow(row.Background==SystemColors.WindowBrush && current.Foreground==SystemColors.WindowTextBrush &&
            icon.Stroke==SystemColors.WindowTextBrush && current.FontWeight==FontWeights.SemiBold &&
            ((Border)current.Template.FindName("active",current)).Visibility==Visibility.Visible &&
            view.Resources["SelectedInk"]==SystemColors.HighlightTextBrush,"legible selected section in high contrast");
        PreferencePalette(view,lightTheme,SystemParameters.HighContrast);
    }
    static T FindAction<T>(DependencyObject root,string text) where T:FrameworkElement {
        var b=root as T;
        var button=b as Button;
        if(b!=null && (System.Windows.Automation.AutomationProperties.GetName(b)==text ||
            button!=null && Equals(button.Content,text)))return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var match=FindAction<T>(VisualTreeHelper.GetChild(root,i),text);
            if(match!=null)return match;
        }
        return null;
    }
    static int MenuBackground(Window view){
        var root=(FrameworkElement)view.Content;
        root.UpdateLayout();
        var image=new System.Windows.Media.Imaging.RenderTargetBitmap(200,160,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        var sample=new int[1];
        image.CopyPixels(new Int32Rect(187,150,1,1),sample,4,0);
        return sample[0];
    }
    void CheckMotionInterruptions(Window view,ListBox menu){
        // Synchronous changes cover the interval before WPF advances its first clock tick.
        var thumb=new Border{RenderTransform=new TranslateTransform(7,0)};
        MoveThumb(thumb,true,true);
        ExpectWindow(thumb.RenderTransform.Value.OffsetX==-12,"switch preserves its screen position on reversal");
        MoveThumb(thumb,false,true);
        ExpectWindow(thumb.RenderTransform.Value.OffsetX==7,"immediate switch reversal must not jump");
        MoveThumb(thumb,true,false);
        ExpectWindow(thumb.RenderTransform.Value.IsIdentity,"switch settles immediately with motion disabled");

        var page=(FrameworkElement)view.FindName("page");
        animate.IsChecked=true;
        menu.SelectedIndex=4;
        var move=page.RenderTransform;
        menu.SelectedIndex=5;
        ExpectWindow(ReferenceEquals(move,page.RenderTransform),"navigation must not restart the same panel transition");
        bool previous=color;
        foreach(bool enabled in new[]{false,true}){
            color=enabled;
            var guide=CreateGuide(null,enabled);
            var keys=(CheckBox)guide.FindName("hotkeys");
            var startup=(CheckBox)guide.FindName("startup");
            var local=(CheckBox)guide.FindName("offline");
            ExpectWindow(guide.Title==(Ui.Russian?"Знакомство со ScreenPick":"Welcome to ScreenPick") &&
                (string)keys.Content==(Ui.Russian?"Горячие клавиши":"Keyboard shortcuts") &&
                ((TextBlock)guide.FindName("placeholder")).Text==(Ui.Russian?"Найти в Google…":"Search Google…"),
                "localized XAML in tutorial and setup");
            if(enabled){
                ExpectWindow(keys.IsChecked==true && startup.IsChecked==startup.IsEnabled && local.IsChecked==false,
                    "fresh profile suggests shortcuts and available startup, Google allowed");
                ((Button)guide.FindName("start")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                keys.IsChecked=false;
                startup.IsChecked=false;
                local.IsChecked=true;
                ExpectWindow(((TextBlock)guide.FindName("privacy")).Text.StartsWith(Ui.Russian?"Поиск отключён.":"Search is off.") &&
                    (shortcut!="" || (string)((Button)guide.FindName("trial")).Content==(Ui.Russian?"Открыть захват":"Open capture panel")),"switch changes without a mouse click update instructions");
                ((Button)guide.FindName("back")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)guide.FindName("start")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ExpectWindow(keys.IsChecked==false && startup.IsChecked==false && local.IsChecked==true,"keep user choices on setup return");
                ((Button)guide.FindName("back")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }else{
                bool accessible;
                ExpectWindow(keys.IsChecked==snipKeys && startup.IsChecked==CurrentStartup(out accessible) && local.IsChecked==offline,
                    "existing profile keeps prior choices");
            }
            var edge=(Grid)guide.FindName("edge");
            ExpectWindow((edge.Children.Count!=0)==(enabled && SettingsMotion && !SystemParameters.HighContrast),
                "first-run tutorial respects edge light preference");
            if(enabled)((GuideLesson)guide.Tag).CheckLessons();
            guide.Close();
        }
        color=previous;
        animate.IsChecked=false;
        menu.SelectedIndex=1;
        ExpectWindow(page.Opacity==1 && page.RenderTransform.Value.IsIdentity,"reduced motion cancels an interrupted page entrance");
        Console.WriteLine("PASS switch reversals, rapid section changes, guide lighting and interrupted page entrance");
    }
    static void CheckSwitchLayout(Window view,CheckBox box){
        var root=(FrameworkElement)view.Content;
        var card=(Border)((StackPanel)box.Parent).Parent;
        var focus=new Control{Style=box.FocusVisualStyle};
        foreach(double width in new[]{view.MinWidth,936}){
            var size=new Size(width,680);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            focus.Measure(box.RenderSize);focus.Arrange(new Rect(box.RenderSize));
            var outline=(Border)VisualTreeHelper.GetChild(focus,0);
            var inset=box.TranslatePoint(outline.TranslatePoint(new Point(),focus),card);
            double right=card.ActualWidth-inset.X-outline.ActualWidth;
            double bottom=card.ActualHeight-inset.Y-outline.ActualHeight;
            ExpectWindow(inset.X>=3 && inset.Y>=3 && Math.Abs(inset.X-inset.Y)<1.1 &&
                Math.Abs(inset.X-right)<1.1 && Math.Abs(inset.Y-bottom)<1.1,"even switch focus inset "+width);
        }
    }
    static void CheckUpdateLayout(Window view,bool compact){
        var root=(FrameworkElement)view.Content;
        var size=compact?new Size(view.MinWidth,view.MinHeight):new Size(936,680);
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
        var quit=(Button)view.FindName("quit");
        ExpectWindow(quit.Visibility==Visibility.Visible && quit.ActualWidth>150 && quit.ActualHeight>=35 &&
            System.Windows.Automation.AutomationProperties.GetAcceleratorKey(quit)=="Ctrl+Q","visible exit "+size);
        var card=(Border)((StackPanel)view.FindName("rows")).Children[0];
        var primary=(Button)card.FindName("primary");
        var link=(Button)card.FindName("secondary");
        ExpectWindow(primary.Background==view.Resources["WaveAction"] && primary.Foreground==view.Resources["WaveActionInk"],
            "settings primary action uses the shared fill and ink");
        ExpectWindow(primary.MinHeight>=42 && link.MinHeight>=42 && primary.ActualHeight>=41 && link.ActualHeight>=41 &&
            primary.ActualWidth>100 && link.ActualWidth>100,"buttons "+size+" "+primary.RenderSize+" "+link.RenderSize);
        ExpectWindow(((FrameworkElement)card.FindName("picture")).Visibility==
            (compact || SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible),"responsive artwork");
    }
    static void CheckProjectDescription(Button button,string expected){
        ExpectWindow(button!=null,"missing project link: "+expected);
        var lines=(Grid)((DockPanel)button.Content).Children[1];
        var description=(TextBlock)lines.Children[1];
        ExpectWindow(description.Text==expected && description.TextWrapping==TextWrapping.Wrap &&
            description.ActualWidth>0 && description.ActualHeight>0 &&
            description.ActualHeight+description.Margin.Top+description.Margin.Bottom>=description.DesiredSize.Height-1 &&
            System.Windows.Automation.AutomationProperties.GetHelpText(button).StartsWith(expected),
            "project description and screen reader text: "+expected);
    }
    void CheckUpdatesOnOpen(){
        registered=true;
        automaticUpdates=true;
        string available=Ui.Russian?"Доступна версия ":"New version: ";
        string install=Ui.Russian?"Обновить и перезапустить":"Update and restart";
        string error=Ui.Russian?"Не удалось проверить обновления":"Couldn't check for updates";
        var stale=new Version("99.0.1");
        var latest=new Version("99.0.2");
        Updates.Remember(updateCache,stale);
        skippedVersion=stale.ToString();
        var view=CreatePreferences();
        var menu=(ListBox)view.FindName("sections");
        var rows=(StackPanel)view.FindName("rows");
        var notice=(Button)view.FindName("updateNotice");
        Func<Border> enter=()=>{
            menu.SelectedItem=view.FindName("updatesItem");
            var card=(Border)rows.Children[0];
            card.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            return card;
        };
        int calls=0;
        var pending=new TaskCompletionSource<Updates.Package>();
        requestRelease=delegate{calls++;return pending.Task;};
        var first=enter();
        ExpectWindow(calls==1 && menu.IsEnabled && !((Button)first.FindName("primary")).IsEnabled &&
            !installingUpdate && !applyingUpdate,"cached offer triggers a non-blocking check, never an installation");
        menu.SelectedIndex=0;
        var again=enter();
        ExpectWindow(calls==1 && again!=first,"share only the unfinished request");
        pending.SetResult(new Updates.Package{Version=latest});
        ExpectWindow(Updates.Pending(updateCache)==latest && notice.Visibility==Visibility.Visible &&
            ((TextBlock)view.FindName("noticeVersion")).Text=="ScreenPick "+latest &&
            ((TextBlock)again.FindName("headline")).Text==available+latest &&
            FindAction<Button>(rows,install).IsEnabled,"replace the stale offer and badge on entry");
        var newer=new Version("99.0.3");
        requestRelease=()=>Task.FromResult(new Updates.Package{Version=newer});
        FindAction<Button>(rows,install).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ExpectWindow(Updates.Pending(updateCache)==newer && !installingUpdate && menu.IsEnabled &&
            ((TextBlock)again.FindName("headline")).Text==available+newer,
            "an install click checks again and requires confirmation when the release changes");
        menu.SelectedIndex=0;
        automaticUpdates=false;
        requestRelease=delegate{calls++;return Task.FromResult(new Updates.Package{Version=Updates.Current});};
        var fresh=enter();
        ExpectWindow(calls==2 && Updates.Pending(updateCache)==null && notice.Visibility==Visibility.Collapsed &&
            ((TextBlock)fresh.FindName("headline")).Text==(Ui.Russian?"Всё актуально":"You're up to date"),"opening checks again with daily checks disabled");
        menu.SelectedIndex=0;
        Updates.Remember(updateCache,stale);
        pending=new TaskCompletionSource<Updates.Package>();
        pending.SetException(new System.Net.WebException());
        requestRelease=()=>pending.Task;
        var failed=enter();
        var retry=FindAction<Button>(rows,Ui.T("Повторить проверку"));
        ExpectWindow(retry!=null && retry.IsEnabled && Updates.Pending(updateCache)==stale &&
            ((TextBlock)failed.FindName("headline")).Text==error,"offline preserves the cache and offers retry");
        var daily=FindAction<CheckBox>(rows,Ui.T("Проверять обновления раз в сутки"));
        daily.IsChecked=true;
        daily.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        ExpectWindow(FindAction<Button>(rows,Ui.T("Повторить проверку"))==retry &&
            ((TextBlock)failed.FindName("headline")).Text==error,
            "changing daily reminders must not turn retry into installation of a stale offer");
        requestRelease=()=>Task.FromResult(new Updates.Package{Version=latest});
        using(var cache=File.Open(updateCache,FileMode.Open,FileAccess.Read,FileShare.Read)){
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow(Updates.Pending(updateCache)==stale &&
                ((TextBlock)failed.FindName("headline")).Text==available+latest &&
                ((TextBlock)view.FindName("noticeVersion")).Text=="ScreenPick "+latest,
                "a locked cache must not replace a fresh update in the sidebar");
        }
        menu.SelectedIndex=0;
        enter();
        ExpectWindow(Updates.Pending(updateCache)==latest && !installingUpdate && !applyingUpdate,"next check repairs the cache");
        menu.SelectedIndex=0;
        pending=new TaskCompletionSource<Updates.Package>();
        requestRelease=()=>pending.Task;
        enter();
        daily=FindAction<CheckBox>(rows,Ui.T("Проверять обновления раз в сутки"));
        daily.IsChecked=false;
        daily.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        ExpectWindow(notice.Visibility==Visibility.Collapsed,"disable notifications during an in-flight check immediately");
        ClosePrefs();
        pending.SetResult(new Updates.Package{Version=stale});
        ExpectWindow(Updates.Pending(updateCache)==latest,"ignore late result after close");
        registered=false;
        view=CreatePreferences();
        menu=(ListBox)view.FindName("sections");
        rows=(StackPanel)view.FindName("rows");
        requestRelease=()=>Task.FromResult(new Updates.Package{Version=stale});
        enter();
        ExpectWindow(FindAction<Button>(rows,Ui.Russian?"Открыть на GitHub":"Open on GitHub")!=null && Updates.Pending(updateCache)==latest,
            "portable checks without writing the installed cache or launching a browser");
        ClosePrefs();
        registered=true;
        Updates.Remember(updateCache,Updates.Current);
        view=CreatePreferences(true);
        var confirmation=(Border)((StackPanel)view.FindName("rows")).Children[0];
        requestRelease=()=>Task.FromResult(new Updates.Package{Version=Updates.Current});
        confirmation.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        ExpectWindow(((TextBlock)confirmation.FindName("headline")).Text==Ui.T("Версия ")+Updates.Current+Ui.T(" установлена"),
            "a check preserves the confirmation on the first visit after setup");
        ClosePrefs();
        Console.WriteLine("PASS update on entry, cached and muted offers, navigation, daily opt-out, offline, retry, close and portable");
    }
    void CheckLockedProfile(Window view){
        bool original=captureInterface;
        var before=File.ReadAllText(settingsFile);
        using(var signal=new System.Threading.AutoResetEvent(false)){
            int activation;
            using(var locked=File.Open(settingsFile,FileMode.Open,FileAccess.Read,FileShare.None)){
                signal.Set();
                ExpectWindow(ReadShortcutSettings(new[]{signal},out activation)==null && activation==0,
                    "a locked profile must still allow explicit activation");
            }
            var temporary=File.Open(settingsFile,FileMode.Open,FileAccess.Read,FileShare.None);
            var unlock=Task.Run(async delegate{await Task.Delay(180);temporary.Dispose();});
            var restored=ReadShortcutSettings(new[]{signal},out activation);
            unlock.GetAwaiter().GetResult();
            ExpectWindow(restored!=null && Array.IndexOf(restored,"guide=1")>=0,
                "a transient lock must not permanently discard the resident shortcut map");
        }
        using(var locked=File.Open(settingsFile,FileMode.Open,FileAccess.Read,FileShare.None)){
            ExpectWindow(!NeedsGuide(),"an inaccessible profile must not open first-run setup");
            captureInterface=!original;
            Persist();
        }
        var warning=(FrameworkElement)view.FindName("saveWarning");
        ExpectWindow(warning!=null && warning.Visibility==Visibility.Visible && File.ReadAllText(settingsFile)==before,
            "failed save must be visible in settings and preserve the previous profile");
        ((Button)view.FindName("retrySave")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ExpectWindow(warning.Visibility==Visibility.Collapsed && File.ReadAllText(settingsFile)!=before,
            "retry writes the pending preference and dismisses the warning");
        captureInterface=original;
        LoadSettings();
        ExpectWindow(captureInterface!=original,"retry survived a reload");
        captureInterface=original;
        Persist();
        Console.WriteLine("PASS locked settings, first-run guard, visible write failure and retry");
    }
    void CheckMigratedKeyLabels(){
        var original=shortcuts;
        try{
            shortcuts=ShortcutMap.Read(new[]{"snip=1","key=Win+Shift+R"});
            var rows=new StackPanel();
            KeyboardOptions(rows);
            ExpectWindow(FindAction<Button>(rows,Ui.Russian?"Назначить сочетание для записи видео":"Set a shortcut for screen recording")!=null &&
                FindAction<Button>(rows,Ui.Russian?"Удалить сочетание для записи видео":"Remove the shortcut for screen recording")!=null,
                "a migrated recording shortcut must not be announced as a screenshot");
        }finally{shortcuts=original;}
    }
    internal void CheckUpdateWindow(){
        desktop=true;
        InitGestures();
        using(var first=new Immediate(new[]{"anim=1","color=0"}))first.CheckPanelCursor();
        CheckSelectionReturn();
        CheckDockPalette();
        registered=true;
        animate.IsChecked=false;
        try{
            ExpectWindow(CanExitForSetup(this),"idle setup handoff");
            using(translationDownload=new System.Threading.CancellationTokenSource()){
                ExpectWindow(!CanExitForSetup(this),"setup during language download");
            }
            translationDownload=null;
            applyingUpdate=true;
            ExpectWindow(!CanExitForSetup(this),"competing update");
            applyingUpdate=false;
            var pendingEditor=new Window();
            ExpectWindow(!CanExitForSetup(this),"setup while another window owns the document");
            pendingEditor.Close();
            ExpectWindow(CanExitForSetup(this),"setup after document closes");
            Console.WriteLine("PASS manual setup waits for outstanding work");
            Updates.Remember(updateCache,Updates.Current);
            animate.IsChecked=true;
            var resumed=CreatePreferences(true);
            var resumedRows=(StackPanel)resumed.FindName("rows");
            var resumedCard=(Border)resumedRows.Children[0];
            ExpectWindow(((ListBox)resumed.FindName("sections")).SelectedItem==resumed.FindName("updatesItem") &&
                ((TextBlock)resumedCard.FindName("headline")).Text==(Ui.Russian?"Версия "+Updates.Current+" установлена":"Version "+Updates.Current+" installed") &&
                ((Button)resumedCard.FindName("primary")).Content as string==(Ui.Russian?"Что нового":"What's new"),"open the installed release");
            ExpectWindow(guideVisits==0 && !host.IsVisible && boot==null && resumed.Owner==null &&
                !((StackPanel)resumed.FindName("page")).HasAnimatedProperties,"standalone return without intro or cold animation");
            CheckUpdateLayout(resumed,false);
            CheckUpdateLayout(resumed,true);
            ExpectWindow(FindAction<Button>(resumedRows,"Day by Day")==null &&
                FindAction<Button>(resumedRows,"Krusofiya VPN")==null,"clean update confirmation");
            var resumedMenu=(ListBox)resumed.FindName("sections");
            resumedMenu.SelectedIndex=0;
            resumedMenu.SelectedItem=resumed.FindName("updatesItem");
            ExpectWindow(((TextBlock)((Border)resumedRows.Children[0]).FindName("headline")).Text==Ui.T("Всё актуально"),"one-time confirmation");
            ClosePrefs();
            animate.IsChecked=false;
            var view=CreatePreferences();
            ExpectWindow(view.Title==(Ui.Russian?"Настройки ScreenPick":"ScreenPick settings"),"localized settings title");
            CheckKeyboardCue(view);
            var menu=(ListBox)view.FindName("sections");
            var notice=(Button)view.FindName("updateNotice");
            var dot=(FrameworkElement)view.FindName("updateDot");
            var rows=(StackPanel)view.FindName("rows");
            ExpectWindow(menu.Items.Count==8 && notice.Visibility==Visibility.Collapsed,"clean first visit");
            ExpectWindow(view.AllowsTransparency,"settings supports whole-window fade");
            ExpectWindow(menu.SelectedIndex==0 && (int)((ListBoxItem)menu.SelectedItem).Tag==IntroSection,"intro opens first");
            CheckUpdateLayout(view,false);
            CheckUpdateLayout(view,true);
            FindAction<Button>(rows,Ui.T("Настроить клавиши")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow((int)((ListBoxItem)menu.SelectedItem).Tag==0,"intro to keyboard");
            menu.SelectedIndex=0;
            ExpectWindow(FindAction<Button>(rows,Ui.T("Попробовать на фото"))!=null,"lessons");
            Updates.Remember(updateCache,new Version("99.0.1"));
            ShowUpdateBadge();
            ExpectWindow(updateBadge.Visibility==Visibility.Visible && dot.Visibility==Visibility.Visible &&
                notice.Visibility==Visibility.Visible,"notification in three places");
            notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow((int)((ListBoxItem)menu.SelectedItem).Tag==UpdatesSection,"notice target");
            foreach(bool compact in new[]{true,false}){
                CheckUpdateLayout(view,compact);
                CheckProjectDescription(FindAction<Button>(rows,"Krusofiya VPN"),Ui.Russian?
                    "VPN с обходом белых списков по всей России":"VPN for everyday browsing, at home or abroad");
                CheckProjectDescription(FindAction<Button>(rows,"Day by Day"),Ui.Russian?
                    "Календарь и учёт расходов на Android":"Calendar and expense tracker for Android");
            }
            PreferencePalette(view,false,false);
            var background=MenuBackground(view);
            menu.IsEnabled=false;
            ExpectWindow(MenuBackground(view)==background,"disabled sections must keep the theme background");
            menu.IsEnabled=true;
            var vpn=FindAction<Button>(rows,"Krusofiya VPN");
            var day=FindAction<Button>(rows,"Day by Day");
            ExpectWindow(Grid.GetColumn(vpn)<Grid.GetColumn(day) && ((string)day.Tag).Contains("Android") &&
                (string)day.ToolTip=="https://daybyday.krusofiya.fun/" && (string)vpn.ToolTip=="https://krusofiya.fun/","project order and destinations");
            var reminder=FindAction<CheckBox>(rows,Ui.T("Напоминать об этой версии"));
            ExpectWindow(reminder!=null && reminder.IsChecked==true,"reminder on");
            reminder.IsChecked=false;reminder.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(dot.Visibility==Visibility.Collapsed && updateBadge.Visibility==Visibility.Collapsed &&
                notice.Visibility==Visibility.Collapsed && FindAction<Button>(rows,Ui.T("Обновить и перезапустить"))!=null,"manual update after mute");
            reminder.IsChecked=true;reminder.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(dot.Visibility==Visibility.Visible,"restore");
            reminder.IsChecked=false;reminder.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            view.Owner=host;view.ShowInTaskbar=false;
            Dismiss(false,true);
            ExpectWindow(preferences==view && view.Owner==null && view.ShowInTaskbar && !host.IsVisible,"unfreeze during download");
            RevealDesktop();
            ExpectWindow(preferences==null && !closed,"dismiss before external window, keep session alive");
            LoadSettings();
            ExpectWindow(guideVisits==1 && skippedVersion=="99.0.1","saved preferences");
            Updates.Remember(updateCache,new Version("99.0.2"));
            view=CreatePreferences();
            menu=(ListBox)view.FindName("sections");
            ExpectWindow(menu.SelectedIndex==0 && (int)((ListBoxItem)menu.SelectedItem).Tag==IntroSection &&
                guideVisits==2 && updateBadge.Visibility==Visibility.Visible,"intro before pending update");
            ClosePrefs();LoadSettings();
            view=CreatePreferences();
            menu=(ListBox)view.FindName("sections");
            ExpectWindow(menu.Items.Count==8 && (int)((ListBoxItem)menu.SelectedItem).Tag==UpdatesSection,"new version after mute");
            automaticUpdates=false;refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed &&
                FindAction<Button>((StackPanel)view.FindName("rows"),Ui.T("Обновить и перезапустить"))!=null,"disabled notifications, manual install");
            automaticUpdates=true;
            Updates.Remember(updateCache,Updates.Current);
            refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed && FindAction<Button>((StackPanel)view.FindName("rows"),Ui.T("Проверить обновления"))!=null,"installed version");
            var card=(Border)((StackPanel)view.FindName("rows")).Children[0];
            var glyph=(System.Windows.Shapes.Path)card.FindName("symbol");
            animate.IsChecked=true;
            SetStatus(card,Ui.T("Ищем обновления…"),"ScreenPick",ScreenPick.Tabler.Refresh,true);
            ExpectWindow(glyph.Data==ScreenPick.Tabler.Refresh,"update spinner uses the shared refresh glyph");
            ExpectWindow(glyph.RenderTransform.HasAnimatedProperties==SystemParameters.ClientAreaAnimation,"system motion preference");
            refreshUpdates();
            ExpectWindow(!glyph.RenderTransform.HasAnimatedProperties,"stop spinner");
            animate.IsChecked=false;
            SetStatus(card,Ui.T("Ищем обновления…"),"ScreenPick",ScreenPick.Tabler.Refresh,true);
            ExpectWindow(!glyph.RenderTransform.HasAnimatedProperties,"motion disabled");
            RevealDesktop();LoadSettings();
            view=CreatePreferences();
            ExpectWindow(((ListBox)view.FindName("sections")).Items.Count==8 && !host.IsVisible,"training remains available");
            menu=(ListBox)view.FindName("sections");
            ExpectWindow((int)((ListBoxItem)menu.Items[7]).Tag==IntroSection,"training moves below updates");
            CheckMotionInterruptions(view,menu);
            var capture=FindAction<CheckBox>((StackPanel)view.FindName("rows"),Ui.T("Снимать интерфейс ScreenPick"));
            ExpectWindow(!captureInterface && capture.IsChecked==false,"interface capture defaults off");
            CheckSwitchLayout(view,capture);
            foreach(bool enabled in new[]{true,false}){
                capture.IsChecked=enabled;
                capture.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                captureInterface=!enabled;
                LoadSettings();
                ExpectWindow(captureInterface==enabled,"interface capture preference "+enabled);
            }
            CheckLockedProfile(view);
            CheckMigratedKeyLabels();
            menu.SelectedIndex=2;
            var videoRows=(StackPanel)view.FindName("rows");
            var full=FindAction<Button>(videoRows,Ui.T("Записать весь экран"));
            ExpectWindow(full!=null && full.IsEnabled,"full screen recording is initially available");
            recordingBar=new Window();
            RecordingState(Ui.T("Отменить отсчёт"));
            ExpectWindow(!full.IsEnabled,"recording shortcut in settings must disable on countdown");
            menu.SelectedIndex=1;
            menu.SelectedIndex=2;
            full=FindAction<Button>(videoRows,Ui.T("Записать весь экран"));
            ExpectWindow(!full.IsEnabled,"opening the video page during recording");
            recordingBar.Close();
            recordingBar=null;
            RecordingState(Ui.T("Запись видео"));
            ExpectWindow(full.IsEnabled,"recording shortcut in settings must re-enable after cancellation");
            var system=FindAction<CheckBox>(videoRows,Ui.T("Звук компьютера"));
            var mic=FindAction<CheckBox>(videoRows,Ui.T("Микрофон"));
            ExpectWindow(system!=null && mic!=null && system.IsChecked==false && mic.IsChecked==false,
                "audio is off by default");
            ExpectWindow(systemIcon.Data==ScreenPick.Tabler.VolumeOff && micIcon.Data==ScreenPick.Tabler.MicrophoneOff,
                "both audio icons start muted");
            system.IsChecked=true;
            system.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(systemIcon.Data==ScreenPick.Tabler.Volume && micIcon.Data==ScreenPick.Tabler.MicrophoneOff,
                "only the system audio icon changes");
            ExpectWindow(soundState.Text==(Ui.Russian?"Звук компьютера":"System audio") && !soundMic,"settings update only system audio on toolbar");
            mic.IsChecked=true;
            mic.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(micIcon.Data==ScreenPick.Tabler.Microphone,"enabled microphone icon");
            ExpectWindow(soundState.Text==(Ui.Russian?"Компьютер + микрофон":"System + mic"),"settings enable both sources");
            soundSystem=soundMic=false;
            LoadSettings();
            ExpectWindow(soundSystem && soundMic,"recording audio preferences persisted");
            ToggleSound(true);
            ExpectWindow(system.IsChecked==false && mic.IsChecked==true && soundState.Text==Ui.T("Микрофон"),
                "toolbar changes are reflected in settings");
            ToggleSound(false);
            LoadSettings();
            ExpectWindow(system.IsChecked==false && mic.IsChecked==false && !soundSystem && !soundMic &&
                soundState.Text==Ui.T("Без звука"),"both sources stay off after reload");
            menu.SelectedIndex=3;
            CheckTranslationFiles();
            var pack=FindAction<Button>((StackPanel)view.FindName("rows"),Ui.Russian?
                "Скачать и включить · Русский ↔ Английский":"Download and enable · Russian ↔ English");
            ExpectWindow(pack!=null && pack.IsEnabled && translationDownload==null &&
                System.Windows.Automation.AutomationProperties.GetHelpText(pack).Contains(Ui.Russian?"МБ":"MB"),"on-demand languages and download size");
            useGoogleTranslation=false;Persist();useGoogleTranslation=null;LoadSettings();
            ExpectWindow(NeedsTranslationPack && useGoogleTranslation==false,"missing local pack must not enable online translation");
            useGoogleTranslation=null;
            Console.WriteLine("PASS optional translation pack, preference and no automatic fallback");
            CheckEditorThemes(view);
            ClosePrefs();
            CheckUpdatesOnOpen();
            Console.WriteLine("PASS interface capture defaults off and persists both states");
            Console.WriteLine("PASS recording availability follows countdown and cancellation, audio is shared and persistent");
            Console.WriteLine("PASS compact and standard settings, update actions, badges, reminders, spinner, themed sidebar, project links, update return and intro lifetime");
        }finally{
            File.Delete(settingsFile);File.Delete(updateCache);Directory.Delete(Path.GetDirectoryName(settingsFile));
        }
    }
}
