namespace AudioDial;

public static class XTouchProtocol
{
    public static readonly int[] McMute=[89,90,40,41,42,43,44,45];
    public static readonly int[] McAction=[87,88,91,92,86,93,94,95];
    public static bool IsXTouchMini(string? name)=>name?.Contains("X-TOUCH MINI",StringComparison.OrdinalIgnoreCase)==true;

    // The on-screen action row follows the physical left-to-right order.
    public static int? NativeActionIndex(string? mode,MidiMessage message)
    {
        if(message.Kind!=0x90||message.Value<=0)return null;
        if(mode=="MC"&&message.Channel==0){int index=Array.IndexOf(McAction,message.Number);return index<0?null:index;}
        if(mode=="Standard"&&message.Channel==10&&message.Number is >=16 and <=23)return message.Number-16;
        if(mode=="Standard"&&message.Channel==10&&message.Number is >=40 and <=47)return message.Number-40;
        return null;
    }
    public static string? Detect(MidiMessage m)
    {
        if(m.Channel==0&&((m.Kind==0xB0&&m.Number is >=16 and <=23)||
           (m.Kind==0x90&&(m.Number is >=32 and <=39 or 84 or 85||McMute.Contains(m.Number)||McAction.Contains(m.Number)))))return "MC";
        if(m.Channel==8&&m.Kind==0xE0)return "MC";
        if(m.Channel==10&&m.Kind is 0xB0 or 0x90 or 0xC0)return "Standard";
        return null;
    }
    public static bool Matches(string mode,string kind,int index,MidiMessage m)
    {
        if(mode=="MC")
        {
            if(m.Channel!=0)return false;
            return kind switch{
                "turn"=>m.Kind==0xB0&&m.Number==16+index,
                "push"=>m.Kind==0x90&&m.Number==32+index,
                "mute"=>m.Kind==0x90&&m.Number==McMute[index],
                "action"=>m.Kind==0x90&&m.Number==McAction[index],_=>false};
        }
        if(mode!="Standard")return false;
        return kind switch{
            "turn"=>m.Kind==0xB0&&(m.Number==1+index||m.Number==11+index),
            "push"=>m.Kind==0x90&&(m.Number==index||m.Number==24+index),
            "mute"=>m.Kind==0x90&&(m.Number==8+index||m.Number==32+index),
            "action"=>m.Kind==0x90&&(m.Number==16+index||m.Number==40+index),_=>false};
    }
    public static int RelativeDelta(int value)=> (value&0x40)!=0?-(value&0x3F):(value&0x3F);
    // Some X-Touch Mini faders send the seven-bit maximum as 127 << 7.
    public static double FaderPercent(int pitch)=>Math.Clamp(pitch*100.0/(127<<7),0,100);
    public static (int Status,int Number,int Value) Ring(string mode,int index,double percent,bool enabled)
    {
        int channel=mode=="MC"?0:10;
        int value=enabled?(mode=="MC"?33+(int)Math.Round(Math.Clamp(percent,0,100)*10/100):1+(int)Math.Round(Math.Clamp(percent,0,100)*12/100)):0;
        return (0xB0|channel,(mode=="MC"?48:9)+index,value);
    }
    public static (int Status,int Number,int Value) Button(string mode,bool action,int index,bool on)
    {
        int channel=mode=="MC"?0:10;
        int number=mode=="MC"?(action?McAction[index]:McMute[index]):(action?8+index:index);
        return (0x90|channel,number,on?(mode=="MC"?127:1):0);
    }
}
