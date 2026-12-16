using System.Diagnostics;
using System.IO;
using System.Text;

namespace AudioDial;

public static class ActionLauncher
{
    public static ProcessStartInfo CreateStartInfo(ActionConfig action)
    {
        string command=action.Command.Trim();
        if(command.Length==0)throw new InvalidOperationException("Choose a path or enter a command first.");
        if(action.Kind=="PowerShellInline")
        {
            // EncodedCommand preserves quotes, newlines, and Unicode across Windows argument parsing.
            string encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(action.Command));
            if(encoded.Length>32000)throw new InvalidOperationException("This script is too long for an inline action. Save it as a .ps1 file instead.");
            string executable=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var inline=new ProcessStartInfo(executable){UseShellExecute=false};
            foreach(string argument in new[]{"-NoProfile","-EncodedCommand",encoded})inline.ArgumentList.Add(argument);
            return inline;
        }
        if(action.Kind=="Command")
        {
            var shell=new ProcessStartInfo("cmd.exe"){UseShellExecute=false};
            foreach(string argument in new[]{"/d","/s","/c",command})shell.ArgumentList.Add(argument);
            return shell;
        }

        // Accept a selected path or a pasted path followed by Windows arguments.
        var target=SplitTarget(command);
        if(string.IsNullOrWhiteSpace(target.Path))throw new InvalidOperationException("Enter a file path before the arguments.");
        command=Environment.ExpandEnvironmentVariables(target.Path);
        string arguments=string.Join(" ",new[]{target.Arguments,action.Arguments}.Where(s=>!string.IsNullOrWhiteSpace(s)));
        if(TryResolveTarget(command,out var resolved))command=resolved;
        bool hasPath=Path.IsPathRooted(command)||command.Contains('\\')||command.Contains('/');
        if(hasPath)
        {
            command=Path.GetFullPath(command);
            if(!File.Exists(command))throw new FileNotFoundException("The selected file was not found.",command);
        }
        bool script=action.Kind=="PowerShell"||Path.GetExtension(command).Equals(".ps1",StringComparison.OrdinalIgnoreCase);
        if(script)
        {
            if(!hasPath&&!File.Exists(command))throw new FileNotFoundException("The selected script was not found.",command);
            string scriptPath=Path.GetFullPath(command);
            var powerShell=new ProcessStartInfo("powershell.exe"){UseShellExecute=false};
            powerShell.Arguments="-NoProfile -File \""+scriptPath+"\""+(string.IsNullOrWhiteSpace(arguments)?"":" "+arguments);
            powerShell.WorkingDirectory=Path.GetDirectoryName(scriptPath)!;
            return powerShell;
        }

        var start=new ProcessStartInfo(command){UseShellExecute=true,Arguments=arguments};
        if(hasPath)start.WorkingDirectory=Path.GetDirectoryName(command)!;
        return start;
    }

    static (string Path,string Arguments) SplitTarget(string text)
    {
        if(text[0]=='\"')
        {
            int end=text.IndexOf('\"',1);
            if(end<0)throw new InvalidOperationException("Close the quotation mark around the file path.");
            if(end+1<text.Length&&!char.IsWhiteSpace(text[end+1]))
                throw new InvalidOperationException("Separate the quoted file path and its arguments with a space.");
            return (text[1..end],text[(end+1)..].Trim());
        }
        if(TryResolveTarget(text,out _))return (text,"");
        // Try the longest existing file first so unquoted paths with spaces also work.
        for(int i=text.Length-1;i>0;i--)
        {
            if(!char.IsWhiteSpace(text[i])||char.IsWhiteSpace(text[i-1]))continue;
            string candidate=text[..i];
            if(TryResolveTarget(candidate,out _))return (candidate,text[(i+1)..].Trim());
        }
        return (text,"");
    }

    static bool TryResolveTarget(string value,out string resolved)
    {
        resolved="";
        try
        {
            string path=Environment.ExpandEnvironmentVariables(value);
            if(File.Exists(path)){resolved=Path.GetFullPath(path);return true;}
            if(Path.IsPathRooted(path)||path.Contains('\\')||path.Contains('/'))return false;
            var folders=new[]{Environment.SystemDirectory}.Concat((Environment.GetEnvironmentVariable("PATH")??"")
                .Split(Path.PathSeparator,StringSplitOptions.RemoveEmptyEntries));
            foreach(string folder in folders)
            {
                string candidate=Path.Combine(folder.Trim().Trim('\"'),path);
                if(File.Exists(candidate)){resolved=Path.GetFullPath(candidate);return true;}
            }
        }
        catch(ArgumentException){}
        catch(NotSupportedException){}
        catch(PathTooLongException){}
        return false;
    }

    public static void Launch(ActionConfig action)
    {
        using var process=Process.Start(CreateStartInfo(action));
    }
}
