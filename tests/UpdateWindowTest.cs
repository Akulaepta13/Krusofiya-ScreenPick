#if !UPDATE_WINDOW_TEST
#error Run with an isolated settings profile.
#endif
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

static class UpdateWindowTest {
    [STAThread] static void Main(){
        var app=new Application();
        new Motion(false).CheckUpdateWindow();
        app.Shutdown();
    }
}

sealed partial class Motion {
    static void ExpectWindow(bool ok,string label){if(!ok)throw new Exception(label);}
    static T FindAction<T>(DependencyObject root,string text) where T:FrameworkElement {
        var b=root as T;
        if(b!=null && System.Windows.Automation.AutomationProperties.GetName(b)==text)return b;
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
        ExpectWindow(primary.MinHeight>=42 && link.MinHeight>=42 && primary.ActualHeight>=41 && link.ActualHeight>=41 &&
            primary.ActualWidth>100 && link.ActualWidth>100,"buttons "+size+" "+primary.RenderSize+" "+link.RenderSize);
        ExpectWindow(((FrameworkElement)card.FindName("picture")).Visibility==
            (compact || SystemParameters.HighContrast?Visibility.Collapsed:Visibility.Visible),"responsive artwork");
    }
    internal void CheckUpdateWindow(){
        desktop=true;
        InitGestures();
        registered=true;
        animate.IsChecked=false;
        try{
            Updates.Remember(updateCache,Updates.Current);
            animate.IsChecked=true;
            var resumed=CreatePreferences(true);
            var resumedRows=(StackPanel)resumed.FindName("rows");
            var resumedCard=(Border)resumedRows.Children[0];
            ExpectWindow(((ListBox)resumed.FindName("sections")).SelectedItem==resumed.FindName("updatesItem") &&
                ((TextBlock)resumedCard.FindName("headline")).Text=="Версия "+Updates.Current+" установлена" &&
                ((Button)resumedCard.FindName("primary")).Content as string=="Что нового","open the installed release");
            ExpectWindow(guideVisits==0 && !host.IsVisible && boot==null && resumed.Owner==null &&
                !((StackPanel)resumed.FindName("page")).HasAnimatedProperties,"standalone return without intro or cold animation");
            CheckUpdateLayout(resumed,false);
            CheckUpdateLayout(resumed,true);
            ExpectWindow(FindAction<Button>(resumedRows,"Day by Day")==null &&
                FindAction<Button>(resumedRows,"Krusofiya VPN")==null,"clean update confirmation");
            var resumedMenu=(ListBox)resumed.FindName("sections");
            resumedMenu.SelectedIndex=0;
            resumedMenu.SelectedItem=resumed.FindName("updatesItem");
            ExpectWindow(((TextBlock)((Border)resumedRows.Children[0]).FindName("headline")).Text=="Всё актуально","one-time confirmation");
            ClosePrefs();
            animate.IsChecked=false;
            var view=CreatePreferences();
            var menu=(ListBox)view.FindName("sections");
            var notice=(Button)view.FindName("updateNotice");
            var dot=(FrameworkElement)view.FindName("updateDot");
            var rows=(StackPanel)view.FindName("rows");
            ExpectWindow(menu.Items.Count==8 && notice.Visibility==Visibility.Collapsed,"clean first visit");
            ExpectWindow(view.AllowsTransparency,"settings supports whole-window fade");
            ExpectWindow(menu.SelectedIndex==0 && (int)((ListBoxItem)menu.SelectedItem).Tag==IntroSection,"intro opens first");
            CheckUpdateLayout(view,false);
            CheckUpdateLayout(view,true);
            FindAction<Button>(rows,"Настроить клавиши").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow((int)((ListBoxItem)menu.SelectedItem).Tag==0,"intro to keyboard");
            menu.SelectedIndex=0;
            ExpectWindow(FindAction<Button>(rows,"Попробовать жесты")!=null,"lessons");
            Updates.Remember(updateCache,new Version("99.0.1"));
            ShowUpdateBadge();
            ExpectWindow(updateBadge.Visibility==Visibility.Visible && dot.Visibility==Visibility.Visible &&
                notice.Visibility==Visibility.Visible,"notification in three places");
            notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow((int)((ListBoxItem)menu.SelectedItem).Tag==UpdatesSection,"notice target");
            CheckUpdateLayout(view,true);
            CheckUpdateLayout(view,false);
            PreferencePalette(view,false,false);
            var background=MenuBackground(view);
            menu.IsEnabled=false;
            ExpectWindow(MenuBackground(view)==background,"disabled sections must keep the theme background");
            menu.IsEnabled=true;
            var vpn=FindAction<Button>(rows,"Krusofiya VPN");
            var day=FindAction<Button>(rows,"Day by Day");
            ExpectWindow(Grid.GetColumn(vpn)<Grid.GetColumn(day) && ((string)day.Tag).Contains("Android") &&
                (string)day.ToolTip=="https://daybyday.krusofiya.fun/" && (string)vpn.ToolTip=="https://krusofiya.fun/","project order and destinations");
            var reminder=FindAction<CheckBox>(rows,"Напоминать об этой версии");
            ExpectWindow(reminder!=null && reminder.IsChecked==true,"reminder on");
            reminder.IsChecked=false;reminder.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(dot.Visibility==Visibility.Collapsed && updateBadge.Visibility==Visibility.Collapsed &&
                notice.Visibility==Visibility.Collapsed && FindAction<Button>(rows,"Обновить и перезапустить")!=null,"manual update after mute");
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
            ExpectWindow(menu.Items.Count==7 && (int)((ListBoxItem)menu.SelectedItem).Tag==UpdatesSection,"new version after mute");
            automaticUpdates=false;refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed &&
                FindAction<Button>((StackPanel)view.FindName("rows"),"Обновить и перезапустить")!=null,"disabled notifications, manual install");
            automaticUpdates=true;
            Updates.Remember(updateCache,Updates.Current);
            refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed && FindAction<Button>((StackPanel)view.FindName("rows"),"Проверить обновления")!=null,"installed version");
            var card=(Border)((StackPanel)view.FindName("rows")).Children[0];
            var glyph=(System.Windows.Shapes.Path)card.FindName("symbol");
            animate.IsChecked=true;
            SetStatus(card,"Ищем обновления…","ScreenPick",RefreshIcon,true);
            ExpectWindow(glyph.RenderTransform.HasAnimatedProperties==SystemParameters.ClientAreaAnimation,"system motion preference");
            refreshUpdates();
            ExpectWindow(!glyph.RenderTransform.HasAnimatedProperties,"stop spinner");
            animate.IsChecked=false;
            SetStatus(card,"Ищем обновления…","ScreenPick",RefreshIcon,true);
            ExpectWindow(!glyph.RenderTransform.HasAnimatedProperties,"motion disabled");
            RevealDesktop();LoadSettings();
            view=CreatePreferences();
            ExpectWindow(((ListBox)view.FindName("sections")).Items.Count==7 && !host.IsVisible,"intro retired");
            menu=(ListBox)view.FindName("sections");
            menu.SelectedIndex=1;
            var capture=FindAction<CheckBox>((StackPanel)view.FindName("rows"),"Снимать интерфейс ScreenPick");
            ExpectWindow(!captureInterface && capture.IsChecked==false,"interface capture defaults off");
            CheckSwitchLayout(view,capture);
            foreach(bool enabled in new[]{true,false}){
                capture.IsChecked=enabled;
                capture.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
                captureInterface=!enabled;
                LoadSettings();
                ExpectWindow(captureInterface==enabled,"interface capture preference "+enabled);
            }
            menu.SelectedIndex=2;
            var videoRows=(StackPanel)view.FindName("rows");
            var system=FindAction<CheckBox>(videoRows,"Звук компьютера");
            var mic=FindAction<CheckBox>(videoRows,"Микрофон");
            ExpectWindow(system!=null && mic!=null && system.IsChecked==false && mic.IsChecked==false,
                "audio is off by default");
            system.IsChecked=true;
            system.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(soundState.Text=="Звук компьютера" && !soundMic,"settings update only system audio on toolbar");
            mic.IsChecked=true;
            mic.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            ExpectWindow(soundState.Text=="Компьютер + микрофон","settings enable both sources");
            soundSystem=soundMic=false;
            LoadSettings();
            ExpectWindow(soundSystem && soundMic,"recording audio preferences persisted");
            ToggleSound(true);
            ExpectWindow(system.IsChecked==false && mic.IsChecked==true && soundState.Text=="Микрофон",
                "toolbar changes are reflected in settings");
            ToggleSound(false);
            LoadSettings();
            ExpectWindow(system.IsChecked==false && mic.IsChecked==false && !soundSystem && !soundMic &&
                soundState.Text=="Без звука","both sources stay off after reload");
            ClosePrefs();
            Console.WriteLine("PASS interface capture defaults off and persists both states");
            Console.WriteLine("PASS recording audio is off by default, shared with toolbar and persistent");
            Console.WriteLine("PASS compact and standard settings, update actions, badges, reminders, spinner, themed sidebar, project links, update return and intro lifetime");
        }finally{
            File.Delete(settingsFile);File.Delete(updateCache);Directory.Delete(Path.GetDirectoryName(settingsFile));
        }
    }
}
