using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;

#if !SCREEN_TEXT_TEST || !UPDATE_WINDOW_TEST
#error This benchmark requires the isolated settings and output sinks
#endif

static class ColdOcrStartupTest {
    [STAThread] static int Main(string[] args){
        var boot=Stopwatch.StartNew();
        int hold;
        if(args.Length!=3 || !int.TryParse(args[1],out hold) || hold<0 || hold>1000 ||
            (args[2]!="pair" && args[2]!="evicted")){
            Console.Error.WriteLine("ColdOcrStartupTest <ordinary|png-path> <hold-ms> <pair|evicted>");
            return 2;
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Dispatcher.BeginInvoke((Action)(async delegate{
            try{app.Shutdown(await Motion.MeasureColdOcr(args[0],hold,args[2]=="evicted",boot)?0:1);}
            catch(Exception error){Console.Error.WriteLine(error.GetType().Name+": benchmark failed");app.Shutdown(1);}
        }));
        return app.Run();
    }
}

sealed partial class Motion {
    internal static async Task<bool> MeasureColdOcr(string scene,int hold,bool evicted,Stopwatch boot){
        bool ordinary=scene=="ordinary";
        Point first,last;
        BitmapSource frame;
        if(ordinary){
            frame=FlowFixture(false,out first,out last);
        }else{
            using(var file=File.OpenRead(scene))frame=BitmapFrame.Create(file,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            if(frame.PixelWidth!=1197 || frame.PixelHeight!=1079)throw new InvalidDataException();
            first=new Point(171,384);last=new Point(375,384);
        }
        frame=new FormatConvertedBitmap(frame,PixelFormats.Bgr32,null,0);frame.Freeze();
        frame=Crop(frame,new Rect(0,0,frame.PixelWidth,frame.PixelHeight));
        var ui=new Motion(false){desktop=true,privateMode=true};
        ui.host.Width=frame.PixelWidth;ui.host.Height=frame.PixelHeight;
        ui.animate.IsChecked=false;ui.preload.IsChecked=false;
        ui.InitGestures();
        var screen=new Drawing.Rectangle(0,0,frame.PixelWidth,frame.PixelHeight);
        ui.LayoutDisplays(screen,new[]{screen},new Drawing.Point(15,15));
        using(var process=Process.GetCurrentProcess())try{
            string expected=ordinary?"Windows Search":"иск Google работает Wind";
            var firstPass=await ui.MeasureColdGesture(frame,first,last,ordinary,expected,hold,evicted?"evicted":"cold",boot.Elapsed.TotalMilliseconds,process);
            if(evicted)return firstPass;
            if(ui.frozen!=null)ui.Dismiss(false);
            var secondPass=await ui.MeasureColdGesture(frame,first,last,ordinary,expected,hold,"repeat",boot.Elapsed.TotalMilliseconds,process);
            if(ui.frozen!=null)ui.Dismiss(false);
            var idle=Stopwatch.StartNew();
            await Task.Delay(6200);
            process.Refresh();
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,"IDLE,{0},{1:F1},{2},{3}",
                process.Id,idle.Elapsed.TotalMilliseconds,process.WorkingSet64,process.PrivateMemorySize64));
            return firstPass && secondPass;
        }finally{ui.host.Close();}
    }

    async Task<bool> MeasureColdGesture(BitmapSource frame,Point first,Point last,bool ordinary,string expected,int hold,
        string phase,double setup,Process process){
        int regionCount=0,rasterCount=0,navigation=0;
        string captured=null;
        double copied=-1,release=-1,preview=-1,ready=-1;
        var watch=Stopwatch.StartNew();
        var settled=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherHookEventHandler observe=(sender,args)=>{
            if(preview<0 && dragging && marks.Data!=null && !marks.Data.Bounds.IsEmpty && marks.Parent!=null)
                preview=watch.Elapsed.TotalMilliseconds;
            if(release>=0 && picked!=null && !confirmingText && !waitingForDrag)
                settled.TrySetResult(watch.Elapsed.TotalMilliseconds);
        };
        testRegionAccepted=area=>regionCount++;
        testRasterAccepted=()=>rasterCount++;
        testNavigation=(url,png)=>{navigation++;return Task.CompletedTask;};
        testClipboard=text=>{captured=text;copied=watch.Elapsed.TotalMilliseconds;};
        host.Dispatcher.Hooks.OperationCompleted+=observe;
        try{
            StartFrame(frame);
            var from=View(first);var to=View(last);
            double begin=watch.Elapsed.TotalMilliseconds;
            BeginDrag(MouseButton.Right,from,false,capturedAlt:false,capturedCtrl:false);
            var delta=to-from;
            int steps=hold==0?1:5;
            for(int i=1;i<=steps;i++){
                double remaining=begin+hold*(double)i/steps-watch.Elapsed.TotalMilliseconds;
                if(remaining>0)await Task.Delay((int)Math.Ceiling(remaining));
                pointer=from+delta*((double)i/steps);MarkDrag();observe(this,null);
            }
            release=watch.Elapsed.TotalMilliseconds;
            ReleaseDrag(to);observe(this,null);
            if(await Task.WhenAny(settled.Task,Task.Delay(12000))==settled.Task){
                ready=await settled.Task;
                FlowClick("Копировать");
            }
            process.Refresh();
            double post=ready<0?-1:ready-release;
            bool exact=string.Equals(expected,captured,StringComparison.Ordinal) && navigation==0 && testEngineRequests==0;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "CASE,{0},{1},{2},{3},{4:F1},{5:F1},{6:F1},{7:F1},{8:F1},{9:F1},{10:F1},{11},{12},{13},{14},{15},{16}",
                process.Id,ordinary?"ordinary":"private",phase,hold,setup,begin,release,preview,ready,post,copied,
                process.WorkingSet64,process.PeakWorkingSet64,process.PrivateMemorySize64,regionCount,rasterCount,exact?1:0));
            return exact;
        }finally{
            host.Dispatcher.Hooks.OperationCompleted-=observe;
            testRegionAccepted=null;testRasterAccepted=null;testClipboard=null;testNavigation=null;
        }
    }
}
