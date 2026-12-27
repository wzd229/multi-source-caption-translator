using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Channels;
using Microsoft.Win32;
namespace WzdCaptions;

public sealed partial class MainWindow : Window
{
    readonly string root=AppContext.BaseDirectory;
    readonly HttpClient http=new() { BaseAddress=new Uri("http://127.0.0.1:18766"),Timeout=TimeSpan.FromMinutes(5) };
    readonly TextBlock status=new() { Text="正在启动本地识别…",FontSize=14,TextWrapping=TextWrapping.Wrap };
    readonly TextBlock translationHealth=new(){FontSize=12,LineHeight=16,MaxHeight=48,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=new SolidColorBrush(Color.FromRgb(255,195,127)),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0),Visibility=Visibility.Collapsed};
    readonly StackPanel tasks=new();
    readonly TextBlock resources=new() { FontSize=12,Foreground=Brushes.SlateGray,Margin=new Thickness(0,6,0,0) };
    readonly Dictionary<string,Tile> tiles=new();
    readonly Dictionary<string,LiveSource> live=new();
    readonly ComboBox language=new() { Width=140,Margin=new Thickness(4) };
    readonly ComboBox processes=new() { Width=400,Margin=new Thickness(4),DisplayMemberPath="Label" };
    readonly DispatcherTimer timer=new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(750) };
    readonly List<Button> sourceButtons=new();
    Process? service; bool polling,ready,closing;bool captionPageActive=true;DateTime runtimeChecked=DateTime.MinValue;double lastUiUpdateMs; string token="";
    static readonly Brush Blue=new SolidColorBrush(Color.FromRgb(234,175,204));
    static readonly Brush Ink=new SolidColorBrush(Color.FromRgb(236,242,249));
    public MainWindow()
    {
        Title="多源字幕时间轴助手";Width=1100;Height=760;MinWidth=920;MinHeight=600;FontFamily=new FontFamily("Microsoft YaHei UI");Background=new SolidColorBrush(Color.FromRgb(24,34,49));Foreground=Ink;
        var outer=new DockPanel { Margin=new Thickness(28) };
        var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);
        
        header.Children.Add(new TextBlock { Text="按音源分别显示字幕",FontSize=14,Margin=new Thickness(0,6,0,18),Foreground=Brushes.SlateGray });
        var toolbar=new WrapPanel();
        toolbar.Children.Add(ActionButton("运行内置双语测试",async()=>await SelfTest(),true));
        toolbar.Children.Add(ActionButton("导入音频 / 视频",async()=>await Import(),true));
        language.Items.Add(new SpeechLanguage("自动识别","auto"));language.Items.Add(new SpeechLanguage("日语","ja"));language.Items.Add(new SpeechLanguage("英语","en"));language.Items.Add(new SpeechLanguage("韩语","ko"));language.SelectedIndex=0;language.DisplayMemberPath="Name";toolbar.Children.Add(language);
        toolbar.Children.Add(ActionButton("打开说明",()=>{Process.Start(new ProcessStartInfo(Path.Combine(root,"使用说明.txt")){UseShellExecute=true});return Task.CompletedTask;}));
        toolbar.Children.Add(ActionButton("显示 / 隐藏总字幕窗",()=>{groupVisible=!groupVisible;SyncOverlays();return Task.CompletedTask;}));
        toolbar.Children.Add(ActionButton("总字幕窗样式",()=>{EditStyle(null);return Task.CompletedTask;}));
        header.Children.Add(toolbar);
        var browserTools=new WrapPanel { Margin=new Thickness(0,8,0,8) };
        browserTools.Children.Add(ActionButton("复制网页配对码",()=>{Clipboard.SetText(token);status.Text="配对码已复制。在浏览器扩展中粘贴一次即可。";return Task.CompletedTask;},true));
        browserTools.Children.Add(ActionButton("打开扩展文件夹",()=>{Process.Start(new ProcessStartInfo("explorer.exe",ExtensionDirectory));return Task.CompletedTask;}));
        browserTools.Children.Add(new TextBlock { Text="在原浏览器网页中开始收音，沿用会员登录。",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0),Foreground=Brushes.SlateGray });
        header.Children.Add(browserTools);
        var captureRow=new WrapPanel { Margin=new Thickness(0,12,0,0) };
        captureRow.Children.Add(processes);
        captureRow.Children.Add(ActionButton("刷新软件列表",()=>{RefreshProcesses();return Task.CompletedTask;}));
        captureRow.Children.Add(ActionButton("捕获所选软件",async()=>await CaptureSelected(),true));
        header.Children.Add(captureRow);
        header.Children.Add(new TextBlock { Text="请选择正在发声的软件。浏览器按进程捕获时可能包含多个标签页。",Margin=new Thickness(4,6,0,16),Foreground=Brushes.SlateGray,TextWrapping=TextWrapping.Wrap });
        outer.Children.Add(header);
        var footContent=new StackPanel();footContent.Children.Add(status);footContent.Children.Add(resources);
        var footer=new Border { Background=new SolidColorBrush(Color.FromRgb(32,45,63)),Padding=new Thickness(14),Margin=new Thickness(0,14,0,0),Child=footContent };DockPanel.SetDock(footer,Dock.Bottom);outer.Children.Add(footer);
        outer.Children.Add(new ScrollViewer { Content=tasks,VerticalScrollBarVisibility=ScrollBarVisibility.Auto });Content=BuildWorkspace(outer);
        foreach(var b in sourceButtons)b.IsEnabled=false;
        RefreshProcesses();
        timer.Tick+=async(_,_)=>await Poll();
        Loaded+=async(_,_)=>await StartService();
        Closed+=(_,_)=>{
            closing=true;timer.Stop();uiSaveTimer.Stop();
            try{ui.Save();}catch{}
            try{if(service is {HasExited:false }){service.Kill(true);service.WaitForExit(2000);}}catch{}
            foreach(var window in separate.Values.ToArray())try{window.Close();}catch{}
            try{combined?.Close();}catch{}
            http.Dispose();
            var cleanup=live.Values.Select(source=>Task.Run(()=>{try{source.Dispose();}catch{}})).ToArray();
            try{Task.WaitAll(cleanup,TimeSpan.FromSeconds(1));}catch{}
        };
    }
    record SpeechLanguage(string Name,string Code);
    record Proc(int Id,string Label);
    string SelectedLanguage=>(language.SelectedItem as SpeechLanguage)?.Code??"auto";
    Button ActionButton(string label,Func<Task> action,bool source=false)
    {
        var b=new Button { Content=label,Padding=new Thickness(14,9,14,9),Margin=new Thickness(4),Background=source?Blue:new SolidColorBrush(Color.FromRgb(44,59,80)),Foreground=source?new SolidColorBrush(Color.FromRgb(24,34,49)):Ink,BorderBrush=Brushes.LightSlateGray,BorderThickness=new Thickness(source?0:1) };
        b.Click+=async(_,_)=>{b.IsEnabled=false;try{await action();}catch(Exception e){status.Text="操作未完成："+e.Message;}finally{if(!closing)b.IsEnabled=!source||ready;}};
        if(source)sourceButtons.Add(b);return b;
    }
    void RefreshProcesses()
    {
        var entries=new List<Proc>();
        foreach(var p in Process.GetProcesses())try{if(p.Id!=Environment.ProcessId && p.MainWindowHandle!=IntPtr.Zero)entries.Add(new Proc(p.Id,$"{p.ProcessName} — {p.MainWindowTitle}（{p.Id}）"));}catch{}finally{p.Dispose();}
        processes.ItemsSource=entries.OrderBy(p=>p.Label).ToList();if(entries.Count>0)processes.SelectedIndex=0;
    }
    Button stopModels=null!,startModels=null!;
    bool switchingModels,startingService;
    async Task SwitchModels(bool restart)
    {
        if(switchingModels||startingService)return;
        switchingModels=true;
        try{
            if(service is null || service.HasExited){
                if(!restart){status.Text="识别服务未运行。";return;}
                ready=false;timer.Stop();await StartService();
                if(!ready)return;
            }
            if(!ready){status.Text="服务尚未就绪。";return;}
            status.Text=restart?"正在重启识别模型…":"正在停止识别和翻译，释放显存…";
            using var response=await Request(HttpMethod.Post,"/models",JsonContent.Create(new{action=restart?"restart":"stop"}));
            startModels.Content="启动模型";
            if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());
            startModels.Content=restart?"重启模型":"启动模型";
            status.Text=restart?"本地识别已启动，翻译按需加载。":"本地模型已关闭，暂停处理新语音。点击「启动模型」恢复。";
            _=QueryGpu();
        }finally{switchingModels=false;}
    }
    async Task StartService()
    {
        try {
            startingService=true;
            var config=await ReleaseSetup.LoadOrConfigureAsync(this,root);
            if(config==null){status.Text="尚未设置本地识别环境，可在“关于”中打开识别环境设置。";return;}
            Directory.CreateDirectory(config["dataDir"]);Directory.CreateDirectory(config["logDir"]);
            var psi=new ProcessStartInfo(config["python"]) { WorkingDirectory=Path.Combine(root,"service"),UseShellExecute=false,CreateNoWindow=true };
            psi.ArgumentList.Add("-B");psi.ArgumentList.Add(Path.Combine(root,"service","server.py"));psi.ArgumentList.Add("--model");psi.ArgumentList.Add(config["model"]);psi.ArgumentList.Add("--device");psi.ArgumentList.Add(config["device"]);
            if(config["cudaDlls"].Length>0){psi.Environment["PATH"]=config["cudaDlls"]+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH");psi.Environment["LCT_CUDA_DLLS"]=config["cudaDlls"];}
            psi.Environment["LCT_PORT"]="18766";psi.Environment["LCT_DATA_DIR"]=config["dataDir"];psi.Environment["LCT_LOG_DIR"]=config["logDir"];psi.Environment["PYTHONNOUSERSITE"]="1";psi.Environment["PYTHONDONTWRITEBYTECODE"]="1";
            var tokenPath=Path.Combine(config["dataDir"],"token");
            if(File.Exists(tokenPath))token=File.ReadAllText(tokenPath).Trim();
            service=Process.Start(psi)??throw new Exception("无法启动识别服务");
            for(int i=0;i<90 && !closing;i++) {
                await Task.Delay(1000);
                if(service.HasExited)throw new Exception("识别服务已退出，请查看日志文件夹："+config["logDir"]);
                if(!File.Exists(tokenPath))continue;
                token=File.ReadAllText(tokenPath).Trim();
                try { using var response=await Request(HttpMethod.Get,"/tasks?compact=1");if(response.IsSuccessStatusCode){ready=true;break;} }catch(HttpRequestException){}
            }
            if(!ready)throw new Exception("识别服务启动超时，请检查模型和识别环境后重新打开软件");
            foreach(var button in sourceButtons)button.IsEnabled=true;
            await LoadTranslation();status.Text="识别服务已就绪，首次收到语音时加载模型。";
            timer.Start();await Poll();
        }catch(Exception e){status.Text=e.Message;}
        finally{startingService=false;}
    }
    async Task<HttpResponseMessage> Request(HttpMethod method,string path,HttpContent? content=null)
    {
        using var request=new HttpRequestMessage(method,path);request.Headers.TryAddWithoutValidation("Authorization","Bearer "+token);request.Content=content;
        return await http.SendAsync(request).ConfigureAwait(false);
    }
    async Task<string> Create(string name,string lang)
    {
        using var response=await Request(HttpMethod.Post,"/tasks",JsonContent.Create(new {name,language=lang}));response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());var id=doc.RootElement.GetProperty("id").GetString()!;windowsSession.MarkCurrent(id);return id;
    }
    async Task SendFile(string id,string path)
    {
        using var stream=File.OpenRead(path);using var content=new StreamContent(stream);
        using var r=await Request(HttpMethod.Post,$"/tasks/{id}/file",content);r.EnsureSuccessStatusCode();
    }
    async Task SelfTest()
    {
        status.Text="正在识别内置英语和日语音频。这项测试不播放声音。";
        var en=await Create("内置测试 · 英语","en");var ja=await Create("内置测试 · 日语","ja");
        await Task.WhenAll(SendFile(en,Path.Combine(root,"samples","english.wav")),SendFile(ja,Path.Combine(root,"samples","japanese.wav")));
        status.Text="测试音频已送入识别，结果会分别显示在下方两个音源中。";await Poll();
    }
    async Task Import()
    {
        var dlg=new OpenFileDialog { Title="选择要识别的音频或视频",Filter="音视频|*.wav;*.mp3;*.mp4;*.m4a;*.flac;*.ogg;*.webm;*.mkv|所有文件|*.*" };
        if(dlg.ShowDialog()!=true)return;
        if(new FileInfo(dlg.FileName).Length>64*1024*1024)throw new Exception("当前文件导入上限为 64 MB");
        var id=await Create(Path.GetFileName(dlg.FileName),SelectedLanguage);await SendFile(id,dlg.FileName);await Poll();
    }
    async Task CaptureSelected()
    {
        if(processes.SelectedItem is not Proc p)throw new Exception("请先选择一个软件");
        var id=await Create(p.Label,SelectedLanguage);var source=new LiveSource();
        try{await source.Start((uint)p.Id,id,token);live[id]=source;status.Text="已开始捕获所选软件；持续说话数秒后显示字幕。";}
        catch {source.Dispose();using var r=await Request(HttpMethod.Delete,$"/tasks/{id}");throw;}
        await Poll();
    }
    internal static Task<JsonElement[]> ParseTaskSnapshotsAsync(string payload)=>Task.Run(()=>{
        using var json=JsonDocument.Parse(payload);return json.RootElement.EnumerateArray().Select(x=>x.Clone()).ToArray();
    });
    async Task<JsonElement[]> ReadTaskSnapshots(){
        using var response=await Request(HttpMethod.Get,"/tasks?compact=1").ConfigureAwait(false);response.EnsureSuccessStatusCode();
        var payload=await response.Content.ReadAsStringAsync().ConfigureAwait(false);return await ParseTaskSnapshotsAsync(payload).ConfigureAwait(false);
    }
    async Task UpdateResourceStatus(){
        if((DateTime.UtcNow-runtimeChecked).TotalSeconds<5)return;runtimeChecked=DateTime.UtcNow;
        try{
            using var response=await Request(HttpMethod.Get,"/diagnostics");if(!response.IsSuccessStatusCode)return;
            var payload=await response.Content.ReadAsStringAsync();
            var info=await Task.Run(()=>{using var document=JsonDocument.Parse(payload);var value=document.RootElement;var pid=value.GetProperty("pid").GetInt32();using var process=Process.GetProcessById(pid);return(Memory:process.WorkingSet64/1048576.0,Lag:value.GetProperty("loop_lag_ms").GetInt32());});
            resources.Text=$"识别进程内存：{info.Memory:F0} MB  {gpuMemory}  后台调度 {info.Lag} 毫秒 · 界面更新 {lastUiUpdateMs:F0} 毫秒";
            if((DateTime.UtcNow-lastGpuQuery).TotalSeconds>10)_=QueryGpu();
        }catch(Exception) when(!closing){/* Diagnostics must not interrupt subtitle updates. */}
    }
    async Task Poll()
    {
        if(polling||closing)return;polling=true;
        try{
            snapshots=await ReadTaskSnapshots();ObserveWindowSources();RefreshTranslationHealth();
            await UpdateCaptionCaches();
            if(historyPageActive&&(DateTime.UtcNow-historyChecked).TotalSeconds>3)await LoadHistorySessions();
            if(closing)return;
            await Dispatcher.Yield(DispatcherPriority.Background);
            var started=Stopwatch.StartNew();var active=new HashSet<string>();
            foreach(var task in snapshots){
                var id=task.GetProperty("id").GetString()!;active.Add(id);
                if(IsFixedSystemAudioTask(task)){
                    if(tiles.Remove(id,out var duplicate)){tasks.Children.Remove(duplicate.Container);duplicate.Close();}
                    continue;
                }
                if(!tiles.TryGetValue(id,out var tile)){tile=new Tile(this,id);tiles[id]=tile;tasks.Children.Add(tile.Container);}
                tile.Container.Visibility=windowsSession.IsCurrent(id)?Visibility.Visible:Visibility.Collapsed;
                if(windowsSession.IsCurrent(id)&&captionPageActive&&WindowState!=WindowState.Minimized)tile.Update(task,live.TryGetValue(id,out var source)?source:null);
            }
            foreach(var id in tiles.Keys.Where(id=>!active.Contains(id)).ToArray()){tasks.Children.Remove(tiles[id].Container);tiles[id].Close();tiles.Remove(id);}
            emptyHint.Visibility=windowsSession.CurrentIds.Any(id=>!IsFixedSystemAudioId(id))?Visibility.Collapsed:Visibility.Visible;RefreshFixedSystemAudioCard();SyncOverlays();lastUiUpdateMs=started.Elapsed.TotalMilliseconds;
            await UpdateResourceStatus();await RefreshBrowser();
        }catch(Exception e){if(!closing)status.Text="识别连接中断："+e.Message;}finally{polling=false;}
    }
    internal static string TranslationProblem(JsonElement task){
        static string RowError(JsonElement row)=>row.ValueKind==JsonValueKind.Object&&row.TryGetProperty("translation_error",out var error)?error.GetString()??"":"";
        var taskError=task.TryGetProperty("error",out var error)?error.GetString()??"":"";
        if(taskError.StartsWith("翻译",StringComparison.Ordinal))return taskError;
        if(task.TryGetProperty("active",out var active)){var current=RowError(active);if(current.Length>0)return current;}
        if(task.TryGetProperty("history",out var history)&&history.ValueKind==JsonValueKind.Array&&history.GetArrayLength()>0)return RowError(history[history.GetArrayLength()-1]);
        return "";
    }
    internal static string TranslationProblemLabel(string error){
        if(error.Length==0)return "";
        if(error.Contains("429",StringComparison.OrdinalIgnoreCase)||error.Contains("Too Many Requests",StringComparison.OrdinalIgnoreCase)||error.Contains("限流",StringComparison.Ordinal))return "翻译服务限流（429），当前保留原文；可稍后重试或在“翻译设置”切换渠道。";
        var message=error.StartsWith("翻译",StringComparison.Ordinal)?error:"翻译暂不可用："+error;message=message.Replace('\r',' ').Replace('\n',' ');return message.Length>180?message[..180]+"…":message;
    }
    void RefreshTranslationHealth(){
        var failures=snapshots.Where(task=>task.TryGetProperty("connected",out var connected)&&connected.GetBoolean()&&!(task.TryGetProperty("paused",out var paused)&&paused.GetBoolean())&&!(task.TryGetProperty("stopped",out var stopped)&&stopped.GetBoolean())).Select(task=>(Task:task,Error:TranslationProblem(task))).Where(value=>value.Error.Length>0).ToArray();
        var message=failures.Length==0?"":$"{failures.Length} 路音源翻译暂不可用。"+TranslationProblemLabel(failures[0].Error);
        if(translationHealth.Text!=message)translationHealth.Text=message;
        var visible=message.Length>0?Visibility.Visible:Visibility.Collapsed;if(translationHealth.Visibility!=visible)translationHealth.Visibility=visible;
        var hint=failures.Length==0?null:string.Join("\n",failures.Select(value=>(value.Task.TryGetProperty("name",out var name)?name.GetString():"音源")+"："+value.Error));
        if(!Equals(translationHealth.ToolTip,hint))translationHealth.ToolTip=hint;
    }
    sealed class Tile
    {
        static readonly Style MenuStyle=(Style)System.Windows.Markup.XamlReader.Parse("""
<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="MenuItem"><Setter Property="Background" Value="Transparent"/><Setter Property="FontSize" Value="13"/><Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem"><Border x:Name="item" Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}" CornerRadius="3"><ContentPresenter ContentSource="Header" RecognizesAccessKey="True" TextElement.Foreground="{TemplateBinding Foreground}"/></Border><ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="item" Property="Background" Value="#435873"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.45"/></Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>
""");
        readonly MainWindow owner;readonly string id;
        readonly TextBlock title=new(){FontSize=15,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
        readonly TextBlock detail=new(){Foreground=Brushes.SlateGray,FontSize=11,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0),Visibility=Visibility.Collapsed};
        readonly TextBlock text=new(){TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,4,0,0)};
        readonly TextBlock translated=new(){TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,2,0,0)};
        readonly TextBlock translationWarning=new(){FontSize=12,LineHeight=16,MaxHeight=32,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Foreground=new SolidColorBrush(Color.FromRgb(255,195,127)),Margin=new Thickness(0,4,0,0),Visibility=Visibility.Collapsed};
        readonly Button pause,expand;readonly ContextMenu moreMenu;bool paused,expanded;string appliedStyle="";internal int TextAssignments;JsonElement snapshot;
        public Border Container {get;}
        public Tile(MainWindow owner,string id)
        {
            this.owner=owner;this.id=id;expanded=!owner.ui.CompactPanel;
            var box=new StackPanel();var header=new Grid();header.ColumnDefinitions.Add(new ColumnDefinition());header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            title.Margin=new Thickness(0,0,10,0);header.Children.Add(title);var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};Grid.SetColumn(actions,1);header.Children.Add(actions);
            Button SmallButton(string label,Func<Task> action){var button=owner.ActionButton(label,action);button.Padding=new Thickness(8,4,8,4);button.Margin=new Thickness(2,0,0,0);button.FontSize=12;button.MinHeight=26;actions.Children.Add(button);return button;}
            pause=SmallButton("暂停",async()=>{using var response=await owner.Request(HttpMethod.Post,$"/tasks/{id}/control",JsonContent.Create(new{paused=!paused}));response.EnsureSuccessStatusCode();await owner.Poll();});
            SmallButton("窗口",()=>{owner.OpenWindowManager(id);return Task.CompletedTask;}).ToolTip="在独立页面管理总窗和独立浮窗";
            expand=SmallButton(expanded?"收起":"展开",()=>{expanded=!expanded;ApplyPanelPreferences();return Task.CompletedTask;});
            var more=SmallButton("更多",()=>{return Task.CompletedTask;});
            var menu=moreMenu=new ContextMenu{Background=new SolidColorBrush(Color.FromRgb(32,45,63)),Foreground=Ink};menu.Resources.Add(typeof(MenuItem),MenuStyle);
            void MenuAction(string label,Func<Task> action){var item=new MenuItem{Header=label,Foreground=Ink,Padding=new Thickness(12,7,12,7)};item.Click+=async(_,_)=>{item.IsEnabled=false;try{await action();}catch(Exception e){owner.status.Text="操作未完成："+e.Message;}finally{if(!owner.closing)item.IsEnabled=true;}};menu.Items.Add(item);}
            MenuAction("本路字幕样式",()=>{owner.EditStyle(id);return Task.CompletedTask;});
            MenuAction("音源 / 词典设置",()=>{owner.TaskSettings(snapshot);return Task.CompletedTask;});
            MenuAction("导出字幕…",async()=>{var dialog=new SaveFileDialog{FileName="字幕记录",Filter="双语 SRT|*.srt|ASS 字幕|*.ass|文本|*.txt"};if(dialog.ShowDialog()!=true)return;using var response=await owner.Request(HttpMethod.Get,$"/tasks/{id}/export?format="+(dialog.FilterIndex==1?"srt":dialog.FilterIndex==2?"ass":"txt"));response.EnsureSuccessStatusCode();await File.WriteAllTextAsync(dialog.FileName,await response.Content.ReadAsStringAsync());});
            menu.Items.Add(new Separator());
            MenuAction("移除音源（保留历史）",async()=>{if(owner.live.Remove(id,out var source))source.Dispose();using(var stop=await owner.Request(HttpMethod.Post,$"/tasks/{id}/control",JsonContent.Create(new{stop=true})))stop.EnsureSuccessStatusCode();await Task.Delay(150);using var response=await owner.Request(HttpMethod.Delete,$"/tasks/{id}");response.EnsureSuccessStatusCode();await owner.Poll();});
            more.ContextMenu=menu;more.Click+=(_,_)=>{menu.PlacementTarget=more;menu.IsOpen=true;};
            box.Children.Add(header);box.Children.Add(text);box.Children.Add(translated);box.Children.Add(translationWarning);box.Children.Add(detail);
            Container=new Border{Background=new SolidColorBrush(Color.FromRgb(32,45,63)),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,8),BorderBrush=Brushes.LightSteelBlue,BorderThickness=new Thickness(2,0,0,0),Child=box};
            ApplyPanelPreferences();
        }
        void SetText(TextBlock control,string? value){value??="";if(control.Text==value)return;control.Text=value;TextAssignments++;}
        static double PanelSize(double value,double fallback)=>double.IsFinite(value)?Math.Clamp(value,10,40):fallback;
        public void ApplyPanelPreferences(bool resetExpansion=false){if(resetExpansion)expanded=!owner.ui.CompactPanel;ApplyTextStyle(owner.SourceStyle(id));var label=expanded?"收起":"展开";if(!Equals(expand.Content,label))expand.Content=label;detail.Visibility=expanded?Visibility.Visible:Visibility.Collapsed;}
        void ApplyTextStyle(CaptionStyle style){
            var sourceSize=PanelSize(owner.ui.PanelOriginalSize,14);var translatedSize=PanelSize(owner.ui.PanelTranslationSize,17);var lines=Math.Clamp(owner.ui.PanelPreviewLines,1,8);
            var sourceVisible=style.VisibleFor(true);var translationVisible=style.VisibleFor(false)&&translated.Text.Length>0;
            var signature=$"{style.FontFor(true)}\0{sourceSize}\0{style.ColorFor(true)}\0{sourceVisible}\0{style.FontFor(false)}\0{translatedSize}\0{style.ColorFor(false)}\0{translationVisible}\0{lines}\0{expanded}";
            if(signature==appliedStyle)return;appliedStyle=signature;
            text.FontFamily=new FontFamily(style.FontFor(true));text.FontSize=sourceSize;text.LineHeight=Math.Ceiling(sourceSize*1.25);text.Foreground=(Brush)new BrushConverter().ConvertFromString(style.ColorFor(true))!;text.Visibility=sourceVisible?Visibility.Visible:Visibility.Collapsed;
            translated.FontFamily=new FontFamily(style.FontFor(false));translated.FontSize=translatedSize;translated.LineHeight=Math.Ceiling(translatedSize*1.25);translated.Foreground=(Brush)new BrushConverter().ConvertFromString(style.ColorFor(false))!;translated.Visibility=translationVisible?Visibility.Visible:Visibility.Collapsed;
            text.MaxHeight=expanded?double.PositiveInfinity:text.LineHeight*lines;translated.MaxHeight=expanded?double.PositiveInfinity:translated.LineHeight*lines;
            text.TextTrimming=translated.TextTrimming=expanded?TextTrimming.None:TextTrimming.CharacterEllipsis;
        }
        public void Update(JsonElement task,LiveSource? source)
        {
            SetText(title,task.GetProperty("name").GetString());paused=task.GetProperty("paused").GetBoolean();var pauseLabel=paused?"恢复":"暂停";if(!Equals(pause.Content,pauseLabel))pause.Content=pauseLabel;
            var rows=task.GetProperty("history").EnumerateArray().ToArray();snapshot=task;var style=owner.SourceStyle(id);var caption=owner.CaptionFor(task,style);
            SetText(text,string.IsNullOrEmpty(caption.Original)?(paused?"已暂停":"等待语音…"):caption.Original);SetText(translated,caption.Translated);ApplyPanelPreferences();
            var error=task.GetProperty("error").GetString();
            var translationError=TranslationProblem(task);SetText(translationWarning,TranslationProblemLabel(translationError));var warningVisible=translationError.Length>0?Visibility.Visible:Visibility.Collapsed;if(translationWarning.Visibility!=warningVisible)translationWarning.Visibility=warningVisible;if(!Equals(translationWarning.ToolTip,translationError))translationWarning.ToolTip=translationError;
            SetText(detail,!string.IsNullOrEmpty(error)&&!error.StartsWith("翻译",StringComparison.Ordinal)?"识别错误："+error:source?.Error!=null?"音源错误："+source.Error:$"排队 {task.GetProperty("queue")} · 翻译排队 {(task.TryGetProperty("translation_queue",out var tq)?tq.ToString():"0")} · 积压丢块 {task.GetProperty("dropped")}"+(source!=null?$" · 收音 {source.AudioBytes/32000.0:F1} 秒":"")+(rows.Length>0?$" · 最近处理 {rows[^1].GetProperty("latency_ms")} 毫秒":""));
            var tooltip=title.Text+"\n"+detail.Text;if(!Equals(title.ToolTip,tooltip))title.ToolTip=tooltip;
        }
        public void Close(){moreMenu.IsOpen=false;}
    }
}

sealed class LiveSource : IDisposable
{
    readonly ProcessAudio capture=new();readonly ClientWebSocket socket=new();readonly CancellationTokenSource stop=new();
    readonly Channel<byte[]> queue=Channel.CreateBounded<byte[]>(new BoundedChannelOptions(100){FullMode=BoundedChannelFullMode.DropOldest,SingleReader=true});Task? sender;
    NAudio.Wave.WaveInEvent? microphone;long microphoneBytes;
    public long AudioBytes=>capture.Bytes+microphoneBytes;public string? Error {get;private set;}
    public async Task Start(uint pid,string id,string token,bool exclude=false)
    {
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:18766/tasks/{id}/audio?token={Uri.EscapeDataString(token)}"),stop.Token);
        capture.Data+=bytes=>queue.Writer.TryWrite(bytes);capture.Failed+=e=>Error=e.Message;
        sender=Task.Run(async()=>{try{await foreach(var bytes in queue.Reader.ReadAllAsync(stop.Token))await socket.SendAsync(bytes,WebSocketMessageType.Binary,true,stop.Token);}catch(OperationCanceledException){}catch(Exception e){Error=e.Message;}});
        await capture.Start(pid,exclude);
    }
    public async Task StartMicrophone(string id,string token){
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:18766/tasks/{id}/audio?token={Uri.EscapeDataString(token)}"),stop.Token);
        sender=Task.Run(async()=>{try{await foreach(var bytes in queue.Reader.ReadAllAsync(stop.Token))await socket.SendAsync(bytes,WebSocketMessageType.Binary,true,stop.Token);}catch(OperationCanceledException){}catch(Exception e){Error=e.Message;}});
        microphone=new NAudio.Wave.WaveInEvent{WaveFormat=new NAudio.Wave.WaveFormat(16000,16,1)};microphone.DataAvailable+=(_,e)=>{var bytes=e.Buffer.AsSpan(0,e.BytesRecorded).ToArray();Interlocked.Add(ref microphoneBytes,bytes.Length);queue.Writer.TryWrite(bytes);};microphone.RecordingStopped+=(_,e)=>{if(e.Exception!=null)Error=e.Exception.Message;};microphone.StartRecording();
    }
    public void Dispose(){microphone?.StopRecording();microphone?.Dispose();capture.Dispose();stop.Cancel();socket.Abort();try{sender?.GetAwaiter().GetResult();}catch{}socket.Dispose();stop.Dispose();}
}
