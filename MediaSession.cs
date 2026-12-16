using Windows.Media.Control;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace AudioDial;

public sealed record MediaSnapshot(string Title,string Artist,string State,TimeSpan? Position,TimeSpan? Duration,bool Playing,DateTimeOffset Captured);
public sealed record MediaResult(bool Sent,MediaSnapshot? Snapshot);

public sealed class MediaSession
{
    public async Task<MediaSnapshot?> ReadCurrent()
    {
        var manager=await Manager.RequestAsync();
        var session=manager.GetCurrentSession();
        return session==null?null:await Read(session);
    }
    public async Task<MediaResult> Execute(string action)
    {
        var manager=await Manager.RequestAsync();
        var session=manager.GetCurrentSession();
        if(session==null)return new(false,null);
        var before=session.GetPlaybackInfo().PlaybackStatus;
        string? previousTitle=null;
        if(action is "Next track" or "Previous track")
            try{previousTitle=(await session.TryGetMediaPropertiesAsync()).Title;}catch{}
        bool sent=action switch
        {
            "Play/Pause"=>await session.TryTogglePlayPauseAsync(),
            "Next track"=>await session.TrySkipNextAsync(),
            "Previous track"=>await session.TrySkipPreviousAsync(),
            "Stop"=>await session.TryStopAsync(),
            _=>false
        };
        if(!sent)return new(false,null);
        // Players often publish the new state or track shortly after accepting a command.
        MediaSnapshot? snapshot=null;
        for(int attempt=0;attempt<4;attempt++)
        {
            await Task.Delay(150);
            try{
                snapshot=await Read(session);
                if(snapshot!=null&&
                   (action!="Play/Pause"||session.GetPlaybackInfo().PlaybackStatus!=before)&&
                   (action is not ("Next track" or "Previous track")||snapshot.Title!=previousTitle))break;
            }catch{return new(true,snapshot);}
        }
        return new(true,snapshot);
    }

    static async Task<MediaSnapshot?> Read(Session session)
    {
        var properties=await session.TryGetMediaPropertiesAsync();
        var state=session.GetPlaybackInfo().PlaybackStatus;
        var timeline=session.GetTimelineProperties();
        bool playing=state==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        string label=state switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing=>"Playing",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused=>"Paused",
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped=>"Stopped",
            _=>"Playback"
        };
        var duration=timeline.EndTime-timeline.StartTime;
        TimeSpan? length=duration>TimeSpan.Zero?duration:null;
        var position=timeline.Position-timeline.StartTime;
        if(playing)position+=DateTimeOffset.UtcNow-timeline.LastUpdatedTime;
        if(position<TimeSpan.Zero)position=TimeSpan.Zero;
        if(length.HasValue&&position>length.Value)position=length.Value;
        return new(string.IsNullOrWhiteSpace(properties.Title)?"Media":properties.Title,properties.Artist??"",label,
            length.HasValue?position:null,length,playing,DateTimeOffset.UtcNow);
    }
}
