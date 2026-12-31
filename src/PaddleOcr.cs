using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

internal sealed class PaddleGlyph {
    internal readonly string Text;
    internal readonly double Left,Center,Right;
    internal readonly int FirstStep,EndStep;
    internal readonly float Confidence;

    internal PaddleGlyph(string text,double left,double center,double right,int firstStep,int endStep,float confidence){
        Text=text;Left=left;Center=center;Right=right;
        FirstStep=firstStep;EndStep=endStep;Confidence=confidence;
    }
}

internal sealed class PaddleLine {
    internal readonly string Text;
    internal readonly Rect ContentBounds,Bounds;
    internal readonly PaddleGlyph[] Glyphs;
    internal readonly float Confidence;

    internal PaddleLine(Rect content,Rect bounds,PaddleGlyph[] glyphs){
        ContentBounds=content;Bounds=bounds;Glyphs=glyphs;
        Text=string.Concat(glyphs.Select(g=>g.Text));
        Confidence=glyphs.Average(g=>g.Confidence);
    }
}

internal static partial class PaddleOcr {
    const int Height=48,BaseWidth=320,MaxWidth=3200,HorizontalStride=8;
    const string Model="eslav_PP-OCRv5_mobile_rec";
    static readonly SemaphoreSlim initialization=new SemaphoreSlim(1);
    static readonly SemaphoreSlim inference=new SemaphoreSlim(1);
    delegate PaddleLine Reader(float[] input,Raster raster,bool line,CancellationToken token);
    static Reader reader;
    static bool initialized;

    internal static void Warm(CancellationToken token){GetReader(token);}

    internal static string Read(BitmapSource frozen,Rect bounds,CancellationToken token){
        float[] unused;
        return Read(frozen,bounds,token,out unused);
    }

    internal static string Read(BitmapSource frozen,Rect bounds,CancellationToken token,out float[] scores){
        bool completed;
        var result=ReadCore(frozen,bounds,false,token,out completed);
        scores=result==null?null:result.Glyphs.Select(g=>g.Confidence).ToArray();
        return result==null?null:result.Text;
    }

    internal static PaddleLine ReadLine(BitmapSource frozen,Rect bounds,CancellationToken token){
        PaddleLine line;
        TryReadLine(frozen,bounds,token,out line);
        return line;
    }

    internal static bool TryReadLine(BitmapSource frozen,Rect bounds,CancellationToken token,out PaddleLine result){
        bool completed;
        result=ReadCore(frozen,bounds,true,token,out completed);
        return completed;
    }

    static PaddleLine ReadCore(BitmapSource frozen,Rect bounds,bool line,CancellationToken token,out bool completed){
        completed=false;
        token.ThrowIfCancellationRequested();
        if(frozen==null || !frozen.IsFrozen || bounds.IsEmpty || bounds.Width<2 || bounds.Height<3)return null;
        var read=GetReader(token);
        if(read==null || !inference.Wait(0,token))return null;
        try{
            Raster raster;
            var input=Prepare(frozen,bounds,line,out raster);
            var text=input==null?null:read(input,raster,line,token);
            token.ThrowIfCancellationRequested();
            completed=true;
            return text;
        }catch(Exception){
            token.ThrowIfCancellationRequested();
            return null;
        }finally{inference.Release();}
    }

    static Reader GetReader(CancellationToken token){
        initialization.Wait(token);
        try{
            if(!initialized){
                try{reader=Open();}catch(Exception){}
                initialized=true;
            }
            token.ThrowIfCancellationRequested();
            return reader;
        }finally{initialization.Release();}
    }

    // Keep optional ONNX dependencies out of the JIT scope that handles fallback.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Reader Open(){
        string folder=AppDomain.CurrentDomain.BaseDirectory;
        if(!File.Exists(Path.Combine(folder,"onnxruntime.dll")))return null;
        string assets=Path.Combine(folder,"OCR");
        string model=Path.Combine(assets,Model+".onnx");
        // Deny writes and deletion until the runtime has loaded the verified model.
        using(var weights=File.OpenRead(model))
        using(var config=File.OpenRead(Path.Combine(assets,Model+".yml"))){
            Verify(weights,7887627,"B3018EF2B09A0250B6E0C8E871C927098363E5FD4DF890CC68E8358EB0AAF1BD");
            Verify(config,4538,"025039BAC23EB4A308EFCEFA4D58EAB3AF440767815C6BA6938468BF6353EE5A");
            config.Position=0;
            Environment.SetEnvironmentVariable("ORT_DISABLE_TELEMETRY","1",EnvironmentVariableTarget.Process);
            using(var input=new BinaryReader(config))
                return new Backend(model,Alphabet(input.ReadBytes((int)config.Length))).Run;
        }
    }

    static void Verify(Stream stream,int size,string hash){
        if(stream.Length!=size)throw new InvalidDataException("Unexpected OCR asset length");
        using(var sha=SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","")!=hash)
                throw new InvalidDataException("Unexpected OCR asset hash");
        }
    }

    static string[] Alphabet(byte[] config){
        var symbols=new List<string>{""};
        using(var lines=new StringReader(Encoding.UTF8.GetString(config))){
            string line;
            while((line=lines.ReadLine())!=null && line!="  character_dict:"){}
            while((line=lines.ReadLine())!=null && line.StartsWith("  - ",StringComparison.Ordinal)){
                string text=line.Substring(4);
                if(text.StartsWith("'",StringComparison.Ordinal) && text.EndsWith("'",StringComparison.Ordinal))
                    text=text.Substring(1,text.Length-2).Replace("''","'");
                symbols.Add(text);
            }
        }
        symbols.Add(" ");
        return symbols.ToArray();
    }

    internal struct Raster {
        internal Rect Content,Pixels;
        internal int ResizedWidth,TensorWidth;
        internal string PixelKey;

        internal double SourceX(double step,int steps){
            // The zero-filled columns beyond the resized crop contain no source pixels.
            return Pixels.Left+Math.Min(ResizedWidth,step*TensorWidth/steps)*Pixels.Width/ResizedWidth;
        }
    }

    static float[] Prepare(BitmapSource frame,Rect bounds,bool line,out Raster raster,int minWidth=BaseWidth,
        float[] workspace=null,SHA256 fingerprint=null){
        raster=new Raster();
        var frameBounds=new Rect(0,0,frame.PixelWidth,frame.PixelHeight);
        raster.Content=Rect.Intersect(bounds,frameBounds);
        if(raster.Content.IsEmpty || raster.Content.Width<2 || raster.Content.Height<3)return null;
        double padding=Math.Max(2,Math.Round(bounds.Height*.18));
        bounds.Inflate(padding,padding);
        bounds.Intersect(frameBounds);
        if(bounds.IsEmpty || bounds.Width<2 || bounds.Height<3)return null;
        int x=(int)Math.Floor(bounds.Left),y=(int)Math.Floor(bounds.Top);
        int w=(int)Math.Ceiling(bounds.Right)-x,h=(int)Math.Ceiling(bounds.Bottom)-y;
        int scaled=(int)Math.Ceiling((double)w*Height/h);
        if(scaled>MaxWidth || (long)w*h>4000000)return null;
        var format=frame.Format;
        int stride=(w*format.BitsPerPixel+7)/8;
        var buffer=new byte[stride*h];
        frame.CopyPixels(new Int32Rect(x,y,w,h),buffer,stride,0);
        int pixelSize=format==PixelFormats.Bgr32?4:3;
        if(format!=PixelFormats.Bgr32 && format!=PixelFormats.Bgr24){
            var crop=BitmapSource.Create(w,h,96,96,format,frame.Palette,buffer,stride);
            var pixels=new FormatConvertedBitmap(crop,PixelFormats.Bgr24,null,0);
            stride=w*3;
            buffer=new byte[stride*h];
            pixels.CopyPixels(buffer,stride,0);
        }
        // The recognizer can emit characters on a blank crop.
        if(line && !HasContrast(buffer,pixelSize))return null;
        if(fingerprint!=null)
            raster.PixelKey=w+"x"+h+"x"+pixelSize+":"+Convert.ToBase64String(fingerprint.ComputeHash(buffer));
        int width=Math.Max(minWidth,line?(scaled+HorizontalStride-1)/HorizontalStride*HorizontalStride:scaled);
        raster.Pixels=new Rect(x,y,w,h);
        raster.ResizedWidth=scaled;raster.TensorWidth=width;
        int plane=width*Height;
        // Cache the two horizontally interpolated scanlines after the tensor.
        // Short source rows feed several output rows at the model's fixed height.
        int size=3*plane+6*scaled;
        var input=workspace!=null && workspace.Length>=size?workspace:new float[size];
        int a=3*plane,b=a+3*scaled,previous=-1;
        for(int row=0;row<Height;row++){
            double fy=Math.Max(0,Math.Min(h-1,(row+.5)*h/Height-.5));
            int top=(int)fy;
            float wy=(float)(fy-top);
            if(top!=previous){
                if(previous>=0 && top==previous+1){int swap=a;a=b;b=swap;}
                else ScaleRow(buffer,top*stride,w,pixelSize,input,a,scaled);
                ScaleRow(buffer,Math.Min(h-1,top+1)*stride,w,pixelSize,input,b,scaled);
                previous=top;
            }
            for(int c=0;c<3;c++){
                int dest=c*plane+row*width,start=c*scaled;
                for(int col=0;col<scaled;col++)
                    input[dest+col]=(input[a+start+col]*(1-wy)+input[b+start+col]*wy)/127.5f-1;
                if(input==workspace && width!=scaled)Array.Clear(input,dest+scaled,width-scaled);
            }
        }
        return input;
    }

    static void ScaleRow(byte[] pixels,int offset,int width,int step,float[] target,int start,int scaled){
        for(int col=0;col<scaled;col++){
            double fx=Math.Max(0,Math.Min(width-1,(col+.5)*width/scaled-.5));
            int left=offset+(int)fx*step,right=offset+Math.Min(width-1,(int)fx+1)*step;
            float wx=(float)(fx-(int)fx);
            for(int c=0;c<3;c++)
                target[start+c*scaled+col]=pixels[left+c]*(1-wx)+pixels[right+c]*wx;
        }
    }

    static bool HasContrast(byte[] pixels,int pixelSize){
        for(int i=pixelSize;i<pixels.Length;i+=pixelSize){
            if(Math.Abs(pixels[i]-pixels[0])>4 || Math.Abs(pixels[i+1]-pixels[1])>4 ||
                Math.Abs(pixels[i+2]-pixels[2])>4)return true;
        }
        return false;
    }

    internal sealed class Backend : IDisposable {
        readonly InferenceSession session;
        readonly string[] labels,outputs;
        readonly float[] scores;

        internal Backend(string model,string[] alphabet,bool densePage=false){
            labels=alphabet;
            scores=new float[alphabet.Length];
            session=OpenSession(model,densePage?GraphOptimizationLevel.ORT_ENABLE_ALL:GraphOptimizationLevel.ORT_DISABLE_ALL);
            outputs=session.OutputNames.ToArray();
        }

        public void Dispose(){session.Dispose();}

        internal static InferenceSession OpenSession(string model,GraphOptimizationLevel optimization){
            OrtEnv.Instance().DisableTelemetryEvents();
            using(var opts=new SessionOptions()){
                opts.LogSeverityLevel=OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
                // The Framework CPU count ignores an inherited affinity limit.
                int workers,io;
                ThreadPool.GetMinThreads(out workers,out io);
                int threads=Math.Max(1,Math.Min(4,Math.Min(workers,Environment.ProcessorCount)));
                opts.GraphOptimizationLevel=optimization;
                opts.IntraOpNumThreads=threads;
                opts.InterOpNumThreads=1;
                opts.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
                return new InferenceSession(model,opts);
            }
        }

        internal PaddleLine Run(float[] data,Raster raster,bool line,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var pixels=new Memory<float>(data,0,3*Height*raster.TensorWidth);
            var input=NamedOnnxValue.CreateFromTensor("x",new DenseTensor<float>(pixels,new[]{1,3,Height,raster.TensorWidth}));
            using(var run=new RunOptions())
            using(token.Register(delegate{try{run.Terminate=true;}catch(OnnxRuntimeException){}}))
            using(var result=session.Run(new[]{input},outputs,run)){
                token.ThrowIfCancellationRequested();
                var output=result[0].AsTensor<float>();
                var shape=output.Dimensions.ToArray();
                if(shape.Length!=3 || shape[0]!=1 || shape[1]<=0 || shape[2]!=labels.Length ||
                    line && shape[1]!=raster.TensorWidth/HorizontalStride)return null;
                return Decode(output,shape[1],raster,line);
            }
        }

        PaddleLine Decode(Tensor<float> tensor,int steps,Raster raster,bool line){
            // The verified softmax outputs sum to one. Most CTC steps are blank.
            var dense=tensor as DenseTensor<float>;
            var data=dense==null?tensor.ToArray():scores;
            var glyphs=new List<PaddleGlyph>();
            int prev=0,start=0;
            float first=0,peak=0;
            double weighted=0,total=0;
            for(int step=0;step<=steps;step++){
                int best=0;
                float probability=0;
                if(step<steps){
                    int i=step*labels.Length;
                    probability=tensor.GetValue(i);
                    if(probability<=.51f){
                        if(dense!=null){
                            dense.Buffer.Slice(i,labels.Length).CopyTo(new Memory<float>(data));
                            i=0;
                        }
                        for(int k=1;k<labels.Length;k++)if(data[i+k]>probability){
                            probability=data[i+k];best=k;
                            if(probability>.51f)break;
                        }
                    }
                    if(float.IsNaN(probability) || probability<0 || probability>1)return null;
                }
                if(best!=prev){
                    if(prev!=0){
                        if(!line && first<.55f)return null;
                        double left=raster.SourceX(start,steps),right=raster.SourceX(step,steps);
                        if((!line || right>left) && (glyphs.Count>0 || !string.IsNullOrWhiteSpace(labels[prev]))){
                            double center=raster.SourceX(weighted/total,steps);
                            glyphs.Add(new PaddleGlyph(labels[prev],left,center,right,start,step,line?peak:first));
                        }
                    }
                    prev=best;start=step;first=probability;peak=0;weighted=total=0;
                }
                if(best!=0){
                    peak=Math.Max(peak,probability);
                    weighted+=(step+.5)*probability;
                    total+=probability;
                }
            }
            while(glyphs.Count>0 && string.IsNullOrWhiteSpace(glyphs[glyphs.Count-1].Text))glyphs.RemoveAt(glyphs.Count-1);
            if(glyphs.Count==0)return null;
            var result=new PaddleLine(raster.Content,raster.Pixels,glyphs.ToArray());
            return line || result.Confidence>=.8f?result:null;
        }
    }
}
