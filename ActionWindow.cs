using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
namespace AudioDial;

public sealed class ActionWindow : Window
{
    public ActionConfig Result {get;}
    readonly Func<List<AppChoice>> loadApps;
    readonly StackPanel fields=new();
    readonly StackPanel editorPanel=new();
    readonly ScrollViewer editorScroll=new();
    readonly TextBlock error=new(){Foreground=Brushes.OrangeRed,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,Margin=new Thickness(0,8,0,0)};
    readonly Button typeButton=new(){HorizontalContentAlignment=HorizontalAlignment.Left};
    List<AppChoice>? apps;
    static Brush Resource(string key)=>(Brush)Application.Current.FindResource(key);
    static readonly string[] Types=["None","Media","Application","File","PowerShell","PowerShellInline","Command"];
    public ActionWindow(int index,ActionConfig source,Action<string> learn,Func<List<AppChoice>> loadApps,bool nativeXTouch=false)
    {
        this.loadApps=loadApps;
        string kind=source.Kind=="Launch"?(source.Command.EndsWith(".ps1",StringComparison.OrdinalIgnoreCase)?"PowerShell":"Application"):source.Kind;
        if(!Types.Contains(kind))kind=string.IsNullOrWhiteSpace(source.Command)?"None":"Application";
        Result=new(){Label=source.Label,Command=source.Command,Arguments=source.Arguments,Kind=kind,MediaAction=source.MediaAction};
        Title=$"Action {index+1:00}";Width=480;MinHeight=300;MaxHeight=Math.Max(300,SystemParameters.WorkArea.Height-32);
        SizeToContent=SizeToContent.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Resource("Bg");
        Icon=(ImageSource)Application.Current.FindResource("AudioDialIcon");
        SourceInitialized+=(_,_)=>WindowAppearance.DarkCaption(this);
        var root=new DockPanel{Margin=new Thickness(20)};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        bool Accept()
        {
            try{
                if(Result.Kind!="None"&&Result.Kind!="Media")ActionLauncher.CreateStartInfo(Result);
                DialogResult=true;return true;
            }catch(Exception ex){error.Text=ex.Message;error.Visibility=Visibility.Visible;return false;}
        }
        var save=new Button{Content="Save"};save.Click+=(_,_)=>Accept();buttons.Children.Add(save);
        DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var panel=editorPanel;editorScroll.Style=(Style)Application.Current.FindResource("ActionEditorScroll");
        editorScroll.Content=panel;root.Children.Add(editorScroll);
        panel.Children.Add(new TextBlock{Text=$"ACTION BUTTON {index+1:00}",Foreground=Resource("Accent"),FontSize=12,FontWeight=FontWeights.Bold});
        panel.Children.Add(new TextBlock{Text="Configure action",FontSize=24,Margin=new Thickness(0,4,0,12)});
        AddField(panel,"Button label",Result.Label,v=>Result.Label=v);
        panel.Children.Add(Caption("Action type"));panel.Children.Add(typeButton);
        typeButton.Click+=(_,_)=>Pick(typeButton,Types.Select(t=>(TypeName(t),(ImageSource?)null)),v=>{
            string kind=Types.First(t=>TypeName(t)==v);
            if(Result.Kind==kind)return;
            Result.Kind=kind;Result.Command="";Result.Arguments="";RenderFields();
        });
        panel.Children.Add(fields);panel.Children.Add(error);
        if(nativeXTouch)
            panel.Children.Add(new TextBlock{Text=$"Runs from X-Touch button A{index+1:00} in the lower row.",Foreground=Resource("Subtle"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)});
        else{
            var midi=new Button{Content="Learn MIDI button",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,0)};
            midi.Click+=(_,_)=>{learn("action:"+index);midi.Content="Press controller key";};panel.Children.Add(midi);
        }
        Content=root;RenderFields();
    }
    static TextBlock Caption(string text)=>new(){Text=text,Foreground=Resource("Subtle"),FontSize=11,Margin=new Thickness(0,10,0,3)};
    static TextBox AddField(Panel panel,string caption,string initial,Action<string> set)
    {
        panel.Children.Add(Caption(caption));var box=new TextBox{Text=initial};
        box.TextChanged+=(_,_)=>set(box.Text);panel.Children.Add(box);return box;
    }
    static string TypeName(string kind)=>kind switch{"Media"=>"Media action","Application"=>"Run application","File"=>"Open file","PowerShell"=>"Run PowerShell script file","PowerShellInline"=>"PowerShell command or script","Command"=>"Run custom command",_=>"No action"};
    void RenderFields()
    {
        typeButton.Content=TypeName(Result.Kind)+"  ▾";fields.Children.Clear();
        if(Result.Kind=="Media")
        {
            fields.Children.Add(Caption("Media command"));var media=new Button{Content=Result.MediaAction+"  ▾",HorizontalContentAlignment=HorizontalAlignment.Left};
            media.Click+=(_,_)=>Pick(media,MediaKeys.Keys.Keys.Select(k=>(k,(ImageSource?)null)),v=>{Result.MediaAction=v;media.Content=v+"  ▾";});fields.Children.Add(media);return;
        }
        if(Result.Kind=="None")return;
        if(Result.Kind=="PowerShellInline")
        {
            fields.Children.Add(Caption("PowerShell code"));
            var code=new TextBox{Text=Result.Command,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontFamily=new FontFamily("Consolas"),
                MinHeight=130,VerticalContentAlignment=VerticalAlignment.Top};
            code.TextChanged+=(_,_)=>Result.Command=code.Text;fields.Children.Add(code);
            fields.Children.Add(new TextBlock{Text="Enter a command or multiple lines of PowerShell. No script file is needed.",
                Foreground=Resource("Subtle"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)});
            return;
        }
        if(Result.Kind=="Application")
        {
            var choose=new Button{Content="Choose installed application  ▾",HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,10,0,0)};
            fields.Children.Add(choose);
            choose.Click+=(_,_)=>{apps??=loadApps();Pick(choose,apps.Select(a=>(a.Name,a.Icon)),v=>{
                var app=apps.First(a=>a.Name==v);Result.Command=app.LaunchPath??"";Result.Arguments="";RenderFields();
            });};
        }
        string caption=Result.Kind switch{"Application"=>"Application path","File"=>"File path or path with arguments","PowerShell"=>"Script path",_=>"Command line"};
        var path=AddField(fields,caption,Result.Command,v=>Result.Command=v);
        if(Result.Kind!="Command")
        {
            var browse=new Button{Content="Browse…",HorizontalAlignment=HorizontalAlignment.Left,Padding=new Thickness(9,5,9,5),Margin=new Thickness(0,6,0,0)};
            browse.Click+=(_,_)=>{
                var dialog=new OpenFileDialog{Filter=Result.Kind=="PowerShell"?"PowerShell scripts|*.ps1|All files|*.*":Result.Kind=="Application"?"Applications|*.exe;*.lnk|All files|*.*":"All files|*.*"};
                if(dialog.ShowDialog(this)==true)path.Text=dialog.FileName;
            };fields.Children.Add(browse);
        }
        if(Result.Kind is "Application" or "File" or "PowerShell")
            AddField(fields,"Arguments (optional)",Result.Arguments,v=>Result.Arguments=v);
        if(Result.Kind=="File")fields.Children.Add(new TextBlock{Text="For programs, enter arguments here or after the file path. Put paths containing spaces in quotes when adding arguments.",Foreground=Resource("Subtle"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)});
        if(Result.Kind=="Application")fields.Children.Add(new TextBlock{Text="The application starts in its own folder when a full path is selected.",Foreground=Resource("Subtle"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)});
        if(Result.Kind=="Command")fields.Children.Add(new TextBlock{Text="Enter the complete command to run in Windows Command Prompt.",Foreground=Resource("Subtle"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,0)});
    }
    void Pick(FrameworkElement anchor,IEnumerable<(string Name,ImageSource? Icon)> items,Action<string> select)
    {
        if(ThemedPopup.TryClose(anchor))return;
        var all=items.ToList();var popup=new Popup{PlacementTarget=anchor,Placement=PlacementMode.Bottom,StaysOpen=false,AllowsTransparency=true};
        var panel=new StackPanel{Width=310};var search=new TextBox{Margin=new Thickness(0,0,0,6),ToolTip="Search"};panel.Children.Add(search);
        var list=new StackPanel();
        var scroll=new ScrollViewer{Content=list,MaxHeight=240,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var scrollStyle=new Style(typeof(ScrollBar),(Style)Application.Current.FindResource(typeof(ScrollBar)));
        scrollStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty,new Thickness(6,5,4,5)));
        scroll.Resources.Add(typeof(ScrollBar),scrollStyle);
        panel.Children.Add(scroll);
        void Filter(){list.Children.Clear();foreach(var item in all.Where(x=>x.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase))){
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            if(item.Icon!=null)row.Children.Add(new Image{Source=item.Icon,Width=18,Height=18,Margin=new Thickness(0,0,7,0)});
            row.Children.Add(new TextBlock{Text=item.Name});var b=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2)};
            b.Click+=(_,_)=>{select(item.Name);popup.IsOpen=false;};list.Children.Add(b);
        }}
        search.TextChanged+=(_,_)=>Filter();Filter();
        popup.Child=new Border{Background=Resource("Raised"),BorderBrush=Resource("BorderBrush"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(10),Child=panel};
        ThemedPopup.Show(anchor,popup);search.Focus();
    }
    internal void CheckPickerToggle()
    {
        Pick(typeButton,Types.Select(t=>(t,(ImageSource?)null)),_=>{});
        if(!ThemedPopup.IsOpenFor(typeButton))throw new InvalidOperationException("Action picker failed to open.");
        Pick(typeButton,Types.Select(t=>(t,(ImageSource?)null)),_=>{});
        if(ThemedPopup.IsOpenFor(typeButton))throw new InvalidOperationException("Action picker failed to close.");
    }
    internal void CheckInlineEditor()
    {
        if(Result.Kind!="PowerShellInline"||fields.Children.OfType<TextBox>().SingleOrDefault() is not {} code||!code.AcceptsReturn)
            throw new InvalidOperationException("Inline PowerShell editor did not load.");
        code.Text="Write-Output 'first'\r\nWrite-Output 'second'";
        if(Result.Command!=code.Text)throw new InvalidOperationException("Inline PowerShell edits were not saved to the action.");
    }
    internal void CheckEditorScrollbarSpacing()
    {
        SizeToContent=SizeToContent.Manual;Width=1100;Height=Math.Min(510,MaxHeight);
        var sample=new TextBox{Text="File path"};
        editorScroll.Content=sample;UpdateLayout();editorScroll.ApplyTemplate();UpdateLayout();
        if(editorScroll.Template.FindName("PART_VerticalScrollBar",editorScroll) is not ScrollBar bar)
            throw new InvalidOperationException("The action editor scrollbar was not found.");
        if(editorScroll.ComputedVerticalScrollBarVisibility!=Visibility.Collapsed||bar.IsVisible)
            throw new InvalidOperationException("The action editor scrollbar should be hidden when the content fits.");
        var longContent=new StackPanel();longContent.Children.Add(sample=new TextBox{Text="File path"});
        longContent.Children.Add(new Border{Height=2000});editorScroll.Content=longContent;UpdateLayout();
        if(editorScroll.ComputedVerticalScrollBarVisibility!=Visibility.Visible||!bar.IsVisible)
            throw new InvalidOperationException("The action editor scrollbar should appear when the content overflows.");
        double contentRight=sample.TranslatePoint(new Point(sample.ActualWidth,0),editorScroll).X;
        double barLeft=bar.TranslatePoint(new Point(0,0),editorScroll).X;
        if(barLeft-contentRight<12)throw new InvalidOperationException("The action editor scrollbar needs more space beside the content.");
        editorScroll.Content=null;longContent.Children.Remove(sample);editorScroll.Content=editorPanel;
    }
}
