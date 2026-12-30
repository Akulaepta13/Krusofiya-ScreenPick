using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

internal sealed class SoundException:IOException {
    internal SoundException(string message):base(message){}
}

internal sealed class StereoConverter {
    readonly int rate,channels,bits;
    readonly bool isFloat;
    readonly double step;
    double pos;
    float prevL,prevR;
    bool hasPrev;

    internal StereoConverter(int sampleRate,int channels,int bitsPerSample,bool isFloat){
        rate=sampleRate;
        this.channels=channels;
        bits=bitsPerSample;
        this.isFloat=isFloat;
        step=(double)rate/SoundMixer.Rate;
    }

    internal static StereoConverter FromFormat(IntPtr fmt){
        ushort tag=(ushort)Marshal.ReadInt16(fmt,0);
        ushort ch=(ushort)Marshal.ReadInt16(fmt,2);
        int sr=Marshal.ReadInt32(fmt,4);
        ushort bps=(ushort)Marshal.ReadInt16(fmt,14);
        ushort cb=(ushort)Marshal.ReadInt16(fmt,16);
        bool flt=tag==3;
        if(tag==0xFFFE && cb>=22){
            var subBytes=new byte[16];
            Marshal.Copy(IntPtr.Add(fmt,24),subBytes,0,16);
            var sub=new Guid(subBytes);
            flt=sub==new Guid("00000003-0000-0010-8000-00aa00389b71");
        }else if(tag!=1 && tag!=3){
            throw new SoundException(Ui.T("Неподдерживаемый формат аудиоустройства: ")+tag);
        }
        if(ch<1 || sr<=0 || (bps!=16 && bps!=24 && bps!=32))
            throw new SoundException(Ui.T("Неподдерживаемые параметры аудио: ")+ch+"ch "+sr+"Hz "+bps+"bit");
        return new StereoConverter(sr,ch,bps,flt);
    }

    byte[] rawBuf;

    static float ReadSample(byte[] p,int off,int bits,bool isFloat){
        if(isFloat)return BitConverter.ToSingle(p,off);
        if(bits==16)return (short)(p[off]|(p[off+1]<<8))/32768f;
        if(bits==24){
            int v=p[off]|(p[off+1]<<8)|(p[off+2]<<16);
            if((v&0x800000)!=0)v|=unchecked((int)0xFF000000);
            return v/8388608f;
        }
        int i32=p[off]|(p[off+1]<<8)|(p[off+2]<<16)|(p[off+3]<<24);
        return i32/2147483648f;
    }

    internal int Convert(IntPtr data,int frames,ref float[] stereo){
        if(frames<=0)return 0;
        int stride=(bits/8)*channels;
        int totalBytes=frames*stride;
        if(rawBuf==null || rawBuf.Length<totalBytes)rawBuf=new byte[totalBytes];
        Marshal.Copy(data,rawBuf,0,totalBytes);
        if(rate==SoundMixer.Rate){
            int need=frames*2;
            if(stereo==null || stereo.Length<need)stereo=new float[need];
            for(int i=0;i<frames;i++){
                ReadFrame(rawBuf,i*stride,out stereo[i*2],out stereo[i*2+1]);
            }
            return frames;
        }
        int maxOut=(int)Math.Ceiling(frames/step)+4;
        if(stereo==null || stereo.Length<maxOut*2)stereo=new float[maxOut*2];
        int outCount=0;
        if(!hasPrev){
            ReadFrame(rawBuf,0,out prevL,out prevR);
            hasPrev=true;
        }
        while(pos<frames-1){
            float l0,r0,l1,r1,frac;
            if(pos<0){
                l0=prevL;r0=prevR;
                ReadFrame(rawBuf,0,out l1,out r1);
                frac=(float)(pos+1.0);
            }else{
                int idx=(int)pos;
                frac=(float)(pos-idx);
                ReadFrame(rawBuf,idx*stride,out l0,out r0);
                ReadFrame(rawBuf,(idx+1)*stride,out l1,out r1);
            }
            stereo[outCount*2]=l0+(l1-l0)*frac;
            stereo[outCount*2+1]=r0+(r1-r0)*frac;
            outCount++;
            pos+=step;
        }
        ReadFrame(rawBuf,(frames-1)*stride,out prevL,out prevR);
        pos-=frames;
        return outCount;
    }

    void ReadFrame(byte[] buf,int f,out float l,out float r){
        int stepBytes=bits/8;
        float c0=ReadSample(buf,f,bits,isFloat);
        if(channels==1){l=c0;r=c0;return;}
        float c1=ReadSample(buf,f+stepBytes,bits,isFloat);
        l=c0;r=c1;
        if(channels==2)return;
        const float Center=0.70710678f;
        float c2=ReadSample(buf,f+2*stepBytes,bits,isFloat);
        l+=Center*c2;r+=Center*c2;
        if(channels>=6){
            l+=Center*ReadSample(buf,f+4*stepBytes,bits,isFloat);
            r+=Center*ReadSample(buf,f+5*stepBytes,bits,isFloat);
        }
        if(channels>=8){
            l+=Center*ReadSample(buf,f+6*stepBytes,bits,isFloat);
            r+=Center*ReadSample(buf,f+7*stepBytes,bits,isFloat);
        }
    }
}

internal sealed class SoundMixer {
    internal const int Rate=48000,ChunkFrames=960,Tolerance=720,Holdback=4800;
    const int RingFrames=Rate*4;

    sealed class Track {
        internal readonly float[] Ring=new float[RingFrames*2];
        internal long Written;
        internal bool Started;
    }

    readonly Track[] tracks;
    float gain=1f;

    internal long Origin {get;private set;}
    internal long Emitted {get;private set;}

    internal SoundMixer(int trackCount){
        tracks=new Track[trackCount];
        for(int i=0;i<trackCount;i++)tracks[i]=new Track();
    }

    internal static long Hns(long stopwatchTs){
        long f=Stopwatch.Frequency;
        return (stopwatchTs/f)*10000000L+(stopwatchTs%f)*10000000L/f;
    }

    internal void SetOrigin(long originHns){
        Origin=originHns;
    }

    static void ZeroRing(float[] ring,long from,long to){
        for(long f=from;f<to;f++){
            int slot=(int)(f%RingFrames)*2;
            ring[slot]=0f;ring[slot+1]=0f;
        }
    }

    internal void Add(int track,float[] stereo,int frames,long timeHns){
        if(frames<=0 || Origin==0)return;
        var t=tracks[track];
        int srcOff=0;
        long idx;
        if(timeHns<0){
            idx=t.Started?t.Written:Emitted;
        }else{
            idx=(long)Math.Round((timeHns-Origin)*(double)Rate/10000000.0);
            if(idx<0){
                int skip=(int)Math.Min(frames,-idx);
                srcOff+=skip;frames-=skip;idx=0;
            }
            if(idx<Emitted){
                long skipL=Emitted-idx;
                if(skipL>=frames)return;
                srcOff+=(int)skipL;frames-=(int)skipL;idx=Emitted;
            }
            if(!t.Started){
                t.Started=true;
                if(idx>Emitted)ZeroRing(t.Ring,Emitted,idx);
            }else{
                long diff=idx-t.Written;
                if(Math.Abs(diff)<=Tolerance){
                    idx=t.Written;
                }else if(diff>Tolerance){
                    ZeroRing(t.Ring,Math.Max(Emitted,t.Written),idx);
                }else{
                    long overlap=t.Written-idx;
                    if(overlap>=frames)return;
                    srcOff+=(int)overlap;frames-=(int)overlap;idx=t.Written;
                }
            }
        }
        if(!t.Started){
            t.Started=true;
            if(idx>Emitted)ZeroRing(t.Ring,Emitted,idx);
        }
        long avail=RingFrames-(idx-Emitted);
        if(avail<=0)return;
        if(frames>avail)frames=(int)avail;
        for(int i=0;i<frames;i++){
            int slot=(int)((idx+i)%RingFrames)*2;
            t.Ring[slot]=stereo[(srcOff+i)*2];
            t.Ring[slot+1]=stereo[(srcOff+i)*2+1];
        }
        t.Written=idx+frames;
    }

    internal void Pump(long nowHns,List<byte[]> outChunks){
        if(Origin==0)return;
        long target=(long)((nowHns-Origin)*(double)Rate/10000000.0)-Holdback;
        while(Emitted+ChunkFrames<=target){
            outChunks.Add(EmitChunk(ChunkFrames));
            Emitted+=ChunkFrames;
        }
    }

    internal void Flush(long endFrame,List<byte[]> outChunks){
        if(Origin==0)return;
        while(Emitted<endFrame){
            int n=(int)Math.Min(ChunkFrames,endFrame-Emitted);
            outChunks.Add(EmitChunk(n));
            Emitted+=n;
        }
    }

    byte[] EmitChunk(int frames){
        var bytes=new byte[frames*4];
        for(int i=0;i<frames;i++){
            long f=Emitted+i;
            int slot=(int)(f%RingFrames)*2;
            float l=0f,r=0f;
            for(int k=0;k<tracks.Length;k++){
                var t=tracks[k];
                if(t.Started && f<t.Written){
                    l+=t.Ring[slot];
                    r+=t.Ring[slot+1];
                    t.Ring[slot]=0f;
                    t.Ring[slot+1]=0f;
                }
            }
            float peak=Math.Max(Math.Abs(l),Math.Abs(r));
            if(peak*gain>0.95f)gain=0.95f/peak;
            else gain+=(1f-gain)*0.0002f;
            l*=gain;r*=gain;
            if(l>1f)l=1f;else if(l<-1f)l=-1f;
            if(r>1f)r=1f;else if(r<-1f)r=-1f;
            short sl=(short)Math.Round(l*32767f);
            short sr=(short)Math.Round(r*32767f);
            int o=i*4;
            bytes[o]=(byte)(sl&0xFF);bytes[o+1]=(byte)((sl>>8)&0xFF);
            bytes[o+2]=(byte)(sr&0xFF);bytes[o+3]=(byte)((sr>>8)&0xFF);
        }
        return bytes;
    }
}

internal sealed class SoundCapture:IDisposable {
    const int CLSCTX_ALL=23;
    const int AUDCLNT_SHAREMODE_SHARED=0;
    const int AUDCLNT_STREAMFLAGS_LOOPBACK=0x00020000;
    const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM=unchecked((int)0x80000000);
    const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY=0x08000000;
    const long BUFFER_DURATION=2000000L;
    const uint AUDCLNT_BUFFERFLAGS_SILENT=2;
    const uint AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR=4;
    const int AUDCLNT_S_BUFFER_EMPTY=0x08890001;
    const int E_ACCESSDENIED=unchecked((int)0x80070005);
    const int E_NOTFOUND=unchecked((int)0x80070490);

    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator {}

    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow,int stateMask,out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow,int role,out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id,out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice {
        [PreserveSig] int Activate(ref Guid iid,int clsCtx,IntPtr activationParams,[MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access,out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient {
        [PreserveSig] int Initialize(int shareMode,int streamFlags,long bufferDuration,long periodicity,IntPtr format,IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint numBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint numPaddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode,IntPtr format,out IntPtr closestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr deviceFormat);
        [PreserveSig] int GetDevicePeriod(out long defaultDevicePeriod,out long minimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient {
        [PreserveSig] int GetBuffer(out IntPtr data,out uint numFramesToRead,out uint flags,out ulong devicePosition,out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint numFramesInNextPacket);
    }

    [StructLayout(LayoutKind.Sequential,Pack=2)]
    struct WaveFormatExtensible {
        public ushort wFormatTag,nChannels;
        public uint nSamplesPerSec,nAvgBytesPerSec;
        public ushort nBlockAlign,wBitsPerSample,cbSize;
        public ushort wValidBitsPerSample;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    sealed class Source {
        internal int Track;
        internal bool Loopback;
        internal string Label;
        internal IAudioClient Client;
        internal IAudioCaptureClient Capture;
        internal StereoConverter Converter;
        internal float[] Scratch;
        internal bool Lost;
        internal void Release(){
            if(Client!=null){try{Client.Stop();}catch{}Marshal.ReleaseComObject(Client);Client=null;}
            if(Capture!=null){Marshal.ReleaseComObject(Capture);Capture=null;}
        }
    }

    readonly bool useSystem,useMic;
    Thread worker;
    volatile bool abort,finishing;
    long originHns,finishFrame;
    int ended;
    Action endCallback;

    internal int Opened {get;private set;}
    internal volatile bool SystemLost,MicLost;
    internal volatile string Warning;
#if RECORDING_TEST && !REAL_SOUND
    internal static bool TestFailMic;
    internal static int TestLoseSystemAfterMs,TestLoseMicAfterMs;
#endif

    internal SoundCapture(bool system,bool microphone){
        useSystem=system;
        useMic=microphone;
    }

    static bool MicDeniedInRegistry(){
        string[] paths={
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone",
            @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone\NonPackaged"
        };
        foreach(var root in new[]{Registry.CurrentUser,Registry.LocalMachine}){
            foreach(var path in paths){
                if(root==Registry.LocalMachine && path.EndsWith("NonPackaged"))continue;
                try{
                    using(var key=root.OpenSubKey(path)){
                        if(key==null)continue;
                        var val=key.GetValue("Value") as string;
                        if(string.Equals(val,"Deny",StringComparison.OrdinalIgnoreCase))return true;
                    }
                }catch{}
            }
        }
        return false;
    }

    internal static string Check(bool system,bool mic){
        if(!system && !mic)return null;
#if RECORDING_TEST && !REAL_SOUND
        if(mic && TestFailMic)return Ui.T("Windows запретила доступ к микрофону. Разрешите его в «Параметры → Конфиденциальность → Микрофон» или выключите микрофон на панели записи.");
        return null;
#else
        if(mic && MicDeniedInRegistry())
            return Ui.T("Windows запретила доступ к микрофону. Разрешите его в «Параметры → Конфиденциальность → Микрофон» или выключите микрофон на панели записи.");
        IMMDeviceEnumerator enumerator=null;
        try{
            enumerator=(IMMDeviceEnumerator)new MMDeviceEnumerator();
            if(system){
                IMMDevice dev;
                int hr=enumerator.GetDefaultAudioEndpoint(0,0,out dev);
                if(dev!=null)Marshal.ReleaseComObject(dev);
                if(hr!=0)return Ui.T("Не найдено устройство воспроизведения для записи звука компьютера.");
            }
            if(mic){
                IMMDevice dev;
                int hr=enumerator.GetDefaultAudioEndpoint(1,0,out dev);
                if(dev!=null)Marshal.ReleaseComObject(dev);
                if(hr!=0)return Ui.T("Микрофон не найден. Подключите его или выключите микрофон на панели записи.");
            }
            return null;
        }catch(COMException){
            return Ui.T("Не удалось проверить аудиоустройства Windows.");
        }finally{
            if(enumerator!=null)Marshal.ReleaseComObject(enumerator);
        }
#endif
    }

    static string MapError(int hr,bool mic){
        if(hr==E_ACCESSDENIED && mic)
            return Ui.T("Windows запретила доступ к микрофону. Разрешите его в «Параметры → Конфиденциальность → Микрофон» или выключите микрофон на панели записи.");
        if(hr==E_NOTFOUND)
            return mic?Ui.T("Микрофон не найден. Подключите его или выключите микрофон на панели записи.")
                :Ui.T("Не найдено устройство воспроизведения для записи звука компьютера.");
        return Ui.T("Не удалось открыть ")+(mic?Ui.T("микрофон"):Ui.T("звук компьютера"))+": 0x"+hr.ToString("X8");
    }

    static Source OpenSource(IMMDeviceEnumerator enumerator,int track,bool loopback){
        IMMDevice dev=null;
        IAudioClient client=null;
        IAudioCaptureClient capture=null;
        IntPtr fmtPtr=IntPtr.Zero;
        IntPtr mixPtr=IntPtr.Zero;
        try{
            int hr=enumerator.GetDefaultAudioEndpoint(loopback?0:1,0,out dev);
            if(hr<0 || dev==null)throw new SoundException(MapError(hr, !loopback));
            Guid iidClient=typeof(IAudioClient).GUID;
            object obj;
            hr=dev.Activate(ref iidClient,CLSCTX_ALL,IntPtr.Zero,out obj);
            if(hr<0 || obj==null)throw new SoundException(MapError(hr,!loopback));
            client=(IAudioClient)obj;
            var wfx=new WaveFormatExtensible{
                wFormatTag=0xFFFE,nChannels=2,nSamplesPerSec=SoundMixer.Rate,
                nAvgBytesPerSec=SoundMixer.Rate*8,nBlockAlign=8,wBitsPerSample=32,cbSize=22,
                wValidBitsPerSample=32,dwChannelMask=3,
                SubFormat=new Guid("00000003-0000-0010-8000-00aa00389b71")
            };
            fmtPtr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveFormatExtensible)));
            Marshal.StructureToPtr(wfx,fmtPtr,false);
            int flags=(loopback?AUDCLNT_STREAMFLAGS_LOOPBACK:0)|AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
            hr=client.Initialize(AUDCLNT_SHAREMODE_SHARED,flags,BUFFER_DURATION,0,fmtPtr,IntPtr.Zero);
            StereoConverter conv=null;
            if(hr>=0){
                conv=new StereoConverter(SoundMixer.Rate,2,32,true);
            }else if(hr!=E_ACCESSDENIED){
                int hrMix=client.GetMixFormat(out mixPtr);
                if(hrMix<0 || mixPtr==IntPtr.Zero)throw new SoundException(MapError(hr,!loopback));
                conv=StereoConverter.FromFormat(mixPtr);
                hr=client.Initialize(AUDCLNT_SHAREMODE_SHARED,loopback?AUDCLNT_STREAMFLAGS_LOOPBACK:0,BUFFER_DURATION,0,mixPtr,IntPtr.Zero);
                if(hr<0)throw new SoundException(MapError(hr,!loopback));
            }else{
                throw new SoundException(MapError(hr,!loopback));
            }
            Guid iidCapture=typeof(IAudioCaptureClient).GUID;
            object capObj;
            hr=client.GetService(ref iidCapture,out capObj);
            if(hr<0 || capObj==null)throw new SoundException(MapError(hr,!loopback));
            capture=(IAudioCaptureClient)capObj;
            hr=client.Start();
            if(hr<0)throw new SoundException(MapError(hr,!loopback));
            var src=new Source{
                Track=track,Loopback=loopback,Label=loopback?"system":"mic",
                Client=client,Capture=capture,Converter=conv
            };
            client=null;capture=null;
            return src;
        }finally{
            if(fmtPtr!=IntPtr.Zero)Marshal.FreeHGlobal(fmtPtr);
            if(mixPtr!=IntPtr.Zero)Marshal.FreeCoTaskMem(mixPtr);
            if(capture!=null)Marshal.ReleaseComObject(capture);
            if(client!=null)Marshal.ReleaseComObject(client);
            if(dev!=null)Marshal.ReleaseComObject(dev);
        }
    }

    internal void Start(Action<byte[],long> chunk,Action end){
        endCallback=end;
        var ready=new ManualResetEventSlim(false);
        Exception startError=null;
        worker=new Thread(new ThreadStart(delegate{
            var sources=new List<Source>();
            IMMDeviceEnumerator enumerator=null;
            try{
#if RECORDING_TEST && !REAL_SOUND
                if(useMic && TestFailMic)
                    throw new SoundException(Ui.T("Windows запретила доступ к микрофону. Разрешите его в «Параметры → Конфиденциальность → Микрофон» или выключите микрофон на панели записи."));
                int count=(useSystem?1:0)+(useMic?1:0);
                Opened=count;
                var mixer=new SoundMixer(count);
                ready.Set();
                RunSynthetic(mixer,chunk);
#else
                enumerator=(IMMDeviceEnumerator)new MMDeviceEnumerator();
                if(useSystem)sources.Add(OpenSource(enumerator,sources.Count,true));
                if(useMic)sources.Add(OpenSource(enumerator,sources.Count,false));
                Opened=sources.Count;
                var mixer=new SoundMixer(sources.Count);
                ready.Set();
                RunLive(sources,mixer,chunk);
#endif
            }catch(Exception ex){
                if(!ready.IsSet){
                    startError=ex;
                    ready.Set();
                }else if(!abort){
                    SetWarning(Ui.T("Запись звука прервалась."));
                    SystemLost=useSystem;
                    MicLost=useMic;
                }
            }finally{
                foreach(var s in sources)s.Release();
                if(enumerator!=null)Marshal.ReleaseComObject(enumerator);
                SignalEnd();
            }
        }));
        worker.SetApartmentState(ApartmentState.MTA);
        worker.IsBackground=true;
        worker.Priority=ThreadPriority.AboveNormal;
        worker.Start();
        if(!ready.Wait(3000)){
            abort=true;
            throw new SoundException(Ui.T("Не удалось запустить запись звука: превышено время ожидания."));
        }
        if(startError!=null){
            var se=startError as SoundException;
            if(se!=null)throw se;
            throw new SoundException(startError.Message);
        }
    }

    void SignalEnd(){
        if(Interlocked.Exchange(ref ended,1)==0 && endCallback!=null)endCallback();
    }

    internal void SetOrigin(long stopwatchTs){
        Interlocked.Exchange(ref originHns,SoundMixer.Hns(stopwatchTs));
    }

    internal void Finish(long endFrame){
        Interlocked.Exchange(ref finishFrame,endFrame);
        finishing=true;
    }

    internal void SetWarning(string message){
        if(Warning==null)Warning=message;
        else if(!Warning.Contains(message))Warning+=" "+message;
    }

    void RunLive(List<Source> sources,SoundMixer mixer,Action<byte[],long> chunk){
        var chunks=new List<byte[]>();
        while(!abort){
            long o=Interlocked.Read(ref originHns);
            if(o!=0 && mixer.Origin==0)mixer.SetOrigin(o);
            foreach(var s in sources)try{
                while(!s.Lost){
                    uint nextFrames;
                    int hr=s.Capture.GetNextPacketSize(out nextFrames);
                    if(hr<0){MarkLost(s);break;}
                    if(nextFrames==0)break;
                    IntPtr data;uint frames,flags;ulong devPos,qpc;
                    hr=s.Capture.GetBuffer(out data,out frames,out flags,out devPos,out qpc);
                    if(hr==AUDCLNT_S_BUFFER_EMPTY)break;
                    if(hr<0){MarkLost(s);break;}
                    try{
                        if(mixer.Origin!=0 && frames>0){
                            if((flags&AUDCLNT_BUFFERFLAGS_SILENT)!=0){
                                int need=(int)frames*2;
                                if(s.Scratch==null || s.Scratch.Length<need)s.Scratch=new float[need];
                                Array.Clear(s.Scratch,0,need);
                                long t=((flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)!=0 || qpc==0)?-1:(long)qpc;
                                mixer.Add(s.Track,s.Scratch,(int)frames,t);
                            }else{
                                int outFrames=s.Converter.Convert(data,(int)frames,ref s.Scratch);
                                long t=((flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR)!=0 || qpc==0)?-1:(long)qpc;
                                mixer.Add(s.Track,s.Scratch,outFrames,t);
                            }
                        }
                    }finally{
                        if(s.Capture.ReleaseBuffer(frames)<0)MarkLost(s);
                    }
                }
            }catch(COMException){MarkLost(s);}
            if(mixer.Origin!=0){
                chunks.Clear();
                mixer.Pump(SoundMixer.Hns(Stopwatch.GetTimestamp()),chunks);
                EmitChunks(chunks,mixer.Emitted,chunk);
            }
            if(finishing){
                if(mixer.Origin!=0){
                    chunks.Clear();
                    long end=Interlocked.Read(ref finishFrame);
                    mixer.Flush(end,chunks);
                    EmitChunks(chunks,mixer.Emitted,chunk);
                }
                break;
            }
            Thread.Sleep(10);
        }
    }

    static void EmitChunks(List<byte[]> chunks,long emitted,Action<byte[],long> chunk){
        long pos=emitted;
        for(int i=chunks.Count-1;i>=0;i--)pos-=chunks[i].Length/4;
        foreach(var c in chunks){chunk(c,pos);pos+=c.Length/4;}
    }

    void MarkLost(Source s){
        s.Lost=true;
        SetWarning(s.Loopback?Ui.T("Запись звука компьютера прервалась."):Ui.T("Запись микрофона прервалась."));
        if(s.Loopback)SystemLost=true;
        else MicLost=true;
        s.Release();
    }

#if RECORDING_TEST && !REAL_SOUND
    void RunSynthetic(SoundMixer mixer,Action<byte[],long> chunk){
        var chunks=new List<byte[]>();
        int sysIdx=useSystem?0:-1,micIdx=useMic?(useSystem?1:0):-1;
        long sysSample=0,micSample=0;
        var micConv=new StereoConverter(44100,1,16,false);
        float[] sysBuf=new float[480*2],micFloat=null;
        short[] micRaw=new short[441];
        double micPhase=0;
        while(!abort){
            long o=Interlocked.Read(ref originHns);
            if(o!=0 && mixer.Origin==0)mixer.SetOrigin(o);
            if(mixer.Origin!=0){
                long nowHns=SoundMixer.Hns(Stopwatch.GetTimestamp());
                long elapsedHns=nowHns-mixer.Origin;
                double elapsedSec=elapsedHns/10000000.0;
                if(useSystem && !SystemLost){
                    if(TestLoseSystemAfterMs>0 && elapsedSec*1000>=TestLoseSystemAfterMs){
                        MarkLost(new Source{Loopback=true});
                    }else{
                        long targetSys=(long)(elapsedSec*48000);
                        while(sysSample+480<=targetSys){
                            double tStart=sysSample/48000.0;
                            bool silent=(tStart>=0 && tStart<0.3) || (tStart>=1.0 && tStart<1.5);
                            if(!silent){
                                for(int i=0;i<480;i++){
                                    double t=(sysSample+i)/48000.0;
                                    double frac=t-Math.Floor(t);
                                    float v=(float)(0.3*Math.Sin(2*Math.PI*440*t));
                                    if(t>=0.3 && frac<0.03)v+=(float)(0.8*Math.Sin(2*Math.PI*3000*t));
                                    sysBuf[i*2]=v;sysBuf[i*2+1]=v;
                                }
                                long pktHns=mixer.Origin+(long)(sysSample*10000000.0/48000.0);
                                mixer.Add(sysIdx,sysBuf,480,pktHns);
                            }
                            sysSample+=480;
                        }
                    }
                }
                if(useMic && !MicLost && TestLoseMicAfterMs>0 && elapsedSec*1000>=TestLoseMicAfterMs)
                    MarkLost(new Source());
                if(useMic && !MicLost){
                    long targetMic=(long)(elapsedSec*44100*1.001);
                    while(micSample+441<=targetMic){
                        for(int i=0;i<441;i++){
                            micRaw[i]=(short)Math.Round(32767*0.3*Math.Sin(micPhase));
                            micPhase+=2*Math.PI*1000.0/44100.0;
                        }
                        var handle=GCHandle.Alloc(micRaw,GCHandleType.Pinned);
                        try{
                            int outF=micConv.Convert(handle.AddrOfPinnedObject(),441,ref micFloat);
                            long pktHns=mixer.Origin+(long)(micSample*10000000.0/(44100.0*1.001));
                            mixer.Add(micIdx,micFloat,outF,pktHns);
                        }finally{handle.Free();}
                        micSample+=441;
                    }
                }
                chunks.Clear();
                mixer.Pump(nowHns,chunks);
                EmitChunks(chunks,mixer.Emitted,chunk);
            }
            if(finishing){
                if(mixer.Origin!=0){
                    chunks.Clear();
                    mixer.Flush(Interlocked.Read(ref finishFrame),chunks);
                    EmitChunks(chunks,mixer.Emitted,chunk);
                }
                break;
            }
            Thread.Sleep(10);
        }
    }
#endif

    public void Dispose(){
        abort=true;
        if(worker!=null && Thread.CurrentThread!=worker)worker.Join(1000);
        SignalEnd();
    }
}
