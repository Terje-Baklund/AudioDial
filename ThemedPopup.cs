using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AudioDial;

// Keep the anchor clickable while the popup is open. WPF's automatic
// mouse capture otherwise closes it before the anchor's Click can toggle it.
public static class ThemedPopup
{
    static readonly Dictionary<FrameworkElement,Popup> open=[];
    public static bool TryClose(FrameworkElement anchor)
    {
        if(!open.Remove(anchor,out var popup))return false;
        popup.IsOpen=false;
        return true;
    }
    internal static bool IsOpenFor(FrameworkElement anchor)=>open.TryGetValue(anchor,out var popup)&&popup.IsOpen;
    public static void Show(FrameworkElement anchor,Popup popup)
    {
        popup.StaysOpen=true;
        var owner=Window.GetWindow(anchor);
        void Input(object sender,PreProcessInputEventArgs e)
        {
            var input=e.StagingItem.Input;
            if(input is KeyEventArgs key&&key.RoutedEvent==Keyboard.PreviewKeyDownEvent&&key.Key==Key.Escape)
                popup.IsOpen=false;
            else if(input is MouseButtonEventArgs mouse&&mouse.RoutedEvent==Mouse.PreviewMouseDownEvent
                &&!anchor.IsMouseOver&&popup.Child?.IsMouseOver!=true)
                popup.IsOpen=false;
        }
        void Deactivated(object? sender,EventArgs e)=>popup.IsOpen=false;
        void Closed(object? sender,EventArgs e)
        {
            InputManager.Current.PreProcessInput-=Input;
            if(owner!=null){owner.Deactivated-=Deactivated;owner.Closed-=Deactivated;}
            popup.Closed-=Closed;
            if(open.TryGetValue(anchor,out var current)&&current==popup)open.Remove(anchor);
        }
        open[anchor]=popup;
        popup.Closed+=Closed;
        InputManager.Current.PreProcessInput+=Input;
        if(owner!=null){owner.Deactivated+=Deactivated;owner.Closed+=Deactivated;}
        popup.IsOpen=true;
    }
}
