using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Documents;
using System.Windows.Threading;
namespace AudioDial;

public sealed class MixerOverlay : Window
{
    readonly TextBlock channel=new(){FontSize=14,FontWeight=FontWeights.Bold};
    readonly TextBlock name=new(){FontSize=25,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,2,0,0)};
    readonly TextBlock level=new(){FontSize=17,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Right,VerticalAlignment=VerticalAlignment.Center};
    readonly TextBlock detail=new(){FontSize=14,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,Margin=new Thickness(0,6,0,0)};
    readonly Border fill=new(){Height=9,CornerRadius=new CornerRadius(5),HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly Grid track=new();
    readonly ColumnDefinition levelColumn=new(){Width=new GridLength(76)};
    readonly DispatcherTimer mediaTimer=new(){Interval=TimeSpan.FromMilliseconds(500)};
    MediaSnapshot? media;
    readonly DispatcherTimer hideTimer=new(){Interval=TimeSpan.FromMilliseconds(2400)};
    readonly bool offscreen;
    public string Corner {get;set;}="TopLeft";
    public MixerOverlay(bool offscreen=false)
    {
        this.offscreen=offscreen;
        Width=430;SizeToContent=SizeToContent.Height;WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
        ShowInTaskbar=false;ShowActivated=false;Topmost=true;ResizeMode=ResizeMode.NoResize;Focusable=false;IsHitTestVisible=false;
        var body=new StackPanel();channel.Foreground=(Brush)Application.Current.FindResource("Accent");body.Children.Add(channel);
        body.Children.Add(name);var row=new Grid{Margin=new Thickness(0,5,0,0)};row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(levelColumn);
        track.Height=9;track.Background=(Brush)Application.Current.FindResource("BorderBrush");track.Margin=new Thickness(0,0,15,0);track.VerticalAlignment=VerticalAlignment.Center;
        track.ColumnDefinitions.Add(new(){Width=new GridLength(0,GridUnitType.Star)});track.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        track.Children.Add(fill);row.Children.Add(track);Grid.SetColumn(level,1);row.Children.Add(level);body.Children.Add(row);body.Children.Add(detail);
        Content=new Border{Background=(Brush)Application.Current.FindResource("Surface"),BorderBrush=(Brush)Application.Current.FindResource("BorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(18),Padding=new Thickness(23,16,23,16),Child=body};
        hideTimer.Tick+=(_,_)=>{hideTimer.Stop();mediaTimer.Stop();Hide();};
        mediaTimer.Tick+=(_,_)=>{if(media!=null)UpdateMediaProgress();};
        SourceInitialized+=(_,_)=>{var hwnd=new WindowInteropHelper(this).Handle;int style=GetWindowLong(hwnd,-20);SetWindowLong(hwnd,-20,style|0x08000000|0x20|0x80);};
    }
    public void Display(int index,string app,double percent,bool muted,string operation)
    {
        mediaTimer.Stop();media=null;levelColumn.Width=new GridLength(76);level.FontSize=17;hideTimer.Interval=TimeSpan.FromMilliseconds(2400);
        track.Visibility=Visibility.Visible;detail.Visibility=Visibility.Collapsed;
        SetChannel($"CHANNEL {index+1:00}",operation);name.Text=app;
        level.Text=muted?"Muted":$"{percent:0}%";
        var color=(Brush)new BrushConverter().ConvertFromString(muted?"#B5B5B5":"#FF8A24")!;
        level.Foreground=color;fill.Background=color;
        double p=Math.Clamp(percent,0,100);track.ColumnDefinitions[0].Width=new GridLength(p,GridUnitType.Star);
        track.ColumnDefinitions[1].Width=new GridLength(100-p,GridUnitType.Star);
        var area=SystemParameters.WorkArea;
        var content=(FrameworkElement)Content;content.Measure(new Size(Width,double.PositiveInfinity));
        double popupHeight=content.DesiredSize.Height;
        Left=offscreen?-10000:Corner.Contains("Right")?area.Right-Width-20:area.Left+20;
        Top=offscreen?-10000:Corner.Contains("Bottom")?area.Bottom-popupHeight-20:area.Top+20;
        if(!IsVisible)Show();hideTimer.Stop();hideTimer.Start();
    }
    public void DisplayAction(int index,string action)
    {
        Display(index,action,0,false,"Started");channel.Text=$"ACTION {index+1:00}  ·  STARTED";level.Text="Started";track.Visibility=Visibility.Collapsed;
    }
    public void DisplayActionFailure(int index,string action,string message)
    {
        DisplayAction(index,action);channel.Text=$"ACTION {index+1:00}  ·  FAILED";
        level.Text="Failed";level.Foreground=(Brush)new BrushConverter().ConvertFromString("#FF8A24")!;
        detail.Foreground=(Brush)Application.Current.FindResource("Subtle");detail.Text=message;detail.Visibility=Visibility.Visible;
        if(Corner.Contains("Bottom"))
        {
            var area=SystemParameters.WorkArea;var content=(FrameworkElement)Content;
            content.Measure(new Size(Width,double.PositiveInfinity));Top=area.Bottom-content.DesiredSize.Height-20;
        }
    }
    public void DisplayMedia(int index,MediaSnapshot snapshot)
    {
        Display(index,snapshot.Title,0,false,snapshot.State);
        media=snapshot;channel.Text=$"MEDIA {index+1:00}  ·  {snapshot.State.ToUpperInvariant()}";
        levelColumn.Width=new GridLength(112);level.FontSize=14;
        if(!string.IsNullOrWhiteSpace(snapshot.Artist))
        {detail.Text=snapshot.Artist;detail.Foreground=(Brush)Application.Current.FindResource("Subtle");detail.Visibility=Visibility.Visible;}
        UpdateMediaProgress();mediaTimer.Start();hideTimer.Interval=TimeSpan.FromSeconds(5);hideTimer.Stop();hideTimer.Start();
        RepositionBottom();
    }
    public void DisplayMediaUnavailable(int index)
    {
        Display(index,"Media command sent",0,false,"Playback");channel.Text=$"MEDIA {index+1:00}";
        track.Visibility=Visibility.Collapsed;level.Text="";detail.Text="Playback information is unavailable from the current player.";
        detail.Foreground=(Brush)Application.Current.FindResource("Subtle");detail.Visibility=Visibility.Visible;RepositionBottom();
    }
    internal void CheckMediaDisplay()
    {
        if(name.Text!="Test track"||!channel.Text.Contains("PAUSED")||level.Text!="0:30 / 3:00"||track.Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Media overlay did not show the track, state and timeline.");
    }
    void UpdateMediaProgress()
    {
        if(media==null)return;
        if(media.Position is not TimeSpan position||media.Duration is not TimeSpan duration||duration<=TimeSpan.Zero)
        {track.Visibility=Visibility.Collapsed;level.Text="";return;}
        if(media.Playing)position+=DateTimeOffset.UtcNow-media.Captured;
        position=TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds,0,duration.TotalSeconds));
        static string Time(TimeSpan t)=>t.TotalHours>=1?$"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}":$"{(int)t.TotalMinutes}:{t.Seconds:00}";
        level.Text=Time(position)+" / "+Time(duration);track.Visibility=Visibility.Visible;
        double percent=position.TotalSeconds/duration.TotalSeconds*100;
        track.ColumnDefinitions[0].Width=new GridLength(percent,GridUnitType.Star);
        track.ColumnDefinitions[1].Width=new GridLength(100-percent,GridUnitType.Star);
    }
    void RepositionBottom()
    {
        if(offscreen||!Corner.Contains("Bottom"))return;
        var area=SystemParameters.WorkArea;var content=(FrameworkElement)Content;
        content.Measure(new Size(Width,double.PositiveInfinity));Top=area.Bottom-content.DesiredSize.Height-20;
    }
    public void DisplayFader(string app,double percent,bool muted,string operation="Volume")
    {
        Display(0,app,percent,muted,operation);SetChannel("FADER",operation);
    }
    void SetChannel(string prefix,string operation)
    {
        channel.Inlines.Clear();
        channel.Inlines.Add(new Run(prefix+"  ·  "));
        var status=new Run(operation.ToUpperInvariant());
        if(operation.Equals("Muted",StringComparison.OrdinalIgnoreCase))
            status.Foreground=(Brush)Application.Current.FindResource("Subtle");
        channel.Inlines.Add(status);
    }
    protected override void OnClosed(EventArgs e){hideTimer.Stop();mediaTimer.Stop();base.OnClosed(e);}
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern int SetWindowLong(IntPtr hwnd,int index,int value);
}
