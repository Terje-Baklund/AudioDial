using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
namespace AudioDial;

public sealed class ForegroundTracker : IDisposable
{
    readonly WinEventProc callback;
    readonly IntPtr hook;
    long retryLookupAt;
    public string? Key {get;private set;}
    public uint ProcessId {get;private set;}
    public string? Name {get;private set;}
    public event Action? Changed;
    public ForegroundTracker()
    {
        callback=OnForeground;
        hook=SetWinEventHook(3,3,IntPtr.Zero,callback,0,0,0);
        Capture(GetForegroundWindow());
    }
    void OnForeground(IntPtr h,uint evt,IntPtr window,int objectId,int childId,uint thread,uint time)=>Capture(window);
    public void Poll()=>Capture(GetForegroundWindow());
    void Capture(IntPtr window)
    {
        if(window==IntPtr.Zero)return;
        var cls=new StringBuilder(128);GetClassName(window,cls,cls.Capacity);
        if(cls.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")return;
        GetWindowThreadProcessId(window,out uint pid);if(pid==0||pid==Environment.ProcessId)return;
        // During sign-in a new process may have a window before it can be
        // inspected. Keep PID routing available while retrying the app name.
        if(pid==ProcessId&&Environment.TickCount64<retryLookupAt)return;
        string name="Process "+pid;
        string key="PID:"+pid;
        try{
            using var process=Process.GetProcessById((int)pid);
            name=process.ProcessName;
            key="APP:"+name.ToUpperInvariant();
            try{
                var path=process.MainModule?.FileName;
                if(path!=null){
                    var description=FileVersionInfo.GetVersionInfo(path).FileDescription;
                    if(!string.IsNullOrWhiteSpace(description))name=description.Trim();
                }
            }catch{}
        }catch{}
        // Retain the window PID even when a protected process denies inspection.
        retryLookupAt=key.StartsWith("PID:")?Environment.TickCount64+2000:long.MaxValue;
        if(pid==ProcessId&&key==Key)return;
        ProcessId=pid;Key=key;Name=name;Changed?.Invoke();
    }
    public void Dispose(){if(hook!=IntPtr.Zero)UnhookWinEvent(hook);}
    delegate void WinEventProc(IntPtr hook,uint evt,IntPtr window,int objectId,int childId,uint thread,uint time);
    [DllImport("user32.dll")]static extern IntPtr SetWinEventHook(uint min,uint max,IntPtr module,WinEventProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder name,int max);
}
