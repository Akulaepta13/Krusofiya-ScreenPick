using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Forms=System.Windows.Forms;
using Drawing=System.Drawing;

sealed partial class Motion {
    bool soundSystem,soundMic;
    int videoScreen;
    int[] monitorOrder=new int[0];
    Border videoBar;
    WrapPanel monitors;
    Button screenVideo,systemSound,micSound;
    System.Windows.Shapes.Path systemIcon,micIcon;
    TextBlock soundState;

    void InitVideoPanel(){
        videoBar=Get<Border>("videoBar");
        monitors=Get<WrapPanel>("monitors");
        screenVideo=Btn("screenVideo");
        systemSound=Btn("systemSound");
        micSound=Btn("micSound");
        systemIcon=Get<System.Windows.Shapes.Path>("systemIcon");
        micIcon=Get<System.Windows.Shapes.Path>("micIcon");
        soundState=Get<TextBlock>("soundState");
        screenVideo.Click+=delegate{StartWholeScreenVideo();};
        screenVideo.MouseEnter+=delegate{PreviewMonitor(true);};
        screenVideo.MouseLeave+=delegate{PreviewMonitor(false);};
        screenVideo.GotKeyboardFocus+=delegate{PreviewMonitor(true);};
        screenVideo.LostKeyboardFocus+=delegate{PreviewMonitor(false);};
        systemSound.Click+=delegate{ToggleSound(true);input.Focus();};
        micSound.Click+=delegate{ToggleSound(false);input.Focus();};
        UpdateSoundUi();
        dock.SizeChanged+=delegate{if(videoBar!=null && videoBar.Visibility==Visibility.Visible)PositionVideoBar();};
    }

    void PositionVideoBar(){
        double dockH=dock.ActualHeight>0?dock.ActualHeight:57;
        videoBar.Margin=new Thickness(dock.Margin.Left,dock.Margin.Top+dockH+8,dock.Margin.Right,0);
    }

    int DefaultVideoScreen(){
        if(displays==null || displays.Length<=1)return 0;
        for(int i=0;i<displays.Length;i++)if(ScreenRect(displays[i])==panelPixels)return i;
        return 0;
    }

    void UpdateVideoBar(){
        if(videoBar==null)return;
        bool show=desktop && frozen!=null && mode=="video" && !showing && !pending && !Recording;
        if(!show){
            videoBar.Visibility=Visibility.Collapsed;
            return;
        }
        PositionVideoBar();
        BuildMonitorChips();
        if(videoBar.Visibility!=Visibility.Visible){
            var move=(TranslateTransform)videoBar.RenderTransform;
            if(animate.IsChecked==true && Shots.MotionAllowed){
                Shots.StartMotion(move,TranslateTransform.YProperty,Glide(-6,0,180));
                Shots.StartMotion(videoBar,UIElement.OpacityProperty,Glide(0,1,180));
            }else{
                move.BeginAnimation(TranslateTransform.YProperty,null);
                videoBar.BeginAnimation(UIElement.OpacityProperty,null);
                videoBar.Opacity=1;
            }
            videoBar.Visibility=Visibility.Visible;
        }
        UpdateSoundUi();
    }

    void BuildMonitorChips(){
        monitors.Children.Clear();
        if(!Multiple || displays==null){videoScreen=0;monitorOrder=new[]{0};return;}
        if(videoScreen<0 || videoScreen>=displays.Length)videoScreen=DefaultVideoScreen();
        monitorOrder=Enumerable.Range(0,displays.Length).OrderBy(i=>displays[i].X).ThenBy(i=>displays[i].Y).ToArray();
        for(int k=0;k<monitorOrder.Length;k++){
            int idx=monitorOrder[k];
            var d=displays[idx];
            var chip=new Button{Width=34,Content=(k+1).ToString(),Tag=idx==videoScreen?"active":null,
                ToolTip=Ui.T("Экран ")+(k+1)+" · "+d.Width+" × "+d.Height};
            System.Windows.Automation.AutomationProperties.SetName(chip,Ui.T("Экран ")+(k+1)+" · "+d.Width+" × "+d.Height);
            chip.Click+=delegate{videoScreen=idx;UpdateMonitorChips();PreviewMonitor(true,idx);input.Focus();};
            chip.MouseEnter+=delegate{PreviewMonitor(true,idx);};
            chip.MouseLeave+=delegate{PreviewMonitor(false);};
            chip.GotKeyboardFocus+=delegate{PreviewMonitor(true,idx);};
            chip.LostKeyboardFocus+=delegate{PreviewMonitor(false);};
            monitors.Children.Add(chip);
        }
    }

    void UpdateMonitorChips(){
        for(int k=0;k<monitors.Children.Count && k<monitorOrder.Length;k++){
            var btn=monitors.Children[k] as Button;
            if(btn!=null)btn.Tag=monitorOrder[k]==videoScreen?"active":null;
        }
    }

    void PreviewMonitor(bool show,int? index=null){
        if(dragging || !region.IsEmpty || frozen==null)return;
        if(!show){selection.Clear();Dim(.19);return;}
        int idx=index??videoScreen;
        if(displays==null || idx<0 || idx>=displays.Length)return;
        selection.Show(frozen,new Rect(panX,panY,host.Width*zoom,host.Height*zoom),View(ScreenRect(displays[idx])),false,null,false,false,new Point());
        Dim(.31,animate.IsChecked==true?120:1);
    }

    void StartWholeScreenVideo(){
        if(Recording || displays==null || videoScreen<0 || videoScreen>=displays.Length)return;
        var targetBounds=displays[videoScreen];
        targetBounds.Offset(desktopBounds.Left,desktopBounds.Top);
        var screen=Array.Find(Forms.Screen.AllScreens,s=>s.Bounds==targetBounds);
        if(screen==null){Notice(Ui.T("Экран не найден. Откройте панель ещё раз."));return;}
        BeginRecording(screen);
    }

    void ToggleSound(bool system){
        bool enabled=!(system?soundSystem:soundMic);
        if(enabled){
            string problem=SoundCapture.Check(system,!system);
            if(problem!=null){ShowSoundProblem(problem,!system);return;}
        }
        SetVideoSound(system,enabled);
        Persist();
    }

    void SetVideoSound(bool system,bool enabled){
        if(system)soundSystem=enabled;
        else soundMic=enabled;
        UpdateSoundUi();
        if(refreshVideoOptions!=null)refreshVideoOptions();
    }

    void ShowSoundProblem(string message,bool mic){
        string settingsUri=mic?"ms-settings:privacy-microphone":"ms-settings:sound";
        if(host.IsVisible)Strip(new Point(PanelCenter,PanelArea.Bottom-44),Label(message),ActionButton(Ui.T("Параметры"),delegate{OpenExternal(settingsUri);}));
        else Shots.Status(Ui.T("Запись экрана"),message);
    }

    void UpdateSoundUi(){
        if(systemSound==null)return;
        systemSound.Tag=soundSystem?"active":null;
        micSound.Tag=soundMic?"active":null;
        systemIcon.Data=soundSystem?ScreenPick.Tabler.Volume:ScreenPick.Tabler.VolumeOff;
        micIcon.Data=soundMic?ScreenPick.Tabler.Microphone:ScreenPick.Tabler.MicrophoneOff;
        string sysTip=Ui.T("Звук компьютера — всё, что звучит на устройстве вывода по умолчанию, включая другие приложения");
        string micTip=Ui.T("Микрофон по умолчанию");
        systemSound.ToolTip=sysTip+(soundSystem?Ui.T(" (вкл.)"):Ui.T(" (выкл.)"));
        micSound.ToolTip=micTip+(soundMic?Ui.T(" (вкл.)"):Ui.T(" (выкл.)"));
        System.Windows.Automation.AutomationProperties.SetName(systemSound,Ui.T("Звук компьютера, ")+(soundSystem?Ui.T("включён"):Ui.T("выключен")));
        System.Windows.Automation.AutomationProperties.SetName(micSound,Ui.T("Микрофон, ")+(soundMic?Ui.T("включён"):Ui.T("выключен")));
        soundState.Text=soundSystem&&soundMic?Ui.T("Компьютер + микрофон"):soundSystem?Ui.T("Звук компьютера"):soundMic?Ui.T("Микрофон"):Ui.T("Без звука");
        if(videoBar.Visibility!=Visibility.Visible)return;
        // Keep both labelled audio controls. Only the duplicate summary is optional.
        soundState.Visibility=Visibility.Visible;
        videoBar.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        if(videoBar.DesiredSize.Width>host.Width)soundState.Visibility=Visibility.Collapsed;
    }
}
