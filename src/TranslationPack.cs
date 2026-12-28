using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;

internal static class TranslationPack {
    // The build and the on-demand installer use the same pinned, embedded list.
    static Stream Resource(string name){
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
    }
    static string[][] Assets(){
        using(var reader=new StreamReader(Resource("TranslationAssets.tsv")))
            return reader.ReadToEnd().Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(line=>line.Split('\t')).ToArray();
    }

    internal static int DownloadMB {get{return (int)Math.Ceiling(Assets().Sum(a=>long.Parse(a[2]))/1000000d);}}

    internal static void CopyVerified(Stream input,Stream output,long size,string digest,Action<long> progress,CancellationToken token){
        var buffer=new byte[65536];
        using(var sha=SHA256.Create()){
            long total=0;
            int count;
            while((count=input.Read(buffer,0,buffer.Length))!=0){
                token.ThrowIfCancellationRequested();
                total+=count;
                if(total>size)throw new InvalidDataException();
                sha.TransformBlock(buffer,0,count,null,0);
                output.Write(buffer,0,count);
                progress(total);
            }
            sha.TransformFinalBlock(buffer,0,0);
            if(total!=size || BitConverter.ToString(sha.Hash).Replace("-","")!=digest)
                throw new InvalidDataException();
        }
    }

    static void Download(string[] asset,string path,Action<long> progress,CancellationToken token){
        var address=new Uri(asset[1]);
        long size=long.Parse(asset[2]);
        for(int hop=0;hop<6;hop++){
            token.ThrowIfCancellationRequested();
            if(address.Scheme!="https" || !address.IsDefaultPort || address.UserInfo.Length!=0)
                throw new InvalidDataException();
            var request=(HttpWebRequest)WebRequest.Create(address);
            request.UserAgent="Krusofiya-ScreenPick";
            request.AllowAutoRedirect=false;
            request.Timeout=request.ReadWriteTimeout=30000;
            request.CachePolicy=new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            using(token.Register(request.Abort))
            using(var response=(HttpWebResponse)request.GetResponse()){
                int code=(int)response.StatusCode;
                if(code==301 || code==302 || code==303 || code==307 || code==308){
                    if(!Uri.TryCreate(address,response.Headers["Location"],out address))throw new InvalidDataException();
                    continue;
                }
                if(code!=200 || (response.ContentLength>=0 && response.ContentLength!=size))throw new InvalidDataException();
                using(var input=response.GetResponseStream())
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    CopyVerified(input,output,size,asset[3],progress,token);
                return;
            }
        }
        throw new InvalidDataException();
    }

    static void Expand(string path,string root,CancellationToken token){
        bool wheel=path.EndsWith(".whl");
        using(var file=File.OpenRead(path))
        using(var zip=new ZipArchive(file,ZipArchiveMode.Read)){
            foreach(var entry in zip.Entries){
                token.ThrowIfCancellationRequested();
                string name=entry.FullName;
                if(entry.Name.Length==0)continue;
                if(name.Contains("..") || name.StartsWith("/") || name.Contains(":") || name.Contains("\\"))
                    throw new InvalidDataException();
                if(wheel && !Regex.IsMatch(name,@"^(ctranslate2|pycld2|sentencepiece|sentencepiece\.libs)/.+\.(pyd|dll|py)") &&
                    name!="pycld2-0.42.dist-info/licenses/LICENSE")continue;
                string target=Path.Combine(root,name);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using(var input=entry.Open())
                using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    input.CopyTo(output);
            }
        }
        File.Delete(path);
    }

    static void Check(string folder,CancellationToken token){
        var info=new ProcessStartInfo(Path.Combine(folder,"python.exe"),"-I -B translate.py --check"){
            WorkingDirectory=folder,CreateNoWindow=true,UseShellExecute=false
        };
        using(var process=Process.Start(info)){
            try{
                var time=Stopwatch.StartNew();
                while(!process.WaitForExit(100)){
                    token.ThrowIfCancellationRequested();
                    if(time.ElapsedMilliseconds>60000)throw new TimeoutException();
                }
                if(process.ExitCode!=0)throw new InvalidOperationException("Translation check failed");
            }finally{
                if(!process.HasExited){process.Kill();process.WaitForExit(3000);}
            }
        }
    }

    internal static void Remove(string target){
        if(!Directory.Exists(target))return;
        if(!File.Exists(Path.Combine(target,"ScreenPick.pack")) ||
           (File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new UnauthorizedAccessException();
        // If a worker still has the package open, fail before deleting any of its files.
        string retired=target+"-"+Guid.NewGuid().ToString("N");
        Directory.Move(target,retired);
        Directory.Delete(retired,true);
    }

    internal static void Install(string target,Action<int> report,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(Directory.Exists(target))throw new IOException("Package directory already exists");
        var drive=new DriveInfo(Path.GetPathRoot(target));
        if(drive.AvailableFreeSpace<620000000)throw new IOException("Insufficient space");
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var assets=Assets();
        long done=0,total=assets.Sum(a=>long.Parse(a[2]));
        int previous=-1;
        string stage=target+"-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try{
            // Check that all upstreams are reachable before fetching the two large weights.
            foreach(var asset in assets.OrderBy(a=>long.Parse(a[2]))){
                string path=Path.Combine(stage,asset[0]);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                Download(asset,path,bytes=>{
                    int percent=(int)((done+bytes)*100/total);
                    if(percent!=previous)report(previous=percent);
                },token);
                done+=long.Parse(asset[2]);
                if(path.EndsWith(".zip") || path.EndsWith(".whl"))Expand(path,stage,token);
            }
            foreach(string name in new[]{"translate.py","TRANSLATION.md"})
                using(var input=Resource(name))
                using(var output=new FileStream(Path.Combine(stage,name),FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    input.CopyTo(output);
            token.ThrowIfCancellationRequested();
            Check(stage,token);
            token.ThrowIfCancellationRequested();
            File.WriteAllText(Path.Combine(stage,"ScreenPick.pack"),"ru-en-v1");
            Directory.Move(stage,target);
        }finally{
            if(Directory.Exists(stage)){
                try{Directory.Delete(stage,true);}
                catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
