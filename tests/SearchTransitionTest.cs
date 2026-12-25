using System;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using Drawing=System.Drawing;

#if !UPDATE_WINDOW_TEST
#error Isolated profile required
#endif
static class SearchTransitionTest {
    [STAThread] public static int Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate{
            try{await new Motion(false).CheckRepeatSearch();app.Shutdown(0);}
            catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
        };
        return app.Run();
    }
}

sealed partial class Motion {
    internal async Task CheckRepeatSearch(){
        desktop=true;InitGestures();
        host.ShowActivated=false;host.ShowInTaskbar=false;host.Topmost=false;
        host.WindowStartupLocation=WindowStartupLocation.Manual;
        host.Left=-20000;host.Top=-16000;animate.IsChecked=true;
        try{
            host.Show();EnterBar();
            input.Text="2026";
            await Task.Delay(450);
            var root=Get<Grid>("root");
            var scale=PresentationSource.FromVisual(host).CompositionTarget.TransformToDevice;
            double worst=0;
            for(int i=0;i<3;i++){
                BeforeSearch();pending=true;Gather(++serial);
                await Task.Delay(Duration+120);
                if(!sheet.IsHitTestVisible)throw new Exception("open incomplete");
                var error=scale.Transform(destination.TopLeft-sheet.TranslatePoint(new Point(),root));
                Console.WriteLine("opening "+(i+1)+" alignment, px: "+error);
                worst=Math.Max(worst,error.Length);
                Escape();await Task.Delay(ReturnMs+130);
            }
            if(worst>.5)throw new Exception("stale search bounds on reopen");
            int w=(int)Math.Round(host.ActualWidth*scale.M11),h=(int)Math.Round(host.ActualHeight*scale.M22);
            int x=w/2,y=h/2;
            await CheckSearchLayout(new Drawing.Rectangle(-x,0,w,h),new Drawing.Rectangle(-x,0,x,h),new Drawing.Rectangle(0,60,w-x,h-60));
            await CheckSearchLayout(new Drawing.Rectangle(0,-y,w,h),new Drawing.Rectangle(150,-y,w-300,y),new Drawing.Rectangle(0,0,w,h-y));
        }finally{host.Close();}
    }
    async Task CheckSearchLayout(Drawing.Rectangle desk,Drawing.Rectangle a,Drawing.Rectangle b){
        var root=Get<Grid>("root");
        var screens=new[]{RelativeToDesktop(a,desk),RelativeToDesktop(b,desk)};
        frozen=new System.Windows.Media.Imaging.WriteableBitmap(desk.Width,desk.Height,96,96,System.Windows.Media.PixelFormats.Bgr32,null);
        foreach(var screen in new[]{a,b}){
            LayoutDisplays(desk,screens,new Drawing.Point(screen.Left+50,screen.Top+50));
            host.UpdateLayout();
            if(!PanelArea.Contains(Center(dock,root)) || Math.Abs(Center(dock,root).X-PanelCenter)>1)
                throw new Exception("toolbar "+Center(dock,root)+" outside "+PanelArea+" host "+host.Width+" x "+host.Height+" actual "+host.RenderSize+" dock "+dock.RenderSize);
            foreach(int position in new[]{0,1,2}){
                side=position!=0;searchLeft=position==1;
                region=side?new Rect(PanelPixels.Left+40,PanelPixels.Top+95,80,60):Rect.Empty;
                BeforeSearch();pending=true;Gather(++serial);
                await Task.Delay(Duration+140);
                var actual=new Rect(sheet.TranslatePoint(new Point(),Get<Grid>("root")),sheet.RenderSize);
                if(!sheet.IsHitTestVisible || !PanelArea.Contains(actual))throw new Exception("page crosses seam: "+actual+" "+PanelArea);
                if(position==0 && (destination.TopLeft-actual.TopLeft).Length>.5)throw new Exception("misaligned search");
                Escape();await Task.Delay(ReturnMs+130);
            }
            Console.WriteLine("PASS centered and side searches on "+screen);
        }
    }
}
