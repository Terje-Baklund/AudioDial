namespace AudioDial;

public static class FocusRouting
{
    public static string[] Resolve(uint processId,string? fallbackKey,IEnumerable<AudioSession> sessions)
    {
        if(processId==0)return [];
        var keys=sessions.Where(s=>s.ProcessId==processId).Select(s=>s.Key).Distinct().ToArray();
        return keys.Length>0?keys:fallbackKey==null?[]:[fallbackKey];
    }
}
