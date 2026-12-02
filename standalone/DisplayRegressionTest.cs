using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Runtime.InteropServices;
namespace WzdCaptions;
public static class DisplayRegressionTest {
    public static void Run(){
        var app=new Application();
        var records=Enumerable.Range(0,45).Select(i=>JsonSerializer.SerializeToElement(new{text="原文"+i+new string('长',250),translations=new{zh="译文"+i+new string('译',250)}})).ToArray();
        using var empty=JsonDocument.Parse("{}");
        var last3=MainWindow.ComposeCaption("source",records,empty.RootElement,3);if(!last3.Original.Contains("原文42")||last3.Original.Contains("原文41"))throw new Exception("Recent sentence selection failed");
        var all=MainWindow.ComposeCaption("source",records,empty.RootElement,0);if(!all.Original.Contains("原文0")||!all.Original.Contains("原文44")||all.Original.Length<10000)throw new Exception("Unlimited display truncated data");
        var style=new CaptionStyle{Width=2400,Sentences=0,MaxLines=8,FixedHeight=0};var overlay=new CaptionOverlay(style);overlay.Update(new[]{("test",all.Original,all.Translated)},false);
        var h=new WindowInteropHelper(overlay).EnsureHandle();if(IsWindowVisible(h))throw new Exception("Unexpected visible test window");
        if(overlay.Width!=Math.Clamp(2400,260,Math.Max(260,SystemParameters.VirtualScreenWidth)))throw new Exception("Window width still has old 1800px cap");
        style.Left=350;style.Top=250;overlay.Apply();if(overlay.Left!=350||overlay.Top!=250||style.Top!=250)throw new Exception("Saved coordinates changed during Apply");
        style.Left=420;style.Top=310;overlay.Apply();overlay.Update(new[]{("test","new text","新译文")},false);if(overlay.Left!=420||overlay.Top!=310)throw new Exception("Caption refresh moved overlay");
        var panel=(StackPanel)((ScrollViewer)((Border)overlay.Content).Child).Content;
        var pointer=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};panel.Children[0].RaiseEvent(pointer);
        if(!pointer.Handled)throw new Exception("Overlay drag handler did not intercept caption input before ScrollViewer");
        style.Locked=true;var locked=new MouseButtonEventArgs(Mouse.PrimaryDevice,0,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};panel.Children[0].RaiseEvent(locked);if(locked.Handled)throw new Exception("Locked overlay accepted dragging");
        if(!CaptionOverlay.IsScrollControl(new ScrollBar()))throw new Exception("Scrollbar incorrectly treated as drag surface");
        overlay.Close();Console.WriteLine("PASS unlimited captions, screen-sized width, saved/reset position, preview drag event routing, lock and scrollbar exclusion. No visible window or physical drag test.");
    }
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
}
