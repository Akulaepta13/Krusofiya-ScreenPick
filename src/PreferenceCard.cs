using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

sealed partial class Motion {
    const string RefreshIcon="M20 10A8.2 8.2 0 0 0 5 8L3 10M3 5V10H8M4 14A8.2 8.2 0 0 0 19 16L21 14M16 14H21V19";
    const string OutIcon="M13 4H20V11M20 4L10 14M9 5H6Q4 5 4 7V18Q4 20 6 20H17Q19 20 19 18V15";
    const string DownloadIcon="M12 3V16M7 11L12 16 17 11M4 16V19Q4 21 6 21H18Q20 21 20 19V16";
    const string CheckIcon="M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12M7.5 12L10.5 15 16.5 9";
    const string WarnIcon="M21.5 12A9.5 9.5 0 1 1 2.5 12A9.5 9.5 0 1 1 21.5 12M12 7V13M12 16.5V16.6";
    static void SetAction(Button button,string text,string icon){
        button.Content=text;button.Tag=Geometry.Parse(icon);
        AutomationProperties.SetName(button,text);
    }
    Border FeatureCard(Panel rows,bool intro){
        var card=(Border)((DataTemplate)preferences.Resources["FeatureCard"]).LoadContent();
        var body=(Grid)card.Child;
        var words=(StackPanel)card.FindName("words");
        var picture=(Grid)card.FindName("picture");
        if(!SystemParameters.HighContrast){
            var art=(Viewbox)((DataTemplate)preferences.Resources[intro?"PracticeArt":"ReleaseArt"]).LoadContent();
            if(intro){
                var image=(Rectangle)art.FindName("photo");
                image.Fill=new ImageBrush(GuideImage("Practice.jpg")){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,506,275)};
            }else ((Image)art.FindName("dove")).Source=((Image)preferences.FindName("brand")).Source;
            picture.Children.Add(art);
        }
        body.SizeChanged+=delegate{
            body.Clip=new RectangleGeometry(new Rect(body.RenderSize),18,18);
            bool wide=body.ActualWidth>=580 && !SystemParameters.HighContrast;
            picture.Visibility=wide?Visibility.Visible:Visibility.Collapsed;
            words.Margin=new Thickness(0,0,wide?Math.Round(body.ActualWidth*.36):5,0);
        };
        rows.Children.Add(card);
        return card;
    }
    void IntroOptions(StackPanel rows,Window view,Action openShortcuts){
        var card=FeatureCard(rows,true);
        ((Viewbox)card.FindName("symbolBox")).Visibility=Visibility.Collapsed;
        ((TextBlock)card.FindName("headline")).Text="Снимки, текст и поиск";
        ((TextBlock)card.FindName("details")).Text="Семь коротких уроков на учебном фото.\nБуфер обмена останется без изменений.";
        var practice=(Button)card.FindName("primary");
        var keysButton=(Button)card.FindName("secondary");
        SetAction(practice,"Попробовать на фото","M6 4Q6 2 8 3L21 11Q22 12 21 13L8 21Q6 22 6 20Z");
        SetAction(keysButton,"Настроить клавиши",KeyboardIcon);
        practice.Click+=delegate{Guide(view);};
        keysButton.Click+=delegate{openShortcuts();};
        var help=Group(rows,"Быстрые действия");
        int row=shortcuts.Live(ShortcutMap.Area) && (keys==null || keys.Bound(ShortcutMap.Area))?ShortcutMap.Area:ShortcutMap.Extra;
        if(shortcuts.Live(row) && (keys==null || keys.Bound(row))){
            int action=row==ShortcutMap.Extra?shortcuts.ExtraAction:ShortcutMap.Area;
            string title=new[]{"Открыть панель","Снять весь рабочий стол","Выделить текст","Запись видео"}[action];
            Pair(help,title,Chord(shortcuts.Keys[row].Replace("PrintScreen","PrtSc").Split('+')));
        }
        Pair(help,"Снимок области",Chord("Протянуть ЛКМ"));
        Pair(help,"Выделение текста",Chord("ПКМ на слове"));
        if(!privateMode)Pair(help,"Найти в Google Lens",Chord("Alt","Протянуть ПКМ"),"Выделенная область сразу отправится в Google.");
    }
    void SetStatus(Border card,string title,string description,string icon,bool busy=false){
        var headline=(TextBlock)card.FindName("headline");
        var detail=(TextBlock)card.FindName("details");
        var symbol=(Path)card.FindName("symbol");
        headline.Text=title;
        detail.Text=description;
        symbol.Data=Geometry.Parse(icon);
        if(busy && animate.IsChecked==true && SystemParameters.ClientAreaAnimation){
            var spin=new RotateTransform();
            symbol.RenderTransform=spin;
            spin.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(920)){RepeatBehavior=RepeatBehavior.Forever});
        }else symbol.RenderTransform=Transform.Identity;
    }
}
