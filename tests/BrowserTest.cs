using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Web.WebView2.Core;

#if !UPDATE_WINDOW_TEST || !BROWSER_TEST
#error Isolated browser profile required
#endif

static class BrowserTest {
    [STAThread] static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{await new Motion(true).CheckBrowser();app.Shutdown(0);}
            catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run();
    }
}

sealed partial class Motion {
    static async Task Until(Func<bool> condition,string message){
        var time=Stopwatch.StartNew();
        while(!condition()){
            if(time.ElapsedMilliseconds>7200)throw new TimeoutException(message);
            await Task.Delay(20);
        }
    }
    internal async Task CheckBrowser(){
        desktop=true;primeHome=false;InitGestures();
        host.ShowActivated=false;host.ShowInTaskbar=false;host.Topmost=false;
        host.WindowStartupLocation=WindowStartupLocation.Manual;
        host.Left=-18000;host.Top=-14000;animate.IsChecked=true;
        try{
            host.Show();EnterBar();
            privateMode=true;input.Text="local";
            await Task.Delay(60);
            if(web!=null || boot!=null)throw new Exception("local mode started browser");
            input.Clear();privateMode=false;
            input.Text="hello";var early=boot;
            await Until(()=>web!=null,"controller not created");
            privateMode=true;ApplyPrivacy();
            await Until(()=>early.IsCompleted,"startup cancellation");
            if(web!=null || boot!=null || early.Status==TaskStatus.RanToCompletion)throw new Exception("late startup");
            Console.WriteLine("PASS local mode and cancellation during startup");
            privateMode=false;ApplyPrivacy();
            input.Clear();input.Text="abc";var original=boot;
            input.Clear();input.SelectedText="abc";
            await Until(()=>original.IsCompleted,"startup");
            var session=await original;
            if(boot!=original || live)throw new Exception("repeated preload or backdrop change");
            int main=Thread.CurrentThread.ManagedThreadId;
            const string url="https://screenpick.invalid/test";
            int requests=0;
            var browser=await session.Inspect(c=>{
                c.AddWebResourceRequestedFilter(Home,CoreWebView2WebResourceContext.Document);
                c.AddWebResourceRequestedFilter(url,CoreWebView2WebResourceContext.Document);
                c.WebResourceRequested+=(s,e)=>{
                    if(e.Request.Uri==url)Interlocked.Increment(ref requests);
                    else if(e.Request.Uri!=Home)return;
                    var bytes=Encoding.UTF8.GetBytes("<!doctype html><title>Test</title><body>Ready</body>");
                    e.Response=c.Environment.CreateWebResourceResponse(new MemoryStream(bytes),200,"OK","Content-Type: text/html\r\nCache-Control: no-store");
                };
                return Thread.CurrentThread.ManagedThreadId;
            });
            if(browser==main)throw new Exception("engine on overlay dispatcher");
            Console.WriteLine("PASS separate browser thread and reuse after retyping");
            primeHome=true;
            Prepare();
            await Until(()=>homeReady,"home preload");
            if(showing || pending || live || requests!=0 || input.Text!="abc" || session.Source!=Home)
                throw new Exception("preload changed search state");
            Console.WriteLine("PASS home preload leaves the query and overlay untouched");
            for(int i=0;i<3;i++){
                await Search(url,null);
                await Until(()=>revealed && sheet.IsHitTestVisible && exposure>=1,"page visible");
                if(!web.IsVisible || session.Source!=url || session!=web.Session || await session.ExecuteScriptAsync("document.body.textContent")!="\"Ready\"")
                    throw new Exception("missing document");
                Escape();await Task.Delay(i==0?50:430);
            }
            if(requests!=3 || web.IsVisible || showing || boot!=original)throw new Exception("repeated search");
            Console.WriteLine("PASS three searches, rapid reopen, script, Escape");
            Reset();await Task.Delay(70);
            input.Clear();input.Text="start";
            await Until(()=>web!=null,"second controller");
        }finally{host.Close();}
    }
}
