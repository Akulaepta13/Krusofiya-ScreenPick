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
        check("Chinese and Japanese can be translated into both targets",
            new[]{"请在保存文件后关闭窗口。","明日の会議は午後三時に始まります。","今天有3个更新"}
                .All(s=>NeedsTranslation(s,"ru") && NeedsTranslation(s,"en")));
        check("mixed Chinese is outside the local language pair",
            !LocalSource("请打开 Windows 设置","ru") && !LocalSource("请打开 Настройки","en"));
        check("a marked Devanagari word reaches translation without admitting single characters",
            new[]{"हाँ","हूँ","खोज","파일","حفظ"}.All(s=>NeedsTranslation(s,"ru") && NeedsTranslation(s,"en")) &&
            new[]{"ह","ाँ","A","7","ⓘ","A\u0301\u0300"}.All(s=>!NeedsTranslation(s,"ru") && !NeedsTranslation(s,"en")));
        var languages=new[]{"Пожалуйста, откройте окно","Please open the door","La puerta del tren está cerrada",
            "车站的大门已经关闭了","Please take your seat","Дякуємо за відповідь"};
        var mixedPage=languages.Select((s,i)=>Evidence(s,20,i*50)).ToList();
        var kept=languages.Select(s=>NeedsTranslation(s,"ru")?null:s).ToArray();
        var requests=TranslationBatches(mixedPage,kept);
        check("group languages without losing block indices or submitting the target language",
            kept.Count(s=>s!=null)==1 && kept[0]==languages[0] && requests.Count==4 &&
            requests.Single(b=>b.Parts.Length>1).Parts.Select(p=>p.Block).SequenceEqual(new[]{1,4}) &&
            requests.SelectMany(b=>b.Parts).All(p=>p.Text==languages[p.Block]));
        check("accented and unaccented foreign text can target English",
            !NeedsTranslation("Please close the door","en") &&
            new[]{"Hola a todos","Lisez le guide","Żółty dom","Buenos días","오늘은 날씨가 좋습니다","افتح الباب","दरवाज़ा खोलें"}
                .All(s=>NeedsTranslation(s,"en")));
        var denseRows=new[]{"我们打算下周末一起乘坐火车前往海边，","如果出发前还有时间就去车站附近的书店","看一看。","这里是另一段没有关系的话。"};
        var textRows=denseRows.Select((s,i)=>new OcrWord{Text=s,Line=i,Bounds=new Rect(10,20+i*23,i==2?64:320,16)}).ToList();
        var paragraphs=OcrSelection.Blocks(textRows,paragraphs:true);
        check("continuous prose keeps natural spacing and ends at the sentence boundary",
            paragraphs.Count==2 && paragraphs[0].Rows==3 && paragraphs[0].Text==string.Concat(denseRows.Take(3)) &&
            paragraphs[1].Text==denseRows[3] && OcrSelection.Blocks(textRows).Count==4);
        var book=string.Concat(Enumerable.Repeat(string.Concat(denseRows),60));
        var chapters=TranslationBatches(new List<OcrSelection.Block>{Evidence(book,0,20)},new string[1])
            .SelectMany(b=>b.Parts).ToList();
        check("long prose splits into intact chunks and smaller retries without losing characters",
            chapters.Count>1 && chapters.All(p=>FitsTranslation(p.Wrapped)) &&
            string.Concat(chapters.SelectMany(SplitMissing).Select(p=>p.Text))==book);
        const string notice="编号AB-485有3个更新，访问https://example.org/private";
        var masked=TranslationBatches(new List<OcrSelection.Block>{Evidence(notice,0,20)},new string[1]).Single().Parts.Single();
        check("an adjacent URL, number and code stay local without hiding Chinese prose",
            masked.Text.Contains("个更新") && masked.Restore(masked.Text)==notice &&
            masked.Literals.Values.OrderBy(v=>v).SequenceEqual(new[]{"3","AB-485","https://example.org/private"}));
        check("a Latin path must not swallow the Chinese clause that follows",
            Prose("今天更新了library/http2模块的说明").Contains("模块的说明") &&
            !Prose("今天更新了library/http2模块的说明").Contains("http2"));
        const string weather="我们在2025年开始使用Model7记录每天的气温。";
        var forecast=TranslationBatches(new List<OcrSelection.Block>{Evidence(weather,0,20)},new string[1]).Single().Parts.Single();
        var year=forecast.Literals.Single(t=>t.Value=="2025").Key;
        var model=forecast.Literals.Single(t=>t.Value=="Model7").Key;
        var retry=SplitMissing(forecast).ToArray();
        check("retry a reordered year and model separately without relaxing literal checks",
            forecast.Restore("Мы использовали "+model+" с "+year+" года.")==null &&
            retry.Length==2 && retry.All(p=>p.Literals.Count==1) &&
            string.Concat(retry.Select(p=>p.Restore(p.Text)))==weather &&
            retry[0].Restore("В "+year+" году")=="В 2025 году" &&
            retry[1].Restore("мы начали использовать "+model+".")=="мы начали использовать Model7." &&
            retry[0].Restore("В "+model+" году")==null);
        const string paths="更新library/http2模块，支持Cloud/Maps查询。";
        var modules=TranslationBatches(new List<OcrSelection.Block>{Evidence(paths,0,20)},new string[1]).Single().Parts.Single();
        check("split adjacent technical names at the clause boundary",
            SplitMissing(modules).Count()==2 && string.Concat(SplitMissing(modules).Select(p=>p.Restore(p.Text)))==paths &&
            Preserved(paths,paths) && !Preserved(paths,"Обновлён library/http23, поддерживается Cloud/Maps.") &&
            !Preserved(paths,"Обновлён library/http2, поддерживается Cloud/MapsX."));
        const string manual="2031年更新library/http2模块后可以使用Cloud/Maps查询。";
        var section=TranslationBatches(new List<OcrSelection.Block>{Evidence(manual,0,20)},new string[1]).Single().Parts.Single();
        check("a leading year and two names next to Han stay masked even on a punctuation-free retry",
            section.Literals.Count==3 && section.Literals.ContainsValue("2031") && SplitMissing(section).Count()==3 &&
            string.Concat(SplitMissing(section).Select(p=>p.Restore(p.Text)))==manual &&
            !Preserved(manual,"В 2032 году обновили library/http2 и добавили поиск Cloud/Maps."));
        check("an identifier next to prose leaves the sentence eligible",
            Prose("Model7今天晚上会自动更新").Contains("今天晚上会自动更新") &&
            !Prose("Model7今天晚上会自动更新").Contains("Model7"));
        var compactParagraph="这个星期我们打算一起去书店，然后去公园散步。";
        check("long compact prose can reuse its last translation, labels cannot",
            !ContextDependentTranslation(Evidence(compactParagraph,0,20)) &&
            ContextDependentTranslation(Evidence("保存文件",0,20)) &&
            ContextDependentTranslation(Evidence(compactParagraph+" https://example.org/",0,20)));
        check("unchanged Chinese is not a successful translation",
            UntranslatedProse(new TranslationPart{Text="保存文件",Value="保存文件"},"ru") &&
            !UntranslatedProse(new TranslationPart{Text="保存文件",Value="Save file"},"en"));
        check("retry unchanged Hangul, Arabic and Devanagari, including short labels",
            new[]{"파일을 저장하세요","احفظ الملف","फ़ाइल सहेजें","हाँ","저장","حفظ"}.All(s=>
                UntranslatedProse(new TranslationPart{Text=s,Value=s},"ru") &&
                UntranslatedProse(new TranslationPart{Text=s,Value=s},"en") &&
                !UntranslatedProse(new TranslationPart{Text=s,Value="Save"},"en")));
        check("keep a translated sentence with a retained name and an unchanged Latin label",
            !UntranslatedProse(new TranslationPart{Text="서울 날씨",Value="Погода в 서울"},"ru") &&
            !UntranslatedProse(new TranslationPart{Text="API",Value="API"},"ru"));
        check("written hours may become equivalent clock times",
            Preserved("明日の会議は午後三時に始まります","Завтрашняя встреча начнется в 15:00.") &&
            Preserved("上午九点开门","Открываемся в 09:00.") &&
            Preserved("午後十一時に出発","Leave at 11 PM.") &&
            Preserved("下午两点开始","Starts at 2:00 p.m."));
        check("reject changed hours, partial times and invented digits",
            !Preserved("午後三時に集合","Meet at 3:00.") && !Preserved("午前九時","В 19:00") &&
            !Preserved("下午三点半","В 15:00") && !Preserved("午後六時三十分","В 18:00") &&
            !Preserved("午前十時","В 10:30") && !Preserved("午前十時","В 10:00, зал 8") &&
            !Preserved("午後一時","Цена 13,00") && !Preserved("午後八時","В 20:00:14"));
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

        var reply=new GoogleReply{sentences=new[]{
            new GoogleReply.Sentence{orig="First label\n",trans="Первая подпись\n"},
            new GoogleReply.Sentence{orig="Unknown prior text\n",trans="Чужой фрагмент\n"},
            new GoogleReply.Sentence{orig="Last label",trans="Последняя подпись"}}};
        var lines=GoogleLines(reply,new[]{"First label","Second label","Last label"});
        check("late malformed direct reply cannot lose or shift the exact prefix",
            lines!=null && lines[0]=="Первая подпись" && lines[1]==null && lines[2]==null);
        var merged=new GoogleReply{sentences=new[]{
            new GoogleReply.Sentence{orig="早上好\n欢迎回来\n",trans="Доброе утро\nС возвращением\n"},
            new GoogleReply.Sentence{orig="明天见",trans="До завтра"}}};
        var originals=new[]{"早上好","欢迎回来","明天见"};
        check("several lines in a response followed by a separate pair",
            GoogleLines(merged,originals).SequenceEqual(new[]{"Доброе утро","С возвращением","До завтра"}));
        merged.sentences[0].trans="Объединённая строка\n";
        check("merged lines do not move the next translation",GoogleLines(merged,originals)==null);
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
        Console.WriteLine("Translation semantics {0}/{1}",checks-failed,checks);
        if(!report && failed!=0)throw new Exception("Translation semantics regressions");
        return failed;
    }
}
