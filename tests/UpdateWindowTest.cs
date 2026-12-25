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
    static void CheckUpdateLayout(Window view,bool compact){
        var root=(FrameworkElement)view.Content;
        var size=compact?new Size(view.MinWidth,view.MinHeight):new Size(936,680);
        root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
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
            var view=CreatePreferences();
            var menu=(ListBox)view.FindName("sections");
            var notice=(Button)view.FindName("updateNotice");
            var dot=(FrameworkElement)view.FindName("updateDot");
            var rows=(StackPanel)view.FindName("rows");
            ExpectWindow(menu.Items.Count==8 && view.FindName("quit")==null && notice.Visibility==Visibility.Collapsed,"clean first visit");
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
            ClosePrefs();
            Console.WriteLine("PASS compact and standard settings, update actions, badges, reminders, spinner, installed version and intro lifetime");
        }finally{
            File.Delete(settingsFile);File.Delete(updateCache);Directory.Delete(Path.GetDirectoryName(settingsFile));
        }
    }
}
