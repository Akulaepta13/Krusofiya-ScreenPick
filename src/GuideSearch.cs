using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenPick;

internal sealed partial class GuideLesson {
    static readonly string example=Ui.T("Где увидеть северное сияние?");
    bool lens,confirm,triedLens,triedWords;
    Button Tool(string title,Geometry icon,Action click){
        var b=Act("",icon,click);
        b.ToolTip=title;b.Width=39;b.Padding=new Thickness(0);b.Margin=new Thickness(1,0,1,0);
        b.Background=Brushes.Transparent;
        AutomationProperties.SetName(b,title);
        return b;
    }
    void InitSearch(bool setup){
        tools.Children.Insert(0,Tool(Ui.T("Снимок"),Tabler.Capture,()=>Open("shot")));
        tools.Children.Insert(1,Tool(Ui.T("Запись видео"),Tabler.Video,VideoLesson));
        tools.Children.Insert(2,Tool(Ui.T("Поиск по области"),Tabler.AreaSearch,delegate{
            Begin("search");lens=true;Mode(2);
            Frame();
            Say(Ui.T("Поиск по области"),Ui.T("Обведите гору левой кнопкой мыши. Google Lens ищет похожие изображения по выделенному фрагменту."));
            Actions(Act(Ui.T("Выбрать гору"),Tabler.AreaSearch,()=>Lens(peak)));
            Hint(Ui.T("Этот же поиск можно запустить одним щелчком правой кнопки по предмету."));
        }));
        tools.Children.Insert(3,Tool(Ui.T("Поиск по всему экрану"),Tabler.ScreenSearch,()=>Lens(new Rect(scene.RenderSize),true)));
        tools.Children.Insert(4,Tool(Ui.T("Выделить текст"),Tabler.Text,()=>TextLesson(false)));
        tools.Children.Insert(5,Tool(Ui.T("Перевести экран"),Tabler.Language,()=>TextLesson(true)));
        if(setup)tools.Children.Add(Tool(Ui.T("Настройки запуска"),Tabler.Settings,Options));
        tools.Children.Add(Tool(Ui.T("Закрыть"),Tabler.Close,view.Close));
        var send=Tool(Ui.T("Искать в Google"),Tabler.Search,()=>Search(query.Text));
        send.Height=36;
        ((DockPanel)view.FindName("inputRow")).Children.Insert(0,send);
        query.TextChanged+=delegate{
            bool empty=query.Text.Length==0;
            ((TextBlock)view.FindName("placeholder")).Visibility=empty?Visibility.Visible:Visibility.Hidden;
            ((Border)view.FindName("field")).Width=empty?214:275;
        };
        query.GotKeyboardFocus+=delegate{((Border)view.FindName("field")).BorderBrush=accent;};
        query.LostKeyboardFocus+=delegate{((Border)view.FindName("field")).BorderBrush=Paint("Rule");};
        Editor.PracticeInput(query);
        view.PreviewTextInput+=(s,e)=>{
            if(tab!="search" || options.IsVisible || query.IsKeyboardFocused || string.IsNullOrWhiteSpace(e.Text) ||
                (Keyboard.Modifiers&(ModifierKeys.Control|ModifierKeys.Alt))!=0)return;
            query.Focus();
            query.Text=e.Text;
            query.CaretIndex=query.Text.Length;
            e.Handled=true;
        };
    }

    void Mode(int index){
        for(int i=0;i<6;i++){
            var b=(Button)tools.Children[i];
            b.Background=index==i?Paint("WaveAction"):Brushes.Transparent;
            b.Foreground=index==i?Paint("WaveActionInk"):ink;
        }
    }

    void SearchHome(){
        Begin("search");
        var samplePhoto=Act(Ui.T("Найти похожие"),Tabler.AreaSearch,()=>Lens(peak));
        samplePhoto.ToolTip=Ui.T("Показать пример поиска по вершине");
        samplePhoto.Background=Brushes.Transparent;
        Frame(samplePhoto);
        Say(Ui.T("Поиск в один клик"),"");
        var mouse=new Grid{Width=24,Height=27};
        mouse.Children.Add(new System.Windows.Shapes.Path{Stroke=ink,StrokeThickness=1.5,
            Data=Geometry.Parse("M4,9 A8,8 0 0 1 20,9 V18 A8,8 0 0 1 4,18 Z M4,12 H20 M12,1 V12")});
        mouse.Children.Add(new System.Windows.Shapes.Path{Fill=accent,Data=Geometry.Parse("M13.5,2.8 Q18.5,4 18.5,9 V10.5 H13.5 Z")});
        var detail=Method(mouse,Ui.T("По картинке · Google Lens"),"");
        panel.Children.Add(new Border{Background=Paint("Rule"),Height=1,Margin=new Thickness(0,8,0,18)});
        var keyboard=Tabler.Symbol(Tabler.Keyboard,24);
        keyboard.Stroke=ink;
        Method(keyboard,Ui.T("По словам · Google"),Ui.T("Наберите «северное сияние» и нажмите Enter."));
        var sample=Act(example,Tabler.Search,()=>Search(example));
        sample.Background=Brushes.Transparent;
        sample.Foreground=SystemParameters.HighContrast?ink:accent;
        sample.Padding=new Thickness(0);
        sample.Margin=new Thickness(40,-9,0,0);
        Actions(sample);
        refreshPrivacy=delegate{
            detail.Text=Ui.T("Щёлкните правой кнопкой по вершине горы.")+" "+(noGoogle?
                Ui.T("Поиск доступен только в уроке."):Ui.T("Вне урока фрагмент сразу уйдёт в Google. Ctrl + ПКМ покажет рамку до отправки."));
        };
        refreshPrivacy();
    }
    TextBlock Method(FrameworkElement icon,string title,string help){
        icon.Margin=new Thickness(0,2,16,0);
        icon.VerticalAlignment=VerticalAlignment.Top;
        var heading=Label(title,21,ink,true);
        heading.Margin=new Thickness(0,0,0,5);
        var detail=Label(help,16,ink);
        var column=new StackPanel{Children={heading,detail}};
        panel.Children.Add(new DockPanel{Children={icon,column}});
        return detail;
    }

    void Search(string term,Action returnToSelection=null){
        term=term.Trim().Replace("\r\n"," ");
        if(term==""){query.Focus();Toast(Ui.T("Введите запрос и нажмите Enter."));return;}
        Begin(returnToSelection==null?"search":tab,returnToSelection==null);
        back=returnToSelection;
        query.Text=term;
        query.CaretIndex=term.Length;
        bool sample=term.Equals(example,StringComparison.OrdinalIgnoreCase) ||
            term.Equals("Northern lights",StringComparison.OrdinalIgnoreCase) ||
            term.Equals("Северное сияние",StringComparison.OrdinalIgnoreCase);
        if(sample){
            Say(Ui.T("Северное сияние"),"");
            panel.Children.Add(Label(Ui.T("Пример поиска Google  ·  Visit Norway"),14,muted));
            panel.Children.Add(Label(Ui.T("На севере Норвегии сияние можно увидеть в окрестностях Тромсё и на Лофотенских островах."),17,ink));
        }else{
            Say(Ui.T("Запрос готов"),"");
            var value=Label((Ui.Russian?"«":"“")+term+(Ui.Russian?"»":"”"),21,ink,true);
            value.MaxHeight=89;value.TextTrimming=TextTrimming.CharacterEllipsis;
            panel.Children.Add(value);
            panel.Children.Add(Label(Ui.T("При обычном поиске здесь появятся результаты Google. В уроке запрос остаётся на компьютере."),16,ink));
        }
        var next=NextStep();
        if(returnToSelection!=null)Actions(next,Act(Ui.T("К выделению"),Tabler.ChevronLeft,returnToSelection));
        else{
            triedWords=true;
            if(!sample)Actions(next,Act(Ui.T("Пример про сияние"),Tabler.Search,()=>Search(example)));
            else Actions(next);
            if(!triedLens){
                var photoSearch=Act(Ui.T("Попробовать Google Lens"),Tabler.AreaSearch,()=>Lens(peak));
                photoSearch.Background=surface;
                Frame(photoSearch);
                Hint(Ui.T("Для поиска по фото щёлкните по вершине правой кнопкой."));
            }
        }
        GoogleHint(Ui.T("Вне урока Google получит только текст запроса, когда вы нажмёте Enter или кнопку поиска."));
        if(returnToSelection==null){query.Focus();query.SelectAll();}
    }

    void Lens(Rect r,bool whole=false){
        Begin("search");lens=triedLens=true;
        Mode(whole?3:2);
        Mark(r);
        Say(Ui.T("Похожие фотографии"),"");
        panel.Children.Add(Label(whole?Ui.T("Google Lens  ·  пример по всему экрану"):Ui.T("Google Lens  ·  пример по фрагменту"),15,muted));
        var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,4,0,10)};
        string tip=Ui.T("Нажмите на фото, чтобы рассмотреть его.");
        var caption=Label(tip,15,muted);
        string[] names={Ui.T("Денали на закате"),Ui.T("Массив Аннапурна"),Ui.T("Денали с высоты")};
        int i=0;
        foreach(var image in new[]{"GuideSunset.jpeg","GuideRange.jpeg","GuideGlacier.jpeg"}){
            string name=names[i++];
            var source=Motion.GuideImage(image);
            var b=new Button{ToolTip=name,Padding=new Thickness(0),Margin=new Thickness(0,0,8,0),Width=125,Height=86,
                Background=new ImageBrush(source){Stretch=Stretch.UniformToFill}};
            AutomationProperties.SetName(b,name);
            b.Click+=delegate{
                bool selected=b.BorderThickness.Left>0;
                if(back!=null)back();
                if(selected)return;
                var card=new Border{Background=new ImageBrush(source),BorderThickness=new Thickness(1),BorderBrush=ink,
                    Width=376,Height=376*source.PixelHeight/(double)source.PixelWidth,CornerRadius=new CornerRadius(12),IsHitTestVisible=false};
                Canvas.SetLeft(card,76);Canvas.SetTop(card,204-card.Height/2);
                selection.Visibility=Visibility.Hidden;
                overlay.Children.Add(card);
                caption.Text=name+"  ·  "+Ui.T("Esc, чтобы свернуть");
                b.BorderThickness=new Thickness(3);b.BorderBrush=accent;
                back=delegate{
                    overlay.Children.Remove(card);b.BorderThickness=new Thickness(0);
                    selection.Visibility=Visibility.Visible;
                    caption.Text=tip;
                    back=null;
                };
            };
            row.Children.Add(b);
        }
        panel.Children.Add(row);
        panel.Children.Add(caption);
        if(triedWords)Actions(NextStep());
        else Actions(NextStep(),Act(Ui.T("Поиск по словам"),Tabler.Search,()=>Search(example)));
        GoogleHint(whole?Ui.T("Вне урока Google получит снимок того экрана, где открыта панель. Сначала проверьте, нет ли на нём личных данных."):
            Ui.T("Вне урока фрагмент сразу уйдёт в Google. Ctrl + правая кнопка позволит проверить рамку до отправки."));
    }
    void Review(Rect r){
        Begin("search");confirm=lens=true;Mode(2);
        Mark(r);
        Say(Ui.T("Проверьте рамку"),Ui.T("Обведите нужную область заново или нажмите «Искать». В уроке откроется пример выдачи."));
        Actions(Act(Ui.T("Искать"),Tabler.AreaSearch,()=>Lens(r),true),Act(Ui.T("Отмена"),Tabler.Close,SearchHome));
    }
}
