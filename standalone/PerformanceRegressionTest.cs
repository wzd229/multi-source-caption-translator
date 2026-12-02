using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
namespace WzdCaptions;
public sealed partial class MainWindow {
    internal async Task VerifyPerformanceUi(){
        ui.PanelOriginalSize=14;ui.PanelTranslationSize=17;var ident="perf-fixture";ui.Modes[ident]="隐藏";ui.Styles[ident]=new CaptionStyle{OriginalFont="Segoe UI",OriginalSize=18,OriginalColor="#FFFFAA00",TranslationFont="Microsoft YaHei UI",TranslationSize=32,TranslationColor="#FF88CCFF"};
        var row=JsonSerializer.SerializeToElement(new{id=ident,name="fixture source",paused=false,queue=0,translation_queue=0,dropped=0,error="",active=new{},history=new[]{new{text="original fixture",translations=new{zh="translated fixture"},time=1700000000,latency_ms=100}}});
        var tile=new Tile(this,ident);tiles[ident]=tile;tasks.Children.Add(tile.Container);tile.Update(row,null);var assigned=tile.TextAssignments;
        var watch=Stopwatch.StartNew();for(var i=0;i<500;i++)tile.Update(row,null);watch.Stop();if(tile.TextAssignments!=assigned)throw new Exception("Unchanged task data reset text/layout");
        var blocks=VisualDescendants(tile.Container).OfType<TextBlock>().ToArray();var source=blocks.First(x=>x.Text=="original fixture");var translated=blocks.First(x=>x.Text=="translated fixture");
        if(source.FontSize!=14||translated.FontSize!=17||((SolidColorBrush)source.Foreground).Color!=Color.FromRgb(255,170,0)||((SolidColorBrush)translated.Foreground).Color!=Color.FromRgb(136,204,255))throw new Exception("Main task text did not apply independent styles");
        windowsSession.MarkCurrent(ident);ready=true;captionPageActive=false;runtimeChecked=DateTime.UtcNow;lastGpuQuery=DateTime.UtcNow;
        await Poll();if(tile.TextAssignments!=assigned)throw new Exception("Inactive caption page still updated task text");
        captionPageActive=true;await Poll();if(tile.TextAssignments<=assigned)throw new Exception("Returning to caption page did not apply new status");ready=false;
        var sample="{\"id\":\"json-fixture\",\"name\":\""+new string('x',350)+"\",\"active\":{},\"history\":[]}";var payload="["+string.Join(",",Enumerable.Repeat(sample,25000))+"]";
        var ticks=0;var maxGap=0.0;var previous=Stopwatch.GetTimestamp();var timer=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(5)};timer.Tick+=(_,_)=>{var now=Stopwatch.GetTimestamp();maxGap=Math.Max(maxGap,(now-previous)*1000.0/Stopwatch.Frequency);previous=now;ticks++;};timer.Start();var parser=Stopwatch.StartNew();var parsed=await ParseTaskSnapshotsAsync(payload);parser.Stop();timer.Stop();
        if(parsed.Length!=25000||ticks==0)throw new Exception("Large status parsing blocked the UI dispatcher");
        Console.WriteLine($"PASS 500 unchanged task updates: {watch.Elapsed.TotalMilliseconds:F1}ms and zero text assignments; inactive page defers task layout; independent main text styles; {parsed.Length} synthetic task snapshots parsed off dispatcher in {parser.Elapsed.TotalMilliseconds:F1}ms with {ticks} input ticks (max gap {maxGap:F1}ms). No visible windows opened.");
    }
    static IEnumerable<DependencyObject> VisualDescendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var descendant in VisualDescendants(child))yield return descendant;}}
}
public static class PerformanceRegressionTest {
    sealed class Handler:HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken){
            var path=request.RequestUri!.AbsolutePath;string body;
            if(path=="/tasks")body="""[{"id":"perf-fixture","name":"fixture source","paused":false,"queue":2,"translation_queue":0,"dropped":0,"error":"","active":{},"history":[{"text":"original fixture","translations":{"zh":"translated fixture"},"time":1700000000,"latency_ms":100}]}]""";
            else if(path.StartsWith("/history/"))body="""{"rows":[{"text":"original fixture","translations":{"zh":"translated fixture"},"time":1700000000}],"cursor":42,"size":42,"more":false}""";
            else if(path=="/browser/status")body="""{"state":"connected"}""";
            else body="[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")});
        }
    }
    public static void Run(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Exception? error=null;var main=new MainWindow(new HttpClient(new Handler()){BaseAddress=new Uri("http://127.0.0.1:18766")});
        app.Dispatcher.BeginInvoke(new Action(async()=>{try{await main.VerifyPerformanceUi();}catch(Exception e){error=e;}finally{main.Close();app.Shutdown();}}));app.Run();if(error!=null)throw error;
    }
}
