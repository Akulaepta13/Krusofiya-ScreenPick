using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

sealed partial class Motion {
    static bool LayoutWordmark(BitmapSource frame,OcrSelection.Block block){
        if(!CanSampleTranslation(frame) || block.Rows!=1 || block.Words==null ||
            block.Words.Count<1 || block.Words.Count>2)return false;
        var b=block.Bounds;
        int h=(int)b.Height;
        if(h<10 || h>128 || b.Top<0 || b.Bottom>frame.PixelHeight || b.Right>frame.PixelWidth)return false;
        bool masthead=b.Left<frame.PixelWidth*.25 && b.Top<frame.PixelHeight*.24;
        bool paired=block.Words.Count==2;
        if(paired){
            if(!masthead || block.Words.Any(word=>!Regex.IsMatch(word.Text,@"^\p{L}{2,14}[.]?$") ||
                   word.Bounds.Height<.72*h || Math.Abs(word.Bounds.Bottom-b.Bottom)>.26*h) ||
                b.Width<.56*h*block.Text.Count(char.IsLetter) ||
                block.Words[1].Bounds.Left-block.Words[0].Bounds.Right>1.55*h)return false;
        }else if(!Regex.IsMatch(block.Text,@"^[A-Z]{4,24}$") || h<40 && (!masthead || b.Width<h*block.Text.Length*.86))return false;
        int w=Math.Min((int)b.Left,Math.Min(h*4,160));
        if(w<h)return false;
        var pixels=new int[w];
        int hits=0,least=w,most=0,hollow=0;
        for(int row=1;row<=5;row++){
            frame.CopyPixels(new Int32Rect((int)b.Left-w,(int)b.Top+h*row/6,w,1),pixels,4*w,0);
            int colored=0,first=-1,last=-1,gap=0;
            for(int x=0;x<w;x++){
                if(!Saturated(pixels[x]))continue;
                if(first<0)first=x;
                else gap=Math.Max(gap,x-last-1);
                last=x;colored++;
            }
            if(first>0 && w-last-1>=.12*h && last-first<=3*h && gap>=.22*h)hollow++;
            least=Math.Min(least,colored);most=Math.Max(most,colored);
            if(colored>=w*(paired?.11:.20) && colored<w*.96)hits++;
        }
        // A flat filled rectangle next to a heading does not identify a wordmark.
        return hits>=3 && (!paired || most-least>=Math.Max(3,most*.13) || hollow>=3);
    }

    static bool WordmarkRing(BitmapSource frame,List<OcrWord> row){
        if(!CanSampleTranslation(frame) || row.Count!=3 || row[0].Text.Length!=1 ||
            "OОoо○".IndexOf(row[0].Text[0])<0)return false;
        var ring=row[0].Bounds;
        var label=Rect.Union(row[1].Bounds,row[2].Bounds);
        if(ring.Height<1.35*label.Height || ring.Height>2.3*label.Height ||
            Math.Abs(ring.Width-ring.Height)>.12*ring.Height || label.Left-ring.Right<.15*label.Height ||
            label.Left-ring.Right>1.1*label.Height || ring.Left<0 || ring.Top<0 ||
            ring.Bottom>frame.PixelHeight || ring.Right>frame.PixelWidth)return false;
        var name=row.GetRange(1,2);
        if(!LayoutWordmark(frame,new OcrSelection.Block{Text=OcrSelection.Join(name),Bounds=label,Rows=1,Words=name}))return false;
        int width=(int)ring.Width,height=(int)ring.Height;
        var strip=new int[width];
        for(int lane=2;lane<=4;lane++){
            frame.CopyPixels(new Int32Rect((int)ring.Left,(int)ring.Top+height*lane/6,width,1),strip,4*width,0);
            if(!Saturated(strip[width/7]) || Saturated(strip[width/2]) || !Saturated(strip[width*6/7]))return false;
        }
        return true;
    }

    static bool CenteredPaper(BitmapSource frame,OcrSelection.Block a,OcrSelection.Block b){
        if(!CanSampleTranslation(frame) || !OcrSelection.CenteredContinuation(a,b))return true;
        int first=(int)Math.Ceiling(a.Bounds.Bottom)+1,last=(int)Math.Ceiling(b.Bounds.Top)-1;
        if(first<0 || last>=frame.PixelHeight || last-first<2 || last-first>48)return true;
        var strip=new int[last-first+1];
        var boundaries=new int[strip.Length];
        for(int i=1;i<=3;i++){
            int x=(int)(b.Bounds.Left+i*b.Bounds.Width/4);
            if(x<0 || x>=frame.PixelWidth)return false;
            frame.CopyPixels(new Int32Rect(x,first,1,strip.Length),strip,4,0);
            for(int y=1;y<strip.Length;y++)
                if(PixelDistance(strip[y-1],strip[y])>=15 && ++boundaries[y]>=2)return false;
        }
        return true;
    }

    static bool CheckedCircle(BitmapSource frame,List<OcrWord> row){
        if(row.Count<3 || row[0].Rotated || row[0].Text.Length!=1 || "ОOоo○◉☑".IndexOf(row[0].Text[0])<0)return false;
        var box=row[0].Bounds;
        var next=row[1].Bounds;
        double gap=next.Left-box.Right;
        if(box.Height<10 || box.Height>56 || Math.Abs(box.Width-box.Height)>.18*box.Height ||
            gap<.35*box.Height || gap>1.5*box.Height || next.Height<.4*box.Height || next.Height>1.1*box.Height)return false;
        int x=(int)box.Left,y=(int)box.Top,w=(int)box.Width,h=(int)box.Height;
        if(x<0 || y<0 || x+w>frame.PixelWidth || y+h>frame.PixelHeight)return false;
        var crop=new CroppedBitmap(frame,new Int32Rect(x,y,w,h));
        var gray=new FormatConvertedBitmap(crop,PixelFormats.Gray8,null,0);
        var pixels=new byte[w*h];
        gray.CopyPixels(pixels,w,0);
        // A check contributes a separate stroke between the two sides of the ring.
        int bg=(pixels[0]+pixels[w-1]+pixels[w*h-w]+pixels[w*h-1])/4;
        int strokes=0;
        for(int i=h/3;i<2*h/3;i++){
            int runs=0;
            bool inside=false;
            for(int j=0;j<w;j++){
                bool ink=Math.Abs(pixels[i*w+j]-bg)>=42;
                if(ink && !inside)runs++;
                inside=ink;
            }
            if(runs>=3)strokes++;
        }
        return strokes>=Math.Max(2,h/8);
    }

    static bool LatinListReading(string text,string peer){
        if(Regex.IsMatch(text,@"^l[A-Z]{1,3}$"))return peer=="I"+text.Substring(1);
        if(text.Length<3)return false;
        const string shapes="аеорсухкмтнпиг[",latin="aeopcyxkmthnurl";
        for(int i=0;i<text.Length;i++){
            int index=shapes.IndexOf(text[i]);
            if(index<0 || latin[index]!=peer[i])return false;
        }
        return true;
    }

    static void CheckListSpelling(OcrSelection.Block block){
        // Continuations can be too short to establish the script until they join the list item.
        var words=block.Words;
        if(!words.Any(w=>w.PeerText!=null) || words.Count(w=>Regex.IsMatch(w.Text,@"^[a-zA-Z]{2,}[,.!?]?$"))<5 ||
            words.Any(w=>w.Text.IndexOfAny(new[]{'@','/','\\','`'})>=0 ||
                w.PeerText==null && Regex.IsMatch(w.Text,@"[А-Яа-яЁё]{2,}")))return;
        for(int i=0;i<words.Count;i++){
            var word=words[i];string peer=word.PeerText;
            if(peer==null || word.Agreed || word.Rotated || word.Text.Length!=peer.Length)continue;
            if(!LatinListReading(word.Text,peer))continue;
            if(words==block.Words)block.Words=new List<OcrWord>(words);
            block.Words[i]=new OcrWord{Text=peer,Line=word.Line,Bounds=word.Bounds,RasterSpaceBefore=word.RasterSpaceBefore};
        }
        if(words!=block.Words)block.Text=OcrSelection.Join(block.Words).Replace("-"+Environment.NewLine,"-").Replace(Environment.NewLine," ");
    }

    // A row of adjacent, differently coloured tags carries names. Leave them in the image and out of
    // automatic translation. Sample above and below the glyphs so dense lettering cannot hide the fill.
    static bool ColoredTag(BitmapSource frame,Rect box,int[] strips){
        int h=(int)box.Height,w=(int)box.Width,x=(int)box.Left;
        if(h<7 || h>40 || w<h || w>h*7 || x<0 || x+w>frame.PixelWidth)return false;
        int pad=Math.Max(2,h/4),top=(int)box.Top-pad,bottom=(int)box.Bottom+pad-1;
        if(top<0 || bottom>=frame.PixelHeight)return false;
        int left=Math.Max(0,x-9*h),width=Math.Min(frame.PixelWidth,x+w+9*h)-left;
        frame.CopyPixels(new Int32Rect(left,top,width,1),strips,width*4,0);
        int center=x-left+w/2,fill=strips[center];
        if(!Saturated(fill))return false;
        frame.CopyPixels(new Int32Rect(left,bottom,width,1),strips,width*4,width);
        for(int i=center-w/3;i<=center+w/3;i++)
            if(PixelDistance(strips[i],fill)>24 || PixelDistance(strips[width+i],fill)>24)return false;
        for(int step=-1;step<=1;step+=2){
            int length=0,other=0;
            for(int i=center+step*w/2;i>=0 && i<width;i+=step){
                int c=strips[i];
                // A continuous coloured toolbar behind one button is not a second tag.
                if(length>0 && (PixelDistance(c,other)>24 || PixelDistance(c,strips[width+i])>24)){
                    if(length>=h*1.5 && length<=7*h)return true;
                    length=0;
                }
                if(length==0){
                    if(Math.Abs(i-center)>w/2+4*h)break;
                    if(!Saturated(c) || PixelDistance(c,fill)<65 || PixelDistance(c,strips[width+i])>24)continue;
                    other=c;
                }
                length++;
            }
        }
        return false;
    }
    static bool Saturated(int pixel){
        int r=pixel>>16&255,g=pixel>>8&255,b=pixel&255;
        return Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b))>=72;
    }

    static List<OcrSelection.Block> TranslationListBlocks(BitmapSource frame,IList<OcrWord> words){
        var rows=OcrSelection.Rows(words).ToList();
        var markers=rows.Where(row=>CheckedCircle(frame,row)).ToList();
        var icons=new HashSet<OcrWord>();
        var starts=new HashSet<OcrWord>();
        // Each strip includes at most seven text heights plus nine on each side.
        var strips=CanSampleTranslation(frame)?new int[2*25*40]:null;
        foreach(var row in rows){
            if(WordmarkRing(frame,row))icons.Add(row[0]);
            if(strips!=null && row.Count<=3)for(int i=0;i<row.Count;i++){
                var w=row[i];var b=w.Bounds;
                if(w.Rotated || w.Text.Length>12 ||
                    i>0 && b.Left-row[i-1].Bounds.Right<b.Height*.7 ||
                    i+1<row.Count && row[i+1].Bounds.Left-b.Right<b.Height*.7)continue;
                if(ColoredTag(frame,b,strips))icons.Add(w);
            }
            if(row.Count<2 || row[0].Text!="•" || row[0].Bounds.Right+5>row[1].Bounds.Left)continue;
            icons.Add(row[0]);starts.Add(row[1]);
        }
        foreach(var row in markers){
            var first=row[0].Bounds;
            if(!markers.Any(other=>other!=row && Math.Abs(other[0].Bounds.Left-first.Left)<.3*first.Height &&
                Math.Abs(other[0].Bounds.Top-first.Top)<8*first.Height &&
                Math.Abs(other[1].Bounds.Left-row[1].Bounds.Left)<.4*first.Height))continue;
            icons.Add(row[0]);starts.Add(row[1]);
        }
        if(icons.Count!=0)words=words.Where(w=>!icons.Contains(w)).ToList();
        var blocks=OcrSelection.Blocks(words,(a,b)=>!starts.Contains(b.Words[0]) && !Technical(a.Text) && !Technical(b.Text) &&
            CenteredPaper(frame,a,b),paragraphs:true);
        if(icons.Count!=0)foreach(var block in blocks)if(starts.Contains(block.Words[0])){
            block.CheckedItem=true;
            CheckListSpelling(block);
        }
        return blocks;
    }
}
