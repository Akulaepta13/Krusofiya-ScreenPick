using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    static BitmapFrame GuideImage(string name){
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
            var image=BitmapFrame.Create(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            image.Freeze();
            return image;
        }
    }
    bool Guide(Window owner){
        Window view;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Guide.xaml"))
            view=(Window)XamlReader.Load(stream);
        ScreenPick.KeyboardCue.Track(view);
        if(owner!=null){
            view.Owner=owner;
            view.ShowInTaskbar=false;
            view.WindowStartupLocation=WindowStartupLocation.CenterOwner;
        }
        var work=SystemParameters.WorkArea;
        view.MaxHeight=work.Height-8;
        view.Width=Math.Min(work.Width-8,Math.Min(view.Width,Math.Max(826,300+(work.Height-308)*16/9)));
        ReadTheme();
        PreferencePalette(view,lightTheme,SystemParameters.HighContrast);
        if(!SystemParameters.HighContrast){
            view.Resources["Soft"]=view.Resources["Muted"];
            view.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=host.FindResource("TranslationScroll");
        }
        view.Icon=((Image)view.FindName("dove")).Source=GuideImage("Dove.png");
        var photo=(Image)view.FindName("photo");
        photo.Source=GuideImage("Practice.jpg");
        var stage=(Grid)view.FindName("scene");
        var marker=(Border)view.FindName("area");
        var feedback=(Border)view.FindName("feedback");
        var caption=(TextBlock)view.FindName("caption");
        var gesture=(TextBlock)view.FindName("gesture");
        var progress=(ScaleTransform)view.FindName("progress");
        var body=(Grid)view.FindName("body");
        var lessons=(ListBox)view.FindName("lessons");
        var replay=(Button)view.FindName("replay");
        var replayLabel=(TextBlock)view.FindName("replayLabel");
        var lessonActions=(Panel)view.FindName("lessonActions");
        var gestureTag=(Border)view.FindName("gestureTag");
        ((Panel)view.FindName("header")).SizeChanged+=(s,e)=>{
            bool narrow=e.NewSize.Width<410;
            DockPanel.SetDock(lessonActions,e.NewSize.Width<240?Dock.Top:Dock.Right);
            replayLabel.Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
            DockPanel.SetDock(gestureTag,narrow?Dock.Top:Dock.Left);
            gestureTag.Margin=narrow?new Thickness(0,2,0,8):new Thickness(0,2,15,0);
        };
        var heading=(TextBlock)view.FindName("heading");
        var instruction=(TextBlock)view.FindName("instruction");
        var start=(Button)view.FindName("start");
        bool effects=animate.IsChecked==true && SystemParameters.ClientAreaAnimation;
        var demo=new GuideMotion((Canvas)view.FindName("demo"),photo.Source,effects,this,progress);
        var titles=new[]{"Сделайте снимок","Отметьте главное","Скопируйте текст","Найдите по фото",
            "Введите запрос","Переведите экран","Запишите видео"};
        Func<int,string,string> hintKey=(row,otherwise)=>(owner==null || snipKeys) && shortcuts.Keys[row]!=""?
            ShortcutLabel(shortcuts.Keys[row]):otherwise;
        var gestures=new[]{hintKey(ShortcutMap.Area,"ЛКМ"),"Shift + ЛКМ","ПКМ по тексту","ПКМ по фото","Текст + Enter","Перевести экран",hintKey(ShortcutMap.Video,"Запись")};
        var instructions=new[]{
            "Обведите вершину левой кнопкой. На учебном фото буфер обмена останется без изменений.",
            "Удерживайте Shift при выделении. В редакторе проведите стрелку к вершине. Выберите «Текст», щёлкните рядом и введите подпись.",
            "Проведите по словам Northern lights правой кнопкой и нажмите «Копировать». Выделить текст можно и через "+hintKey(ShortcutMap.Text,"кнопку «Текст»")+".",
            "Обведите гору правой кнопкой. Только при настоящем поиске фрагмент отправится в Google Lens.",
            "Введите запрос и нажмите Enter. Чтобы вернуться к выделению, нажмите Esc.",
            UseLocalTranslation?"Нажмите значок перевода. Перевод появится поверх оригинала. Текст останется на этом ПК.":
                "Нажмите значок перевода на панели. Google получит распознанный текст, а перевод появится поверх оригинала.",
            RegionVideo.Available()
                ?"На панели записи проверьте звук компьютера и микрофон. Выделите область. Чтобы сохранить MP4, нажмите квадрат у таймера."
                :"Откройте «Настройки → Запись видео» и выберите способ записи."
        };
        for(int i=0;i<lessons.Items.Count;i++)
            AutomationProperties.SetHelpText((ListBoxItem)lessons.Items[i],gestures[i]+". "+instructions[i]);
        bool practicing=false;
        Action play=delegate{
            if(lessons.SelectedIndex<0)return;
            marker.Visibility=feedback.Visibility=Visibility.Collapsed;
            demo.Play(lessons.SelectedIndex);
        };
        lessons.SelectionChanged+=delegate{
            int index=lessons.SelectedIndex;
            if(index<0)return;
            if(lessons.IsKeyboardFocusWithin)((ListBoxItem)lessons.SelectedItem).Focus();
            heading.Text=titles[index];
            instruction.Text=instructions[index];
            gesture.Text=gestures[index];
            AutomationProperties.SetName(replay,"Повторить демонстрацию. "+titles[index]);
            if(!practicing){
                if(effects){
                    Fade(instruction,.3,1,185);
                    var rise=new TranslateTransform();
                    instruction.RenderTransform=rise;
                    rise.BeginAnimation(TranslateTransform.YProperty,Glide(5,0,205));
                    Fade(gesture,.42,1,155);
                }
                play();
            }
        };
        replay.Click+=delegate{play();};
        lessons.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.Enter || e.Key==Key.Space){e.Handled=true;if(!e.IsRepeat)play();}
        };
        view.Loaded+=delegate{
            lessons.SelectedIndex=0;
            ((ListBoxItem)lessons.SelectedItem).Focus();
            if(!effects)return;
            var shift=new TranslateTransform();
            body.RenderTransform=shift;
            shift.BeginAnimation(TranslateTransform.YProperty,Glide(9,0,255));
            Fade(body,.2,1,190);
        };
        view.Closing+=delegate{demo.Stop();};
        ((Button)view.FindName("exit")).Click+=delegate{view.Close();};
        view.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;view.Close();}};
        foreach(string name in new[]{"header","brand"})
            ((Panel)view.FindName(name)).MouseLeftButtonDown+=(s,e)=>{
                if(e.LeftButton==MouseButtonState.Pressed)view.DragMove();
            };

        var words=new Rect(126,440,327,66);
        var origin=new Point();
        var button=MouseButton.Left;
        int action=0;
        Action<Point,bool> update=(pt,done)=>{
            var box=action==2?GuideMotion.WordBox(origin.X,pt.X):new Rect(origin,new Point(Math.Max(0,Math.Min(stage.Width,pt.X)),Math.Max(0,Math.Min(stage.Height,pt.Y))));
            if(done && (box.Width<9 || box.Height<9)){
                if(action!=3){play();return;}
                box=new Rect(Math.Max(0,Math.Min(stage.Width-300,origin.X-150)),Math.Max(0,Math.Min(stage.Height-180,origin.Y-90)),300,180);
            }
            Canvas.SetLeft(marker,box.X);Canvas.SetTop(marker,box.Y);
            marker.Width=box.Width;marker.Height=box.Height;
            marker.Visibility=Visibility.Visible;
            if(!done)return;
            caption.Text=action==2?"Текст выделен   ·   Без копирования":action==3?"Область для Lens   ·   Без отправки":
                action==1?"Область для редактора":action==6?"Область для записи":"Снимок   ·   "+(int)box.Width+" × "+(int)box.Height;
            feedback.Visibility=Visibility.Visible;
            progress.ScaleX=1;
            if(effects)Fade(feedback,0,1,140);
        };
        stage.MouseDown+=(s,e)=>{
            if(stage.IsMouseCaptured || (e.ChangedButton!=MouseButton.Left && e.ChangedButton!=MouseButton.Right))return;
            if(!stage.CaptureMouse())return;
            e.Handled=true;
            demo.Stop();
            button=e.ChangedButton;origin=e.GetPosition(stage);
            action=button==MouseButton.Right?((Keyboard.Modifiers&ModifierKeys.Alt)==0 && words.Contains(origin)?2:3)
                :lessons.SelectedIndex==6?6:(Keyboard.Modifiers&ModifierKeys.Shift)!=0?1:0;
            practicing=true;
            lessons.SelectedIndex=action;
            practicing=false;
            marker.BorderBrush=action==2?Brushes.LightSkyBlue:action==3?Brushes.PeachPuff:Brushes.White;
            marker.Background=new SolidColorBrush(Color.FromArgb((byte)(action==2?120:40),48,149,255));
            feedback.Visibility=Visibility.Collapsed;
            update(origin,false);
        };
        stage.MouseMove+=(s,e)=>{if(stage.IsMouseCaptured)update(e.GetPosition(stage),false);};
        stage.MouseUp+=(s,e)=>{
            if(!stage.IsMouseCaptured || button!=e.ChangedButton)return;
            stage.ReleaseMouseCapture();
            update(e.GetPosition(stage),true);
        };
        var trial=(Button)view.FindName("trial");
        var trialHint=(TextBlock)view.FindName("trialHint");
        var hint=(TextBlock)view.FindName("defaultHint");
        var offlineBox=(CheckBox)view.FindName("offline");
        var privacy=(TextBlock)view.FindName("privacy");
        if(owner!=null){
            ((ColumnDefinition)view.FindName("actions")).Width=GridLength.Auto;
            trial.Visibility=trialHint.Visibility=hint.Visibility=offlineBox.Visibility=Visibility.Collapsed;
            privacy.Text=privateMode?"Сейчас Google отключён.":"При поиске по фото Google Lens получает выделенный фрагмент.";
            start.Content="Готово";
            start.Click+=delegate{view.Close();};
        }else{
            bool accessible;
            bool active=CurrentStartup(out accessible);
            if(active || snipKeys || shortcut!=""){
                trial.Content="Оставить как есть";
                trialHint.Text="Текущие настройки клавиш и автозапуска сохранятся.";
            }
            AutomationProperties.SetHelpText(trial,trialHint.Text);
            if(!accessible){
                start.IsEnabled=false;
                hint.Text="Не удалось включить автозапуск. ScreenPick можно открыть из меню «Пуск».";
            }
            AutomationProperties.SetHelpText(start,hint.Text);
            string normal=UseLocalTranslation?"Поиск по фото передаёт фрагмент снимка в Google. Перевод работает на этом ПК.":privacy.Text;
            offlineBox.IsChecked=offline;
            Action notes=delegate{
                privacy.Text=offlineBox.IsChecked!=true?normal:translator!=null?"Поиск отключён. Локальный перевод доступен.":
                    "Поиск отключён. Для перевода на ПК скачайте языки в разделе «Поиск и перевод».";
            };
            notes();
            offlineBox.Click+=delegate{notes();};
            Action accept=delegate{
                offline=offlineBox.IsChecked==true;
                view.DialogResult=true;
            };
            trial.Click+=delegate{accept();};
            start.Click+=delegate{
                if(!active && !SetStartup(view,true))return;
                snipKeys=true;
                accept();
            };
        }
        return view.ShowDialog()==true;
    }
}
