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
            var entry=dock.Clip;
            input.Text="2026";
            if(entry!=null && dock.Clip!=entry)throw new Exception("typing cut short the toolbar reveal");
            await Task.Delay(450);
            QuietBar(true);
            await Task.Delay(48);
            QuietBar(true,true);
            if(Math.Abs(dock.Opacity-.32)>.001 || Math.Abs(dock.RenderTransform.Value.OffsetY+6)>.001)
                throw new Exception("stale toolbar clock overrides the incoming selection");
            QuietBar(false,true);
            foreach(bool edge in new[]{false,true}){
                side=edge;region=Rect.Empty;
                BeforeSearch();pending=true;Gather(++serial);
                await Task.Delay(232);
                if(sheet.Clip==null)throw new Exception("missed the partial search reveal");
                var bounds=sheet.Clip.Bounds;
                double opacity=page.Opacity;
                Escape();
                if(sheet.Clip==null || sheet.Clip.Bounds!=bounds || Math.Abs(page.Opacity-opacity)>.001)
                    throw new Exception("Escape exposed the full page during a partial reveal");
                await Task.Delay(42);
                side=false;
                BeforeSearch();pending=true;Gather(++serial);
                await Task.Delay(Duration+140);
                if(!sheet.IsHitTestVisible || sheet.Clip!=null || page.Opacity!=1 || token.IsVisible)
                    throw new Exception("cancelled transition damaged the next search");
                Escape();await Task.Delay(ReturnMs+130);
            }
            Console.WriteLine("PASS interrupted toolbar and search reveals, immediate reopen");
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
            SelectMode("video");
            if(Shots.MotionAllowed && (videoBar.Opacity!=0 || videoBar.RenderTransform.Value.OffsetY!=-6))
                throw new Exception("video bar exposed its final frame before the entrance");
            await Task.Delay(310);
            SelectMode("video");
            if(!videoBar.IsVisible || videoBar.Opacity!=1 || videoBar.RenderTransform.Value.OffsetY!=0)
                throw new Exception("repeat selection restarted the video toolbar");
            QuietBar(true,true);
            if(videoBar.Opacity!=dock.Opacity || videoBar.Opacity!=.32)throw new Exception("video remained bright over the selection");
            QuietBar(false,true);
            Console.WriteLine("PASS video entrance, repeat selection and immediate dimming");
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
