using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
namespace AudioDial;
public partial class App : Application
{
    AppInstance? instance;
    protected override void OnStartup(StartupEventArgs e)
    {
        if(e.Args.Length>=2&&e.Args[0]=="--media-check")
        {
            base.OnStartup(e);_=CheckMedia(e.Args[1]);return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--action-check")
        {
            base.OnStartup(e);
            try{File.WriteAllText(e.Args[1],ActionLaunchChecks.Run(e.Args[1]));Shutdown();}
            catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());Shutdown(1);}
            return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--export-icon")
        {
            base.OnStartup(e);IconExporter.Export(e.Args[1]);Shutdown();return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--tray-check")
        {
            base.OnStartup(e);var trayWindow=new MainWindow(true,true){Left=-10000,Top=-10000,ShowActivated=false};
            trayWindow.ContentRendered+=(_,_)=>Dispatcher.InvokeAsync(()=>{
                try{
                    trayWindow.Close();
                    if(trayWindow.IsVisible)throw new InvalidOperationException("Close did not hide the window.");
                    trayWindow.ShowFromTray();
                    if(!trayWindow.IsVisible)throw new InvalidOperationException("Tray restore failed.");
                    File.WriteAllText(e.Args[1],"Tray icon loaded. Close hid the window, restore succeeded, and explicit exit was requested.");
                }catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());}
                finally{trayWindow.ExitFromTray();}
            });
            trayWindow.Show();return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--midi-check")
        {
            base.OnStartup(e);try{CheckMidi(e.Args[1]);}catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());}Shutdown();return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--ui-check")
        {
            base.OnStartup(e);var window=new MainWindow(true){Left=-10000,Top=-10000,ShowActivated=false};
            window.ContentRendered+=(_,_)=>{try{File.WriteAllText(e.Args[1],window.CheckInterface());if(e.Args.Length>=3)window.SaveDiagnosticPreview(e.Args[2]);}catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());}window.Close();};
            window.Show();return;
        }
        if(e.Args.Length>=2&&e.Args[0]=="--diagnostics")
        {
            base.OnStartup(e);
            try{RunDiagnostics(e.Args[1]);}catch(Exception ex){File.WriteAllText(e.Args[1],ex.ToString());}
            Shutdown();return;
        }
        base.OnStartup(e);
        instance=new AppInstance();
        if(!instance.IsPrimary){instance.Signal();Shutdown();return;}
        var main=new MainWindow();MainWindow=main;
        instance.Listen(()=>Dispatcher.InvokeAsync(main.ShowFromTray));
        main.Show();
    }
    async Task CheckMedia(string path)
    {
        try{
            var snapshot=await new MediaSession().ReadCurrent();
            File.WriteAllText(path,snapshot==null?"No Windows media session available.":
                $"{snapshot.State} | {snapshot.Title} | {snapshot.Artist} | {snapshot.Position} / {snapshot.Duration}");
        }catch(Exception ex){File.WriteAllText(path,ex.ToString());}
        finally{Shutdown();}
    }
    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();base.OnExit(e);
    }
    static void CheckMidi(string path)
    {
        using var midi=new MidiInput();var lines=new List<string>();
        var input=midi.Devices().FirstOrDefault(d=>d.Name.Contains("X-TOUCH",StringComparison.OrdinalIgnoreCase));
        var output=midi.Outputs().FirstOrDefault(d=>d.Name.Contains("X-TOUCH",StringComparison.OrdinalIgnoreCase));
        lines.Add("Input: "+(input?.Name??"not found"));lines.Add("Output: "+(output?.Name??"not found"));
        var messages=new System.Collections.Concurrent.ConcurrentQueue<string>();
        if(input!=null){midi.Message+=m=>messages.Enqueue($"Kind {m.Kind:X2}, channel {m.Channel+1}, number {m.Number}, value {m.Value}");midi.Open(input.Id);}
        if(output!=null){
            midi.OpenOutput(output.Id);
            for(int i=0;i<8;i++){var r=XTouchProtocol.Ring("MC",i,75,true);midi.Send(r.Status,r.Number,r.Value);}
            lines.Add("MC ring messages sent successfully.");
            Thread.Sleep(1500);
            for(int i=0;i<8;i++){var r=XTouchProtocol.Ring("MC",i,0,false);midi.Send(r.Status,r.Number,r.Value);}
        }
        lines.Add($"Incoming messages during check: {messages.Count}");lines.AddRange(messages);File.WriteAllLines(path,lines);
    }
    static void RunDiagnostics(string path)
    {
        var lines=new List<string>();
        using var audio=new AudioEngine();using var midi=new MidiInput();
        lines.Add("Audio engine: "+audio.Status);
        foreach(var output in audio.Outputs)lines.Add("Output: "+output.Name);
        foreach(var input in audio.Inputs)lines.Add($"Input: {input.Name} | {input.Volume:0.000} | muted={input.Muted}");
        foreach(var device in midi.Devices())lines.Add("MIDI input: "+device.Name);
        // Play a silent wave from this process to create a session that can safely be adjusted.
        byte[] wave=new byte[44+44100*2*2*4];using(var stream=new MemoryStream(wave))using(var writer=new BinaryWriter(stream))
        {
            writer.Write("RIFF"u8);writer.Write(wave.Length-8);writer.Write("WAVEfmt "u8);writer.Write(16);
            writer.Write((short)1);writer.Write((short)2);writer.Write(44100);writer.Write(176400);writer.Write((short)4);writer.Write((short)16);
            writer.Write("data"u8);writer.Write(wave.Length-44);
        }
        var pin=GCHandle.Alloc(wave,GCHandleType.Pinned);
        try{
            bool playing=PlaySound(pin.AddrOfPinnedObject(),IntPtr.Zero,0x0004|0x0001|0x0002);
            lines.Add("Silent diagnostic playback: "+playing);
            for(int i=0;i<12;i++){Thread.Sleep(250);audio.Refresh();if(audio.Sessions.Any(s=>s.ProcessId==Environment.ProcessId))break;}
            foreach(var s in audio.Sessions)lines.Add($"Session: {s.Name} | {s.Output} | {s.Volume:0.000} | muted={s.Muted}");
            var own=audio.Sessions.FirstOrDefault(s=>s.ProcessId==Environment.ProcessId);
            if(own!=null){
                uint pid=(uint)Environment.ProcessId;
                try{
                    audio.SetDiagnosticVolume(pid,0.25f);lines.Add("Own session write attempted");audio.Refresh();
                    lines.Add("Read back: "+audio.Sessions.FirstOrDefault(s=>s.ProcessId==Environment.ProcessId)?.Volume.ToString("0.000"));
                    var first=audio.ToggleDiagnosticMute(pid);audio.Refresh();
                    lines.Add("Own session mute toggle: "+first.Message+" | readback="+audio.Sessions.FirstOrDefault(s=>s.ProcessId==Environment.ProcessId)?.Muted);
                    var second=audio.ToggleDiagnosticMute(pid);audio.Refresh();
                    lines.Add("Own session second toggle: "+second.Message+" | readback="+audio.Sessions.FirstOrDefault(s=>s.ProcessId==Environment.ProcessId)?.Muted);
                }finally{audio.SetDiagnosticVolume(pid,own.Volume);audio.SetDiagnosticMute(pid,own.Muted);}
            }else lines.Add("No diagnostic session was reported by Windows.");
        }finally{PlaySound(IntPtr.Zero,IntPtr.Zero,0);pin.Free();}
        lines.Add("Final engine status: "+audio.Status);File.WriteAllLines(path,lines);
    }
    [DllImport("winmm.dll",EntryPoint="PlaySoundW")]static extern bool PlaySound(IntPtr sound,IntPtr module,uint flags);
}
