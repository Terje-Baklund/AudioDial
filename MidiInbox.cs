namespace AudioDial;

// Continuous messages are combined until the UI's next frame. Button events
// remain in order so layer changes and presses are never discarded.
public sealed class MidiInbox
{
    public sealed record Packet(MidiMessage Message,int RelativeDelta);
    readonly object gate=new();
    List<Packet> pending=[];
    long received,combined;
    public long Received=>Interlocked.Read(ref received);
    public long Combined=>Interlocked.Read(ref combined);
    public void Add(MidiMessage message)
    {
        lock(gate){
            Interlocked.Increment(ref received);
            int delta=message.Kind==0xB0?XTouchProtocol.RelativeDelta(message.Value):0;
            if(pending.Count>0){
                var last=pending[^1];var previous=last.Message;
                bool same=previous.Kind==message.Kind&&previous.Channel==message.Channel&&
                    (message.Kind==0xE0||(message.Kind==0xB0&&previous.Number==message.Number));
                if(same){
                    Interlocked.Increment(ref combined);
                    pending[^1]=new(message,Math.Clamp(last.RelativeDelta+delta,-1000000,1000000));
                    return;
                }
            }
            pending.Add(new(message,delta));
        }
    }
    public List<Packet> Drain()
    {
        lock(gate){var batch=pending;pending=[];return batch;}
    }
}
