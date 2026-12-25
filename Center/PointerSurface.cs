using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Xi;

// One routed listener per surface, no per-frame hit test or HWND polling.
// Do not override native text carets, scroll bars or window sizing cursors.
internal sealed class PointerSurface : Grid
{
    static readonly InputSystemCursor hand = InputSystemCursor.Create(InputSystemCursorShape.Hand);
    static readonly InputSystemCursor arrow = InputSystemCursor.Create(InputSystemCursorShape.Arrow);
    object? previous;
    public PointerSurface()
    {
        AddHandler(PointerMovedEvent,new PointerEventHandler(Move),true);
        PointerEntered += Move;
        PointerExited += (_,_)=> { previous=null; ProtectedCursor=arrow; };
        Unloaded += (_,_)=>previous=null;
    }
    void Move(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != PointerDeviceType.Mouse || ReferenceEquals(previous,e.OriginalSource)) return;
        previous=e.OriginalSource;
        ProtectedCursor=Resolve(previous as DependencyObject) switch { 1=>hand, _=>arrow };
    }
    internal static int Resolve(DependencyObject? source)
    {
        bool clickable=false;
        for (var node=source;node!=null;node=VisualTreeHelper.GetParent(node))
        {
            if(node is Control c && !c.IsEnabled) return -1;
            if(node is TextBox or PasswordBox or RichEditBox or ScrollBar) return clickable?1:0;
            if(node is ButtonBase or NavigationViewItem or ToggleSwitch or ComboBox or ComboBoxItem or CalendarDatePicker
                or MenuFlyoutItem or ListViewItem or HyperlinkButton || node is FrameworkElement { Tag: "Xi.Action" }) clickable=true;
            if(node is PointerSurface) break;
        }
        return clickable?1:0;
    }
}
