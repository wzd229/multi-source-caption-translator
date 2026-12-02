using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
namespace WzdCaptions;
public sealed partial class MainWindow {
    internal async Task VerifyCurrentWindowPage(string? folder){
        var oldId=new string('a',32);var currentId=new string('b',32);ui.Modes[oldId]="加入总窗";ui.Modes[currentId]="加入总窗";ready=true;runtimeChecked=DateTime.UtcNow;lastGpuQuery=DateTime.UtcNow;
        await Poll();
        if(tiles[oldId].Container.Visibility!=Visibility.Collapsed||tiles[currentId].Container.Visibility!=Visibility.Visible)throw new Exception("Restored historical cards were not separated from the current run");
        if(windowsSession.GroupIds.Count!=0||combined!=null||SavedIndependentMode(oldId)!="隐藏")throw new Exception("Saved legacy modes auto-restored a combined window");
        OpenWindowManager();
        ((FrameworkElement)Content).Measure(new Size(1100,760));((FrameworkElement)Content).Arrange(new Rect(0,0,1100,760));((FrameworkElement)Content).UpdateLayout();
        if(windowChoices.Count!=1||!windowChoices.ContainsKey(currentId)||windowSummary.Text.Contains("2 路"))throw new Exception("Window manager includes idle old tasks");
        var checks=WindowManagerDescendants(windowRows).OfType<CheckBox>().ToArray();if(checks.Length!=1||checks[0].IsChecked==true)throw new Exception("Current source was selected by default");
        windowsSession.JoinGroup(currentId);RefreshWindowManager();if(checks[0].IsChecked!=true)throw new Exception("Window manager did not reflect explicit membership");
        windowsSession.ClearGroup();RefreshWindowManager();if(checks[0].IsChecked==true||snapshots.Length!=2)throw new Exception("Clearing the combined window removed tasks or failed to clear selection");
        if(folder!=null){Directory.CreateDirectory(folder);var element=(FrameworkElement)Content;element.UpdateLayout();var bitmap=new RenderTargetBitmap(1100,760,96,96,PixelFormats.Pbgra32);bitmap.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(folder,"本次字幕窗口.png"));encoder.Save(file);}
        ready=false;
    }
    static IEnumerable<DependencyObject> WindowManagerDescendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var value in WindowManagerDescendants(child))yield return value;}}
}
public static class WindowManagerRegressionTest {
    sealed class Handler:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken){
            object value;var path=request.RequestUri!.AbsolutePath;
            object Row(string text)=>new{text,translations=new{zh="测试译文"},time=1700000000,latency_ms=100};
            object Source(char id,string name,bool connected)=>new{id=new string(id,32),name,connected,stopped=false,paused=false,queue=0,translation_queue=0,dropped=0,error="",active=new{},history=new[]{Row(name)}};
            if(path=="/tasks")value=new[]{Source('a',"之前的视频记录",false),Source('b',"本次正在收音的网页",true)};
            else if(path.Contains("/rows"))value=new{rows=new[]{Row("本次字幕")},cursor=42,more=false};
            else if(path=="/browser/status")value=new{state="connected"};else value=Array.Empty<object>();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(value),System.Text.Encoding.UTF8,"application/json")});
        }
    }
    public static void Run(string? folder=null){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Exception? failure=null;MainWindow? window=null;
        app.Dispatcher.BeginInvoke(new Action(async()=>{
            try{
                var client=new HttpClient(new Handler()){BaseAddress=new Uri("http://127.0.0.1:18766")};window=new MainWindow(client);
                var handle=new WindowInteropHelper(window).EnsureHandle();if(IsWindowVisible(handle))throw new Exception("Test opened a visible window");
                await window.VerifyCurrentWindowPage(folder);
                Console.WriteLine("PASS old task cards remain outside the current view, legacy group modes do not restore, window page lists current sources only, explicit selection and clear preserve tasks. Real hidden WPF controls; no visible window opened.");
            }catch(Exception e){failure=e;}finally{window?.Close();app.Shutdown();}
        }));
        app.Run();if(failure!=null)throw failure;
    }
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr handle);
}
