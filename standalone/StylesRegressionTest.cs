using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace WzdCaptions;

public static class StylesRegressionTest {
    public static void Run(){
        var app=new Application();
        var legacy=JsonSerializer.Deserialize<CaptionStyle>("""{"Font":"Segoe UI","Size":40,"Color":"#FF66AAFF","SourceColor":"#FFFFDD66","Outline":3}""")!;
        if(legacy.FontFor(true)!="Segoe UI"||legacy.FontFor(false)!="Segoe UI"||Math.Abs(legacy.SizeFor(true)-28)>.001||legacy.SizeFor(false)!=40||legacy.ColorFor(true)!="#FFFFDD66"||legacy.ColorFor(false)!="#FF66AAFF"||legacy.OutlineFor(true)!=3||legacy.OutlineFor(false)!=3)throw new Exception("Existing style appearance changed during migration");
        legacy.OriginalFont="Microsoft YaHei UI";legacy.OriginalSize=46;legacy.OriginalColor="#FFFF4040";legacy.OriginalOutline=0;
        legacy.TranslationFont="Segoe UI";legacy.TranslationSize=20;legacy.TranslationColor="#FF4080FF";legacy.TranslationOutline=5;
        var restored=JsonSerializer.Deserialize<CaptionStyle>(JsonSerializer.Serialize(legacy))!;
        if(restored.FontFor(true)!="Microsoft YaHei UI"||restored.FontFor(false)!="Segoe UI"||restored.SizeFor(true)!=46||restored.SizeFor(false)!=20||restored.OutlineFor(true)!=0||restored.OutlineFor(false)!=5)throw new Exception("Independent styles lost on JSON round-trip");
        var original=new OutlinedCaption{Text="ORIGINAL TEXT",CaptionStyle=restored,Original=true};var translation=new OutlinedCaption{Text="TRANSLATED TEXT",CaptionStyle=restored};original.ApplyStyle();translation.ApplyStyle();
        var a=Draw(original,900,100);var b=Draw(translation,900,100);
        if(original.DesiredSize.Height<=translation.DesiredSize.Height||ColoredPixels(a,true)<20||ColoredPixels(b,false)<20)throw new Exception("Original/translation typography or fill was shared");
        // A color edit must retain expensive text geometry. Width changes retain their own layouts.
        var builds=original.GeometryBuilds;restored.OriginalColor="#FFFF8050";original.ApplyStyle();Draw(original,900,100);if(original.GeometryBuilds!=builds)throw new Exception("Color-only edit rebuilt text geometry");
        Draw(original,860,100);var formats=original.FormatBuilds;builds=original.GeometryBuilds;
        for(var i=0;i<8;i++){original.InvalidateMeasure();original.InvalidateVisual();Draw(original,i%2==0?900:860,100);}
        if(original.FormatBuilds!=formats||original.GeometryBuilds!=builds)throw new Exception("Measure/render width alternation rebuilt cached layouts");
        var overlay=new CaptionOverlay(restored);overlay.Update(new[]{("A","First original","First translation"),("B","Second original","Second translation")},true);
        var panel=(StackPanel)((ScrollViewer)((Border)overlay.Content).Child).Content;
        var texts=panel.Children.OfType<OutlinedCaption>().ToArray();Draw((FrameworkElement)overlay.Content,900,320);var unchanged=texts[2];var unchangedFormats=unchanged.FormatBuilds;var unchangedGeometry=unchanged.GeometryBuilds;
        overlay.Update(new[]{("A","Updated original","Updated translation"),("B","Second original","Second translation")},true);Draw((FrameworkElement)overlay.Content,900,320);
        if(!ReferenceEquals(texts[2],panel.Children.OfType<OutlinedCaption>().ElementAt(2))||unchanged.FormatBuilds!=unchangedFormats||unchanged.GeometryBuilds!=unchangedGeometry)throw new Exception("Another source's update invalidated unchanged caption layout");
        restored.ShowOriginal=false;overlay.Apply();if(texts[0].Visibility!=Visibility.Collapsed||texts[1].Visibility!=Visibility.Visible)throw new Exception("Original visibility also affected translation");overlay.Close();
        var callbacks=0;var editor=new StyleEditor(restored,()=>callbacks++);
        var pickers=LogicalDescendants(editor).OfType<CaptionColorPicker>().ToArray();if(pickers.Length!=2)throw new Exception("Independent color selectors missing");
        var originalPicker=pickers.Single(p=>(string)p.Tag=="original-color");var combo=originalPicker.Children.OfType<ComboBox>().Single();var oldTranslated=restored.ColorFor(false);
        combo.SelectedItem=combo.Items.OfType<ComboBoxItem>().Single(x=>(string)x.Tag=="#FFFFE16A");
        if(restored.ColorFor(true)!="#FFFFE16A"||restored.ColorFor(false)!=oldTranslated||callbacks!=1)throw new Exception("Visible palette did not update only its own text layer");
        if(LogicalDescendants(editor).OfType<TextBox>().Any(t=>t.Text.StartsWith('#')))throw new Exception("Raw hexadecimal color entry is still required");
        editor.Close();
        Console.WriteLine("PASS legacy style compatibility, independent font/size/color/outline/visibility, JSON persistence, real WPF fill rendering, named color palette, retained geometry and unchanged-row layouts. No visible window or color dialog opened.");
    }
    static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject parent){foreach(var value in LogicalTreeHelper.GetChildren(parent)){if(value is not DependencyObject child)continue;yield return child;foreach(var descendant in LogicalDescendants(child))yield return descendant;}}
    static RenderTargetBitmap Draw(FrameworkElement element,int width,int height){element.Measure(new Size(width,height));element.Arrange(new Rect(0,0,width,height));element.UpdateLayout();var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);bitmap.Render(element);return bitmap;}
    static int ColoredPixels(BitmapSource bitmap,bool red){var stride=bitmap.PixelWidth*4;var pixels=new byte[stride*bitmap.PixelHeight];bitmap.CopyPixels(pixels,stride,0);var count=0;for(var i=0;i<pixels.Length;i+=4)if(pixels[i+3]>80&&(red?pixels[i+2]>pixels[i]+30:pixels[i]>pixels[i+2]+30))count++;return count;}
}
