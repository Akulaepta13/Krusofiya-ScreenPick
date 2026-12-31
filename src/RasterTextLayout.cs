using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class RasterTextLayout {
    // Only fill internal gaps between selected words, with an independent reading of
    // the same pixels. Every anchor and every digit seen by Windows must still agree.
    internal static List<OcrWord> RecoverNumbers(BitmapSource frame,List<OcrWord> selected,CancellationToken token){
        var area=selected.Aggregate(Rect.Empty,(box,w)=>Rect.Union(box,w.Bounds));
        if(area.Width>780 || area.Height>60)return selected;
        area.Inflate(0,2);
        var line=PaddleOcr.ReadLine(frame,area,token);
        if(line==null || line.Confidence<.95f)return selected;
        var raster=Words(frame,line,selected[0].Line);
        int at=0;
        for(int index=0;index<selected.Count;index++){
            var item=selected[index];
            var anchor=item.SliceSource??item;
            if(at>=raster.Count || !string.Equals(anchor.Text,raster[at].Text,StringComparison.OrdinalIgnoreCase) ||
                Math.Abs(anchor.Bounds.Left-raster[at].Bounds.Left)>area.Height*.4 ||
                Math.Abs(anchor.Bounds.Right-raster[at].Bounds.Right)>area.Height*.4)return selected;
            at++;
            if(index+1==selected.Count || anchor.GapAfter==null)continue;
            if(at>=raster.Count)return selected;
            var missing=raster[at++];
            string hint=anchor.GapAfter;
            if(hint.Length!=missing.Text.Length || !Regex.IsMatch(missing.Text,@"^(?:[A-ZА-ЯЁ]{2,8}-)?[0-9]{3,}$") ||
                missing.Bounds.Left<anchor.Bounds.Right || missing.Bounds.Right>selected[index+1].Bounds.Left)
                return selected;
            int prefix=missing.Text.IndexOf('-')+1;
            if(prefix>0 && hint.Substring(0,prefix)!=missing.Text.Substring(0,prefix) &&
                !OcrAgreement.SameLatinShapes(missing.Text.Substring(0,prefix),hint.Substring(0,prefix)))return selected;
            for(int i=prefix;i<hint.Length;i++)
                if(hint[i]!=missing.Text[i] && !(missing.Text[i]=='0' && "Ooe".Contains(hint[i])) &&
                    !(missing.Text[i]=='1' && "Il".Contains(hint[i])))return selected;
        }
        return at==raster.Count?raster:selected;
    }

    internal static List<OcrWord> Words(BitmapSource frozen,PaddleLine line,int lineNumber){
        var words=new List<OcrWord>();
        if(frozen==null || line==null || line.Glyphs==null || line.ContentBounds.IsEmpty)return words;
        var area=line.ContentBounds;
        area.Inflate(0,2);
        area.Intersect(line.Bounds);
        area.Intersect(new Rect(0,0,frozen.PixelWidth,frozen.PixelHeight));
        if(area.IsEmpty || area.Width>1600 || area.Height>120)return words;
        int x=(int)Math.Floor(area.Left),y=(int)Math.Floor(area.Top);
        int width=(int)Math.Ceiling(area.Right)-x,height=(int)Math.Ceiling(area.Bottom)-y;
        if(width<2 || height<4)return words;
        var crop=new CroppedBitmap(frozen,new Int32Rect(x,y,width,height));
        var gray=new FormatConvertedBitmap(crop,PixelFormats.Gray8,null,0);
        var pixels=new byte[width*height];
        gray.CopyPixels(pixels,width,0);
        int top,bottom;
        var projection=Projection(pixels,width,height,out top,out bottom);
        int first=Array.FindIndex(projection,n=>n>0),last=Array.FindLastIndex(projection,n=>n>0)+1;
        if(first<0 || bottom-top<3)return words;

        var glyphs=new List<PaddleGlyph>();
        var spaces=new List<bool>();
        bool space=false;
        foreach(var glyph in line.Glyphs){
            if(string.IsNullOrWhiteSpace(glyph.Text)){space=true;continue;}
            if(double.IsNaN(glyph.Center) || glyph.Center<x-height*.5 || glyph.Center>x+width+height*.5 ||
                glyphs.Count>0 && glyph.Center<=glyphs[glyphs.Count-1].Center)return words;
            spaces.Add(space && glyphs.Count>0);glyphs.Add(glyph);space=false;
        }
        if(glyphs.Count==0 || glyphs.Count>last-first)return words;
        int count=glyphs.Count;
        double edgeTolerance=Math.Max(8,height*.85);
        if(Math.Abs(glyphs[0].Center-(x+first))>edgeTolerance ||
            Math.Abs(glyphs[count-1].Center-(x+last))>edgeTolerance)return words;
        var left=new int[count];var right=new int[count];
        left[0]=first;right[count-1]=last;
        double offset=Limit((first+last-glyphs[0].Center-glyphs[count-1].Center+2*x)/2,-height*.45,height*.45);
        if(!AlignRuns(projection,glyphs,spaces,x-offset,height,left,right)){
            left[0]=first;right[count-1]=last;
            for(int i=1;i<count;i++){
                double a=glyphs[i-1].Center-x+offset,b=glyphs[i].Center-x+offset;
                int low=Math.Max(left[i-1]+1,(int)Math.Floor(a));
                int high=Math.Min(last-(count-i),(int)Math.Ceiling(b));
                if(high<low){
                    low=left[i-1]+1;high=last-(count-i);
                }
                if(high<low)return words;
                int cut=Boundary(projection,low,high,(a+b)/2,spaces[i]);
                right[i-1]=cut;left[i]=cut;
                if(spaces[i]){
                    while(right[i-1]>left[i-1]+1 && projection[right[i-1]-1]==0)right[i-1]--;
                    while(left[i]<high && projection[left[i]]==0)left[i]++;
                }
            }
        }

        int supported=0;
        for(int i=0;i<count;i++){
            for(int col=left[i];col<right[i];col++){
                if(projection[col]==0)continue;
                supported++;break;
            }
        }
        if(supported*5<count*4)return words;
        int start=0;
        while(start<count){
            int end=start+1;
            while(end<count && !spaces[end])end++;
            var text=new StringBuilder();
            for(int i=start;i<end;i++)text.Append(glyphs[i].Text);
            string value=text.ToString();
            double w=right[end-1]-left[start];
            double[] edges=null;
            if(StringInfo.ParseCombiningCharacters(value).Length==end-start){
                edges=new double[end-start+1];edges[end-start]=1;
                for(int i=start+1;i<end;i++)edges[i-start]=(left[i]-left[start])/w;
            }
            words.Add(new OcrWord{Text=value,Line=lineNumber,GlyphEdges=edges,RasterSpaceBefore=start>0,
                Bounds=new Rect(x+left[start],y+top,w,bottom-top)});
            start=end;
        }
        return words;
    }

    static double Limit(double value,double min,double max){return Math.Max(min,Math.Min(max,value));}

    static bool AlignRuns(int[] projection,List<PaddleGlyph> glyphs,List<bool> spaces,double offset,int height,int[] left,int[] right){
        int count=0,col=0;
        while(col<projection.Length){
            if(projection[col]==0){col++;continue;}
            int start=col++;
            while(col<projection.Length && projection[col]>0)col++;
            if(count>=glyphs.Count || Math.Abs(glyphs[count].Center-offset-(start+col)*.5)>height*.5)return false;
            left[count]=start;right[count++]=col;
        }
        if(count!=glyphs.Count)return false;
        for(int i=1;i<count;i++){
            if(!spaces[i])right[i-1]=left[i]=(right[i-1]+left[i])/2;
        }
        return true;
    }

    static int[] Projection(byte[] pixels,int width,int height,out int top,out int bottom){
        var projection=new int[width];
        top=height;bottom=0;
        for(int x=0;x<width;x++){
            int upper=(pixels[x]+pixels[width+x])/2,lower=(pixels[(height-2)*width+x]+pixels[(height-1)*width+x])/2;
            for(int y=0;y<height;y++){
                int brightness=pixels[y*width+x];
                int difference=Math.Min(Math.Abs(brightness-upper),Math.Abs(brightness-lower));
                if(difference<35)continue;
                projection[x]++;
                top=Math.Min(top,y);bottom=Math.Max(bottom,y+1);
            }
        }
        return projection;
    }

    static int Boundary(int[] projection,int low,int high,double center,bool space){
        int best=low;double bestCost=double.PositiveInfinity;
        for(int cut=low;cut<=high;cut++){
            int before=projection[cut-1],after=projection[cut];
            double cost=Math.Abs(cut-center)+(before+after)*(space?2:.85);
            if(cost<bestCost){best=cut;bestCost=cost;}
        }
        return best;
    }
}
