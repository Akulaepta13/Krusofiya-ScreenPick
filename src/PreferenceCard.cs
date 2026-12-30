using System;
using ScreenPick;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

sealed partial class Motion {
    static void SetAction(Button button,string text,Geometry icon){
        button.Content=text;button.Tag=icon;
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
        ((TextBlock)card.FindName("headline")).Text=Ui.T("Поиск прямо с экрана");
        ((TextBlock)card.FindName("details")).Text=Ui.T("Попробуйте Google Lens и ещё пять уроков.\nВ уроках фото и запросы остаются на ПК.");
        var practice=(Button)card.FindName("primary");
        var keysButton=(Button)card.FindName("secondary");
        SetAction(practice,Ui.T("Попробовать на фото"),Tabler.Play);
        SetAction(keysButton,Ui.T("Настроить клавиши"),Tabler.Keyboard);
        practice.Click+=delegate{Guide(view);};
        keysButton.Click+=delegate{openShortcuts();};
        var help=Group(rows,Ui.T("Быстрые действия"));
        int row=shortcuts.Live(ShortcutMap.Area) && (keys==null || keys.Bound(ShortcutMap.Area))?ShortcutMap.Area:ShortcutMap.Extra;
        if(shortcuts.Live(row) && (keys==null || keys.Bound(row))){
            int action=row==ShortcutMap.Extra?shortcuts.ExtraAction:ShortcutMap.Area;
            string title=new[]{Ui.T("Открыть панель"),Ui.T("Снять весь рабочий стол"),Ui.T("Выделить текст"),Ui.T("Запись видео")}[action];
            Pair(help,title,Chord(shortcuts.Keys[row].Replace("PrintScreen","PrtSc").Split('+')));
        }
        Pair(help,Ui.T("Снимок области"),Chord(Ui.T("Протянуть ЛКМ")));
        Pair(help,Ui.T("Выделение текста"),Chord(Ui.T("ПКМ на слове")));
        if(!privateMode)Pair(help,Ui.T("Найти в Google Lens"),Chord("Alt",Ui.T("Протянуть ПКМ")),Ui.T("Вне урока Google получит выделенный фрагмент."));
    }
    void SetStatus(Border card,string title,string description,Geometry icon,bool busy=false){
        var headline=(TextBlock)card.FindName("headline");
        var detail=(TextBlock)card.FindName("details");
        var symbol=(Path)card.FindName("symbol");
        headline.Text=title;
        detail.Text=description;
        symbol.Data=icon;
        if(busy && animate.IsChecked==true && SystemParameters.ClientAreaAnimation){
            var spin=new RotateTransform();
            symbol.RenderTransform=spin;
            spin.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(920)){RepeatBehavior=RepeatBehavior.Forever});
        }else symbol.RenderTransform=Transform.Identity;
    }
}
