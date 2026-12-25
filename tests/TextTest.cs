using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

sealed partial class Motion {
    static void Verify(bool pass,string text){if(!pass)throw new Exception(text);}
    static OcrWord Row(string text,int index,double x,double y,double width){
        return new OcrWord{Text=text,Line=index,Bounds=new Rect(x,y,width,14)};
    }
    internal static void TestText(bool hosted){
        Verify(ScreenText.Match("cСa","сCа")=="сCа","Latin/Cyrillic correction");
        Verify(ScreenText.Match("copу text","copy\r\ntext")=="copy text","wrap format");
        Verify(ScreenText.Match("cat","car")==null && ScreenText.Match("cat","cat extra")==null,"changed content");
        var lines=new[]{Row("Короткий пример текста",0,40,20,220),Row("на второй строке",1,40,42,120),
            Row("отдельный абзац",2,40,100,130)};
        var p=new Point(41,25);var q=new Point(185,48);
        var selected=OcrSelection.Readable(OcrSelection.Select(lines,p,q,false));
        Verify(selected=="Короткий пример текста на второй строке","end just past short line");
        Verify(OcrSelection.Readable(lines)==selected+Environment.NewLine+"отдельный абзац","paragraph");
        Verify(OcrSelection.Hit(lines,new Point(90,18))==0 && OcrSelection.Hit(lines,new Point(38,25))<0,"vertical hit tolerance");
        var menu=new[]{"Pull requests","Fork 1","Issues","Go to file","README.ru.md","main","Win+Shift+S","user/project","Книга на русском","New version"};
        string[] local;
        var blocks=TranslationBlocks(menu.Select((s,i)=>Row(s,i,20,i*40,132)).ToList(),"ru",out local);
        Verify(blocks.Count==5 && local[0]=="Запросы на слияние" && local[1]=="Форк 1" && local[2]=="Задачи" &&
            local[3]=="К файлу" && local[4]==null && blocks[4].Text=="New version","repo labels and technical text");
        var prose=new[]{Row("This is а Windows screenshot tool",0,20,15,288),
            Row("with Google Lens and OCR.",1,20,37,200)};
        Verify(TranslationBlocks(prose,"ru",out local).Single().Rows==2 && local[0]==null,"mixed glyph in paragraph");
        Verify(!NeedsTranslation("Книга и Google Переводчик","ru") && !NeedsTranslation("Привет","ru") &&
            !NeedsTranslation("https://example.org","ru") && !NeedsTranslation("Hello","en"),"translation guards");
        Verify(TranslationBlocks(new[]{Row("Fork",0,0,0,100)},"ru",out local).Count==1 && local[0]==null,"ordinary fork");
        var heading=new[]{Row("ТВОЙ САЙТ",0,20,0,190),Row("no",1,20,32,41),Row("ПАНЦИРЕМ",2,20,64,192)};
        Verify(TranslationBlocks(heading,"ru",out local).Count==0,"ambiguous short OCR inside Cyrillic heading");
        Verify(TranslationBlocks(new[]{heading[1]},"ru",out local).Count==1,"isolated English word");
        Console.WriteLine("PASS glyph matching, paragraph selection, UI labels, native language, filenames and shortcuts");
        if(hosted)TestTextProvider();
    }

    static void TestTextProvider(){
        var field=new TextBox{Text="cсcс",FontSize=26,IsReadOnly=true,Padding=new Thickness(8)};
        var window=new Window{Content=field,ShowActivated=false,Width=450,Height=150,Left=20,Top=20};
        window.Show();window.UpdateLayout();
        var r=field.GetRectFromCharacterIndex(1);
        var p=field.PointToScreen(new Point(r.Left+2,r.Top+r.Height*.5));
        var handle=new WindowInteropHelper(window).Handle;
        long before=Process.GetCurrentProcess().PrivateMemorySize64;
        int exact=0;
        for(int i=0;i<6;i++){
            var watch=Stopwatch.StartNew();
            var task=ScreenText.Check(handle,p,p,"cccc");
            double dispatch=watch.Elapsed.TotalMilliseconds;
            if(task==null)break;
            var loop=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(2)};
            timer.Tick+=delegate{if(task.IsCompleted || watch.ElapsedMilliseconds>5000)loop.Continue=false;};
            timer.Start();Dispatcher.PushFrame(loop);timer.Stop();
            bool match=task.IsCompleted && task.Result==field.Text;
            if(match)exact++;
            Console.WriteLine("Provider {0}, elapsed {1} ms, match {2}, caller {3:F2} ms",i,watch.ElapsedMilliseconds,match,dispatch);
        }
        Console.WriteLine("Provider exact {0}/6, private delta {1} KiB",exact,(Process.GetCurrentProcess().PrivateMemorySize64-before)/1024);
        window.Close();
        Verify(exact>=1,"source characters via Windows UI Automation");
    }
}
