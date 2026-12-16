using System.IO;
using Microsoft.Win32;

namespace AudioDial;

public static class StartupRegistration
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName="AudioDial";
    public static bool Enabled()
    {
        using var key=Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }
    public static string Command()
    {
        string process=Environment.ProcessPath??throw new InvalidOperationException("Cannot determine the application path.");
        if(Path.GetFileNameWithoutExtension(process).Equals("dotnet",StringComparison.OrdinalIgnoreCase)){
            string assembly=Environment.GetCommandLineArgs().FirstOrDefault()??throw new InvalidOperationException("Cannot determine the application path.");
            if(!File.Exists(assembly))throw new InvalidOperationException("Cannot determine the application path.");
            assembly=Path.GetFullPath(assembly);
            return $"\"{process}\" \"{assembly}\"";
        }
        return $"\"{process}\"";
    }
    public static void SetEnabled(bool enabled)
    {
        using var key=Registry.CurrentUser.CreateSubKey(RunKey,true)??throw new InvalidOperationException("Cannot open Windows startup settings.");
        if(enabled)key.SetValue(ValueName,Command(),RegistryValueKind.String);
        else key.DeleteValue(ValueName,false);
    }
}
