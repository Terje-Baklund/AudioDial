using System.Diagnostics;
using System.IO;
using System.Text;

namespace AudioDial;

public static class ActionLaunchChecks
{
    public static string Run(string reportPath)
    {
        foreach(string mode in new[]{"MC","Standard"})
        {
            for(int i=0;i<8;i++)
            {
                int number=mode=="MC"?XTouchProtocol.McAction[i]:16+i;
                int channel=mode=="MC"?0:10;
                if(XTouchProtocol.NativeActionIndex(mode,new(0x90,channel,number,127))!=i||
                   XTouchProtocol.NativeActionIndex(mode,new(0x90,channel,number,0))!=null||
                   XTouchProtocol.NativeActionIndex(mode,new(0x80,channel,number,0))!=null)
                    throw new InvalidOperationException($"{mode} action {i+1} did not resolve correctly.");
            }
        }
        // The saved fifth action may have an old learned mapping to button 3.
        // Native routing still resolves the physical fifth button to action 5.
        if(XTouchProtocol.NativeActionIndex("MC",new(0x90,0,86,127))!=4||
           XTouchProtocol.NativeActionIndex("MC",new(0x90,0,91,127))!=2)
            throw new InvalidOperationException("Native action order did not match the X-Touch Mini.");
        var message=new MidiMessage(0x90,0,91,127);
        var mappings=new Dictionary<string,string>();
        MidiMapping.Learn(mappings,"action:4",message);
        if(!MidiMapping.Matches(mappings,"MC","action",4,message)||MidiMapping.Matches(mappings,"MC","action",2,message))
            throw new InvalidOperationException("A learned action did not override the conflicting default.");
        MidiMapping.Learn(mappings,"action:6",message);
        if(mappings.ContainsKey("action:4")||!MidiMapping.Matches(mappings,"MC","action",6,message))
            throw new InvalidOperationException("Reassigning a MIDI control did not remove its old mapping.");

        // Launch a private copy of cmd.exe, with no visible window, to test paths with spaces.
        string parent=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!,"obj","Action launch check");
        Directory.CreateDirectory(parent);
        string probe=Path.Combine(parent,"editor.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory,"cmd.exe"),probe,true);
        foreach(string kind in new[]{"Application","File"})
        {
            var action=new ActionConfig{Kind=kind,Command="\""+probe+"\"",Arguments="/d /c exit 0"};
            var start=ActionLauncher.CreateStartInfo(action);
            if(start.FileName!=probe||start.WorkingDirectory!=parent||!start.UseShellExecute)
                throw new InvalidOperationException(kind+" did not resolve the executable and its working folder.");
            start.WindowStyle=ProcessWindowStyle.Hidden;
            using var process=Process.Start(start)??throw new InvalidOperationException("The launch returned no process.");
            if(!process.WaitForExit(10000)||process.ExitCode!=0)
                throw new InvalidOperationException(kind+" launch did not complete successfully.");
        }
        string control=Path.Combine(Environment.SystemDirectory,"control.exe");
        var controlStart=ActionLauncher.CreateStartInfo(new(){Kind="File",Command=control+" mmsys.cpl"});
        if(!controlStart.FileName.Equals(control,StringComparison.OrdinalIgnoreCase)||controlStart.Arguments!="mmsys.cpl")
            throw new InvalidOperationException("The control.exe example was not split into a path and arguments.");
        foreach(string input in new[]{probe+" /d /c exit 0","\""+probe+"\" /d /c exit 0"})
        {
            var start=ActionLauncher.CreateStartInfo(new(){Kind="File",Command=input});
            if(start.FileName!=probe||start.Arguments!="/d /c exit 0"||start.WorkingDirectory!=parent)
                throw new InvalidOperationException("A path with spaces and inline arguments was not parsed correctly.");
            start.WindowStyle=ProcessWindowStyle.Hidden;
            using var process=Process.Start(start)??throw new InvalidOperationException("The argument test did not start.");
            if(!process.WaitForExit(10000)||process.ExitCode!=0)throw new InvalidOperationException("The argument test failed.");
        }
        var combined=ActionLauncher.CreateStartInfo(new(){Kind="File",Command="\""+probe+"\" /d",Arguments="/c exit 0"});
        if(combined.Arguments!="/d /c exit 0")throw new InvalidOperationException("Separate and inline arguments were not combined.");
        const string example="Start-Process mmsys.cpl";
        var exampleStart=ActionLauncher.CreateStartInfo(new(){Kind="PowerShellInline",Command=example});
        if(exampleStart.ArgumentList.Count!=3||exampleStart.ArgumentList[1]!="-EncodedCommand"||
           Encoding.Unicode.GetString(Convert.FromBase64String(exampleStart.ArgumentList[2]))!=example)
            throw new InvalidOperationException("Inline PowerShell did not preserve the example command.");
        string resultPath=Path.Combine(parent,"inline result.txt");
        const string expected="Quotes ' and $ signs · æøå";
        static string Literal(string value)=>"'"+value.Replace("'","''")+"'";
        string script="$value = "+Literal(expected)+"\r\n[System.IO.File]::WriteAllText("+Literal(resultPath)+", $value)";
        var inline=ActionLauncher.CreateStartInfo(new(){Kind="PowerShellInline",Command=script});inline.CreateNoWindow=true;
        using(var process=Process.Start(inline)??throw new InvalidOperationException("PowerShell did not start."))
        {
            if(!process.WaitForExit(15000)||process.ExitCode!=0||!File.Exists(resultPath)||File.ReadAllText(resultPath)!=expected)
                throw new InvalidOperationException("Inline PowerShell did not preserve multiline code, quotes, and Unicode.");
        }
        bool missingRejected=false;
        try{ActionLauncher.CreateStartInfo(new(){Kind="Application",Command=Path.Combine(parent,"missing.exe")});}
        catch(FileNotFoundException){missingRejected=true;}
        if(!missingRejected)throw new InvalidOperationException("A missing executable was not reported.");
        return "Passed file and application launches with inline and separate arguments, control.exe example parsing, paths with spaces, inline PowerShell execution, and missing-file reporting.";
    }
}
