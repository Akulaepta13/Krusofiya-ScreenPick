using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal sealed class LocalTranslator {
    internal readonly string Folder;
    internal LocalTranslator(string folder){Folder=folder;}

    static readonly string Bundled=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Translation");
    internal static LocalTranslator Find(string downloaded){
#if LOCAL_TRANSLATION
        // A damaged offline distribution must never silently submit screen text to Google.
        return new LocalTranslator(Bundled);
#else
        if(Directory.Exists(Bundled))return new LocalTranslator(Bundled);
        return File.Exists(Path.Combine(downloaded,"ScreenPick.pack"))?new LocalTranslator(downloaded):null;
#endif
    }

    readonly object gate=new object();
    Process worker;
    int generation;
    Timer idle;

    Process Start(){
        var info=new ProcessStartInfo(Path.Combine(Folder,"python.exe"),"-I -B translate.py"){
            WorkingDirectory=Folder,CreateNoWindow=true,UseShellExecute=false,
            RedirectStandardInput=true,RedirectStandardOutput=true
        };
        return Process.Start(info);
    }

    static void Stop(Process process){
        try{if(!process.HasExited)process.Kill();}
        catch(InvalidOperationException){}
        catch(System.ComponentModel.Win32Exception){}
    }

    void Close(){
        if(worker==null)return;
        Stop(worker);
        worker.Dispose();worker=null;
    }
    internal bool TryStopWorker(){
        if(!Monitor.TryEnter(gate))return false;
        try{
            if(idle!=null){idle.Dispose();idle=null;}
            if(worker!=null){
                Stop(worker);
                if(!worker.WaitForExit(250))return false;
            }
            Close();
            return true;
        }finally{Monitor.Exit(gate);}
    }

    internal async void Warm(string language){
        // No screen text goes to the worker while Windows OCR is running.
        try{await Translate(language,new string[0],CancellationToken.None);}
        catch(Exception){ /* A real request retries and reports the error in the overlay. */ }
    }

    internal Task<string[]> Translate(string language,string[] text,CancellationToken token){
        if(language!="ru" && language!="en")throw new ArgumentException("Unsupported target");
        return Task.Run(delegate{
            lock(gate){
                token.ThrowIfCancellationRequested();
                int id=++generation;
                if(idle!=null){idle.Dispose();idle=null;}
                try{
                    if(worker!=null && worker.HasExited)Close();
                    if(worker==null)worker=Start();
                    var process=worker;
                    using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
                        limit.CancelAfter(12000);
                        using(limit.Token.Register(()=>Stop(process))){
                            string request=language;
                            if(text.Length>0)request+="\t"+string.Join("\t",text.Select(s=>Convert.ToBase64String(Encoding.UTF8.GetBytes(s))));
                            process.StandardInput.WriteLine(request);
                            process.StandardInput.Flush();
                            var answer=process.StandardOutput.ReadLine();
                            token.ThrowIfCancellationRequested();
                            if(limit.IsCancellationRequested)throw new TimeoutException();
                            if(answer==null)throw new IOException("Local translator stopped");
                            if(text.Length==0 && answer=="")return new string[0];
                            var values=answer.Split('\t');
                            if(values.Length!=text.Length)throw new InvalidDataException();
                            return values.Select(s=>Encoding.UTF8.GetString(Convert.FromBase64String(s))).ToArray();
                        }
                    }
                }catch{
                    Close();token.ThrowIfCancellationRequested();throw;
                }finally{
                    if(worker!=null)idle=new Timer(delegate{
                        lock(gate)if(generation==id)Close();
                    },null,120000,Timeout.Infinite);
                }
            }
        },token);
    }
}
