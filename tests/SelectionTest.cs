using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class SelectionTest {
    static int passed,cases;
    static void Check(bool pass,string label){
        cases++;
        if(pass)passed++;
        Console.WriteLine("{0} {1}",pass?"PASS":"FAIL",label);
    }

    static OcrWord Word(string text,int line,double x,double y,double width,double height=18){
        return new OcrWord{Text=text,Line=line,Bounds=new Rect(x,y,width,height)};
    }

    static string Select(IList<OcrWord> words,Point start,Point end,bool whole=false,Rect? screen=null,Rect? target=null){
        return OcrSelection.Readable(OcrSelection.Select(words,start,end,whole,screen,target));
    }

    static void Both(IList<OcrWord> words,Point a,Point b,string expected,string label,bool whole=false){
        Check(Select(words,a,b,whole)==expected,label+" forward");
        Check(Select(words,b,a,whole)==expected,label+" reverse");
    }

    static void Layout(){
        var mono=new[]{Word("Сила",0,20,0,48,14),Word("света",0,86,0,60,14)};
        Check(OcrSelection.Join(mono)=="Сила света","one space between wide monospaced words");
        mono[1].Bounds.Offset(24,0);
        Check(OcrSelection.Join(mono).Contains("   "),"keep the physical gap between columns");
        var narrow=new[]{Word("first",0,10,0,27,14),Word("next",0,55,0,22,14)};
        Check(OcrSelection.Join(narrow).Contains("   "),"do not compress spacing in a narrow face");
        var left=new Point(24,26);
        var next=new Point(24,53);
        var page=new[]{Word("Beta",4,20,45,48),Word("MENU",1,240,33,52),Word("Alpha",6,20,18,52),
            Word("column",6,240,18,65)};
        Both(page,left,next,"Alpha"+Environment.NewLine+"Beta","cross-row reading order excludes the other column",true);
        var withHeading=page.Concat(new[]{Word("Full page heading",2,20,35,360,9)}).ToArray();
        Both(withHeading,left,next,"Alpha"+Environment.NewLine+"Beta","range stays in a column underneath a wide heading",true);
        Check(Select(page,left,new Point(88,25),true)=="Alpha","nearby end avoids wide gap");
        var gap=new[]{Word("first",0,10,0,31),Word("next",0,60,0,35)};
        Check(Select(gap,new Point(11,5),new Point(57,5))=="first","end in gap does not pick first letter of the next word");
        Check(Select(gap,new Point(94,5),new Point(44,5))=="next","reverse endpoint in gap does not pick last letter");
        var sides=new[]{Word("left",0,1790,150,44),Word("other",1,1350,720,44),Word("right",2,1922,150,44)};
        var a=new Point(1798,155);var b=new Point(1935,155);
        var l=new Rect(0,0,1920,1080);var r=new Rect(1920,120,2560,1440);
        Check(Select(sides,a,new Point(1917,155),true,l,l)=="left","no cross-screen snap");
        string both="left"+Environment.NewLine+"right";
        Check(Select(sides,a,b,true,l,r)==both,"explicit horizontal seam includes only touched rows");
        Check(Select(sides,b,a,true,r,l)==both,"reverse explicit horizontal seam keeps reading order");
        var offset=new Rect(1920,340,2560,1440);
        Check(Select(sides,a,new Point(1939,155),true,l,offset)=="left","empty slot above an offset screen does not cross");
        Check(OcrSelection.Hit(gap,new Point(8,8))<0 && OcrSelection.Hit(gap,new Point(8,8),null,true)==0,
            "ordinary and explicit text use different horizontal tolerances");
        Check(OcrSelection.Hit(gap,new Point(48,8))<0 && OcrSelection.Hit(gap,new Point(48,8),null,true)<0,
            "wide background stays outside text");
        Check(OcrSelection.Hit(gap,new Point(32,20))==0,"small vertical ink gap");
        Check(OcrSelection.Readable(OcrSelection.SelectArea(gap,new Rect(24,0,36,18)))=="rst",
            "rectangle picks a partial word and excludes an edge touch");
        Check(OcrSelection.SelectArea(gap,new Rect(10,17.75,31,.5)).Count==0,"vertical edge graze does not select");

        var punctuation=new[]{Word("Hello",0,0,0,40),Word(",",0,41,0,3),Word("world",0,49,0,44),Word("!",0,94,0,3)};
        Check(OcrSelection.Readable(punctuation)=="Hello, world!","attached punctuation");
        var code=new[]{"C",":","\\","Tools","\\","app","-","1",".","2",".","exe"," ", "C++"," ","&"," ","C#"};
        double x=10;
        var tokens=new List<OcrWord>();
        foreach(string token in code){
            if(token==" "){x+=7;continue;}
            tokens.Add(Word(token,0,x,0,token.Length*7));
            x+=token.Length*7+1;
        }
        Check(OcrSelection.Readable(tokens)==@"C:\Tools\app-1.2.exe C++ & C#","code and visible spacing");
        var objects=new[]{"User","user","_","42","@","example",".","org"," ","192",".","168",".","1",".","42"," ","active"};
        var masks=new List<OcrWord>();
        x=4;
        foreach(string token in objects){
            if(token==" "){x+=8;continue;}
            masks.Add(Word(token,0,x,4,token.Length*8));
            x+=token.Length*8+(token=="User"?6:1);
        }
        var sensitive=LocalOcr.SensitiveBounds(masks);
        Check(sensitive.Count==2 && sensitive[0].Left==masks[1].Bounds.Left && sensitive[0].Right==masks[7].Bounds.Right &&
            sensitive[1].Left==masks[8].Bounds.Left && sensitive[1].Right==masks[14].Bounds.Right,
            "gapped email/IP tokens use original mask offsets, unrelated words excluded");
        var paragraph=new[]{Word("This is a screenshot tool",0,20,15,218,14),Word("Sidebar",1,300,31,62,14),
            Word("with text from the screen.",2,20,36,185,14),Word("separate paragraph",3,20,90,130,14)};
        var blocks=OcrSelection.Blocks(paragraph);
        Check(blocks.Count==3 && blocks[0].Rows==2 && blocks[1].Text=="Sidebar" &&
            blocks[0].Text=="This is a screenshot tool with text from the screen.","real wrap across a parallel sidebar");
        Check(blocks.Count==3 && blocks[0].Words.SequenceEqual(new[]{paragraph[0],paragraph[2]}),
            "translation block tracks exact source words");
        var crowded=paragraph.Concat(new[]{Word("Badge",4,202,32,27,8)}).ToArray();
        Check(OcrSelection.Blocks(crowded).Count==5,"independent badge inside a union prevents merging both source rows");
        var sidebarLabels=new[]{Word("Review your account details",0,20,20,216,14),Word("account activity",1,20,40,122,14)};
        Check(OcrSelection.Blocks(sidebarLabels).Count==2,"nearby lowercase label remains separate from previous label");
        Both(paragraph,new Point(40,20),new Point(119,42),"is is a screenshot tool with text from","clipped range uses original row for wrap");
        var labels=new[]{Word("Save changes and close",0,24,20,230,20),Word("user_42@example.org",1,24,52,217,20)};
        Check(OcrSelection.Blocks(labels).Count==2 && OcrSelection.Blocks(paragraph,(a0,b0)=>false).Count==4,
            "independent technical label and caller wrap guard");
        var wrap=new[]{Word("Короткий пример текста",0,40,20,220,14),Word("на второй строке",1,40,42,120,14),
            Word("отдельный абзац",2,40,100,130,14)};
        Check(Select(wrap,new Point(41,25),new Point(185,48))=="Короткий пример текста на второй строке","end past short line");
        Both(wrap,new Point(41,25),new Point(159,48),"Короткий пример текста на второй строке","short line endpoints");
        var accents=new[]{Word("a\u0301😀z",0,10,10,60,16)};
        Both(accents,new Point(13,14),new Point(19,14),"a\u0301","combining character");
        Both(accents,new Point(32,14),new Point(42,14),"😀","surrogate pair");
    }

    sealed class Raster {
        internal BitmapSource Image;
        internal Point A,B;
        internal Rect Word;
    }
    static Raster Render(string text,int px,bool dark,int length=1,string family="Segoe UI"){
        var origin=new Point(28,26);
        var fg=dark?Brushes.White:Brushes.Black;
        var formatted=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            new Typeface(family),px,fg,1.0);
        var visual=new DrawingVisual();
        using(var dc=visual.RenderOpen()){
            dc.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,440,122));
            dc.DrawText(formatted,origin);
        }
        var bitmap=new RenderTargetBitmap(440,122,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var gray=new FormatConvertedBitmap(bitmap,PixelFormats.Gray8,null,0);gray.Freeze();
        var bounds=formatted.BuildGeometry(origin).Bounds;
        var cells=formatted.BuildHighlightGeometry(origin,0,length).Bounds;
        return new Raster{Image=gray,Word=bounds,A=new Point(Math.Max(bounds.Left+.1,cells.Left+cells.Width*.11),bounds.Top+bounds.Height*.5),
            B=new Point(cells.Left+cells.Width*.84,bounds.Top+bounds.Height*.5)};
    }

    static void ZeroTests(){
        foreach(bool dark in new[]{false,true}){
            foreach(string text in new[]{"БК-5О52","БК-5052"}){
                var sample=text.Contains("О")?Render(text,15,dark,1,"Consolas"):Render(text,17,dark,1,"Lucida Console");
                var pixels=new byte[sample.Image.PixelWidth*sample.Image.PixelHeight];
                sample.Image.CopyPixels(pixels,sample.Image.PixelWidth,0);
                var id=new OcrWord{Text="БК-5О52",Bounds=sample.Word};
                OcrSelection.MeasureGlyphs(new[]{id},pixels,sample.Image.PixelWidth,sample.Image.PixelHeight,1,1);
                Check(OcrAgreement.LineToken(sample.Image,id,"БК-5052",.99f,false,false,()=>true)==text,
                    "Distinguish a small hollow О from a narrow zero in "+text);
            }
        }
        foreach(var text in new[]{"ТК-2О54","ТК-2054"}){
            var raster=Render(text,32,false,1,"Arial");
            int width=raster.Image.PixelWidth,height=raster.Image.PixelHeight;
            var pixels=new byte[width*height];
            raster.Image.CopyPixels(pixels,width,0);
            var w=new OcrWord{Text="ТК-2О54",Bounds=raster.Word};
            OcrSelection.MeasureGlyphs(new[]{w},pixels,width,height,1,1);
            Check(w.GlyphEdges!=null && OcrAgreement.IdDigits(w,"ТК-2054")==text,
                "Protect a round Cyrillic letter but allow a narrow zero in "+text);
        }
        foreach(int px in new[]{16,22,28})
        foreach(bool dark in new[]{true,false}){
            foreach(var text in new[]{"48023","48е23","48e23","48623","48923","48823","48О23","48E23"}){
                var raster=Render(text,px,dark,1,"Consolas");
                int width=raster.Image.PixelWidth,height=raster.Image.PixelHeight;
                var pixels=new byte[width*height];
                raster.Image.CopyPixels(pixels,width,0);
                foreach(char suspect in new[]{'е','9'})
                foreach(bool rotated in new[]{false,true}){
                    var w=new OcrWord{Text="48"+suspect+"23",Bounds=raster.Word,Rotated=rotated};
                    OcrSelection.MeasureGlyphs(new[]{w},pixels,width,height,1,1);
                    Check((w.ZeroCandidate??w.Text)=="48023" == (text=="48023"),
                        "slashed zero "+px+"px "+text+" as "+suspect+", rotated="+rotated+" -> "+(w.ZeroCandidate??w.Text));
                    if(suspect=='9')Check(w.Text=="48923","No digit substitution without a second reading");
                }
            }
        }
    }

    static void RasterTests(bool live){
        foreach(var scan in new[]{
            new{Text="Wi",Px=64,Dark=false,Count=1,Font="Segoe UI"},
            new{Text="iW",Px=26,Dark=true,Count=1,Font="Segoe UI"},
            new{Text="iiiWWW",Px=26,Dark=false,Count=3,Font="Segoe UI"},
            new{Text="Шили",Px=18,Dark=true,Count=1,Font="Segoe UI"},
            new{Text="wide",Px=14,Dark=false,Count=1,Font="Consolas"}
        }){
            var raster=Render(scan.Text,scan.Px,scan.Dark,scan.Count,scan.Font);
            var w=new OcrWord{Text=scan.Text,Line=0,Bounds=raster.Word};
            if(live){
                var recognized=LocalOcr.Read(raster.Image).GetAwaiter().GetResult();
                if(recognized.Count!=1 || recognized[0].Text!=scan.Text){
                    Console.WriteLine("OCR {0}px {1}: {2}",scan.Px,scan.Text,OcrSelection.Join(recognized));
                    Check(false,"exact OCR input "+scan.Text);
                    continue;
                }
                w=recognized[0];
            }else{
                var pixels=new byte[raster.Image.PixelWidth*raster.Image.PixelHeight];
                raster.Image.CopyPixels(pixels,raster.Image.PixelWidth,0);
                OcrSelection.MeasureGlyphs(new[]{w},pixels,raster.Image.PixelWidth,raster.Image.PixelHeight,1,1);
            }
            OcrWord[] row={w};
            Console.WriteLine("{0}: bounds {1}, x {2:F1}:{3:F1}, edges [{4}], picked '{5}'",scan.Text,w.Bounds,
                raster.A.X,raster.B.X,w.GlyphEdges==null?"uniform":string.Join(",",w.GlyphEdges.Select(e=>e.ToString("F2"))),
                Select(row,raster.A,raster.B));
            Both(row,raster.A,raster.B,scan.Text.Substring(0,scan.Count),scan.Font+" "+scan.Px+"px "+scan.Text);
            Both(row,raster.A,raster.B,scan.Text,"whole word "+scan.Text,true);
            if(live && w.Rotated)
                Check(OcrSelection.Hit(row,new Point(raster.Word.Left+2,raster.Word.Bottom+5))<0,
                    "background below a deskewed word stays outside text "+scan.Text);
        }
    }

    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        try{
            if(args.Contains("--ocr")){
                if(string.IsNullOrWhiteSpace(LocalOcr.Languages)){Console.WriteLine("SKIP no Windows OCR languages");return 0;}
                RasterTests(true);
            }else{Layout();RasterTests(false);ZeroTests();}
            Console.WriteLine("Selection exact {0}/{1}",passed,cases);
            return passed==cases?0:1;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
