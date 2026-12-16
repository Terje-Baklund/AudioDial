using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace AudioDial;
public sealed record AppChoice(string Key,string Name,ImageSource? Icon,string? LaunchPath=null);
public sealed class AppCatalog
{
    readonly Dictionary<string,ImageSource?> icons=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,AppChoice> known=new(StringComparer.OrdinalIgnoreCase);
    public AppChoice? Lookup(string key)=>known.GetValueOrDefault(key);
    public List<AppChoice> Find(IEnumerable<AudioSession> sessions)
    {
        var choices=new Dictionary<string,AppChoice>(StringComparer.OrdinalIgnoreCase);
        foreach(var p in Process.GetProcesses())try{
            using(p){
                string name=p.ProcessName;string key="APP:"+name.ToUpperInvariant();
                if(p.Id==Environment.ProcessId)continue;
                if(string.IsNullOrWhiteSpace(p.MainWindowTitle)&&!sessions.Any(s=>s.ProcessId==(uint)p.Id))continue;
                if(choices.ContainsKey(key))continue;
                ImageSource? icon=null;string? path=null;try{path=p.MainModule?.FileName;if(path!=null)icon=IconFor(path);}catch{}
                choices[key]=new(key,name,icon,path);
            }
        }catch{}
        foreach(var s in sessions)if(!choices.ContainsKey(s.Key))choices[s.Key]=new(s.Key,s.Name,null);
        foreach(var choice in choices.Values)known[choice.Key]=choice;
        return choices.Values.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
    }
    public List<AppChoice> FindLaunchable(IEnumerable<AudioSession> sessions)
    {
        var choices=new Dictionary<string,AppChoice>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.Programs),Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)})
        {
            if(!Directory.Exists(root))continue;
            try{
                foreach(var path in Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true}))
                {
                    if(!new[]{".lnk",".url",".exe"}.Contains(Path.GetExtension(path),StringComparer.OrdinalIgnoreCase))continue;
                    string name=Path.GetFileNameWithoutExtension(path);if(choices.ContainsKey(name))continue;
                    choices[name]=new(path,name,IconFor(path),path);
                }
            }catch{}
        }
        foreach(var app in Find(sessions))if(app.LaunchPath!=null&&!choices.ContainsKey(app.Name))choices[app.Name]=app;
        return choices.Values.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
    }
    ImageSource? IconFor(string path)
    {
        if(icons.TryGetValue(path,out var cached))return cached;
        var info=new ShellInfo();ImageSource? image=null;
        if(SHGetFileInfo(path,0,ref info,(uint)Marshal.SizeOf<ShellInfo>(),0x101)!=IntPtr.Zero&&info.Icon!=IntPtr.Zero)
        {
            try{image=Imaging.CreateBitmapSourceFromHIcon(info.Icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();}finally{DestroyIcon(info.Icon);}
        }
        icons[path]=image;return image;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct ShellInfo
    {public IntPtr Icon;public int Index;public uint Attributes;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string Display;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]public string Type;}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attributes,ref ShellInfo info,uint size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
}
