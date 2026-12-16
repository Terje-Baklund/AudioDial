namespace AudioDial;

public static class MidiMapping
{
    public static string Signature(MidiMessage message) => $"{message.Kind:X2}:{message.Channel}:{message.Number}";

    public static bool Matches(IReadOnlyDictionary<string,string> mappings,string? mode,string kind,int index,MidiMessage message)
    {
        string signature=Signature(message);
        if(mappings.TryGetValue(kind+":"+index,out var learned))return learned==signature;
        // A learned control takes precedence over every default mapping for that message.
        if(mappings.Values.Contains(signature))return false;
        return mode!=null&&XTouchProtocol.Matches(mode,kind,index,message);
    }

    public static void Learn(Dictionary<string,string> mappings,string key,MidiMessage message)
    {
        string signature=Signature(message);
        foreach(var other in mappings.Where(pair=>pair.Key!=key&&pair.Value==signature).Select(pair=>pair.Key).ToList())
            mappings.Remove(other);
        mappings[key]=signature;
    }
}
