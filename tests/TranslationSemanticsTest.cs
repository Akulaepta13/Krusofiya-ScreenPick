using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

#if SEMANTICS_TEST
static class TranslationSemanticsTest {
    [STAThread] static int Main(){
        return Motion.CheckTranslationSemantics(true)==0?0:1;
    }
}
#endif
sealed partial class Motion {
    static OcrSelection.Block Evidence(string text,double x,double y,double w=114,int rows=1){
        return new OcrSelection.Block{Text=text,Bounds=new Rect(x,y,w,rows*18),Rows=rows,RowHeight=18};
    }
    internal static int CheckTranslationSemantics(bool report=false){
        int failed=0,checks=0;
        Action<string,bool> check=(name,pass)=>{
            checks++;
            if(!pass)failed++;
            if(report || !pass)Console.WriteLine((pass?"PASS ":"FAIL ")+name);
        };
        check("damaged decimal series and unit symbols stay in the original",
            new[]{"О э.ээ э.ээ э.ээ","э.Э5 э.Э5","О э.98","⊕ X.XX x.xx","-8,17 мб","23.51 фт","0.10 кб/с"}
                .All(s=>!NeedsTranslation(s,"en") && !NeedsTranslation(s,"ru")));
        check("readout protection leaves prose and labels eligible",
            new[]{"О программе","Показания 0.00 0.00","В 2025 году","12,50 в месяц","1.02 года","Новое значение"}
                .All(s=>NeedsTranslation(s,"en")) && NeedsTranslation("Compare 2.3 and 1.2","ru") &&
                NeedsTranslation("Oh oh oh","ru"));
        var screen=new[]{
            Evidence("What is IAM?",20,30),Evidence("What is API?",20,57),Evidence("What is SSH?",20,84),
            Evidence("What is NATO?",484,30),Evidence("What is NATO?",20,314),Evidence("What is UN?",20,341),
            Evidence("What is EU?",20,368),Evidence("What is MRI?",484,60),Evidence("SAVE ALL CHANGES NOW",20,114,210),
            Evidence("What is QZX?",800,28),Evidence("Use RiverPort",800,65)
        }.ToList();
        var responses=new[]{"Что такое ИАМ?","Что такое API?","Что такое SSH?","Что такое НАТО?",
            "Что такое НАТО?","Что такое ООН?","Что такое ЕС?","Что такое МРТ?","СОХРАНИТЬ ВСЕ ИЗМЕНЕНИЯ",
            "Что такое КЬЮЗЭКС?","Используйте RiverPort"};
        var expected=(string[])responses.Clone();expected[0]="Что такое IAM?";
        var view=ScreenTerms(screen,responses);
        check("singleton strong navigation",view[0]==expected[0]);
        check("unrelated column and civic section",view.Skip(1).SequenceEqual(expected.Skip(1)));
        check("raw reply and isolated ambiguous case",responses[0]=="Что такое ИАМ?" && ScreenTerms(screen.Take(1).ToList(),new[]{responses[0]})[0]==responses[0]);
        check("one supporting neighbour is insufficient",ScreenTerms(screen.Take(2).ToList(),responses.Take(2).ToArray())[0]==responses[0]);

        var terms=new[]{
            Evidence("What is SASE?",30,38),Evidence("The networks use SASE to connect sites; SASE also controls access.",30,76,320,2),
            Evidence("We use SASE to decide which users can connect.",32,133,320,2),
            Evidence("What is RAM?",420,44),Evidence("The processor uses more RAM when the cache is full.",20,234,318,2),
            Evidence("This RAM grazes freely beside the other animals.",420,84,320,2)
        }.ToList();
        var termReplies=new[]{"Что такое САСЭ?","Сети используют SASE для связи. САСЭ также управляет доступом.",null,
            "Что такое РАМ?","Процессор использует больше RAM, когда кэш заполнен.","Этот баран пасётся рядом с другими животными."};
        var stable=ScreenTerms(terms,termReplies);
        check("one paragraph and its menu use consistent terms",stable[0]=="Что такое SASE?" &&
            stable[1]=="Сети используют SASE для связи. SASE также управляет доступом.");
        check("same letters in an unrelated role",stable[3]==termReplies[3]);
        termReplies[2]="САСЭ помогает определить, кто может подключиться.";
        check("late local disagreement restores raw replies",ScreenTerms(terms,termReplies).SequenceEqual(termReplies));

        const string values="Plan for node-7: €12,50 and 3.5 GB at user_42@example.org with [[12345678]].";
        var block=Evidence(values,30,40,440);
        var batch=TranslationBatches(new List<OcrSelection.Block>{block},new string[1]).Single();
        var part=batch.Parts.Single();
        var prohibited=new[]{"node-7","€12,50","3.5 GB","user_42@example.org","[[12345678]]"};
        check("protected values absent from both wire projections",prohibited.All(v=>!part.Text.Contains(v) &&
            !Uri.UnescapeDataString(TranslationUrl(batch.Phrase,"ru")).Contains(v)));
        check("protected values restored exactly",part.Restore(part.Text)==values);
        const string link="docs.example.org:8080/guide/start?section=one#two";
        var reference=TranslationBatches(new List<OcrSelection.Block>{Evidence("Read "+link+" today",5,5)},new string[1]).Single().Parts.Single();
        check("schemeless links preserve their path and query",
            Technical("example.org/guide") && !reference.Text.Contains("guide") && !reference.Text.Contains("section") &&
            reference.Restore(reference.Text)=="Read "+link+" today" && !Preserved("See example.org/guide","См. example.org/гид"));
        check("tag exchange refused",!part.Literals.ContainsValue("node-7")?false:part.Restore(
            part.Text.Replace(part.Literals.First(p=>p.Value=="node-7").Key,"#hold#")
                .Replace(part.Literals.First(p=>p.Value=="user_42@example.org").Key,part.Literals.First(p=>p.Value=="node-7").Key)
                .Replace("#hold#",part.Literals.First(p=>p.Value=="user_42@example.org").Key))==null);
        check("decimal typography and units are validated after assembly",
            !Preserved("Value €12,50 and 3.5 GB","Значение €12.50 и 3,5 MB") &&
            Preserved("Value €12,50 and 3.5 GB","Значение €12,50 и 3.5 GB"));
        check("greeting and native language with a product",NeedsTranslation("Willkommen, Ирина","ru") &&
            NeedsTranslation("Добро пожаловать, Riley","en") && !NeedsTranslation("Книга по Linux","ru"));
        var salutation=TranslationBatches(new List<OcrSelection.Block>{Evidence("Willkommen, Ирина",0,20)},new string[1]).Single().Parts.Single();
        check("greeting recipient stays local",!salutation.Text.Contains("Ирина") && salutation.Restore(salutation.Text)=="Willkommen, Ирина");
        Console.WriteLine("Translation semantics {0}/{1}",checks-failed,checks);

        var reply=new GoogleReply{sentences=new[]{
            new GoogleReply.Sentence{orig="First label\n",trans="Первая подпись\n"},
            new GoogleReply.Sentence{orig="Unknown prior text\n",trans="Чужой фрагмент\n"},
            new GoogleReply.Sentence{orig="Last label",trans="Последняя подпись"}}};
        var lines=GoogleLines(reply,new[]{"First label","Second label","Last label"});
        check("late malformed direct reply cannot lose or shift the exact prefix",
            lines!=null && lines[0]=="Первая подпись" && lines[1]==null && lines[2]==null);
        const string repeatedInstruction="Read the guide for chapter 27.";
        var repeated=new[]{Evidence("Opening",0,0),Evidence("Opening",320,0),
            Evidence(repeatedInstruction,0,50),Evidence(repeatedInstruction,0,110)}.ToList();
        var groups=TranslationBatches(repeated,new string[repeated.Count]).SelectMany(b=>b.Parts).ToList();
        check("ambiguous captions stay separate, exact safe prose is reused",
            groups.Select(p=>p.Block).OrderBy(i=>i).SequenceEqual(new[]{0,1,2}));
        var frame=BitmapSource.Create(1520,240,96,96,PixelFormats.Bgr32,null,new byte[1520*240*4],1520*4);
        frame.Freeze();
        var chrome=new[]{
            Evidence("Personal tab",835,10),Evidence("Another tab",1055,10),
            Evidence("https://example.org/account?id=13",940,37,290),
            Evidence("Public heading",885,105),Evidence("Read the guide before closing.",885,146,360)
        };
        var words=chrome.Select((b,i)=>new OcrWord{Text=b.Text,Line=i,Bounds=b.Bounds}).ToList();
        string[] local;
        var page=TranslationBlocks(words,"ru",out local,false,frame);
        var sent=TranslationBatches(page,local).SelectMany(b=>b.Parts).Select(p=>p.Text).ToArray();
        check("browser tabs on a right-hand monitor stay local",
            !sent.Any(s=>s.Contains("tab") || s.Contains("example.org")) &&
            sent.Contains("Public heading") && sent.Contains("Read the guide before closing."));
        var code=new[]{Evidence("result",10,10,44),Evidence("\"an example\"",84,10,114),
            Evidence("height",10,50,44),Evidence("120",84,50,32),
            Evidence("Price",10,90,44),Evidence("240",84,90,32)}.ToList();
        foreach(bool dark in new[]{true,false}){
            var sample=Enumerable.Repeat(dark?0:0xffffff,220*130).ToArray();
            foreach(int y in new[]{17,22,57,62,97})
                for(int x=64;x<74;x++)sample[y*220+x]=dark?0xffffff:0;
            var image=BitmapSource.Create(220,130,96,96,PixelFormats.Bgr32,null,sample,220*4);
            image.Freeze();
            var preserved=PrivateScreenBlocks(code,image);
            check("assignment with missing operator retains identifier and literal, price row stays eligible",
                  preserved.SetEquals(code.Take(4)));
        }
        if(!report && failed!=0)throw new Exception("Translation semantics regressions");
        return failed;
    }
}
