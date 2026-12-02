using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace WzdCaptions;

public sealed partial class MainWindow {
    // Test-only constructor: no visible window or installed service is started.
    internal MainWindow(HttpClient historyClient):this(){http.Dispose();http=historyClient;}
    internal async Task VerifyHistoryPerformance(HistoryMockHandler handler){
        ready=true;historyText.Resources.MergedDictionaries.Add(Theme.Create());historyText.Measure(new Size(700,360));historyText.Arrange(new Rect(0,0,700,360));historyText.UpdateLayout();
        historyListLoading=true;ApplyHistorySessions(handler.Sessions());historyTask.SelectedItem=historyChoices.First(x=>x.Id=="a");historyListLoading=false;
        await LoadHistory();historyText.UpdateLayout();
        if(!historyText.Text.Contains("source-1999")||!historyText.Text.Contains("source-0000"))throw new Exception("Full history was truncated");
        var originalText=historyText.Text;var originalBlocks=historyViews["a"].Blocks;var requests=handler.RowRequests;
        await LoadHistory();
        if(handler.RowRequests!=requests||!ReferenceEquals(originalBlocks,historyViews["a"].Blocks)||!ReferenceEquals(originalText,historyText.Text))throw new Exception("Unchanged revision still fetched, formatted or replaced history");

        var removed=0;historyText.TextChanged+=(_,e)=>removed+=e.Changes.Sum(x=>x.RemovedLength);
        handler.Add("a",2000);historyListLoading=true;ApplyHistorySessions(handler.Sessions());historyListLoading=false;
        await LoadHistory();historyText.UpdateLayout();
        if(removed!=0||!historyText.Text.Contains("source-2000"))throw new Exception("Incremental record replaced the old document");
        if(historyText.Text.IndexOf("source-2000",StringComparison.Ordinal)>historyText.Text.IndexOf("source-1999",StringComparison.Ordinal))throw new Exception("New records lost newest-first ordering");

        historySearch.Text="source-0010";FilterHistory();await Task.Delay(250);
        if(!historyText.Text.Contains("译文-0010")||!historyText.Text.Contains("extra paragraph-0010")||historyText.Text.Contains("source-0009"))throw new Exception("Background search lost a bilingual/multiline record");
        historySearch.Clear();historyFollow=true;FilterHistory();await historyRenderTask;
        if(!historyText.Text.Contains("source-0000")||!historyText.Text.Contains("source-2000"))throw new Exception("Restoring an unfiltered document left a partial render");
        var frozen=historyText.Text;
        handler.Add("a",2001);historyListLoading=true;ApplyHistorySessions(handler.Sessions());historyListLoading=false;
        handler.HoldNextRows=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var pending=LoadHistory();await handler.WaitUntilHeld();
        historyText.Select(10,4);if(historyFollow)throw new Exception("Selection failed to pause history");handler.ReleaseRows();await pending;
        if(historyText.Text!=frozen)throw new Exception("In-flight update replaced history after the user paused");

        historyText.Select(0,0);historyFollow=true;FilterHistory();await historyRenderTask;handler.Add("a",2002);historyListLoading=true;ApplyHistorySessions(handler.Sessions());historyListLoading=false;
        handler.HoldNextRows=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);pending=LoadHistory();await handler.WaitUntilHeld();
        historyTask.SelectedItem=historyChoices.First(x=>x.Id=="b");handler.ReleaseRows();await pending;
        if(historySession!="b"||!historyText.Text.Contains("source-9000")||historyText.Text.Contains("source-2002"))throw new Exception("Late load overwrote the newly selected session");

        windowsSession.MarkCurrent("tail-test");snapshots=new[]{JsonSerializer.SerializeToElement(new{id="tail-test",history=new[]{new{time=3.0}},active=new{}})};await UpdateCaptionCaches();
        if(handler.LastTail!=3||captionCaches["tail-test"].Rows.Count!=3)throw new Exception("Caption seeding scanned history instead of requesting only its tail");
        if(historyLayoutBatches<3)throw new Exception("Large history did not yield between layout batches");
        Console.WriteLine($"History document layout batches={historyLayoutBatches}, largest single batch={largestHistoryLayoutBatchMs:F1}ms; all records retained.");
        ready=false;
    }
}

public sealed class HistoryMockHandler:HttpMessageHandler {
    readonly Dictionary<string,List<JsonElement>> records=new(){{"a",new()},{"b",new()}};
    public int RowRequests,LastTail;public TaskCompletionSource? HoldNextRows;TaskCompletionSource? held;
    public HistoryMockHandler(){for(var i=0;i<2000;i++)Add("a",i);Add("b",9000);}
    public void Add(string id,int n)=>records[id].Add(JsonSerializer.SerializeToElement(new{text=$"source-{n:D4} "+new string('長',40),translations=new{zh=$"译文-{n:D4}\n\nextra paragraph-{n:D4}"},time=1700000000.0+n}));
    public JsonElement[] Sessions()=>records.Select(x=>JsonSerializer.SerializeToElement(new{id=x.Key,name=x.Key,updated=1700000000.0+x.Value.Count,count=x.Value.Count,revision=x.Value.Count.ToString()})).ToArray();
    public Task WaitUntilHeld(){held??=new(TaskCreationOptions.RunContinuationsAsynchronously);return held.Task;}
    public void ReleaseRows(){HoldNextRows?.TrySetResult();}
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken){
        object value;var path=request.RequestUri!.AbsolutePath;
        if(path=="/history/sessions")value=Sessions();
        else if(path=="/history/storage")value=new{directory="test-only"};
        else if(path.EndsWith("/rows",StringComparison.Ordinal)){
            RowRequests++;var hold=HoldNextRows;
            if(hold!=null){held??=new(TaskCreationOptions.RunContinuationsAsynchronously);held.TrySetResult();await hold.Task;HoldNextRows=null;held=null;}
            await Task.Delay(15,cancellationToken);
            var query=request.RequestUri.Query.TrimStart('?').Split('&').Select(x=>x.Split('=',2)).ToDictionary(x=>x[0],x=>x.Length>1?x[1]:"");
            var id=path.Split('/')[2];var rows=id=="tail-test"?records["a"]:records[id];
            if(query.TryGetValue("tail",out var tail)){LastTail=int.Parse(tail);value=new{rows=rows.TakeLast(LastTail).ToArray(),cursor=rows.Count,more=false};}
            else {var after=query.TryGetValue("after",out var cursor)?int.Parse(cursor):0;var page=rows.Skip(after).Take(1000).ToArray();value=new{rows=page,cursor=after+page.Length,more=after+page.Length<rows.Count};}
        }else throw new Exception("Unexpected test request: "+path);
        var json=await Task.Run(()=>JsonSerializer.Serialize(value),cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json,System.Text.Encoding.UTF8,"application/json")};
    }
}

public static class HistoryPerformanceRegressionTest {
    public static void Run(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Exception? failure=null;var ticks=0;var maximumGap=0.0;var clock=Stopwatch.StartNew();var last=clock.Elapsed.TotalMilliseconds;
        var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(10)};timer.Tick+=(_,_)=>{var now=clock.Elapsed.TotalMilliseconds;maximumGap=Math.Max(maximumGap,now-last);last=now;ticks++;};
        app.Dispatcher.BeginInvoke(new Action(async()=>{MainWindow? window=null;try{var handler=new HistoryMockHandler();var http=new HttpClient(handler){BaseAddress=new Uri("http://127.0.0.1:18766")};window=new MainWindow(http);last=clock.Elapsed.TotalMilliseconds;timer.Start();await window.VerifyHistoryPerformance(handler);Console.WriteLine($"PASS full history, unchanged-revision no-op, incremental document insert, paired background search, in-flight pause/selection safety and tail-only caption seed. Hidden dispatcher ticks={ticks}, largest gap={maximumGap:F1}ms (synthetic fixture, not a visible-window drag measurement).");}catch(Exception e){failure=e;}finally{timer.Stop();window?.Close();app.Shutdown();}}));
        app.Run();if(failure!=null)throw new Exception("History UI regression failed",failure);
    }
}
