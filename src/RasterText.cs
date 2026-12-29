using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class RasterText {
    sealed class LineHit {
        internal double Score;
        internal readonly List<Rect> Bounds=new List<Rect>();
    }

    internal static List<Rect> Locate(BitmapSource frozen,Rect area,Point cursor,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(frozen==null || !frozen.IsFrozen || area.IsEmpty)return new List<Rect>();
        area.Intersect(new Rect(0,0,frozen.PixelWidth,frozen.PixelHeight));
        if(area.IsEmpty || !area.Contains(cursor))return new List<Rect>();
        int x=(int)Math.Floor(area.Left),y=Math.Max((int)Math.Floor(area.Top),(int)Math.Floor(cursor.Y)-25);
        int width=(int)Math.Ceiling(area.Right)-x,height=Math.Min((int)Math.Ceiling(area.Bottom),(int)Math.Floor(cursor.Y)+26)-y;
        if(width<8 || height<6 || width>4096)return new List<Rect>();
        int cx=(int)Math.Floor(cursor.X)-x,cy=(int)Math.Floor(cursor.Y)-y;
        int bytesPerPixel;
        var pixels=Pixels(frozen,new Int32Rect(x,y,width,height),out bytesPerPixel);
        var contrast=Contrast(pixels,width,height,bytesPerPixel,token);
        int threshold=Threshold(contrast);
        int first=Math.Max(0,cx-100),last=Math.Min(width,cx+101);
        var horizontal=new int[height];
        for(int row=0;row<height;row++)
            for(int col=first;col<last;col++)if(contrast[row*width+col]>=threshold)horizontal[row]++;
        int minRow=Math.Max(2,horizontal.Max()/8);

        var results=new List<LineHit>();
        int from=-1;
        for(int row=0;row<=height;row++){
            bool ink=row<height && horizontal[row]>=minRow;
            if(!ink && from>=0 && row+1<height && horizontal[row+1]>=minRow)continue;
            if(ink){if(from<0)from=row;continue;}
            if(from<0)continue;
            if(row-from>=5 && Outside(cy,from,row-1)<=Math.Max(3,(row-from)*.32))
                Row(contrast,width,height,from,row,threshold,cx,cy,results);
            from=-1;
        }
        var hit=results.OrderBy(r=>r.Score).FirstOrDefault();
        if(hit==null)return new List<Rect>();
        return hit.Bounds.Select(bounds=>{
            bounds.Offset(x,y);return bounds;
        }).ToList();
    }

    static byte[] Pixels(BitmapSource frame,Int32Rect area,out int step){
        var format=frame.Format;
        if(format!=PixelFormats.Bgr32 && format!=PixelFormats.Bgra32 && format!=PixelFormats.Pbgra32 &&
            format!=PixelFormats.Bgr24 && format!=PixelFormats.Gray8)
            frame=new FormatConvertedBitmap(frame,PixelFormats.Bgr32,null,0);
        step=frame.Format.BitsPerPixel/8;
        int stride=area.Width*step;
        var pixels=new byte[area.Height*stride];
        frame.CopyPixels(area,pixels,stride,0);
        return pixels;
    }

    // The median suppresses a locally uniform background in both light and dark rows.
    static byte[] Contrast(byte[] pixels,int width,int height,int step,CancellationToken token){
        var result=new byte[width*height];
        int channels=step==1?1:3;
        var samples=new byte[height];
        int stride=width*step;
        for(int x=0;x<width;x++){
            if((x&63)==0)token.ThrowIfCancellationRequested();
            for(int channel=0;channel<channels;channel++){
                int column=x*step+channel;
                for(int y=0,at=column;y<height;y++,at+=stride)samples[y]=pixels[at];
                Array.Sort(samples);
                int center=samples[height/2];
                for(int y=0,at=column;y<height;y++,at+=stride){
                    int offset=y*width+x;
                    result[offset]=(byte)Math.Max(result[offset],Math.Abs(pixels[at]-center));
                }
            }
        }
        return result;
    }

    static int Threshold(byte[] contrast){
        var counts=new int[256];
        foreach(byte value in contrast)counts[value]++;
        int tail=contrast.Length/50;
        for(int i=255;i>0;i--){tail-=counts[i];if(tail<=0)return Math.Max(18,i*23/100);}
        return 18;
    }

    static void Row(byte[] mask,int width,int imageHeight,int top,int bottom,int threshold,int cx,int cy,List<LineHit> results){
        int height=bottom-top,gap=Math.Max(5,(int)Math.Round(.67*height));
        // At small sizes a monospace space plus the two side bearings can exceed the
        // visible ink height. Stop joining at UI gutters or before a long row outgrows OCR.
        int wordGap=Math.Max(gap,Math.Min(13,height+4));
        int joinWidth=48*height;
        int left=-1,right=-1,ink=0,minY=bottom,maxY=top;
        var groups=new List<Tuple<Rect,int>>();
        for(int x=0;x<=width;x++){
            int count=0,colTop=bottom,colBottom=top;
            if(x<width){
                for(int row=top;row<bottom;row++)if(mask[row*width+x]>=threshold){
                    count++;colTop=Math.Min(colTop,row);colBottom=Math.Max(colBottom,row+1);
                }
            }
            if(count>0){
                if(left<0)left=x;
                right=x;ink+=count;minY=Math.Min(minY,colTop);maxY=Math.Max(maxY,colBottom);
            }else if(left>=0 && (x==width || x-right>=(right-left<joinWidth?wordGap:gap))){
                groups.Add(ExpandGlyphs(mask,width,imageHeight,new Rect(left,minY,right-left+1,maxY-minY),threshold,ink));
                left=right=-1;ink=0;minY=bottom;maxY=top;
            }
        }
        int anchor=-1;
        double score=double.PositiveInfinity;
        for(int i=0;i<groups.Count;i++){
            var box=groups[i].Item1;
            double dx=Outside(cx,box.Left,box.Right-1),dy=Outside(cy,box.Top,box.Bottom-1);
            double distance=dx+dy*3;
            if(distance>=score || dx>Math.Max(3,box.Height*.3) || dy>Math.Max(3,box.Height*.35) ||
                !LooksLikeText(groups,i,mask,width,imageHeight,threshold))continue;
            anchor=i;score=distance;
        }
        if(anchor<0)return;
        var hit=new LineHit{Score=score};
        hit.Bounds.Add(groups[anchor].Item1);
        int low=anchor,high=anchor;
        while(hit.Bounds.Count<3){
            double before=NeighborGap(groups,low,low-1),after=NeighborGap(groups,high,high+1);
            if(double.IsInfinity(before) && double.IsInfinity(after))break;
            int next=before<=after?low-1:high+1;
            if(!LooksLikeText(groups,next,mask,width,imageHeight,threshold)){
                if(next<low)low=0;else high=groups.Count-1;
                continue;
            }
            if(next<low)low=next;else high=next;
            hit.Bounds.Add(groups[next].Item1);
        }
        results.Add(hit);
    }

    // Keep a lightly inked ascender or accent that the row projection has split off.
    static Tuple<Rect,int> ExpandGlyphs(byte[] mask,int width,int height,Rect box,int threshold,int ink){
        int top=(int)box.Top,bottom=(int)box.Bottom,left=(int)box.Left,right=(int)box.Right;
        int reach=Math.Max(2,(int)box.Height/2);
        int highest=top,lowest=bottom;
        for(int y=top-1,empty=0;y>=Math.Max(0,top-reach) && empty<2;y--){
            int active=RowInk(mask,width,y,left,right,threshold);
            if(active==0){empty++;continue;}
            highest=y;ink+=active;empty=0;
        }
        for(int y=bottom,empty=0;y<Math.Min(height,bottom+reach) && empty<2;y++){
            int active=RowInk(mask,width,y,left,right,threshold);
            if(active==0){empty++;continue;}
            lowest=y+1;ink+=active;empty=0;
        }
        return Tuple.Create(new Rect(left,highest,right-left,lowest-highest),ink);
    }

    static int RowInk(byte[] mask,int width,int y,int first,int last,int threshold){
        int count=0;
        for(int i=y*width+first,end=y*width+last;i<end;i++)if(mask[i]>=threshold)count++;
        return count;
    }

    static double NeighborGap(List<Tuple<Rect,int>> groups,int index,int next){
        if(next<0 || next>=groups.Count)return double.PositiveInfinity;
        var a=groups[index].Item1;var b=groups[next].Item1;
        double gap=next<index?a.Left-b.Right:b.Left-a.Right;
        double h=Math.Min(a.Height,b.Height);
        double overlap=Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Top,b.Top);
        return overlap>=h*.60 && gap<=Math.Max(7,Math.Round(.9*h))?gap:double.PositiveInfinity;
    }

    static bool LooksLikeText(List<Tuple<Rect,int>> groups,int index,byte[] mask,int width,int height,int threshold){
        var box=groups[index].Item1;
        double density=groups[index].Item2/(box.Width*box.Height);
        return box.Width>=2 && density>=.09 && (density<=.82 || box.Width<=3) &&
            !Repeated(groups,index) && HasQuietMargin(mask,width,height,box,threshold,density);
    }

    // A toolbar can contain several copies of the same outline in an evenly spaced row.
    static bool Repeated(List<Tuple<Rect,int>> groups,int i){
        for(int first=Math.Max(0,i-3);first<=i && first+3<groups.Count;first++){
            var initial=groups[first];
            double step=groups[first+1].Item1.Left-initial.Item1.Left;
            if(step<initial.Item1.Width*1.25)continue;
            bool same=true;
            for(int j=1;j<=3;j++){
                var next=groups[first+j];
                if(Math.Abs(next.Item1.Left-initial.Item1.Left-step*j)>1.5 ||
                    Math.Abs(next.Item1.Top-initial.Item1.Top)>1 || Math.Abs(next.Item1.Width-initial.Item1.Width)>1 ||
                    Math.Abs(next.Item1.Height-initial.Item1.Height)>1 ||
                    Math.Abs(next.Item2-initial.Item2)>Math.Max(3,initial.Item2*.12)){
                    same=false;break;
                }
            }
            if(same)return true;
        }
        return false;
    }

    static bool HasQuietMargin(byte[] mask,int width,int height,Rect box,int threshold,double density){
        int space=Math.Max(2,(int)box.Height/3);
        int top=(int)box.Top,bottom=(int)box.Bottom,left=(int)box.Left,right=(int)box.Right;
        int first=Math.Max(0,top-space),last=Math.Min(height,bottom+space);
        int area=(last-first-(bottom-top))*(right-left),ink=0;
        for(int y=first;y<last;y++){
            if(y>=top && y<bottom)continue;
            ink+=RowInk(mask,width,y,left,right,threshold);
        }
        return area>0 && ink<=area*Math.Min(.25,density*.56);
    }

    static double Outside(double value,double start,double end){return Math.Max(0,Math.Max(start-value,value-end));}
}
