using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.IO;
namespace WzdCaptions;

public sealed partial class MainWindow {
    internal async Task VerifyFixedSystemAudio(FixedSystemAudioMockHandler handler,string? folder){
        if(fixedSystemAudioCard==null||fixedSystemAudioCard.Visibility!=Visibility.Visible||DockPanel.GetDock(fixedSystemAudioCard)!=Dock.Top)throw new Exception("All-audio entry is not permanently pinned on the main page");
        if(handler.Creates!=0||handler.Captures!=0)throw new Exception("System capture started without a user action");
        var buttons=FixedAudioDescendants(fixedSystemAudioCard).OfType<Button>().Select(x=>x.Content?.ToString()).ToArray();
        if(!buttons.Contains("开始收音")||!buttons.Contains("关闭")||buttons.Any(x=>x?.Contains("删除")==true||x?.Contains("移除")==true))throw new Exception("Pinned entry has a delete operation or missing start/close controls");
        ready=true;runtimeChecked=DateTime.UtcNow;lastGpuQuery=DateTime.UtcNow;ui.Modes[FixedSystemAudioMockHandler.Ident]="隐藏";
        var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixedSystemCaptureForTest=async(_,id)=>{if(id!=FixedSystemAudioMockHandler.Ident)throw new Exception("System task identity changed");handler.Captures++;await gate.Task;handler.Connected=true;};
        var starting=StartFixedSystemAudio();await Task.Yield();await StartFixedSystemAudio();
        if(handler.Creates!=1||handler.Captures!=1)throw new Exception("Concurrent start duplicated the permanent capture");
        gate.SetResult();await starting;
        if(!FixedSystemRunning||tiles.ContainsKey(FixedSystemAudioMockHandler.Ident)||fixedSystemOriginal.Text!="System audio fixture"||fixedSystemTranslation.Text!="系统声音测试译文")throw new Exception("Pinned task was duplicated or its bilingual preview was not updated");
        await StartFixedSystemAudio();if(handler.Creates!=1||handler.Captures!=1)throw new Exception("Already-running start created another capture");
        var before=handler.HistoryCount;await CloseFixedSystemAudio();
        if(FixedSystemRunning||handler.Deletes!=0||handler.HistoryCount!=before||fixedSystemAudioCard.Visibility!=Visibility.Visible||fixedSystemOriginal.Visibility!=Visibility.Collapsed)throw new Exception("Closing system audio removed the entry/history or left capture active");
        fixedSystemCaptureForTest=(_,id)=>{handler.Captures++;handler.Connected=true;return Task.CompletedTask;};await StartFixedSystemAudio();
        if(fixedSystemId!=FixedSystemAudioMockHandler.Ident||handler.Creates!=2||handler.Captures!=2||handler.HistoryCount!=before)throw new Exception("Restart did not reuse the same system history task");
        await CloseFixedSystemAudio();if(handler.Deletes!=0)throw new Exception("System source close issued a task deletion");
        if(folder!=null){Directory.CreateDirectory(folder);var element=(FrameworkElement)Content;element.Measure(new Size(1100,760));element.Arrange(new Rect(0,0,1100,760));element.UpdateLayout();var bitmap=new RenderTargetBitmap(1100,760,96,96,PixelFormats.Pbgra32);bitmap.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(folder,"全部音频固定入口.png"));encoder.Save(file);}
        ready=false;
    }
    internal async Task VerifyRestoredFixedSystemAudio(FixedSystemAudioMockHandler handler){
        ready=true;runtimeChecked=DateTime.UtcNow;lastGpuQuery=DateTime.UtcNow;var captures=handler.Captures;var creates=handler.Creates;await Poll();
        if(fixedSystemAudioCard==null||fixedSystemAudioCard.Visibility!=Visibility.Visible||FixedSystemRunning||handler.Captures!=captures||handler.Creates!=creates||tiles.ContainsKey(FixedSystemAudioMockHandler.Ident))throw new Exception("Restoring the system task auto-captured, duplicated or removed its fixed entry");
        ready=false;
    }
    static IEnumerable<DependencyObject> FixedAudioDescendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var item in FixedAudioDescendants(child))yield return item;}}
}

public sealed class FixedSystemAudioMockHandler:HttpMessageHandler {
    public const string Ident="eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
    public bool Created,Connected,Stopped;public int Creates,Captures,Deletes;public int HistoryCount=>Created?1:0;
    public FixedSystemAudioMockHandler? Shared;
    FixedSystemAudioMockHandler State=>Shared??this;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        var state=State;object value;var path=request.RequestUri!.AbsolutePath;
        if(path=="/tasks"&&request.Method==HttpMethod.Post){
            using var config=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            if(config.RootElement.GetProperty("source_key").GetString()!=MainWindow.FixedSystemAudioKey||config.RootElement.GetProperty("source_kind").GetString()!="system")throw new Exception("System source did not use a stable permanent identity");
            state.Creates++;state.Created=true;state.Stopped=false;value=new{id=Ident,connected=state.Connected};
        }else if(path=="/tasks"){
            var task=new{id=Ident,name="全部音频",source_key=MainWindow.FixedSystemAudioKey,source_kind="system",connected=state.Connected,stopped=state.Stopped,paused=state.Stopped,queue=0,translation_queue=0,dropped=0,error="",active=new{},history=new[]{new{text="System audio fixture",translations=new{zh="系统声音测试译文"},time=1700000000,latency_ms=100}}};
            value=state.Created?new[]{task}:Array.Empty<object>();
        }else if(path=="/tasks/"+Ident+"/control"){
            using var config=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));if(!config.RootElement.GetProperty("stop").GetBoolean())throw new Exception("System close did not stop capture");state.Connected=false;state.Stopped=true;value=new{paused=true};
        }else if(request.Method==HttpMethod.Delete){state.Deletes++;throw new Exception("Pinned task deletion is forbidden");}
        else if(path.Contains("/rows"))value=new{rows=new[]{new{text="System audio fixture",translations=new{zh="系统声音测试译文"},time=1700000000}},cursor=42,more=false};
        else if(path=="/browser/status")value=new{state="connected"};else value=Array.Empty<object>();
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(value),System.Text.Encoding.UTF8,"application/json")};
    }
}

public static class FixedSystemAudioRegressionTest {
    public static void Run(string? folder=null){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Exception? failure=null;
        app.Dispatcher.BeginInvoke(new Action(async()=>{
            MainWindow? first=null,second=null;
            try{var handler=new FixedSystemAudioMockHandler();first=new MainWindow(new HttpClient(handler){BaseAddress=new Uri("http://127.0.0.1:18766")});await first.VerifyFixedSystemAudio(handler,folder);first.Close();first=null;
                second=new MainWindow(new HttpClient(new FixedSystemAudioMockHandler{Shared=handler}){BaseAddress=new Uri("http://127.0.0.1:18766")});await second.VerifyRestoredFixedSystemAudio(handler);
                Console.WriteLine("PASS permanent main-page system-audio entry, no auto-start/delete, one capture under concurrent/repeated starts, bilingual preview, stop/hide preserves history, stable task restart and no duplicate restored card. Mock capture and HTTP only; no system sound recorded or visible window opened.");
            }catch(Exception e){failure=e;}finally{first?.Close();second?.Close();app.Shutdown();}
        }));app.Run();if(failure!=null)throw failure;
    }
}
