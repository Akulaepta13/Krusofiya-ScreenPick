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
        Verify(ScreenText.Match("Goog1e","Google")=="Google" && ScreenText.Match("Google","Goog1e")=="Goog1e","visible 1/l");
        Verify(ScreenText.Match("link","lint")==null && ScreenText.Match("line","line\u200b")==null,"different text or hidden character");
        Verify(!ScreenText.Aligned(new Rect(10,20,55,12),new Rect(6,20,77,12)) &&
            !ScreenText.Aligned(new Rect(10,20,55,12),new Rect(10,40,55,12)),"incorrect source geometry");
        var pending=new System.Threading.Tasks.TaskCompletionSource<string>();
        var timeout=ScreenText.WithinBudget(pending.Task);
        Verify(timeout.Wait(2000) && timeout.Result==null,"provider budget");
        pending.SetResult("late");
        Verify(timeout.Result==null,"late provider changed the output");
        var lines=new[]{Row("Короткий пример текста",0,40,20,220),Row("на второй строке",1,40,42,120),
            Row("отдельный абзац",2,40,100,130)};
        var p=new Point(41,25);var q=new Point(185,48);
        var selected=OcrSelection.Readable(OcrSelection.Select(lines,p,q,false));
        Verify(selected=="Короткий пример текста на второй строке","end just past short line");
        Verify(OcrSelection.Readable(lines)==selected+Environment.NewLine+"отдельный абзац","paragraph");
        Verify(OcrSelection.Hit(lines,new Point(90,18))==0 && OcrSelection.Hit(lines,new Point(38,25))<0,"vertical hit tolerance");
        var menu=new[]{"Open review","Export changes","Audit","View files","README.ru.md","Win+Shift+S","user/project","Книга на русском","New version"};
        string[] local;
        var blocks=TranslationBlocks(menu.Select((s,i)=>Row(s,i,20,i*40,132)).ToList(),"ru",out local);
        Verify(blocks.Count==5 && local.All(label=>label==null) &&
            blocks.Select(block=>block.Text).SequenceEqual(menu.Take(4).Concat(menu.Skip(8))),"ordinary labels and technical text");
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

    static string ProviderRead(Window window,Rect[] boxes,string value,int sample=-1){
        var watch=Stopwatch.StartNew();
        var task=ScreenText.Check(new WindowInteropHelper(window).Handle,boxes,value.Split(' '),value);
        long observed=task.IsCompleted?watch.ElapsedMilliseconds:-1;
        // A timed-out read still owns the UIA worker. Pump the dispatcher until it exits
        // so the next independent sample doesn't count a busy rejection as another read.
        if(observed<0 || ScreenText.IsReading){
            var loop=new DispatcherFrame();
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(3)};
            timer.Tick+=delegate{
                if(task.IsCompleted && observed<0)observed=watch.ElapsedMilliseconds;
                if((observed>=0 && !ScreenText.IsReading) || watch.ElapsedMilliseconds>2000)loop.Continue=false;
            };
            timer.Start();Dispatcher.PushFrame(loop);timer.Stop();
        }
        Verify(task.IsCompleted,"provider stalled the UI");
        Verify(!ScreenText.IsReading,"UI Automation worker did not finish");
        if(sample>=0)Console.WriteLine("UIA {0} ({1}): {2}, observed by {3} ms, idle by {4} ms, budget {5} ms",
            sample+1,sample==0?"cold":"repeat",task.Result==null?"no correction":"source returned",
            observed,watch.ElapsedMilliseconds,ScreenText.Budget);
        return task.Result;
    }

    static void TestTextProvider(){
        var field=new TextBox{Text="Поиск Google работает Windows",FontSize=22,IsReadOnly=true,Padding=new Thickness(8)};
        var window=new Window{Content=field,ShowActivated=false,ShowInTaskbar=false,Width=520,Height=130,Left=20,Top=20};
        window.Show();window.UpdateLayout();
        try{
            Func<int,int,Rect> box=(start,count)=>{
                var first=field.GetRectFromCharacterIndex(start);
                var last=field.GetRectFromCharacterIndex(start+count-1,true);
                return new Rect(field.PointToScreen(first.TopLeft),field.PointToScreen(last.BottomLeft));
            };
            var partial=new[]{box(2,3),box(6,6),box(13,8),box(22,4)};
            // The first call starts UI Automation. It may time out and leave OCR intact.
            // Check that fallback separately from the six independent repeat samples.
            const string visible="иск Goog1e работает Wind",expected="иск Google работает Wind";
            string cold=ProviderRead(window,partial,visible,0);
            Verify(cold==null || cold==expected,"incorrect cold UI Automation correction");
            int exact=0;
            for(int i=1;i<=6;i++){
                string result=ProviderRead(window,partial,visible,i);
                Verify(result==null || result==expected,"incorrect UI Automation correction");
                if(result==expected)exact++;
            }
            Console.WriteLine("Visible partial provider matches {0}/6 on repeat",exact);
            Verify(exact>=4,"source characters via Windows UI Automation");
            var ink=partial.Select(b=>Rect.Inflate(b,-1,-4)).ToArray();
            Verify(ProviderRead(window,ink,"иск Goog1e работает Wind")=="иск Google работает Wind","ink inside the character bounds");
            Verify(ProviderRead(window,new[]{box(6,6)},"Goog1x")==null,"changed text");
            Verify(ProviderRead(window,new[]{box(6,6)},"Goog")==null,"larger provider range");
            Verify(ProviderRead(window,new[]{box(6,6)},"Gооgle")=="Google","Cyrillic lookalikes");
            field.Text="Поиск Goog1e работает Windows";
            window.UpdateLayout();
            Verify(ProviderRead(window,new[]{box(6,6)},"Google")=="Goog1e","literal digit");
            var hiddenArea=box(6,6);
            window.Content=new PasswordBox{Password="Goog1e",FontSize=22,Padding=new Thickness(8)};
            window.UpdateLayout();
            Verify(ProviderRead(window,new[]{hiddenArea},"Google")==null,"password field");
        }finally{window.Close();}
    }
}
