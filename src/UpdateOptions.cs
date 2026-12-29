using System;
using ScreenPick;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    Func<Task<Updates.Package>> requestRelease=()=>Task.Run(()=>Updates.LatestPackage());
    Task<Updates.Package> checkingRelease;
    Ellipse updateBadge;
    string skippedVersion;

    static bool EditorVisible(){
        return Application.Current!=null && Application.Current.Windows.Cast<Window>().Any(w=>w.IsVisible && w.FindName("stage")!=null);
    }
    bool BusyForUpdate(){return Recording || Shots.Working || EditorVisible();}
    void PollUpdateCache(){
        if(applyingUpdate || !automaticUpdates || (!host.IsVisible && !PrefsOpen))return;
        if(updateStamp==Updates.CacheTime(updateCache))return;
        if(refreshUpdates!=null)refreshUpdates();else ShowUpdateBadge();
    }
    void ShowUpdateBadge(){
        ShowUpdateBadge(automaticUpdates && File.Exists(updateCache)?Updates.Pending(updateCache):null);
    }
    void ShowUpdateBadge(Version available){
        updateStamp=Updates.CacheTime(updateCache);
        SetUpdateIndicators(automaticUpdates && available!=null && available.ToString()!=skippedVersion && InstalledCopy?available:null);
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

    void OpenExternal(string address){
        RevealDesktop();
        try{Process.Start(new ProcessStartInfo(address){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception){Shots.Status("ScreenPick","Не удалось открыть ссылку в браузере.");}
    }
    void ProjectLink(Button button,string address){
        var icon=(FrameworkElement)button.Content;
        var name=AutomationProperties.GetName(button);
        button.Content=null;
        var lines=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(14,0,0,0)};
        var title=new TextBlock{Text=name,FontSize=16,FontWeight=FontWeights.SemiBold};
        var arrow=Tabler.Symbol(Tabler.ArrowUpRight,10);
        arrow.Margin=new Thickness(8,2,0,0);
        arrow.SetResourceReference(Shape.StrokeProperty,"Muted");
        lines.Children.Add(new StackPanel{Orientation=Orientation.Horizontal,Children={title,arrow}});
        lines.Children.Add(Detail((string)button.Tag));
        button.Content=new StackPanel{Orientation=Orientation.Horizontal,Children={icon,lines}};
        button.ToolTip=address;
        AutomationProperties.SetHelpText(button,button.Tag+". Открыть "+address+" в браузере");
        button.Click+=delegate{OpenExternal(address);};
    }
    void UpdateOptions(StackPanel rows,bool updated){
        bool installed=InstalledCopy;
        Version offer=installed?Updates.Pending(updateCache):null;
        var card=FeatureCard(rows,false);
        bool success=updated && installed && offer==null;
        var primary=(Button)card.FindName(success?"secondary":"primary");
        var link=(Button)card.FindName(success?"primary":"secondary");
        SetAction(link,"Что нового",Tabler.OpenNewWindow);
        link.ToolTip="Посмотреть изменения на GitHub";
        CheckBox reminders=null;
        Action refreshReminders=delegate{
            if(reminders!=null){
                reminders.Visibility=automaticUpdates && offer!=null?Visibility.Visible:Visibility.Collapsed;
                reminders.IsChecked=offer!=null && skippedVersion!=offer.ToString();
            }
            // A successful check can be newer than a read-only or locked cache.
            ShowUpdateBadge(offer);
        };
        StackPanel options=null;
        if(installed){
            options=Group(rows,null);
            Switch(options,"Проверять обновления раз в сутки",automaticUpdates,value=>{
                automaticUpdates=value;
                refreshReminders();
            },"При открытии этого раздела ScreenPick всегда проверяет версию.");
            reminders=Switch(options,"Напоминать об этой версии",false,value=>{
                if(offer==null)return;
                skippedVersion=value?null:offer.ToString();
                ShowUpdateBadge(offer);
            },"Если отключить, уведомление появится со следующей версией.");
        }else{
            var note=Detail("Скачайте ZIP с GitHub и распакуйте его в новую папку.");
            note.Margin=new Thickness(5,0,8,0);
            rows.Children.Add(note);
        }
        Grid projects=null;
        if(!updated){
            var heading=new TextBlock{Text="Ещё от Krusofiya",FontSize=14,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,21,0,8)};
            heading.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            rows.Children.Add(heading);
            projects=(Grid)((DataTemplate)preferences.Resources["Projects"]).LoadContent();
            using(var stream=typeof(Motion).Assembly.GetManifestResourceStream("Happ.png")){
                var icon=BitmapFrame.Create(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                ((Border)projects.FindName("happ")).Background=new ImageBrush(icon);
            }
            ProjectLink((Button)projects.FindName("vpn"),"https://krusofiya.fun/");
            ProjectLink((Button)projects.FindName("day"),"https://daybyday.krusofiya.fun/");
            rows.Children.Add(projects);
        }
        string current="ScreenPick "+Updates.Current;
        Action refresh=delegate{
            if(offer==null){
                SetAction(primary,"Проверить обновления",Tabler.Refresh);
                var time=installed?Updates.CacheTime(updateCache).ToLocalTime():DateTime.MinValue;
                string last=time.Date==DateTime.Today?"сегодня в "+time.ToString("HH:mm"):time.ToString("dd.MM.yyyy в HH:mm");
                if(success)SetStatus(card,"Версия "+Updates.Current+" установлена","Настройки и сочетания клавиш сохранены.",Tabler.CheckCircle);
                else if(time>DateTime.Now.AddDays(-1) && time<=DateTime.Now)
                    SetStatus(card,"Всё актуально",current+"  ·  Проверено "+last,Tabler.CheckCircle);
                else SetStatus(card,current,!installed?"Переносная версия":time.Year>2000?"Последняя проверка "+last:"Обновления ещё не проверялись.",Tabler.Refresh);
            }else{
                SetAction(primary,installed?"Обновить и перезапустить":"Открыть на GitHub",installed?Tabler.Download:Tabler.OpenNewWindow);
                SetStatus(card,"Доступна версия "+offer,installed?"Сейчас установлена версия "+Updates.Current+". Настройки сохранятся.":current+"  ·  Доступен новый ZIP",Tabler.Download);
            }
            link.Visibility=installed || offer==null?Visibility.Visible:Visibility.Collapsed;
            refreshReminders();
        };
        Action reload=delegate{
            if(installed)offer=Updates.Pending(updateCache);
            if(primary.IsEnabled)refresh();
        };
        refreshUpdates=reload;
        refresh();
        if(success && animate.IsChecked==true && SystemParameters.ClientAreaAnimation){
            var check=(Viewbox)card.FindName("symbolBox");
            check.Opacity=.5;
            preferences.ContentRendered+=delegate{Fade(check,.5,1,190);};
        }
        Action open=delegate{
            string page=Updates.Repository+"/releases/tag/v"+(offer??Updates.Current);
            link.IsEnabled=false;
            OpenExternal(page);
        };
        link.Click+=delegate{open();};
        // Only an explicit click on an offered version may start a download.
        Action<Version> run=async selected=>{
            if(applyingUpdate || !primary.IsEnabled || refreshUpdates!=reload)return;
            if(selected!=null && !installed){open();return;}
            if(selected!=null && translationDownload!=null){
                SetStatus(card,"Обновление отложено","Дождитесь загрузки языков в разделе «Поиск и перевод».",Tabler.WarningCircle);
                return;
            }
            const string busy="Остановите запись или дождитесь сохранения снимка и закройте редактор.";
            if(selected!=null && BusyForUpdate()){SetStatus(card,"Обновление отложено",busy,Tabler.WarningCircle);return;}
            bool install=selected!=null;
            primary.IsEnabled=link.IsEnabled=false;
            var sections=(ListBox)preferences.FindName("sections");
            if(install){
                applyingUpdate=installingUpdate=true;
                if(options!=null)options.IsEnabled=false;
                if(projects!=null)projects.IsEnabled=false;
                sections.IsEnabled=false;
            }
            try{
                if(install && host.IsVisible){Dismiss(false,true);FlushDesktop();}
                if(!success)SetStatus(card,"Ищем обновления…",current,Tabler.Refresh,true);
                // Rapid navigation can share an in-flight check. Never reuse it to install.
                if(!install && (checkingRelease==null || checkingRelease.IsCompleted))checkingRelease=requestRelease();
                var file=await (install?requestRelease():checkingRelease);
                if(!install && refreshUpdates!=reload)return;
                if(installed)Updates.Remember(updateCache,file.Version);
                offer=file.Version>Updates.Current?file.Version:null;
                if(offer!=null)success=false;
                refresh();
                if(offer==null && !success)SetStatus(card,"Всё актуально",current+"  ·  Проверено сегодня в "+DateTime.Now.ToString("HH:mm"),Tabler.CheckCircle);
                if(!install)return;
                if(selected!=offer){
                    if(offer!=null)SetStatus(card,"Доступна версия "+offer,"Вышла новая версия. Нажмите «Обновить и перезапустить», чтобы установить её.",Tabler.Download);
                    if(!primary.IsVisible && refreshUpdates!=null)refreshUpdates();
                    return;
                }
                SetStatus(card,"Скачиваем "+selected+"…","После установки ScreenPick откроется снова.",Tabler.Refresh,true);
                string dir=Path.Combine(Path.GetDirectoryName(settingsFile),"Updates");
                var path=await Updates.DownloadAsync(file,dir);
                if(!DefaultCapture.Installed())throw new InvalidOperationException();
                if(BusyForUpdate()){
                    SetStatus(card,"Обновление отложено",busy,Tabler.WarningCircle);
                    if(!primary.IsVisible)Shots.Status("Обновление отложено",busy);
                    return;
                }
                if(!Shots.ConfirmExit(preferences) || BusyForUpdate()){
                    SetStatus(card,"Обновление отложено","Восстановление снимков доступно в разделе «Снимки».",Tabler.WarningCircle);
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
                if(!install && refreshUpdates!=reload)return;
                var reason=error is InvalidDataException?"Файл обновления не прошёл проверку. Скачайте его ещё раз.":
                    error is System.Net.WebException?"Не удалось связаться с GitHub. Повторите попытку позже.":
                    error is System.ComponentModel.Win32Exception && ((System.ComponentModel.Win32Exception)error).NativeErrorCode==1223?
                    "Установка отменена.":"Попробуйте ещё раз или скачайте установщик с GitHub.";
                if(!install || primary.IsVisible){
                    if(!install)offer=null;
                    refresh();
                    if(success)SetStatus(card,"Версия "+Updates.Current+" установлена","Не удалось проверить наличие новых версий.",Tabler.CheckCircle);
                    else SetStatus(card,install?"Не удалось обновить ScreenPick":"Не удалось проверить обновления",reason,Tabler.WarningCircle);
                    if(!install)SetAction(primary,"Повторить проверку",Tabler.Refresh);
                }else Shots.Status("Осталась версия "+Updates.Current,reason);
            }finally{
                primary.IsEnabled=link.IsEnabled=true;
                if(install){
                    applyingUpdate=installingUpdate=false;
                    sections.IsEnabled=true;
                    if(options!=null)options.IsEnabled=true;
                    if(projects!=null)projects.IsEnabled=true;
                }
            }
        };
        primary.Click+=delegate{success=false;run(offer);};
        card.Loaded+=delegate{run(null);};
    }

    void RevealDesktop(){
        if(host.IsVisible)Dismiss(false);else ClosePrefs();
        FlushDesktop();
    }
}
