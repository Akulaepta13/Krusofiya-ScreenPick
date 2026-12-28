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
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

sealed partial class Motion {
    Window preferences;
    Action refreshVideoSound;
    bool editorFirst;
    int guideVisits;
    const int UpdatesSection=6,IntroSection=7;
    const string KeyboardIcon="M4,5H20Q22,5 22,7V17Q22,19 20,19H4Q2,19 2,17V7Q2,5 4,5M6,10H6.1M10,10H10.1M14,10H14.1M18,10H18.1M8,15H16";
    bool PrefsOpen { get { return preferences!=null && preferences.IsVisible; } }
    void ClosePrefs(){if(preferences!=null)preferences.Close();}
    async void ExitPrefs(int duration=ExitMs){
        var view=preferences;
        if(view==null || !view.IsHitTestVisible)return;
        if(!view.IsVisible || animate.IsChecked!=true || !SystemParameters.ClientAreaAnimation){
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
        var names=new[]{"Paper","Side","Ink","Muted","Accent","OnAccent","Selection","SelectedInk","Hover","Rule","Focus","Group"};
        var palette=light
            ?new[]{"#FBFCFF","#EDF2FA","#182438","#4C607A","#255DB5","#FFFFFF","#D6E6FF","#103E84","#E8EEF8","#D9E2F0","#0A254A","#FFFFFF"}
            :new[]{"#111826","#0C1220","#F4F7FF","#AFBFD8","#A9CDFF","#102340","#263D60","#E4EEFF","#263248","#2B374B","#A9CDFF","#192235"};
        var system=new[]{SystemColors.WindowBrush,SystemColors.WindowBrush,SystemColors.WindowTextBrush,
            SystemColors.WindowTextBrush,SystemColors.HighlightBrush,SystemColors.HighlightTextBrush,
            SystemColors.HighlightBrush,SystemColors.HighlightTextBrush,SystemColors.WindowBrush,
            SystemColors.WindowTextBrush,SystemColors.HotTrackBrush,SystemColors.WindowBrush};
        if(window.Resources.Contains("NightSky"))window.Resources["Sky"]=window.Resources[light?"DaySky":"NightSky"];
        var converter=new BrushConverter();
        for(int i=0;i<names.Length;i++)window.Resources[names[i]]=contrast?system[i]:converter.ConvertFromString(palette[i]);
        window.Resources["DisabledInk"]=contrast?SystemColors.GrayTextBrush:window.Resources["Muted"];
        window.Resources["DisabledRule"]=contrast?SystemColors.GrayTextBrush:window.Resources["Rule"];
    }
    void OpenPrefs(){
        if(installingUpdate || closingPanel)return;
        if(PrefsOpen && !preferences.IsHitTestVisible)ClosePrefs();
        if(PrefsOpen){preferences.Activate();return;}
        CreatePreferences().Show();
    }
    Window CreatePreferences(bool updated=false){
        var screen=SystemParameters.WorkArea;
        Window view;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Preferences.xaml"))
            view=(Window)XamlReader.Load(stream);
        preferences=view;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dove.png"))
            if(stream!=null){
                var logo=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                logo.Freeze();
                view.Icon=logo;
                ((Image)view.FindName("brand")).Source=logo;
            }
        Action quit=delegate{
            if(!view.IsHitTestVisible || installingUpdate)return;
            if(BusyForUpdate()){
                MessageBox.Show(view,"Завершите запись, сохранение снимка или редактирование.","ScreenPick");
                return;
            }
            string prompt=snipKeys || shortcut!=""?"Выйти из ScreenPick? Горячие клавиши отключатся до следующего запуска.":"Выйти из ScreenPick?";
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
        var settingsIcon=(Canvas)((Viewbox)Btn("settings").Content).Child;
        ((System.Windows.Shapes.Path)view.FindName("settingsGlyph")).Data=((System.Windows.Shapes.Path)settingsIcon.Children[0]).Data;
        var sample=new EdgeLight{Width=1192,Height=384};
        ((Viewbox)view.FindName("previewLight")).Child=sample;
        preview.SizeChanged+=delegate{preview.Clip=new RectangleGeometry(new Rect(preview.RenderSize),16,16);};
        Action play=delegate{
            if(animate.IsChecked==true && color && preview.IsVisible)sample.Play(.86*intensity);
            else sample.Stop();
        };
        replay.Click+=delegate{play();};
        ((Button)view.FindName("close")).Click+=delegate{ExitPrefs();};
        view.Closed+=delegate{
            sample.Stop();preferences=null;refreshUpdates=null;
            refreshVideoSound=null;
            if(host.IsVisible && !closed && !closingPanel)input.Focus();
        };
        ListBoxItem keyboardItem=null;
        var names=new[]{"Клавиши","Снимки","Запись видео","Поиск и перевод","Приватность","Интерфейс","Обновления","Первый запуск"};
        var paths=new[]{
            KeyboardIcon,
            "M5,3H19Q21,3 21,5V19Q21,21 19,21H5Q3,21 3,19V5Q3,3 5,3M3,17L8,12 14,18M12,16L17,11 21,15M15,8H15.1",
            "M5 5H13Q15 5 15 7V17Q15 19 13 19H5Q3 19 3 17V7Q3 5 5 5M15 10L21 6V18L15 14",
            "M18,10A8,8 0 1 0 18,10.01M16,16L22,22",
            "M12,2L20,5V11Q20,18 12,22Q4,18 4,11V5ZM9,12L11,14 15,10",
            "M3,10V5Q3,3 5,3H10M14,3H19Q21,3 21,5V10M21,14V19Q21,21 19,21H14M10,21H5Q3,21 3,19V14M8,12H16M12,8V16",
            "M3 10A9 9 0 1 1 5 18 M3 4V10H9 M12 7V17 M8 13L12 17 16 13",
            "M3 7Q3 4 6 4H18Q21 4 21 7V17Q21 20 18 20H6Q3 20 3 17Z M10 8L16 12 10 16Z"
        };
        bool lessons=guideVisits<2;
        for(int i=0;i<names.Length-(lessons?0:1);i++){
            var icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(paths[i]),Width=24,Height=24,
                Margin=new Thickness(0,0,9,0),StrokeThickness=1.8,StrokeLineJoin=PenLineJoin.Round,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty,new Binding("Foreground"){
                RelativeSource=new RelativeSource(RelativeSourceMode.FindAncestor,typeof(ListBoxItem),1)});
            var item=new ListBoxItem {Tag=i,Content=new StackPanel{Orientation=Orientation.Horizontal,
                Children={icon,new TextBlock{Text=names[i],VerticalAlignment=VerticalAlignment.Center}}}};
            if(i==0)keyboardItem=item;
            if(i==UpdatesSection){
                var dot=new System.Windows.Shapes.Ellipse{Width=8,Height=8,Margin=new Thickness(10,0,0,0),Visibility=Visibility.Collapsed};
                dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"Accent");
                ((StackPanel)item.Content).Children.Add(dot);
                view.RegisterName("updateDot",dot);
                view.RegisterName("updatesItem",item);
            }
            AutomationProperties.SetName(item,names[i]);
            if(i==IntroSection)menu.Items.Insert(0,item);else menu.Items.Add(item);
        }
        menu.SizeChanged+=delegate{if(menu.SelectedItem!=null)menu.ScrollIntoView(menu.SelectedItem);};
        menu.SelectionChanged+=delegate{
            if(menu.SelectedItem==null)return;
            menu.ScrollIntoView(menu.SelectedItem);
            int index=(int)((ListBoxItem)menu.SelectedItem).Tag;
            ((TextBlock)view.FindName("heading")).Text=names[index];
            refreshUpdates=null;
            refreshVideoSound=null;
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
            if(!updated && animate.IsChecked==true && SystemParameters.ClientAreaAnimation){
                var move=new TranslateTransform();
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
        var hint=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(0,4,0,0)};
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
            var label=new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,1,0,8)};
            label.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            rows.Children.Add(label);
        }
        var group=new StackPanel();
        var panel=new Border{CornerRadius=new CornerRadius(15),Padding=new Thickness(12,0,12,0),
            Child=group,BorderThickness=new Thickness(1),Margin=new Thickness(0,0,0,title==null?0:15)};
        panel.SetResourceReference(Border.BackgroundProperty,"Group");
        panel.SetResourceReference(Border.BorderBrushProperty,"Rule");
        rows.Children.Add(panel);
        return group;
    }
    static void Row(Panel rows,FrameworkElement element){
        if(rows.Children.Count>0){
            var rule=new Border{Height=1,Margin=new Thickness(5,0,5,0)};
            rule.SetResourceReference(Border.BackgroundProperty,"Rule");
            rule.SetBinding(UIElement.VisibilityProperty,new Binding("Visibility"){Source=element});
            rows.Children.Add(rule);
        }
        rows.Children.Add(element);
    }
    static void Pair(Panel rows,string name,FrameworkElement value,string note=null){
        var row=new DockPanel{Margin=new Thickness(5,9,5,9),MinHeight=36};
        value.Margin=new Thickness(12,0,0,0);
        DockPanel.SetDock(value,Dock.Right);
        row.Children.Add(value);row.Children.Add(Caption(name,note));Row(rows,row);
    }
    CheckBox Switch(Panel rows,string name,bool initial,Action<bool> set,string note=null){
        var box=new CheckBox{Content=Caption(name,note),IsChecked=initial};
        AutomationProperties.SetName(box,name);
        if(note!=null)AutomationProperties.SetHelpText(box,note);
        box.Click+=delegate{
            set(box.IsChecked==true);Persist();
            if(animate.IsChecked==true && box.IsLoaded){
                var thumb=(FrameworkElement)box.Template.FindName("thumb",box);
                if(thumb==null)return;
                var offset=new TranslateTransform();
                thumb.RenderTransform=offset;
                offset.BeginAnimation(TranslateTransform.XProperty,Glide(box.IsChecked==true?-19:19,0,155));
            }
        };
        Row(rows,box);
        return box;
    }
    FrameworkElement Choice(Panel rows,string name,string[] values,int selected,Action<int> set,string[] labels=null){
        var options=new StackPanel{Orientation=Orientation.Horizontal};
        KeyboardNavigation.SetDirectionalNavigation(options,KeyboardNavigationMode.Cycle);
        for(int i=0;i<values.Length;i++){
            int index=i;
            var option=new RadioButton{Content=values[i],IsChecked=i==selected};
            if(labels!=null){
                option.FontSize=18;option.Padding=new Thickness(14,2,14,2);
                option.ToolTip=labels[i];
            }
            AutomationProperties.SetName(option,name+" · "+(labels==null?values[i]:labels[i]));
            option.Checked+=delegate{set(index);Persist();};
            options.Children.Add(option);
        }
        var control=new Border{CornerRadius=new CornerRadius(11),Padding=new Thickness(3),Child=options};
        control.SetResourceReference(Border.BackgroundProperty,"Hover");
        Pair(rows,name,control);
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
        rows=Group(rows,"Панель и эффекты");
        string[] themes={"system","light","dark"};
        Choice(rows,"Тема",new[]{"Windows","Светлая","Тёмная"},Array.IndexOf(themes,theme),i=>{
            theme=themes[i];ReadTheme();PreferencePalette(preferences,lightTheme,SystemParameters.HighContrast);play();
        });
        Action refresh=null;
        Switch(rows,"Анимации",animate.IsChecked==true,b=>{animate.IsChecked=b;refresh();});
        var edge=Switch(rows,"Свет по краям экрана",color,b=>{color=b;refresh();});
        var brightness=RangeOption(rows,"Яркость кромки",15,115,5,(int)Math.Round(intensity*100),
            n=>Math.Round(n/1.15)+"%",n=>{intensity=n/100.0;play();});
        refresh=delegate{
            bool moving=animate.IsChecked==true;
            edge.IsEnabled=moving;edge.Opacity=moving || SystemParameters.HighContrast?1:.57;
            brightness.IsEnabled=moving && color;brightness.Opacity=brightness.IsEnabled || SystemParameters.HighContrast?1:.57;
            replay.Visibility=brightness.IsEnabled?Visibility.Visible:Visibility.Collapsed;
            if(!brightness.IsEnabled)Edges(0);
            play();
        };
        refresh();
        StartupOption(Group(sections,"Запуск"));
    }
    const string runPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
    static readonly string runCommand="\""+Assembly.GetExecutingAssembly().Location+"\" --background";
    static bool SetStartup(Window owner,bool enabled){
        try{
            using(var run=Registry.CurrentUser.CreateSubKey(runPath)){
                var entry=run.GetValue("ScreenPick");
                if(entry!=null && !String.Equals(entry as string,runCommand,StringComparison.OrdinalIgnoreCase)){
                    if(!enabled || MessageBox.Show(owner,"Заменить другую версию ScreenPick в автозагрузке?",
                        "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
                }
                var old=run.GetValue("CircleSnip") as string;
                bool migrate=enabled && old!=null && old.EndsWith("\\CircleSnip.exe\" --background",StringComparison.OrdinalIgnoreCase);
                if(migrate && MessageBox.Show(owner,"Заменить CircleSnip на ScreenPick при входе в Windows? Старая копия останется на диске.",
                    "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return false;
                if(enabled)run.SetValue("ScreenPick",runCommand,RegistryValueKind.String);
                else run.DeleteValue("ScreenPick",false);
                if(migrate)run.DeleteValue("CircleSnip",false);
                return true;
            }
        }catch(Exception ex){
            MessageBox.Show(owner,"Не удалось изменить автозагрузку.\n"+ex.Message,"ScreenPick");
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
        box=Switch(rows,"Запускать при входе в Windows",active,b=>{
            if(SetStartup(preferences,b))active=b;else box.IsChecked=active;
        },accessible?"ScreenPick работает в фоне без значка в трее.":"Нет доступа к автозагрузке Windows.");
        box.IsEnabled=accessible;
    }
    static StackPanel Chord(params string[] names){
        var chord=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        foreach(string name in names){
            var key=new TextBlock{Text=name,FontSize=14,VerticalAlignment=VerticalAlignment.Center};
            var cap=new Border{Child=key,CornerRadius=new CornerRadius(6),Margin=new Thickness(4,0,0,0)};
            cap.Padding=new Thickness(9,5,9,5);
            if(name!="или")cap.SetResourceReference(Border.BackgroundProperty,"Hover");
            chord.Children.Add(cap);
        }
        return chord;
    }
    void KeyboardOptions(Panel rows){
        if(DefaultCapture.Installed()){
            var choice=new Button{HorizontalAlignment=HorizontalAlignment.Left,FontWeight=FontWeights.SemiBold};
            var hint=Detail("");
            DefaultCapture.Bind(preferences,choice,hint);
            Row(Group(rows,"Приложение для снимков"),new StackPanel{
                Margin=new Thickness(5,12,5,12),Children={choice,hint}});
        }
        var custom=Group(rows,"Ваше сочетание");
        var entry=new Button{MinWidth=124};
        entry.SetResourceReference(FrameworkElement.StyleProperty,"Shortcut");
        AutomationProperties.SetName(entry,"Назначить сочетание для снимка");
        var remove=new Button{Content="Убрать",Margin=new Thickness(6,0,0,0)};
        AutomationProperties.SetName(remove,"Удалить сочетание для снимка");
        var result=Detail("");
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Children={entry,remove}};
        var row=new DockPanel{Margin=new Thickness(5,14,5,14)};
        DockPanel.SetDock(buttons,Dock.Right);buttons.Margin=new Thickness(10,0,0,0);
        row.Children.Add(buttons);
        var caption=Caption("Снимок экрана",null);
        caption.Children.Add(result);row.Children.Add(caption);Row(custom,row);

        bool listening=false;
        Action<string> display=message=>{
            listening=false;
            if(keys!=null)keys.Assigning=null;
            bool assigned=shortcut!="";
            entry.Content=assigned?shortcut.Replace("+"," + "):"Назначить";
            remove.Visibility=assigned?Visibility.Visible:Visibility.Collapsed;
            result.Text=message??(assigned?(keys!=null && keys.Active!=shortcut?"Сочетание занято. Назначьте другое.":"Для замены нажмите кнопку справа.")
                :"Работает независимо от клавиш «Ножниц».");
        };
        Action<string> change=gesture=>{
            if(gesture==null){result.Text="Добавьте Ctrl, Alt или Win. Можно выбрать F-клавишу.";return;}
            if(snipKeys && Hotkeys.IsSnipping(gesture)){
                display("Сочетание уже есть в списке ниже.");return;
            }
            if(!SetShortcut(gesture)){
                display(keys.LastError==1409?"Сочетание занято. Выберите другое.":"Windows не приняла сочетание. Попробуйте другое.");return;
            }
            Persist();display(null);
        };
        display(null);
        entry.Click+=delegate{
            if(listening){display(null);return;}
            entry.Focus();listening=true;
            entry.Content="Нажмите клавиши…";
            remove.Visibility=Visibility.Collapsed;
            result.Text="Например, Ctrl + Alt + S. Esc отменяет ввод.";
            if(keys!=null)keys.Assigning=change;
        };
        entry.LostKeyboardFocus+=delegate{if(listening)display(null);};
        entry.Unloaded+=delegate{if(listening)display(null);};
        entry.PreviewKeyDown+=(s,e)=>{
            if(!listening)return;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.Tab && (Keyboard.Modifiers&~ModifierKeys.Shift)==0){display(null);return;}
            e.Handled=true;
            if(e.IsRepeat || key==Key.LWin || key==Key.RWin || (key>=Key.LeftShift && key<=Key.RightAlt))return;
            if(key==Key.Escape){display(null);return;}
            if((key==Key.Back || key==Key.Delete) && Keyboard.Modifiers==ModifierKeys.None)change("");
            else change(Hotkeys.Chord(key,Keyboard.Modifiers));
        };
        remove.Click+=delegate{change("");entry.Focus();};

        var system=Group(rows,"Системные сочетания");
        var shot=Chord("Win","Shift","S");
        var full=Chord("PrtSc");
        var text=Chord("Win","Shift","T");
        var video=Chord("Win","Shift","R");
        var state=Detail("");
        state.Margin=new Thickness(5,0,5,9);
        var enabled=Switch(system,"Использовать клавиши «Ножниц»",snipKeys,b=>{
            if(b && Hotkeys.IsSnipping(shortcut)){
                state.Text="Сначала уберите совпадающее сочетание выше.";return;
            }
            SetSnipKeys(b);
            state.Text=b!=snipKeys?"Не удалось подключить клавиши. Попробуйте ещё раз.":"";
        },"Действует, пока запущен ScreenPick.");
        if(SnipStatus=="Не удалось включить")state.Text="Клавиши «Ножниц» недоступны.";
        Action sync=delegate{
            enabled.IsChecked=snipKeys;
            state.Visibility=state.Text==""?Visibility.Collapsed:Visibility.Visible;
            shot.Opacity=full.Opacity=text.Opacity=video.Opacity=snipKeys || SystemParameters.HighContrast?1:.55;
        };
        enabled.Click+=delegate{sync();};sync();
        system.Children.Add(state);
        Pair(system,"Выделение области",shot);
        Pair(system,"Весь экран без панели",full);
        Pair(system,"Выделение текста",text);
        Pair(system,RegionVideo.Available()?"Начало и остановка записи":"Запись средствами Windows",video);
    }
    void FolderOption(Panel rows,string name,string current,Action<string> set){
        var path=Detail(current);
        var change=new Button{Content="Изменить"};
        AutomationProperties.SetName(change,name);
        change.Click+=delegate{
            using(var dialog=new Forms.FolderBrowserDialog{SelectedPath=path.Text,Description=name}){
                if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
                path.Text=dialog.SelectedPath;set(path.Text);Persist();
            }
        };
        var row=new DockPanel{Margin=new Thickness(5,12,5,12)};
        DockPanel.SetDock(change,Dock.Right);change.Margin=new Thickness(12,0,0,0);
        var caption=Caption(name,null);caption.Children.Add(path);
        row.Children.Add(change);row.Children.Add(caption);Row(rows,row);
    }
    void PictureOptions(Panel rows){
        var capture=Group(rows,"Захват");
        Switch(capture,"Снимать интерфейс ScreenPick",captureInterface,b=>captureInterface=b,
            "Вызовите панель ещё раз, чтобы выделить её, окно поиска или настройки.");
        var files=Group(rows,"После выделения");
        Switch(files,"Сначала открыть редактор",editorFirst,b=>editorFirst=b,
            "Копирование и сохранение только по вашей команде. Для одного кадра зажмите Shift.");
        var automatic=Switch(files,"Сохранять PNG вместе с копированием",!Shots.ClipboardOnly,b=>Shots.ClipboardOnly=!b);
        FolderOption(files,"Папка для снимков",Shots.Folder,p=>Shots.Folder=p);
        var directory=files.Children[files.Children.Count-1];
        var sort=Switch(files,"Создавать подпапки по приложениям",Shots.SortByApp,b=>Shots.SortByApp=b);
        Action sync=delegate{
            sort.IsEnabled=directory.IsEnabled=!Shots.ClipboardOnly;
            sort.Opacity=directory.Opacity=Shots.ClipboardOnly && !SystemParameters.HighContrast?.55:1;
        };
        automatic.Click+=delegate{sync();};sync();
        Switch(files,"Сохранять правки отдельной копией",Shots.SaveCopy,b=>Shots.SaveCopy=b);
        Row(files,Shots.RecoveryOptions());
        var thumb=Group(rows,"Миниатюра");
        FrameworkElement corner=null,pass=null;
        Action update=delegate{
            corner.IsEnabled=pass.IsEnabled=Shots.PreviewMs>0;
            corner.Opacity=pass.Opacity=Shots.PreviewMs>0 || SystemParameters.HighContrast?1:.55;
        };
        RangeOption(thumb,"Время показа",0,10000,200,Shots.PreviewMs,n=>n==0?"Выкл.":(n/1000).ToString("0.#")+" с",
            n=>{Shots.PreviewMs=n;update();});
        corner=Choice(thumb,"Угол экрана",new[]{"↘","↙","↗","↖"},Shots.Corner,i=>Shots.Corner=i,
            new[]{"Справа внизу","Слева внизу","Справа вверху","Слева вверху"});
        pass=Switch(thumb,"Пропускать клики сквозь миниатюру",quiet,b=>quiet=b,"Миниатюру нельзя будет открыть или перетащить.");
        update();
    }
    void VideoOptions(Panel rows){
        var sound=Group(rows,"Звук в новых записях");
        var system=Switch(sound,"Звук компьютера",soundSystem,b=>SetVideoSound(true,b),
            "Записывает всё, что звучит на устройстве вывода Windows по умолчанию.");
        var mic=Switch(sound,"Микрофон",soundMic,b=>SetVideoSound(false,b),
            "Используется микрофон Windows по умолчанию.");
        refreshVideoSound=delegate{system.IsChecked=soundSystem;mic.IsChecked=soundMic;};

        var recording=Group(rows,"Видео");
        Choice(recording,"Частота кадров",new[]{"30 FPS","60 FPS"},videoFps==30?0:1,i=>videoFps=i==0?30:60);
        Switch(recording,"Показывать курсор в видео",recordCursor,b=>recordCursor=b);
        Switch(recording,"NVIDIA NVENC · экспериментально",videoNvenc,b=>videoNvenc=b,
            "Аппаратная запись одного экрана или области на нём. Нужны NVIDIA с NVENC и FFmpeg с захватом WGC.");
        FolderOption(recording,"Папка для видео",videoFolder,p=>videoFolder=p);
        var how=Group(rows,"Быстрый запуск");
        var full=new Button{Content="Записать весь экран",IsEnabled=!Recording,VerticalAlignment=VerticalAlignment.Center};
        full.Click+=delegate{if(!Recording){ClosePrefs();RecordScreen();}};
        Pair(how,"Монитор под курсором",full,"Запись начнётся через 3 секунды.");

        if(!windowsVideoFailed && RegionVideo.MediaAvailable())return;
        var help=Group(rows,"Компоненты записи");
        var features=new Button{Content="Открыть компоненты"};
        features.Click+=delegate{OpenExternal("ms-settings:optionalfeatures");};
        Pair(help,"Мультимедиа Windows",features,
            "Нужны для записи со звуком. В Windows N установите Media Feature Pack и перезапустите компьютер.");
        if(RegionVideo.FindEncoder()!=null)return;
        var copy=new Button{Content="Копировать команду"};
        copy.Click+=delegate{
            try{Clipboard.SetText(FfmpegCommand);copy.Content="Скопировано";}
            catch(System.Runtime.InteropServices.COMException){copy.Content="Повторить";}
        };
        Pair(help,"FFmpeg для записи без звука",copy,
            FfmpegCommand+@". Без WinGet положите ffmpeg.exe в %ProgramFiles%\FFmpeg\bin.");
    }
    void SearchOptions(Panel rows){
        var search=Group(rows,"Google");
        Choice(search,"Где показывать результаты",new[]{"Слева","Справа"},searchLeft?0:1,i=>searchLeft=i==0);
        Switch(search,"Загружать Google с первой буквы",preload.IsChecked==true,b=>preload.IsChecked=b,
            "Google откроется в фоне. Запрос отправится, когда вы нажмёте Enter или кнопку поиска.");
        RangeOption(search,"Пауза до повторного поиска",100,1500,50,editDelay,n=>n+" мс",n=>editDelay=n,
            "После изменения границ фрагмента.");
        var text=Group(rows,"Копирование текста");
        Switch(text,"Сверять похожие буквы с приложением",checkLetters,b=>checkLetters=b,
            "Помогает отличить похожие русские и английские буквы, если приложение даёт доступ к выделенному тексту.");
        var language=Group(rows,"Перевод");
        if(translator!=null)Switch(language,"Переводить на этом ПК",!useGoogleTranslation,b=>{
            useGoogleTranslation=!b;
            if(translationWork!=null)ClearSelection();
            UpdateTranslationHint();
        },"Для русского и английского. Если выключить, текст получит Google. В режиме без Google перевод всегда локальный.");
        Choice(language,"Переводить на",new[]{"Русский","Английский"},lang=="ru"?0:1,i=>lang=i==0?"ru":"en");
    }
    void PrivacyOptions(Panel rows){
        var session=Group(rows,"Доступ к Google");
        Switch(session,"Всегда работать без Google",offline,b=>{offline=b;ApplyPrivacy();},
            translator==null?"Поиск и перевод отключатся. Снимки и копирование текста останутся доступны.":"Поиск отключится. Локальный перевод останется доступен.");
        Switch(session,"Отключить Google до выхода из ScreenPick",localSession,b=>{localSession=b;ApplyPrivacy();},
            "Снимки откроются в редакторе. Вы сами решите, что скопировать или сохранить. Видео сохранится на диск.");
        var apps=Group(rows,"Постоянные ограничения");
        var add=new Button{Content="Выбрать .exe"};
        var info=Caption("Приложения без Google","Если вызвать панель в одном из этих приложений, обращения к Google отключатся на всех мониторах.");
        var heading=new DockPanel{Margin=new Thickness(5,13,5,13)};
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
                var current=new Button{Content="Добавить"};
                current.Click+=delegate{change(sourceApp,true);};
                Pair(items,sourceApp+".exe",current,"Текущее окно");
            }
            foreach(string app in localApps.OrderBy(s=>s)){
                var remove=new Button{Content="Убрать"};
                AutomationProperties.SetName(remove,"Убрать "+app+".exe");
                remove.Click+=delegate{change(app,false);};
                Pair(items,app+".exe",remove,host.IsVisible && app.Equals(sourceApp,StringComparison.OrdinalIgnoreCase)?"Текущее окно":null);
            }
            if(items.Children.Count==0){
                var empty=Detail("Пока ни одно приложение не добавлено.");
                empty.Margin=new Thickness(5,12,5,13);items.Children.Add(empty);
            }
        };
        add.Click+=delegate{
            var dialog=new Microsoft.Win32.OpenFileDialog{Title="Выберите приложение",Filter="Приложения (*.exe)|*.exe",
                Multiselect=false,CheckFileExists=true};
            if(dialog.ShowDialog(preferences)!=true || !dialog.FileName.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return;
            var app=System.IO.Path.GetFileNameWithoutExtension(dialog.FileName);
            if(!string.IsNullOrWhiteSpace(app))change(app,true);
        };
        refresh();
        var google=Group(rows,"Когда Google включён");
        var note=Detail("При поиске по фото Google получает выделенную область. Поиск по всему экрану отправляет снимок того монитора, на котором открыта панель. Google Переводчик получает текст только при выборе онлайн-перевода.");
        note.Margin=new Thickness(5,14,5,14);google.Children.Add(note);
    }
}
