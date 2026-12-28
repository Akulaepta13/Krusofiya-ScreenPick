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
        var group=Group(rows,"Перевод");
        var package=new StackPanel();
        group.Children.Add(package);
        var action=new Button{VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetAutomationId(action,"TranslationPack");
        var caption=Pair(package,"Русский ↔ Английский",action,spacing:12);
        var note=Detail("");
        var progress=new ProgressBar{Minimum=0,Maximum=100,Height=4,Margin=new Thickness(0,8,0,2)};
        progress.SetResourceReference(Control.ForegroundProperty,"Accent");
        progress.SetResourceReference(Control.BackgroundProperty,"Rule");
        AutomationProperties.SetName(progress,"Загрузка языков");
        caption.Children.Add(note);
        caption.Children.Add(progress);
        bool bundled=translator!=null && translator.Folder!=TranslationFolder;
        var local=Switch(group,"Переводить на этом ПК",useGoogleTranslation!=true,enabled=>{
            useGoogleTranslation=!enabled;
            if(translationWork!=null || translateScreenRequested)ClearSelection();
            UpdateTranslationHint();
            RefreshTranslationChoice();
        },"Если выключить, текст получит Google. Ограничения в разделе «Приватность» действуют всегда.");
        Choice(group,"Переводить на",new[]{"Русский","Английский"},lang=="ru"?0:1,i=>lang=i==0?"ru":"en");
        var online=Switch(group,"Разрешить перевод через Google",false,enabled=>{
            useGoogleTranslation=enabled;
            UpdateTranslationHint();
            RefreshTranslationChoice();
        },"Языки не установлены. При онлайн-переводе распознанный текст получит Google.");
        bool wasInstalled=translator!=null;
        refreshPack=delegate{
            bool installed=translator!=null;
            bool busy=translationDownload!=null;
            bool cancelling=busy && translationDownload.IsCancellationRequested;
            if(installed!=wasInstalled){
                local.IsChecked=useGoogleTranslation!=true;
                wasInstalled=installed;
            }
            local.Visibility=installed?Visibility.Visible:Visibility.Collapsed;
            online.Visibility=!installed && useGoogleTranslation==false && !privateMode?Visibility.Visible:Visibility.Collapsed;
            local.IsEnabled=!busy;
            online.IsEnabled=!busy;
            action.Visibility=bundled?Visibility.Collapsed:Visibility.Visible;
            action.IsEnabled=!cancelling;
            action.Content=busy?"Отменить":installed?"Удалить":packError!=null?"Повторить":"Скачать и включить";
            AutomationProperties.SetName(action,action.Content+" · Русский ↔ Английский");
            progress.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
            progress.Value=packPercent;
            note.Text=busy?(cancelling?"Отменяем загрузку…":packPercent==100?"Проверяем перевод в обе стороны…":
                "Загрузка · "+packPercent+" %"):packError??(installed?"Языки установлены. Для перевода на ПК интернет не нужен.":
                TranslationPack.DownloadMB+" МБ для загрузки, около 600 МБ на диске. Текст останется на этом ПК.");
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
        if(translationWork!=null || translateScreenRequested || translatedLines!=null)ClearSelection();
        UpdateTranslationHint();
        RefreshTranslationChoice();
        Persist();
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
                translator=new LocalTranslator(TranslationFolder);
                useGoogleTranslation=false;
                TranslationChanged();
            }catch(Exception ex){
                if(!work.IsCancellationRequested){
                    packError=ex is WebException?"Не удалось скачать языки. Проверьте подключение и повторите загрузку.":
                        ex is InvalidDataException?"Файл не прошёл проверку. Попробуйте скачать пакет ещё раз.":
                        ex is IOException || ex is UnauthorizedAccessException?"Не удалось записать пакет. Проверьте свободное место и доступ к папке.":
                        "Не удалось запустить перевод. Проверьте наличие Visual C++ Redistributable x64.";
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
            MessageBox.Show(preferences,"Сначала остановите перевод.","ScreenPick");
            return;
        }
        if(MessageBox.Show(preferences,"Удалить русский и английский языки с этого ПК? Их можно скачать снова.",
            "ScreenPick",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{
            if(!translator.TryStopWorker())throw new IOException();
            TranslationPack.Remove(TranslationFolder);
            packError=null;
        }catch(IOException){packError="Файлы заняты. Попробуйте удалить пакет ещё раз.";}
        catch(UnauthorizedAccessException){packError="Нет доступа к папке перевода.";}
        if(!Directory.Exists(TranslationFolder)){
            translator=null;
            TranslationChanged();
        }
        if(refreshPack!=null)refreshPack();
    }
}
