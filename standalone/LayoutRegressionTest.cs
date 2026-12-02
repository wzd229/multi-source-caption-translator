using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
namespace WzdCaptions;
public static class LayoutRegressionTest {
    public static void Run(string folder){
        Directory.CreateDirectory(folder);var app=new Application();
        var chunks=new[]{"今時点で大変あと","高低差がある階段とか坂とか","途中で"};var joined=MainWindow.JoinCaption(chunks);if(joined.Contains('\n')||joined!=string.Concat(chunks))throw new Exception("CJK caption still forces sentence breaks");if(MainWindow.JoinCaption(new[]{"Thank you.","See you soon."})!="Thank you. See you soon.")throw new Exception("English spacing broken");
        var flow=new OutlinedCaption{Text=joined};var hard=new OutlinedCaption{Text=string.Join("\n",chunks)};flow.Measure(new Size(1100,double.PositiveInfinity));hard.Measure(new Size(1100,double.PositiveInfinity));if(flow.DesiredSize.Height>=hard.DesiredSize.Height)throw new Exception("Continuous captions do not fill available line width");
        var overlay=new CaptionOverlay(new CaptionStyle{Width=980,Background=.25,Size=30});overlay.Update(new[]{("直播网页 · 日语频道",joined,"此时非常困难。有高度差的楼梯或斜坡，在路上也需要留意。")},true);var panel=(StackPanel)((ScrollViewer)((Border)overlay.Content).Child).Content;var name=panel.Children.OfType<TextBlock>().Single();if(name.Text!="直播网页 · 日语频道"||name.Visibility!=Visibility.Visible||name.FontSize>13)throw new Exception("Independent source label missing");var original=panel.Children.OfType<OutlinedCaption>().First();overlay.Update(new[]{("直播网页 · 日语频道",joined+"。","连续排版，空间够用时在同一行继续显示。")},true);if(!ReferenceEquals(original,panel.Children.OfType<OutlinedCaption>().First()))throw new Exception("Caption controls rebuilt instead of reused");
        Draw((FrameworkElement)overlay.Content,980,200,Path.Combine(folder,"连续字幕与网页名.png"));overlay.Close();
        var box=new TextBox{Text=string.Join("\n",Enumerable.Range(0,120).Select(i=>$"14:42:{i%60:00}  双语字幕记录 {i}")),IsReadOnly=true,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Width=600,Height=320};box.Resources.MergedDictionaries.Add(Theme.Create());Draw(box,600,320,Path.Combine(folder,"历史滚动条.png"));var bars=Descendants(box).OfType<ScrollBar>().Where(x=>x.Orientation==Orientation.Vertical).ToArray();if(bars.Length==0||bars.Any(x=>x.Width>12))throw new Exception("Quiet scrollbar template not applied");
        Console.WriteLine("PASS continuous CJK/English wrapping, compact source label, retained caption controls, rounded narrow scrollbar and invisible WPF rendering.");
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}}
    static void Draw(FrameworkElement element,int width,int height,string path){element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
}
