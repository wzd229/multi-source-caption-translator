using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;

public sealed partial class MainWindow {
    sealed class CaptionCache {public long Cursor;public int Keep;public double LastTime=-1;public List<JsonElement> Rows=new();}
    readonly Dictionary<string,CaptionCache> captionCaches=new();
    readonly Dictionary<(string Id,int Sentences),(string Key,(string Name,string Original,string Translated) Caption)> renderedCaptions=new();
    sealed class HistoryChoice : INotifyPropertyChanged {
        public string Id{get;} public string Name{get;private set;} public string Revision{get;private set;}
        public HistoryChoice(string id,string name,string revision){Id=id;Name=name;Revision=revision;}
        public event PropertyChangedEventHandler? PropertyChanged;
        public void Update(string name,string revision){Revision=revision;if(Name==name)return;Name=name;PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(nameof(Name)));}
    }
    readonly ObservableCollection<HistoryChoice> historyChoices=new();
    sealed class HistoryViewCache {
        public readonly List<JsonElement> Rows=new();public long Cursor;public int FormattedCount;
        public string Whole="",Revision="";public string[] Blocks=Array.Empty<string>();public DateTime Used=DateTime.UtcNow;
    }
    sealed record HistoryRowsPage(JsonElement[] Rows,long Cursor,bool More);
    readonly Dictionary<string,HistoryViewCache> historyViews=new();
    List<JsonElement> historyRows=new();long historyCursor;string historySession="";
    string historyAppliedContent="";long historyFilterVersion,historyRenderVersion;Task historyRenderTask=Task.CompletedTask;string? historyRenderTarget;int historyLayoutBatches;double largestHistoryLayoutBatchMs;
    string? historyPendingBase,historyPendingPrefix;
    bool historyFollow=true,historyRendering,historyReload;
    bool historyPageActive,historyLoading,historyListLoading;DateTime historyChecked=DateTime.MinValue;string historyWhole="";
    readonly TextBlock historyStatus=new(){Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,10,0,8),TextWrapping=TextWrapping.Wrap};
    CaptionStyle SourceStyle(string id){if(!ui.Styles.TryGetValue(id,out var style)){style=new CaptionStyle();ui.Styles[id]=style;}return style;}
    async Task UpdateCaptionCaches(){
        foreach(var task in snapshots){
            var id=task.GetProperty("id").GetString()!;if(!windowsSession.IsCurrent(id))continue;var source=SourceStyle(id);var keep=source.Sentences;
            if(groupVisible&&windowsSession.GroupIds.Contains(id)){if(keep==0||ui.GroupStyle.Sentences==0)keep=0;else keep=Math.Max(keep,ui.GroupStyle.Sentences);}
            if(!captionCaches.TryGetValue(id,out var cache)){cache=new CaptionCache{Keep=keep};captionCaches[id]=cache;}
            if(cache.Keep!=keep){cache.Rows.Clear();cache.Cursor=0;cache.LastTime=-1;cache.Keep=keep;}
            var recent=task.GetProperty("history").EnumerateArray().ToArray();if(recent.Length==0)continue;
            var last=recent[^1].GetProperty("time").GetDouble();if(last==cache.LastTime)continue;
            bool more;
            do{
                using var r=await Request(HttpMethod.Get,$"/history/{id}/rows?"+(cache.Cursor==0&&keep>0?$"tail={keep}":$"after={cache.Cursor}"));
                if(r.StatusCode==System.Net.HttpStatusCode.NotFound)break;r.EnsureSuccessStatusCode();var page=await ParseHistoryRows(await r.Content.ReadAsStringAsync());
                var next=page.Cursor;
                cache.Rows.AddRange(page.Rows);
                if(keep>0&&cache.Rows.Count>keep)cache.Rows.RemoveRange(0,cache.Rows.Count-keep);
                more=page.More&&next!=cache.Cursor;cache.Cursor=next;
            }while(more&&!closing);
            cache.LastTime=last;
        }
        var present=snapshots.Select(t=>t.GetProperty("id").GetString()!).ToHashSet();
        foreach(var key in captionCaches.Keys.Where(k=>!present.Contains(k)).ToArray())captionCaches.Remove(key);
        foreach(var key in renderedCaptions.Keys.Where(k=>!present.Contains(k.Id)).ToArray())renderedCaptions.Remove(key);
    }
    internal static string JoinCaption(IEnumerable<string?> parts){
        var result=new System.Text.StringBuilder();
        static bool Cjk(char c)=>c>='\u3040'&&c<='\u30ff'||c>='\u3400'&&c<='\u9fff'||c>='\uac00'&&c<='\ud7af'||c>='\u3000'&&c<='\u303f';
        foreach(var value in parts){var part=System.Text.RegularExpressions.Regex.Replace(value??"",@"\s+"," ").Trim();if(part.Length==0)continue;if(result.Length>0&&!Cjk(result[^1])&&!Cjk(part[0]))result.Append(' ');result.Append(part);}
        return result.ToString();
    }
    internal static (string Name,string Original,string Translated) ComposeCaption(string name,IEnumerable<JsonElement> history,JsonElement active,int sentences){
        var rows=(sentences>0?history.TakeLast(sentences):history).ToList();bool hasActive=active.ValueKind==JsonValueKind.Object&&active.TryGetProperty("text",out _);
        var translated=hasActive&&active.GetProperty("translations").EnumerateObject().Any(p=>!string.IsNullOrWhiteSpace(p.Value.GetString()));
        if(hasActive&&(translated||rows.Count==0))rows.Add(active);
        if(sentences>0&&rows.Count>sentences)rows=rows.TakeLast(sentences).ToList();
        return(name,JoinCaption(rows.Select(r=>r.GetProperty("text").GetString())),JoinCaption(rows.Select(r=>JoinCaption(r.GetProperty("translations").EnumerateObject().Select(p=>p.Value.GetString())))));
    }
    (string Name,string Original,string Translated) CaptionFor(JsonElement task,CaptionStyle style){
        var id=task.GetProperty("id").GetString()!;
        IEnumerable<JsonElement> rows=captionCaches.TryGetValue(id,out var cache)?cache.Rows:task.GetProperty("history").EnumerateArray().ToArray();
        var active=task.GetProperty("active");var name=task.GetProperty("name").GetString()??"";var signature=name+"\0"+cache?.LastTime+"\0"+active.GetRawText();var key=(id,style.Sentences);
        if(cache!=null&&renderedCaptions.TryGetValue(key,out var saved)&&saved.Key==signature)return saved.Caption;
        var caption=ComposeCaption(name,rows,active,style.Sentences);if(cache!=null)renderedCaptions[key]=(signature,caption);return caption;
    }
    readonly TextBlock historyDirectory=new(){Foreground=Brushes.LightSlateGray,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap,MaxWidth=520,Margin=new Thickness(10,0,0,0)};
    async Task LoadHistoryDirectory(){using var response=await Request(HttpMethod.Get,"/history/storage");response.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());historyDirectory.Text=doc.RootElement.GetProperty("directory").GetString();}
    async Task ChooseHistoryStorage(){var dialog=new Microsoft.Win32.OpenFolderDialog{Title="选择字幕记录的存储文件夹"};if(dialog.ShowDialog(this)!=true)return;using var response=await Request(HttpMethod.Post,"/history/storage",System.Net.Http.Json.JsonContent.Create(new{directory=dialog.FolderName}));if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());await LoadHistoryDirectory();historyStatus.Text="现有记录已复制并校验，新记录写入所选位置；原文件夹保留备份。";}
    async Task DeleteHistory(){if(historyTask.SelectedItem is not HistoryChoice choice)throw new Exception("请先选择要删除的历史记录");if(MessageBox.Show(this,"删除这段会话的现有双语记录？记录会移入存储文件夹的 .recycle 回收目录，正在收音的任务将继续记录新的内容。", "删除历史记录",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        using var response=await Request(HttpMethod.Delete,"/history/"+choice.Id);response.EnsureSuccessStatusCode();historyViews.Remove(choice.Id);historyRows=new();historyCursor=0;historySession="";historyWhole="";historyPendingBase=historyPendingPrefix=null;historyFollow=true;FilterHistory();captionCaches.Remove(choice.Id);await LoadHistorySessions();status.Text="所选记录已移入回收目录。";}
    void PauseHistory(){historyFollow=false;historyStatus.Text="正在阅读历史，已暂停自动更新，位置保持不动。点击“追踪最新 / 刷新”回到最新内容。";}
    async Task ResumeHistory(){historySearch.Clear();historyFollow=true;await LoadHistorySessions();FilterHistory();await historyRenderTask;historyText.ScrollToHome();}
    void ApplyHistorySessions(IEnumerable<JsonElement> sessions){
        var entries=sessions.ToArray();var present=entries.Select(t=>t.GetProperty("id").GetString()!).ToHashSet();
        foreach(var removed in historyChoices.Where(x=>!present.Contains(x.Id)).ToArray())historyChoices.Remove(removed);
        foreach(var removed in historyViews.Keys.Where(id=>!present.Contains(id)).ToArray())historyViews.Remove(removed);
        var selected=(historyTask.SelectedItem as HistoryChoice)?.Id;var lookup=historyChoices.ToDictionary(x=>x.Id);
        for(var index=0;index<entries.Length;index++){
            var t=entries[index];var id=t.GetProperty("id").GetString()!;
            var name=$"{DateTimeOffset.FromUnixTimeSeconds((long)t.GetProperty("updated").GetDouble()).LocalDateTime:MM-dd HH:mm}  {t.GetProperty("name").GetString()}（{t.GetProperty("count")}条）";
            var revision=t.GetProperty("revision").GetString()??"";
            if(lookup.TryGetValue(id,out var existing))existing.Update(name,revision);
            else {existing=new HistoryChoice(id,name,revision);historyChoices.Insert(Math.Min(index,historyChoices.Count),existing);lookup[id]=existing;}
        }
        // Preserve existing items and order, including the current selection and scroll position.
        if(historyTask.SelectedItem==null)historyTask.SelectedItem=historyChoices.FirstOrDefault(x=>x.Id==selected)??historyChoices.FirstOrDefault();
    }
    static async Task<HistoryRowsPage> ParseHistoryRows(string json)=>await Task.Run(()=>{
        using var doc=JsonDocument.Parse(json);return new HistoryRowsPage(doc.RootElement.GetProperty("rows").EnumerateArray().Select(x=>x.Clone()).ToArray(),doc.RootElement.GetProperty("cursor").GetInt64(),doc.RootElement.GetProperty("more").GetBoolean());
    });
    async Task LoadHistorySessions(){
        historyChecked=DateTime.UtcNow;if(!ready||historyListLoading||!historyFollow)return;historyListLoading=true;
        try{
            using var response=await Request(HttpMethod.Get,"/history/sessions");response.EnsureSuccessStatusCode();var json=await response.Content.ReadAsStringAsync();
            var entries=await Task.Run(()=>{using var doc=JsonDocument.Parse(json);return doc.RootElement.EnumerateArray().Select(x=>x.Clone()).ToArray();});
            if(!historyFollow||closing)return;ApplyHistorySessions(entries);
            if(historyChoices.Count==0)historyStatus.Text="尚未找到字幕记录。开始收音或运行内置测试后，记录会自动出现在这里。";
            else {await LoadHistory();if(historyFollow)historyStatus.Text=$"已找到 {historyChoices.Count} 个历史会话。最新字幕在上；往下阅读或选择文字会暂停追踪。";}
        }catch(Exception e){if(!closing)historyStatus.Text="读取历史失败："+e.Message;}finally{historyListLoading=false;}
    }
    HistoryViewCache ActivateHistoryView(HistoryChoice choice){
        if(!historyViews.TryGetValue(choice.Id,out var cache)){cache=new HistoryViewCache();historyViews[choice.Id]=cache;}
        cache.Used=DateTime.UtcNow;historySession=choice.Id;historyRows=cache.Rows;historyCursor=cache.Cursor;historyWhole=cache.Whole;historyPendingBase=historyPendingPrefix=null;
        foreach(var old in historyViews.Where(x=>x.Key!=choice.Id).OrderByDescending(x=>x.Value.Used).Skip(2).Select(x=>x.Key).ToArray())historyViews.Remove(old);
        FilterHistory();return cache;
    }
    async Task LoadHistory(){
        if(!ready||historyTask.SelectedItem is not HistoryChoice)return;
        if(historyLoading){historyReload=true;return;}historyLoading=true;
        try{do{
            historyReload=false;if(historyTask.SelectedItem is not HistoryChoice choice)break;
            var switched=historySession!=choice.Id;var cache=switched?ActivateHistoryView(choice):historyViews.GetValueOrDefault(choice.Id)??ActivateHistoryView(choice);var startedEmpty=cache.Whole.Length==0;
            cache.Used=DateTime.UtcNow;
            // No empty HTTP page, JSON parse, full reformat or TextBox reassignment for unchanged history.
            if(cache.Revision.Length>0&&cache.Revision==choice.Revision&&cache.FormattedCount==cache.Rows.Count){await historyRenderTask;continue;}
            var session=choice.Id;var revision=choice.Revision;bool complete=false;
            do{
                using var response=await Request(HttpMethod.Get,$"/history/{session}/rows?after={cache.Cursor}");response.EnsureSuccessStatusCode();var page=await ParseHistoryRows(await response.Content.ReadAsStringAsync());
                if(!historyViews.TryGetValue(session,out var current)||!ReferenceEquals(current,cache))break;
                if(page.Cursor<cache.Cursor){cache.Rows.Clear();cache.Whole="";cache.Blocks=Array.Empty<string>();cache.FormattedCount=0;}
                cache.Rows.AddRange(page.Rows);var more=page.More&&page.Cursor!=cache.Cursor;cache.Cursor=page.Cursor;
                if((historyTask.SelectedItem as HistoryChoice)?.Id!=session){historyReload=true;break;}
                if(!more){complete=true;break;}
            }while(!closing);
            if(!complete||closing)continue;
            if(cache.FormattedCount!=cache.Rows.Count){
                var newRows=cache.Rows.Skip(cache.FormattedCount).ToArray();var count=cache.Rows.Count;var previous=cache.Whole;var oldBlocks=cache.Blocks;
                var formatted=await Task.Run(()=>{
                    var additions=newRows.Select(FormatHistoryEntry).ToArray();var prefix=string.Join("\n\n",additions.Reverse());if(previous.Length>0&&prefix.Length>0)prefix+="\n\n";
                    return (Whole:prefix+previous,Prefix:prefix,Blocks:oldBlocks.Concat(additions).ToArray());
                });
                if(!historyViews.TryGetValue(session,out var current)||!ReferenceEquals(current,cache))continue;
                cache.Whole=formatted.Whole;cache.Blocks=formatted.Blocks;cache.FormattedCount=count;
                if((historyTask.SelectedItem as HistoryChoice)?.Id==session){historyPendingBase=previous;historyPendingPrefix=formatted.Prefix;historyWhole=cache.Whole;}
            }
            cache.Revision=revision;
            if((historyTask.SelectedItem as HistoryChoice)?.Id==session){historyCursor=cache.Cursor;historyWhole=cache.Whole;if(historyFollow||startedEmpty&&!string.IsNullOrWhiteSpace(historySearch.Text)){FilterHistory();await historyRenderTask;}}
        }while(historyReload&&!closing);}
        catch(Exception e){if(!closing)historyStatus.Text="读取这段历史失败："+e.Message;}finally{historyLoading=false;}
    }
    internal static string FormatHistoryEntry(JsonElement row){
        var time=row.TryGetProperty("time",out var t)?DateTimeOffset.FromUnixTimeMilliseconds((long)(t.GetDouble()*1000)).LocalDateTime.ToString("HH:mm:ss"):"";
        return time+"  "+row.GetProperty("text").GetString()+"\n"+string.Join("\n",row.GetProperty("translations").EnumerateObject().Select(x=>x.Value.GetString()).Where(x=>!string.IsNullOrWhiteSpace(x)));
    }
    internal static string FormatHistory(IEnumerable<JsonElement> rows)=>string.Join("\n\n",rows.Reverse().Select(FormatHistoryEntry));
    void ApplyHistoryContent(string content,bool allowPrepend){
        if(ReferenceEquals(content,historyAppliedContent)||historyText.Text==content){historyAppliedContent=content;return;}
        var canPrepend=allowPrepend&&historyFollow&&historyPendingPrefix?.Length>0&&ReferenceEquals(historyAppliedContent,historyPendingBase);
        if(!canPrepend&&content.Length>32768){
            if(!historyRenderTask.IsCompleted&&ReferenceEquals(historyRenderTarget,content))return;
            historyRenderTarget=content;historyRenderTask=FillHistoryDocumentAsync(content,++historyRenderVersion,historySession);return;
        }
        historyRenderVersion++;historyRenderTarget=null;historyRenderTask=Task.CompletedTask;
        historyRendering=true;
        try{
            // A new record is prepended into the existing document instead of rebuilding every paragraph.
            if(allowPrepend&&historyFollow&&historyPendingPrefix?.Length>0&&ReferenceEquals(historyAppliedContent,historyPendingBase)){
                historyText.BeginChange();try{historyText.Select(0,0);historyText.SelectedText=historyPendingPrefix;}finally{historyText.EndChange();}
            }else historyText.Text=content;
            historyAppliedContent=content;if(historyFollow)historyText.ScrollToHome();
        }finally{historyRendering=false;}
    }
    async Task FillHistoryDocumentAsync(string content,long version,string session){
        var query=historySearch.Text.Trim();
        try{
            historyRendering=true;try{historyText.Clear();historyAppliedContent="";}finally{historyRendering=false;}
            for(var offset=0;offset<content.Length;){
                if(closing||version!=historyRenderVersion||historySearch.Text.Trim()!=query||session!=historySession)return;
                var end=Math.Min(content.Length,offset+4096);if(end<content.Length){var boundary=content.LastIndexOf("\n\n",end-1,end-offset,StringComparison.Ordinal);if(boundary>offset)end=boundary+2;}
                var started=System.Diagnostics.Stopwatch.GetTimestamp();var start=historyText.SelectionStart;var selection=historyText.SelectionLength;var vertical=historyText.VerticalOffset;
                historyRendering=true;
                try{historyText.BeginChange();try{historyText.AppendText(content[offset..end]);historyText.Select(start,selection);}finally{historyText.EndChange();}if(historyFollow)historyText.ScrollToHome();else historyText.ScrollToVerticalOffset(vertical);historyText.UpdateLayout();}
                finally{historyRendering=false;}
                historyLayoutBatches++;largestHistoryLayoutBatchMs=Math.Max(largestHistoryLayoutBatchMs,System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                offset=end;
                // Let input and window movement run between bounded document-layout batches.
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
            if(version==historyRenderVersion&&session==historySession&&historySearch.Text.Trim()==query){historyAppliedContent=content;historyRenderTarget=null;if(historyFollow)historyText.ScrollToHome();}
        }catch(Exception e){if(!closing)historyStatus.Text="显示历史失败："+e.Message;}
    }
    void FilterHistory(){
        var version=++historyFilterVersion;var query=historySearch.Text.Trim();var content=historyWhole;
        if(query.Length==0){ApplyHistoryContent(content,true);return;}
        var blocks=historyViews.TryGetValue(historySession,out var cache)&&ReferenceEquals(cache.Whole,content)?cache.Blocks:null;
        if(content.Length<32768){ApplyHistoryContent(SearchHistoryText(content,query,blocks),false);return;}
        _=FilterHistoryBackground(content,query,blocks,version,historySession);
    }
    static string SearchHistoryText(string content,string query,string[]? blocks)=>string.Join("\n\n",(blocks!=null?blocks.Reverse():content.Split("\n\n")).Where(s=>s.Contains(query,StringComparison.OrdinalIgnoreCase)));
    async Task FilterHistoryBackground(string content,string query,string[]? blocks,long version,string session){
        try{
            await Task.Delay(100);if(version!=historyFilterVersion||closing)return;
            var filtered=await Task.Run(()=>SearchHistoryText(content,query,blocks));
            if(version==historyFilterVersion&&!closing&&historySession==session&&ReferenceEquals(historyWhole,content)&&historySearch.Text.Trim()==query){ApplyHistoryContent(filtered,false);await historyRenderTask;}
        }catch(Exception e){if(!closing&&version==historyFilterVersion)historyStatus.Text="搜索历史失败："+e.Message;}
    }
    async Task LoadHistoryAutomatic(){if(historyPageActive){await LoadHistoryDirectory();await LoadHistorySessions();}}
}
