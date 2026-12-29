using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

internal sealed class ShortcutMap {
    internal const int Area=0,Desktop=1,Text=2,Video=3,Extra=4,Second=5;
    internal static readonly string[] Defaults={"Win+Shift+S","PrintScreen","Win+Shift+T","Win+Shift+R","",""};
    static readonly string[] Names={"hotArea","hotDesktop","hotText","hotVideo","key","hotSecond"};
    internal string[] Keys=(string[])Defaults.Clone();
    internal bool Enabled;
    // Existing extra bindings for PrtSc, text or video had action-specific behaviour.
    internal int ExtraAction=Area;

    internal ShortcutMap Copy(){
        return new ShortcutMap{Keys=(string[])Keys.Clone(),Enabled=Enabled,ExtraAction=ExtraAction};
    }
    internal static ShortcutMap Read(string[] lines){
        var map=new ShortcutMap();
        bool? enabled=null;
        bool modern=false,printArea=false;
        foreach(string line in lines){
            int split=line.IndexOf('=');
            if(split<0)continue;
            string name=line.Substring(0,split),value=line.Substring(split+1);
            if(name=="snip")enabled=value=="1";
            else if(name=="printArea")printArea=value=="1";
            else if(name=="hotExtraAction"){
                map.ExtraAction=value=="desktop"?Desktop:value=="text"?Text:value=="video"?Video:Area;
                modern=true;
            }else{
                int row=Array.IndexOf(Names,name);
                if(row<0)continue;
                if(row!=Extra)modern=true;
                map.Keys[row]=Hotkeys.Normalize(value)??"";
            }
        }
        // Profiles made before the snip flag already used the system shortcuts.
        map.Enabled=enabled??(lines.Length!=0 && !modern && !Array.Exists(lines,s=>s.StartsWith("printArea=",StringComparison.Ordinal)));
        if(!modern){
            if(printArea){
                map.Keys[Desktop]="";
                if(map.Keys[Extra]!="PrintScreen")map.Keys[Second]="PrintScreen";
            }
            int action=Array.IndexOf(Defaults,map.Keys[Extra]);
            if(action>=Desktop && action<=Video && !(printArea && action==Desktop))map.ExtraAction=action;
        }
        // An old extra key still works by itself. Never activate a second action for it.
        for(int i=0;i<map.Keys.Length;i++){
            string key=map.Keys[i];
            if(key=="" || i==Extra)continue;
            if(key==map.Keys[Extra] || Array.IndexOf(map.Keys,key)<i)map.Keys[i]="";
        }
        return map;
    }
    internal void Save(List<string> lines){
        lines.Add("snip="+(Enabled?"1":"0"));
        for(int i=0;i<Keys.Length;i++)lines.Add(Names[i]+"="+Keys[i]);
        if(ExtraAction!=Area)lines.Add("hotExtraAction="+(ExtraAction==Desktop?"desktop":ExtraAction==Text?"text":"video"));
        if(Keys[Area]=="PrintScreen" || Keys[Second]=="PrintScreen" || (Keys[Extra]=="PrintScreen" && ExtraAction==Area))
            lines.Add("printArea=1");
    }
    internal int Owner(string key){
        return string.IsNullOrEmpty(key)?-1:Array.IndexOf(Keys,key);
    }
    internal void Assign(int index,string key){
        int other=Owner(key);
        if(other==index)return;
        if(other>=0)Keys[other]=Keys[index];
        Keys[index]=key;
        // Swapping changes the keys, not the action of a migrated shortcut.
        if(Keys[Extra]=="")ExtraAction=Area;
    }
    internal bool Live(int row){return row>=0 && (Enabled || row==Extra) && Keys[row]!="";}
    internal static bool IgnoreShift(string command,string gesture){
        // Releasing Win and S while keeping Shift is the original "edit this area" gesture.
        return gesture.Contains("Shift+") && !(command=="Win+Shift+S" && gesture=="Win+Shift+S");
    }
    internal bool UsesHook(string gesture){
        int index=Owner(gesture);
        return Live(index) && index!=Extra && Hotkeys.IsSnipping(gesture);
    }
    internal string Command(string gesture){
        int index=Owner(gesture);
        if(!Live(index))return null;
        if(index==Extra)return ExtraAction==Area?"extra":Defaults[ExtraAction];
        // The original two area shortcuts share the fast path. A remapped alias
        // needs its own identity so its Ctrl, Alt or Shift won't affect the drag.
        if(index==Second)return gesture=="PrintScreen" && Keys[Area]==Defaults[Area]?Defaults[Area]:"second";
        return Defaults[index];
    }
    internal string Gesture(string command){
        if(command=="extra")return Keys[Extra];
        if(command=="second")return Keys[Second];
        int index=Array.IndexOf(Defaults,command);
        if(index<0)return "";
        if(ExtraAction==index && index!=Area && Keys[Extra]!="")return Keys[Extra];
        return Keys[index];
    }
}

internal sealed class Hotkeys : Forms.NativeWindow, IDisposable {
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
    [DllImport("user32.dll",SetLastError=true)]
    static extern bool UnregisterHotKey(IntPtr hwnd,int id);

    const int HotkeyMessage=0x0312,FirstId=0x4353;
    const uint NoRepeat=0x4000;
    readonly Window window;
    readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    readonly IntPtr hwnd;
    readonly Action activate;
    int nextId=FirstId;
    readonly Dictionary<int,string> registered=new Dictionary<int,string>();
    ShortcutMap layout=new ShortcutMap();
    bool disposed;
    Action<string> assigning;
    internal string FailedKey {get;private set;}

    internal string Active {get;private set;}
    internal string AreaGesture {get{return layout.Keys[ShortcutMap.Area];}}
    internal int LastError {get;private set;}
    internal Action<string> Assigning {
        get{return assigning;}
        set{
            assigning=value;
            if(value!=null && hook==IntPtr.Zero && !disposed)InstallHook();
            else if(value==null && !Array.Exists(layout.Keys,layout.UsesHook))RemoveHook();
        }
    }

    internal Hotkeys(Window host,Action activate) {
        if(activate==null)throw new ArgumentNullException("activate");
        this.activate=activate;
        window=host;
        CreateHandle(new Forms.CreateParams{Parent=new IntPtr(-3)});
        hwnd=Handle;
        if(window!=null)window.Closed+=Closed;
        Active="";
    }

    protected override void WndProc(ref Forms.Message msg) {
        string gesture;
        if(msg.Msg==HotkeyMessage && !disposed && registered.TryGetValue((int)msg.WParam,out gesture))InvokeKey(gesture);
        else base.WndProc(ref msg);
    }

    // Examples: Win+Shift+S, PrintScreen, Ctrl+Shift+S, Alt+F9, Ctrl+1.
    static bool Parse(string gesture,out uint mods,out uint vk,out string name) {
        mods=vk=0;
        name="";
        string[] parts=gesture.Split('+');
        for(int i=0;i<parts.Length-1;i++) {
            uint bit;
            switch(parts[i].Trim().ToUpperInvariant()) {
                case "ALT":bit=1;break;
                case "CTRL":case "CONTROL":bit=2;break;
                case "SHIFT":bit=4;break;
                case "WIN":case "WINDOWS":bit=8;break;
                default:return false;
            }
            if((mods&bit)!=0)return false;
            mods|=bit;
        }
        string last=parts[parts.Length-1].Trim().ToUpperInvariant();
        if(last=="PRTSC" || last=="PRTSCN")last="PRINTSCREEN";
        if(last.Length==1 && last[0]>='0' && last[0]<='9')last="D"+last;
        Key key;
        if(last.Length==0 || !char.IsLetter(last[0]) || last.Contains(",") ||
           !Enum.TryParse(last,true,out key) || key==Key.LWin || key==Key.RWin ||
           (key>=Key.LeftShift && key<=Key.RightAlt))return false;
        name=Format(key,mods);
        if(name==null)return false;
        vk=(uint)KeyInterop.VirtualKeyFromKey(key);
        return vk!=0;
    }
    static string Format(Key key,uint mods){
        if((mods&11)==0 && key!=Key.PrintScreen && (key<Key.F1 || key>Key.F24))return null;
        string keyName=key==Key.PrintScreen?"PrintScreen":
            key>=Key.D0 && key<=Key.D9?key.ToString().Substring(1):key.ToString();
        return ((mods&8)!=0?"Win+":"")+((mods&2)!=0?"Ctrl+":"")+
             ((mods&1)!=0?"Alt+":"")+((mods&4)!=0?"Shift+":"")+keyName;
    }

    internal static string Chord(Key key,ModifierKeys modifiers){
        if(key==Key.LWin || key==Key.RWin || (key>=Key.LeftShift && key<=Key.RightAlt) ||
           KeyInterop.VirtualKeyFromKey(key)==0)return null;
        return Format(key,(uint)modifiers);
    }
    internal static bool IsSnipping(string value){
        return value=="PrintScreen" || value=="Win+Shift+S" || value=="Win+Shift+R" || value=="Win+Shift+T";
    }
    internal static string Normalize(string gesture){
        if(string.IsNullOrWhiteSpace(gesture))return "";
        uint mods,key;string name;
        return Parse(gesture,out mods,out key,out name)?name:null;
    }
    internal bool Bind(string gesture){
        string name=Normalize(gesture);
        if(name==null){LastError=87;return false;}
        var next=new ShortcutMap();
        next.Assign(ShortcutMap.Extra,name);
        return Configure(next,null,false,true);
    }
    internal bool Bound(int row){
        if(!layout.Live(row))return false;
        string key=layout.Keys[row];
        return layout.UsesHook(key)?hook!=IntPtr.Zero && (VideoKey || layout.Command(key)!="Win+Shift+R"):registered.ContainsValue(key);
    }
    void InvokeKey(string gesture){
        if(Assigning!=null){Assigning(gesture);return;}
        string command=layout.Command(gesture);
        if(command==null)return;
        if(snip!=null)snip(command);else activate();
    }
    bool Register(string gesture,out int id){
        uint mods,key;string name;
        id=nextId++;
        if(nextId>=0xBFFF)nextId=FirstId;
        if(!Parse(gesture,out mods,out key,out name)){LastError=87;return false;}
        if(!RegisterHotKey(hwnd,id,mods|NoRepeat,key)){
            LastError=Marshal.GetLastWin32Error();return false;
        }
        registered.Add(id,name);
        return true;
    }
    void Unregister(int id){
        if(UnregisterHotKey(hwnd,id))registered.Remove(id);
        else LastError=Marshal.GetLastWin32Error();
    }
    internal void ReleaseRegistered(){
        foreach(int id in new List<int>(registered.Keys))Unregister(id);
    }
    internal bool Configure(ShortcutMap next,Action<string> handler,bool early=false,bool strict=false){
        dispatcher.VerifyAccess();
        if(disposed)throw new ObjectDisposedException("Hotkeys");
        LastError=0;FailedKey="";
        var added=new List<int>();
        bool needsHook=false;
        // Keep all working registrations until their replacements are accepted.
        for(int i=0;i<next.Keys.Length;i++){
            if(!next.Live(i))continue;
            string key=next.Keys[i];
            if(next.UsesHook(key)){needsHook=true;continue;}
            if(registered.ContainsValue(key))continue;
            int id;
            if(Register(key,out id))added.Add(id);
            else if(strict && (!layout.Live(i) || key!=layout.Keys[i])){
                FailedKey=key;
                foreach(int n in added)Unregister(n);
                return false;
            }
        }
        if(needsHook && hook==IntPtr.Zero && !(early?SnippingBeforeUi(handler):InstallHook()) && strict){
            foreach(int n in added)Unregister(n);
            return false;
        }
        layout=next.Copy();
        snip=handler;
        if(!needsHook && assigning==null)RemoveHook();
        foreach(int id in new List<int>(registered.Keys)){
            string key=registered[id];
            if(!next.Live(next.Owner(key)) || next.UsesHook(key))Unregister(id);
        }
        Active=Bound(ShortcutMap.Extra)?next.Keys[ShortcutMap.Extra]:"";
        return !needsHook || hook!=IntPtr.Zero;
    }

    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type,ShortcutFilter filter,IntPtr module,uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr handle,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(string name);
    delegate IntPtr ShortcutFilter(int code,IntPtr message,IntPtr data);
    ShortcutFilter filter;
    IntPtr hook;
    Dispatcher hookPump;
    Thread hookThread;
    Action<string> snip;
    internal Func<bool> Cancel {get;set;}
    internal bool VideoKey {get;set;}
    internal Dispatcher EarlyDispatcher {get{return hookPump??dispatcher;}}
    int held;
    const int Shot=0x53,Video=0x52,Text=0x54,Print=0x2c;
    static bool Down(int vk){return GetAsyncKeyState(vk)<0;}
    static string SnipName(int vk){
        return vk==Print?"PrintScreen":vk==Video?"Win+Shift+R":vk==Text?"Win+Shift+T":"Win+Shift+S";
    }
    internal static int ShortcutFlag(int vk,bool video){
        return vk==Shot?1:vk==Video && video?2:vk==Print?4:vk==Text?8:vk==27?16:0;
    }
    // Only match unmodified PrintScreen and the three Snipping Tool chords.
    IntPtr MatchShortcut(int code,IntPtr message,IntPtr data){
        if(code==0 && (snip!=null || Assigning!=null) && !disposed){
            int vk=Marshal.ReadInt32(data);
            int flag=ShortcutFlag(vk,true);
            bool up=message==(IntPtr)0x101 || message==(IntPtr)0x105;
            if((held&flag)!=0){
                if(up)held&=~flag;
                return (IntPtr)1;
            }
            if(vk==27){
                if(!up && Assigning==null && Cancel!=null && !Down(0x11) && !Down(0x12) && !Down(0x5b) && !Down(0x5c) && Cancel()){held|=flag;return (IntPtr)1;}
            }else if(flag!=0 && !up && !Down(0x11) && !Down(0x12)){
                bool win=Down(0x5b)||Down(0x5c),shift=Down(0x10);
                string gesture=SnipName(vk);
                if((vk==Print?!win&&!shift:win&&shift) && (Assigning!=null ||
                    layout.UsesHook(gesture) && (VideoKey || layout.Command(gesture)!="Win+Shift+R"))){
                    held|=flag;
                    QueueShortcut(vk);
                    return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(hook,code,message,data);
    }
    void QueueShortcut(int vk){
        var recorder=Assigning;
        dispatcher.BeginInvoke((Action)delegate{
            if(disposed || recorder!=Assigning)return;
            InvokeKey(SnipName(vk));
        },DispatcherPriority.Normal);
    }
    bool InstallHook(){
        filter=MatchShortcut;
        hook=SetWindowsHookEx(13,filter,GetModuleHandle(null),0);
        if(hook==IntPtr.Zero)LastError=Marshal.GetLastWin32Error();
        return hook!=IntPtr.Zero;
    }
    bool RemoveHook(){
        if(hook==IntPtr.Zero)return true;
        if(!UnhookWindowsHookEx(hook)){LastError=Marshal.GetLastWin32Error();return false;}
        hook=IntPtr.Zero;
        if(hookPump==null)held=0;
        return true;
    }
    internal bool SnippingBeforeUi(Action<string> action){
        dispatcher.VerifyAccess();
        var ready=new TaskCompletionSource<Dispatcher>();
        hookThread=new Thread(delegate(){ready.SetResult(Dispatcher.CurrentDispatcher);Dispatcher.Run();}){IsBackground=true};
        hookThread.Start();
        hookPump=ready.Task.GetAwaiter().GetResult();
        snip=action;
        if(hookPump.Invoke((Func<bool>)InstallHook))return true;
        StopEarlyHook();snip=null;
        return false;
    }
    internal void StopEarlyHook(){
        dispatcher.VerifyAccess();
        if(hookPump==null)return;
        hookPump.Invoke((Action)delegate{
            RemoveHook();
            hookPump.BeginInvokeShutdown(DispatcherPriority.Send);
        });
        hookThread.Join();
        hookPump=null;hookThread=null;hook=IntPtr.Zero;
        foreach(int key in new[]{Shot,Video,Print,Text})if(!Down(key))held&=~ShortcutFlag(key,true);
    }
    void Closed(object sender,EventArgs args){Dispose();}
    public void Dispose() {
        if(disposed)return;
        dispatcher.VerifyAccess();
        StopEarlyHook();disposed=true;
        assigning=null;snip=null;RemoveHook();
        if(window!=null)window.Closed-=Closed;
        ReleaseRegistered();
        DestroyHandle();
        Active="";
    }
}
