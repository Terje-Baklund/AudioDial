using System.Runtime.InteropServices;
namespace AudioDial;

public sealed record MidiDevice(uint Id,string Name);
public sealed record MidiMessage(int Kind,int Channel,int Number,int Value);
public sealed class MidiInput : IDisposable
{
    IntPtr handle,output; MidiProc? callback;
    public string? DeviceName {get;private set;}
    public string? OutputName {get;private set;}
    public event Action<MidiMessage>? Message;
    public List<MidiDevice> Devices()
    {
        var list=new List<MidiDevice>();
        for(uint i=0;i<midiInGetNumDevs();i++){var caps=new Caps();if(midiInGetDevCaps((UIntPtr)i,ref caps,(uint)Marshal.SizeOf<Caps>())==0)list.Add(new(i,caps.Name));}
        return list;
    }
    public List<MidiDevice> Outputs()
    {
        var list=new List<MidiDevice>();
        for(uint i=0;i<midiOutGetNumDevs();i++){var caps=new OutCaps();if(midiOutGetDevCaps((UIntPtr)i,ref caps,(uint)Marshal.SizeOf<OutCaps>())==0)list.Add(new(i,caps.Name));}
        return list;
    }
    public void OpenOutput(uint id)
    {
        CloseOutput();var device=Outputs().FirstOrDefault(x=>x.Id==id)??throw new InvalidOperationException("MIDI output is unavailable.");
        uint result=midiOutOpen(out output,id,IntPtr.Zero,IntPtr.Zero,0);
        if(result!=0){output=IntPtr.Zero;throw new InvalidOperationException($"Could not open MIDI output {device.Name} (Windows MIDI error {result}).");}
        OutputName=device.Name;
    }
    public void Send(int status,int number,int value)
    {
        if(output==IntPtr.Zero)throw new InvalidOperationException("No MIDI output is connected.");
        uint result=midiOutShortMsg(output,(uint)(status|(number<<8)|(value<<16)));
        if(result!=0)throw new InvalidOperationException($"MIDI output failed (Windows MIDI error {result}).");
    }
    public void Open(uint id)
    {
        Dispose();var device=Devices().FirstOrDefault(x=>x.Id==id)??throw new InvalidOperationException("MIDI input is unavailable.");
        callback=OnMidi;uint result=midiInOpen(out handle,id,callback,IntPtr.Zero,0x30000);
        if(result!=0){handle=IntPtr.Zero;throw new InvalidOperationException($"Could not open {device.Name} (Windows MIDI error {result}).");}
        result=midiInStart(handle);if(result!=0){Dispose();throw new InvalidOperationException($"Could not start MIDI input ({result}).");}
        DeviceName=device.Name;
    }
    void OnMidi(IntPtr h,uint msg,IntPtr instance,IntPtr p1,IntPtr p2)
    {
        if(msg!=0x3C3)return;uint data=unchecked((uint)p1.ToInt64());int status=(int)(data&255);
        Message?.Invoke(new(status&0xF0,status&15,(int)((data>>8)&127),(int)((data>>16)&127)));
    }
    void CloseOutput(){if(output!=IntPtr.Zero){midiOutClose(output);output=IntPtr.Zero;}OutputName=null;}
    public void Dispose(){if(handle!=IntPtr.Zero){midiInStop(handle);midiInClose(handle);handle=IntPtr.Zero;}CloseOutput();DeviceName=null;}
    delegate void MidiProc(IntPtr h,uint msg,IntPtr instance,IntPtr p1,IntPtr p2);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct Caps{public ushort Mid,Pid;public uint Version;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;public uint Support;}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct OutCaps{public ushort Mid,Pid;public uint Version;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string Name;public ushort Technology,Voices,Notes,ChannelMask;public uint Support;}
    [DllImport("winmm.dll")] static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll",EntryPoint="midiInGetDevCapsW")] static extern uint midiInGetDevCaps(UIntPtr id,ref Caps caps,uint size);
    [DllImport("winmm.dll")] static extern uint midiInOpen(out IntPtr h,uint id,MidiProc callback,IntPtr instance,uint flags);
    [DllImport("winmm.dll")] static extern uint midiInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern uint midiInStop(IntPtr h);
    [DllImport("winmm.dll")] static extern uint midiInClose(IntPtr h);
    [DllImport("winmm.dll")] static extern uint midiOutGetNumDevs();
    [DllImport("winmm.dll",EntryPoint="midiOutGetDevCapsW")] static extern uint midiOutGetDevCaps(UIntPtr id,ref OutCaps caps,uint size);
    [DllImport("winmm.dll")] static extern uint midiOutOpen(out IntPtr h,uint id,IntPtr callback,IntPtr instance,uint flags);
    [DllImport("winmm.dll")] static extern uint midiOutShortMsg(IntPtr h,uint message);
    [DllImport("winmm.dll")] static extern uint midiOutClose(IntPtr h);
}
