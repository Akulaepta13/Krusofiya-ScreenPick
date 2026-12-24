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
    static Button FindAction(DependencyObject root,string text){
        var b=root as Button;
        if(b!=null && b.Content as string==text)return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var match=FindAction(VisualTreeHelper.GetChild(root,i),text);
            if(match!=null)return match;
        }
        return null;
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
            menu.SelectedIndex=7;
            ExpectWindow(FindAction(rows,"Попробовать жесты")!=null,"lessons");
            Updates.Remember(updateCache,new Version("99.0.1"));
            ShowUpdateBadge();
            ExpectWindow(updateBadge.Visibility==Visibility.Visible && dot.Visibility==Visibility.Visible &&
                notice.Visibility==Visibility.Visible,"notification in three places");
            notice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow(menu.SelectedIndex==UpdatesSection,"notice target");
            FindAction(rows,"Скрыть напоминание о 99.0.1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow(dot.Visibility==Visibility.Collapsed && updateBadge.Visibility==Visibility.Collapsed &&
                notice.Visibility==Visibility.Collapsed && FindAction(rows,"Обновить и перезапустить")!=null,"manual update after mute");
            FindAction(rows,"Вернуть напоминание о 99.0.1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ExpectWindow(dot.Visibility==Visibility.Visible,"restore");
            FindAction(rows,"Скрыть напоминание о 99.0.1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            view.Owner=host;view.ShowInTaskbar=false;
            Dismiss(false,true);
            ExpectWindow(preferences==view && view.Owner==null && view.ShowInTaskbar && !host.IsVisible,"unfreeze during download");
            RevealDesktop();
            ExpectWindow(preferences==null && !closed,"dismiss before external window, keep session alive");
            LoadSettings();
            ExpectWindow(guideVisits==1 && skippedVersion=="99.0.1","saved preferences");
            Updates.Remember(updateCache,new Version("99.0.2"));
            view=CreatePreferences();
            ExpectWindow(((ListBox)view.FindName("sections")).SelectedIndex==UpdatesSection && guideVisits==2,"new version after mute");
            automaticUpdates=false;refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed &&
                FindAction((StackPanel)view.FindName("rows"),"Обновить и перезапустить")!=null,"disabled notifications, manual install");
            automaticUpdates=true;
            Updates.Remember(updateCache,Updates.Current);
            refreshUpdates();
            ExpectWindow(updateBadge.Visibility==Visibility.Collapsed && FindAction((StackPanel)view.FindName("rows"),"Проверить")!=null,"installed version");
            RevealDesktop();LoadSettings();
            view=CreatePreferences();
            ExpectWindow(((ListBox)view.FindName("sections")).Items.Count==7 && !host.IsVisible,"intro retired");
            ClosePrefs();
            Console.WriteLine("PASS update window, badges, reminders, new version, installed version and intro lifetime");
        }finally{
            File.Delete(settingsFile);File.Delete(updateCache);Directory.Delete(Path.GetDirectoryName(settingsFile));
        }
    }
}
