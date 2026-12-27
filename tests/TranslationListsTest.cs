using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    static void CheckColoredTags(){
        foreach(int scale in new[]{1,2}){
            var visual=new DrawingVisual();
            using(var g=visual.RenderOpen()){
                g.PushTransform(new ScaleTransform(scale,scale));
                g.DrawRectangle(Brushes.MidnightBlue,null,new Rect(0,0,420,110));
                var fills=new[]{Brushes.HotPink,Brushes.Violet,Brushes.Turquoise};
                for(int i=0;i<fills.Length;i++)
                    g.DrawRoundedRectangle(fills[i],null,new Rect(5+i*48,6,42,30),9,9);
                g.DrawRoundedRectangle(Brushes.Crimson,null,new Rect(260,60,80,33),11,11);
                g.Pop();
            }
            var frame=new RenderTargetBitmap(420*scale,110*scale,96,96,PixelFormats.Pbgra32);
            frame.Render(visual);frame.Freeze();
            var words=new[]{"Work","Art","Data"}.Select((name,i)=>
                TestTranslationWord(name,i,scale*(12+48*i),16*scale,28*scale,10*scale)).ToList();
            words.Add(TestTranslationWord("Apply",4,280*scale,69*scale,40*scale,14*scale));
            string[] local;
            var blocks=TranslationBlocks(words,"ru",out local,false,frame);
            RequireTranslation(blocks.Count==1 && blocks[0].Text=="Apply" && local[0]==null &&
                words.Count==4 && words[2].Text=="Data","unexpected tag filter at "+scale+"x: "+string.Join(" / ",blocks.Select(b=>b.Text)));
        }
        Console.WriteLine("PASS adjacent coloured tags and isolated action at two scales");
    }
    static void CheckWordmarks(){
        CheckColoredTags();
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen()){
            g.DrawRectangle(Brushes.White,null,new Rect(0,0,800,280));
            g.DrawEllipse(Brushes.OrangeRed,null,new Point(54,24),23,16);
            g.DrawRectangle(Brushes.SteelBlue,null,new Rect(213,115,68,52));
            g.DrawRectangle(Brushes.Black,null,new Rect(174,84,2,16));
            g.DrawRectangle(Brushes.Black,null,new Rect(180,84,9,16));
        }
        var frame=new RenderTargetBitmap(800,280,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();
        string[] local;
        var words=new List<OcrWord>{
            TestTranslationWord("SKYLINES",0,94,16,136,16),
            TestTranslationWord("DOWNLOAD",0,504,16,134,16),
            TestTranslationWord("LABS",1,285,116,141,48),
            TestTranslationWord("•",2,24,208,7,9),TestTranslationWord("Read the guide",2,41,204,145,15)
        };
        var blocks=TranslationBlocks(words,"ru",out local,false,frame);
        RequireTranslation(local.Contains("SKYLINES") && local.Contains("LABS") &&
            blocks.Any(b=>b.CheckedItem && b.Text=="Read the guide" && b.Bounds.Left==41),"emblem or bullet covered");
        var send=string.Join(" ",TranslationBatches(blocks,local).Select(b=>b.Phrase));
        RequireTranslation(send.Contains("DOWNLOAD") && !send.Contains("SKYLINES") && !send.Contains("LABS"),
            "emblem sent or ordinary capital letters skipped");
        var row=new[]{TestTranslationWord("Check",3,78,84,48,16),TestTranslationWord("the",3,135,84,31,16),
            TestTranslationWord("Р",3,174,84,16,16)};
        row[2].PeerText="IP";
        RequireTranslation(LatinProse(row,frame)[2].Text=="IP" && row[2].Text=="Р","lost supported initial or changed selection");
        row[2].Bounds.Offset(0,19);
        RequireTranslation(LatinProse(row,frame)[2].Text=="Р","inserted initial without visible stroke");
        RequireTranslation(NeedsTranslation("HELP?","ru") && !NeedsTranslation("RiverPort","ru") &&
            NeedsTranslation("Run RiverPort now","ru"),"wordmark protection swallowed ordinary labels or prose");
        Console.WriteLine("PASS emblems, standalone names, ordinary uppercase controls, list markers and verified initials");
    }

    static void CheckCenteredCards(){
        var visual=new DrawingVisual();
        using(var g=visual.RenderOpen()){
            g.DrawRectangle(Brushes.White,null,new Rect(0,0,800,260));
            g.DrawRectangle(new SolidColorBrush(Color.FromRgb(247,248,251)),null,new Rect(412,102,360,43));
            g.DrawEllipse(Brushes.OrangeRed,null,new Point(43,27),17,17);
            g.DrawEllipse(Brushes.White,null,new Point(43,27),9,9);
            g.DrawEllipse(Brushes.OrangeRed,null,new Point(395,27),17,11);
            g.DrawRectangle(Brushes.CornflowerBlue,null,new Rect(25,44,27,28));
        }
        var frame=new RenderTargetBitmap(800,260,96,96,PixelFormats.Pbgra32);
        frame.Render(visual);frame.Freeze();
        var words=new[]{
            TestTranslationWord("О",0,26,10,34,34),
            TestTranslationWord("Silver",0,69,18,78,18),TestTranslationWord("Forest",0,155,18,84,18),
            TestTranslationWord("Open",1,419,18,40,18),TestTranslationWord("Settings",1,465,18,64,18),
            TestTranslationWord("Unser Angebot enthält weitere",2,62,76,258,19),
            TestTranslationWord("Laufwerke zum Speichern.",3,113,114,156,18),
            TestTranslationWord("Wir haben jetzt Platz für",4,444,76,258,19),
            TestTranslationWord("Laufwerke bestellen.",5,495,107,156,18),
            TestTranslationWord("Project",6,69,48,98,18),TestTranslationWord("Menu",6,177,48,88,18),
            TestTranslationWord("Configure the next account",7,434,171,260,19),
            TestTranslationWord("Approve changes.",8,490,202,148,18)
        }.ToList();
        var blocks=TranslationListBlocks(frame,words);
        RequireTranslation(blocks.Count(b=>b.Rows==2)==1 &&
            blocks.Single(b=>b.Rows==2).Text=="Unser Angebot enthält weitere Laufwerke zum Speichern." &&
            blocks.Single(b=>b.Rows==2).Bounds.Right<420,"centred continuation crossed a card boundary");
        RequireTranslation(LayoutWordmark(frame,blocks.Single(b=>b.Text=="Silver Forest")) &&
            !LayoutWordmark(frame,blocks.Single(b=>b.Text=="Open Settings")) &&
            !LayoutWordmark(frame,blocks.Single(b=>b.Text=="Project Menu")),"wordmark or ordinary heading beside an icon");
        RequireTranslation(OcrSelection.Blocks(words).All(b=>b.Rows==1) && words[0].Text=="О",
            "screen formatting changed ordinary selection");
        Console.WriteLine("PASS centered German continuation, adjacent cards and heading beside an emblem");
    }

    static void CheckTranslationLists(){
        CheckWordmarks();
        CheckCenteredCards();
        foreach(bool dark in new[]{false,true}){
            var words=new List<OcrWord>();
            var visual=new DrawingVisual();
            var pen=new Pen(dark?Brushes.White:Brushes.Black,2);
            using(var g=visual.RenderOpen()){
                g.DrawRectangle(dark?Brushes.Black:Brushes.White,null,new Rect(0,0,960,220));
                for(int column=0;column<2;column++){
                    int left=12+480*column;
                    for(int item=0;item<3;item++){
                        int y=new[]{20,80,114}[item],line=column*5+item;
                        words.Add(TestTranslationWord("О",line,left,y-3,22,22));
                        g.DrawEllipse(null,pen,new Point(left+11,y+8),10,10);
                        g.DrawLine(pen,new Point(left+6,y+7),new Point(left+10,y+12));
                        g.DrawLine(pen,new Point(left+10,y+12),new Point(left+16,y+3));
                        int x=left+38;
                        foreach(string token in (item==0?"Use the new reading tool to manage":"Open each chapter in the selected folder").Split(' ')){
                            int width=token.Length*9;
                            words.Add(TestTranslationWord(token,line,x,y,width,16));x+=width+6;
                        }
                    }
                    var first=TestTranslationWord("уоиг",column*5+3,left+38,45,34,16);
                    first.PeerText=column==0?"your":"time";
                    words.Add(first);
                    words.Add(TestTranslationWord("reading list.",first.Line,left+78,45,87,16));
                    g.DrawEllipse(null,pen,new Point(left+11,178),10,10);
                    words.Add(TestTranslationWord("O",column*5+4,left,167,22,22));
                    words.Add(TestTranslationWord("dear",column*5+4,left+38,170,34,16));
                    words.Add(TestTranslationWord("reader",column*5+4,left+78,170,52,16));
                }
            }
            var frame=new RenderTargetBitmap(960,220,96,96,PixelFormats.Pbgra32);
            frame.Render(visual);frame.Freeze();
            var blocks=TranslationListBlocks(frame,words);
            RequireTranslation(blocks.Count==8 && blocks.Count(b=>b.Rows==2)==2 &&
                blocks.Count(b=>b.Text.StartsWith("O dear"))==2,"merged neighbours or dropped a real O");
            RequireTranslation(blocks[0].Text.EndsWith("your reading list.") && blocks[1].Text.EndsWith("уоиг reading list.") &&
                blocks.Take(6).All(b=>b.Bounds.Left%480==50 && b.Bounds.Width<420),"marker covered, crossed columns or unverified peer");
            RequireTranslation(words.Count(w=>w.Text=="О")==6 && words.Count(w=>w.Text=="уоиг")==2,
                "translation mutated the original selection");
        }
        Console.WriteLine("PASS checked lists in two columns and themes, continuations, real letters and original selection");
    }
}
