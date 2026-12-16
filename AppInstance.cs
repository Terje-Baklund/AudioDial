namespace AudioDial;

public sealed class AppInstance : IDisposable
{
    readonly Mutex mutex;
    readonly EventWaitHandle activate;
    RegisteredWaitHandle? registration;
    public bool IsPrimary {get;}
    public AppInstance()
    {
        mutex=new Mutex(true,@"Local\AudioDial.8F1B12A9.Instance",out bool created);
        IsPrimary=created;
        activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\AudioDial.8F1B12A9.Activate");
    }
    public void Signal()=>activate.Set();
    public void Listen(Action callback)
    {
        registration=ThreadPool.RegisterWaitForSingleObject(activate,(_,_)=>callback(),null,Timeout.Infinite,false);
    }
    public void Dispose()
    {
        registration?.Unregister(null);activate.Dispose();
        if(IsPrimary)mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
