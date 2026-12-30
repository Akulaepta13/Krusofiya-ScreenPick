using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ScreenPick;

internal sealed partial class GuideLesson {
    // Word bounds on the 1120 × 630 Practice.jpg, in the same coordinates as the pointer.
    static readonly OcrWord[] practiceWords={
        new OcrWord{Text="FIELD",Line=0,Bounds=new Rect(135,425,48,18)},
        new OcrWord{Text="NOTES",Line=0,Bounds=new Rect(187,425,56,18)},
        new OcrWord{Text="/",Line=0,Bounds=new Rect(251,425,18,18)},
        new OcrWord{Text="01",Line=0,Bounds=new Rect(278,425,25,18)},
        new OcrWord{Text="Northern",Line=1,Bounds=new Rect(133,448,189,50)},
        new OcrWord{Text="lights",Line=1,Bounds=new Rect(327,448,119,50)}
    };
    string lessonText;

    bool OnWords(Point p){return OcrSelection.Hit(practiceWords,p,nearText:tab=="text" || tab=="translate")>=0;}

    OcrWord[] LessonSelection(Point from,Point to){
        if(OnWords(from))return OcrSelection.Select(practiceWords,from,to,true,nearText:true).ToArray();
        var box=new Rect(from,to);
        if(box.Width>=3 && box.Height<2)box.Inflate(0,1);
        if(box.Height>=3 && box.Width<2)box.Inflate(1,0);
        // The prepared translations cover whole words, even if the box clips a letter.
        return OcrSelection.SelectArea(practiceWords,box).Select(w=>w.SliceSource??w).ToArray();
    }

    void TextDrag(Point from,Point to){
        overlay.Children.Clear();
        if(!OnWords(from))Mark(new Rect(from,to));
        DrawLessonWords(LessonSelection(from,to),false);
    }

    bool PickWords(Point from,Point to,bool textOnly){
        if(!textOnly && !OnWords(from))return false;
        var words=LessonSelection(from,to);
        if(words.Length==0){
            TextLesson(tab=="translate");
            Toast(Ui.T("Здесь нет текста. Попробуйте выделить надпись внизу фото."));
        }else WordResult(words,tab=="translate");
        return true;
    }

    void SelectAllWords(){WordResult(practiceWords,false);}

    void TextLesson(bool translate){
        if(translate){WordResult(practiceWords,true,true);return;}
        Begin("text");
        foreach(var row in OcrSelection.Rows(practiceWords)){
            double y=row[0].Bounds.Bottom+2;
            overlay.Children.Add(new Line{X1=row[0].Bounds.Left,X2=row.Last().Bounds.Right,Y1=y,Y2=y,
                Stroke=Brushes.LightCyan,StrokeThickness=1.5,StrokeDashArray=new DoubleCollection{4,3},IsHitTestVisible=false});
        }
        Say(Ui.T("Текст с картинки"),Ui.T("Проведите по словам Northern lights или щёлкните по одному из них."));
        Actions(Act(Ui.T("Выделить всё"),Tabler.TextSquare,SelectAllWords));
        Hint(Ui.T("В обычном захвате щёлкните правой кнопкой по слову. Для всего текста выберите «Выделить текст» и нажмите Ctrl + A."));
    }

    static string LessonTranslation(string row){
        return row.Replace("Northern lights","Северное сияние").Replace("Northern","Северный").Replace("lights","огни")
            .Replace("FIELD NOTES","ПОЛЕВЫЕ ЗАМЕТКИ").Replace("FIELD","ПОЛЕ").Replace("NOTES","ЗАМЕТКИ");
    }

    string DrawLessonWords(OcrWord[] words,bool translated){
        string result="";
        foreach(var row in OcrSelection.Rows(words)){
            var box=Rect.Union(row[0].Bounds,row.Last().Bounds);
            string text=string.Join(" ",row.Select(w=>w.Text));
            var mark=new Border{Width=box.Width,Height=box.Height,IsHitTestVisible=false,
                CornerRadius=new CornerRadius(4),BorderThickness=new Thickness(1),
                BorderBrush=Brushes.LightSkyBlue,Background=new SolidColorBrush(Color.FromArgb(84,49,144,255))};
            if(translated){
                text=LessonTranslation(text);
                mark.Background=surface;
                mark.Padding=new Thickness(2,1,2,1);
                mark.Child=new Viewbox{StretchDirection=StretchDirection.DownOnly,Child=new TextBlock{
                    Text=text,FontSize=box.Height*.76,FontWeight=FontWeights.SemiBold,Foreground=ink}};
            }
            Canvas.SetLeft(mark,box.X);Canvas.SetTop(mark,box.Y);
            overlay.Children.Add(mark);
            if(result.Length!=0)result+=Environment.NewLine;
            result+=text;
        }
        return result;
    }

    void WordResult(OcrWord[] words,bool translated,bool page=false,bool reading=false,bool compared=false){
        bool translating=page || translated || compared;
        Begin(translating?"translate":"text");
        lessonText=DrawLessonWords(words,translated);
        Action restore=()=>WordResult(words,translated,page,reading,compared);
        var caption=practiceWords.Aggregate(Rect.Empty,(box,w)=>Rect.Union(box,w.Bounds));
        Float(caption,350,Act(Ui.T("Найти"),Tabler.Search,()=>Search(lessonText,restore)),
            Act(Ui.T("Копировать"),Tabler.Copy,()=>CopyText(lessonText),!translating),
            Act(translated?Ui.T("Оригинал"):Ui.T("Перевести"),translated?Tabler.Text:Tabler.Language,
                ()=>WordResult(words,!translated,words.Length==practiceWords.Length,reading,true),translated && !compared));
        if(translating){
            if(!page)back=()=>WordResult(words,false);
            if(reading){
                Say(Ui.T("Весь текст"),"");
                panel.Children.Add(Label(lessonText,23,ink));
                back=()=>WordResult(words,translated,page,false,compared);
            }else if(translated)Say(Ui.T("Перевод на фото"),Ui.T("Нажмите «Оригинал» над переводом на фото."));
            else{
                Say(Ui.T("Оригинал на фото"),Ui.T("Нажмите «Перевести», чтобы вернуть перевод поверх фото."));
                back=()=>WordResult(words,true,page,false,true);
            }
            Actions(NextStep(primary:compared || reading),page?Act(reading?Ui.T("К фото"):Ui.T("Весь текст"),Tabler.TextSquare,
                ()=>WordResult(words,translated,true,!reading,compared)):
                Act(Ui.T("Весь кадр"),Tabler.Language,()=>TextLesson(true)));
            if(localPack)Hint(Ui.T("Языки для перевода на этом ПК установлены."));
            else GoogleHint(Ui.T("При онлайн-переводе Google получит текст. Для перевода на ПК можно скачать языки."),
                Ui.T("Google отключён. Для перевода на ПК скачайте языки в разделе «Поиск и перевод»."));
            Toast(Ui.T("В уроке показан заранее подготовленный перевод."));
        }else{
            Say(Ui.T("Текст выделен"),Ui.T("Нажмите «Копировать» над надписью. Затем вставьте текст в учебное сообщение."));
            Hint(Ui.T("С клавиатуры — Ctrl + C, затем Ctrl + V."));
            GoogleHint("",Ui.T("Google отключён. Здесь доступен учебный пример поиска."));
        }
    }
}
