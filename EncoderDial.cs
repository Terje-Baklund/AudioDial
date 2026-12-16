using System.Windows;
using System.Windows.Media;

namespace AudioDial;

public sealed class EncoderDial : FrameworkElement
{
    static readonly Brush Off=new SolidColorBrush(Color.FromRgb(65,65,65));
    static readonly Brush On=new SolidColorBrush(Color.FromRgb(255,138,36));
    static readonly Brush Glow=new SolidColorBrush(Color.FromRgb(255,183,99));
    static readonly Brush Face=new LinearGradientBrush(Color.FromRgb(61,61,61),Color.FromRgb(25,25,25),90);
    static readonly Pen Edge=new(new SolidColorBrush(Color.FromRgb(82,82,82)),1);
    double position;
    bool available;

    public EncoderDial()
    {
        Width=84;Height=84;IsHitTestVisible=false;
    }
    public void SetLevel(double value,bool enabled)
    {
        value=Math.Clamp(value,0,100);
        if(position==value&&available==enabled)return;
        position=value;available=enabled;InvalidateVisual();
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var center=new Point(42,42);
        int lit=available?(int)Math.Ceiling(position*13/100):0;
        for(int i=0;i<13;i++)
        {
            dc.PushTransform(new RotateTransform(-135+i*22.5,center.X,center.Y));
            dc.DrawRoundedRectangle(i<lit?On:Off,null,new Rect(39.8,2.5,4.4,7),1.4,1.4);
            dc.Pop();
        }
        dc.DrawEllipse(Face,Edge,center,27,27);
        dc.PushTransform(new RotateTransform(-135+position*2.7,center.X,center.Y));
        dc.DrawRoundedRectangle(available?Glow:Off,null,new Rect(40.5,18,3,10),1.5,1.5);
        dc.Pop();
    }
}
