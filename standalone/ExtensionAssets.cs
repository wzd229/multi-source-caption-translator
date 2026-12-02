using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace WzdCaptions;
public static class ExtensionAssets {
    public static void Build(string asset,string output){
        Directory.CreateDirectory(output);var source=new BitmapImage();source.BeginInit();source.CacheOption=BitmapCacheOption.OnLoad;source.UriSource=new Uri(Path.GetFullPath(asset));source.EndInit();source.Freeze();
        foreach(var size in new[]{16,32,48,128}){var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){var padding=size*.125;dc.DrawImage(source,new Rect(padding,padding,size-padding*2,size-padding*2));}var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(output,$"icon-{size}.png"));encoder.Save(file);}
        Console.WriteLine("Built extension icon assets from the existing application artwork.");
    }
}
