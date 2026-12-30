using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using ScreenPick;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

sealed partial class Motion {
    Window preferences;
    Action refreshVideoOptions;
    bool editorFirst;
    int guideVisits;
    const int UpdatesSection=6,IntroSection=7;
    bool PrefsOpen { get { return preferences!=null && preferences.IsVisible; } }
    bool saveFailed;
    void SetSaveWarning(bool failed){
        saveFailed=failed;
        if(preferences!=null)
            ((FrameworkElement)preferences.FindName("saveWarning")).Visibility=failed?Visibility.Visible:Visibility.Collapsed;
        else if(failed){
            if(host.IsVisible)Notice(Ui.T("Не удалось сохранить настройки"));
            else Shots.Status(Ui.T("Настройки не сохранены"),Ui.T("Проверьте доступ к файлу и свободное место на диске."));
        }
    }
    bool SettingsMotion { get { return animate.IsChecked==true && SystemParameters.ClientAreaAnimation; } }
    static void SettlePage(FrameworkElement page){
        page.BeginAnimation(UIElement.OpacityProperty,null);
        page.Opacity=1;
        page.RenderTransform=Transform.Identity;
    }
    void ClosePrefs(){if(preferences!=null)preferences.Close();}
    async void ExitPrefs(int duration=ExitMs){
        var view=preferences;
        if(view==null || !view.IsHitTestVisible)return;
        if(!view.IsVisible || !SettingsMotion){
            ClosePrefs();return;
        }
        view.IsHitTestVisible=false;
        DisableWindowTransition(new System.Windows.Interop.WindowInteropHelper(view).Handle);
        if(view.WindowState==WindowState.Normal && !double.IsNaN(view.Top))
            view.BeginAnimation(Window.TopProperty,Ease(view.Top,view.Top-ExitRise,duration));
        Fade(view,view.Opacity,0,duration-ExitFadeLead);
        await Task.Delay(duration);
        if(preferences==view)ClosePrefs();
    }

    static void PreferencePalette(Window window,bool light,bool contrast) {
        ScreenPick.WavePalette.Apply(window,light,contrast);
        var names=new[]{"Paper","Side","Ink","Muted","Accent","OnAccent","Selection","Focus","Hover","Rule","Group"};
        var palette=light
            ?new[]{"#F6F8FC","#EEF1F6","#191B20","#51555E","#155A78","#FFFFFF","#DAEEF8","#144966","#E8EDF5","#DAE1EC","#FFFFFF"}
            :new[]{"#131B29","#0E141F","#F5F6F8","#BABEC5","#93DFF7","#101114","#20384C","#9AE9F4","#2D394F","#334158","#1A2536"};
        var system=new[]{SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush,SystemColors.HighlightBrush,SystemColors.HighlightTextBrush,
            SystemColors.HighlightBrush,SystemColors.HotTrackBrush,SystemColors.WindowBrush,
            SystemColors.WindowTextBrush,SystemColors.WindowBrush};
        var converter=new BrushConverter();
        for(int i=0;i<names.Length;i++)window.Resources[names[i]]=contrast?system[i]:converter.ConvertFromString(palette[i]);
        window.Resources["SelectedInk"]=contrast?SystemColors.HighlightTextBrush:window.Resources["Ink"];
        // Navigation icons use WindowText in high contrast. Keep the matching paper and mark the active row with a bar and bold type.
        window.Resources["NavSelection"]=contrast?SystemColors.WindowBrush:window.Resources["Selection"];
        if(window.Resources.Contains("NightSky")){
            window.Resources["Sky"]=contrast?SystemColors.WindowBrush:window.Resources[light?"DaySky":"NightSky"];
            window.Resources["Horizon"]=window.Resources[light?"Dawn":"Dusk"];
            window.Resources["Outline"]=contrast?SystemColors.WindowTextBrush:Brushes.Transparent;
            window.Resources["Illustration"]=contrast?Visibility.Collapsed:Visibility.Visible;
        }
        window.Resources["DisabledInk"]=contrast?SystemColors.GrayTextBrush:window.Resources["Muted"];
        window.Resources["DisabledRule"]=contrast?SystemColors.GrayTextBrush:window.Resources["Rule"];
    }
    void OpenPrefs(){
        if(installingUpdate || closingPanel)return;
        if(PrefsOpen && !preferences.IsHitTestVisible)ClosePrefs();
        if(PrefsOpen){preferences.Activate();return;}
        CreatePreferences().Show();
    }
    void OpenSection(int index){
        OpenPrefs();
        if(preferences==null)return;
        var sections=(ListBox)preferences.FindName("sections");
        foreach(ListBoxItem item in sections.Items)if((int)item.Tag==index){sections.SelectedItem=item;break;}
    }
    Window CreatePreferences(bool updated=false){
        var screen=SystemParameters.WorkArea;
        var view=WindowMarkup.Load(Assembly.GetExecutingAssembly().GetManifestResourceStream("Preferences.xaml"));
        ScreenPick.KeyboardCue.Track(view);
        preferences=view;
        ((Button)view.FindName("retrySave")).Click+=delegate{Persist();};
        SetSaveWarning(saveFailed);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dove.png"))
            if(stream!=null){
                var logo=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                logo.Freeze();
                view.Icon=logo;
                ((Image)view.FindName("brand")).Source=logo;
            }
        Action quit=delegate{
            if(!view.IsHitTestVisible || installingUpdate)return;
            if(translationDownload!=null){
                MessageBox.Show(view,Ui.T("Дождитесь загрузки перевода или отмените её в разделе «Поиск и перевод»."),"ScreenPick");
                return;
            }
            if(BusyForUpdate()){
                MessageBox.Show(view,Ui.T("Завершите запись, сохранение снимка или редактирование."),"ScreenPick");
                return;
            }
            string prompt=snipKeys || shortcut!=""?Ui.T("Выйти из ScreenPick? Горячие клавиши отключатся до следующего запуска."):Ui.T("Выйти из ScreenPick?");
            if(MessageBox.Show(view,prompt,
                "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes &&
                Shots.ConfirmExit(view)){
                ClosePrefs();Quit();
            }
        };
        ((Button)view.FindName("quit")).Click+=delegate{quit();};
        view.KeyDown+=(s,e)=>{
            if(!view.IsHitTestVisible){e.Handled=true;return;}
            if(e.Key==Key.Escape){e.Handled=true;if(!e.IsRepeat)ExitPrefs();return;}
            if(e.Key!=Key.Q || Keyboard.Modifiers!=ModifierKeys.Control)return;
            e.Handled=true;
            if(!e.IsRepeat)quit();
        };
        if(host.IsVisible){
            view.Owner=host;view.WindowStartupLocation=WindowStartupLocation.CenterOwner;
            view.ShowInTaskbar=false;
        }
        if(host.IsVisible && Multiple){
            screen=PanelArea;
            view.WindowStartupLocation=WindowStartupLocation.Manual;
            view.Left=host.Left+screen.Left+Math.Max(6,(screen.Width-view.Width)*.5);
            view.Top=host.Top+screen.Top+Math.Max(6,(screen.Height-view.Height)*.5);
        }
        view.Width=Math.Min(view.Width,screen.Width-12);
        view.Height=Math.Min(view.Height,screen.Height-12);
        ReadTheme();
        PreferencePalette(view,lightTheme,SystemParameters.HighContrast);
        var menu=(ListBox)view.FindName("sections");
        var rows=(StackPanel)view.FindName("rows");
        var preview=(Grid)view.FindName("preview");
        var replay=(Button)view.FindName("replay");
        var sample=new EdgeLight{Width=1192,Height=384};
        ((Viewbox)view.FindName("previewLight")).Child=sample;
        preview.SizeChanged+=delegate{preview.Clip=ScreenPick.SmoothBorder.Shape(new Rect(preview.RenderSize),21);};
        Action play=delegate{
            if(SettingsMotion && color && preview.IsVisible)sample.Play(.86*intensity);
            else sample.Stop();
        };
        replay.Click+=delegate{play();};
        ((Button)view.FindName("close")).Click+=delegate{ExitPrefs();};
        view.Closed+=delegate{
            sample.Stop();preferences=null;refreshUpdates=refreshPack=null;
            refreshVideoOptions=null;
            if(host.IsVisible && !closed && !closingPanel)input.Focus();
        };
        ListBoxItem keyboardItem=null;
        var names=new[]{Ui.T("Клавиши"),Ui.T("Снимки"),Ui.T("Запись видео"),Ui.T("Поиск и перевод"),Ui.T("Приватность"),Ui.T("Интерфейс"),Ui.T("Обновления"),Ui.T("Первый запуск")};
        var paths=new[]{Tabler.Keyboard,Tabler.Photo,Tabler.Video,Tabler.Language,
            Tabler.ShieldCheck,Tabler.Adjustments,Tabler.Refresh,Tabler.Movie};
        bool lessons=guideVisits<2;
        if(!lessons)names[IntroSection]=Ui.T("Обучение");
        for(int i=0;i<names.Length;i++){
            var icon=Tabler.Symbol(paths[i],24);
            icon.Margin=new Thickness(0,0,10,0);
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new Binding("Foreground"){
                RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ListBoxItem),1)});
            var content=new DockPanel{LastChildFill=false,Children={
                icon,new TextBlock{Text=names[i],TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center}}};
            var item=new ListBoxItem {Tag=i,Content=content};
            if(i==0)keyboardItem=item;
            if(i==UpdatesSection){
                var dot=new System.Windows.Shapes.Ellipse{Width=8,Height=8,Margin=new Thickness(10,0,0,0),Visibility=Visibility.Collapsed};
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Accent");
                content.Children.Add(dot);
                view.RegisterName("updateDot",dot);
                view.RegisterName("updatesItem",item);
            }
            AutomationProperties.SetName(item,names[i]);
            if(lessons && i==IntroSection)menu.Items.Insert(0,item);else menu.Items.Add(item);
        }
        menu.SizeChanged+=delegate{if(menu.SelectedItem!=null)menu.ScrollIntoView(menu.SelectedItem);};
        menu.SelectionChanged+=delegate{
            if(menu.SelectedItem==null)return;
            menu.ScrollIntoView(menu.SelectedItem);
            int index=(int)((ListBoxItem)menu.SelectedItem).Tag;
            ((TextBlock)view.FindName("heading")).Text=names[index];
            refreshUpdates=refreshPack=null;
            refreshVideoOptions=null;
            rows.Children.Clear();
            sample.Stop();
            preview.Visibility=index==5?Visibility.Visible:Visibility.Collapsed;
            switch(index){
                case 0: KeyboardOptions(rows);break;
                case 1: PictureOptions(rows);break;
                case 2: VideoOptions(rows);break;
                case 3: SearchOptions(rows);break;
                case 4: PrivacyOptions(rows);break;
                case 5: AppearanceOptions(rows,replay,play);break;
                case UpdatesSection: UpdateOptions(rows,updated);break;
                case IntroSection:
                    IntroOptions(rows,view,delegate{menu.SelectedItem=keyboardItem;keyboardItem.Focus();});
                    break;
            }
            ((ScrollViewer)view.FindName("pane")).ScrollToTop();
            var page=(StackPanel)view.FindName("page");
            // The same panel hosts every section. Let rapid navigation share one entrance.
            if(updated || !SettingsMotion)SettlePage(page);
            else if(page.Opacity==1 && page.RenderTransform.Value.OffsetY==0){
                var move=new TranslateTransform(0,5);
                page.RenderTransform=move;
                move.BeginAnimation(TranslateTransform.YProperty,Glide(5,0,180));
                Fade(page,.58,1,152);
            }
        };
        var updatesItem=(ListBoxItem)view.FindName("updatesItem");
        ((Button)view.FindName("updateNotice")).Click+=delegate{menu.SelectedItem=updatesItem;updatesItem.Focus();};
        ShowUpdateBadge();
        bool showUpdates=updated || (!lessons && updateBadge!=null && updateBadge.Visibility==Visibility.Visible);
        menu.SelectedItem=showUpdates?updatesItem:menu.Items[0];
        view.Loaded+=delegate{((ListBoxItem)menu.SelectedItem).Focus();play();};
        if(lessons && !updated){guideVisits++;Persist();}
        updated=false;
        return view;
    }

    static TextBlock Detail(string text){
        var hint=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=13.5,Margin=new Thickness(0,4,0,0)};
        hint.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
        return hint;
    }
    static StackPanel Caption(string text,string description){
        var col=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
        col.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap});
        if(!string.IsNullOrEmpty(description))col.Children.Add(Detail(description));
        return col;
    }
    static StackPanel Group(Panel rows,string title){
        if(title!=null){
            var label=new TextBlock{Text=title,FontSize=17,FontWeight=FontWeights.SemiBold,
                Margin=new Thickness(0,rows.Children.Count==0?1:19,0,8)};
            rows.Children.Add(label);
        }
        var group=new StackPanel();
        var panel=new ScreenPick.SmoothBorder{CornerRadius=new CornerRadius(21),Padding=new Thickness(8,0,8,0),
            Child=group,BorderThickness=new Thickness(1)};
        panel.SetResourceReference(Border.BackgroundProperty,"Group");
        panel.SetResourceReference(Border.BorderBrushProperty,"Outline");
        rows.Children.Add(panel);
        return group;
    }
    static void Row(Panel rows,FrameworkElement element){
        if(rows.Children.Count>0){
            var rule=new Border{Height=1,Margin=new Thickness(9,0,9,0)};
            rule.SetResourceReference(Border.BackgroundProperty,"Rule");
            rule.SetBinding(UIElement.VisibilityProperty,new Binding("Visibility"){Source=element});
            rows.Children.Add(rule);
        }
        rows.Children.Add(element);
    }
    static StackPanel Pair(Panel rows,string name,FrameworkElement value,string note=null,double spacing=8,double end=7){
        var row=new DockPanel{Margin=new Thickness(9,spacing,end,spacing),MinHeight=36};
        var caption=Caption(name,note);
        value.Margin=new Thickness(12,0,0,0);
        DockPanel.SetDock(value,Dock.Right);
        row.Children.Add(value);row.Children.Add(caption);Row(rows,row);
        return caption;
    }
    CheckBox Switch(Panel rows,string name,bool initial,Action<bool> set,string note=null){
        var box=new CheckBox{Content=Caption(name,note),IsChecked=initial};
        AutomationProperties.SetName(box,name);
        if(note!=null)AutomationProperties.SetHelpText(box,note);
        box.Click+=delegate{
            bool requested=box.IsChecked==true;
            set(requested);Persist();
            if(!box.IsLoaded)return;
            var thumb=(FrameworkElement)box.Template.FindName("thumb",box);
            if(thumb!=null)MoveThumb(thumb,requested,SettingsMotion && requested==box.IsChecked);
        };
        Row(rows,box);
        return box;
    }
    static void MoveThumb(FrameworkElement thumb,bool on,bool moving){
        // Alignment changes immediately. Preserve the in-flight position until the next WPF tick.
        double from=thumb.RenderTransform.Value.OffsetX+(on?-19:19);
        if(!moving || Math.Abs(from)<.01){thumb.RenderTransform=Transform.Identity;return;}
        var offset=new TranslateTransform(from,0);
        thumb.RenderTransform=offset;
        offset.BeginAnimation(TranslateTransform.XProperty,Glide(from,0,155));
    }
    FrameworkElement Choice(Panel rows,string name,string[] values,int selected,Action<int> set,Geometry[] icons=null){
        var options=new StackPanel{Orientation=Orientation.Horizontal};
        KeyboardNavigation.SetDirectionalNavigation(options,KeyboardNavigationMode.Cycle);
        for(int i=0;i<values.Length;i++){
            int index=i;
            var option=new RadioButton{Content=values[i],IsChecked=i==selected,Margin=new Thickness(i==0?0:3,0,0,0)};
            if(icons!=null){
                option.Content=Tabler.ButtonSymbol(icons[i],14);
                option.Padding=new Thickness(14,2,14,2);
                option.ToolTip=values[i];
            }
            AutomationProperties.SetName(option,name+" · "+values[i]);
            option.Checked+=delegate{set(index);Persist();};
            options.Children.Add(option);
        }
        var control=new ScreenPick.SmoothBorder{CornerRadius=new CornerRadius(12),Padding=new Thickness(3),Child=options,
            UseLayoutRounding=false,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
        control.SetResourceReference(Border.BackgroundProperty,"Side");
        Pair(rows,name,control,end:0);
        return (FrameworkElement)rows.Children[rows.Children.Count-1];
    }
    FrameworkElement RangeOption(Panel rows,string name,int min,int max,int step,int value,Func<double,string> format,Action<int> set,string note=null){
        var slider=new Slider{Minimum=min,Maximum=max,TickFrequency=step,IsSnapToTickEnabled=true,
            SmallChange=step,LargeChange=step*2,Value=value,Width=172};
        AutomationProperties.SetName(slider,name);
        var readout=new TextBlock{Text=format(value),VerticalAlignment=VerticalAlignment.Center,Width=73,TextAlignment=TextAlignment.Right};
        Action changed=delegate{set((int)slider.Value);Persist();};
        slider.ValueChanged+=delegate{
            readout.Text=format(slider.Value);
            if(!slider.IsMouseCaptureWithin)changed();
        };
        slider.LostMouseCapture+=delegate{changed();};
        Pair(rows,name,new StackPanel{Orientation=Orientation.Horizontal,Children={slider,readout}},note);
        return (FrameworkElement)rows.Children[rows.Children.Count-1];
    }
    void AppearanceOptions(Panel rows,Button replay,Action play){
        var sections=rows;
        rows=Group(rows,Ui.T("Панель и эффекты"));
        string[] themes={"system","light","dark"};
        Choice(rows,Ui.T("Тема"),new[]{"Windows",Ui.T("Светлая"),Ui.T("Тёмная")},Array.IndexOf(themes,theme),i=>{
            theme=themes[i];ReadTheme();PreferencePalette(preferences,lightTheme,SystemParameters.HighContrast);play();
        });
        Action refresh=null;
        Switch(rows,Ui.T("Анимации"),animate.IsChecked==true,b=>{Shots.Animate=b;animate.IsChecked=b;refresh();});
        var edge=Switch(rows,Ui.T("Свет по краям экрана"),color,b=>{color=b;refresh();});
        var brightness=RangeOption(rows,Ui.T("Яркость кромки"),15,115,5,(int)Math.Round(intensity*100),
            n=>Math.Round(n/1.15)+"%",n=>{intensity=n/100.0;play();});
        refresh=delegate{
            bool moving=SettingsMotion;
            if(!moving)SettlePage((FrameworkElement)preferences.FindName("page"));
            edge.IsEnabled=moving;edge.Opacity=moving || SystemParameters.HighContrast?1:.57;
            brightness.IsEnabled=moving && color;brightness.Opacity=brightness.IsEnabled || SystemParameters.HighContrast?1:.57;
            replay.Visibility=brightness.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            if(!brightness.IsEnabled)Edges(0);
            play();
        };
        refresh();
        StartupOption(Group(sections,Ui.T("Запуск")));
    }
    const string runPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string runCommand="\""+Assembly.GetExecutingAssembly().Location+"\" --background";
    static bool SetStartup(Window owner,bool enabled){
        try{
            using(var run=Registry.CurrentUser.CreateSubKey(runPath)){
                var entry=run.GetValue("ScreenPick");
                if(entry!=null && !String.Equals(entry as string,runCommand,StringComparison.OrdinalIgnoreCase)){
                    if(!enabled || MessageBox.Show(owner,Ui.T("Заменить другую версию ScreenPick в автозагрузке?"),
                        "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
                }
                var old=run.GetValue("CircleSnip") as string;
                bool migrate=enabled && old!=null && old.EndsWith("\\CircleSnip.exe\" --background",StringComparison.OrdinalIgnoreCase);
                if(migrate && MessageBox.Show(owner,Ui.T("Заменить CircleSnip на ScreenPick при входе в Windows? Старая копия останется на диске."),
                    "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
                if(enabled)run.SetValue("ScreenPick",runCommand,RegistryValueKind.String);
                else run.DeleteValue("ScreenPick",false);
                if(migrate)run.DeleteValue("CircleSnip",false);
                return true;
            }
        }catch(Exception ex){
            MessageBox.Show(owner,Ui.T("Не удалось изменить автозагрузку.\n")+ex.Message,"ScreenPick");
            return false;
        }
    }
    static bool CurrentStartup(out bool accessible){
        bool active=false;accessible=true;
        try{
            using(var run=Registry.CurrentUser.OpenSubKey(runPath))
                active=run!=null && String.Equals(run.GetValue("ScreenPick") as string,runCommand,StringComparison.OrdinalIgnoreCase);
        }catch(UnauthorizedAccessException){accessible=false;}
        catch(System.Security.SecurityException){accessible=false;}
        catch(System.IO.IOException){accessible=false;}
        return active;
    }
    void StartupOption(Panel rows){
        bool accessible;
        bool active=CurrentStartup(out accessible);
        CheckBox box=null;
        box=Switch(rows,Ui.T("Запускать при входе в Windows"),active,b=>{
            if(SetStartup(preferences,b))active=b;else box.IsChecked=active;
        },accessible?Ui.T("ScreenPick работает в фоне без значка в трее."):Ui.T("Нет доступа к автозагрузке Windows."));
        box.IsEnabled=accessible;
    }
    static WrapPanel Chord(params string[] names){
        var chord=new WrapPanel{MaxWidth=284,VerticalAlignment=VerticalAlignment.Center};
        foreach(string name in names){
            var key=new TextBlock{Text=name,FontSize=13.5,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
            var cap=new Border{Child=key,CornerRadius=new CornerRadius(8),Margin=new Thickness(5,2,0,2),
                Padding=new Thickness(9,4,9,5),MinWidth=30};
            if(name!=Ui.T("или")){
                cap.BorderThickness=new Thickness(1);
                cap.SetResourceReference(Border.BorderBrushProperty,"Rule");
                cap.SetResourceReference(Border.BackgroundProperty,"Hover");
            }
            chord.Children.Add(cap);
        }
        return chord;
    }
    void KeyboardOptions(Panel rows){
        if(DefaultCapture.Installed()){
            var choice=new Button{VerticalAlignment=VerticalAlignment.Center};
            var hint=Detail("");
            DefaultCapture.Bind(preferences,choice,hint);
            Pair(Group(rows,Ui.T("Приложение для снимков")),Ui.T("ScreenPick по умолчанию"),choice,spacing:13).Children.Add(hint);
        }
        var groups=Group(rows,Ui.T("Горячие клавиши"));
        var labels=new[]{Ui.T("Выделить область"),Ui.T("Снять весь рабочий стол"),Ui.T("Выделить текст"),Ui.T("Начать или остановить запись"),Ui.T("Дополнительное сочетание"),Ui.T("Ещё одна клавиша области")};
        var status=Detail("");
        status.Margin=new Thickness(9,0,9,9);
        Action refresh=null;
        CheckBox enabled=null;
        enabled=Switch(groups,Ui.T("Использовать горячие клавиши"),snipKeys,on=>{
            var next=shortcuts.Copy();next.Enabled=on;
            bool applied=ApplyShortcuts(next);
            enabled.IsChecked=snipKeys;
            refresh();
            if(!applied){
                status.Text=ShortcutFailure();
                status.Visibility=Visibility.Visible;
            }
        },Ui.T("Нажмите на сочетание, чтобы изменить его."));
        groups.Children.Add(status);
        refresh=delegate{
            status.Text=snipKeys?"":Ui.T("Настройте клавиши и включите их, когда будете готовы.");
            status.Visibility=snipKeys?Visibility.Collapsed:Visibility.Visible;
        };
        for(int i=0;i<ShortcutMap.Extra;i++)refresh+=ShortcutRow(groups,i,labels,()=>refresh());
        if(shortcuts.Keys[ShortcutMap.Second]!="")
            refresh+=ShortcutRow(groups,ShortcutMap.Second,labels,()=>refresh());
        var more=Group(rows,Ui.T("Дополнительное сочетание"));
        refresh+=ShortcutRow(more,ShortcutMap.Extra,labels,()=>refresh());
        refresh();
    }
    static string ShortcutLabel(string key){
        return key.Replace("PrintScreen","PrtSc").Replace("+"," + ");
    }
    string ShortcutFailure(){
        if(keys==null || string.IsNullOrEmpty(keys.FailedKey))return Ui.T("Не удалось подключить клавиши. Попробуйте ещё раз.");
        return ShortcutLabel(keys.FailedKey)+(keys.LastError==1409?Ui.T(" уже занято. Выберите другое сочетание."):Ui.T(" недоступно в Windows. Выберите другое сочетание."));
    }
    Action ShortcutRow(Panel rows,int index,string[] labels,Action refresh){
        bool extra=index==ShortcutMap.Extra;
        string name=labels[index],standard=ShortcutMap.Defaults[index];
        var entry=new Button{MinWidth=132,MaxWidth=207};
        var reset=new Button{Content=Tabler.ButtonSymbol(Tabler.Refresh,16),ToolTip=Ui.T("Вернуть ")+ShortcutLabel(standard)};
        var remove=new Button{Content=Tabler.ButtonSymbol(Tabler.Close,12),ToolTip=Ui.T("Убрать сочетание")};
        foreach(var b in new[]{reset,remove}){
            b.Width=36;b.Padding=new Thickness(0);b.Margin=new Thickness(5,0,0,0);
            b.Background=Brushes.Transparent;
        }
        AutomationProperties.SetName(reset,Ui.T("Вернуть ")+ShortcutLabel(standard)+" · "+name);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Children={reset,entry,remove}};
        reset.Margin=new Thickness(0,0,5,0);
        var caption=Pair(rows,name,buttons,spacing:10);
        var result=Detail("");
        AutomationProperties.SetLiveSetting(result,AutomationLiveSetting.Polite);
        var accept=new Button{MinHeight=32,Padding=new Thickness(9,3,9,3)};
        accept.SetResourceReference(Control.BackgroundProperty,"WaveAction");
        accept.SetResourceReference(Control.ForegroundProperty,"WaveActionInk");
        var cancel=new Button{Content=Ui.T("Отмена"),MinHeight=32,Padding=accept.Padding,Margin=new Thickness(5,0,0,0)};
        var confirm=new WrapPanel{Margin=new Thickness(0,6,0,0),Children={accept,cancel}};
        caption.Children.Add(result);caption.Children.Add(confirm);
        bool listening=false;
        Action pending=null;
        Action stop=delegate{
            if(!listening)return;
            listening=false;
            if(keys!=null)keys.Assigning=null;
            entry.ClearValue(FrameworkElement.StyleProperty);
        };
        Action update=delegate{
            stop();pending=null;
            confirm.Visibility=Visibility.Collapsed;
            string current=shortcuts.Keys[index];
            string title=extra?labels[shortcuts.ExtraAction]:name;
            string purpose=shortcuts.ExtraAction==ShortcutMap.Video?Ui.T("записи видео"):
                shortcuts.ExtraAction==ShortcutMap.Text?Ui.T("выделения текста"):Ui.T("снимка");
            AutomationProperties.SetName(entry,extra?Ui.T("Назначить сочетание для ")+purpose:Ui.T("Назначить · ")+title);
            AutomationProperties.SetName(remove,extra?Ui.T("Удалить сочетание для ")+purpose:Ui.T("Убрать · ")+title);
            ((TextBlock)caption.Children[0]).Text=title;
            string label=current==""?Ui.T("Назначить"):ShortcutLabel(current);
            if(current==""){
                entry.SetResourceReference(FrameworkElement.StyleProperty,"AssignShortcut");
                entry.Content=label;
            }else{
                entry.ClearValue(FrameworkElement.StyleProperty);
                entry.Content=new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center};
            }
            AutomationProperties.SetHelpText(entry,title+". "+label);
            entry.ToolTip=current==""?Ui.T("Назначить сочетание"):Ui.T("Изменить сочетание · ")+label;
            remove.Visibility=current==""?Visibility.Collapsed:Visibility.Visible;
            reset.Visibility=standard!="" && current!=standard?Visibility.Visible:Visibility.Collapsed;
            result.Text=extra?Ui.T("Работает и при выключенных горячих клавишах."):"";
            if(keys!=null && shortcuts.Live(index) && !keys.Bound(index))
                result.Text=index==ShortcutMap.Video && !keys.VideoKey?Ui.T("Запись недоступна. Сочетание остаётся у Windows."):Ui.T("Сочетание недоступно. Назначьте другое.");
            result.Visibility=result.Text==""?Visibility.Collapsed:Visibility.Visible;
        };
        Action<string> change=gesture=>{
            if(gesture==null){result.Text=Ui.T("Добавьте Ctrl, Alt или Win. Отдельно можно назначить PrtSc или F-клавишу.");return;}
            stop();
            int other=shortcuts.Owner(gesture);
            Action commit=delegate{
                var next=shortcuts.Copy();
                next.Assign(index,gesture);
                bool ok=ApplyShortcuts(next);
                refresh();
                if(!ok){result.Text=ShortcutFailure();result.Visibility=Visibility.Visible;}
            };
            if(other<0 || other==index){commit();return;}
            update();
            pending=commit;
            bool exchange=shortcuts.Keys[index]!="";
            string action=labels[other==ShortcutMap.Extra?shortcuts.ExtraAction:other];
            result.Text=string.Format(Ui.T("{0} уже назначено для действия «{1}»."),ShortcutLabel(gesture),action);
            accept.Content=exchange?Ui.T("Поменять местами"):Ui.T("Перенести сюда");
            result.Visibility=confirm.Visibility=Visibility.Visible;
            accept.Focus();
        };
        accept.Click+=delegate{if(pending!=null)pending();entry.Focus();};
        cancel.Click+=delegate{update();entry.Focus();};
        confirm.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;update();entry.Focus();}};
        entry.Click+=delegate{
            if(listening){update();return;}
            refresh();
            entry.Focus();listening=true;
            entry.SetResourceReference(FrameworkElement.StyleProperty,"Shortcut");
            entry.Content=Ui.T("Нажмите клавиши…");
            reset.Visibility=remove.Visibility=Visibility.Collapsed;
            result.Text=Ui.T("Esc отменит ввод. Backspace уберёт сочетание.");
            result.Visibility=Visibility.Visible;
            if(keys!=null)keys.Assigning=change;
        };
        entry.LostKeyboardFocus+=delegate{if(listening)update();};
        entry.Unloaded+=delegate{stop();};
        entry.PreviewKeyDown+=(s,e)=>{
            if(!listening)return;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.Tab && (Keyboard.Modifiers&~ModifierKeys.Shift)==0){update();return;}
            e.Handled=true;
            if(e.IsRepeat || key==Key.LWin || key==Key.RWin || (key>=Key.LeftShift && key<=Key.RightAlt))return;
            if(key==Key.Escape){update();return;}
            if((key==Key.Back || key==Key.Delete) && Keyboard.Modifiers==ModifierKeys.None)change("");
            else change(Hotkeys.Chord(key,Keyboard.Modifiers));
        };
        entry.PreviewKeyUp+=(s,e)=>{
            if(!listening || e.Key!=Key.PrintScreen)return;
            e.Handled=true;change(Hotkeys.Chord(Key.PrintScreen,Keyboard.Modifiers));
        };
        reset.Click+=delegate{change(standard);entry.Focus();};
        remove.Click+=delegate{change("");entry.Focus();};
        return update;
    }
    void FolderOption(Panel rows,string name,string current,Action<string> set){
        var path=Detail(current);
        var change=new Button{Content=Ui.T("Выбрать папку…"),VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(change,name);
        change.Click+=delegate{
            using(var dialog=new Forms.FolderBrowserDialog{SelectedPath=path.Text,Description=name}){
                if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
                path.Text=dialog.SelectedPath;set(path.Text);Persist();
            }
        };
        Pair(rows,name,change,spacing:12).Children.Add(path);
    }
    void PictureOptions(Panel rows){
        var capture=Group(rows,Ui.T("Захват"));
        Switch(capture,Ui.T("Снимать интерфейс ScreenPick"),captureInterface,b=>captureInterface=b,
            Ui.T("Вызовите панель ещё раз, чтобы выделить её, окно поиска или настройки."));
        var files=Group(rows,Ui.T("После выделения"));
        Switch(files,Ui.T("Сначала открыть редактор"),editorFirst,b=>editorFirst=b,
            Ui.T("Копирование и сохранение вручную. Для одного снимка удерживайте Shift при выделении."));
        var automatic=Switch(files,Ui.T("Сохранять PNG вместе с копированием"),!Shots.ClipboardOnly,b=>Shots.ClipboardOnly=!b);
        FolderOption(files,Ui.T("Папка для снимков"),Shots.Folder,p=>Shots.Folder=p);
        var directory=files.Children[files.Children.Count-1];
        var sort=Switch(files,Ui.T("Создавать подпапки по приложениям"),Shots.SortByApp,b=>Shots.SortByApp=b);
        Action sync=delegate{
            sort.IsEnabled=directory.IsEnabled=!Shots.ClipboardOnly;
            sort.Opacity=directory.Opacity=Shots.ClipboardOnly && !SystemParameters.HighContrast?.55:1;
        };
        automatic.Click+=delegate{sync();};sync();
        Switch(files,Ui.T("Сохранять правки отдельной копией"),Shots.SaveCopy,b=>Shots.SaveCopy=b);
        Row(files,Shots.RecoveryOptions());
        var thumb=Group(rows,Ui.T("Миниатюра"));
        FrameworkElement corner=null,pass=null;
        Action update=delegate{
            corner.IsEnabled=pass.IsEnabled=Shots.PreviewMs>0;
            corner.Opacity=pass.Opacity=Shots.PreviewMs>0 || SystemParameters.HighContrast?1:.55;
        };
        RangeOption(thumb,Ui.T("Время показа"),0,10000,200,Shots.PreviewMs,n=>n==0?Ui.T("Выкл."):(n/1000).ToString("0.#")+Ui.T(" с"),
            n=>{Shots.PreviewMs=n;update();});
        corner=Choice(thumb,Ui.T("Угол экрана"),new[]{Ui.T("Справа внизу"),Ui.T("Слева внизу"),Ui.T("Справа вверху"),Ui.T("Слева вверху")},Shots.Corner,i=>Shots.Corner=i,
            new[]{Tabler.ArrowDownRight,Tabler.ArrowDownLeft,Tabler.ArrowUpRight,Tabler.ArrowUpLeft});
        pass=Switch(thumb,Ui.T("Пропускать клики сквозь миниатюру"),quiet,b=>quiet=b,Ui.T("Миниатюру нельзя будет открыть или перетащить."));
        update();
    }
    void VideoOptions(Panel rows){
        var sound=Group(rows,Ui.T("Звук в новых записях"));
        var system=Switch(sound,Ui.T("Звук компьютера"),soundSystem,b=>SetVideoSound(true,b),
            Ui.T("В запись попадёт весь звук с основного устройства вывода Windows."));
        var mic=Switch(sound,Ui.T("Микрофон"),soundMic,b=>SetVideoSound(false,b),
            Ui.T("Микрофон, выбранный в Windows по умолчанию."));

        var recording=Group(rows,Ui.T("Видео"));
        Choice(recording,Ui.T("Частота кадров"),new[]{"30 FPS","60 FPS"},videoFps==30?0:1,i=>videoFps=i==0?30:60);
        Switch(recording,Ui.T("Показывать курсор в видео"),recordCursor,b=>recordCursor=b);
        Switch(recording,Ui.T("NVIDIA NVENC · экспериментально"),videoNvenc,b=>videoNvenc=b,
            Ui.T("Аппаратная запись одного экрана или области на нём. Нужны NVIDIA с NVENC и FFmpeg с захватом WGC."));
        FolderOption(recording,Ui.T("Папка для видео"),videoFolder,p=>videoFolder=p);
        var how=Group(rows,Ui.T("Как начать запись"));
        var full=new Button{Content=Ui.T("Записать весь экран"),IsEnabled=!Recording,VerticalAlignment=VerticalAlignment.Center};
        refreshVideoOptions=delegate{
            system.IsChecked=soundSystem;
            mic.IsChecked=soundMic;
            full.IsEnabled=!Recording;
        };
        full.Click+=delegate{if(!Recording){ClosePrefs();RecordScreen();}};
        Pair(how,Ui.T("Монитор под курсором"),full,Ui.T("Запись начнётся через 3 секунды."));

        if(!windowsVideoFailed && RegionVideo.MediaAvailable())return;
        var help=Group(rows,Ui.T("Компоненты записи"));
        var features=new Button{Content=Ui.T("Открыть компоненты")};
        features.Click+=delegate{OpenExternal("ms-settings:optionalfeatures");};
        Pair(help,Ui.T("Мультимедиа Windows"),features,
            Ui.T("Нужны для записи со звуком. В Windows N установите Media Feature Pack и перезапустите компьютер."));
        if(RegionVideo.FindEncoder()!=null)return;
        var copy=new Button{Content=Ui.T("Копировать команду")};
        copy.Click+=delegate{
            try{Clipboard.SetText(FfmpegCommand);copy.Content=Ui.T("Скопировано");}
            catch(System.Runtime.InteropServices.COMException){copy.Content=Ui.T("Повторить");}
        };
        Pair(help,Ui.T("FFmpeg для записи без звука"),copy,
            FfmpegCommand+Ui.T(@". Без WinGet положите ffmpeg.exe в %ProgramFiles%\FFmpeg\bin."));
    }
    void SearchOptions(Panel rows){
        TranslationOptions(rows);
        var search=Group(rows,"Google");
        Choice(search,Ui.T("Где показывать результаты"),new[]{Ui.T("Слева"),Ui.T("Справа")},searchLeft?0:1,i=>searchLeft=i==0);
        Switch(search,Ui.T("Загружать Google с первой буквы"),preload.IsChecked==true,b=>preload.IsChecked=b,
            Ui.T("Google загрузится в фоне. Запрос отправится, когда вы нажмёте Enter или кнопку поиска."));
        RangeOption(search,Ui.T("Пауза до повторного поиска"),100,1500,50,editDelay,n=>n+Ui.T(" мс"),n=>editDelay=n,
            Ui.T("После изменения границ фрагмента."));
        var text=Group(rows,Ui.T("Копирование текста"));
        Switch(text,Ui.T("Сверять похожие буквы с приложением"),checkLetters,b=>checkLetters=b,
            Ui.T("Помогает отличать кириллицу от латиницы, если приложение даёт доступ к тексту."));
    }
    void PrivacyOptions(Panel rows){
        var session=Group(rows,Ui.T("Доступ к Google"));
        Switch(session,Ui.T("Всегда работать без Google"),offline,b=>{offline=b;ApplyPrivacy();},
            Ui.T("Поиск и онлайн-перевод отключатся. Для перевода на ПК установите языки в разделе «Поиск и перевод»."));
        Switch(session,Ui.T("Отключить Google до выхода из ScreenPick"),localSession,b=>{localSession=b;ApplyPrivacy();},
            Ui.T("Снимки откроются в редакторе, где вы решите, что сохранить или скопировать. Видео сохранится на диск."));
        var apps=Group(rows,Ui.T("Постоянные ограничения"));
        var add=new Button{Content=Ui.T("Добавить приложение…")};
        var info=Caption(Ui.T("Приложения без Google"),Ui.T("Если вызвать панель в одном из этих приложений, обращения к Google отключатся на всех мониторах."));
        var heading=new DockPanel{Margin=new Thickness(9,13,9,13)};
        DockPanel.SetDock(add,Dock.Right);add.Margin=new Thickness(12,0,0,0);add.VerticalAlignment=VerticalAlignment.Center;
        heading.Children.Add(add);heading.Children.Add(info);apps.Children.Add(heading);
        var items=new StackPanel();Row(apps,items);
        Action refresh=null;
        Action<string,bool> change=(app,protect)=>{
            if(protect)localApps.Add(app);else localApps.Remove(app);
            ApplyPrivacy();Persist();refresh();add.Focus();
        };
        refresh=delegate{
            items.Children.Clear();
            if(host.IsVisible && sourceApp!="" && !localApps.Contains(sourceApp)){
                var current=new Button{Content=Ui.T("Добавить")};
                current.Click+=delegate{change(sourceApp,true);};
                Pair(items,sourceApp+".exe",current,Ui.T("Текущее окно"));
            }
            foreach(string app in localApps.OrderBy(s=>s)){
                var remove=new Button{Content=Ui.T("Убрать")};
                AutomationProperties.SetName(remove,Ui.T("Убрать ")+app+".exe");
                remove.Click+=delegate{change(app,false);};
                Pair(items,app+".exe",remove,host.IsVisible && app.Equals(sourceApp,StringComparison.OrdinalIgnoreCase)?Ui.T("Текущее окно"):null);
            }
            if(items.Children.Count==0){
                var empty=Detail(Ui.T("Пока ни одно приложение не добавлено."));
                empty.Margin=new Thickness(9,12,9,13);items.Children.Add(empty);
            }
        };
        add.Click+=delegate{
            var dialog=new Microsoft.Win32.OpenFileDialog{Title=Ui.T("Выберите приложение"),Filter=Ui.T("Приложения (*.exe)|*.exe"),
                Multiselect=false,CheckFileExists=true};
            if(dialog.ShowDialog(preferences)!=true || !dialog.FileName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return;
            var app=System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
            if(!string.IsNullOrWhiteSpace(app))change(app,true);
        };
        refresh();
        var google=Group(rows,Ui.T("Когда Google включён"));
        var note=Detail(Ui.T("При поиске по фото Google получает выделенную область. Поиск по всему экрану отправляет снимок того монитора, на котором открыта панель. Google Переводчик получает текст только при выборе онлайн-перевода."));
        note.Margin=new Thickness(9,14,9,14);google.Children.Add(note);
    }
}
