using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
            notice.Visibility=dot.Visibility=visibility;
            ((TextBlock)preferences.FindName("noticeVersion")).Text=show?"ScreenPick "+available:"";
            AutomationProperties.SetName(notice,show?"Доступно обновление ScreenPick до "+available:"");
            AutomationProperties.SetName((ListBoxItem)preferences.FindName("updatesItem"),show?"Обновления, доступна версия "+available:"Обновления");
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
        string title=show?"Настройки · Доступна версия "+available:"Настройки";
        button.ToolTip=title;
        AutomationProperties.SetName(button,title);
    }

    void UpdateOptions(StackPanel rows){
        bool installed=InstalledCopy;
        Version offer=installed?Updates.Pending(updateCache):null;
        var card=FeatureCard(rows,false);
        var primary=(Button)card.FindName("primary");
        var link=(Button)card.FindName("secondary");
        SetAction(link,"Что нового",OutIcon);
        link.ToolTip="Открыть описание выпуска на GitHub";
        CheckBox reminders=null;
        StackPanel options=null;
        if(installed){
            options=Group(rows,null);
            Switch(options,"Проверять обновления раз в сутки",automaticUpdates,value=>{
                automaticUpdates=value;
                if(refreshUpdates!=null)refreshUpdates();
            },"Скачивание и установка только по вашему запросу.");
            reminders=Switch(options,"Напоминать об этой версии",false,value=>{
                if(offer==null)return;
                skippedVersion=value?null:offer.ToString();
                ShowUpdateBadge();
            },"Показывать точку на шестерёнке и номер версии в настройках.");
        }else{
            var note=Detail("Для обновления скачайте ZIP со страницы выпуска и распакуйте его в новую папку.");
            note.Margin=new Thickness(5,0,8,0);
            rows.Children.Add(note);
        }
        string current="ScreenPick "+Updates.Current;
        Action refresh=delegate{
            if(offer==null){
                SetAction(primary,"Проверить обновления",RefreshIcon);
                var time=installed?Updates.CacheTime(updateCache).ToLocalTime():DateTime.MinValue;
                string last=time.Date==DateTime.Today?"сегодня в "+time.ToString("HH:mm"):time.ToString("dd.MM.yyyy в HH:mm");
                if(time>DateTime.Now.AddDays(-1) && time<=DateTime.Now)
                    SetStatus(card,"Всё актуально",current+"  ·  Проверено "+last,CheckIcon);
                else SetStatus(card,current,!installed?"Переносная версия":time.Year>2000?"Последняя проверка "+last:"Обновления ещё не проверялись.",RefreshIcon);
            }else{
                SetAction(primary,installed?"Обновить и перезапустить":"Открыть выпуск",installed?DownloadIcon:OutIcon);
                SetStatus(card,"Доступна версия "+offer,installed?"Установлена версия "+Updates.Current+"  ·  Настройки сохранятся.":current+"  ·  Доступен новый ZIP",DownloadIcon);
            }
            link.Visibility=installed || offer==null?Visibility.Visible:Visibility.Collapsed;
            if(installed){
                var visible=automaticUpdates && offer!=null?Visibility.Visible:Visibility.Collapsed;
                reminders.Visibility=visible;
                reminders.IsChecked=offer!=null && skippedVersion!=offer.ToString();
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
        primary.Click+=async delegate{
            if(applyingUpdate)return;
            var selected=offer;
            if(selected!=null && !installed){open();return;}
            const string busy="Завершите запись, сохранение или редактирование и повторите попытку.";
            if(selected!=null && BusyForUpdate()){SetStatus(card,"Обновление отложено",busy,WarnIcon);return;}
            applyingUpdate=true;
            installingUpdate=selected!=null;
            primary.IsEnabled=link.IsEnabled=false;
            if(options!=null)options.IsEnabled=false;
            var sections=(ListBox)preferences.FindName("sections");
            sections.IsEnabled=false;
            try{
                if(installingUpdate && host.IsVisible){Dismiss(false,true);FlushDesktop();}
                SetStatus(card,"Ищем обновления…",current,RefreshIcon,true);
                var file=await Task.Run(()=>Updates.LatestPackage());
                if(installed)Updates.Remember(updateCache,file.Version);
                offer=file.Version>Updates.Current?file.Version:null;
                refresh();
                if(offer==null)SetStatus(card,"Всё актуально",current+"  ·  Проверено сегодня в "+DateTime.Now.ToString("HH:mm"),CheckIcon);
                if(selected==null || selected!=offer){
                    if(selected!=null && offer!=null)SetStatus(card,"Доступна версия "+offer,"Выпуск изменился. Подтвердите установку новой версии.",DownloadIcon);
                    if(!primary.IsVisible && refreshUpdates!=null)refreshUpdates();
                    return;
                }
                SetStatus(card,"Скачиваем "+selected+"…","Перед установкой проверим файл.",RefreshIcon,true);
                string dir=Path.Combine(Path.GetDirectoryName(settingsFile),"Updates");
                var path=await Updates.DownloadAsync(file,dir);
                if(!DefaultCapture.Installed())throw new InvalidOperationException();
                if(BusyForUpdate()){
                    SetStatus(card,"Обновление отложено",busy,WarnIcon);
                    if(!primary.IsVisible)Shots.Status("Обновление отложено",busy);
                    return;
                }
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
                    SetStatus(card,installingUpdate?"Не удалось обновить":"Не удалось проверить",reason,WarnIcon);
                    if(!installingUpdate)SetAction(primary,"Повторить проверку",RefreshIcon);
                }else if(installingUpdate)Shots.Status("Осталась версия "+Updates.Current,reason);
            }finally{
                applyingUpdate=installingUpdate=false;
                primary.IsEnabled=link.IsEnabled=sections.IsEnabled=true;
                if(options!=null)options.IsEnabled=true;
            }
        };
    }

    void RevealDesktop(){
        if(host.IsVisible)Dismiss(false);else ClosePrefs();
        FlushDesktop();
    }
}
