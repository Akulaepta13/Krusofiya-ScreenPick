using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

sealed partial class Motion {
    // Only the clipping surface lives on the overlay dispatcher. The browser owns its STA.
    sealed class BrowserHost : HwndHost {
        [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern IntPtr CreateWindowEx(int ex,string cls,string title,int style,int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
        [DllImport("user32.dll")] internal static extern bool DestroyWindow(IntPtr handle);
        internal static IntPtr Container(IntPtr parent,bool visible=false){
            var handle=CreateWindowEx(0,"STATIC","",visible?0x52000000:0x42000000,0,0,1,1,parent,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            return handle;
        }
        internal BrowserSession Session {get;private set;}
        BrowserSession starting;
        protected override HandleRef BuildWindowCore(HandleRef parent){
            return new HandleRef(this,Container(parent.Handle));
        }
        protected override void DestroyWindowCore(HandleRef window){
            if(starting!=null)starting.Close();
            if(Session!=null)Session.Close();
            Session=starting=null;
            DestroyWindow(window.Handle);
        }
        internal async Task Start(Motion owner,string path){
            if(Handle==IntPtr.Zero)throw new InvalidOperationException(Ui.T("Окно поиска недоступно"));
            starting=new BrowserSession(owner,this);
            var session=starting;
            await session.Start(Handle,path);
            if(owner.closed || owner.web!=this || session!=starting)throw new OperationCanceledException();
            Session=session;starting=null;
            SyncSize();
            IsVisibleChanged+=delegate{
                // Hide the clipping window before Chromium drops its last frame.
                if(Session==null)return;
                if(IsVisible)Session.Visible(true);
                else Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(delegate{
                    if(Session!=null && !IsVisible)Session.Visible(false);
                }));
            };
        }
        void SyncSize(){
            if(Session==null)return;
            var source=PresentationSource.FromVisual(this);
            if(source==null || source.CompositionTarget==null)return;
            var scale=source.CompositionTarget.TransformToDevice;
            Session.Resize((int)Math.Round(ActualWidth*scale.M11),(int)Math.Round(ActualHeight*scale.M22));
        }
        protected override void OnWindowPositionChanged(Rect rc){
            base.OnWindowPositionChanged(rc);SyncSize();
        }
        protected override bool TabIntoCore(TraversalRequest request){
            if(Session==null || !IsVisible || !Focusable)return false;
            Session.Focus(request.FocusNavigationDirection==FocusNavigationDirection.Previous?CoreWebView2MoveFocusReason.Previous:CoreWebView2MoveFocusReason.Next);
            return true;
        }
        internal void FocusPage(){
            if(Session!=null && IsVisible && Focusable)Session.Focus(CoreWebView2MoveFocusReason.Programmatic);
        }
    }

    sealed class BrowserSession {
        readonly Motion owner;
        readonly BrowserHost view;
        readonly Dispatcher ui;
        readonly TaskCompletionSource<bool> started=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        volatile Dispatcher worker;
        volatile bool stopping;
        IntPtr window;
        CoreWebView2Controller controller;
        CoreWebView2 core;
        internal string Source="about:blank";
        internal bool CanGoBack;
        internal BrowserSession(Motion owner,BrowserHost view){
            this.owner=owner;this.view=view;ui=owner.host.Dispatcher;
        }
        internal Task Start(IntPtr parent,string path){
            var thread=new Thread(new ThreadStart(delegate{
                worker=Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(worker));
                worker.BeginInvoke(new Action(()=>Initialize(parent,path)));
                try{Dispatcher.Run();}
                finally{
                    if(controller!=null)ReleaseController();
                    if(window!=IntPtr.Zero)BrowserHost.DestroyWindow(window);
                }
            })){IsBackground=true,Name="ScreenPick WebView2"};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return started.Task;
        }
        // Compile the first search path while Google loads. Never call UI code here.
        void PrepareSearch(){
            var request=Active;
            if(stopping || request==null || !request.HomeOnly)return;
            RuntimeHelpers.PrepareDelegate(new Action(owner.BeforeSearch));
            RuntimeHelpers.PrepareDelegate(new Action<int>(owner.Gather));
            RuntimeHelpers.PrepareDelegate(new Action<int>(owner.StartFlow));
        }
        async void Initialize(IntPtr parent,string path){
            try{
                if(stopping)return;
                StartSearchProfile();
                var opts=new CoreWebView2EnvironmentOptions{ScrollBarStyle=CoreWebView2ScrollbarStyle.FluentOverlay};
                var env=await CoreWebView2Environment.CreateAsync(null,path,opts);
                if(stopping)return;
                window=BrowserHost.Container(parent,true);
                controller=await env.CreateCoreWebView2ControllerAsync(window);
                if(stopping)return;
                controller.IsVisible=false;
                controller.DefaultBackgroundColor=System.Drawing.Color.FromArgb(34,35,41);
                core=controller.CoreWebView2;
                Configure();
#if LOAD
                env.BrowserProcessExited+=delegate{owner.gone.TrySetResult(true);if(stopping)worker.BeginInvokeShutdown(DispatcherPriority.Normal);};
#endif
                started.TrySetResult(true);
            }catch(Exception ex){started.TrySetException(ex);stopping=true;}
            finally{if(stopping)worker.BeginInvokeShutdown(DispatcherPriority.Normal);}
        }
        void ReleaseController(){
            try{controller.Close();}catch(COMException){}catch(InvalidOperationException){}
            controller=null;
        }
        internal void Close(){
            stopping=true;Cancel();
            if(started.TrySetCanceled() || worker==null)return;
            worker.BeginInvoke(new Action(delegate{
                if(controller!=null)ReleaseController();
#if LOAD
                if(core!=null && !owner.gone.Task.IsCompleted)return;
#endif
                worker.BeginInvokeShutdown(DispatcherPriority.Normal);
            }));
        }
        void Report(Action action){
            if(!stopping)ui.BeginInvoke(new Action(delegate{
                if(!stopping && !owner.closed && owner.web==view)action();
            }));
        }
        void Failed(){Report(delegate{owner.Reset();if(owner.pending || owner.showing)owner.Escape();});}
        void Post(Action action){
            if(stopping)return;
            worker.BeginInvoke(new Action(delegate{
                if(stopping)return;
                try{action();}catch(InvalidOperationException){Failed();}catch(COMException){Failed();}catch(ArgumentException){Failed();}
            }));
        }
        internal void Visible(bool on){Post(()=>controller.IsVisible=on);}
        internal void Resize(int w,int h){
            Post(delegate{
                SetWindowPos(window,IntPtr.Zero,0,0,w,h,0x14);
                controller.Bounds=new System.Drawing.Rectangle(0,0,w,h);
                controller.NotifyParentWindowPositionChanged();
            });
        }
        void ForPage(Action action){
            var r=current;
            if(r!=null)Post(delegate{if(r==Active)action();});
        }
        internal void Focus(CoreWebView2MoveFocusReason reason){ForPage(()=>controller.MoveFocus(reason));}
        internal void Reload(){ForPage(()=>core.Reload());}
        internal void GoBack(){ForPage(delegate{if(core.CanGoBack)core.GoBack();});}
        internal void Stop(){Cancel();Post(()=>core.Stop());}
        internal bool IsMuted { set{Post(()=>core.IsMuted=value);} }
        internal Task<string> ExecuteScriptAsync(string script){
            var r=current;
            return worker.InvokeAsync(()=>!stopping && Active==r && r!=null ?
                core.ExecuteScriptAsync(script) : Task.FromResult("null")).Task.Unwrap();
        }
#if PREVIEW || LOAD || UPDATE_WINDOW_TEST
        internal Task<T> Inspect<T>(Func<CoreWebView2,T> read){
            return worker.InvokeAsync(()=>read(core)).Task;
        }
        internal Task<string> CallDevToolsProtocolMethodAsync(string command,string json){
            return Inspect(c=>c.CallDevToolsProtocolMethodAsync(command,json)).Unwrap();
        }
        internal string DocumentTitle="";
        internal uint BrowserProcessId;
#endif
        // Replace the request on the UI thread. Only the browser thread advances its navigation.
        sealed class Request {
            internal int Id;
            internal bool HomeOnly,Translate,Committed;
            internal ulong Navigation;
            internal string Address;
            internal TaskCompletionSource<bool> TranslationLoaded;
        }
        volatile Request current;
        Request active;
        Request Active {get{return active==current?active:null;}}
        internal void Cancel(){
            var r=current;
            current=null;
            if(r!=null && r.TranslationLoaded!=null)r.TranslationLoaded.TrySetResult(false);
        }
        internal void UseHome(ulong id){
            var r=new Request{Id=owner.serial,Address=Home,Navigation=id,Committed=true};
            current=r;
            Post(()=>active=r);
        }
        internal void Navigate(string uri,byte[] png=null){Navigate(uri,png,null);}
        internal Task<bool> NavigateTranslation(string uri){
            var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Navigate(uri,null,loaded);
            return loaded.Task;
        }
        void Navigate(string uri,byte[] png,TaskCompletionSource<bool> translationLoaded){
            Cancel();
            var r=new Request{Id=owner.serial,Address=uri,HomeOnly=!owner.showing && uri==Home,
                Translate=translationLoaded!=null,TranslationLoaded=translationLoaded};
            current=r;
            Post(delegate{
                if(current!=r)return;
                active=r;
                if(png!=null)GoogleLens.Post(core,png);
                else core.Navigate(uri);
                if(r.HomeOnly)worker.BeginInvoke(DispatcherPriority.Background,new Action(PrepareSearch));
            });
        }
        void ForCurrentPage(Action action){
            var r=Active;
            if(r!=null)Report(delegate{if(r==current && owner.serial==r.Id && owner.showing)action();});
        }
        void Configure(){
            var settings=core.Settings;
            var agent=settings.UserAgent;
            if(agent.Contains(" Safari/") && !agent.Contains(" Mobile "))
                settings.UserAgent=System.Text.RegularExpressions.Regex.Replace(agent,@"\(Windows [^)]+\)","(Linux; Android 10; K)")
                    .Replace(" Safari/"," Mobile Safari/").Replace(" Edg/"," EdgA/");
            settings.AreHostObjectsAllowed=false;
            settings.IsWebMessageEnabled=false;
            settings.AreDefaultContextMenusEnabled=false;
            settings.IsPasswordAutosaveEnabled=false;
            settings.IsGeneralAutofillEnabled=false;
            settings.IsStatusBarEnabled=false;
#if PREVIEW || LOAD || UPDATE_WINDOW_TEST
            BrowserProcessId=core.BrowserProcessId;
            core.DocumentTitleChanged+=delegate{
                var title=core.DocumentTitle;
                Report(()=>DocumentTitle=title);
            };
#endif
            core.LaunchingExternalUriScheme+=(s,e)=>e.Cancel=true;
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            controller.AcceleratorKeyPressed+=(s,e)=>{
                if(e.KeyEventKind!=CoreWebView2KeyEventKind.KeyDown || (e.VirtualKey!=27 && e.VirtualKey!=116))return;
                bool escape=e.VirtualKey==27;
                e.Handled=true;
                if(e.PhysicalKeyStatus.WasKeyDown!=0)return;
                ForCurrentPage(delegate{if(escape)owner.Escape();else Reload();});
            };
            controller.MoveFocusRequested+=(s,e)=>{
                e.Handled=true;
                var direction=e.Reason==CoreWebView2MoveFocusReason.Previous?FocusNavigationDirection.Previous:FocusNavigationDirection.Next;
                ForCurrentPage(()=>view.MoveFocus(new TraversalRequest(direction)));
            };
            core.ProcessFailed+=(s,e)=>{if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited)Failed();};
            core.NewWindowRequested+=(s,e)=>{
                e.Handled=true;
                string url=e.Uri;
                if(e.IsUserInitiated && Http(url))ForCurrentPage(()=>ForPage(()=>core.Navigate(url)));
            };
            core.NavigationStarting+=(s,e)=>{
                var r=Active;
                var uri=e.Uri;
                ulong id=e.NavigationId;
                if(stopping || r==null){e.Cancel=true;return;}
                if(uri=="about:blank"){e.Cancel=r.Address!=uri;return;}
                if(!Http(uri) || r.Address=="about:blank"){e.Cancel=true;return;}
                if(r.Translate){
                    bool exact=string.Equals(uri,r.Address,StringComparison.Ordinal);
                    if(exact && r.Navigation==0)r.Navigation=id;
                    e.Cancel=!exact || r.Navigation!=id;
                    if(e.Cancel && r.Navigation==id)r.TranslationLoaded.TrySetResult(false);
                    return;
                }
                if(r.HomeOnly || !r.Committed){
                    if(r.Navigation==0 && new Uri(uri).Equals(new Uri(r.Address)))r.Navigation=id;
                    e.Cancel=id!=r.Navigation || (r.HomeOnly && uri!=Home) || (r.Address==GoogleLens.Upload && !GoogleLens.Allowed(uri));
                    if(!e.Cancel)Report(delegate{if(current==r && owner.serial==r.Id)owner.NavigationStarted(id,r.HomeOnly);});
                }else if(id!=r.Navigation && !(r.Address==GoogleLens.Upload && !e.IsUserInitiated && GoogleLens.IsResult(uri))){
                    Report(delegate{if(current==r)owner.firstPage=false;});
                }
            };
            core.SourceChanged+=delegate {
                var url=core.Source;var r=Active;
                if(r!=null)Report(delegate{if(r==current){Source=url;owner.UpdateLocation(url);}});
            };
            core.HistoryChanged+=delegate{
                bool can=core.CanGoBack;
                ForCurrentPage(delegate{CanGoBack=can;owner.UpdateHistory(can);});
            };
            core.ContentLoading+=(s,e)=>{
                ulong id=e.NavigationId;
                Report(delegate{if(id!=0 && owner.nav==id && owner.pending)owner.PreviewContent(owner.serial,id);});
            };
            core.DOMContentLoaded+=(s,e)=>{
                ulong id=e.NavigationId;
                var r=Active;if(r!=null && id==r.Navigation)r.Committed=true;
                if(r!=null && r.Translate)return;
                if(r!=null)Report(delegate{if(r==current)owner.Open(id);});
            };
            core.NavigationCompleted+=(s,e)=>{
                ulong id=e.NavigationId;
                var success=e.IsSuccess;var status=e.HttpStatusCode;var error=e.WebErrorStatus;string url=core.Source;
                var r=Active;if(r!=null && id==r.Navigation && error!=CoreWebView2WebErrorStatus.OperationCanceled)r.Committed=true;
                if(r!=null && r.Translate){
                    if(id==r.Navigation)r.TranslationLoaded.TrySetResult(success && status>=200 && status<300 && r.Address==url);
                    return;
                }
                if(r!=null)Report(delegate{if(r==current)owner.Completed(id,success,status,error,url);});
            };
        }
    }
}
