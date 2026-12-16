using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AudioDial;

public static class WindowAppearance
{
    public static void DarkCaption(Window window)
    {
        var hwnd=new WindowInteropHelper(window).Handle;
        int enabled=1,background=0x191919,foreground=0xF1F1F1,border=0x3D3D3D;
        DwmSetWindowAttribute(hwnd,20,ref enabled,sizeof(int));
        DwmSetWindowAttribute(hwnd,35,ref background,sizeof(int));
        DwmSetWindowAttribute(hwnd,36,ref foreground,sizeof(int));
        DwmSetWindowAttribute(hwnd,34,ref border,sizeof(int));
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
}
