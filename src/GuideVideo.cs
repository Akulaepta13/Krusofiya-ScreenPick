using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPick;

internal sealed partial class GuideLesson {
    Rect VideoFrame {get{return Rect.Inflate(new Rect(scene.RenderSize),-1,-1);}}
    readonly Stopwatch videoElapsed=new Stopwatch();
    DispatcherTimer videoTimer;
    TextBlock videoTime;
    Rect videoArea;
    bool videoSystem,videoMic,videoLive;

    bool VideoBusy {get{return videoTimer!=null;}}

    void StopVideoLesson(){
        if(videoTimer!=null){
            videoTimer.Stop();
            videoTimer.Tick-=VideoTick;
            videoTimer=null;
        }
        videoElapsed.Reset();
        videoTime=null;
        videoArea=Rect.Empty;
        videoLive=videoSystem=videoMic=false;
    }

    void VideoLesson(){
        Begin("video");
        VideoOptions(0);
    }

    void VideoOptions(int focus){
        panel.Children.Clear();
        Say(Ui.T("Запишите фрагмент"),Ui.T("Выберите звук и выделите область мышью."));
        var computer=Act(Ui.T("Звук компьютера"),videoSystem?Tabler.Volume:Tabler.VolumeOff,
            delegate{videoSystem=!videoSystem;VideoOptions(1);},videoSystem);
        var mic=Act(Ui.T("Микрофон"),videoMic?Tabler.Microphone:Tabler.MicrophoneOff,
            delegate{videoMic=!videoMic;VideoOptions(2);},videoMic);
        AutomationProperties.SetName(computer,Ui.T("Звук компьютера")+", "+(videoSystem?Ui.T("включён"):Ui.T("выключен")));
        AutomationProperties.SetName(mic,Ui.T("Микрофон")+", "+(videoMic?Ui.T("включён"):Ui.T("выключен")));
        computer.ToolTip=Ui.T("Весь звук с основного устройства вывода Windows, включая другие приложения.");
        mic.ToolTip=Ui.T("Микрофон по умолчанию");
        Actions(computer,mic);
        panel.Children.Add(new Border{Height=1,Background=Paint("Rule"),Margin=new Thickness(0,14,0,8)});
        Actions(Act(Ui.T("Записать гору"),Tabler.Capture,delegate{VideoRegion(peak);},true),
                Act(Ui.T("Записать весь экран"),Tabler.Computer,delegate{VideoRegion(VideoFrame);}));
        Hint(Ui.T("После выбора области начнётся отсчёт. У вас будет три секунды на отмену."));
        if(focus!=0)(focus==1?computer:mic).Focus();
    }

    void VideoRegion(Rect r){
        if(VideoBusy || tab!="video")return;
        if(r.Width<16 || r.Height<16){Toast(Ui.T("Выделите область не меньше 16 × 16 пикселей."));return;}
        videoArea=r;
        videoTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        videoTimer.Tick+=VideoTick;
        VideoStatus(true);
        videoElapsed.Restart();
        videoTimer.Start();
    }

    void VideoStatus(bool focus){
        overlay.Children.Clear();
        panel.Children.Clear();
        Mark(videoArea);
        if(videoLive)Say(Ui.T("Учебная запись"),Ui.T("Нажмите «Остановить» у таймера.\nСтандартное сочетание для записи — Win + Shift + R."));
        else Say(Ui.T("Обратный отсчёт"),Ui.T("У вас есть три секунды, чтобы отменить старт и изменить область или звук."));
        string area=videoArea==VideoFrame?Ui.T("Весь экран"):(int)videoArea.Width+" × "+(int)videoArea.Height;
        string sound=videoSystem?(videoMic?Ui.T("Звук компьютера и микрофон"):Ui.T("Звук компьютера")):videoMic?Ui.T("Микрофон"):Ui.T("Без звука");
        Hint(area+"   ·   "+sound);

        var action=videoLive?Act(Ui.T("Остановить"),Tabler.Square,EndVideo,true):Act(Ui.T("Отменить"),Tabler.Close,EndVideo);
        videoTime=new TextBlock{Text=videoLive?"00:00":string.Format(Ui.T("Старт через {0} с"),3),FontSize=16,Foreground=ink,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,16,0)};
        videoTime.Typography.NumeralAlignment=FontNumeralAlignment.Tabular;
        var dot=new Border{Background=Brushes.OrangeRed,Width=10,Height=10,CornerRadius=new CornerRadius(5)};
        var row=new StackPanel{Orientation=Orientation.Horizontal,Children={dot,videoTime,action}};
        var bar=new Border{CornerRadius=new CornerRadius(16),Background=surface,Padding=new Thickness(16,5,5,5),Child=row};
        overlay.Children.Add(bar);
        bar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=bar.DesiredSize.Width,h=bar.DesiredSize.Height;
        double x=videoArea==VideoFrame?14:Math.Max(12,Math.Min(558-w,videoArea.Left+(videoArea.Width-w)/2));
        double y=videoArea.Bottom+10;
        if(y+h>scene.ActualHeight-12)y=videoArea.Top-h-10;
        if(y<66)y=396-h;
        Canvas.SetLeft(bar,x);Canvas.SetTop(bar,y);
        if(focus)action.Focus();
    }

    void VideoTick(object sender,EventArgs e){
        if(sender!=videoTimer)return;
        var elapsed=videoElapsed.Elapsed;
        // A Windows timer can fire just before a second boundary. Don't wait another full second.
        videoTimer.Interval=TimeSpan.FromMilliseconds(1005-elapsed.Milliseconds);
        if(elapsed.TotalSeconds<3){videoTime.Text=string.Format(Ui.T("Старт через {0} с"),3-elapsed.Seconds);return;}
        if(!videoLive){
            videoLive=true;
            VideoStatus(overlay.IsKeyboardFocusWithin);
        }
        elapsed-=TimeSpan.FromSeconds(3);
        videoTime.Text=elapsed.ToString(elapsed.TotalHours>=1?@"hh\:mm\:ss":@"mm\:ss");
    }

    void EndVideo(){
        if(!VideoBusy)return;
        bool completed=videoLive,computer=videoSystem,mic=videoMic;
        Begin("video",!completed);
        if(!completed){
            videoSystem=computer;videoMic=mic;
            VideoOptions(1);
            Toast(Ui.T("Старт отменён"));
            return;
        }
        Say(Ui.T("Запись остановлена"),Ui.T("В обычной записи MP4 появится в папке «Видео → ScreenPick», если вы не выбрали другую."));
        var next=NextStep();
        Actions(next,Act(Ui.T("Повторить"),Tabler.Refresh,VideoLesson));
        GoogleHint(Ui.T("Чтобы найти вещь из видео, поставьте его на паузу, откройте панель ScreenPick и щёлкните по вещи правой кнопкой."),
            Ui.T("В следующий раз откройте панель и обведите нужную область."));
        Toast(Ui.T("Учебная запись не создаёт файл."));
        back=VideoLesson;
        next.Focus();
    }
}
