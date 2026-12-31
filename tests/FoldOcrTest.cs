using System;
using System.IO;
using System.Linq;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

// Compare model outputs directly, before Windows OCR or a language fallback can hide an error.
static class FoldOcrTest {
    static float[] Run(InferenceSession session,NamedOnnxValue input){
        using(var result=session.Run(new[]{input}))return result.Single().AsTensor<float>().ToArray();
    }

    static void Main(){
        OrtEnv.Instance().DisableTelemetryEvents();
        var random=new Random(912);
        using(var options=new SessionOptions()){
            options.LogSeverityLevel=OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR;
            options.GraphOptimizationLevel=GraphOptimizationLevel.ORT_DISABLE_ALL;
            options.IntraOpNumThreads=2;
            foreach(string prefix in new[]{"","arabic_","devanagari_","korean_","latin_","det","dense","denseLatin"}){
                bool detect=prefix=="det";
                bool dense=prefix=="dense" || prefix=="denseLatin";
                if(detect)options.GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_EXTENDED;
                if(dense)options.GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_ALL;
                string reader=prefix=="denseLatin"?"latin_":dense?"":prefix;
                string file=detect?"PP-OCRv5_mobile_det.onnx":reader+"PP-OCRv5_mobile_rec.onnx";
                using(var source=new InferenceSession(Path.Combine("packages",file),options))
                using(var folded=new InferenceSession(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"OCR",file),options)){
                    float error=0;
                    int decisions=0;
                    foreach(int width in detect?new[]{128,320,640}:dense?new[]{96,1008,1208,1440,2808}:new[]{96,248,512,1024,1440}){
                        int h=detect?(width==640?384:128):48;
                        var data=new float[3*h*width];
                        for(int j=0;j<data.Length;j++)data[j]=(float)(2*random.NextDouble()-1);
                        var input=NamedOnnxValue.CreateFromTensor("x",new DenseTensor<float>(data,new[]{1,3,h,width}));
                        var a=Run(source,input);
                        var b=Run(folded,input);
                        int steps=detect?h*width:width/8;
                        if(a.Length!=b.Length || a.Length==0 || a.Length%steps!=0)throw new InvalidDataException(file);
                        int size=a.Length/steps;
                        for(int i=0;i<a.Length;i+=size){
                            int left=i,right=i;
                            for(int j=i;j<i+size;j++){
                                error=Math.Max(error,Math.Abs(a[j]-b[j]));
                                if(a[j]>a[left])left=j;
                                if(b[j]>b[right])right=j;
                            }
                            if(!(error<.001f) || left!=right || detect && (a[i]>.3f)!=(b[i]>.3f))
                                throw new InvalidDataException(file+" changed at width "+width+", step "+i/size);
                            decisions++;
                        }
                    }
                    Console.WriteLine("{0} matched {1} decisions, max difference {2}",file+(dense?" dense":""),decisions,error);
                }
            }
        }
    }
}
