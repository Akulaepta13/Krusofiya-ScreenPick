using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

sealed partial class Motion {
    CancellationTokenSource translationDownload;
    int packPercent;
    string packError;
    Action refreshPack;

    void OpenTranslationOptions(){OpenSection(3);}

    void TranslationOptions(Panel rows){
        var group=Group(rows,Ui.T("Перевод"));
        var package=new StackPanel();
        group.Children.Add(package);
        var action=new Button{VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(action,"TranslationPack");
        var caption=Pair(package,Ui.T("Русский ↔ Английский"),action,spacing:12);
        var note=Detail("");
        var progress=new ProgressBar{Minimum=0,Maximum=100,Height=4,Margin=new Thickness(0,8,0,2)};
        progress.SetResourceReference(Control.ForegroundProperty,"Accent");
        progress.SetResourceReference(Control.BackgroundProperty,"Rule");
        AutomationProperties.SetName(progress,Ui.T("Загрузка языков"));
        caption.Children.Add(note);
        caption.Children.Add(progress);
        bool bundled=translator!=null && translator.Folder!=TranslationFolder;
        var local=Switch(group,Ui.T("Переводить на этом ПК"),useGoogleTranslation!=true,enabled=>{
            useGoogleTranslation=!enabled;
            TranslationChanged();
        },privateMode?TranslationRestriction+Ui.T(" Пока действует ограничение, перевод выполняется на этом ПК."):
            Ui.T("Если выключить, текст получит Google. Ограничения в разделе «Приватность» действуют всегда."));
        Choice(group,Ui.T("Переводить на"),new[]{Ui.T("Русский"),Ui.T("Английский")},lang=="ru"?0:1,i=>lang=i==0?"ru":"en");
        var online=Switch(group,Ui.T("Разрешить перевод через Google"),useGoogleTranslation!=false,enabled=>{
            useGoogleTranslation=enabled;
            TranslationChanged();
        },privateMode?TranslationRestriction+Ui.T(" Этот выбор действует вне локального режима."):
            Ui.T("При онлайн-переводе распознанный текст получит Google. Ограничения в разделе «Приватность» действуют всегда."));
        refreshPack=delegate{
            bool installed=translator!=null;
            bool busy=translationDownload!=null;
            bool resume=!busy && !installed && TranslationPack.CanResume(TranslationFolder);
            bool cancelling=busy && translationDownload.IsCancellationRequested;
            local.IsChecked=useGoogleTranslation!=true;
            online.IsChecked=useGoogleTranslation!=false;
            local.Visibility=installed?Visibility.Visible:Visibility.Collapsed;
            online.Visibility=installed?Visibility.Collapsed:Visibility.Visible;
            local.IsEnabled=!busy;
            action.Visibility=bundled?Visibility.Collapsed:Visibility.Visible;
            action.IsEnabled=!cancelling;
            action.Content=busy?Ui.T("Отменить"):installed?Ui.T("Удалить"):resume?Ui.T("Продолжить загрузку"):
                packError!=null?Ui.T("Повторить"):Ui.T("Скачать и включить");
            AutomationProperties.SetName(action,action.Content+Ui.T(" · Русский ↔ Английский"));
            progress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            progress.Value=packPercent;
            note.Text=busy?(cancelling?Ui.T("Отменяем загрузку…"):packPercent==100?Ui.T("Проверяем перевод в обе стороны…"):
                Ui.T("Загрузка · ")+packPercent+" %"):resume?
                (packError==null?"":packError+" ")+Ui.T("Готовые файлы сохранились. Скачаем только недостающие."):
                packError??(installed?Ui.T("Языки установлены. Для перевода на ПК интернет не нужен."):
                TranslationPack.DownloadMB+Ui.T(" МБ для загрузки, около 600 МБ на диске. После установки перевод работает без интернета."));
            AutomationProperties.SetHelpText(action,note.Text);
        };
        action.Click+=delegate{
            if(translationDownload!=null){
                translationDownload.Cancel();
                refreshPack();
            }else if(translator==null)DownloadTranslation();
            else if(!bundled)RemoveTranslation();
        };
        refreshPack();
    }

    void TranslationChanged(){
        recentTranslations=null;
        RememberScreen(null);
        if(translationWork!=null || translateScreenRequested || translatedLines!=null)ClearSelection();
        UpdateTranslationHint();
        RefreshTranslationChoice();
    }

    void SetTranslationPack(LocalTranslator package){
        translator=package;
        if(package!=null){
            useGoogleTranslation=false;
            Persist();
        }
        TranslationChanged();
    }

    async void DownloadTranslation(){
        if(installingUpdate || translator!=null || translationDownload!=null)return;
        using(var work=new CancellationTokenSource()){
            translationDownload=work;
            packError=null;packPercent=0;
            var progress=new Progress<int>(value=>{
                if(work!=translationDownload)return;
                packPercent=value;
                if(refreshPack!=null)refreshPack();
            });
            if(refreshPack!=null)refreshPack();
            RefreshTranslationChoice();
            try{
                await Task.Run(()=>TranslationPack.Install(TranslationFolder,((IProgress<int>)progress).Report,work.Token));
                SetTranslationPack(new LocalTranslator(TranslationFolder));
            }catch(Exception ex){
                if(!work.IsCancellationRequested){
                    packError=ex is WebException?Ui.T("Загрузка прервалась. Проверьте подключение."):
                        ex is InvalidDataException?Ui.T("Один из файлов не прошёл проверку."):
                        ex is IOException || ex is UnauthorizedAccessException?Ui.T("Не удалось записать пакет. Проверьте свободное место и доступ к папке."):
                        Ui.T("Не удалось запустить перевод. Проверьте наличие Visual C++ Redistributable x64.");
                }
            }finally{
                translationDownload=null;
                RefreshTranslationChoice();
                if(refreshPack!=null)refreshPack();
            }
        }
    }

    void RemoveTranslation(){
        if(translationWork!=null || translateScreenRequested){
            MessageBox.Show(preferences,Ui.T("Сначала остановите перевод."),"ScreenPick");
            return;
        }
        if(MessageBox.Show(preferences,Ui.T("Удалить русский и английский языки с этого ПК? Их можно скачать снова."),
            "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        RemoveConfirmedTranslation();
    }

    void RemoveConfirmedTranslation(){
        // Without a pack, an unset preference would allow online translation on the next launch.
        if(useGoogleTranslation==null || saveFailed){
            if(useGoogleTranslation==null)useGoogleTranslation=false;
            Persist();
            if(saveFailed)return;
        }
        try{
            if(!translator.TryStopWorker())throw new IOException();
            TranslationPack.Remove(TranslationFolder);
            packError=null;
        }catch(IOException){packError=Ui.T("Файлы заняты. Попробуйте удалить пакет ещё раз.");}
        catch(UnauthorizedAccessException){packError=Ui.T("Нет доступа к папке перевода.");}
        if(!Directory.Exists(TranslationFolder))SetTranslationPack(null);
        if(refreshPack!=null)refreshPack();
    }
}
