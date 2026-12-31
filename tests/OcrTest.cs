using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using DrawingVisual=System.Windows.Media.DrawingVisual;
using Typeface=System.Windows.Media.Typeface;
using WpfBrushes=System.Windows.Media.Brushes;
using Rect=System.Windows.Rect;
using Point=System.Windows.Point;

static class OcrTest {
    static BitmapSource Fixture(int w,int h,bool dense=false) {
        using(var source=new Bitmap(w,h))
        using(var g=Graphics.FromImage(source))
        using(var font=new Font("Segoe UI",dense?14:28,GraphicsUnit.Pixel)) {
            g.Clear(Color.White);
            string[] lines={"Привет мир","Hello Windows","Поиск Google работает Windows","192.168.1.42   example.com   info@example.org",
                "+7 (999) 123-45-67","Текст Москва новая игра в браузере скачать видео поиск","Text and web search copy code test number settings" };
            if(dense)lines=new[]{"Добро јутро Љубљана Ћирилица Ђорђе","Dobar dan čaj žaba šuma ćirilica Đorđe",
                "Windows 125% · Снимок экрана 1920 x 1080","Запрос Lens, фрагмент, строка OCR 1234567890"};
            for(int i=0;i<lines.Length;i++)g.DrawString(lines[i],font,Brushes.Black,35,30+i*(dense?18:50));
            var data=source.LockBits(new Rectangle(0,0,w,h),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try {
                var result=BitmapSource.Create(w,h,144,144,System.Windows.Media.PixelFormats.Bgra32,null,data.Scan0,data.Stride*h,data.Stride);
                result.Freeze();
                return result;
            } finally {source.UnlockBits(data);}
        }
    }
    static void Check(bool value,string message) {
        if(!value) throw new Exception(message);
    }
    static OcrWord Word(string text,int row,double x,double y,double width) {
        return new OcrWord{Text=text,Line=row,Bounds=new Rect(x,y,width,14)};
    }

    static void ScriptCase(string primary,string peer,string expected) {
        var words=primary.Split(' ').Select((s,i)=>Word(s,0,40*i,0,36)).ToList();
        var other=peer.Split(' ').Select((s,i)=>Word(s,0,40*i,0,36)).ToList();
        var actual=string.Join(" ",LocalOcr.Merge(words,other).Select(w=>w.Text));
        Check(actual==expected,primary+" / "+peer+" -> "+actual);
    }

    static void MergeCases() {
        var label=new List<OcrWord>{Word("Status",0,12,14,46)};
        var missingCode=new List<OcrWord>{Word("Status",0,12,14,46),Word("0x83AD012F",0,68,14,82)};
        var restored=LocalOcr.Merge(label,missingCode);
        Check(restored.Count==2 && restored[1].Text=="0x83AD012F" && restored[1].Bounds==missingCode[1].Bounds,
            "Recover a complete adjacent hex code with its original coordinates");
        missingCode[1].Bounds.Offset(70,0);
        Check(LocalOcr.Merge(label,missingCode).Count==1,"Do not import a code from the next column");
        missingCode[1]=Word("0x83AD012G",0,68,14,82);
        Check(LocalOcr.Merge(label,missingCode).Count==1,"Reject an invalid literal");
        missingCode[1]=Word("0x83AD012F",0,68,14,82);
        label.Add(Word("0x83AD012F",1,68,14,82));
        Check(LocalOcr.Merge(label,missingCode).Count==2,"Do not duplicate a code assigned to a separate OCR row");
        var anchors=new List<OcrWord>{Word("Tag",0,10,0,24),Word("units",0,115,0,31)};
        var alternate=new List<OcrWord>{Word("Tag",0,10,0,24),Word("XY-86042",0,43,0,63),Word("units",0,115,0,31)};
        var sparse=LocalOcr.Merge(anchors,alternate);
        Check(sparse.Count==2 && OcrSelection.HasNumericGap(OcrSelection.Select(sparse,new Point(10,6),new Point(146,6),false)) &&
            !OcrSelection.HasNumericGap(OcrSelection.Select(sparse,new Point(25,6),new Point(146,6),false)) &&
            !OcrSelection.HasNumericGap(OcrSelection.Select(sparse,new Point(10,6),new Point(33,6),false)),
            "Only recheck holes between whole selected anchors");
        var raster=new List<OcrWord>{Word("ошибки",0,5,0,42),Word("Ох80070005",0,50,0,70),
            Word("Code",0,125,0,31),Word("OxDEADBEEF",0,250,0,90),Word("Code",1,5,22,40),Word("OxDEADBEEF",2,51,44,90)};
        LocalOcr.NormalizeHexPrefixes(raster);
        Check(raster[1].Text=="0x80070005" && raster[3].Text=="OxDEADBEEF" && raster[5].Text=="OxDEADBEEF",
            "A raster label must be next to the code on the same line");
        var ticket=new List<OcrWord>{Word("Ticket",0,0,0,44),Word("ВК-9876",0,50,0,60)};
        ticket[0].Agreed=true;
        Check(LocalOcr.LatinToken(ticket,1,"BK-9876") && !LocalOcr.LatinToken(ticket,1,"BK-9875"),
            "A Latin label helps choose the alphabet, never the number");
        ticket.Add(Word("Москва",0,120,0,65));
        Check(!LocalOcr.LatinToken(ticket,1,"BK-9876"),"Do not ignore Russian words outside the selection");
        Check(LocalOcr.HexPrefix("0х80070005:")=="0x80070005:" &&
            LocalOcr.HexPrefix("0Х00000000DEADBEAF")=="0X00000000DEADBEAF","Missing English reading in Russian prose");
        foreach(string unchanged in new[]{"1920х1080","0х1080","0х8007000З","0х80070005руб","АВ-1739","0x80070005"})
            Check(LocalOcr.HexPrefix(unchanged)==unchanged,"Changed non-literal "+unchanged);
        Check(LocalOcr.HexPrefix("OxDEADBEEF","Code")=="0xDEADBEEF" &&
            LocalOcr.HexPrefix("Ох80070005","ошибки")=="0x80070005" &&
            LocalOcr.HexPrefix("OxDEADBEEF","Name")=="OxDEADBEEF" &&
            LocalOcr.HexPrefix("OxDEADBEEF")=="OxDEADBEEF" &&
            LocalOcr.HexPrefix("OxABCDG123","Error")=="OxABCDG123","A letter O needs an explicit hex context");
        ScriptCase("Счёт АВ-17З9","C4et AB-1739","Счёт АВ-1739");
        ScriptCase("Invoice АВ-17З9","Invoice AB-1739","Invoice AB-1739");
        ScriptCase("Окно АМ-1О8О","Okho AM-1080","Окно АМ-1080");
        ScriptCase("Заказ РМ-42б","3aka3 PM-426","Заказ РМ-426");
        ScriptCase("АВ-17З9","AB-1839","АВ-17З9");
        ScriptCase("МА-О1О","MA-010","МА-О1О");
        ScriptCase("АВ-12А4","AB-1244","АВ-12А4");
        ScriptCase("АВ-17З9","AC-1739","АВ-17З9");
        ScriptCase("Error 0х80070005: Access denied.","Error 0x80070005: Access denied.","Error 0x80070005: Access denied.");
        ScriptCase("Ошибка 0ХС0000005","Owибкa 0XC0000005","Ошибка 0XC0000005");
        ScriptCase("lnvoice АВ-1739","Invoice AB-1739","lnvoice AB-1739");
        ScriptCase("Order СТ-846","Order CT-846","Order CT-846");
        ScriptCase("Leaves at 7:45 РМ.","Leaves at 7:45 PM.","Leaves at 7:45 PM.");
        ScriptCase("Arrive 10:30 АМ","Arrive 10:30 AM","Arrive 10:30 AM");
        ScriptCase("АВ-1739","AB-1739","АВ-1739");
        ScriptCase("Счёт АВ-1739","C4et AB-1739","Счёт АВ-1739");
        ScriptCase("Серия Windows АВ-1739","Cepua Windows AB-1739","Серия Windows АВ-1739");
        ScriptCase("Встреча 7:45 РМ.","Bctpe4a 7:45 PM.","Встреча 7:45 РМ.");
        ScriptCase("Экран 1920х1080","3kpah 1920x1080","Экран 1920х1080");
        ScriptCase("Мощность 12 кд","Mowhoctb 12 kg","Мощность 12 кд");
        ScriptCase("Order АВ-1739","Order AB-1738","Order АВ-1739");
        ScriptCase("Order АВ-1739","Order AC-1739","Order АВ-1739");
        ScriptCase("Error 0х80070005:","Error 0x80070006:","Error 0х80070005:");
        ScriptCase("Order РМ","Order PM","Order РМ");
        var farLabel=new List<OcrWord>{Word("Order",0,0,0,40),Word("АВ-1739",0,200,0,70)};
        var farPeer=new List<OcrWord>{Word("Order",0,0,0,40),Word("AB-1739",0,200,0,70)};
        Check(LocalOcr.Merge(farLabel,farPeer).Last().Text=="АВ-1739","Do not use a label from another column");
        var russian=new List<OcrWord>{
            Word("Поиск",0,10,20,40),Word("Goog[e",0,55,20,46),Word("работает",0,107,20,60),
            Word("v1.1.6",1,10,42,48),Word("CtrI+Shif+S",1,66,42,95),
            Word("Read",2,10,65,35),Word("text",2,82,65,34),
            Word("пате-",3,10,84,40),Word("17@example.net",3,52,84,110),
            Word("тест",4,10,106,32),Word("Google",4,47,106,50)
        };
        var latin=new List<OcrWord>{
            Word("noncK",0,10,20,40),Word("Google",0,55,20,46),Word("pa60Taet",0,107,20,60),
            Word("vl.",1,10,42,22),Word("1.6",1,35,42,23),Word("Ctrl+Shift+S",1,66,42,95),
            Word("Read",2,10,65,35),Word("the",2,51,65,24),Word("text",2,82,65,34),
            Word("name-17@example.net",3,10,84,152),
            Word("test",4,10,106,32),Word("Google",4,47,106,50),Word("Settings",5,200,106,60)
        };
        var result=LocalOcr.Merge(russian,latin);
        Check(result.Select(w=>w.Text).SequenceEqual(new[]{"Поиск","Google","работает","v1.1.6","Ctrl+Shift+S",
            "Read","the","text","name-17@example.net","тест","Google"}),"Bilingual alignment or an unanchored insertion");
        Check(result[1].Bounds==russian[1].Bounds && result[8].Bounds==latin[9].Bounds,"Aligned coordinates");
        var prose=new[]{Word("Read",2,10,65,35),Word("the",2,50,65,24),Word("guide",2,82,65,42)};
        var caps=new List<OcrWord>(prose){Word("НЕЕР",3,10,90,45)};
        var capsEnglish=new List<OcrWord>(prose){Word("HELP",3,10,90,45)};
        Check(LocalOcr.Merge(caps,capsEnglish).Last().Text=="HELP","Unambiguous Latin letter in an English frame");
        caps.Add(Word("Настройки",5,10,110,80));
        Check(LocalOcr.Merge(caps,capsEnglish).Any(w=>w.Text=="НЕЕР"),"Preserve uppercase glyphs in a mixed frame");
        caps.RemoveAt(caps.Count-1);
        caps[caps.Count-1]=Word("СМЕТА",3,10,90,45);
        capsEnglish[capsEnglish.Count-1]=Word("CMETA",3,10,90,45);
        Check(LocalOcr.Merge(caps,capsEnglish).Last().Text=="СМЕТА","Preserve ambiguous uppercase glyphs");
        var baseRow=new List<OcrWord>{Word("Up",0,10,20,23),Word("today",0,81,20,40)};
        var withPercent=new List<OcrWord>{Word("Up",0,10,20,23),Word("37%",0,38,20,37),Word("today",0,81,20,40)};
        Check(LocalOcr.Merge(baseRow,withPercent).Select(w=>w.Text).SequenceEqual(new[]{"Up","37%","today"}),
            "a percentage between two aligned words was dropped");
        withPercent[2].Text="elsewhere";
        Check(LocalOcr.Merge(baseRow,withPercent).Count==2,"unanchored number inserted");
        var failed=new TaskCompletionSource<List<OcrWord>>();
        failed.SetException(new InvalidOperationException("simulated OCR failure"));
        var surviving=Task.FromResult(latin);
        var pages=LocalOcr.SuccessfulPages(new[]{failed.Task,surviving},CancellationToken.None).GetAwaiter().GetResult();
        Check(pages.Length==1 && pages[0]==latin,"One failed language discarded the other");
        var empty=new List<OcrWord>();
        pages=LocalOcr.SuccessfulPages(new[]{Task.FromResult(empty)},CancellationToken.None).GetAwaiter().GetResult();
        Check(pages.Length==1 && pages[0].Count==0,"A completed empty frame is a usable result");
        try {
            LocalOcr.SuccessfulPages(new[]{failed.Task},CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("An OCR service failure was mistaken for empty content");
        } catch(InvalidOperationException) { }
    }

    static void SmallRaster() {
        string[] expected={"Открыть настройки приложения","Save changes and close","Поиск Google работает Windows",
            "ScreenPick v1.1.6 Ctrl+Shift+S","user_42@example.org","https://example.org/a?x=1&y=2",
            "Read the documentation before installing."};
        foreach(int px in new[]{14,18,28}) {
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen()) {
                dc.DrawRectangle(WpfBrushes.White,null,new Rect(0,0,880,340));
                for(int i=0;i<expected.Length;i++) {
                    var text=new System.Windows.Media.FormattedText(expected[i].Replace("6 Ctrl","6   Ctrl"),
                        System.Globalization.CultureInfo.InvariantCulture,System.Windows.FlowDirection.LeftToRight,
                        new Typeface("Segoe UI"),px,WpfBrushes.Black,1);
                    dc.DrawText(text,new Point(35,12+44*i));
                }
            }
            var rendered=new RenderTargetBitmap(880,340,96,96,System.Windows.Media.PixelFormats.Pbgra32);
            rendered.Render(visual);
            var bitmap=new FormatConvertedBitmap(rendered,System.Windows.Media.PixelFormats.Bgr32,null,0);
            bitmap.Freeze();
            var timer=Stopwatch.StartNew();
            var words=LocalOcr.Read(bitmap).GetAwaiter().GetResult();
            var lines=words.GroupBy(w=>w.Line).Select(row=>string.Join(" ",row.Select(w=>w.Text))).ToArray();
            Console.WriteLine("{0}px {1}/{2} exact lines in {3} ms: {4}",px,expected.Count(lines.Contains),
                expected.Length,timer.ElapsedMilliseconds,string.Join(" | ",lines));
            Check(words.Count>0 && words.All(w=>w.Bounds.Left>=0 && w.Bounds.Top>=0 &&
                w.Bounds.Right<=880 && w.Bounds.Bottom<=340),"Small text physical bounds");
        }
    }

    static Point[] HelloInterior() {
        using(var canvas=new Bitmap(540,140))
        using(var graphics=Graphics.FromImage(canvas))
        using(var font=new Font("Segoe UI",28,GraphicsUnit.Pixel))
        using(var format=StringFormat.GenericDefault) {
            format.SetMeasurableCharacterRanges(new[]{new CharacterRange(1,1),new CharacterRange(3,1)});
            var regions=graphics.MeasureCharacterRanges("Hello Windows",font,new RectangleF(35,80,500,50),format);
            try {
                return regions.Select(region=>{
                    var b=region.GetBounds(graphics);
                    return new Point(b.Left+b.Width*.5,b.Top+b.Height*.5);
                }).ToArray();
            } finally {
                foreach(var region in regions)region.Dispose();
            }
        }
    }

    [STAThread] static void Main(string[] args) {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        MergeCases();
        Console.WriteLine("Bilingual alignment and independent OCR failures passed.");
        if(args.Contains("--merge-only"))return;
        Console.WriteLine(LocalOcr.Languages);
        if(LocalOcr.Languages.Split(',').Select(language=>language.Trim().Split('-')[0]).Intersect(new[]{"ru","en"}).Count()!=2) {
            Console.WriteLine("SKIP bilingual fixtures require Windows OCR packages for Russian and English.");
            return;
        }
        SmallRaster();
        var dense=LocalOcr.Read(Fixture(570,150,true)).GetAwaiter().GetResult();
        Check(dense.Count>0 && dense.All(w=>w.Bounds.Top>=0 && w.Bounds.Right<=570),"dense bounds");
        Console.WriteLine("Dense text and Serbian, 14px: "+OcrSelection.Join(dense));
        var range=HelloInterior();
        foreach(var size in new[]{new Size(920,420),new Size(1920,1080),new Size(12500,420),new Size(3840,2160)}) {
            var image=Fixture(size.Width,size.Height);
            var timer=Stopwatch.StartNew();
            var words=LocalOcr.Read(image).GetAwaiter().GetResult();
            Console.WriteLine("{0}x{1} {2} ms",image.PixelWidth,image.PixelHeight,timer.ElapsedMilliseconds);
            var text=OcrSelection.Join(words);
            Check(text.Contains("Привет мир") && text.Contains("Hello Windows") && text.Contains("Поиск Google работает Windows"),text);
            Check(text.Contains("новая игра в браузере") && text.Contains("Text and web search") && text.Contains("example.com"),text);
            Check(LocalOcr.SensitiveBounds(words).Count==3,"Expected one IP, one email and one phone");
            var phone=words.First(w=>w.Text.Contains("999")).Bounds;
            var click=new Point(phone.X+1,phone.Y+1);
            Check(OcrSelection.Join(OcrSelection.Select(words,click,click,false))=="+7 (999) 123-45-67","Phone click");
            var hello=words.First(w=>w.Text=="Hello").Bounds;
            Check(hello.X>=30 && hello.X<=50 && hello.Y>=80 && hello.Y<=100,"Coordinates should use source pixels");
            var a=range[0];
            var b=range[1];
            Check(OcrSelection.Join(OcrSelection.Select(words,a,b,false))=="ell","Forward character drag");
            Check(OcrSelection.Join(OcrSelection.Select(words,b,a,false))=="ell","Reverse character drag");
            Check(OcrSelection.Join(OcrSelection.Select(words,a,b,true))=="Hello","Whole word drag");
            Check(OcrSelection.Hit(words,new Point(0,0))<0,"Blank hit");
        }
        Console.WriteLine("OCR passed: RU, EN, mixed, objects, masking, physical coordinates, selection.");
    }
}
