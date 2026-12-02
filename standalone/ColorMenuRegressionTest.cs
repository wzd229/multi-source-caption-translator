using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace WzdCaptions;

public static class ColorMenuRegressionTest {
    public static void Run(string? output=null){
        var app=new Application();var owner=new Window();owner.Resources.MergedDictionaries.Add(Theme.Create());
        var selected="";var picker=new CaptionColorPicker(owner,"#FFD0D9E5",v=>selected=v);owner.Content=picker;
        var combo=picker.Children.OfType<ComboBox>().Single();var results=new List<object>();
        foreach(var scale in new[]{1.0,1.25,1.5,2.0}){
            picker.LayoutTransform=new ScaleTransform(scale,scale);
            foreach(var width in new[]{360.0,520.0,920.0,1600.0}){
                for(var i=0;i<32;i++){
                    picker.Measure(new Size(width,double.PositiveInfinity));picker.Arrange(new Rect(0,0,width,80*scale));picker.UpdateLayout();combo.ApplyTemplate();
                    var popup=(Popup)combo.Template.FindName("PART_Popup",combo);var border=(Border)popup.Child;
                    // Measure the real popup subtree while detached from the screen. Do not open a native popup.
                    border.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                    border.Arrange(new Rect(new Point(),border.DesiredSize));border.UpdateLayout();
                    if(!double.IsFinite(border.Width)||Math.Abs(border.Width-combo.ActualWidth)>.5||Math.Abs(combo.ActualWidth-190)>.5||border.ActualWidth>191||border.ActualHeight>321)throw new Exception($"Unbounded color menu: scale={scale}, width={width}, pass={i}, combo={combo.ActualWidth}, popup={border.ActualWidth}x{border.ActualHeight}, bound={border.Width}");
                    combo.SelectedIndex=i%combo.Items.Count;
                }
                results.Add(new{scale,container_width=width,combo_width=combo.ActualWidth,passes=32});
            }
        }
        combo.SelectedItem=combo.Items.OfType<ComboBoxItem>().Single(x=>(string)x.Tag=="#FFFFE16A");if(selected!="#FFFFE16A")throw new Exception("Color selection stopped applying");
        if(output!=null){Directory.CreateDirectory(output);File.WriteAllText(Path.Combine(output,"color-menu-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
            var border=(Border)((Popup)combo.Template.FindName("PART_Popup",combo)).Child;
            var bitmap=new RenderTargetBitmap(190,320,96,96,PixelFormats.Pbgra32);bitmap.Render(border);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(output,"color-menu.png"));encoder.Save(file);
        }
        owner.Close();Console.WriteLine("PASS 512 repeated popup-subtree layout/selection cycles across 4 widths and 4 layout scales, fixed 190 DIP width, bounded 320 DIP height, and selection callback. No native dropdown or visible window opened. Layout scaling is simulated; actual display DPI still needs user validation.");
    }
}
