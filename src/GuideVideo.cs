using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPick;

internal sealed partial class GuideLesson {
    static readonly Rect VideoFrame=new Rect(1,1,1038,514);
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
        Say("Запишите фрагмент","Выберите звук и обведите область левой кнопкой мыши.");
        var computer=Act("Звук компьютера",videoSystem?Tabler.Volume:Tabler.VolumeOff,
            delegate{videoSystem=!videoSystem;VideoOptions(1);},videoSystem);
        var mic=Act("Микрофон",videoMic?Tabler.Microphone:Tabler.MicrophoneOff,
            delegate{videoMic=!videoMic;VideoOptions(2);},videoMic);
        AutomationProperties.SetName(computer,"Звук компьютера, "+(videoSystem?"включён":"выключен"));
        AutomationProperties.SetName(mic,"Микрофон, "+(videoMic?"включён":"выключен"));
        computer.ToolTip="Весь звук с основного устройства вывода Windows, включая другие приложения.";
        mic.ToolTip="Микрофон по умолчанию";
        Actions(computer,mic);
        panel.Children.Add(new Border{Height=1,Background=Paint("Rule"),Margin=new Thickness(0,14,0,8)});
        Actions(Act("Записать гору",Tabler.Capture,delegate{VideoRegion(peak);},true),
                Act("Записать весь экран",Tabler.Computer,delegate{VideoRegion(VideoFrame);}));
        Hint("После выбора области начнётся отсчёт. У вас будет три секунды на отмену.");
        if(focus!=0)(focus==1?computer:mic).Focus();
    }

    void VideoRegion(Rect r){
        if(VideoBusy || tab!="video")return;
        if(r.Width<16 || r.Height<16){Toast("Выделите область не меньше 16 × 16 пикселей.");return;}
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
        if(videoLive)Say("Учебная запись","Нажмите «Остановить» у таймера.\nСтандартное сочетание для записи — Win + Shift + R.");
        else Say("Обратный отсчёт","У вас есть три секунды, чтобы отменить старт и изменить область или звук.");
        string area=videoArea==VideoFrame?"Весь экран":(int)videoArea.Width+" × "+(int)videoArea.Height;
        string sound=videoSystem?(videoMic?"Звук компьютера и микрофон":"Звук компьютера"):videoMic?"Микрофон":"Без звука";
        Hint(area+"   ·   "+sound);

        var action=videoLive?Act("Остановить",Tabler.Square,EndVideo,true):Act("Отменить",Tabler.Close,EndVideo);
        videoTime=new TextBlock{Text=videoLive?"00:00":"Через 3",FontSize=16,Foreground=ink,FontWeight=FontWeights.SemiBold,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,16,0)};
        var dot=new Border{Background=Brushes.OrangeRed,Width=10,Height=10,CornerRadius=new CornerRadius(5)};
        var row=new StackPanel{Orientation=Orientation.Horizontal,Children={dot,videoTime,action}};
        var bar=new Border{CornerRadius=new CornerRadius(16),Background=surface,Padding=new Thickness(16,5,5,5),Child=row};
        overlay.Children.Add(bar);
        bar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=bar.DesiredSize.Width,h=bar.DesiredSize.Height;
        double x=videoArea==VideoFrame?14:Math.Max(12,Math.Min(558-w,videoArea.Left+(videoArea.Width-w)/2));
        double y=videoArea.Bottom+10;
        if(y+h>504)y=videoArea.Top-h-10;
        if(y<66)y=396-h;
        Canvas.SetLeft(bar,x);Canvas.SetTop(bar,y);
        if(focus)action.Focus();
    }

    void VideoTick(object sender,EventArgs e){
        if(sender!=videoTimer)return;
        var elapsed=videoElapsed.Elapsed;
        // A Windows timer can fire just before a second boundary. Don't wait another full second.
        videoTimer.Interval=TimeSpan.FromMilliseconds(1005-elapsed.Milliseconds);
        if(elapsed.TotalSeconds<3){videoTime.Text="Через "+(3-elapsed.Seconds);return;}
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
            Toast("Старт отменён");
            return;
        }
        Say("Запись остановлена","В обычной записи MP4 появится в папке «Видео → ScreenPick», если вы не выбрали другую.");
        var next=NextStep();
        Actions(next,Act("Повторить",Tabler.Refresh,VideoLesson));
        GoogleHint("Чтобы найти вещь из видео, поставьте его на паузу, откройте панель ScreenPick и щёлкните по вещи правой кнопкой.",
            "В следующий раз откройте панель и обведите нужную область.");
        Toast("Учебная запись не создаёт файл.");
        back=VideoLesson;
        next.Focus();
    }
}
