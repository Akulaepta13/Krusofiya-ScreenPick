using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

internal static partial class PaddleOcr {
    internal static bool HanOrKana(char c){
        return c>=0x3400 && c<=0x9fff || c>=0x3041 && c<=0x30ff && char.IsLetter(c) ||
            c>=0xf900 && c<=0xfaff;
    }

    internal sealed class PageText {
        internal string Text;
        internal float Confidence;

        internal bool ConfirmsCounter(PageText first,PageText second=null){
            if(first==null || Confidence<.90f || Text.Any(char.IsLetter) || !Text.Any(char.IsDigit))return false;
            var digits=Text.Where(char.IsDigit);
            if(first.Text.Count(char.IsLetter)<=1 && digits.SequenceEqual(first.Text.Where(char.IsDigit)))return true;
            // A noisy first digit can disagree with two independent, purely numeric readings.
            return second!=null && second.Confidence>=.90f && !second.Text.Any(char.IsLetter) &&
                !first.Text.Any(char.IsLetter) && first.Text.Any(char.IsDigit) &&
                digits.SequenceEqual(second.Text.Where(char.IsDigit));
        }

        internal bool ConfirmsAsciiLabel(string original){
            return Confidence>=.96f && Text.All(c=>c<128) &&
                (Text==original || OcrAgreement.SameLatinShapes(original,Text));
        }

        internal bool ConfirmsMixedLabel(string original){
            if(Confidence<.80f || !Regex.IsMatch(original,@"^[A-Za-zА-Яа-яЁё ]+\z"))return false;
            string joined=original.Replace(" ",""),read=Text.Replace(" ","");
            return read==joined || OcrAgreement.SameLatinShapes(read,joined);
        }
    }

    // Only model outputs. Layout, neighbors and Windows readings belong to the new frame.
    internal sealed class PageResults : Dictionary<string,PageText> {
        internal void Keep(string key,PageText text){
            if(Count<256)this[key]=text;
        }
    }

    // A WPF crop belongs to the thread that created it.
    internal sealed class PageMap {
        internal Int32Rect Crop;
        internal List<Rect> Boxes;
        internal float[] Workspace;
    }

    internal static PageMap MapScreen(BitmapSource frame,Rect display,CancellationToken token){
        token.ThrowIfCancellationRequested();
        try{return DetectPage(frame,display,token);}
        catch(Exception){token.ThrowIfCancellationRequested();return null;}
    }

    // On dense pages, Windows may still be checking words when the detector finishes.
    // Start only the primary reader, and only for several substantially uncovered lines.
    internal static Backend PrepareMain(PageMap map,List<OcrWord> words,CancellationToken token){
        if(map==null || map.Boxes.Count<32)return null;
        int missing=0;
        foreach(var box in map.Boxes){
            if(box.Height<6 || box.Width<8*box.Height)continue;
            var area=box;area.Offset(map.Crop.X,map.Crop.Y);
            if(words.Where(w=>ContainsWord(area,w)).Sum(w=>w.Bounds.Width)>=.6*box.Width)continue;
            if(++missing<2)continue;
            token.ThrowIfCancellationRequested();
            try{return OpenPageReader(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OCR"),"",true);}
            catch(Exception){token.ThrowIfCancellationRequested();return null;}
        }
        return null;
    }

    // Keep the Windows result if optional native libraries or an asset are unavailable.
    internal static List<OcrWord> ScreenWords(BitmapSource frame,Rect display,List<OcrWord> windows,CancellationToken token,
        PageResults previous=null,PageResults results=null,PageMap map=null,Backend prepared=null){
        token.ThrowIfCancellationRequested();
        try{
            if(map==null)map=MapScreen(frame,display,token);
            return map==null?windows:ReadPage(frame,display,windows,token,previous,results,map,prepared);
        }
        catch(Exception){token.ThrowIfCancellationRequested();return windows;}
    }

    static Backend OpenPageReader(string path,int size,string hash,int configSize,string configHash,bool densePage=false){
        using(var weights=File.OpenRead(path))
        using(var config=File.OpenRead(Path.ChangeExtension(path,"yml"))){
            Verify(weights,size,hash);
            Verify(config,configSize,configHash);
            config.Position=0;
            using(var input=new BinaryReader(config))
                return new Backend(path,Alphabet(input.ReadBytes(configSize)),densePage);
        }
    }

    static Backend OpenPageReader(string folder,string script,bool densePage){
        var file=Path.Combine(folder,script+"PP-OCRv5_mobile_rec.onnx");
        switch(script){
            case "arabic_":return OpenPageReader(file,
                7950680,"12E84D2FF3B32B54864E8A1B7F567076F09686259681B8F6817EF120CC4F36B4",
                6165,"21368419E6C016C31DB55D316D59E11C128E1913E6E6FE10287084710043D3A6");
            case "devanagari_":return OpenPageReader(file,
                7864044,"E9E525B51739B046059C243265DF3BE9889E09DBD4674B90153899355B6D5D2C",
                5027,"9BD172DD26440C8CE94D1CDE5D5BAEA6AEFDC7CF3C5C8492E0BEEDEF656D4E54");
            case "korean_":return OpenPageReader(file,
                13370516,"3178FE871A4A055904E8EFD80FC1CCF50AD10E2C10253C0946176967994C86C8",
                96039,"F757FA1C40E99EDCF27E9CCE879B93EB2A51FA46F5EF39095689B8C37DD75998");
            case "latin_":return OpenPageReader(file,
                8017151,"C5401AF2022395CC84FF4F5DED5F6325AE25DFA3E14E8E7E2DA93B20749B4E89",
                6817,"0BBE984570F597AF3638E50BDF2E8276F3AB26A61966096538B3B0D1849F5C84",densePage);
            case "":return OpenPageReader(file,
                16509906,"4048D59989061749718A563DE903D1BE0316BB9134B31CC7DE484426DCFD2A51",
                148345,"5DFEB2777F6D0DB8177D8128A8ACFCF6E6276DC4AC73EA3BF0DC06D6A5E85D8E",densePage);
            default:throw new ArgumentException("Unknown script");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static PageMap DetectPage(BitmapSource frame,Rect display,CancellationToken token){
        display.Intersect(new Rect(0,0,frame.PixelWidth,frame.PixelHeight));
        if(display.IsEmpty || display.Width<8 || display.Height<4)return null;
        int x=(int)Math.Ceiling(display.Left),y=(int)Math.Ceiling(display.Top);
        var map=new PageMap{Crop=new Int32Rect(x,y,(int)display.Right-x,(int)display.Bottom-y)};
        var page=new CroppedBitmap(frame,map.Crop);
        string det=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OCR","PP-OCRv5_mobile_det.onnx");
        Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY","1",EnvironmentVariableTarget.Process);
        using(var weights=File.OpenRead(det)){
            Verify(weights,4732765,"ECFE7464C5B860608AF569986FDCD533B310DA49D59009A87F5E54EF171D2E20");
            using(var detector=Backend.OpenSession(det,GraphOptimizationLevel.ORT_ENABLE_EXTENDED))
                map.Boxes=DetectLines(page,detector,token,out map.Workspace);
        }
        return map;
    }

    static readonly string[] LabelReaders={"korean_","arabic_","devanagari_"};

    // A consonant with vowel and nasal marks can be a complete Devanagari word.
    internal static bool MarkedDevanagari(string text){
        return text.Length>=3 && text.All(c=>c>=0x900 && c<=0x97f) && Regex.IsMatch(text,@"^\p{L}\p{M}{2,}\z");
    }

    static string ScriptText(PageText line,string script,bool label=false,bool nearby=false){
        if(line==null)return null;
        var text=line.Text;
        double minimum=.88;
        if(label && script=="arabic_" && text.Length>=2 && text.All(c=>c>=0x600 && c<=0x6ff && char.IsLetter(c)))
            minimum=nearby ? .72 : .80;
        if(!(line.Confidence>=minimum))return null;
        int letters=0;
        foreach(char c in text){
            if(!char.IsLetter(c))continue;
            if(script=="korean_"?c>=0xac00 && c<=0xd7a3:
                script=="arabic_"?c>=0x600 && c<=0x6ff:c>=0x900 && c<=0x97f)letters++;
            else if(label)return null;
        }
        if(letters<2 && !(nearby && line.Confidence>=.90f && MarkedDevanagari(text)))return null;
        // Paddle emits visual order. Preserve the order within LTR islands.
        return script!="arabic_"?text:Regex.Replace(new string(text.Reverse().ToArray()),@"[a-zA-Z0-9]+(?:[./:-][a-zA-Z0-9]+)*",
            m=>new string(m.Value.Reverse().ToArray()));
    }

    static bool AlignedLabels(Rect a,Rect b){
        double h=Math.Max(a.Height,b.Height);
        return Math.Min(a.Height,b.Height)>=.45*h && Math.Abs(a.Top-b.Top)>.6*h &&
            Math.Abs(a.Top-b.Top)<4*h && Math.Min(Math.Abs(a.Left-b.Left),Math.Abs(a.Right-b.Right))<.6*h;
    }

    static bool ContainsWord(Rect box,OcrWord word){
        return box.Contains(word.Bounds.Left+word.Bounds.Width*.5,word.Bounds.Top+word.Bounds.Height*.5);
    }

    static bool InLabelColumn(Rect box,PageMap map,List<OcrWord> windows){
        if(map.Boxes.Count<32)return true;
        int missing=0;
        foreach(var b in map.Boxes){
            if(b.Width<1.4*b.Height || b.Width>=4*b.Height || !AlignedLabels(box,b))continue;
            var area=b;area.Offset(map.Crop.X,map.Crop.Y);
            if(!windows.Any(w=>ContainsWord(area,w)) && ++missing==2)return true;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<OcrWord> ReadPage(BitmapSource frame,Rect display,List<OcrWord> windows,CancellationToken token,
        PageResults previous,PageResults results,PageMap map,Backend prepared){
        int x=map.Crop.X,y=map.Crop.Y;
        var page=new CroppedBitmap(frame,map.Crop);
        string assets=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OCR");
        var readers=new Dictionary<string,Backend>();
        var words=new List<OcrWord>(windows);
        var compactLines=new List<Rect>();
        // About 3,200 input columns after resizing. A single short line doesn't
        // repay the extra cost of preparing the optimized CPU layout.
        bool optimize=map.Boxes.Count>=32 || map.Boxes.Where(b=>b.Height>=6 && b.Width>=12*b.Height)
            .Sum(b=>b.Width/b.Height)>=96;
        string lastScript=null;
        Rect lastLabel=Rect.Empty;
        int id=words.Count==0?0:words.Max(w=>w.Line)+1;
        using(var fingerprint=results==null && previous==null?null:SHA256.Create())
        try{
            foreach(var box in map.Boxes.OrderBy(b=>b.Top).ThenBy(b=>b.Left)){
                token.ThrowIfCancellationRequested();
                if(box.Width<.8*box.Height || box.Height<6)continue;
                var area=box;area.Offset(x,y);
                var old=windows.Where(w=>ContainsWord(area,w)).ToList();
                var original=string.Join(" ",old.Select(w=>w.Text));
                double coverage=old.Sum(w=>w.Bounds.Width)/box.Width;
                int latin=original.Count(OcrAgreement.TranslationLatin);
                int cyr=original.Count(c=>c>=0x400 && c<=0x52f);
                // Nearby fragments on one baseline may be masked by a plausible Latin guess.
                bool prose=coverage>=.85 && old.Count>=4 && cyr>=12 && cyr>latin;
                bool adjacent=compactLines.Any(b=>Math.Abs(b.Top-box.Top)<.6*box.Height &&
                    Math.Max(b.Left-box.Right,box.Left-b.Right)<2*box.Height ||
                    !prose && box.Top>b.Bottom && box.Top-b.Bottom<=1.4*Math.Max(box.Height,b.Height) &&
                    Math.Abs(box.Left-b.Left)<box.Height);
                // A well-covered bilingual sentence is common in desktop applications.
                bool mixed=latin>0 && cyr>0 && (coverage<.78 || latin>cyr && old.Count<6);
                bool incomplete=coverage<.72 || original.Any(HanOrKana) ||
                    original.Count(c=>c>=0x400 && c<=0x52f && (c<0x410 || c>0x44f) && c!='ё' && c!='Ё')>=2;
                // Windows may read a whole accented word as Cyrillic inside a Latin sentence.
                bool checkLatin=latin>cyr && !original.Contains("@") && !original.Contains("://") &&
                    (original.Any(c=>c>127 && char.IsLetter(c)) ||
                    old.Count>=2 && !Regex.IsMatch(original,@"\b(the|and|from|for|with|your|this|that|you|are|of|is|to)\b",RegexOptions.IgnoreCase));
                bool nearby=lastScript!=null && AlignedLabels(box,lastLabel);
                // A short menu item can look like a number or a single Han character.
                // On busy screens avoid opening three readers for isolated toolbar icons.
                bool agreed=old.Any(w=>w.Agreed && w.Text.Length>=2);
                bool label=nearby && box.Width<5*box.Height ||
                    box.Width<4*box.Height && incomplete && !agreed && InLabelColumn(box,map,windows);
                bool regular=box.Width>=1.55*box.Height && (incomplete || checkLatin || adjacent || mixed);
                if(!regular && !label)continue;
                Raster raster;
                var data=Prepare(page,box,true,out raster,96,map.Workspace,fingerprint);
                if(data==null)continue;
                Func<string,PageText> read=script=>{
                    token.ThrowIfCancellationRequested();
                    string key=script+raster.PixelKey;
                    PageText text;
                    if(results!=null && results.TryGetValue(key,out text))return text;
                    if(previous!=null && previous.TryGetValue(key,out text)){
                        if(results!=null)results.Keep(key,text);
                        return text;
                    }
                    try{
                        PaddleLine line;
                        if(script=="eslav_"){
                            var shared=GetReader(token);
                            if(shared==null || !inference.Wait(0,token))return null;
                            try{line=shared(data,raster,true,token);}
                            finally{inference.Release();}
                        }else{
                            Backend reader;
                            if(script=="" && prepared!=null)reader=prepared;
                            else if(!readers.TryGetValue(script,out reader))
                                readers[script]=reader=OpenPageReader(assets,script,optimize);
                            if(reader==null)return null;
                            line=reader.Run(data,raster,true,token);
                        }
                        text=line==null?null:new PageText{Text=line.Text,Confidence=line.Confidence};
                        if(results!=null)results.Keep(key,text);
                        return text;
                    }catch(Exception){
                        token.ThrowIfCancellationRequested();
                        if(!readers.ContainsKey(script))readers.Add(script,null);
                        return null;
                    }
                };
                string value=null;
                string detected=null;
                PageText first=null,slavic=null;
                if(label){
                    if(nearby){
                        var candidate=read(lastScript);
                        if(!agreed || candidate!=null && candidate.Confidence>=.96f)
                            value=ScriptText(candidate,lastScript,true,true);
                        if(value!=null)detected=lastScript;
                    }
                    foreach(var script in LabelReaders){
                        if(value!=null || agreed)break;
                        if(nearby && script==lastScript)continue;
                        value=ScriptText(read(script),script,true);
                        if(value!=null)detected=script;
                    }
                    if(value==null && !regular)continue;
                }
                if(value==null && (incomplete || adjacent || mixed)){
                    var line=first=read("");
                    if(line!=null && line.Confidence>=.75 && line.Text.Count(HanOrKana)>=2){
                        value=line.Text;
                        compactLines.Add(box);
                    }else if(line!=null && line.Confidence>=.8 && !line.Text.Any(char.IsLetter)){
                        continue;
                    }else if(line!=null && checkLatin && cyr<=1 && old.Any(w=>w.Agreed) &&
                        line.ConfirmsAsciiLabel(original)){
                        continue;
                    }else if(line!=null && line.Confidence>=.96 && !checkLatin &&
                        line.Text.All(c=>c<128)){
                        if(old.Count==0 && line.Text.Count(char.IsLetter)>=2)value=line.Text;
                        else continue;
                    }
                }
                if(value==null && incomplete && (cyr>0 || old.Count==0 && box.Width>=3*box.Height)){
                    // Use the same padded pixels, clipped to the selected display.
                    var line=slavic=read("eslav_");
                    if(line!=null && line.ConfirmsCounter(first))continue;
                    if(line!=null && line.Confidence>=.94 && line.Text.Count(c=>c>=0x400 && c<=0x52f)>=3){
                        if(old.Count==0 || Regex.IsMatch(line.Text,"[ЇїІіЄєҐґЎў]"))value=line.Text;
                        else if(cyr>=latin)continue;
                    }
                }
                if(value==null && (checkLatin || incomplete && box.Width>=2.5*box.Height)){
                    var line=read("latin_");
                    if(line!=null && line.ConfirmsCounter(first,slavic))continue;
                    if(line!=null && line.Confidence>=.93 && line.Text.Count(OcrAgreement.TranslationLatin)>=2){
                        if(old.Count>0 && (!line.Text.Any(c=>c>127 && char.IsLetter(c)) || latin<=cyr ||
                            original.Contains("@") || original.Contains("://") || line.Text.Contains("@") || line.Text.Contains("://")))continue;
                        value=line.Text;
                    }
                }
                if(value==null && incomplete && box.Width>=3*box.Height){
                    // Partial agreement can hide a third script. Require the entire Windows label.
                    if(cyr>=3 && latin>=3 && first!=null && first.Confidence>=.80f &&
                        slavic!=null && slavic.ConfirmsMixedLabel(original) &&
                        old.Any(w=>w.Agreed && w.Text.Length>=3 && first.Text.Contains(w.Text)))continue;
                    foreach(var script in LabelReaders){
                        value=ScriptText(read(script),script);
                        if(value!=null)break;
                    }
                }
                if(value==null || value==original)continue;
                var bounds=raster.Content;bounds.Offset(x,y);
                if(!display.Contains(bounds) || old.Any(w=>w.Bounds.Width>1.25*bounds.Width ||
                    (w.Text.Contains("@") || w.Text.Contains("://")) && !value.Contains(w.Text)))continue;
                if(detected!=null){lastScript=detected;lastLabel=box;}
                foreach(var word in old)words.Remove(word);
                words.Add(new OcrWord{Text=value,Bounds=bounds,Line=id++,ScreenLine=true});
            }
        }finally{
            foreach(var reader in readers.Values)if(reader!=null)reader.Dispose();
        }
        return words;
    }

    static List<Rect> DetectLines(BitmapSource page,InferenceSession detector,CancellationToken token,out float[] workspace){
        double scale=Math.Min(1,1600.0/Math.Max(page.PixelWidth,page.PixelHeight));
        int w=32*Math.Max(1,(int)Math.Round(page.PixelWidth*scale/32));
        int h=32*Math.Max(1,(int)Math.Round(page.PixelHeight*scale/32));
        double sx=(double)page.PixelWidth/w,sy=(double)page.PixelHeight/h;
        var resize=new TransformedBitmap(page,new ScaleTransform(1/sx,1/sy));
        var image=new FormatConvertedBitmap(resize,PixelFormats.Bgr24,null,0);
        int plane=w*h;
        workspace=new float[plane];
        var buffer=GCHandle.Alloc(workspace,GCHandleType.Pinned);
        try{
            using(var block=OrtAllocator.DefaultInstance.Allocate((uint)(3*plane*sizeof(float))))
            using(var input=OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance,TensorElementType.Float,
                new long[]{1,3,h,w},block.DangerousGetHandle(),block.Size))
            using(var output=OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance,TensorElementType.Float,
                new long[]{1,1,h,w},buffer.AddrOfPinnedObject(),plane*sizeof(float)))
            using(var run=new RunOptions())
            using(token.Register(delegate{try{run.Terminate=true;}catch(OnnxRuntimeException){}})){
                // Copy stripes to the detector, then release its full RGB input before reading lines.
                const int rows=8;
                // Each channel has only 256 possible inputs. Keep the model's exact FP32 normalization.
                var lookup=new float[768];
                for(int i=0;i<256;i++){
                    lookup[i]=(i/255f-.485f)/.229f;
                    lookup[256+i]=(i/255f-.456f)/.224f;
                    lookup[512+i]=(i/255f-.406f)/.225f;
                }
                var pixels=new byte[3*w*rows];
                var data=new float[3*w*rows];
                for(int y=0;y<h;y+=rows){
                    token.ThrowIfCancellationRequested();
                    int count=Math.Min(rows,h-y);
                    image.CopyPixels(new Int32Rect(0,y,w,count),pixels,w*3,0);
                    int n=count*w;
                    for(int i=0;i<n;i++){
                        data[i]=lookup[pixels[i*3]];
                        data[n+i]=lookup[256+pixels[i*3+1]];
                        data[2*n+i]=lookup[512+pixels[i*3+2]];
                    }
                    for(int c=0;c<3;c++)
                        Marshal.Copy(data,c*n,block.DangerousGetHandle()+(c*plane+y*w)*sizeof(float),n);
                }
                token.ThrowIfCancellationRequested();
                detector.Run(run,new[]{"x"},new[]{input},detector.OutputNames.ToArray(),new[]{output});
            }
        }finally{buffer.Free();}
        token.ThrowIfCancellationRequested();
        return LineBoxes(workspace,w,sx,sy,token);
    }

    // The detector predicts shrunken text regions. Expand the connected cores back
    // to horizontal lines, leaving recognition padding to Prepare.
    static List<Rect> LineBoxes(float[] map,int width,double sx,double sy,CancellationToken token){
        var boxes=new List<Rect>();
        var queue=new Queue<int>();
        int count=0;
        double score=0;
        Action<int> visit=i=>{
            if(!(map[i]>.3f))return;
            score+=map[i];map[i]=0;
            queue.Enqueue(i);count++;
        };
        for(int start=0;start<map.Length && boxes.Count<256;start++){
            if((start&65535)==0)token.ThrowIfCancellationRequested();
            if(!(map[start]>.3f))continue;
            count=0;score=0;
            visit(start);
            int left=start%width,right=left,top=start/width,bottom=top;
            while(queue.Count!=0){
                int i=queue.Dequeue(),x=i%width;
                left=Math.Min(left,x);right=Math.Max(right,x);bottom=Math.Max(bottom,i/width);
                if(x>0)visit(i-1);
                if(x+1<width)visit(i+1);
                if(i>=width)visit(i-width);
                if(i+width<map.Length)visit(i+width);
            }
            if(count<14 || score/count<.6 || right-left<6 || bottom-top<2)continue;
            var box=new Rect(left*sx,top*sy,(right+1-left)*sx,(bottom+1-top)*sy);
            box.Inflate(box.Height*.45,box.Height*.23);
            boxes.Add(box);
        }
        return boxes;
    }
}
