using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.ObjectModel;
namespace WzdCaptions;
public sealed partial class MainWindow {
 internal void CheckTimeline(string input,string output){
  try{
   var page=(TimelineWorkspace)TimelinePage();
   var grid=page.Songs;
   var rows=(ObservableCollection<SongLine>)grid.ItemsSource;
   var log=new List<string>();
   void Draw(FrameworkElement el,int w,int h,string postfix){
    el.Measure(new Size(w,h));el.Arrange(new Rect(0,0,w,h));el.UpdateLayout();
    var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);image.Render(el);
    var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));
    using var f=File.Create(output+postfix+".png");enc.Save(f);
   }
   void Check(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
   Draw(page,820,540,"-empty");
   foreach(var r in JsonSerializer.Deserialize<SongBatch>(File.ReadAllText(input))!.Rows)rows.Add(r);
   Check(rows.All(r=>!r.Use),"Imported approval");
   void Tab(int tab)=>((Button)page.Tabs.Children[tab]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   Tab(0);
   Draw(page,1120,680,"-main");
   Draw(page,655,385,"-compact");
   Draw(page,830,540,"-normal");
   Check(grid.ActualHeight>=134,"table height");
   for(int i=0;i<4;i++){Tab(i);log.Add($"{((Button)page.Tabs.Children[i]).Content} ({grid.Items.Count})");}
   page.Search.Text="Snow halation";log.Add("search="+grid.Items.Count);page.Search.Clear();
   var test=new SongLine{Original="曲名",Translated="中文",Singer="原唱",Anime="出处",AnimeCN="中文出处",Start="00:00:12",End="01:02:03"};
   test.Use=true;Check(test.Use,"approval");test.Singer="歌手";Check(!test.Use,"review reset");
   Check(RenderTimelineText(new[]{test},WebTemplate,0)=="0:00:12-1:02:03-01. 曲名「中文 / 歌手」","web format");
   test.End="";
   Check(RenderTimelineText(new[]{test},"{d}/{e} {b}{b}",0)=="0:00:12-???-01. 出处/中文出处 中文中文","web custom");
   test.End="00:03:45";
   Check(RenderTimelineText(Enumerable.Repeat(test,12),"{c}",0).EndsWith("-12. 歌手"),"numbering");
   Check(RenderTimelineText(new[]{new SongLine(),test},"{a}",1)=="0:00:12 曲名","blank time");
   try{RenderTimelineText(new[]{test},"{z}",0);throw new Exception("invalid format");}catch(FormatException){}
   Check(!AllowTimelineExport(Path.Combine(root,"Timeline","verified.csv"),".csv"),"protected csv");
   var example2=new SongLine{Original="サンプル",Translated="示例",Singer="A & B",Start="01:01:01",End="01:05:05"};
   var form=TextForm(new[]{test,example2},rows.ToArray(),rows.ToArray(),_=>{});
   Draw((FrameworkElement)form.Content,674,560,"-txt");
   var formGrid=(DockPanel)form.Content;
   var controls=(StackPanel)((ScrollViewer)formGrid.Children[2]).Content;
   var preview=controls.Children.OfType<TextBox>().Single();
   WriteTimelineText(output+".sample.txt",preview.Text);
   var bytes=File.ReadAllBytes(output+".sample.txt");
   Check(System.Text.Encoding.UTF8.GetString(bytes)=="0:00:12-0:03:45-01. 曲名「中文 / 歌手」\n1:01:01-1:05:05-02. サンプル「示例 / A & B」","preview / UTF-8");
   var combos=controls.Children.OfType<DockPanel>().SelectMany(x=>x.Children.OfType<ComboBox>()).ToArray();
   combos[1].SelectedIndex=3;combos[2].SelectedIndex=1;
   Check(preview.Text.StartsWith("曲名 / 歌手"),"switch preset");
   form.Close();
   var settings=SettingsForm(new TimelineOptions(),_=>{});
   Draw((FrameworkElement)settings.Content,564,535,"-settings");settings.Close();
   File.WriteAllText(output,"PASS TXT templates, review, layouts, "+string.Join(" | ",log));
  }catch(Exception e){File.WriteAllText(output,e.ToString());throw;}
 }
}
