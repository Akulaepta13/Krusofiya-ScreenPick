using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ScreenPick;

sealed partial class Motion {
    internal static BitmapFrame GuideImage(string name){
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
            var image=BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
    }

    bool Guide(Window owner,bool firstProfile=false){return CreateGuide(owner,firstProfile).ShowDialog()==true;}

    Window CreateGuide(Window owner,bool firstProfile=false){
        var view=WindowMarkup.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Guide.xaml"));
        KeyboardCue.Track(view);
        if(owner!=null){
            view.Owner=owner;
            view.ShowInTaskbar=false;
            view.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        }
        var work=SystemParameters.WorkArea;
        double scale=Math.Min(1,Math.Min((work.Width-12)/view.Width,(work.Height-12)/view.Height));
        view.Width*=scale;
        view.Height*=scale;
        ReadTheme();
        bool high=SystemParameters.HighContrast;
        PreferencePalette(view,lightTheme,high);
        view.Resources["Glass"]=host.FindResource("Glass");
        view.Resources["Spectrum"]=high?SystemColors.WindowTextBrush:host.FindResource("Spectrum");
        var shade=high?SystemColors.WindowColor:lightTheme?Color.FromRgb(245,249,255):Color.FromRgb(15,25,46);
        var wash=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
        foreach(double stop in new[]{.28,.42,.53,.55}){
            shade.A=(byte)(stop==.28?0:stop==.42?99:stop==.53 && !high?234:255);
            wash.GradientStops.Add(new GradientStop(shade,stop));
        }
        view.Resources["Shade"]=wash;
        view.Icon=((Image)view.FindName("dove")).Source=GuideImage("Dove.png");
        ((Image)view.FindName("photo")).Source=GuideImage("Practice.jpg");
        var box=(CheckBox)view.FindName("offline");
        box.IsChecked=owner!=null?privateMode:!firstProfile && offline;
        if(owner==null){
            var keys=(CheckBox)view.FindName("hotkeys");
            keys.IsChecked=firstProfile || snipKeys;
            var startup=(CheckBox)view.FindName("startup");
            bool accessible;
            bool active=CurrentStartup(out accessible);
            string reopen=DefaultCapture.Installed()?Ui.T("Для следующего снимка откройте ScreenPick через «Пуск»."):Ui.T("Для следующего снимка снова откройте ScreenPick.exe.");
            startup.IsChecked=active || firstProfile && accessible;
            startup.IsEnabled=accessible;
            if(!accessible)startup.Content=Ui.T("Автозапуск недоступен в Windows");
            var trial=(Button)view.FindName("trial");
            Action notes=delegate{
                bool standard=keys.IsChecked==true && shortcuts.Keys[ShortcutMap.Area]!="";
                string key=standard?shortcuts.Keys[ShortcutMap.Area]:shortcut;
                string action=new[]{Ui.T("Выделение области"),Ui.T("Весь рабочий стол"),Ui.T("Выделение текста"),Ui.T("Запись видео")}[standard?ShortcutMap.Area:shortcuts.ExtraAction];
                string hint=key!=""?ShortcutLabel(key)+"  ·  "+action:
                    keys.IsChecked==true?Ui.T("Назначьте выделение области в разделе «Клавиши»."):reopen;
                if(standard && shortcuts.Keys[ShortcutMap.Video]!="")
                    hint+="\n"+ShortcutLabel(shortcuts.Keys[ShortcutMap.Video])+"  ·  "+Ui.T("Запись видео");
                ((TextBlock)view.FindName("keysHint")).Text=hint;
                trial.Content=keys.IsChecked!=true && shortcut==""?Ui.T("Открыть захват"):Ui.T("Начать работу");
                ((TextBlock)view.FindName("privacy")).Text=box.IsChecked==true?
                    (translator!=null?Ui.T("Поиск отключён. Перевод работает на этом ПК."):Ui.T("Поиск отключён. Для перевода скачайте языки в разделе «Поиск и перевод».")):
                    Ui.T("При поиске Google получит запрос или изображение.")+(translator!=null && useGoogleTranslation!=true?" "+Ui.T("Перевод работает на этом ПК."):" "+Ui.T("При онлайн-переводе — текст."));
            };
            notes();
            foreach(var option in new[]{keys,box}){
                option.Checked+=delegate{notes();};
                option.Unchecked+=delegate{notes();};
            }
            // A double-click on the previous step must not accept the new profile.
            trial.PreviewMouseLeftButtonDown+=(s,e)=>{if(e.ClickCount>1)e.Handled=true;};
            trial.Click+=delegate{
                bool enabled=startup.IsChecked==true;
                if(active!=enabled && !SetStartup(view,enabled))return;
                offline=box.IsChecked==true;
                snipKeys=keys.IsChecked==true;
                view.DialogResult=true;
            };
        }
        view.Tag=new GuideLesson(view,translator!=null,SettingsMotion && !high);
        if(SettingsMotion && color && !high){
            var edge=new EdgeLight();
            ((Grid)view.FindName("edge")).Children.Add(edge);
            view.Loaded+=delegate{edge.Play(.86*intensity);};
            view.Closed+=delegate{edge.Stop();};
        }
        return view;
    }
}

internal sealed partial class GuideLesson {
    readonly Window view;
    readonly Canvas overlay;
    readonly Grid scene;
    readonly StackPanel panel,nav,tools;
    readonly TextBox query;
    readonly Brush ink,muted,accent,surface;
    readonly bool localPack,effects;
    readonly Button start,exit;
    readonly StackPanel options;
    readonly BitmapSource photo;
    readonly TextBlock position,message;
    readonly System.Windows.Shapes.Path statusIcon;
    Action back,refreshPrivacy;
    string savedNote;
    bool savedPrivacy;
    Visibility savedStart;
    bool noGoogle {get{return ((CheckBox)view.FindName("offline")).IsChecked==true;}}
    string tab;
    static readonly string[] tabs={"search","shot","edit","text","translate","video"};
    static readonly string[] labels={Ui.T("Поиск"),Ui.T("Снимок"),Ui.T("Редактор"),Ui.T("Текст"),Ui.T("Перевод"),Ui.T("Запись")};
    static readonly Rect peak=new Rect(70,61,382,279);

    internal GuideLesson(Window window,bool pack,bool motion){
        view=window;localPack=pack;effects=motion;
        photo=(BitmapSource)((Image)view.FindName("photo")).Source;
        overlay=(Canvas)view.FindName("overlay");
        scene=(Grid)view.FindName("scene");
        panel=(StackPanel)view.FindName("panel");
        nav=(StackPanel)view.FindName("lessons");
        tools=(StackPanel)view.FindName("tools");
        query=(TextBox)view.FindName("query");
        options=(StackPanel)view.FindName("options");
        ink=Paint("Ink");muted=Paint("Muted");accent=Paint("Accent");surface=Paint("Group");
        var badge=(StackPanel)view.FindName("badge");
        var shield=Tabler.Symbol(Tabler.ShieldCheck,16);
        shield.Stroke=ink;
        badge.Children.Insert(0,shield);
        position=(TextBlock)view.FindName("position");
        message=(TextBlock)view.FindName("message");
        AutomationProperties.SetLiveSetting(message,AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(position,AutomationLiveSetting.Polite);
        statusIcon=Tabler.Symbol(Tabler.Lock,14);
        statusIcon.Stroke=muted;
        ((DockPanel)view.FindName("notice")).Children.Insert(0,statusIcon);
        var icons=new[]{Tabler.Search,Tabler.Capture,Tabler.Brush,Tabler.Text,Tabler.Language,Tabler.Video};
        for(int i=0;i<tabs.Length;i++){
            string id=tabs[i];
            var button=Act(labels[i],icons[i],()=>Open(id));
            button.Margin=new Thickness(0,0,4,0);
            var line=new Border{Width=54,Height=3,CornerRadius=new CornerRadius(2),VerticalAlignment=VerticalAlignment.Bottom,
                Background=Paint("Spectrum"),Margin=new Thickness(0,0,4,4),IsHitTestVisible=false};
            nav.Children.Add(new Grid{Children={button,line}});
        }
        start=(Button)view.FindName("start");
        bool setup=view.Owner==null;
        start.Content=setup?Ui.T("К настройке"):Ui.T("Закрыть уроки");
        start.Click+=delegate{Complete();};
        ((Button)view.FindName("back")).Click+=delegate{Resume();};
        var header=(Grid)view.FindName("header");
        header.MouseLeftButtonDown+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)view.DragMove();};
        exit=Tool(Ui.T("Закрыть"),Tabler.Close,view.Close);
        exit.HorizontalAlignment=HorizontalAlignment.Right;
        exit.Margin=new Thickness(0,14,15,0);
        header.Children.Add(exit);
        InitSearch(setup);
        InitPointer();
        Open("search");
        view.PreviewKeyDown+=Keys;
        view.Closed+=delegate{StopVideoLesson();};
    }

    Brush Paint(string name){return (Brush)view.FindResource(name);}
    void Toast(string text,bool privacy=false){
        statusIcon.Data=privacy?Tabler.Lock:Tabler.InfoCircle;
        message.Text=text;
    }
    void Complete(){
        if(view.Owner==null)Options();else view.Close();
    }
    Button NextStep(Action action=null,bool primary=true){
        int next=Array.IndexOf(tabs,tab)+1;
        bool last=next==tabs.Length;
        if(last)start.Visibility=Visibility.Collapsed;
        return Act(last?(string)start.Content:Ui.T("Далее")+" · "+labels[next],Tabler.ChevronRight,action??delegate{
            if(last)Complete();else Open(tabs[next]);
        },primary);
    }
    void Options(){
        if(VideoBusy)VideoLesson();
        savedNote=message.Text;
        savedPrivacy=statusIcon.Data==Tabler.Lock;
        savedStart=start.Visibility;
        options.Visibility=Visibility.Visible;
        panel.Visibility=scene.Visibility=start.Visibility=nav.Visibility=Visibility.Collapsed;
        ((Grid)view.FindName("finish")).Visibility=Visibility.Visible;
        position.Text=Ui.T("Настройка");
        ShowDock(false);
        Toast(Ui.T("Выбор можно изменить в настройках ScreenPick."));
        ((CheckBox)view.FindName("hotkeys")).Focus();
    }
    void Resume(){
        ShowLesson(tab);
        start.Visibility=savedStart;
        Toast(savedNote,savedPrivacy);
        if(refreshPrivacy!=null)refreshPrivacy();
        ((Button)((Grid)nav.Children[Array.IndexOf(tabs,tab)]).Children[0]).Focus();
    }

    void ShowDock(bool visible){
        ((Grid)view.FindName("dock")).Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        exit.Visibility=visible?Visibility.Collapsed:Visibility.Visible;
        ((StackPanel)view.FindName("badge")).Margin=new Thickness(0,15,visible?26:70,0);
    }

    void Open(string id){
        if(id=="video" && VideoBusy){EndVideo();return;}
        switch(id){
            case "shot":case "edit":
                Begin(id);
                bool edit=id=="edit";
                Say(edit?Ui.T("Укажите на вершину"):Ui.T("Сделайте снимок"),edit?
                    Ui.T("Зажмите Shift и обведите гору левой кнопкой. В редакторе проведите стрелку к вершине."):
                    Ui.T("Обведите вершину левой кнопкой мыши. Когда отпустите кнопку, появится миниатюра."));
                Frame();
                Actions(Act(edit?Ui.T("Открыть редактор"):Ui.T("Снять вершину"),edit?Tabler.Brush:Tabler.Capture,()=>Snapshot(peak,edit)));
                Hint(edit?Ui.T("Ctrl + C вернёт результат в урок."):Ui.T("Стандартное сочетание — Win + Shift + S."));
                break;
            case "text":case "translate":TextLesson(id=="translate");break;
            case "video":VideoLesson();break;
            default:SearchHome();break;
        }
    }

    void ShowLesson(string id){
        panel.Visibility=scene.Visibility=start.Visibility=nav.Visibility=Visibility.Visible;
        options.Visibility=((Grid)view.FindName("finish")).Visibility=Visibility.Collapsed;
        ShowDock(id=="search");
        position.Text=Ui.T("Урок")+" "+(Array.IndexOf(tabs,id)+1)+" "+Ui.T("из")+" "+tabs.Length;
    }
    void Begin(string id,bool interactive=true){
        StopVideoLesson();
        if(scene.IsMouseCaptured)scene.ReleaseMouseCapture();
        if(overlay.IsMouseCaptureWithin)Mouse.Capture(null);
        lessonText=pendingText=null;pendingShot=null;
        lens=false;confirm=false;
        overlay.Children.Clear();
        // An empty click must not throw away a finished drawing or restart search.
        overlay.Background=interactive?Brushes.Transparent:null;
        overlay.Cursor=interactive?Cursors.Cross:Cursors.Arrow;
        panel.Children.Clear();
        back=refreshPrivacy=null;
        ShowLesson(id);
        query.Clear();
        Toast(id=="search"?Ui.T("Учебный поиск. Фото и запросы остаются на ПК."):id=="video"?
            Ui.T("Экран, микрофон и звук не записываются."):Ui.T("Учебный режим не меняет буфер Windows."),true);
        for(int i=0;i<tabs.Length;i++){
            var items=((Grid)nav.Children[i]).Children;
            bool selected=id==tabs[i];
            ((Button)items[0]).Background=selected?Paint("Hover"):Brushes.Transparent;
            ((Button)items[0]).Foreground=selected?ink:muted;
            items[1].Visibility=selected?Visibility.Visible:Visibility.Hidden;
            AutomationProperties.SetItemStatus(items[0],selected?Ui.T("Открыт"):"");
        }
        if(effects && id!=tab && tab!=null)
            panel.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(125)){FillBehavior=FillBehavior.Stop});
        tab=id;
        Mode(-1);
    }

    TextBlock Label(string text,double size,Brush color,bool bold=false){
        return new TextBlock{Text=text,FontSize=size,Foreground=color,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};
    }
    void Say(string title,string detail){
        panel.Children.Add(Label(title,31,ink,true));
        if(detail!="")panel.Children.Add(Label(detail,17,ink));
    }
    TextBlock Hint(string detail){
        var line=Label(detail,15,muted);
        line.Margin=new Thickness(0,14,0,0);
        panel.Children.Add(line);
        return line;
    }
    void GoogleHint(string online,string offline=null){
        if(offline==null)offline=Ui.T("Поиск вне уроков отключён.");
        var line=Hint("");
        refreshPrivacy=delegate{
            line.Text=noGoogle?offline:online;
            line.Visibility=line.Text==""?Visibility.Collapsed:Visibility.Visible;
        };
        refreshPrivacy();
    }
    Button Act(string label,Geometry icon,Action click,bool primary=false){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        row.Children.Add(Tabler.ButtonSymbol(icon,17));
        if(label!=""){
            bool trailing=icon==Tabler.ChevronRight;
            row.Children.Insert(trailing?0:1,new TextBlock{Text=label,VerticalAlignment=VerticalAlignment.Center,
                Margin=trailing?new Thickness(0,0,9,0):new Thickness(9,0,0,0)});
        }
        var button=new Button{Content=row,Margin=new Thickness(0,0,7,0)};
        if(primary){button.Background=Paint("WaveAction");button.Foreground=Paint("WaveActionInk");}
        AutomationProperties.SetName(button,label);
        button.Click+=delegate{click();};
        return button;
    }
    void Actions(params Button[] items){
        var row=new WrapPanel{Margin=new Thickness(0,6,0,2)};
        foreach(var item in items)row.Children.Add(item);
        panel.Children.Add(row);
    }
    void Float(Rect anchor,double y,params Button[] items){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        foreach(var b in items){b.Margin=new Thickness(1);row.Children.Add(b);}
        var bar=new Border{CornerRadius=new CornerRadius(14),Background=surface,BorderBrush=Paint("Rule"),
            BorderThickness=new Thickness(1),Padding=new Thickness(3),Child=row,Cursor=Cursors.Arrow};
        overlay.Children.Add(bar);
        bar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        Canvas.SetLeft(bar,anchor.Left+(anchor.Width-bar.DesiredSize.Width)/2);
        Canvas.SetTop(bar,y);
    }
}
