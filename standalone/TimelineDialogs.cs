using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace WzdCaptions;

public partial class TimelineWorkspace : UserControl {
 bool compact;
 public TimelineWorkspace(){
  InitializeComponent();
  Resources.MergedDictionaries.Add(Theme.Create());
  SizeChanged+=(_,_)=>Adjust();
 }
 public void Adjust(){
  Songs.Columns[6].Visibility=Songs.Columns[8].Visibility==Visibility.Visible||ActualWidth<895?Visibility.Collapsed:Visibility.Visible;
  Songs.Columns[7].Visibility=Songs.Columns[8].Visibility==Visibility.Visible||ActualWidth<1010?Visibility.Collapsed:Visibility.Visible;
  if(ActualWidth>0){
   var cols=Songs.Columns;
   bool tips=cols[8].Visibility==Visibility.Visible;
   double free=Math.Max(290,Math.Floor(ActualWidth)-26-cols.Where((c,i)=>c.Visibility==Visibility.Visible&&i!=3&&i!=4&&i!=5&&i!=8).Sum(c=>c.Width.Value));
   double jp=Math.Floor(free*(tips?.35:.413)),cn=Math.Floor(free*.29);
   cols[3].Width=jp;
   if(tips)cols[8].Width=free-jp;
   else{cols[4].Width=cn;cols[5].Width=free-jp-cn;}
  }
  if(ActualHeight>0&&compact!=(ActualHeight<440)){
   compact=ActualHeight<440;
   Evidence.Visibility=compact?Visibility.Collapsed:Visibility.Visible;Fold.Content=compact?"展开":"收起";
  }
  Evidence.MaxHeight=Math.Clamp(ActualHeight*.215,72,170);
  Search.Width=ActualWidth<760?117:170;
  foreach(Button t in Tabs.Children)t.Padding=new Thickness(ActualWidth<740?5:10,0,ActualWidth<740?5:10,0);
 }
}

public sealed partial class MainWindow {
 const string SiteUrl="https://wzdisora.me/tool";
 const string WebTemplate="{a}「{b} / {c}」";
 const string ReviewLabel="仅已审";
 static readonly string[] VisionIds={"auto","ninfer","s","xxs","off"};
 static readonly string[] TitleIds={"off","hymt","reuse","xxs","s"};
 static readonly string[] SubtitleIds={"hymt","xxs","s","off"};
 class TimelineOptions {
  public int Profile{get;set;}
  public int Mode{get;set;}
  public bool Online{get;set;}=false;
  public bool Audio{get;set;}=true;
  public string Vision{get;set;}="off";
  public string Translate{get;set;}="off";
  public string Subtitle{get;set;}="hymt";
 }
 string TimelinePrefs=>Path.Combine(root,"timeline-preferences.json");
 TimelineOptions ReadOptions(){
  try{
   if(File.Exists(TimelinePrefs)){
    var p=JsonSerializer.Deserialize<TimelineOptions>(File.ReadAllText(TimelinePrefs))!;
    if(p.Profile is >=0 and <=2&&p.Mode is >=0 and <=3&&VisionIds.Contains(p.Vision)&&TitleIds.Contains(p.Translate)&&SubtitleIds.Contains(p.Subtitle))return p;
    throw new InvalidDataException();
   }
  }catch{return new TimelineOptions{Online=false,Vision="off",Subtitle="off"};}
  return new TimelineOptions();
 }
 static Brush TimelineBrush(string color)=> (Brush)new BrushConverter().ConvertFromString(color)!;
 static TextBlock Caption(string s,bool subtle=false)=>new(){Text=s,TextWrapping=TextWrapping.Wrap,Foreground=TimelineBrush(subtle?"#A1B9D3":"#EAF3FF"),Margin=new Thickness(0,6,0,6),FontSize=subtle?12:13};
 static ComboBox Choices(string[] items,int index=0)=>new(){ItemsSource=items,SelectedIndex=index,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=34};
 static Button Cmd(string label,Action clicked,bool highlight=false){
  var b=new Button{Content=label,Padding=new Thickness(13,7,13,7),Margin=new Thickness(0,0,6,0)};
  if(highlight){b.Background=TimelineBrush("#146564");b.BorderBrush=TimelineBrush("#449991");}
  b.Click+=(_,_)=>clicked();return b;
 }
 Window FormWindow(string title,int width,out StackPanel body,out WrapPanel footer){
  var w=new Window{Title=title,Width=width,MinWidth=Math.Min(width,510),SizeToContent=SizeToContent.Height,MaxHeight=Math.Max(400,SystemParameters.WorkArea.Height-30),
    FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=13,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=TimelineBrush("#142134"),
    Foreground=Brushes.White,ShowInTaskbar=false,ResizeMode=ResizeMode.CanResize};
  if(IsVisible)w.Owner=this;
  w.Resources.MergedDictionaries.Add(Theme.Create());
  var host=new DockPanel{Margin=new Thickness(20,16,20,18),Background=w.Background};
  var head=Caption(title);head.FontWeight=FontWeights.SemiBold;head.FontSize=19;head.Margin=new Thickness(0,0,0,10);
  DockPanel.SetDock(head,Dock.Top);host.Children.Add(head);
  footer=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
  DockPanel.SetDock(footer,Dock.Bottom);host.Children.Add(footer);
  body=new StackPanel{Margin=new Thickness(0,0,4,0)};
  host.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
  w.Content=host;return w;
 }
 static void Field(Panel host,string name,UIElement input){
  var line=new DockPanel{Margin=new Thickness(0,3,0,3)};
  var label=Caption(name);label.Width=104;label.VerticalAlignment=VerticalAlignment.Center;
  line.Children.Add(label);line.Children.Add(input);host.Children.Add(line);
 }
 static CheckBox Toggle(string label,bool active)=>new(){Content=label,IsChecked=active,Foreground=Brushes.White,Margin=new Thickness(0,7,16,5)};
 Window SettingsForm(TimelineOptions settings,Action<TimelineOptions> saved){
  var w=FormWindow("识别与模型设置",580,out var p,out var actions);
  var streamer=Choices(new[]{"通用 · 自动定位","神楽めあ · mea","結城さくな · sakuna"},settings.Profile);
  var mode=Choices(new[]{"自动 · 分析录像","右侧歌单 · 精细","左上歌单 · 精细","自动 · 重新分析"},settings.Mode);
  var vision=Choices(new[]{"自动 · Qwen 27B，按显存选择运行方式","Qwen 27B · IQ3_S · ninfer 显卡优先","Qwen 27B · IQ3_S · GGUF 混合","Qwen 27B · IQ3_XXS · GGUF 混合（较省显存）","关闭 · 保留常规文字识别"},Array.IndexOf(VisionIds,settings.Vision));
  var translate=Choices(new[]{"关闭 · 只用已有译名","Hy-MT3 · 1.8B 轻量翻译","复用本次歌单识别模型","Qwen 27B · IQ3_XXS","Qwen 27B · IQ3_S"},Array.IndexOf(TitleIds,settings.Translate));
  var subtitle=Choices(new[]{"Hy-MT3 · 1.8B 轻量翻译","Qwen 27B · IQ3_XXS","Qwen 27B · IQ3_S","关闭本地字幕翻译"},Array.IndexOf(SubtitleIds,settings.Subtitle));
  var audio=Toggle("音频分类与开唱估计（AST / Whisper）",settings.Audio);
  var online=Toggle("联网核对候选曲名",settings.Online);
  Field(p,"主播预设",streamer);Field(p,"识别模式",mode);Field(p,"读图与纠错",vision);Field(p,"歌名翻译",translate);
  p.Children.Add(Caption("歌名缺少译名时才提供试译。关闭读图和音频模型仍可按伴奏及画面文字生成草稿。",true));
  var flags=new WrapPanel();flags.Children.Add(audio);flags.Children.Add(online);p.Children.Add(flags);
  p.Children.Add(Caption("联网时只向 Apple 日本区查询候选曲名。录像、截图和音轨保留在本机。",true));
  p.Children.Add(new Separator{Margin=new Thickness(0,10,0,10),Background=TimelineBrush("#33475F")});
  Field(p,"实时字幕翻译",subtitle);
  p.Children.Add(Caption("仅在左侧「翻译设置」选用本地翻译渠道时生效，下次翻译时切换。这里不改变在线渠道。27B 对内存和显存要求高，建议避免和歌单识别同时运行。",true));
  var info=Caption("",true);info.Foreground=TimelineBrush("#FFCE92");p.Children.Add(info);
  var cancel=Cmd("取消",()=>w.Close());cancel.IsCancel=true;actions.Children.Add(cancel);
  actions.Children.Add(Cmd("保存设置",()=>{
   if(vision.SelectedIndex==4&&translate.SelectedIndex==2){info.Text="读图模型已关闭。请选择独立的歌名翻译模型，或关闭歌名翻译。";return;}
   var next=new TimelineOptions{Profile=streamer.SelectedIndex,Mode=mode.SelectedIndex,Vision=VisionIds[vision.SelectedIndex],Translate=TitleIds[translate.SelectedIndex],Subtitle=SubtitleIds[subtitle.SelectedIndex],Online=online.IsChecked==true,Audio=audio.IsChecked==true};
   try{
    File.WriteAllText(TimelinePrefs+".tmp",JsonSerializer.Serialize(next),new UTF8Encoding(false));File.Move(TimelinePrefs+".tmp",TimelinePrefs,true);
    saved(next);w.DialogResult=true;
   }catch(Exception ex){info.Text="未保存设置。"+ex.Message;}
  },true));return w;
 }
 static string WebTime(string? s,bool optional=false){
  if(string.IsNullOrWhiteSpace(s)&&optional)return "???";
  if(!TimeSpan.TryParseExact(s?.Trim(),new[]{@"h\:mm\:ss",@"hh\:mm\:ss"},CultureInfo.InvariantCulture,out var t))throw new FormatException("请检查时间 "+s+"，应为 HH:MM:SS");
  return $"{t.Hours}:{t.Minutes:00}:{t.Seconds:00}";
 }
 static string RenderTimelineText(IEnumerable<SongLine> source,string format,int prefix){
  if(string.IsNullOrWhiteSpace(format))throw new FormatException("请填写曲目格式");
  if(!Regex.IsMatch(format,@"\{[abcde]\}")||Regex.IsMatch(Regex.Replace(format,@"\{[abcde]\}",""),@"[{}]"))throw new FormatException("请用 {a} 到 {e} 的字段，检查花括号是否成对");
  var lines=new List<string>();int number=0;
  foreach(var r in source){
   number++;
   if(string.IsNullOrWhiteSpace(r.Start))continue;
   var start=WebTime(r.Start);
   var end=prefix==0?WebTime(r.End,true):"";
   var info=Regex.Replace(format,@"\{([a-e])\}",m=>(m.Groups[1].Value switch{
    "a"=>r.Original,"b"=>r.Translated,"c"=>r.Singer,"d"=>r.Anime,_=>r.AnimeCN
   }??"").ReplaceLineEndings(" "));
   var leading=prefix switch{0=>$"{start}-{end}-{number:D2}. ",1=>start+" ",2=>$"{number:D2}. ",_=>""};
   lines.Add(leading+info);
  }
  return string.Join("\n",lines);
 }
 static void WriteTimelineText(string path,string text)=>File.WriteAllText(path,text.ReplaceLineEndings("\n"),new UTF8Encoding(false));
 Window TextForm(SongLine[] approved,SongLine[] visible,SongLine[] formal,Action<string> notify){
  var w=FormWindow("导出 TXT",690,out var p,out var actions);
  var scope=Choices(new[]{$"{ReviewLabel} · {approved.Length} 行",$"当前列表 · {visible.Length} 行（草稿）",$"正式歌单 · {formal.Length} 行（草稿）"});
  var prefix=Choices(new[]{"网页默认 · 开始-结束-序号. 曲目信息","开始时间 + 曲目信息","序号 + 曲目信息","仅曲目信息"});
  string[] formats={WebTemplate,"{a} / {c}","{a}「{b}」","{a}","{a}「{b} / {c}」《{d} / {e}》"};
  var preset=Choices(new[]{"网页默认","日文歌名 / 原唱","日文歌名与中文歌名","仅日文歌名","完整资料与出处","自定义"});
  var input=new TextBox{Text=WebTemplate,FontSize=15,MaxLength=360,Name="TemplateInput"};
  Field(p,"导出范围",scope);Field(p,"时间与序号",prefix);Field(p,"格式预设",preset);Field(p,"曲目格式",input);
  var inserts=new WrapPanel{Margin=new Thickness(104,6,0,6)};p.Children.Add(inserts);
  int j=0;foreach(var s in new[]{"日文歌名","中文歌名","原唱","出处","中文出处"}){
   var token="{"+(char)('a'+j++)+"}";
   var b=Cmd(token+" "+s,()=>{var start=input.SelectionStart;input.SelectedText=token;input.Focus();input.Select(start+3,0);});
   b.Padding=new Thickness(7,4,7,4);b.FontSize=12;inserts.Children.Add(b);
  }
  var info=Caption("",true);p.Children.Add(info);
  var preview=new TextBox{Name="TextPreview",IsReadOnly=true,Height=172,IsUndoEnabled=false,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.NoWrap,Background=TimelineBrush("#0D192A")};
  p.Children.Add(preview);
  var cancel=Cmd("取消",()=>w.Close());cancel.IsCancel=true;actions.Children.Add(cancel);
  var save=Cmd("保存 TXT",()=>{
   var picker=new SaveFileDialog{Title="保存时间轴文本",FileName=scope.SelectedIndex==0?"timestamps.txt":"timestamps-草稿.txt",DefaultExt=".txt",Filter="TXT 文本|*.txt",AddExtension=true};
   if(picker.ShowDialog(w)!=true)return;
   if(!AllowTimelineExport(picker.FileName,".txt")){info.Text="请在内置资料目录外保存为 .txt 文件";return;}
   try{WriteTimelineText(picker.FileName,preview.Text);notify("已保存 "+picker.FileName);w.DialogResult=true;}
   catch(Exception e){info.Text="未保存。"+e.Message;}
  },true);
  actions.Children.Add(save);
  void Preview(){
   var data=scope.SelectedIndex switch{0=>approved,1=>visible,_=>formal};
   save.IsEnabled=false;preview.Clear();
   try{
    var sample=scope.SelectedIndex==0&&data.Length==0;
    var shown=sample?visible.Take(3).ToArray():data;
    var result=RenderTimelineText(shown,input.Text,prefix.SelectedIndex);
    preview.Text=result;
    info.Text=sample?"还没有已审行。下方仅试排，可逐行审核后保存，或选择草稿范围。":
     $"预览 · {shown.Count(r=>!string.IsNullOrWhiteSpace(r.Start))} 行，跳过 {shown.Count(r=>string.IsNullOrWhiteSpace(r.Start))} 行无开始时间的记录"+(scope.SelectedIndex==0?"":" · 含未审内容，仅作本地草稿");
    save.IsEnabled=!sample&&result.Length>0;
   }catch(FormatException ex){info.Text=ex.Message;}
  }
  preset.SelectionChanged+=(_,_)=>{if(preset.SelectedIndex>=0&&preset.SelectedIndex<formats.Length)input.Text=formats[preset.SelectedIndex];Preview();};
  input.TextChanged+=(_,_)=>{if(preset.SelectedIndex>=0&&preset.SelectedIndex<formats.Length&&formats[preset.SelectedIndex]!=input.Text)preset.SelectedIndex=formats.Length;Preview();};
  scope.SelectionChanged+=(_,_)=>Preview();prefix.SelectionChanged+=(_,_)=>Preview();Preview();return w;
 }
 bool AllowTimelineExport(string file,string extension)=>Path.GetExtension(file).Equals(extension,StringComparison.OrdinalIgnoreCase)&&!Path.GetFullPath(file).StartsWith(Path.GetFullPath(Path.Combine(root,"Timeline"))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);

 void EditSong(SongLine r,Action changed){
  var w=FormWindow("编辑曲目",555,out var p,out var footer);
  string[] labels={"开始时间","结束时间","日文歌名","中文歌名","原唱","类型","开唱约","备注","出处","中文出处"};
  string[] old={r.Start,r.End,r.Original,r.Translated,r.Singer,r.Kind,r.Vocal,r.Note,r.Anime,r.AnimeCN};
  var boxes=old.Select((x,i)=>new TextBox{Text=x,MaxHeight=82,TextWrapping=i==7?TextWrapping.Wrap:TextWrapping.NoWrap,VerticalScrollBarVisibility=i==7?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden}).ToArray();
  for(int i=0;i<boxes.Length;i++)Field(p,labels[i],boxes[i]);
  p.Children.Add(Caption("修改后需重新审核该行。任何改动只保留在当前草稿。",true));
  var cancel=Cmd("取消",()=>w.Close());cancel.IsCancel=true;footer.Children.Add(cancel);
  footer.Children.Add(Cmd("保存到草稿",()=>{
   var v=boxes.Select(b=>b.Text).ToArray();
   if(!old.SequenceEqual(v)){
    r.Start=v[0];r.End=v[1];r.Original=v[2];r.Translated=v[3];r.Singer=v[4];r.Kind=v[5];r.Vocal=v[6];r.Note=v[7];r.Anime=v[8];r.AnimeCN=v[9];changed();
   }
   w.DialogResult=true;
  },true));w.ShowDialog();
 }
 void TimelineLog(string text){
  var w=FormWindow("运行记录",600,out var p,out var actions);
  p.Children.Add(new TextBox{Text=text,TextWrapping=TextWrapping.Wrap,IsReadOnly=true,MaxHeight=375,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
  var b=Cmd("关闭",()=>w.Close());b.IsCancel=true;actions.Children.Add(b);w.ShowDialog();
 }
 static void TimelineMenu(Button anchor,params (string,Action)[] entries){
  var menu=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,MinWidth=160};
  foreach(var (label,action) in entries){
   var item=new MenuItem{Header=label,Padding=new Thickness(8,6,12,6),Foreground=Brushes.Black};
   item.Resources[typeof(TextBlock)]=new Style(typeof(TextBlock));
   item.Click+=(_,_)=>action();menu.Items.Add(item);
  }
  menu.IsOpen=true;
 }
}
