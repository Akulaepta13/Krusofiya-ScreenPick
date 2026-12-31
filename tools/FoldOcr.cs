// Build-time rewrite of the pinned PP-OCRv5 exports. No runtime or CPU-specific operators.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Google.Protobuf;
using Onnx;

sealed class FoldOcr {
    readonly Dictionary<string,TensorProto> constants=new Dictionary<string,TensorProto>();
    readonly Dictionary<string,NodeProto> producers=new Dictionary<string,NodeProto>();
    readonly HashSet<string> removed=new HashSet<string>();
    ILookup<string,NodeProto> users;
    bool foldPaddedInput;

    NodeProto Next(NodeProto n,string op){
        if(n==null)return null;
        var edges=users[n.Output[0]];
        return edges.Count()==1 && edges.First().OpType==op?edges.First():null;
    }

    NodeProto Source(string name,string op){
        NodeProto n;
        return !removed.Contains(name) && producers.TryGetValue(name,out n) && n.OpType==op?n:null;
    }

    static string Other(NodeProto n,string input){
        return n.Input[0]==input?n.Input[1]:n.Input[0];
    }

    float[] Values(string name){
        var t=constants[name];
        if(t.DataType!=1 || t.RawData.Length==0)throw new InvalidDataException(name);
        var values=new float[t.RawData.Length/4];
        Buffer.BlockCopy(t.RawData.ToByteArray(),0,values,0,t.RawData.Length);
        return values;
    }

    float Scalar(NodeProto n,string input){
        return Values(Other(n,input)).Single();
    }

    void Store(string name,float[] values,params long[] shape){
        var bytes=new byte[values.Length*4];
        Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
        var t=new TensorProto{Name=name,DataType=1,RawData=ByteString.CopyFrom(bytes)};
        t.Dims.Add(shape);
        constants.Add(name,t);
    }

    void FoldInput(NodeProto conv,float[] weights,float[] bias){
        bool unpadded=conv.Attribute.Any(a=>a.Name=="pads" && a.Ints.All(p=>p==0));
        if(!unpadded && !foldPaddedInput)return;
        var add=Source(conv.Input[0],"Add");
        if(add==null || Next(add,"Conv")!=conv)return;
        var mul=add.Input.Select(i=>Source(i,"Mul")).FirstOrDefault(n=>n!=null);
        if(mul==null || Next(mul,"Add")!=add)return;
        var data=mul.Input.Single(i=>!constants.ContainsKey(i));
        float scale=Scalar(mul,data),shift=Scalar(add,mul.Output[0]);
        // Padding changes the shift at the edges. A separate depthwise 1x1 preserves
        // it and lets ORT keep the same channel layout across both convolutions.
        if(!unpadded){
            var group=conv.Attribute.SingleOrDefault(a=>a.Name=="group");
            int channels=bias.Length;
            if(group==null || group.I<=1 || group.I!=channels || constants[conv.Input[1]].Dims[1]!=1)return;
            string name=add.Output[0];
            Store(name+"_scale",Enumerable.Repeat(scale,channels).ToArray(),channels,1,1,1);
            Store(name+"_shift",Enumerable.Repeat(shift,channels).ToArray(),channels);
            add.OpType="Conv";
            add.Input.Clear();add.Input.Add(data);add.Input.Add(name+"_scale");add.Input.Add(name+"_shift");
            add.Attribute.Clear();add.Attribute.Add(group.Clone());
            removed.Add(mul.Output[0]);
            return;
        }
        int stride=weights.Length/bias.Length;
        for(int c=0;c<bias.Length;c++){
            double sum=0;
            for(int j=c*stride;j<(c+1)*stride;j++){
                sum+=weights[j];
                weights[j]*=scale;
            }
            bias[c]=(float)(bias[c]+shift*sum);
        }
        conv.Input[0]=data;
        removed.Add(mul.Output[0]);removed.Add(add.Output[0]);
    }

    bool Fold(NodeProto conv){
        var add=Next(conv,"Add");
        if(add==null || conv.Input.Count!=2)return false;
        string biasName=Other(add,conv.Output[0]);
        var reshape=Source(biasName,"Reshape");
        if(reshape!=null)biasName=reshape.Input[0];
        if(!constants.ContainsKey(biasName))return false;
        var shape=constants[conv.Input[1]].Dims.ToArray();
        var bias=Values(biasName);
        var weights=Values(conv.Input[1]);
        if(bias.Length!=shape[0])throw new InvalidDataException(biasName);
        FoldInput(conv,weights,bias);
        var last=add;
        var mul=Next(add,"Mul");
        var offset=Next(mul,"Add");
        if(offset!=null){
            float scale=Scalar(mul,add.Output[0]),shift=Scalar(offset,mul.Output[0]);
            for(int j=0;j<weights.Length;j++)weights[j]*=scale;
            for(int j=0;j<bias.Length;j++)bias[j]=(float)((double)bias[j]*scale+shift);
            removed.Add(mul.Output[0]);removed.Add(offset.Output[0]);
            last=offset;
        }
        string key=conv.Output[0];
        Store(key+"_w",weights,shape);
        Store(key+"_b",bias,bias.Length);
        conv.Input[1]=key+"_w";conv.Input.Add(key+"_b");
        if(reshape!=null && Next(reshape,"Add")==add)removed.Add(reshape.Output[0]);
        removed.Add(add.Output[0]);
        conv.Output[0]=last.Output[0];
        return true;
    }

    void Write(string path,string destination){
        string file=Path.GetFileName(path);
        foldPaddedInput=file=="PP-OCRv5_mobile_rec.onnx" || file=="PP-OCRv5_mobile_det.onnx" ||
            file=="latin_PP-OCRv5_mobile_rec.onnx";
        ModelProto model;
        using(var input=File.OpenRead(path))model=ModelProto.Parser.ParseFrom(input);
        var graph=model.Graph;
        var aliases=new Dictionary<string,string>();
        var nodes=new List<NodeProto>();
        foreach(var t in graph.Initializer)constants.Add(t.Name,t);
        foreach(var n in graph.Node){
            for(int i=0;i<n.Input.Count;i++){
                string src;
                if(aliases.TryGetValue(n.Input[i],out src))n.Input[i]=src;
            }
            string name=n.Output.Single();
            if(n.OpType=="Identity")aliases.Add(name,n.Input[0]);
            else if(n.OpType=="Constant"){
                var t=n.Attribute.Single().T;
                t.Name=name;constants.Add(name,t);
            }else{
                producers.Add(name,n);
                nodes.Add(n);
            }
        }
        users=nodes.SelectMany(n=>n.Input.Select(i=>new{input=i,node=n})).ToLookup(e=>e.input,e=>e.node);
        int folded=0;
        foreach(var node in nodes)
            if(node.OpType=="Conv" && Fold(node))folded++;
        if(folded!=(Path.GetFileName(path).EndsWith("_det.onnx",StringComparison.Ordinal)?52:32))throw new InvalidDataException(path);
        // A rewritten Conv takes the name of the last operation in its chain.
        var kept=nodes.Where(n=>n.OpType=="Conv" || !removed.Contains(n.Output[0])).ToList();
        var names=new HashSet<string>(kept.SelectMany(n=>n.Input));
        graph.Node.Clear();graph.Node.Add(kept);
        graph.Initializer.Clear();
        foreach(string k in names.Where(constants.ContainsKey).OrderBy(k=>k,StringComparer.Ordinal))
            graph.Initializer.Add(constants[k]);
        graph.ValueInfo.Clear();
        // In IR 4+ constant initializers need not also be graph inputs.
        model.IrVersion=Math.Max(6,model.IrVersion);
        model.DocString+="\nScreenPick: folded constant affine operations into FP32 convolutions.";
        using(var output=File.Create(destination))model.WriteTo(output);
    }

    static void Main(string[] args){
        foreach(var path in args.Skip(1))
            new FoldOcr().Write(path,Path.Combine(args[0],Path.GetFileName(path)));
    }
}
