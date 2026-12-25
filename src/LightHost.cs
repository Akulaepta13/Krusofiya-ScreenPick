using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

// The search controller can occupy the input dispatcher for several frames.
// Keep only the decorative light on its own dispatcher, never the capture or user input.
internal sealed partial class LightHost : FrameworkElement {
    readonly HostVisual layer=new HostVisual();
    readonly VisualCollection layers;
    ContainerVisual lights,local;
    volatile bool arranged;
    Rect[] screens;
    Action<ContainerVisual> queued;
    bool started;
    static double Now {get{return Stopwatch.GetTimestamp()*1000d/Stopwatch.Frequency;}}

    internal LightHost(){
        layers=new VisualCollection(this);
        layers.Add(layer);
        IsHitTestVisible=false;
    }
    protected override int VisualChildrenCount {get{return layers.Count;}}
    protected override Visual GetVisualChild(int index){return layers[index];}

    // If the worker hasn't connected by handoff, keep this pulse on the UI thread.
    // Transfer the pending commands once. The worker takes over on the next capture.
    internal void EnsureOpening(){
        if(queued==null)return;
        local=new ContainerVisual();
        layers.Add(local);
        var pending=queued;
        queued=null;
        pending(local);
    }
    internal bool Started {get{return started;}}
    internal bool Ready {get{return local!=null || arranged;}}

    void Render(){
        var loop=Dispatcher.CurrentDispatcher;
        using(var target=new VisualTarget(layer)){
            var group=new ContainerVisual();
            target.RootVisual=group;
            loop.ShutdownStarted+=delegate{foreach(EdgeLight edge in group.Children)edge.Stop();};
            Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(delegate{
                lights=group;
                if(queued!=null)Post(queued);
                queued=null;
            }));
            Dispatcher.Run();
        }
    }
    void Post(Action<ContainerVisual> action){
        if(local!=null)action(local);
        else if(lights==null)queued+=action;
        else lights.Dispatcher.BeginInvoke(action,lights);
    }
    void Each(Action<EdgeLight> action){
        Post(group=>{foreach(EdgeLight edge in group.Children)action(edge);});
    }
    internal void SetScreens(Rect[] areas){
        if(screens==null && areas==null)return;
        screens=areas;
        if(started)Resize();
    }
    void Resize(){
        var size=RenderSize;
        // Play can precede the first arrange. Its targets must exist even at zero size.
        var source=PresentationSource.FromVisual(this);
        double scale=source==null?1:source.CompositionTarget.TransformToDevice.M11;
        var layout=screens??new[]{new Rect(size)};
        Post(group=>{
            var children=group.Children;
            while(children.Count>layout.Length){
                var last=(EdgeLight)children[children.Count-1];
                last.Stop();children.Remove(last);
            }
            for(int i=0;i<layout.Length;i++){
                if(i==children.Count)children.Add(new EdgeLight());
                var edge=(EdgeLight)children[i];
                edge.PixelScale=scale;
                edge.Measure(layout[i].Size);
                edge.Arrange(layout[i]);
                edge.UpdateLayout();
            }
            if(group.Dispatcher!=Dispatcher && layout.Length>0 && layout[0].Width>0 && layout[0].Height>0)
                arranged=true;
        });
    }
    protected override void OnRenderSizeChanged(SizeChangedInfo change){
        base.OnRenderSizeChanged(change);
        if(started)Resize();
    }
    internal void Play(double intensity,double offset=0){
        double start=Now-offset;
        if(!started){
            var thread=new Thread(Render){IsBackground=true,Name="ScreenPick light"};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            started=true;
            Resize();
        }
        Each(edge=>edge.Play(intensity,Now-start));
    }
    internal void FadeOut(double duration=180){
        if(!started)return;
        double end=Now+duration;
        Each(edge=>{
            double left=end-Now;
            if(left>0)edge.FadeOut(left);else edge.Stop();
        });
    }
    internal void Stop(){
        if(!started)return;
        Each(edge=>edge.Stop());
        if(local==null)return;
        layers.Remove(local);
        local=null;
        Resize();
    }
    internal void Shutdown(){
        if(local!=null)Stop();
        if(started)Post(edge=>edge.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Background));
    }
}
