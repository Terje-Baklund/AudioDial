using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace AudioDial;
public class MixerSetup
{
    public List<List<string>> Groups {get;set;}=Enumerable.Range(0,8).Select(_=>new List<string>()).ToList();
    public List<ActionConfig> Actions {get;set;}=Enumerable.Range(1,8).Select(i=>new ActionConfig{Label=$"Action {i}"}).ToList();
    public Dictionary<string,string> Mappings {get;set;}=new();
    public List<string> FaderTargets {get;set;}=[];
    public bool FaderTargetsConfigured {get;set;}
}
public sealed class MixerConfig : MixerSetup
{
    [JsonPropertyName("LayerB"),JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public MixerSetup? LegacyLayerB {get;set;}
    [JsonIgnore] bool needsBackup;
    public string OverlayPosition {get;set;}="TopLeft";
    public double EncoderStepDb {get;set;}=VolumeCurve.DefaultEncoderStepDb;
    public string? SelectedOutputId {get;set;}
    public string? MidiDeviceName {get;set;}
    public string? MidiOutputName {get;set;}
    public string ControllerMode {get;set;}="Auto";
    public List<string?>? DialSessions {get;set;}
    static string FileName=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AudioDial","settings.json");
    public static MixerConfig Load()
    {
        try{
            var c=JsonSerializer.Deserialize<MixerConfig>(File.ReadAllText(FileName))??new();
            if(!VolumeCurve.ValidEncoderStep(c.EncoderStepDb))c.EncoderStepDb=VolumeCurve.DefaultEncoderStepDb;
            while(c.Groups.Count<8)c.Groups.Add([]);
            if(c.DialSessions!=null)for(int i=0;i<Math.Min(8,c.DialSessions.Count);i++)if(c.DialSessions[i]=="MASTER"&&!c.Groups[i].Contains("MASTER"))c.Groups[i].Add("MASTER");
            c.DialSessions=null;
            while(c.Actions.Count<8)c.Actions.Add(new ActionConfig{Label=$"Action {c.Actions.Count+1}"});
            c.MigrateLegacySetup();
            return c;
        }catch{return new(){FaderTargets=["MASTER"]};}
    }
    internal void MigrateLegacySetup()
    {
        if(LegacyLayerB is not {} legacy)return;
        while(legacy.Groups.Count<8)legacy.Groups.Add([]);
        while(legacy.Actions.Count<8)legacy.Actions.Add(new ActionConfig{Label=$"Action {legacy.Actions.Count+1}"});
        for(int i=0;i<8;i++){
            if(Groups[i].Count==0)Groups[i]=legacy.Groups[i].ToList();
            if(!Actions[i].IsConfigured&&legacy.Actions[i].IsConfigured)Actions[i]=legacy.Actions[i];
        }
        foreach(var (key,value) in legacy.Mappings)Mappings.TryAdd(key,value);
        if(!FaderTargetsConfigured&&FaderTargets.Count==0){
            FaderTargets=legacy.FaderTargets.ToList();
            FaderTargetsConfigured=legacy.FaderTargetsConfigured;
        }
        LegacyLayerB=null;needsBackup=true;
    }
    public void Save(){
        Directory.CreateDirectory(Path.GetDirectoryName(FileName)!);
        if(needsBackup&&File.Exists(FileName)){
            string backup=Path.Combine(Path.GetDirectoryName(FileName)!,"settings.before-single-setup.json");
            if(!File.Exists(backup))File.Copy(FileName,backup);
            needsBackup=false;
        }
        File.WriteAllText(FileName,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
    }
}
public sealed class ActionConfig
{
    public string Label {get;set;}="Action";
    public string Kind {get;set;}="Unassigned";
    public string Command {get;set;}="";
    public string Arguments {get;set;}="";
    public string MediaAction {get;set;}="Play/Pause";
    [System.Text.Json.Serialization.JsonIgnore] public bool IsConfigured=>Kind=="Media"||!string.IsNullOrWhiteSpace(Command);
}
