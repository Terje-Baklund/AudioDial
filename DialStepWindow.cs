using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AudioDial;

public sealed class DialStepWindow : Window
{
    public double StepDb {get;private set;}
    public DialStepWindow(double current)
    {
        StepDb=current;Title="Dial sensitivity";Width=380;SizeToContent=SizeToContent.Height;
        ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=(Brush)Application.Current.FindResource("Bg");
        Icon=(ImageSource)Application.Current.FindResource("AudioDialIcon");
        SourceInitialized+=(_,_)=>WindowAppearance.DarkCaption(this);
        var panel=new StackPanel{Margin=new Thickness(20)};
        panel.Children.Add(new TextBlock{Text="Dial step size",FontSize=22,Margin=new Thickness(0,0,0,8)});
        panel.Children.Add(new TextBlock{Text="Decibels per tick in Mackie Control mode.",TextWrapping=TextWrapping.Wrap});
        var value=new TextBox{Text=current.ToString("0.###",CultureInfo.CurrentCulture),Margin=new Thickness(0,10,0,8)};
        panel.Children.Add(value);
        var presets=new WrapPanel();
        foreach(double step in new[]{0.125,0.25,0.5,1,2})
        {
            var button=new Button{Content=step.ToString("0.###",CultureInfo.CurrentCulture)+" dB",Margin=new Thickness(0,0,5,5)};
            button.Click+=(_,_)=>value.Text=step.ToString("0.###",CultureInfo.CurrentCulture);presets.Children.Add(button);
        }
        panel.Children.Add(presets);
        var error=new TextBlock{Foreground=Brushes.OrangeRed,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};panel.Children.Add(error);
        var footer=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var cancel=new Button{Content="Cancel",IsCancel=true,Margin=new Thickness(0,0,6,0)};footer.Children.Add(cancel);
        var save=new Button{Content="Save",IsDefault=true};footer.Children.Add(save);panel.Children.Add(footer);
        save.Click+=(_,_)=>{
            string input=value.Text.Trim();
            bool parsed=double.TryParse(input,NumberStyles.Float,CultureInfo.CurrentCulture,out double step)||
                double.TryParse(input,NumberStyles.Float,CultureInfo.InvariantCulture,out step);
            if(!parsed||!VolumeCurve.ValidEncoderStep(step)){error.Text="Enter a value from 0.01 to 6 dB.";error.Visibility=Visibility.Visible;return;}
            StepDb=step;DialogResult=true;
        };
        Content=panel;
    }
}
