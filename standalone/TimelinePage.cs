using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Collections.ObjectModel;
using Microsoft.Win32;
namespace WzdCaptions;
public sealed partial class MainWindow {
 public class SongLine {
  string? approved;
  [System.Text.Json.Serialization.JsonIgnore]
  public string Badge=>Use?"已审核":Status.Contains("有建议")?"有建议":Status.Contains("手改")?"手改待核":Status.Contains("画面待核")?"画面待核":Status.Contains("同名待核")?"署名待核":Status.Contains("近似")?"近似待核":Status.Contains("同名同歌手")&&!Suggestion.Contains("存疑")?"署名一致":Status=="离线"?"仅本地":"待核对";
  [System.Text.Json.Serialization.JsonIgnore]
  public string BadgeColor=>Use?"#70DDC0":Badge=="署名一致"?"#8ECCFB":"#F6C27F";
  string Signature()=>JsonSerializer.Serialize(new[]{Start,End,Original,Translated,Singer,Anime,AnimeCN,Kind,Vocal,Note});
  [System.Text.Json.Serialization.JsonIgnore]
  public bool Use{get=>approved!=null&&approved==Signature();set=>approved=value?Signature():null;}
  public string Vision{get;set;}="";
  public string Raw{get;set;}="";
  public string Basis{get;set;}="";
  public string Local{get;set;}="";
  public string Online{get;set;}="";
  public string WebUrl{get;set;}="";
  public string Status{get;set;}="";
  public string Suggestion{get;set;}="";
  public string ProposedTitle{get;set;}="";
  public string ProposedArtist{get;set;}="";
  public string ProposedCN{get;set;}="";
  public string Start{get;set;}="";
  public string End{get;set;}="";
  public string Original{get;set;}="";
  public string Translated{get;set;}="";
  public string Singer{get;set;}="";
  public string Anime{get;set;}="";
  public string AnimeCN{get;set;}="";
  public string Kind{get;set;}="歌单";
  public string Vocal{get;set;}="";
  public string Note{get;set;}="";
  public string Advice{get;set;}="";
 }
 public record SongBatch(SongLine[] Rows,string Notes);
 Action? editTimelineOptions;
 UIElement TimelinePage(){
  var panel=new TimelineWorkspace();
  var grid=panel.Songs;var msg=panel.Message;var query=panel.Search;
  var rows=new ObservableCollection<SongLine>();grid.ItemsSource=rows;grid.FrozenColumnCount=3;
  var options=ReadOptions();
  var view=CollectionViewSource.GetDefaultView(rows);
  var tabs=new List<Button>();int current=0,filter=0;
  Process? running=null;
  string details="";
  string ConfigSummary()=>new[]{"通用定位","神楽めあ","結城さくな"}[options.Profile]+"   ·   "+(options.Vision switch{"off"=>"常规识别","xxs"=>"Qwen XXS","auto"=>"Qwen 自动",_=>"Qwen "+options.Vision})+"   ·   "+(options.Online?"联网核对":"仅本地");
  msg.Text=ConfigSummary();
  void SetBusy(bool busy){
   panel.StopJob.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
   panel.StopJob.IsEnabled=busy;
   foreach(var button in new[]{panel.Settings,panel.OpenFile,panel.More,panel.CopyToWeb,panel.Export,panel.Edit,panel.Adopt})button.IsEnabled=!busy;
   query.IsEnabled=panel.Tabs.IsEnabled=grid.IsEnabled=panel.Filter.IsEnabled=!busy;
   if(!busy)ShowEvidence();
  }
  bool NeedsReview(SongLine r)=>!r.Use;
  bool Editing(SongLine r)=>new[]{"试唱","试放","试音","初唱","改词","即兴"}.Contains(r.Kind)
    ||new[]{"重开","重唱","切断","调高","只唱","前奏","重新","重来","停下","调音","重复","改词","连续多首","唱到","开头有说话"}.Any(s=>r.Note.Contains(s))
    ||r.Note.Contains("开场台词")
    ||(r.Kind=="歌单"&&TimeSpan.TryParse(r.Start,out var a)&&TimeSpan.TryParse(r.End,out var b)&&(b-a).TotalSeconds<115);
  void Summarize(){
   foreach(var r in rows)r.Advice="";
   foreach(var group in rows.Where(r=>!string.IsNullOrWhiteSpace(r.Original)&&!r.Original.Contains("待确认")).GroupBy(r=>r.Original)){
    var song=group.FirstOrDefault(r=>r.Kind=="歌单");
    if(song==null)continue;
    var tips=group.Where(r=>r!=song).Select(r=>$"{r.Start}–{r.End} {r.Kind}").ToList();
    if(Editing(song)||tips.Count>0){
     if(!string.IsNullOrWhiteSpace(song.Note))tips.Insert(0,song.Note);
     if(TimeSpan.TryParse(song.Start,out var a)&&TimeSpan.TryParse(song.End,out var b)&&(b-a).TotalSeconds<115)tips.Insert(0,$"短版 {(int)(b-a).TotalSeconds} 秒");
     song.Advice=string.Join("  /  ",tips);
    }
   }
  }
  void ShowEvidence(){
   if(grid.SelectedItem is not SongLine r){panel.Inspector.Visibility=Visibility.Collapsed;return;}
   panel.Inspector.Visibility=Visibility.Visible;
   string F(string? s)=>string.IsNullOrWhiteSpace(s)?"—":s;
   panel.Selected.Text=F(r.Original)+"   ·   "+r.Kind+"   ·   "+r.Start+" – "+r.End+(string.IsNullOrEmpty(r.Vocal)?"":"   ·   开唱约 "+r.Vocal);
   panel.Selected.ToolTip=panel.Selected.Text;
   panel.Raw.Text=F(r.Raw);panel.Vision.Text=F(r.Vision)+(string.IsNullOrEmpty(r.Basis)?"":"  ·  "+r.Basis);
   panel.Local.Text=F(r.Local);panel.Online.Text=F(r.Status)+(string.IsNullOrWhiteSpace(r.Online)?"":"  ·  "+r.Online);
   panel.Advice.Text=F(r.Suggestion);panel.Notes.Text=F(string.IsNullOrEmpty(r.Advice)?r.Note:r.Advice);
   panel.SourceLink.Visibility=string.IsNullOrWhiteSpace(r.WebUrl)?Visibility.Collapsed:Visibility.Visible;
   panel.SourceLink.ToolTip=r.WebUrl;
   panel.Origin.Text=string.Join("  ·  ",new[]{r.Anime,r.AnimeCN}.Where(x=>!string.IsNullOrWhiteSpace(x)));
   if(panel.Origin.Text=="")panel.Origin.Text="—";
   panel.Adopt.Visibility=string.IsNullOrWhiteSpace(r.ProposedArtist+r.ProposedCN+r.ProposedTitle)?Visibility.Collapsed:Visibility.Visible;
   panel.Evidence.ScrollToTop();
  }
  grid.SelectionChanged+=(_,_)=>ShowEvidence();
  bool Show(SongLine r,int tab)=>tab switch{
    0=>r.Kind=="歌单"||r.Kind=="未对齐",
    1=>r.Kind!="歌单"&&!new[]{"未对齐","音频候选","疑似背景音乐","试音","试放"}.Contains(r.Kind)&&!r.Original.Contains("待确认"),
    2=>r.Advice.Length>0,3=>NeedsReview(r),4=>true,5=>NeedsReview(r)&&(r.Status.Contains("待核")||r.Status.Contains("有建议")||r.Status.Contains("无匹配")||r.Status.Contains("网络不可用")||r.Original.Contains("待确认")||string.IsNullOrWhiteSpace(r.Singer)||r.Suggestion.Contains("存疑")||r.Suggestion.Contains("证据不足")),_=>true};
  string[] titles={"正式歌单","额外片段","剪辑提示","","全部"};
  int[] sections={0,1,2,4};
  bool Filtered(SongLine r)=>filter switch{1=>Show(r,5),2=>!r.Use,3=>r.Use,_=>true};
  void Counts(){
   for(int i=0;i<tabs.Count;i++){
    int n=sections[i];var tab=tabs[i];
    tab.Content=titles[n]+"  "+rows.Count(r=>Show(r,n));
    tab.BorderBrush=current==n?TimelineBrush("#71DFCF"):Brushes.Transparent;
    tab.Foreground=TimelineBrush(current==n?"#84E5D7":"#ADBED5");
    tab.FontWeight=current==n?FontWeights.SemiBold:FontWeights.Normal;
   }
   panel.Filter.Content=new[]{"审核筛选","优先核对","待审核","已审核"}[filter]+"  ▾";
   panel.Progress.Text=rows.Count==0?"":$"已审 {rows.Count(r=>r.Use)} / {rows.Count}";
   panel.Empty.Visibility=grid.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
   panel.EmptyTitle.Text=rows.Count==0?"拖入录像或 CSV 文件":"没有符合条件的曲目";
   panel.EmptyNote.Text=rows.Count==0?"本地分析  ·  曲库只读  ·  逐行审核":"尝试切换分类或清除筛选";
   panel.Hint.Visibility=query.Text.Length>0?Visibility.Collapsed:Visibility.Visible;
  }
  void Refresh(int section,SongLine? keep=null){
   Commit();current=section;Summarize();string q=query.Text.Trim();
   view.Filter=item=>item is SongLine r&&Show(r,current)&&Filtered(r)&&string.Join(" ",r.Original,r.Translated,r.Singer,r.Start,r.End,r.Note,r.Kind,r.Raw,r.Vision,r.Suggestion,r.Online,r.Local).Contains(q,StringComparison.OrdinalIgnoreCase);
   foreach(var k in new[]{4,5,9})grid.Columns[k].Visibility=current==2?Visibility.Collapsed:Visibility.Visible;
   grid.Columns[8].Visibility=current==2?Visibility.Visible:Visibility.Collapsed;
   panel.Adjust();Counts();
   if(grid.Items.Count>0){
    grid.SelectedItem=keep!=null&&grid.Items.Contains(keep)?keep:grid.Items[0];
    grid.ScrollIntoView(grid.SelectedItem);
   }
   ShowEvidence();
  }
  foreach(int n in sections){
   var b=new Button{Style=(Style)panel.Resources["Tab"],Tag=n,ToolTip=n==1?"额外识别出的歌曲片段":n==2?"剪辑时需要特别注意的地方":titles[n]};
   b.Click+=(_,_)=>{query.Clear();Refresh(n);};tabs.Add(b);panel.Tabs.Children.Add(b);
  }
  void SetFilter(int next){filter=next;query.Clear();Refresh(4);}
  panel.Filter.Click+=(_,_)=>TimelineMenu(panel.Filter,("不限审核状态",()=>SetFilter(0)),($"优先核对  {rows.Count(r=>Show(r,5))}",()=>SetFilter(1)),($"待审核  {rows.Count(r=>!r.Use)}",()=>SetFilter(2)),($"已审核  {rows.Count(r=>r.Use)}",()=>SetFilter(3)));
  query.TextChanged+=(_,_)=>Refresh(query.Text.Length==0?current:4);
  panel.Fold.Click+=(_,_)=>{bool fold=panel.Evidence.Visibility==Visibility.Visible;panel.Evidence.Visibility=fold?Visibility.Collapsed:Visibility.Visible;panel.Fold.Content=fold?"展开":"收起";};
  panel.Log.Click+=(_,_)=>TimelineLog(details);
  editTimelineOptions=()=>{
   if(running!=null){MessageBox.Show("请等待当前任务完成后再切换模型。");return;}
   SettingsForm(options,next=>{options=next;msg.Text="设置已保存   ·   "+ConfigSummary();}).ShowDialog();
  };
  panel.Settings.Click+=(_,_)=>editTimelineOptions();
  panel.SourceLink.Click+=(_,_)=>Act(()=>{if(grid.SelectedItem is SongLine r&&!string.IsNullOrWhiteSpace(r.WebUrl)){Clipboard.SetText(r.WebUrl);msg.Text="已复制发行资料链接。";}});
  panel.Visit.Click+=(_,_)=>{
   try{Process.Start(new ProcessStartInfo(SiteUrl){UseShellExecute=true});msg.Text="已请求打开时间轴网页，未发送表格内容。";}
   catch(Exception ex){msg.Text="无法打开网页 "+SiteUrl+"  "+ex.Message;}
  };
  Refresh(0);
  void Commit(){grid.CommitEdit(DataGridEditingUnit.Cell,true);grid.CommitEdit(DataGridEditingUnit.Row,true);}
  void Stop(){if(running is {HasExited:false})running.Kill(true);}
  Closed+=(_,_)=>Stop();
  var folder=Path.Combine(root,"Timeline");
  string? lastRecording=null;
  async Task LoadSong(string path,bool lookup=false,bool force=false){
   if(running!=null)return;
   Commit();
   if(lookup&&rows.Count==0){msg.Text="请先导入录像或时间轴";return;}
   if(lookup&&rows.Any(r=>r.Use)&&MessageBox.Show("重新核对会保留手改内容，成功后会清空所有已审标记。是否继续？","重新核对资料",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
   if(!lookup&&rows.Count>0&&MessageBox.Show("分析成功后将替换当前表格。是否继续？","歌回时间轴",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
   string python=Environment.GetEnvironmentVariable("WZD_TIMELINE_PYTHON")??Path.Combine(root,"runtime","python.exe");
   if(!File.Exists(python))python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python310\python.exe");
   if(!File.Exists(python)){msg.Text="找不到时间轴 Python 环境。请检查 runtime 目录或设置 WZD_TIMELINE_PYTHON。";return;}
   var job=Directory.CreateDirectory(Path.Combine(folder,"run_"+Guid.NewGuid().ToString("N")));
   var tmp=Path.Combine(job.FullName,"result.json");
   if(lookup){path=Path.Combine(job.FullName,"补全资料.json");File.WriteAllText(path,JsonSerializer.Serialize(rows));}
   var info=new ProcessStartInfo(python){CreateNoWindow=true,UseShellExecute=false,WorkingDirectory=folder,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
   if(File.Exists(Path.Combine(root,"runtime","python.exe"))){
    info.Environment["PYTHONNOUSERSITE"]="1";
    if(ReleaseSetup.LoadExisting(root) is {} config){
     info.Environment["WZD_WHISPER_MODEL"]=config["model"];
     info.Environment["WZD_WHISPER_DEVICE"]=config["device"];
     if(!string.IsNullOrWhiteSpace(config["cudaDlls"]))info.Environment["PATH"]=config["cudaDlls"]+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH");
    }
   }
   foreach(var arg in new[]{"-X","utf8","-B","-u",Path.Combine(folder,"程序","timeline.py"),path,force?"3":options.Mode.ToString(),tmp})info.ArgumentList.Add(arg);
   if(lookup)info.ArgumentList.Add("lookup");
   info.ArgumentList.Add(new[]{"auto","mea","sakuna"}[options.Profile]);
   if(options.Online)info.ArgumentList.Add("online");
   info.ArgumentList.Add("vision="+options.Vision);
   info.ArgumentList.Add("trans="+options.Translate);
   if(!options.Audio)info.ArgumentList.Add("basic-audio");
   using var proc=new Process{StartInfo=info};
   var sw=Stopwatch.StartNew();var tick=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
   string progress="正在载入 "+Path.GetFileName(path);
   tick.Tick+=(_,_)=>msg.Text=sw.Elapsed.ToString(@"hh\:mm\:ss")+"   "+progress;
   try{
    msg.Text=progress;SetBusy(true);
    proc.Start();running=proc;tick.Start();
    var errors=proc.StandardError.ReadToEndAsync();
    while(await proc.StandardOutput.ReadLineAsync() is string line)progress=line;
    await proc.WaitForExitAsync();var err=(await errors).Trim();
    if(proc.ExitCode!=0){msg.Text=proc.ExitCode==-1?"已停止":"分析未完成："+err.Substring(Math.Max(0,err.Length-320));return;}
    var result=JsonSerializer.Deserialize<SongBatch>(File.ReadAllText(tmp))!;
    if(!lookup)lastRecording=path.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)?null:path;
    rows.Clear();foreach(var row in result.Rows){row.Use=false;rows.Add(row);}
    filter=0;query.Clear();Refresh(rows.Any(r=>Show(r,0))?0:rows.Any(r=>Show(r,1))?1:4);
    var origin=lookup?"重新核对":result.Notes.Contains("已复用历史")?"历史复核表":lastRecording==null?"导入 CSV":force||options.Mode==3?"本次重新识别 · 已跳过复核表":"本次录像识别";
    details=origin+"\n"+result.Notes;panel.Log.Visibility=Visibility.Visible;
    msg.Text=(new[]{"未启动","失败","未完成"}.Any(result.Notes.Contains)?"部分步骤未完成，请看运行记录  ·  ":"")+$@"正式歌单 {rows.Count(r=>Show(r,0))} 首   ·   优先核对 {rows.Count(r=>Show(r,5))} 行   ·   请逐行审核   ·   耗时 {sw.Elapsed:hh\:mm\:ss}"+(lookup?"":"   ·   "+Path.GetFileName(path));
   }catch(Exception e){msg.Text=e.Message;}
   finally{tick.Stop();running=null;SetBusy(false);try{job.Delete(true);}catch(IOException){msg.Text+=" 临时文件未清理："+job.FullName;}}
  }
  panel.PreviewDragOver+=(_,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
  panel.PreviewDrop+=async(_,e)=>{e.Handled=true;if(e.Data.GetData(DataFormats.FileDrop) is string[] paths&&paths.Length>0)await LoadSong(paths[0]);};
  void Act(Action action){
   try{Commit();if(running==null)action();}catch(Exception ex){msg.Text="操作未完成。"+ex.Message;}
  }
  panel.OpenFile.Click+=async(_,_)=>{var d=new OpenFileDialog{Filter="录像或时间轴|*.mp4;*.mkv;*.webm;*.flv;*.mov;*.ts;*.csv;*.m4a;*.mp3;*.wav|所有文件|*.*"};if(d.ShowDialog()==true)await LoadSong(d.FileName);};
  panel.StopJob.Click+=(_,_)=>Stop();
  async Task Reanalyze(){
   var src=lastRecording;
   if(src==null||!File.Exists(src)){
    var d=new OpenFileDialog{Title="重新分析录像",Filter="录像|*.mp4;*.mkv;*.webm;*.flv;*.mov;*.ts;*.m4v|所有文件|*.*"};
    if(d.ShowDialog()!=true)return;src=d.FileName;
   }
   await LoadSong(src,false,true);
  }
  void AddSong(){
   filter=0;query.Clear();var row=new SongLine();rows.Add(row);Refresh(4,row);
  }
  panel.Adopt.Click+=(_,_)=>Act(()=>{
   if(grid.SelectedItem is not SongLine r)return;
   if(string.IsNullOrWhiteSpace(r.ProposedTitle+r.ProposedCN+r.ProposedArtist)){msg.Text="这行没有可直接采用的修改。";return;}
   if(MessageBox.Show("只修改当前草稿，不写入曲库。\n"+r.Original+"\n"+r.Suggestion+"\n修改后请重新审核。","采用本行建议？",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
   r.Use=false;
   if(!string.IsNullOrWhiteSpace(r.ProposedTitle))r.Original=r.ProposedTitle;
   if(!string.IsNullOrWhiteSpace(r.ProposedCN))r.Translated=r.ProposedCN;
   if(!string.IsNullOrWhiteSpace(r.ProposedArtist))r.Singer=r.ProposedArtist;
   r.Suggestion="已采用到草稿，请确认。";r.Status="已改待核";r.ProposedTitle=r.ProposedCN=r.ProposedArtist="";
   Refresh(current,r);
  });
  void ExportCsv(){
   var save=new SaveFileDialog{Filter="CSV|*.csv",FileName="歌曲时间轴.csv"};if(save.ShowDialog()!=true)return;
   if(!AllowTimelineExport(save.FileName,".csv")){
    msg.Text="内置曲库与复核表只读。请将草稿另存到其他文件夹。";return;
   }
   using var f=new StreamWriter(save.FileName,false,new UTF8Encoding(true));
   f.WriteLine("开始时间,结束时间,日文歌名,中文歌名,原唱,类型,开唱约,备注,出处,中文出处,人工已审,原识别,视觉识别,识别依据,本地曲库,核对状态,联网发行资料,纠错建议,资料链接");
   static string Csv(string? s){s??="";if(s.TrimStart() is {Length:>0} t&&"=+-@".Contains(t[0]))s="'"+s;return "\""+s.Replace("\"","\"\"")+"\"";}
   foreach(var r in rows)f.WriteLine(string.Join(",",new[]{r.Start,r.End,r.Original,r.Translated,r.Singer,r.Kind,r.Vocal,r.Note,r.Anime,r.AnimeCN,r.Use.ToString(),r.Raw,r.Vision,r.Basis,r.Local,r.Status,r.Online,r.Suggestion,r.WebUrl}.Select(Csv)));
   msg.Text="已导出全部草稿和审核标记，重新导入需要再确认。"+save.FileName;
  }
  panel.More.Click+=(_,_)=>TimelineMenu(panel.More,
   ("重新识别录像",()=>_=Reanalyze()),("重新核对资料",()=>_=LoadSong("",true)),("新增一行",()=>Act(AddSong)),("导出草稿 CSV",()=>Act(ExportCsv)));
  panel.Export.Click+=(_,_)=>Act(()=>{
   if(rows.Count==0){msg.Text="请先打开录像或时间轴。";return;}
   var reviewed=rows.Where(r=>r.Use).OrderBy(r=>r.Start).ToArray();
   TextForm(reviewed,grid.Items.Cast<SongLine>().ToArray(),rows.Where(r=>Show(r,0)).ToArray(),s=>msg.Text=s).ShowDialog();
  });
  panel.CopyToWeb.Click+=(_,_)=>Act(()=>{
   var selected=rows.Where(r=>r.Use).OrderBy(r=>r.Start).ToArray();
   if(selected.Length==0){msg.Text="没有已审核的行。核对后逐行勾选「已审」。";return;}
   long prev=-1;
   foreach(var r in selected){
    string issue="";
    if(string.IsNullOrWhiteSpace(r.Original)||r.Original.Contains("待确认"))issue="缺少已确认的歌名";
    else if(!TimeSpan.TryParseExact(r.Start,@"hh\:mm\:ss",null,out var a)||!TimeSpan.TryParseExact(r.End,@"hh\:mm\:ss",null,out var b)||b<=a)issue="起止时间无效，请按 HH:MM:SS 填写";
    else if(a.Ticks<prev)issue="与上一首重叠，上首结束于 "+TimeSpan.FromTicks(prev);
    else prev=b.Ticks;
    if(issue!=""){filter=0;query.Clear();Refresh(4);grid.SelectedItem=r;grid.ScrollIntoView(r);msg.Text=r.Start+" "+r.Original+" · "+issue;return;}
   }
   Clipboard.SetText(JsonSerializer.Serialize(new{format="wzd.timeline.1",rows=selected.Select(r=>new{original=r.Original,translated=r.Translated??"",singer=r.Singer??"",anime=r.Anime??"",animeCN=r.AnimeCN??"",start=r.Start,end=r.End})}));
   msg.Text=$"已复制 {selected.Length} 首。打开网站空白时间轴，在填表扩展中粘贴并确认。";
  });
  static void Invalidate(SongLine row){
   row.Use=false;row.Status="手改待核";row.ProposedTitle=row.ProposedCN=row.ProposedArtist="";row.Suggestion="内容已修改，请重新核对。";
  }
  panel.Edit.Click+=(_,_)=>Act(()=>{
   if(grid.SelectedItem is SongLine r)EditSong(r,()=>{Invalidate(r);Refresh(current,r);});
  });
  void AfterReview(){
   if(running!=null||closing)return;
   if(view is System.ComponentModel.IEditableCollectionView edit&&edit.IsEditingItem)return;
   Summarize();grid.Items.Refresh();Counts();ShowEvidence();
   msg.Text="仅已审行可复制到网站，编辑将撤销该行审核。";
  }
  grid.PreviewMouseLeftButtonDown+=(_,e)=>{
   if(e.OriginalSource is not Visual v)return;
   DependencyObject? element=v;
   while(element!=null&&element is not DataGridCell)element=VisualTreeHelper.GetParent(element);
   if(element is not DataGridCell cell||cell.Column!=grid.Columns[0]||cell.DataContext is not SongLine row)return;
   e.Handled=true;if(e.ClickCount!=1)return;
   Commit();grid.SelectedItem=row;grid.CurrentCell=new DataGridCellInfo(row,grid.Columns[0]);
   row.Use=!row.Use;AfterReview();
  };
  grid.CellEditEnding+=(_,e)=>{
   if(e.EditAction!=DataGridEditAction.Commit||e.Row.Item is not SongLine row)return;
   if(e.Column!=grid.Columns[0])Invalidate(row);
   Dispatcher.BeginInvoke(new Action(AfterReview));
  };
  grid.RowEditEnding+=(_,_)=>Dispatcher.BeginInvoke(new Action(AfterReview));
  return panel;
 }
}
