using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace WzdCaptions;

public sealed partial class MainWindow {
    internal void VerifyCompactPanel(string? folder){
        const string id="compact-panel-fixture";
        ui.CompactPanel=true;ui.PanelOriginalSize=14;ui.PanelTranslationSize=17;ui.PanelPreviewLines=2;
        var floatingStyle=new CaptionStyle{OriginalFont="Segoe UI",OriginalSize=54,OriginalColor="#FFFFC761",TranslationFont="Microsoft YaHei UI",TranslationSize=68,TranslationColor="#FFBAE3FF"};ui.Styles[id]=floatingStyle;
        var original=string.Join(" ",Enumerable.Repeat("Original subtitle preview keeps the complete text available",18));
        var translation=string.Concat(Enumerable.Repeat("译文预览可以展开查看完整文字，独立悬浮窗字号保持原来的大小。",18));
        var task=JsonSerializer.SerializeToElement(new{id,name="A deliberately long webpage title that should fit on one line without making every card wider",paused=false,queue=0,translation_queue=0,dropped=0,error="",active=new{},history=new[]{new{text=original,translations=new{zh=translation},time=1700000000,latency_ms=200}}});
        var tile=new Tile(this,id);tile.Container.Resources.MergedDictionaries.Add(Theme.Create());tile.Update(task,null);
        MeasureCard(tile.Container,660);var compactHeight=tile.Container.DesiredSize.Height;
        if(compactHeight>155)throw new Exception($"Compact card remains too tall: {compactHeight:F1} DIP");
        var elements=CompactDescendants(tile.Container).ToArray();var source=elements.OfType<TextBlock>().Single(x=>x.Text==original);var translated=elements.OfType<TextBlock>().Single(x=>x.Text==translation);
        if(source.FontSize!=14||translated.FontSize!=17||floatingStyle.SizeFor(true)!=54||floatingStyle.SizeFor(false)!=68)throw new Exception("Panel preview sizes are still coupled to floating subtitle sizes");
        if(double.IsInfinity(source.MaxHeight)||double.IsInfinity(translated.MaxHeight)||source.MaxHeight!=source.LineHeight*2||translated.MaxHeight!=translated.LineHeight*2)throw new Exception("Compact previews do not respect their two-line bound");
        if(elements.OfType<ComboBox>().Any())throw new Exception("Per-task combined-window mode dropdown was not separated from the source card");
        var title=elements.OfType<TextBlock>().Single(x=>x.Text.StartsWith("A deliberately"));if(title.TextTrimming!=TextTrimming.CharacterEllipsis||title.ToolTip is not string hint||!hint.Contains(title.Text))throw new Exception("Compact title lost single-line trimming or complete tooltip");
        var more=elements.OfType<Button>().Single(x=>Equals(x.Content,"更多"));var actions=more.ContextMenu!.Items.OfType<MenuItem>().Select(x=>x.Header?.ToString()).ToArray();
        foreach(var action in new[]{"本路字幕样式","音源 / 词典设置","导出字幕…","移除音源（保留历史）"})if(!actions.Contains(action))throw new Exception("More menu lost existing action: "+action);
        var count=tile.TextAssignments;for(var i=0;i<500;i++)tile.Update(task,null);if(tile.TextAssignments!=count)throw new Exception("Unchanged compact cards rewrote text during polling");
        var expand=elements.OfType<Button>().Single(x=>Equals(x.Content,"展开"));expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));MeasureCard(tile.Container,660);
        if(tile.Container.DesiredSize.Height<=compactHeight*2||!double.IsInfinity(source.MaxHeight)||!double.IsInfinity(translated.MaxHeight)||source.Text!=original||translated.Text!=translation)throw new Exception($"Expanded preview did not restore complete text: compact={compactHeight:F1}, expanded={tile.Container.DesiredSize.Height:F1}, actual={tile.Container.ActualHeight:F1}, source max={source.MaxHeight}, translated max={translated.MaxHeight}, source match={source.Text==original}, translation match={translated.Text==translation}, button={expand.Content}");
        ui.PanelOriginalSize=16;ui.PanelTranslationSize=19;tile.ApplyPanelPreferences();if(!double.IsInfinity(source.MaxHeight)||source.FontSize!=16||translated.FontSize!=19)throw new Exception("Changing panel typography discarded the card's manual expansion");
        tile.ApplyPanelPreferences(true);MeasureCard(tile.Container,660);if(double.IsInfinity(source.MaxHeight))throw new Exception("Global compact preference did not reset expansion");
        ui.CompactPanel=false;tile.ApplyPanelPreferences(true);if(!double.IsInfinity(source.MaxHeight))throw new Exception("Global complete-preview preference did not expand the card");
        ui.CompactPanel=true;ui.PanelPreviewLines=1;tile.ApplyPanelPreferences(true);MeasureCard(tile.Container,660);if(source.MaxHeight!=source.LineHeight||translated.MaxHeight!=translated.LineHeight)throw new Exception("Configured one-line preview bound was ignored");
        if(folder!=null){Directory.CreateDirectory(folder);ui.PanelOriginalSize=14;ui.PanelTranslationSize=17;ui.PanelPreviewLines=2;tile.ApplyPanelPreferences(true);RenderCard(tile.Container,660,Path.Combine(folder,"紧凑音源卡片.png"));}
        tile.Close();Console.WriteLine($"PASS compact source card {compactHeight:F1} DIP at 660px, independent panel typography, bounded preview with full expansion, no window-mode dropdown, complete More actions and unchanged-text no-op. No visible window opened.");
    }
    static void MeasureCard(FrameworkElement card,double width){card.Measure(new Size(width,double.PositiveInfinity));card.Arrange(new Rect(0,0,width,card.DesiredSize.Height));card.UpdateLayout();}
    static IEnumerable<DependencyObject> CompactDescendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var descendant in CompactDescendants(child))yield return descendant;}}
    static void RenderCard(FrameworkElement card,int width,string path){MeasureCard(card,width);var height=(int)Math.Ceiling(card.DesiredSize.Height);var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(card);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(path);encoder.Save(file);}
}

public static class CompactPanelRegressionTest {
    public static void Run(string? folder=null){var app=new Application();var window=new MainWindow();try{window.VerifyCompactPanel(folder);}finally{window.Close();}}
}
