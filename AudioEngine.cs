using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace AudioDial;

public sealed record AudioSession(string Key,string Name,uint ProcessId,string Output,float Volume,bool Muted);
public sealed record OutputDevice(string Id,string Name);
public sealed record AudioInput(string Key,string Name,float Volume,bool Muted);
public sealed record MuteResult(bool? Muted,int Changed,int Total,string Message);
public sealed class AudioEngine : IDisposable
{
    readonly BlockingCollection<Action> work=new();
    readonly Thread thread;
    readonly List<OutputState> devices=[];
    readonly Dictionary<string,(AudioSession Session,ISimpleAudioVolume Volume)> controls=new();
    readonly Dictionary<string,(string Name,IAudioEndpointVolume Volume)> inputVolumes=new();
    IMMDeviceEnumerator? enumerator;
    IAudioEndpointVolume? master;
    string? preferredOutputId;
    long nextDeviceScan;
    long startupRebindAt=Environment.TickCount64+6000;
    public bool MasterAvailable=>master!=null;
    public List<OutputDevice> Outputs {get;private set;}=[];
    public List<AudioSession> Sessions {get;private set;}=[];
    public List<AudioInput> Inputs {get;private set;}=[];
    public string? SelectedOutputId {get;private set;}
    public float MasterVolume {get;private set;}
    public bool MasterMuted {get;private set;}
    public string Status {get;private set;}="Starting audio service";
    public AudioEngine(string? preferredOutputId=null)
    {
        this.preferredOutputId=preferredOutputId;
        thread=new Thread(()=>{foreach(var action in work.GetConsumingEnumerable())action();}){IsBackground=true,Name="Core Audio"};
        thread.SetApartmentState(ApartmentState.MTA);thread.Start();
        RefreshOutputs();
    }
    T Invoke<T>(Func<T> action)
    {
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(()=>{try{completion.SetResult(action());}catch(Exception ex){completion.SetException(ex);}});
        return completion.Task.GetAwaiter().GetResult();
    }
    static void Check(int hr){if(hr<0)Marshal.ThrowExceptionForHR(hr);}
    public void RefreshOutputs()=>Invoke(()=>{RefreshCore(true);return 0;});
    public void Refresh()=>Invoke(()=>{RefreshCore();return 0;});
    public void SelectOutput(string id)=>Invoke(()=>{
        preferredOutputId=id;
        nextDeviceScan=0;
        RefreshCore();
        return 0;
    });

    static List<(string Id,IMMDevice Device)> ActiveDevices(IMMDeviceEnumerator source,int flow)
    {
        Check(source.EnumAudioEndpoints(flow,1,out var collection));
        Check(collection.GetCount(out int count));
        var result=new List<(string,IMMDevice)>();
        for(int i=0;i<count;i++)
        {
            Check(collection.Item(i,out var device));
            Check(device.GetId(out var id));
            result.Add((id,device));
        }
        return result;
    }
    static string DeviceName(IMMDevice device,string fallback)
    {
        try{
            Check(device.OpenPropertyStore(0,out var store));
            var key=new PropertyKey{FormatId=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),PropertyId=14};
            Check(store.GetValue(ref key,out var value));
            try{if(value.Type==31)return Marshal.PtrToStringUni(value.Pointer)??fallback;}
            finally{PropVariantClear(ref value);}
        }catch{}
        return fallback;
    }
    static IAudioEndpointVolume OpenVolume(IMMDevice device)
    {
        var iid=typeof(IAudioEndpointVolume).GUID;
        Check(device.Activate(ref iid,23,IntPtr.Zero,out var obj));
        return (IAudioEndpointVolume)obj;
    }
    void RemoveOutput(OutputState device)
    {
        try{device.Manager.UnregisterSessionNotification(device.Listener);}catch{}
        devices.Remove(device);
    }
    string? DiscoverDevices(bool reopen)
    {
        string? error=null;
        enumerator??=(IMMDeviceEnumerator)new MMDeviceEnumerator();
        var outputs=ActiveDevices(enumerator,0);
        var inputs=ActiveDevices(enumerator,1);
        // Keep healthy session listeners across scans. Windows can expose an
        // endpoint before its volume control or session manager is ready.
        foreach(var d in devices.ToArray())
            if(reopen||!outputs.Any(o=>o.Id==d.Id))RemoveOutput(d);
        foreach(var key in inputVolumes.Keys.ToArray())
            if(reopen||!inputs.Any(i=>"INPUT:"+i.Id==key))inputVolumes.Remove(key);

        var available=new List<OutputDevice>();
        foreach(var (id,dev) in outputs)
        {
            var existing=devices.FirstOrDefault(d=>d.Id==id);
            string name=existing?.Name??DeviceName(dev,$"Output {available.Count+1}");
            available.Add(new(id,name));
            if(existing!=null)continue;
            try{
                var iid=typeof(IAudioSessionManager2).GUID;
                Check(dev.Activate(ref iid,23,IntPtr.Zero,out var obj));
                var manager=(IAudioSessionManager2)obj;
                var listener=new SessionListener();
                Check(manager.RegisterSessionNotification(listener));
                devices.Add(new(id,name,manager,listener));
            }catch(Exception ex){error=$"Could not open {name}: {ex.Message}";}
        }
        Outputs=available;
        foreach(var (id,dev) in inputs)
        {
            string key="INPUT:"+id;
            if(inputVolumes.ContainsKey(key))continue;
            try{inputVolumes[key]=(DeviceName(dev,$"Input {inputVolumes.Count+1}"),OpenVolume(dev));}
            catch(Exception ex){error=ex.Message;}
        }

        // The temporary default must never replace the user's saved choice.
        var selected=available.FirstOrDefault(o=>o.Id==preferredOutputId);
        if(selected==null&&enumerator.GetDefaultAudioEndpoint(0,1,out var def)>=0&&def.GetId(out var defaultId)>=0)
            selected=available.FirstOrDefault(o=>o.Id==defaultId);
        selected??=available.FirstOrDefault();
        if(reopen||SelectedOutputId!=selected?.Id)master=null;
        SelectedOutputId=selected?.Id;
        if(master==null&&selected!=null)
            master=OpenVolume(outputs.First(o=>o.Id==selected.Id).Device);
        return error;
    }
    void RefreshCore(bool force=false)
    {
        long now=Environment.TickCount64;
        // Do one full rebind after sign-in, then only open new or failed devices.
        bool startupRebind=now>=startupRebindAt;
        string? error=null;
        if(force||startupRebind||now>=nextDeviceScan)
        {
            if(startupRebind)startupRebindAt=long.MaxValue;
            nextDeviceScan=now+3000;
            try{error=DiscoverDevices(force||startupRebind);}
            catch(Exception ex){enumerator=null;error=ex.Message;}
        }
        if(master!=null)try{
            MasterVolume=ReadEndpoint(master);
            Check(master.GetMute(out var muted));
            MasterMuted=muted;
        }catch(Exception ex){master=null;error=ex.Message;}

        var inputs=new List<AudioInput>();
        foreach(var (key,input) in inputVolumes.ToArray())try{
            float volume=ReadEndpoint(input.Volume);
            Check(input.Volume.GetMute(out var muted));
            inputs.Add(new(key,input.Name,volume,muted));
        }catch(Exception ex){inputVolumes.Remove(key);error=ex.Message;}
        Inputs=inputs;

        // A disconnected output must not prevent the remaining apps from updating.
        controls.Clear();
        foreach(var d in devices.ToArray())
        {
            try{
                Check(d.Manager.GetSessionEnumerator(out var en));
                Check(en.GetCount(out int count));
                foreach(var c in d.Listener.Drain())d.Keep(c);
                for(int i=0;i<count;i++)if(en.GetSession(i,out var c)>=0)d.Keep(c);
            }catch(Exception ex){RemoveOutput(d);error=ex.Message;continue;}
            foreach(var entry in d.Sessions.ToArray())
            {
                try
                {
                    var c=(IAudioSessionControl2)entry.Value;Check(c.GetState(out int state));
                    if(state==2){d.Sessions.Remove(entry.Key);continue;}
                    Check(c.GetProcessId(out uint pid));if(pid==0)continue;
                    string name;try{using var p=Process.GetProcessById((int)pid);name=p.ProcessName;}catch{name="Process "+pid;}
                    var volume=(ISimpleAudioVolume)entry.Value;Check(volume.GetMasterVolume(out float scalar));Check(volume.GetMute(out bool muted));
                    var session=new AudioSession(name=="Process "+pid?"PID:"+pid:"APP:"+name.ToUpperInvariant(),name,pid,d.Name,scalar,muted);
                    controls[d.Id+":"+entry.Key]=(session,volume);
                }catch{d.Sessions.Remove(entry.Key);}
            }
        }
        Sessions=controls.Values.Select(x=>x.Session).ToList();
        Status=error!=null?"Audio error: "+error:$"{Sessions.Count} audio sessions on {devices.Count} outputs";
    }
    public string SetVolume(string[] targets,float value)=>Invoke(()=>{
        int changed=0;string? error=null;value=Math.Clamp(value,0,1);
        if(targets.Contains("MASTER")&&master!=null)try{WriteEndpoint(master,value);changed++;}catch(Exception ex){error=ex.Message;}
        foreach(var (key,input) in inputVolumes)if(targets.Contains(key))try{WriteEndpoint(input.Volume,value);changed++;}catch(Exception ex){error=ex.Message;}
        foreach(var c in controls.Values)if(targets.Contains(c.Session.Key))try{Check(c.Volume.SetMasterVolume(value,Guid.Empty));changed++;}catch(Exception ex){error=ex.Message;}
        return error??$"Volume set on {changed} audio controls";
    });
    static float ReadEndpoint(IAudioEndpointVolume endpoint)
    {
        Check(endpoint.GetVolumeRange(out float min,out float max,out _));
        Check(endpoint.GetMasterVolumeLevel(out float db));
        return VolumeCurve.EndpointScalar(db,min,max);
    }
    static void WriteEndpoint(IAudioEndpointVolume endpoint,float scalar)
    {
        Check(endpoint.GetVolumeRange(out float min,out float max,out _));
        Check(endpoint.SetMasterVolumeLevel(VolumeCurve.EndpointDb(scalar,min,max),Guid.Empty));
    }
    sealed record MuteControl(Func<(int Hr,bool Muted)> Read,Func<bool,int> Write);
    static MuteControl ForEndpoint(IAudioEndpointVolume volume)=>new(
        ()=>{int hr=volume.GetMute(out bool muted);return(hr,muted);},
        muted=>volume.SetMute(muted,Guid.Empty));
    static MuteControl ForSession(ISimpleAudioVolume volume)=>new(
        ()=>{int hr=volume.GetMute(out bool muted);return(hr,muted);},
        muted=>volume.SetMute(muted,Guid.Empty));
    static MuteResult ToggleMuteCore(List<MuteControl> items)
    {
        if(items.Count==0)return new(null,0,0,"No active audio controls to mute.");
        try{
            var states=items.Select(c=>c.Read()).ToList();
            foreach(var state in states)Check(state.Hr);
            bool desired=states.Any(s=>!s.Muted);
            int changed=0;string? error=null;
            foreach(var item in items)try{
                Check(item.Write(desired));
                var readback=item.Read();Check(readback.Hr);
                if(readback.Muted!=desired)throw new InvalidOperationException("Windows did not confirm the mute state.");
                changed++;
            }catch(Exception ex){error=ex.Message;}
            bool? confirmed=changed==items.Count?desired:null;
            string message=confirmed.HasValue?$"{(desired?"Muted":"Unmuted")} {changed} audio controls":
                $"Mute change confirmed on {changed} of {items.Count} controls. {error}";
            return new(confirmed,changed,items.Count,message);
        }catch(Exception ex){return new(null,0,items.Count,"Could not read mute state. "+ex.Message);}
    }
    public MuteResult ToggleMuteDetailed(string[] targets)=>Invoke(()=>{
        List<MuteControl> items=[];
        if(targets.Contains("MASTER")&&master!=null)items.Add(ForEndpoint(master));
        foreach(var (key,input) in inputVolumes)if(targets.Contains(key))items.Add(ForEndpoint(input.Volume));
        foreach(var c in controls.Values)if(targets.Contains(c.Session.Key))items.Add(ForSession(c.Volume));
        return ToggleMuteCore(items);
    });
    public string ToggleMute(string[] targets)=>ToggleMuteDetailed(targets).Message;
    public MuteResult ToggleDiagnosticMute(uint pid)=>Invoke(()=>ToggleMuteCore(
        controls.Values.Where(c=>c.Session.ProcessId==pid).Select(c=>ForSession(c.Volume)).ToList()));
    public void SetDiagnosticMute(uint pid,bool muted)=>Invoke(()=>{
        foreach(var c in controls.Values)if(c.Session.ProcessId==pid)Check(c.Volume.SetMute(muted,Guid.Empty));
        return 0;
    });
    public void Dispose(){Invoke(()=>{foreach(var d in devices)try{d.Manager.UnregisterSessionNotification(d.Listener);}catch{}devices.Clear();controls.Clear();return 0;});work.CompleteAdding();}
    public void SetDiagnosticVolume(uint pid,float value)=>Invoke(()=>{foreach(var c in controls.Values)if(c.Session.ProcessId==pid)Check(c.Volume.SetMasterVolume(value,Guid.Empty));return 0;});
    sealed class OutputState(string id,string name,IAudioSessionManager2 manager,SessionListener listener)
    {
        public string Id=>id;public string Name=>name;public IAudioSessionManager2 Manager=>manager;public SessionListener Listener=>listener;
        public Dictionary<string,IAudioSessionControl> Sessions {get;}=[];
        public void Keep(IAudioSessionControl control){try{if(((IAudioSessionControl2)control).GetSessionInstanceIdentifier(out var id)>=0)Sessions[id]=control;}catch{}}
    }
    [ComVisible(true),Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionNotification { [PreserveSig]int OnSessionCreated(IAudioSessionControl session); }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class SessionListener:IAudioSessionNotification
    {
        readonly ConcurrentQueue<IAudioSessionControl> queue=new();
        public int OnSessionCreated(IAudioSessionControl session){queue.Enqueue(session);return 0;}
        public IEnumerable<IAudioSessionControl> Drain(){while(queue.TryDequeue(out var c))yield return c;}
    }
    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid FormatId; public uint PropertyId; }
    [StructLayout(LayoutKind.Explicit,Size=24)] struct PropVariant { [FieldOffset(0)] public ushort Type; [FieldOffset(8)] public IntPtr Pointer; }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
    [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDeviceEnumerator
    {
        [PreserveSig]int EnumAudioEndpoints(int flow,int mask,out IMMDeviceCollection devices);
        [PreserveSig]int GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
        [PreserveSig]int GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IMMDevice device);
    }
    [ComImport,Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDeviceCollection
    { [PreserveSig]int GetCount(out int count); [PreserveSig]int Item(int index,out IMMDevice device); }
    [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IMMDevice
    {
        [PreserveSig]int Activate(ref Guid iid,int cls,IntPtr activation,[MarshalAs(UnmanagedType.IUnknown)]out object instance);
        [PreserveSig]int OpenPropertyStore(uint mode,out IPropertyStore store);
        [PreserveSig]int GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        [PreserveSig]int GetState(out uint state);
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IPropertyStore
    { [PreserveSig]int GetCount(out uint count); [PreserveSig]int GetAt(uint index,out PropertyKey key); [PreserveSig]int GetValue(ref PropertyKey key,out PropVariant value); }
    [ComImport,Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioSessionManager2
    {
        [PreserveSig]int GetAudioSessionControl(IntPtr guid,uint flags,out IAudioSessionControl ctl); [PreserveSig]int GetSimpleAudioVolume(IntPtr guid,uint flags,out ISimpleAudioVolume volume);
        [PreserveSig]int GetSessionEnumerator(out IAudioSessionEnumerator en); [PreserveSig]int RegisterSessionNotification(IAudioSessionNotification notification); [PreserveSig]int UnregisterSessionNotification(IAudioSessionNotification notification);
        [PreserveSig]int RegisterDuckNotification(IntPtr sessionId,IntPtr notification); [PreserveSig]int UnregisterDuckNotification(IntPtr notification); [PreserveSig]int RegisterSessionNotificationEx(IntPtr notification); [PreserveSig]int UnregisterSessionNotificationEx(IntPtr notification);
    }
    [ComImport,Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioSessionEnumerator
    { [PreserveSig]int GetCount(out int count); [PreserveSig]int GetSession(int index,out IAudioSessionControl ctl); }
    [ComImport,Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] public interface IAudioSessionControl
    {
        [PreserveSig]int GetState(out int state); [PreserveSig]int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)]out string name); [PreserveSig]int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)]string name,ref Guid ctx);
        [PreserveSig]int GetIconPath([MarshalAs(UnmanagedType.LPWStr)]out string path); [PreserveSig]int SetIconPath([MarshalAs(UnmanagedType.LPWStr)]string path,ref Guid ctx); [PreserveSig]int GetGroupingParam(out Guid group);
        [PreserveSig]int SetGroupingParam(ref Guid group,ref Guid ctx); [PreserveSig]int RegisterAudioSessionNotification(IntPtr n); [PreserveSig]int UnregisterAudioSessionNotification(IntPtr n);
    }
    [ComImport,Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioSessionControl2
    {
        [PreserveSig]int GetState(out int state); [PreserveSig]int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)]out string name); [PreserveSig]int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)]string name,ref Guid ctx);
        [PreserveSig]int GetIconPath([MarshalAs(UnmanagedType.LPWStr)]out string path); [PreserveSig]int SetIconPath([MarshalAs(UnmanagedType.LPWStr)]string path,ref Guid ctx); [PreserveSig]int GetGroupingParam(out Guid group);
        [PreserveSig]int SetGroupingParam(ref Guid group,ref Guid ctx); [PreserveSig]int RegisterAudioSessionNotification(IntPtr n); [PreserveSig]int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig]int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)]out string id); [PreserveSig]int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)]out string id); [PreserveSig]int GetProcessId(out uint pid); [PreserveSig]int IsSystemSoundsSession(); [PreserveSig]int SetDuckingPreference(bool opt);
    }
    [ComImport,Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface ISimpleAudioVolume
    { [PreserveSig]int SetMasterVolume(float level,ref Guid context); [PreserveSig]int GetMasterVolume(out float level); [PreserveSig]int SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,ref Guid context); [PreserveSig]int GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute); }
    [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IAudioEndpointVolume
    {
        [PreserveSig]int RegisterControlChangeNotify(IntPtr notify); [PreserveSig]int UnregisterControlChangeNotify(IntPtr notify); [PreserveSig]int GetChannelCount(out uint count); [PreserveSig]int SetMasterVolumeLevel(float db,ref Guid context);
        [PreserveSig]int SetMasterVolumeLevelScalar(float level,ref Guid context); [PreserveSig]int GetMasterVolumeLevel(out float db); [PreserveSig]int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig]int SetChannelVolumeLevel(uint channel,float db,ref Guid context); [PreserveSig]int SetChannelVolumeLevelScalar(uint channel,float level,ref Guid context); [PreserveSig]int GetChannelVolumeLevel(uint channel,out float db);
        [PreserveSig]int GetChannelVolumeLevelScalar(uint channel,out float level); [PreserveSig]int SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,ref Guid context); [PreserveSig]int GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
        [PreserveSig]int GetVolumeStepInfo(out uint step,out uint count);
        [PreserveSig]int VolumeStepUp(ref Guid context); [PreserveSig]int VolumeStepDown(ref Guid context);
        [PreserveSig]int QueryHardwareSupport(out uint mask); [PreserveSig]int GetVolumeRange(out float min,out float max,out float increment);
    }
}
