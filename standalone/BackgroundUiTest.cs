using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace WzdCaptions;
public static class BackgroundUiTest {
    public static void Run(string folder){
        using(var hold=System.Text.Json.JsonDocument.Parse("""{"name":"test","active":{"text":"new source","translations":{}},"history":[{"text":"previous source","translations":{"zh":"上一完整句"}}]}""")){
            var caption=MainWindow.Caption(hold.RootElement);if(caption.Original!="previous source"||caption.Translated!="上一完整句")throw new Exception("Caption flicker guard failed");
        }
Directory.CreateDirectory(folder);var app=new Application();var main=new MainWindow();var real=Path.Combine(folder,"real-results.json");if(File.Exists(real)){using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(real));main.PreviewTasks(doc.RootElement.GetProperty("real_cuda_and_google").EnumerateArray().Select(x=>x.Clone()).ToArray());}Draw((FrameworkElement)main.Content,1100,760,Path.Combine(folder,"主界面预览.png"));
        var style=new CaptionStyle{Background=.12,Size=30,ClickThrough=true};var overlay=new CaptionOverlay(style);overlay.Update(new[]{("日语直播","明日の会議は九時から始まります。","明天的会议将于九点开始。")},false);
        Draw((FrameworkElement)overlay.Content,800,160,Path.Combine(folder,"独立字幕预览.png"));
        var handle=new WindowInteropHelper(overlay).EnsureHandle();overlay.Apply();
        if(IsWindowVisible(handle))throw new Exception("Background UI test unexpectedly created a visible window");
        if((GetWindowLongPtr(handle,-20).ToInt64()&0x20)==0)throw new Exception("Click-through style was not applied");
        if(overlay.WindowStyle!=WindowStyle.None||!overlay.AllowsTransparency)throw new Exception("Overlay chrome/transparency incorrect");
        overlay.Close();
        var group=new CaptionOverlay(new CaptionStyle{Background=.16,Size=27});group.Update(new[]{("日语直播","こんにちは、みなさん。","大家好。"),("英语视频","Thank you for watching.","感谢观看。")},true);Draw((FrameworkElement)group.Content,800,260,Path.Combine(folder,"总字幕预览.png"));group.Close();main.Close();
        File.WriteAllText(Path.Combine(folder,"窗口结构检查.txt"),"PASS: no visible window was shown; independent/group caption layout rendered; overlay has no title bar, supports layered transparency and WS_EX_TRANSPARENT. Preview text is a design fixture, not proof of live audio recognition.");
    }
    static void Draw(FrameworkElement element,int width,int height,string path){element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
}
