using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path=System.IO.Path;

sealed partial class Motion {
    bool automaticUpdates=true;
    bool? registered;
    bool InstalledCopy {
        get{
            if(!registered.HasValue)registered=DefaultCapture.Installed();
            return registered.Value;
        }
    }
    bool applyingUpdate,installingUpdate;
    DateTime updateStamp;
    Action refreshUpdates;
    Ellipse updateBadge;
    string skippedVersion;

    bool BusyForUpdate(){
        return Recording || Shots.Busy || Application.Current.Windows.Cast<Window>().Any(w=>w.IsVisible && w.FindName("stage")!=null);
    }
    void PollUpdateCache(){
        if(applyingUpdate || !automaticUpdates || (!host.IsVisible && !PrefsOpen))return;
        if(updateStamp==Updates.CacheTime(updateCache))return;
        if(refreshUpdates!=null)refreshUpdates();else ShowUpdateBadge();
    }
    void ShowUpdateBadge(){
        updateStamp=Updates.CacheTime(updateCache);
        Version available=automaticUpdates && File.Exists(updateCache)?Updates.Pending(updateCache):null;
        SetUpdateIndicators(available!=null && available.ToString()!=skippedVersion && InstalledCopy?available:null);
    }
    void SetUpdateIndicators(Version available){
        bool show=available!=null;
        var visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(preferences!=null){
            var notice=(Button)preferences.FindName("updateNotice");
            var dot=(Ellipse)preferences.FindName("updateDot");
            var menu=(ListBox)preferences.FindName("sections");
            notice.Visibility=dot.Visibility=visibility;
            ((TextBlock)preferences.FindName("noticeVersion")).Text=show?"ScreenPick "+available:"";
            AutomationProperties.SetName(notice,show?"Доступно обновление ScreenPick до "+available:"");
            AutomationProperties.SetName((ListBoxItem)menu.Items[UpdatesSection],show?"Обновления, доступна версия "+available:"Обновления");
        }
        if(!show && updateBadge==null)return;
        var button=Btn("settings");
        if(updateBadge==null){
            var icon=(Canvas)((Viewbox)button.Content).Child;
            updateBadge=new Ellipse{Width=9,Height=9,StrokeThickness=1.5,IsHitTestVisible=false};
            updateBadge.SetResourceReference(Shape.StrokeProperty,"Panel");
            updateBadge.SetResourceReference(Shape.FillProperty,"Selected");
            Canvas.SetLeft(updateBadge,16);Canvas.SetTop(updateBadge,-2);
            icon.Children.Add(updateBadge);
        }
        updateBadge.Visibility=visibility;
        string title=show?"Обновить ScreenPick до "+available:"Настройки";
        button.ToolTip=title;
        AutomationProperties.SetName(button,title);
    }

    void UpdateOptions(StackPanel rows){
        bool installed=InstalledCopy;
        Version offer=installed?Updates.Pending(updateCache):null;
        var group=Group(rows,"Krusofiya ScreenPick  "+Updates.Current);
        var block=Caption("ScreenPick","Проверка версии");
        var headline=(TextBlock)block.Children[0];
        headline.FontSize=17;headline.FontWeight=FontWeights.SemiBold;
        var detail=(TextBlock)block.Children[1];
        var primary=new Button{MinWidth=122,VerticalAlignment=VerticalAlignment.Center};
        primary.SetResourceReference(Control.BackgroundProperty,"Accent");
        primary.SetResourceReference(Control.ForegroundProperty,"OnAccent");
        var row=new DockPanel{Margin=new Thickness(6,19,6,19)};
        primary.Margin=new Thickness(12,0,0,0);
        DockPanel.SetDock(primary,Dock.Right);
        row.Children.Add(primary);row.Children.Add(block);Row(group,row);
        var link=new Button{Content="Что нового",Background=Brushes.Transparent};
        var skip=new Button{Background=Brushes.Transparent};
        var links=new WrapPanel{Margin=new Thickness(0,5,0,5),Children={link,skip}};
        Row(group,links);
        if(installed){
            var options=Group(rows,"Фоновая проверка");
            Switch(options,"Проверять обновления автоматически",automaticUpdates,value=>{
                automaticUpdates=value;
                if(refreshUpdates!=null)refreshUpdates();
            },"При запуске и во время работы, раз в сутки. Точка на значке настроек означает, что доступна новая версия.");
            var info=Detail("Скачивание и перезапуск — только по вашему нажатию. Во время записи, сохранения и редактирования установка недоступна.");
            info.Margin=new Thickness(5,0,8,0);
            rows.Children.Add(info);
        }else{
            var note=Detail("Переносная версия не меняет установленную копию. Откройте релиз на GitHub и распакуйте новый ZIP в отдельную папку.");
            note.Margin=new Thickness(5,0,8,0);
            rows.Children.Add(note);
        }
        Action refresh=delegate{
            primary.Content=offer==null?"Проверить":installed?"Обновить и перезапустить":"Открыть релиз";
            bool hidden=offer!=null && skippedVersion==offer.ToString();
            skip.Visibility=installed && automaticUpdates && offer!=null?Visibility.Visible:Visibility.Collapsed;
            skip.Content=(hidden?"Вернуть напоминание о ":"Скрыть напоминание о ")+offer;
            skip.ToolTip="Другие версии по-прежнему будут появляться в настройках.";
            headline.Text=offer!=null?"Доступна версия "+offer:"Проверить обновления";
            detail.Text=offer==null?"Стабильные выпуски на GitHub.":installed?"Настройки и сочетания клавиш сохранятся.":"Доступен новый ZIP.";
            if(hidden && automaticUpdates)detail.Text="Напоминание скрыто до следующей версии. Установить можно сейчас.";
            if(offer==null && File.Exists(updateCache) && installed){
                var time=Updates.CacheTime(updateCache).ToLocalTime();
                detail.Text="Последняя проверка  ·  "+time.ToString("dd.MM.yyyy, HH:mm");
                if(time>DateTime.Now.AddDays(-1))headline.Text="Установлена актуальная версия";
            }
            ShowUpdateBadge();
        };
        refreshUpdates=delegate{
            if(installed)offer=Updates.Pending(updateCache);
            refresh();
        };
        refresh();
        Action open=delegate{
            string page=Updates.Repository+"/releases/tag/v"+(offer??Updates.Current);
            link.IsEnabled=false;
            RevealDesktop();
            try{Process.Start(new ProcessStartInfo(page){UseShellExecute=true});}
            catch(System.ComponentModel.Win32Exception){Shots.Status("ScreenPick","Не удалось открыть страницу GitHub.");}
        };
        link.Click+=delegate{open();};
        skip.Click+=delegate{
            if(offer==null)return;
            skippedVersion=skippedVersion==offer.ToString()?null:offer.ToString();
            Persist();refresh();
        };
        primary.Click+=async delegate{
            if(applyingUpdate){detail.Text="Дождитесь завершения предыдущей проверки.";return;}
            var selected=offer;
            if(selected!=null && !installed){open();return;}
            const string busy="Завершите запись, сохранение или редактирование и повторите попытку.";
            if(selected!=null && BusyForUpdate()){detail.Text=busy;return;}
            applyingUpdate=true;
            installingUpdate=selected!=null;
            primary.IsEnabled=links.IsEnabled=false;
            try{
                if(installingUpdate && host.IsVisible){Dismiss(false,true);FlushDesktop();}
                headline.Text="Проверяем GitHub…";
                detail.Text="Сверяем номер выпуска.";
                var file=await Task.Run(()=>Updates.LatestPackage());
                if(installed)Updates.Remember(updateCache,file.Version);
                offer=file.Version>Updates.Current?file.Version:null;
                refresh();
                if(offer==null)headline.Text="Установлена актуальная версия";
                if(selected==null || selected!=offer){
                    if(selected!=null && offer!=null)detail.Text="Вышла новая версия. Подтвердите её установку.";
                    if(!primary.IsVisible && refreshUpdates!=null)refreshUpdates();
                    return;
                }
                headline.Text="Скачиваем "+selected+"…";
                detail.Text="Проверим размер файла, SHA-256 и версию.";
                string dir=Path.Combine(Path.GetDirectoryName(settingsFile),"Updates");
                var path=await Updates.DownloadAsync(file,dir);
                if(!DefaultCapture.Installed())throw new InvalidOperationException();
                if(BusyForUpdate()){Shots.Status("Обновление отложено",busy);return;}
                RevealDesktop();
                string token=Guid.NewGuid().ToString("N");
                using(var setup=Updates.Launch(path,file,token)){
                    if(!await Updates.WaitForReadyAsync(setup,token))throw new InvalidOperationException();
                    if(BusyForUpdate()){Shots.Status("Обновление отложено",busy);return;}
                    Quit();
                }
            }catch(Exception error){
                var reason=error is InvalidDataException?"Не удалось проверить файл выпуска.":
                    error is System.Net.WebException?"GitHub недоступен. Повторите попытку.":
                    error is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)error).NativeErrorCode==1223?
                    "Установка отменена в Windows.":"Не удалось запустить обновление.";
                if(primary.IsVisible){
                    refresh();
                    headline.Text="Обновление не выполнено";
                    detail.Text=reason;
                }else if(installingUpdate)Shots.Status("Осталась версия "+Updates.Current,reason);
            }finally{
                applyingUpdate=installingUpdate=false;
                primary.IsEnabled=links.IsEnabled=true;
            }
        };
    }

    void RevealDesktop(){
        if(host.IsVisible)Dismiss(false);else ClosePrefs();
        FlushDesktop();
    }
}
