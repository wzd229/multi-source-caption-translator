using System.IO;
using System.Text.Json;
using System.Net.Http.Json;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using Microsoft.Win32;
namespace WzdCaptions;
public sealed partial class MainWindow {
    readonly TextBlock emptyHint=new(){Text="本次还没有其他音源\n可在上方捕获全部音频，或到“网页与软件”添加网页与软件",Foreground=Brushes.LightSlateGray,FontSize=16,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,LineHeight=30};
    string ExtensionDirectory=>Directory.Exists(Path.GetFullPath(Path.Combine(root,"..","WzdCaptions","browser-extension")))?Path.GetFullPath(Path.Combine(root,"..","WzdCaptions","browser-extension")):Path.Combine(root,"browser-extension");
    readonly SessionWindows windowsSession=new();readonly double windowSessionStarted=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()/1000.0;bool windowPageActive;Action? showWindowManager;
    readonly UiState ui=UiState.Load();readonly Dictionary<string,CaptionOverlay> separate=new();CaptionOverlay? combined;bool groupVisible;
    readonly System.Windows.Threading.DispatcherTimer uiSaveTimer=new(){Interval=TimeSpan.FromMilliseconds(400)};bool uiSaveConfigured;
    void PersistUiSoon(){if(!uiSaveConfigured){uiSaveTimer.Tick+=(_,_)=>{uiSaveTimer.Stop();try{ui.Save();}catch(Exception e){status.Text="保存字幕样式失败："+e.Message;}};uiSaveConfigured=true;}uiSaveTimer.Stop();uiSaveTimer.Start();}
    JsonElement[] snapshots=Array.Empty<JsonElement>();readonly ListBox browserTabs=new(){Height=250,DisplayMemberPath="Title",Background=new SolidColorBrush(Color.FromRgb(32,45,63)),Foreground=Brushes.White,BorderThickness=new Thickness(0),Margin=new Thickness(0,10,0,4)};
    readonly TextBlock browserStatus=new(){Text="等待浏览器扩展同步网页…",TextWrapping=TextWrapping.Wrap};
    readonly ListBox historyTask=new(){Width=280,DisplayMemberPath="Name",Background=new SolidColorBrush(Color.FromRgb(32,45,63)),Foreground=Brushes.White,BorderThickness=new Thickness(0)};readonly TextBox historySearch=new(){Width=240};readonly TextBox historyText=new(){IsReadOnly=true,IsUndoEnabled=false,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,AcceptsReturn=true};
    readonly ComboBox provider=new(){DisplayMemberPath="Name"};readonly TextBox endpoint=new(),modelName=new(),providerAppId=new(),providerRegion=new();readonly PasswordBox apiKey=new();readonly CheckBox streamTranslate=new(){Content="流式显示译文（兼容 LLM）",IsChecked=true,Foreground=Brushes.White};readonly TextBlock providerNote=new(){Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,8)};
    readonly ComboBox translationConnection=new(){ItemsSource=new[]{"跟随系统代理","直连"},SelectedIndex=0};
    readonly StackPanel endpointRow=new(),modelRow=new(),keyRow=new(),appIdRow=new(),regionRow=new();bool providerLoading;long providerLoadRevision;
    record ProviderChoice(string Id,string Name,string Note,bool Key,bool AppId,bool Region,bool Llm);
    record BrowserTab(string Key,string Title,string Note);
    UIElement BuildWorkspace(UIElement original){
        Resources.MergedDictionaries.Add(Theme.Create());
        if(tasks.Parent is ScrollViewer oldScroll)oldScroll.Content=null;
        if(status.Parent is Panel oldFooter)oldFooter.Children.Remove(status);
        if(resources.Parent is Panel oldResources)oldResources.Children.Remove(resources);
        if(processes.Parent is Panel oldProcess)oldProcess.Children.Remove(processes);
        if(language.Parent is Panel oldLanguage)oldLanguage.Children.Remove(language);
        var rootPanel=new Grid{Background=new SolidColorBrush(Color.FromRgb(18,29,45))};rootPanel.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(208)});rootPanel.ColumnDefinitions.Add(new ColumnDefinition());
        var side=new DockPanel{Background=new SolidColorBrush(Color.FromRgb(26,41,61))};rootPanel.Children.Add(side);
        var brand=new StackPanel{Margin=new Thickness(22,28,20,30)};var iconPath=Path.Combine(root,"assets","mea-sakuna.png");if(File.Exists(iconPath))brand.Children.Add(new Image{Source=new BitmapImage(new Uri(iconPath)),Width=66,Height=66,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,0,0,14)});brand.Children.Add(new TextBlock{Text="多源字幕时间轴助手",FontSize=17,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold});DockPanel.SetDock(brand,Dock.Top);side.Children.Add(brand);
        var sideFooter=new TextBlock{Text="本地语音识别\n按音源独立翻译",Foreground=Brushes.LightSlateGray,Margin=new Thickness(26,20,0,26),LineHeight=22};DockPanel.SetDock(sideFooter,Dock.Bottom);side.Children.Add(sideFooter);
        var nav=new StackPanel{Margin=new Thickness(12,0,12,0)};side.Children.Add(nav);
        var work=new DockPanel{Margin=new Thickness(28,26,28,20)};Grid.SetColumn(work,1);rootPanel.Children.Add(work);
        var top=new DockPanel{Margin=new Thickness(0,0,0,20)};var heading=new TextBlock{Text="音源与字幕",FontSize=27,FontWeight=FontWeights.SemiBold};var controls=new StackPanel{Orientation=Orientation.Horizontal};
        controls.Children.Add(stopModels=ActionButton("释放显存",()=>SwitchModels(false)));
        controls.Children.Add(startModels=ActionButton("重启模型",()=>SwitchModels(true)));
        stopModels.ToolTip="关闭本地识别和翻译，保留音源连接和历史。期间的语音不会补录。";
        startModels.ToolTip="重新加载语音识别，下一句再加载本地翻译";
        DockPanel.SetDock(controls,Dock.Right);top.Children.Add(controls);top.Children.Add(heading);DockPanel.SetDock(top,Dock.Top);work.Children.Add(top);
        var bottom=new StackPanel{Margin=new Thickness(0,16,0,0)};bottom.Children.Add(status);bottom.Children.Add(translationHealth);bottom.Children.Add(resources);DockPanel.SetDock(bottom,Dock.Bottom);work.Children.Add(bottom);
        var viewer=new ContentControl();work.Children.Add(viewer);
        var captions=new DockPanel();var tools=new WrapPanel{Margin=new Thickness(0,0,0,16)};tools.Children.Add(ActionButton("字幕窗口",()=>{OpenWindowManager();return Task.CompletedTask;}));tools.Children.Add(PanelDensitySelector());tools.Children.Add(ActionButton("面板字号",()=>{EditPanelStyle();return Task.CompletedTask;}));tools.Children.Add(ActionButton("运行内置测试",SelfTest,true));DockPanel.SetDock(tools,Dock.Top);captions.Children.Add(tools);captions.Children.Add(BuildFixedSystemAudioCard());var listArea=new Grid();listArea.Children.Add(new ScrollViewer{Content=tasks,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});listArea.Children.Add(emptyHint);captions.Children.Add(listArea);
        var pages=new[]{("音源与字幕",(UIElement)captions),("字幕窗口",WindowManagerPage()),("网页与软件",SourcesPage()),("翻译设置",TranslationPage()),("双语历史",HistoryPage()),("歌回时间轴",TimelinePage()),("关于",AboutPage())};
        var buttons=new List<Button>();foreach(var page in pages){var b=ActionButton(page.Item1,()=>{viewer.Content=page.Item2;heading.Text=page.Item1;historyPageActive=page.Item1=="双语历史";captionPageActive=page.Item1=="音源与字幕";windowPageActive=page.Item1=="字幕窗口";if(windowPageActive)RefreshWindowManager();if(captionPageActive)RefreshCurrentTiles();_=LoadHistoryAutomatic();foreach(var button in buttons)button.Background=new SolidColorBrush(Equals(button.Tag,page.Item1)?Color.FromRgb(59,77,101):Color.FromRgb(26,41,61));return Task.CompletedTask;});b.Tag=page.Item1;b.BorderThickness=new Thickness(0);b.HorizontalContentAlignment=HorizontalAlignment.Left;b.Margin=new Thickness(0,3,0,3);b.Padding=new Thickness(16,12,16,12);buttons.Add(b);nav.Children.Add(b);}
        showWindowManager=()=>{buttons.First(x=>Equals(x.Tag,"字幕窗口")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
        viewer.Content=captions;buttons[0].Background=new SolidColorBrush(Color.FromRgb(59,77,101));return rootPanel;
    }
    internal void PreviewTasks(JsonElement[] rows){snapshots=rows;tasks.Children.Clear();foreach(var row in rows){var t=new Tile(this,row.GetProperty("id").GetString()!);t.Update(row,null);tasks.Children.Add(t.Container);}emptyHint.Visibility=rows.Length>0?Visibility.Collapsed:Visibility.Visible;status.Text="界面预览：字幕内容来自英语 / 日语合成音频的真实识别与在线翻译测试。";}
    string gpuMemory="";DateTime lastGpuQuery=DateTime.MinValue;bool gpuQuery;
    async Task QueryGpu(){if(gpuQuery)return;gpuQuery=true;lastGpuQuery=DateTime.UtcNow;try{var psi=new ProcessStartInfo("nvidia-smi"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};psi.ArgumentList.Add("--query-gpu=memory.used,memory.total");psi.ArgumentList.Add("--format=csv,noheader,nounits");using var process=Process.Start(psi);if(process!=null){var text=await process.StandardOutput.ReadToEndAsync();await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(4));gpuMemory="整卡显存（含其他程序）："+text.Trim()+" MB";}}catch{gpuMemory="显存监控暂不可用";}finally{gpuQuery=false;}}
    StackPanel Page(string title,string note){var p=new StackPanel{Margin=new Thickness(24)};p.Children.Add(new TextBlock{Text=title,FontSize=24,FontWeight=FontWeights.SemiBold});p.Children.Add(new TextBlock{Text=note,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,8,0,20)});return p;}
    void Label(StackPanel panel,string text,UIElement control){panel.Children.Add(new TextBlock{Text=text,Margin=new Thickness(0,12,0,6)});panel.Children.Add(control);}
    UIElement SourcesPage(){var p=Page("已打开的网页","扩展会同步普通网页的标题和播放状态，不读取会员 Cookie。首次收音仍需在浏览器扩展中授权。");
        var native=new WrapPanel();native.Children.Add(processes);native.Children.Add(language);native.Children.Add(ActionButton("刷新软件",()=>{RefreshProcesses();return Task.CompletedTask;}));native.Children.Add(ActionButton("捕获所选软件",CaptureSelected,true));native.Children.Add(ActionButton("导入音视频",Import,true));
        var pairing=new WrapPanel{Margin=new Thickness(0,8,0,22)};pairing.Children.Add(ActionButton("复制配对码",()=>{Clipboard.SetText(token);return Task.CompletedTask;},true));pairing.Children.Add(ActionButton("扩展文件夹",()=>{Process.Start(new ProcessStartInfo("explorer.exe",ExtensionDirectory));return Task.CompletedTask;}));p.Children.Add(pairing);
        p.Children.Add(browserTabs);p.Children.Add(browserStatus);
        var actions=new WrapPanel();actions.Children.Add(ActionButton("开始所选网页",()=>BrowserCommand("start"),true));actions.Children.Add(ActionButton("停止所选网页",()=>BrowserCommand("stop")));actions.Children.Add(ActionButton("立即刷新",async()=>{using var refresh=await Request(HttpMethod.Post,"/browser/refresh");refresh.EnsureSuccessStatusCode();await Task.Delay(400);await RefreshBrowser();}));p.Children.Add(actions);p.Children.Add(new TextBlock{Text="软件与设备",FontSize=20,Margin=new Thickness(0,28,0,10)});p.Children.Add(native);
        var inputs=new WrapPanel{Margin=new Thickness(0,28,0,0)};inputs.Children.Add(ActionButton("捕获系统声音",StartFixedSystemAudio,true));
        inputs.Children.Add(ActionButton("捕获默认麦克风",async()=>{var id=await Create("默认麦克风",SelectedLanguage);var source=new LiveSource();try{await source.StartMicrophone(id,token);live[id]=source;}catch{source.Dispose();throw;}await Poll();},true));p.Children.Add(inputs);
        p.Children.Add(ActionButton("打开原版 Windows 实时字幕兼容模式",()=>{var bundled=Path.Combine(root,"original","LiveCaptionsTranslator.exe");var path=File.Exists(bundled)?bundled:Path.GetFullPath(Path.Combine(root,"..","original","LiveCaptionsTranslator.exe"));if(!File.Exists(path))throw new Exception("未找到兼容版本");Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path)!,UseShellExecute=true});return Task.CompletedTask;}));
        p.Children.Add(new TextBlock{Text="兼容模式是独立的单路入口，需先配置 Windows 实时字幕。麦克风、系统声音将在你的实机授权后验证。",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,14,0,0)});return new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};}
    async Task BrowserCommand(string action){if(browserTabs.SelectedItem is not BrowserTab t)throw new Exception("请先等待网页列表同步，再选择网页");using var r=await Request(HttpMethod.Post,"/browser/command",JsonContent.Create(new{key=t.Key,action,options=new{language=SelectedLanguage}}));r.EnsureSuccessStatusCode();browserStatus.Text=action=="start"?"已请求收音。若浏览器要求授权，请在对应网页点击扩展确认。":"已请求停止。";}
    async Task RefreshBrowser(){
        if(!ready)return;
        using var r=await Request(HttpMethod.Get,"/browser/tabs");r.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        var selected=(browserTabs.SelectedItem as BrowserTab)?.Key;
        var rows=doc.RootElement.EnumerateArray().Select(t=>new BrowserTab(t.GetProperty("key").GetString()!,((t.GetProperty("capturing").GetBoolean()?"● 收音中  ":t.GetProperty("audible").GetBoolean()?"♪ 播放中  ":"○ ")+t.GetProperty("title").GetString()),t.TryGetProperty("note",out var n)?n.GetString()??"":"")).ToList();
        var signature=string.Join("|",rows.Select(t=>t.Key+t.Title+t.Note));
        if(signature!=browserListSignature){browserListSignature=signature;browserTabs.ItemsSource=rows;browserTabs.SelectedItem=rows.FirstOrDefault(t=>t.Key==selected)??rows.FirstOrDefault();}
        using var health=await Request(HttpMethod.Get,"/browser/status");
        if(!health.IsSuccessStatusCode){browserStatus.Text="当前服务版本过旧，请关闭旧版软件，再打开修复版。";return;}
        using var info=JsonDocument.Parse(await health.Content.ReadAsStringAsync());
        var state=info.RootElement.GetProperty("state").GetString();
        browserStatus.Text=state switch{
            "connected"=>rows.Count>0?$"扩展已连接，已找到 {rows.Count} 个网页。 "+(browserTabs.SelectedItem as BrowserTab)?.Note:"扩展已连接，但没有返回普通网页。请检查扩展网页列表权限。",
            "unpaired"=>"扩展发来了连接，但配对码不一致。请复制软件配对码，在扩展面板点“授权并同步网页列表”。",
            "stale"=>"扩展连接已中断。请重新加载扩展，并打开一次扩展面板。",
            _=>"尚未收到网页扩展连接。请在浏览器拼图菜单中找到“多源字幕时间轴助手 · 网页收音”；未安装则加载扩展文件夹。复制配对码后，在扩展中点“授权并同步网页列表”。"};
    }
    string browserListSignature="";
    UIElement TranslationPage(){
        var p=Page("翻译渠道","每个渠道单独保存设置。更换渠道或连接方式后，点击“保存翻译设置”生效。识别仍在本机；在线渠道会接收识别文本，费用和额度由服务商决定。");AddSearchSetting(p);Label(p,"选择渠道",provider);p.Children.Add(providerNote);Label(p,"翻译连接方式",translationConnection);p.Children.Add(new TextBlock{Text="只影响这个翻译渠道的请求，不修改电脑的系统代理。",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,5,0,0)});
        Label(endpointRow,"接口地址（完整地址）",endpoint);p.Children.Add(endpointRow);Label(modelRow,"模型名称",modelName);p.Children.Add(modelRow);Label(keyRow,"API Key / 应用密钥（留空保留该渠道已有密钥）",apiKey);p.Children.Add(keyRow);Label(appIdRow,"应用 ID / APP ID",providerAppId);p.Children.Add(appIdRow);Label(regionRow,"资源区域（Azure，按资源填写）",providerRegion);p.Children.Add(regionRow);p.Children.Add(streamTranslate);
        p.Children.Add(ActionButton("选择本地模型",()=>{editTimelineOptions?.Invoke();return Task.CompletedTask;}));
        provider.SelectionChanged+=async(_,_)=>{if(!providerLoading&&ready&&provider.SelectedItem is ProviderChoice choice)await LoadProvider(choice.Id);};
        var buttons=new WrapPanel();buttons.Children.Add(ActionButton("保存翻译设置",SaveTranslation));buttons.Children.Add(ActionButton("测试一句日语",async()=>{await SaveTranslation();using var response=await Request(HttpMethod.Post,"/translation/test",JsonContent.Create(new{text="明日の会議は九時から始まります。",target="zh",source="ja"}));if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());status.Text="翻译测试："+doc.RootElement.GetProperty("translation").GetString();}));p.Children.Add(buttons);return new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
    async Task SaveTranslation(){if(provider.SelectedItem is not ProviderChoice choice)return;using var response=await Request(HttpMethod.Post,"/settings",JsonContent.Create(new{provider=choice.Id,endpoint=endpoint.Text,model=modelName.Text,api_key=apiKey.Password,app_id=providerAppId.Text,region=providerRegion.Text,stream=streamTranslate.IsChecked==true,proxy_mode=translationConnection.SelectedIndex==1?"direct":"system"}));if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());apiKey.Clear();status.Text="这个渠道的翻译设置已保存。";}
    async Task LoadProvider(string? id=null){
        var revision=++providerLoadRevision;
        try{using var response=await Request(HttpMethod.Get,"/settings"+(id==null?"":"?provider="+Uri.EscapeDataString(id)));response.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());if(revision!=providerLoadRevision)return;var config=doc.RootElement;
            providerLoading=true;
            if(provider.ItemsSource==null)provider.ItemsSource=config.GetProperty("catalog").EnumerateArray().Select(x=>new ProviderChoice(x.GetProperty("id").GetString()!,x.GetProperty("name").GetString()!,x.GetProperty("note").GetString()!,x.TryGetProperty("key",out var k)&&k.GetBoolean(),x.TryGetProperty("app_id",out var a)&&a.GetBoolean(),x.TryGetProperty("region",out var re)&&re.GetBoolean(),x.TryGetProperty("llm",out var l)&&l.GetBoolean())).ToList();
            var choice=((IEnumerable<ProviderChoice>)provider.ItemsSource).First(x=>x.Id==config.GetProperty("provider").GetString());provider.SelectedItem=choice;providerNote.Text=choice.Note;endpoint.Text=config.GetProperty("endpoint").GetString()??"";modelName.Text=config.GetProperty("model").GetString()??"";apiKey.Clear();providerAppId.Text=config.GetProperty("app_id").GetString()??"";providerRegion.Text=config.GetProperty("region").GetString()??"";streamTranslate.IsChecked=config.GetProperty("stream").GetBoolean();translationConnection.SelectedIndex=config.TryGetProperty("proxy_mode",out var proxyMode)&&proxyMode.GetString()=="direct"?1:0;
            endpointRow.Visibility=choice.Id is "google" or "none"?Visibility.Collapsed:Visibility.Visible;keyRow.Visibility=choice.Key?Visibility.Visible:Visibility.Collapsed;modelRow.Visibility=streamTranslate.Visibility=choice.Llm?Visibility.Visible:Visibility.Collapsed;appIdRow.Visibility=choice.AppId?Visibility.Visible:Visibility.Collapsed;regionRow.Visibility=choice.Region?Visibility.Visible:Visibility.Collapsed;
        }catch(Exception e){status.Text="读取翻译设置失败："+e.Message;}finally{providerLoading=false;}
    }
    async Task LoadTranslation(){await LoadProvider();await SyncDiscovery();}
    UIElement HistoryPage(){
        var grid=new DockPanel{Margin=new Thickness(24)};var header=new StackPanel();var top=new WrapPanel();
        top.Children.Add(new TextBlock{Text="搜索历史",Margin=new Thickness(0,9,10,0)});top.Children.Add(historySearch);top.Children.Add(ActionButton("追踪最新 / 刷新",ResumeHistory));top.Children.Add(ActionButton("导出当前历史",ExportHistory));top.Children.Add(ActionButton("删除所选记录",DeleteHistory));header.Children.Add(top);var storageTools=new WrapPanel();storageTools.Children.Add(ActionButton("选择记录存储位置",ChooseHistoryStorage));storageTools.Children.Add(historyDirectory);header.Children.Add(storageTools);header.Children.Add(historyStatus);DockPanel.SetDock(header,Dock.Top);grid.Children.Add(header);
        var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(290)});body.ColumnDefinitions.Add(new ColumnDefinition());body.Children.Add(historyTask);historyText.Margin=new Thickness(12,0,0,0);Grid.SetColumn(historyText,1);body.Children.Add(historyText);grid.Children.Add(body);
        historyTask.ItemsSource=historyChoices;
        historyTask.SelectionChanged+=async(_,_)=>{if(!historyListLoading){historyFollow=true;historySession="";await LoadHistory();}};
        historySearch.TextChanged+=(_,_)=>{if(!string.IsNullOrWhiteSpace(historySearch.Text))PauseHistory();FilterHistory();};
        historyText.PreviewMouseWheel+=(_,e)=>{if(e.Delta<0)PauseHistory();};
        historyTask.PreviewMouseWheel+=(_,_)=>PauseHistory();
        historyTask.PreviewMouseDown+=(_,e)=>{if(CaptionOverlay.IsScrollControl(e.OriginalSource as DependencyObject))PauseHistory();};
        historyText.PreviewMouseDown+=(_,e)=>{if(CaptionOverlay.IsScrollControl(e.OriginalSource as DependencyObject))PauseHistory();};
        historyText.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((_,e)=>{if(!historyRendering&&e.VerticalChange>0)PauseHistory();}));
        historyText.SelectionChanged+=(_,_)=>{if(!historyRendering&&historyText.SelectionLength>0)PauseHistory();};return grid;
    }
    async Task ExportHistory(){if(historyTask.SelectedItem is not HistoryChoice choice)throw new Exception("请先选择一段历史");var dialog=new SaveFileDialog{FileName="双语历史",Filter="文本|*.txt|SRT 字幕|*.srt|ASS 字幕|*.ass"};if(dialog.ShowDialog()!=true)return;var format=dialog.FilterIndex==2?"srt":dialog.FilterIndex==3?"ass":"txt";using var response=await Request(HttpMethod.Get,$"/history/{choice.Id}/export?format={format}");response.EnsureSuccessStatusCode();await File.WriteAllTextAsync(dialog.FileName,await response.Content.ReadAsStringAsync());}
    string SavedIndependentMode(string id)=>ui.Modes.GetValueOrDefault(id,"隐藏")=="独立悬浮窗"?"独立悬浮窗":"隐藏";
    void SyncOverlays(){
        foreach(var task in snapshots){var id=task.GetProperty("id").GetString()!;var independent=windowsSession.CanChoose(id)&&!windowsSession.GroupIds.Contains(id)&&SavedIndependentMode(id)=="独立悬浮窗";
            if(independent){if(!separate.TryGetValue(id,out var window)){var style=SourceStyle(id);window=new CaptionOverlay(style);separate[id]=window;window.Closed+=(_,_)=>{separate.Remove(id);if(!closing&&SavedIndependentMode(id)=="独立悬浮窗"){ui.Modes[id]="隐藏";PersistUiSoon();RefreshWindowManager();}};window.Show();}window.Update(new[]{CaptionFor(task,SourceStyle(id))},true);}
            else if(separate.Remove(id,out var old))old.Close();
        }
        foreach(var id in separate.Keys.Where(id=>!snapshots.Any(t=>t.GetProperty("id").GetString()==id)).ToArray()){var old=separate[id];separate.Remove(id);old.Close();}
        var groupRows=snapshots.Where(task=>windowsSession.GroupIds.Contains(task.GetProperty("id").GetString()!)&&windowsSession.CanChoose(task.GetProperty("id").GetString()!)).ToArray();
        if(groupVisible&&groupRows.Length>0){if(combined==null){combined=new CaptionOverlay(ui.GroupStyle);combined.Closed+=(_,_)=>{combined=null;groupVisible=false;RefreshWindowManager();};combined.Show();}combined.Update(groupRows.Select(task=>CaptionFor(task,ui.GroupStyle)),true);}else combined?.Close();
        RefreshWindowManager();
    }
    internal static (string Name,string Original,string Translated) Caption(JsonElement task){
        var history=task.GetProperty("history").EnumerateArray().ToArray();var active=task.GetProperty("active");JsonElement row=default;
        var activeText=active.ValueKind==JsonValueKind.Object&&active.TryGetProperty("text",out _);
        var activeTranslation=activeText&&active.GetProperty("translations").EnumerateObject().Any(p=>!string.IsNullOrWhiteSpace(p.Value.GetString()));
        if(activeText&&(activeTranslation||history.Length==0))row=active;else if(history.Length>0)row=history[^1];
        return(task.GetProperty("name").GetString()??"",row.ValueKind==JsonValueKind.Undefined?"":row.GetProperty("text").GetString()??"",row.ValueKind==JsonValueKind.Undefined?"":string.Join("\n",row.GetProperty("translations").EnumerateObject().Select(p=>p.Value.GetString())));
    }
    void EditStyle(string? id){CaptionStyle s;if(id==null)s=ui.GroupStyle;else if(!ui.Styles.TryGetValue(id,out s!)){s=new CaptionStyle();ui.Styles[id]=s;}var editor=new StyleEditor(s,()=>{PersistUiSoon();if(id==null)combined?.Apply();else if(separate.TryGetValue(id,out var overlay))overlay.Apply();}){Owner=this};editor.Show();}
    void TaskSettings(JsonElement task){var id=task.GetProperty("id").GetString()!;var w=new Window{Title="音源设置",Width=545,Height=Math.Min(760,SystemParameters.WorkArea.Height-40),Background=Background,Foreground=Foreground,Owner=this};var p=Page(task.GetProperty("name").GetString()??"音源","识别语言、翻译目标与词典只影响这一路音源。");var lang=new TextBox{Text=task.GetProperty("language").GetString()};Label(p,"识别语言：auto / ja / en / ko / zh",lang);var targets=new TextBox{Text=string.Join(",",task.GetProperty("targets").EnumerateArray().Select(x=>x.GetString()))};Label(p,"翻译目标，可用逗号分开：zh,en,ja",targets);var glossary=new TextBox{Text=string.Join("\n",task.GetProperty("glossary").EnumerateObject().Select(x=>x.Name+"="+x.Value.GetString())),AcceptsReturn=true,Height=130,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};Label(p,"人名与术语词典，每行 原词=译词",glossary);TermPanel(w,p,glossary,lang,task);var volume=new Slider{Minimum=0,Maximum=1,Value=task.GetProperty("monitor_volume").GetDouble(),IsEnabled=task.GetProperty("source_kind").GetString()=="browser"};Label(p,"网页播放音量（0 仍保留送入识别的音频）",volume);var embed=new CheckBox{Content="在对应网页内嵌双语字幕",IsChecked=task.TryGetProperty("embedded",out var em)&&em.GetBoolean(),Foreground=Brushes.White,Margin=new Thickness(0,12,0,4)};p.Children.Add(embed);p.Children.Add(ActionButton("保存这一路",async()=>{var dict=new Dictionary<string,string>();foreach(var line in glossary.Text.Split('\n')){var split=line.IndexOf('=');if(split>0)dict[line[..split].Trim()]=line[(split+1)..].Trim();}using var r=await Request(HttpMethod.Post,$"/tasks/{id}/control",JsonContent.Create(new{language=(lang.Text??"auto").Trim(),targets=(targets.Text??"zh").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),glossary=dict,monitor_volume=volume.Value,embedded=embed.IsChecked==true}));r.EnsureSuccessStatusCode();w.Close();await Poll();}));w.Content=new ScrollViewer{Content=p};w.Show();}
}
