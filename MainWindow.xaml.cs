using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
namespace AudioDial;

public partial class MainWindow : Window
{
    readonly AudioEngine audio; readonly MidiInput midi=new(); readonly AppCatalog catalog=new();
    readonly ForegroundTracker foreground=new(); MixerOverlay? overlay;
    readonly MediaSession mediaSession=new();
    readonly SemaphoreSlim mediaGate=new(1,1);
    MixerSetup Setup=>config;
    List<string> EffectiveFaderTargets=>Setup.FaderTargets;
    readonly MixerConfig config=MixerConfig.Load(); readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly bool diagnostic;
    TrayIcon? tray;
    bool exiting;
    readonly MidiInbox midiInbox=new();
    readonly DispatcherTimer midiTimer=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(16)};
    long lastContinuous;
    long lastAudioRefresh;
    long nextMidiRetry;
    uint displayedFocusPid;
    long previousMidiCount;
    long lastMidiSample=Stopwatch.GetTimestamp();
    double midiRate;
    readonly List<Card> cards=[]; readonly double[] positions=new double[8];
    readonly double?[] encoderObserved=new double?[8];
    readonly bool[] encoderPending=new bool[8];
    readonly Dictionary<(int Status,int Number),int> sent=new();
    bool syncing,testingLights; string? learning; string? lastMidi,activeMode,outputError;
    bool? diagnosticNativeXTouch;
    Action<int>? diagnosticAction;
    bool NativeXTouch=>diagnosticNativeXTouch??XTouchProtocol.IsXTouchMini(midi.DeviceName);
    Action? RefreshMappingMenu;
    bool faderMuted;
    static int ColumnsForWidth(double width)=>width>=1160?8:width>=680?4:2;
    void Surface_SizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(Cards==null)return;
        Cards.Columns=ColumnsForWidth(e.NewSize.Width);
    }
    public MainWindow(bool diagnostic=false,bool testTray=false)
    {
        this.diagnostic=diagnostic;
        audio=new AudioEngine(config.SelectedOutputId);
        InitializeComponent();
        var workArea=SystemParameters.WorkArea;
        Width=Math.Max(MinWidth,Math.Min(Width,workArea.Width-24));
        Height=Math.Max(MinHeight,Math.Min(Height,workArea.Height-24));
        catalog.Find(audio.Sessions);
        for(int i=0;i<8;i++){var card=new Card(i);cards.Add(card);Cards.Children.Add(card.Root);BuildCard(card);}
        activeMode=config.ControllerMode is "MC" or "Standard"?config.ControllerMode:null;
        HardwareB.MouseRightButtonUp+=(_,e)=>{OpenPicker(HardwareB,8);e.Handled=true;};
        BuildActions();midi.Message+=OnMidi;ConnectPreferred();RefreshView();
        RefreshStartupButton();
        RefreshDialStepButton();
        foreground.Changed+=()=>Dispatcher.InvokeAsync(()=>{
            if(!exiting&&(Setup.Groups.Any(g=>g.Contains("FOCUS"))||EffectiveFaderTargets.Contains("FOCUS")))
                RefreshView();
        });
        midiTimer.Tick+=(_,_)=>{foreach(var packet in midiInbox.Drain())HandleMidi(packet.Message,packet.RelativeDelta);};midiTimer.Start();
        timer.Tick+=(_,_)=>{
            foreground.Poll();
            if(!diagnostic&&(midi.DeviceName==null||midi.OutputName==null)&&Environment.TickCount64>=nextMidiRetry){
                nextMidiRetry=Environment.TickCount64+3000;
                if(midi.DeviceName==null)ConnectPreferred();
                else ConnectLights(midi.DeviceName);
            }
            long now=Stopwatch.GetTimestamp(),count=midiInbox.Received;
            midiRate=(count-previousMidiCount)/Math.Max(0.001,Stopwatch.GetElapsedTime(lastMidiSample,now).TotalSeconds);
            previousMidiCount=count;lastMidiSample=now;UpdateMidiMonitor();
            if(lastContinuous!=0&&Stopwatch.GetElapsedTime(lastContinuous)<TimeSpan.FromMilliseconds(250)
                &&Stopwatch.GetElapsedTime(lastAudioRefresh)<TimeSpan.FromSeconds(3))return;
            RefreshAudio();
        };timer.Start();
        if(!diagnostic||testTray){
            tray=new TrayIcon(ShowFromTray,ExitFromTray);
            Closing+=(_,e)=>{if(!exiting){e.Cancel=true;Hide();}};
            Application.Current.SessionEnding+=SessionEnding;
        }
        Closed+=(_,_)=>{
            if(tray!=null)Application.Current.SessionEnding-=SessionEnding;
            tray?.Dispose();timer.Stop();midiTimer.Stop();foreground.Dispose();overlay?.Close();midi.Dispose();audio.Dispose();Save();
        };
    }
    public void ShowFromTray()
    {
        if(exiting)return;
        if(!IsVisible)Show();
        RestoreIfMinimized(this);
        // An open action or dial-step editor disables its owner.
        var target=OwnedWindows.OfType<Window>().FirstOrDefault(w=>w.IsVisible)??this;
        if(target!=this)RestoreIfMinimized(target);
        if(!target.IsActive&&!target.Activate())
        {
            // MIDI input doesn't always grant foreground activation. Raise the
            // window for this request only, then restore its normal stacking.
            bool wasTopmost=target.Topmost;
            try{target.Topmost=true;target.Activate();}
            finally{target.Topmost=wasTopmost;}
        }
        if(target.IsActive&&!target.IsKeyboardFocusWithin)target.Focus();
    }
    static void RestoreIfMinimized(Window window)
    {
        const int SW_RESTORE=9;
        if(window.WindowState==WindowState.Minimized)
            ShowWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle,SW_RESTORE);
    }
    internal void ExitFromTray()
    {
        exiting=true;Close();Application.Current.Shutdown();
    }
    void SessionEnding(object? sender,SessionEndingCancelEventArgs e)=>exiting=true;
    void Minimize_Click(object sender,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
    void Maximize_Click(object sender,RoutedEventArgs e)
    {
        if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void Close_Click(object sender,RoutedEventArgs e)=>SystemCommands.CloseWindow(this);
    void Window_StateChanged(object? sender,EventArgs e)
    {
        if(MaximizeButton==null)return;
        bool maximized=WindowState==WindowState.Maximized;
        MaximizeButton.Content=maximized?"\uE923":"\uE922";
        MaximizeButton.ToolTip=maximized?"Restore":"Maximize";
    }
    static SolidColorBrush Brush(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    static TextBlock Label(string text,double size=13,string color="#F1F1F1")=>new(){Text=text,FontSize=size,Foreground=Brush(color),TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
    static TextBlock Glyph(string glyph,double size=15)=>new(){Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    static StackPanel Row()=>new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    static StackPanel DeviceLabel(string glyph,string name)
    {
        var row=Row();row.ToolTip=name;row.Children.Add(Glyph(glyph));var text=Label("  "+name+"  ▾");text.MaxWidth=180;row.Children.Add(text);return row;
    }
    static FrameworkElement GearIcon()
    {
        var points=new List<Point>();
        for(int tooth=0;tooth<6;tooth++)foreach(var (offset,radius) in new[]{(-24,5.5),(-13,7.5),(13,7.5),(24,5.5)}){
            double angle=(tooth*60+offset-90)*Math.PI/180;
            points.Add(new Point(9+radius*Math.Cos(angle),9+radius*Math.Sin(angle)));
        }
        var outline=new StreamGeometry();
        using(var context=outline.Open()){
            context.BeginFigure(points[0],false,true);
            context.PolyLineTo(points.Skip(1).ToList(),true,false);
        }
        outline.Freeze();
        var icon=new Grid{Width=18,Height=18};
        icon.Children.Add(new System.Windows.Shapes.Path{Data=outline,Stroke=Brush("#B5B5B5"),StrokeThickness=1.4,StrokeLineJoin=PenLineJoin.Round});
        icon.Children.Add(new System.Windows.Shapes.Ellipse{Width=5,Height=5,Stroke=Brush("#B5B5B5"),StrokeThickness=1.4});
        return icon;
    }
    static FrameworkElement AppIcon(AppChoice choice)
    {
        FrameworkElement icon;
        if(choice.Icon!=null)icon=new Image{Source=choice.Icon,Width=17,Height=17,Stretch=Stretch.Uniform};
        else
        {
            string data=choice.Key switch{
                "MASTER"=>"M 2,7 L 6,7 11,3 11,17 6,13 2,13 Z M 14,7 Q 18,10 14,13 M 16,4 Q 23,10 16,16",
                "FOCUS"=>"M 2,4 L 18,4 18,16 2,16 Z M 2,8 L 18,8 M 6,12 L 10,12",
                _ when choice.Key.StartsWith("INPUT:")=>"M 7,6 Q 7,2 10,2 Q 13,2 13,6 L 13,10 Q 13,14 10,14 Q 7,14 7,10 Z M 4,9 Q 4,16 10,16 Q 16,16 16,9 M 10,16 L 10,19 M 6,19 L 14,19",
                _=>"M 2,4 L 18,4 18,16 2,16 Z M 2,8 L 18,8"};
            icon=new System.Windows.Shapes.Path{Data=Geometry.Parse(data),Stroke=Brush("#FFB363"),StrokeThickness=1.7,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,
                Stretch=Stretch.Uniform,Width=17,Height=17};
        }
        return new Border{Width=24,Height=24,CornerRadius=new CornerRadius(6),Background=Brush("#373737"),
            Margin=new Thickness(0,0,7,0),Child=icon,VerticalAlignment=VerticalAlignment.Center};
    }
    void BuildCard(Card c)
    {
        c.Body.Children.Clear();
        var top=new Grid();top.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});top.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var title=new StackPanel();title.Children.Add(Label($"DIAL {c.Index+1:00}",11,"#FF8A24"));top.Children.Add(title);
        var menu=new Button{Content=GearIcon(),ToolTip="Configure MIDI mapping",Padding=new Thickness(7,5,7,5)};Grid.SetColumn(menu,1);top.Children.Add(menu);menu.Click+=(_,_)=>MappingMenu(menu,c.Index);
        c.Body.Children.Add(top);
        c.Dial=new EncoderDial{HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,8,0,2)};
        c.Body.Children.Add(c.Dial);
        c.Tags=new StackPanel{Margin=new Thickness(0,12,0,4)};c.Body.Children.Add(c.Tags);
        var add=new Button{Content="+  Add target",HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(9,6,9,6),Margin=new Thickness(0,3,0,8)};
        add.Click+=(_,_)=>OpenPicker(add,c.Index);c.Body.Children.Add(add);
        var levels=new Grid();levels.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});levels.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        c.Level=Label("No assignments",12,"#B5B5B5");c.Level.Margin=new Thickness(0,0,5,0);levels.Children.Add(c.Level);c.Percent=Label("0%",14,"#FF8A24");Grid.SetColumn(c.Percent,1);levels.Children.Add(c.Percent);c.Controls.Children.Add(levels);
        c.Slider=new Slider{Minimum=0,Maximum=100,TickFrequency=1,IsSnapToTickEnabled=false,Margin=new Thickness(0,3,0,5)};
        c.Slider.ValueChanged+=(_,e)=>{if(syncing||Setup.Groups[c.Index].Count==0)return;encoderObserved[c.Index]=null;encoderPending[c.Index]=false;positions[c.Index]=e.NewValue;c.Dial.SetLevel(e.NewValue,true);c.Percent.Text=$"{e.NewValue:0}%";Activity.Text=audio.SetVolume(Targets(c.Index),ToScalar(e.NewValue));UpdateFeedback();ShowOverlay(c.Index,"Volume");};c.Controls.Children.Add(c.Slider);
        c.Mute=new Button{Content="Mute group",HorizontalContentAlignment=HorizontalAlignment.Center,Padding=new Thickness(8,6,8,6)};
        c.Mute.Margin=new Thickness(0,3,0,0);c.Mute.Click+=(_,_)=>{Activity.Text=audio.ToggleMute(Targets(c.Index));audio.Refresh();RefreshView();ShowOverlay(c.Index,c.IsMuted?"Muted":"Unmuted");};c.Controls.Children.Add(c.Mute);
        c.Action=new Button{Margin=new Thickness(0,0,0,0),Padding=new Thickness(5,6,5,6),ToolTip="Configure action"};
        c.Action.Click+=(_,_)=>EditAction(c.Index);c.ActionBox.Child=c.Action;
        RenderTags(c);
    }
    void RenderTags(Card c)
    {
        var choices=Setup.Groups[c.Index].Select(Choice).ToArray();
        if(c.RenderedTags.SequenceEqual(choices))return;
        c.RenderedTags=choices;
        c.Tags.Children.Clear();
        foreach(var choice in choices)
        {
            var key=choice.Key;var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.Children.Add(AppIcon(choice));var name=Label(choice.Name,12);name.TextWrapping=TextWrapping.Wrap;name.TextTrimming=TextTrimming.None;Grid.SetColumn(name,1);row.Children.Add(name);
            var remove=new TextBlock{Text="×",Foreground=Brush("#B5B5B5"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(3,0,0,0)};Grid.SetColumn(remove,2);row.Children.Add(remove);
            var tag=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(4,3,5,3),Margin=new Thickness(0,0,0,5),ToolTip="Remove "+choice.Name};
            tag.Click+=(_,_)=>{Setup.Groups[c.Index].Remove(key);Save();RenderTags(c);RefreshView();};c.Tags.Children.Add(tag);
        }
    }
    AppChoice Choice(string key)
    {
        if(key=="MASTER")return new(key,"Master output",null);
        if(key=="FOCUS")return new(key,foreground.Name==null?"Focus":"Focus - "+foreground.Name,null);
        if(key.StartsWith("INPUT:"))return new(key,"Input · "+(audio.Inputs.FirstOrDefault(x=>x.Key==key)?.Name??"Unavailable device"),null);
        var found=catalog.Lookup(key);
        if(found==null&&audio.Sessions.FirstOrDefault(s=>s.Key==key) is {} session)return new(key,session.Name,null);
        return found??new(key,key.StartsWith("APP:")?key[4..]:key,null);
    }
    void OpenPicker(FrameworkElement anchor,int index)
    {
        if(ThemedPopup.TryClose(anchor))return;
        var choices=catalog.Find(audio.Sessions);choices.Insert(0,new("MASTER","Master output",null));choices.Insert(0,Choice("FOCUS"));
        choices.AddRange(audio.Inputs.Select(input=>Choice(input.Key)));
        bool fader=index==8;
        if(fader)foreach(var key in EffectiveFaderTargets)if(!choices.Any(c=>c.Key==key))choices.Add(Choice(key));
        var popup=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true};
        var panel=new StackPanel{Width=300};var search=new TextBox{Margin=new Thickness(0,0,0,8),ToolTip="Search applications"};
        panel.Children.Add(search);var list=new StackPanel();panel.Children.Add(new ScrollViewer{Content=list,MaxHeight=280,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        void Filter(){list.Children.Clear();foreach(var item in choices.Where(x=>x.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)&&(fader||!Setup.Groups[index].Contains(x.Key)))){
            var row=Row();row.Children.Add(AppIcon(item));row.Children.Add(Label(item.Name));
            if(fader&&EffectiveFaderTargets.Contains(item.Key))row.Children.Add(Label("  ✓",12,"#FF8A24"));
            var button=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2),Padding=new Thickness(8,5,8,5)};
            button.Click+=(_,_)=>{if(fader){
                Setup.FaderTargetsConfigured=true;
                if(!Setup.FaderTargets.Remove(item.Key))Setup.FaderTargets.Add(item.Key);
                Save();RefreshView();
            }else AddTarget(index,item.Key);popup.IsOpen=false;};list.Children.Add(button);
        }if(list.Children.Count==0)list.Children.Add(Label("No matching applications",12,"#B5B5B5"));}
        search.TextChanged+=(_,_)=>Filter();Filter();
        popup.Child=new Border{Background=Brush("#282828"),BorderBrush=Brush("#3D3D3D"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(12),Child=panel};
        ThemedPopup.Show(anchor,popup);search.Focus();
    }
    void AddTarget(int index,string key)
    {
        if(!Setup.Groups[index].Contains(key))Setup.Groups[index].Add(key);
        Save();RenderTags(cards[index]);RefreshView();Activity.Text=$"Channel {index+1} now includes {Choice(key).Name}";
    }
    string[] Resolve(IEnumerable<string> keys)=>keys.SelectMany(key=>key=="FOCUS"?
        FocusRouting.Resolve(foreground.ProcessId,foreground.Key,audio.Sessions):new[]{key}).Distinct().ToArray();
    string[] Targets(int index)=>Resolve(Setup.Groups[index]);
    string[] LiveTargets(List<string> assignments)
    {
        if(assignments.Contains("FOCUS")){
            foreground.Poll();
            // A MIDI event can arrive before the queued foreground update.
            // Rebase the relative encoder on the new app before applying a tick.
            if(displayedFocusPid!=foreground.ProcessId)RefreshAudio();
        }
        var targets=Resolve(assignments);
        if(TargetLevels(targets).Count!=0)return targets;
        if(assignments.Count!=0&&Stopwatch.GetElapsedTime(lastAudioRefresh)>=TimeSpan.FromMilliseconds(250)){
            RefreshAudio();
            targets=Resolve(assignments);
            if(TargetLevels(targets).Count!=0)return targets;
        }
        Activity.Text=assignments.Count==0?"No targets assigned.":"Waiting for audio.";
        return [];
    }
    void ShowOverlay(int index,string operation)
    {
        if(diagnostic)return;
        var names=Setup.Groups[index].Select(key=>Choice(key).Name).Distinct();
        string name=string.Join(", ",names);if(string.IsNullOrWhiteSpace(name))name="No applications assigned";
        overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;overlay.Display(index,name,positions[index],cards[index].IsMuted,operation);
    }
    void RefreshAudio(bool reopen=false)
    {
        if(reopen)audio.RefreshOutputs();else audio.Refresh();
        lastAudioRefresh=Stopwatch.GetTimestamp();
        // Pick up labels and icons for assigned apps that started after AudioDial.
        if(reopen||audio.Sessions.Any(s=>catalog.Lookup(s.Key)==null&&
            (Setup.Groups.Any(g=>g.Contains(s.Key))||EffectiveFaderTargets.Contains(s.Key))))
            catalog.Find(audio.Sessions);
        RefreshView();
    }
    void RefreshView()
    {
        foreground.Poll();
        bool focusChanged=displayedFocusPid!=foreground.ProcessId;
        displayedFocusPid=foreground.ProcessId;
        AudioStatus.Text=audio.Status;
        OutputButton.Content=DeviceLabel("\uE7F5",audio.Outputs.FirstOrDefault(x=>x.Id==audio.SelectedOutputId)?.Name??"No output device");
        MidiButton.Content=DeviceLabel("\uE8D6",midi.DeviceName??"MIDI disconnected");
        ModeButton.Content=DeviceLabel("\uE713",config.ControllerMode=="Auto"?$"Auto · {activeMode??"waiting"}":activeMode=="MC"?"Mackie Control":"Standard MIDI");
        syncing=true;
        try{foreach(var c in cards){
            RenderTags(c);
            var targets=Targets(c.Index);
            var levels=TargetLevels(targets).Select(s=>ToPosition(s.Volume)).ToList();
            bool any=levels.Count>0;double observed=any?levels.Average():0;double position=observed;
            int index=c.Index;
            if(!any||(focusChanged&&Setup.Groups[index].Contains("FOCUS")))encoderObserved[index]=null;
            // Keep fractional detents across Windows' quantized endpoint readbacks.
            if(any&&encoderObserved[index] is double previous)
            {
                bool keep=encoderPending[index]?Math.Abs(observed-positions[index])<=2.5:Math.Abs(observed-previous)<0.01;
                if(keep)position=positions[index];else encoderObserved[index]=null;
            }
            if(encoderObserved[index]!=null)encoderObserved[index]=observed;
            encoderPending[index]=false;
            positions[index]=position;c.Slider.Value=position;c.Slider.IsEnabled=any;c.Dial.SetLevel(position,any);
            c.Percent.Text=any?$"{position:0}%":"—";
            c.Level.Text=Setup.Groups[c.Index].Count==0?"No assignments":any?$"{levels.Count} audio controls":"Waiting for audio";
            bool muted=any&&TargetLevels(targets).All(s=>s.Muted);
            c.IsMuted=muted;SetMuteVisual(c,muted,any);
        }
        var faderTargets=Resolve(EffectiveFaderTargets);
        var faderLevels=TargetLevels(faderTargets).Select(s=>ToPosition(s.Volume)).ToList();
        double faderLevel=faderLevels.Count>0?faderLevels.Average():0;FaderSlider.Value=faderLevel;FaderSlider.IsEnabled=faderLevels.Count>0;
        FaderLabel.Text=EffectiveFaderTargets.Count==0?"Unassigned":string.Join(", ",EffectiveFaderTargets.Select(k=>Choice(k).Name));
        FaderPercent.Text=faderLevels.Count>0?$"{faderLevel:0}%":"—";
        faderMuted=faderLevels.Count>0&&TargetLevels(faderTargets).All(s=>s.Muted);
        HardwareB.Content=faderMuted?"B · Unmute fader":"B · Mute fader";
        HardwareB.Background=Brush(faderMuted||faderLevels.Count==0?"#343434":"#4A2C14");
        HardwareB.BorderBrush=Brush(faderMuted||faderLevels.Count==0?"#888888":"#E3791D");
        }finally{syncing=false;}
        UpdateFeedback();UpdateMidiMonitor();
    }
    List<(float Volume,bool Muted)> TargetLevels(string[] targets)
    {
        var levels=audio.Sessions.Where(s=>targets.Contains(s.Key)).Select(s=>(s.Volume,s.Muted)).ToList();
        levels.AddRange(audio.Inputs.Where(s=>targets.Contains(s.Key)).Select(s=>(s.Volume,s.Muted)));
        if(targets.Contains("MASTER")&&audio.MasterAvailable)levels.Add((audio.MasterVolume,audio.MasterMuted));
        return levels;
    }
    static float ToScalar(double percent)=>VolumeCurve.ToScalar(percent);
    static double ToPosition(float scalar)=>VolumeCurve.ToPosition(scalar);
    void SetMuteVisual(Card c,bool muted,bool available)
    {
        var row=Row();var icon=Glyph(muted?"\uE74F":"\uE767",12);if(muted)icon.Foreground=Brush("#B5B5B5");row.Children.Add(icon);row.Children.Add(Label(muted?"  Unmute":"  Mute",12,muted?"#B5B5B5":"#F1F1F1"));
        c.Mute.Content=row;c.Mute.Background=Brush(!available?"#282828":muted?"#343434":"#4A2C14");
        c.Mute.BorderBrush=Brush(!available?"#3D3D3D":muted?"#888888":"#E3791D");c.Mute.IsEnabled=available;
    }
    void Refresh_Click(object sender,RoutedEventArgs e){RefreshAudio(true);Activity.Text="Audio devices and sessions refreshed.";}
    void OverlaySettings_Click(object sender,RoutedEventArgs e)
    {
        DevicePopup((FrameworkElement)sender,new[]{"TopLeft","TopRight","BottomLeft","BottomRight"}.Select(c=>
            (System.Text.RegularExpressions.Regex.Replace(c,"([a-z])([A-Z])","$1 $2"),"\uE81C",config.OverlayPosition==c,(Action)(()=>{config.OverlayPosition=c;Save();}))));
    }
    void RefreshDialStepButton()
    {
        DialStepButton.Content="Dial step · "+config.EncoderStepDb.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture)+" dB";
        DialStepButton.ToolTip="Set the volume change per Mackie Control encoder tick.";
    }
    void DialStep_Click(object sender,RoutedEventArgs e)
    {
        var window=new DialStepWindow(config.EncoderStepDb){Owner=this};
        if(window.ShowDialog()!=true)return;
        config.EncoderStepDb=window.StepDb;Save();RefreshDialStepButton();
    }
    void RefreshStartupButton()
    {
        try{
            bool enabled=StartupRegistration.Enabled();
            StartupButton.Content="Startup · "+(enabled?"On":"Off");
            StartupButton.ToolTip=enabled?"AudioDial is registered to run at Windows sign-in.":"Run AudioDial when you sign in to Windows.";
            StartupButton.Background=Brush(enabled?"#4A2C14":"#282828");
        }catch(Exception ex){StartupButton.Content="Startup";StartupButton.ToolTip=ex.Message;}
    }
    void Startup_Click(object sender,RoutedEventArgs e)
    {
        try{
            bool enable=!StartupRegistration.Enabled();
            StartupRegistration.SetEnabled(enable);RefreshStartupButton();
            Activity.Text=enable?"AudioDial will run when you sign in to Windows.":"AudioDial startup registration removed.";
        }catch(Exception ex){Activity.Text="Could not update Windows startup: "+ex.Message;}
    }
    void HardwareA_Click(object sender,RoutedEventArgs e)=>ShowFromTray();
    void HardwareB_Click(object sender,RoutedEventArgs e)
    {
        if(EffectiveFaderTargets.Count==0)OpenPicker(HardwareB,8);else ToggleFaderMute();
    }
    void ToggleFaderMute()
    {
        if(EffectiveFaderTargets.Count==0){Activity.Text="Assign a fader target first.";return;}
        var targets=LiveTargets(EffectiveFaderTargets);
        if(targets.Length==0)return;
        var result=audio.ToggleMuteDetailed(targets);Activity.Text=result.Message;
        audio.Refresh();RefreshView();
        if(result.Muted.HasValue)ShowFaderOverlay(FaderSlider.Value,result.Muted.Value?"Muted":"Unmuted");
    }
    void Fader_Click(object sender,RoutedEventArgs e)=>OpenPicker(FaderAssign,8);
    void Fader_ValueChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(syncing||!IsInitialized||EffectiveFaderTargets.Count==0)return;
        FaderPercent.Text=$"{e.NewValue:0}%";
        Activity.Text=audio.SetVolume(Resolve(EffectiveFaderTargets),ToScalar(e.NewValue));ShowFaderOverlay(e.NewValue);
    }
    void ShowFaderOverlay(double value,string operation="Volume")
    {
        if(diagnostic)return;
        var names=EffectiveFaderTargets.Select(k=>Choice(k).Name);
        overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;overlay.DisplayFader(string.Join(", ",names),value,faderMuted,operation);
    }
    void ApplyFader(double value)
    {
        var targets=LiveTargets(EffectiveFaderTargets);
        if(targets.Length==0)return;
        value=Math.Clamp(value,0,100);Activity.Text=audio.SetVolume(targets,ToScalar(value));
        syncing=true;try{FaderSlider.Value=value;FaderPercent.Text=$"{value:0}%";}finally{syncing=false;}
        ShowFaderOverlay(value);
    }
    void Output_Click(object sender,RoutedEventArgs e)
    {
        DevicePopup(OutputButton,audio.Outputs.Select(o=>(o.Name,"\uE7F5",o.Id==audio.SelectedOutputId,(Action)(()=>{audio.SelectOutput(o.Id);config.SelectedOutputId=o.Id;Save();RefreshView();}))));
    }
    void DevicePopup(FrameworkElement anchor,IEnumerable<(string Name,string Glyph,bool Selected,Action Choose)> devices)
    {
        if(ThemedPopup.TryClose(anchor))return;
        var popup=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true};
        var list=new StackPanel{MinWidth=250};foreach(var d in devices){
            var row=Row();row.Children.Add(Glyph(d.Glyph));row.Children.Add(Label("  "+d.Name+(d.Selected?"  ✓":"")));
            var button=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2)};
            button.Click+=(_,_)=>{popup.IsOpen=false;d.Choose();};list.Children.Add(button);
        }
        if(list.Children.Count==0)list.Children.Add(Label("No devices found",12,"#B5B5B5"));
        popup.Child=new Border{Background=Brush("#282828"),BorderBrush=Brush("#3D3D3D"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(10),Child=list};ThemedPopup.Show(anchor,popup);
    }
    void ConnectPreferred()
    {
        var devices=midi.Devices();var selected=devices.FirstOrDefault(d=>d.Name==config.MidiDeviceName)??devices.FirstOrDefault(d=>d.Name.Contains("X-TOUCH",StringComparison.OrdinalIgnoreCase));
        if(selected!=null)Connect(selected);
    }
    void Connect(MidiDevice device)
    {
        try{
            midi.Open(device.Id);config.MidiDeviceName=device.Name;sent.Clear();outputError=null;
            ConnectLights(device.Name);
            Save();Activity.Text="Connected to "+device.Name;
        }catch(Exception ex){Activity.Text=ex.Message;}
        RefreshView();
    }
    void ConnectLights(string inputName)
    {
        var outputs=midi.Outputs();
        var output=outputs.FirstOrDefault(x=>x.Name==config.MidiOutputName)
            ??outputs.FirstOrDefault(x=>x.Name==inputName)
            ??outputs.FirstOrDefault(x=>x.Name.Contains("X-TOUCH",StringComparison.OrdinalIgnoreCase));
        if(output==null){outputError="Choose a MIDI output for lights.";return;}
        OpenOutput(output);
        if(activeMode!=null)SendModeToDevice(activeMode);
    }
    void OpenOutput(MidiDevice device)
    {
        try{midi.OpenOutput(device.Id);config.MidiOutputName=device.Name;outputError=null;sent.Clear();}
        catch(Exception ex){outputError=ex.Message;Activity.Text=ex.Message;}
    }
    void SendModeToDevice(string mode)
    {
        if(midi.OutputName==null)return;
        try{midi.Send(0xBA,127,mode=="MC"?1:0);sent.Clear();}catch(Exception ex){outputError=ex.Message;}
    }
    void MidiSettings_Click(object sender,RoutedEventArgs e)
    {
        var options=midi.Devices().Select(d=>(d.Name,"\uE8D6",d.Name==midi.DeviceName,(Action)(()=>Connect(d)))).ToList();
        options.Add(("Reset MIDI mappings","\uE72C",false,()=>{Setup.Mappings.Clear();learning=null;Save();Activity.Text="Standard X-Touch Mini mappings restored.";}));
        options.Add(("Choose MIDI output","\uE7F5",false,ChooseMidiOutput));
        options.Add(("Test controller lights","\uE706",false,()=>_ = TestLights()));
        DevicePopup(MidiButton,options);
    }
    void ChooseMidiOutput()
    {
        DevicePopup(MidiButton,midi.Outputs().Select(d=>(d.Name,"\uE7F5",d.Name==midi.OutputName,(Action)(()=>{OpenOutput(d);if(activeMode!=null)SendModeToDevice(activeMode);Save();RefreshView();}))));
    }
    void Mode_Click(object sender,RoutedEventArgs e)
    {
        DevicePopup(ModeButton,new[]{"Auto","Standard","MC"}.Select(mode=>(mode=="MC"?"Mackie Control (MC)":mode=="Standard"?"Standard MIDI":"Auto detect","\uE713",config.ControllerMode==mode,(Action)(()=>{
            config.ControllerMode=mode;activeMode=mode=="Auto"?null:mode;sent.Clear();
            if(activeMode!=null)SendModeToDevice(activeMode);
            Save();RefreshView();Activity.Text=mode=="Auto"?"Move a control to detect the mode.":"Selected "+mode+" mode.";
        }))));
    }
    void MappingMenu(FrameworkElement anchor,int index)
    {
        if(ThemedPopup.TryClose(anchor))return;
        var popup=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true};
        var panel=new StackPanel{Width=255};
        void RenderMenu()
        {
            panel.Children.Clear();
            panel.Children.Add(Label($"DIAL {index+1:00} · MIDI MAPPING",11,"#FF8A24"));
            panel.Children.Add(new TextBlock{Text="Teach AudioDial which controller messages to use. The X-Touch defaults work without learning.",
                TextWrapping=TextWrapping.Wrap,Foreground=Brush("#B5B5B5"),FontSize=11,Margin=new Thickness(0,4,0,5)});
            foreach(var (kind,label,glyph) in new[]{("turn","Adjust volume","\uE7AD"),("push","Assign focused app","\uE7C9"),("mute","Toggle mute","\uE767")}){
                var key=kind+":"+index;bool waiting=learning==key;bool custom=Setup.Mappings.TryGetValue(key,out var signature);
                var row=Row();row.Children.Add(Glyph(glyph,14));
                var text=new StackPanel{Margin=new Thickness(9,0,0,0)};text.Children.Add(Label(label,13));
                text.Children.Add(Label(waiting?(kind=="turn"?"Waiting for a turn…":"Waiting for a press…"):custom?"Custom · "+DescribeSignature(signature!):"Default mapping",11,waiting||custom?"#FF8A24":"#B5B5B5"));row.Children.Add(text);
                var button=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,3,0,0)};
                if(waiting||custom){button.Background=Brush("#4A2C14");button.BorderBrush=Brush("#E3791D");}
                button.Click+=(_,_)=>{BeginLearn(key);RenderMenu();};panel.Children.Add(button);
            }
            if(learning!=null&&learning.EndsWith(":"+index)){
                var cancel=new Button{Content="Cancel learning",Margin=new Thickness(0,5,0,0),Padding=new Thickness(8,5,8,5)};
                cancel.Click+=(_,_)=>{learning=null;Activity.Text="MIDI learning cancelled.";RenderMenu();};panel.Children.Add(cancel);
            }
            var reset=new Button{Content="Restore dial defaults",Margin=new Thickness(0,5,0,0),Padding=new Thickness(8,5,8,5)};
            reset.Click+=(_,_)=>{foreach(var kind in new[]{"turn","push","mute"})Setup.Mappings.Remove(kind+":"+index);learning=null;Save();Activity.Text=$"Dial {index+1} MIDI defaults restored.";RenderMenu();};
            panel.Children.Add(reset);
        }
        RefreshMappingMenu=RenderMenu;RenderMenu();
        popup.Closed+=(_,_)=>{RefreshMappingMenu=null;if(learning=="turn:"+index||learning=="push:"+index||learning=="mute:"+index)learning=null;};
        popup.Child=new Border{Background=Brush("#282828"),BorderBrush=Brush("#3D3D3D"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(10),Child=panel};
        ThemedPopup.Show(anchor,popup);
    }
    static string DescribeSignature(string signature)
    {
        var parts=signature.Split(':');if(parts.Length!=3||!int.TryParse(parts[1],out int channel))return signature;
        string kind=parts[0] switch{"B0"=>"CC","90"=>"Note",_=>parts[0]};
        return $"{kind} {parts[2]} · ch {channel+1}";
    }
    void BeginLearn(string key){learning=key;Activity.Text="Move or press the MIDI control to assign it. Press Escape to cancel.";PreviewKeyDown-=CancelLearn;PreviewKeyDown+=CancelLearn;}
    void CancelLearn(object sender,System.Windows.Input.KeyEventArgs e){if(e.Key==System.Windows.Input.Key.Escape){learning=null;Activity.Text="MIDI learning cancelled.";}}
    void OnMidi(MidiMessage message)=>midiInbox.Add(message);
    static string Signature(MidiMessage m)=>$"{m.Kind:X2}:{m.Channel}:{m.Number}";
    void UpdateMidiMonitor()
    {
        MidiMonitor.Text=$"MIDI input: {lastMidi??"waiting for a message"}  ·  {midiRate:0} msg/s  ·  LED output: {midi.OutputName??"not connected"}"
            +(outputError==null?"":"  ·  "+outputError);
    }
    void SendLight((int Status,int Number,int Value) message)
    {
        var key=(message.Status,message.Number);
        if(sent.TryGetValue(key,out var value)&&value==message.Value)return;
        midi.Send(message.Status,message.Number,message.Value);sent[key]=message.Value;
    }
    void UpdateFeedback()
    {
        if(diagnostic||testingLights||activeMode==null||midi.OutputName==null||outputError!=null)return;
        try{
            for(int i=0;i<8;i++){
                SendLight(XTouchProtocol.Ring(activeMode,i,positions[i],cards[i].Slider.IsEnabled));
                SendLight(XTouchProtocol.Button(activeMode,false,i,cards[i].IsMuted));
                SendLight(XTouchProtocol.Button(activeMode,true,i,Setup.Actions[i].IsConfigured));
            }
            if(activeMode=="MC"){
                SendLight((0x90,84,127));
                SendLight((0x90,85,faderMuted?127:0));
            }
        }catch(Exception ex){outputError=ex.Message;UpdateMidiMonitor();}
    }
    async Task TestLights()
    {
        if(activeMode==null||midi.OutputName==null){Activity.Text="Select Standard MIDI or Mackie Control and connect a MIDI output first.";return;}
        testingLights=true;
        try{
            for(int i=0;i<8;i++){
                var ring=XTouchProtocol.Ring(activeMode,i,100,true);midi.Send(ring.Status,ring.Number,ring.Value);
                foreach(bool action in new[]{false,true}){var button=XTouchProtocol.Button(activeMode,action,i,true);midi.Send(button.Status,button.Number,button.Value);}
            }
            Activity.Text="Sending a light test to "+midi.OutputName;
            await Task.Delay(1500);
        }catch(Exception ex){outputError=ex.Message;Activity.Text=ex.Message;}
        finally{testingLights=false;sent.Clear();UpdateFeedback();UpdateMidiMonitor();}
    }
    void HandleMidi(MidiMessage m,int? relativeDelta=null)
    {
        bool press=m.Kind==0x90&&m.Value>0;bool cc=m.Kind==0xB0;
        lastMidi=$"{(cc?"CC":m.Kind==0xE0?"Pitch bend":m.Kind==0xC0?"Program change":"Note")} {m.Number}, channel {m.Channel+1}, value {m.Value}";
        if(config.ControllerMode=="Auto"){
            var detected=XTouchProtocol.Detect(m);
            if(detected!=null&&detected!=activeMode){activeMode=detected;sent.Clear();RefreshView();}
        }
        UpdateMidiMonitor();
        if(learning!=null){if(learning.StartsWith("turn:")?!cc:!press)return;
            MidiMapping.Learn(Setup.Mappings,learning,m);Activity.Text=$"Learned {learning} from {lastMidi}";learning=null;Save();RefreshMappingMenu?.Invoke();return;}
        // X-Touch Mini action buttons already have a fixed physical order. Older
        // learned mappings can point at a different button and must not override it.
        if(NativeXTouch&&XTouchProtocol.NativeActionIndex(activeMode,m) is int nativeAction)
        {
            RunAction(nativeAction);return;
        }
        if(activeMode=="MC"&&press&&m.Channel==0&&m.Number is 84 or 85&&!Setup.Mappings.Values.Contains(MidiMapping.Signature(m))){if(m.Number==84)ShowFromTray();else ToggleFaderMute();return;}
        if(activeMode=="MC"&&m.Kind==0xE0&&m.Channel==8){lastContinuous=Stopwatch.GetTimestamp();ApplyFader(XTouchProtocol.FaderPercent(m.Number|(m.Value<<7)));return;}
        if(activeMode=="Standard"&&cc&&m.Channel==10&&m.Number is 9 or 10&&!Setup.Mappings.Values.Contains(Signature(m))){
            lastContinuous=Stopwatch.GetTimestamp();ApplyFader(m.Value*100.0/127);return;
        }
        if(!press&&!cc)return;
        for(int i=0;i<8;i++){
            if(cc&&Matches("turn",i,m)){
                var targets=LiveTargets(Setup.Groups[i]);
                if(targets.Length==0)return;
                lastContinuous=Stopwatch.GetTimestamp();
                double position=activeMode=="MC"?VolumeCurve.StepEncoder(positions[i],relativeDelta??XTouchProtocol.RelativeDelta(m.Value),config.EncoderStepDb):m.Value/127.0*100;
                if(activeMode=="MC"){encoderObserved[i]??=positions[i];encoderPending[i]=true;}
                else{encoderObserved[i]=null;encoderPending[i]=false;}
                positions[i]=position;Activity.Text=audio.SetVolume(targets,ToScalar(position));
                syncing=true;try{cards[i].Slider.Value=position;cards[i].Dial.SetLevel(position,true);cards[i].Percent.Text=$"{position:0}%";}finally{syncing=false;}
                UpdateFeedback();ShowOverlay(i,"Volume");return;
            }
            if(press&&Matches("push",i,m)){AssignForeground(i);return;}
            if(press&&Matches("mute",i,m)){
                var targets=LiveTargets(Setup.Groups[i]);
                if(targets.Length==0)return;
                Activity.Text=audio.ToggleMute(targets);RefreshAudio();ShowOverlay(i,cards[i].IsMuted?"Muted":"Unmuted");return;
            }
            if(press&&!NativeXTouch&&Matches("action",i,m)){RunAction(i);return;}
        }
        Activity.Text="MIDI received · "+lastMidi;
    }
    bool Matches(string kind,int i,MidiMessage m)
    {
        return MidiMapping.Matches(Setup.Mappings,activeMode,kind,i,m);
    }
    void AssignForeground(int index)
    {
        try{GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);if(pid==Environment.ProcessId){Activity.Text="Focus an application before pressing the encoder.";return;}
            using var p=Process.GetProcessById((int)pid);AddTarget(index,"APP:"+p.ProcessName.ToUpperInvariant());}
        catch{Activity.Text="Could not identify the focused application.";}
    }
    void BuildActions()
    {
        for(int i=0;i<cards.Count;i++){
            var a=Setup.Actions[i];var label=Label($"A{i+1:00}  ·  {a.Label}",12,a.IsConfigured?"#FF8A24":"#B5B5B5");
            label.TextAlignment=TextAlignment.Center;cards[i].Action.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            cards[i].Action.Content=label;cards[i].Action.ToolTip="Configure "+a.Label;
        }
    }
    void EditAction(int index)
    {
        var editingSetup=Setup;
        var editor=new ActionWindow(index,editingSetup.Actions[index],BeginLearn,()=>catalog.FindLaunchable(audio.Sessions),
            XTouchProtocol.IsXTouchMini(midi.DeviceName??config.MidiDeviceName)){Owner=this};
        if(editor.ShowDialog()==true){editingSetup.Actions[index]=editor.Result;Save();BuildActions();UpdateFeedback();}
        learning=null;
    }
    void RunAction(int index)
    {
        if(diagnostic){diagnosticAction?.Invoke(index);return;}
        var a=Setup.Actions[index];if(!a.IsConfigured){Activity.Text="This action is not configured.";return;}
        if(a.Kind=="Media"&&a.MediaAction is "Play/Pause" or "Next track" or "Previous track" or "Stop")
        { _=RunPlaybackAction(index,a.MediaAction);return; }
        try{
            if(a.Kind=="Media")MediaKeys.Send(a.MediaAction);
            else ActionLauncher.Launch(a);
            Activity.Text="Started "+a.Label;
            if(!diagnostic){overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;overlay.DisplayAction(index,a.Label);}
        }
        catch(Exception ex){
            Activity.Text="Action failed · "+ex.Message;
            if(!diagnostic){overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;overlay.DisplayActionFailure(index,a.Label,ex.Message);}
        }
    }
    async Task RunPlaybackAction(int index,string action)
    {
        await mediaGate.WaitAsync();
        try
        {
            MediaResult result;
            try{result=await mediaSession.Execute(action);}catch{result=new(false,null);}
            if(!result.Sent)
            {
                MediaKeys.Send(action);
                await Task.Delay(300);
                try{result=new(true,await mediaSession.ReadCurrent());}catch{}
            }
            overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;
            if(result.Snapshot is {} snapshot)
            {
                Activity.Text=snapshot.State+" · "+snapshot.Title;
                overlay.DisplayMedia(index,snapshot);
            }
            else
            {
                Activity.Text="Media command sent · playback information unavailable";
                overlay.DisplayMediaUnavailable(index);
            }
        }
        catch(Exception ex)
        {
            Activity.Text="Media action failed · "+ex.Message;
            overlay??=new MixerOverlay();overlay.Corner=config.OverlayPosition;overlay.DisplayActionFailure(index,action,ex.Message);
        }
        finally{mediaGate.Release();}
    }
    public string CheckInterface()
    {
        var before=Setup.Groups[0].ToList();
        try{
            AddTarget(0,"MASTER");AddTarget(0,"APP:DIAGNOSTIC");AddTarget(0,"FOCUS");
            var focusTest=FocusRouting.Resolve(42,"PID:42",new AudioSession[]{
                new("APP:GAME","Game",42,"Output",0.5f,false),new("APP:LAUNCHER","Launcher",17,"Output",0.5f,false)});
            if(!focusTest.SequenceEqual(new[]{"APP:GAME"})||FocusRouting.Resolve(42,"PID:42",[]).Single()!="PID:42")
                throw new InvalidOperationException("Foreground audio session routing failed.");
            if(cards.Count!=8||Setup.Groups[0].Count<3||cards[0].Tags.Children.Count<3)throw new InvalidOperationException("Channel tags failed to render.");
            cards[0].Slider.ApplyTemplate();
            if(cards[0].Slider.Template.FindName("PART_Track",cards[0].Slider)==null)throw new InvalidOperationException("Slider template missing.");
            SetMuteVisual(cards[0],true,true);SetMuteVisual(cards[0],false,true);
            if(cards.Any(c=>c.Action==null))throw new InvalidOperationException("Action controls failed.");
            if(ColumnsForWidth(1200)!=8||ColumnsForWidth(900)!=4||ColumnsForWidth(600)!=2)
                throw new InvalidOperationException("Responsive layout thresholds failed.");
            if(XTouchProtocol.FaderPercent(0)!=0||XTouchProtocol.FaderPercent(16256)!=100||XTouchProtocol.FaderPercent(16383)!=100)
                throw new InvalidOperationException("Fader endpoint conversion failed.");
            foreach(double position in new[]{10d,50d,90d})
            {
                double ratio=ToScalar(VolumeCurve.StepEncoder(position,1,config.EncoderStepDb))/ToScalar(position);
                if(Math.Abs(20*Math.Log10(ratio)-config.EncoderStepDb)>0.001||
                   Math.Abs(ToPosition(ToScalar(position))-position)>0.001)
                    throw new InvalidOperationException("Logarithmic encoder step failed.");
                float endpointDb=VolumeCurve.EndpointDb(ToScalar(position),-96,0);
                if(Math.Abs(VolumeCurve.EndpointScalar(endpointDb,-96,0)-ToScalar(position))>0.0001)
                    throw new InvalidOperationException("Endpoint decibel conversion failed.");
            }
            foreach(double step in new[]{0.01,0.125,0.35,1,6})
            {
                var saved=new MixerConfig{EncoderStepDb=step};
                var restored=System.Text.Json.JsonSerializer.Deserialize<MixerConfig>(System.Text.Json.JsonSerializer.Serialize(saved));
                double ratio=ToScalar(VolumeCurve.StepEncoder(50,1,step))/ToScalar(50);
                if(restored?.EncoderStepDb!=step||Math.Abs(20*Math.Log10(ratio)-step)>0.001)
                    throw new InvalidOperationException("Custom dial step failed validation.");
            }
            if(VolumeCurve.ValidEncoderStep(double.NaN)||VolumeCurve.ValidEncoderStep(0)||VolumeCurve.ValidEncoderStep(7))
                throw new InvalidOperationException("Invalid dial steps were accepted.");
            if(VolumeCurve.StepEncoder(100,1,config.EncoderStepDb)!=100||VolumeCurve.StepEncoder(0,-1,config.EncoderStepDb)!=0||ToScalar(0)!=0)
                throw new InvalidOperationException("Encoder endpoints failed.");
            {
                var old=new MixerConfig{LegacyLayerB=new MixerSetup{FaderTargets=["INPUT:TEST"]}};
                old.Groups[0].Add("MASTER");old.LegacyLayerB!.Groups[0].Add("APP:OTHER");
                old.LegacyLayerB.Groups[1].Add("APP:TEST");
                old.MigrateLegacySetup();
                if(old.LegacyLayerB!=null||old.Groups[0].Single()!="MASTER"||old.Groups[1].Single()!="APP:TEST"||old.FaderTargets.Single()!="INPUT:TEST")
                    throw new InvalidOperationException("Single-setup settings migration failed.");
            }
            var inboxTest=new MidiInbox();
            for(int i=0;i<10000;i++)inboxTest.Add(new(0xE0,8,i%128,127));
            inboxTest.Add(new(0x90,0,84,127));
            for(int i=0;i<100;i++)inboxTest.Add(new(0xB0,0,16,1));
            inboxTest.Add(new(0x90,0,84,0));
            var batch=inboxTest.Drain();
            if(batch.Count!=4||batch[0].Message.Kind!=0xE0||batch[1].Message.Value!=127||batch[2].RelativeDelta!=100||batch[3].Message.Value!=0)
                throw new InvalidOperationException("Continuous MIDI coalescing or button ordering failed.");
            {
                var mappings=new Dictionary<string,string>(Setup.Mappings);var mode=activeMode;
                try{
                    BeginLearn("turn:0");HandleMidi(new(0x90,0,32,127));
                    if(learning!="turn:0")throw new InvalidOperationException("Turn learning accepted a button.");
                    HandleMidi(new(0xB0,0,16,1));
                    if(learning!=null||Setup.Mappings.GetValueOrDefault("turn:0")!="B0:0:16")
                        throw new InvalidOperationException("Turn learning failed.");
                    BeginLearn("mute:0");HandleMidi(new(0x90,0,89,127));
                    if(learning!=null||Setup.Mappings.GetValueOrDefault("mute:0")!="90:0:89")
                        throw new InvalidOperationException("Button learning failed.");
                }finally{Setup.Mappings=mappings;learning=null;activeMode=mode;RefreshView();}
            }
            if(Grid.GetRow(cards[0].ActionBox)!=1||cards[0].ActionBox.Child!=cards[0].Action)
                throw new InvalidOperationException("Action button is not in its own box.");
            {
                var mode=activeMode;var mappings=Setup.Mappings;var fired=new List<int>();
                try{
                    activeMode="MC";diagnosticNativeXTouch=true;diagnosticAction=fired.Add;
                    Setup.Mappings=new(){["action:4"]="90:0:91"};
                    foreach(int note in XTouchProtocol.McAction){HandleMidi(new(0x90,0,note,127));HandleMidi(new(0x90,0,note,0));}
                    if(!fired.SequenceEqual(Enumerable.Range(0,8)))
                        throw new InvalidOperationException("Native action presses did not reach their corresponding actions exactly once.");
                    fired.Clear();activeMode="Standard";
                    for(int i=0;i<8;i++){HandleMidi(new(0x90,10,16+i,127));HandleMidi(new(0x90,10,16+i,0));}
                    if(!fired.SequenceEqual(Enumerable.Range(0,8)))
                        throw new InvalidOperationException("Standard MIDI action presses did not reach their corresponding actions exactly once.");
                }finally{activeMode=mode;Setup.Mappings=mappings;diagnosticNativeXTouch=null;diagnosticAction=null;}
            }
            var savedMode=activeMode;var savedFader=Setup.FaderTargets.ToList();bool configured=Setup.FaderTargetsConfigured;
            try{
                Setup.FaderTargets.Clear();Setup.FaderTargetsConfigured=true;activeMode="MC";
                Hide();HandleMidi(new(0x90,0,84,127));if(!IsVisible)throw new InvalidOperationException("MC A did not restore the window.");
                HandleMidi(new(0x90,0,84,0));if(!IsVisible)throw new InvalidOperationException("Button release hid the window.");
                HandleMidi(new(0x90,0,85,127));if(!Activity.Text.Contains("Assign a fader target"))throw new InvalidOperationException("MC B did not reach fader mute.");
            }finally{Setup.FaderTargets.AddRange(savedFader);Setup.FaderTargetsConfigured=configured;activeMode=savedMode;RefreshView();}
            if(XTouchProtocol.Detect(new(0xE0,8,0,127))!="MC"||XTouchProtocol.RelativeDelta(65)!=-1||!MediaKeys.Keys.ContainsKey("Play/Pause"))
                throw new InvalidOperationException("Controller or media mappings failed validation.");
            var editor=new ActionWindow(0,new(){Kind="PowerShellInline",Command="Start-Process mmsys.cpl"},_=>{},()=>[new("APP:TEST","Test application",null,"test.exe")]){Left=-10000,Top=-10000,ShowActivated=false};
            editor.Show();editor.UpdateLayout();editor.CheckPickerToggle();editor.CheckInlineEditor();editor.CheckEditorScrollbarSpacing();editor.Close();
            var preview=new MixerOverlay(true);preview.Display(0,"Test application",50,true,"Muted");
            preview.DisplayMedia(0,new("Test track","Test artist","Paused",TimeSpan.FromSeconds(30),TimeSpan.FromMinutes(3),false,DateTimeOffset.UtcNow));
            preview.CheckMediaDisplay();preview.Close();
            return $"UI loaded. {cards.Count} channels, picker toggle, segmented dials, fader endpoints, overlay, simulated MC A/B and all native action buttons checked. MIDI burst test combined {inboxTest.Combined} of {inboxTest.Received} messages into {batch.Count} ordered packets. {audio.Inputs.Count} input devices. MIDI input {midi.DeviceName??"disconnected"}, output {midi.OutputName??"disconnected"}, {audio.Status}.";
        }finally{Setup.Groups[0]=before;RenderTags(cards[0]);}
    }
    public void SaveDiagnosticPreview(string path)
    {
        if(!diagnostic)throw new InvalidOperationException("Preview requires diagnostic mode.");
        syncing=true;
        try{
            var examples=new[]{"MASTER","FOCUS","APP:DISCORD"};
            Setup.Groups[0]=examples.ToList();RenderTags(cards[0]);
            for(int i=0;i<cards.Count;i++){
                double level=new double[]{100,75,52,30,15,0,86,42}[i];
                cards[i].Dial.SetLevel(level,true);cards[i].Slider.Value=level;cards[i].Percent.Text=$"{level:0}%";
            }
            UpdateLayout();
            var visual=(FrameworkElement)Content;
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var stream=System.IO.File.Create(path);encoder.Save(stream);
        }finally{syncing=false;}
    }
    void Save(){if(diagnostic)return;try{config.Save();}catch(Exception ex){Activity.Text="Settings could not be saved · "+ex.Message;}}
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    sealed class Card
    {
        public int Index{get;} public Grid Root{get;} public StackPanel Body{get;}=new();public StackPanel Controls{get;}=new();
        public Border ActionBox{get;}
        public AppChoice[] RenderedTags=[];
        public StackPanel Tags=null!;public Slider Slider=null!;public TextBlock Level=null!,Percent=null!;public Button Mute=null!,Action=null!;public bool IsMuted;public EncoderDial Dial=null!;
        public Card(int index)
        {
            Index=index;Root=new Grid{Margin=new Thickness(3)};
            Root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
            Root.RowDefinitions.Add(new(){Height=GridLength.Auto});
            var dialContent=new DockPanel();DockPanel.SetDock(Controls,Dock.Bottom);dialContent.Children.Add(Controls);dialContent.Children.Add(Body);
            Root.Children.Add(new Border{Background=Brush("#1B1B1B"),BorderBrush=Brush("#3D3D3D"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(8),Child=dialContent});
            ActionBox=new Border{Background=Brush("#1B1B1B"),BorderBrush=Brush("#3D3D3D"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(4),Margin=new Thickness(0,5,0,0)};
            Grid.SetRow(ActionBox,1);Root.Children.Add(ActionBox);
        }
    }
}
