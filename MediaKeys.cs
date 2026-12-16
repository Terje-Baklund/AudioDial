using System.Runtime.InteropServices;
namespace AudioDial;
public static class MediaKeys
{
    public static readonly Dictionary<string,byte> Keys=new()
    {
        ["Play/Pause"]=0xB3,["Next track"]=0xB0,["Previous track"]=0xB1,["Stop"]=0xB2,
        ["Volume up"]=0xAF,["Volume down"]=0xAE,["Mute/unmute"]=0xAD
    };
    public static void Send(string action)
    {
        if(!Keys.TryGetValue(action,out byte key))throw new InvalidOperationException("Unknown media action.");
        keybd_event(key,0,0,UIntPtr.Zero);keybd_event(key,0,2,UIntPtr.Zero);
    }
    [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
}
