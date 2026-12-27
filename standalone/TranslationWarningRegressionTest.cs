using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;

public sealed partial class MainWindow {
    internal void VerifyTranslationWarnings(){
        const string id="translation-warning-fixture";ui.CompactPanel=true;
        JsonElement Snapshot(string translationError,string taskError="",bool connected=true,bool paused=false,bool stopped=false,bool activeOnly=false)=>JsonSerializer.SerializeToElement(new{id,name="翻译错误检查音源",connected,paused,stopped,queue=0,translation_queue=0,dropped=0,error=taskError,active=activeOnly?(object)new{text="Synthetic original",translations=new{},translation_error=translationError}:new{},history=activeOnly?Array.Empty<object>():new object[]{new{text="Synthetic original",translations=translationError.Length==0?new Dictionary<string,string>{{"zh","合成译文"}}:new Dictionary<string,string>(),translation_error=translationError,time=1700000000,latency_ms=100}}});
        var limited=Snapshot("翻译失败：HTTP Error 429: Too Many Requests","翻译失败：HTTP Error 429: Too Many Requests");
        var tile=new Tile(this,id);tile.Container.Resources.MergedDictionaries.Add(Theme.Create());tile.Update(limited,null);
        static IEnumerable<DependencyObject> Descendants(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var descendant in Descendants(child))yield return descendant;}}
        var texts=Descendants(tile.Container).OfType<TextBlock>().ToArray();var warning=texts.Single(x=>x.Text.Contains("限流（429）"));
        if(warning.Visibility!=Visibility.Visible||!warning.Text.Contains("切换渠道")||texts.Any(x=>x.Text.StartsWith("识别错误：")&&x.Text.Contains("429")))throw new Exception("429 is hidden in compact mode or mislabeled as ASR failure");
        var count=tile.TextAssignments;for(var i=0;i<200;i++)tile.Update(limited,null);if(tile.TextAssignments!=count)throw new Exception("Unchanged error cards rewrote text every poll");
        status.Text="这个渠道的翻译设置已保存。";snapshots=new[]{limited};for(var i=0;i<200;i++)RefreshTranslationHealth();
        if(status.Text!="这个渠道的翻译设置已保存。"||translationHealth.Visibility!=Visibility.Visible||!translationHealth.Text.StartsWith("1 路音源"))throw new Exception("Global translation warning missing or overwrote the user's operation message");
        foreach(var excluded in new[]{Snapshot("翻译失败：429",connected:false),Snapshot("翻译失败：429",paused:true),Snapshot("翻译失败：429",stopped:true)}){snapshots=new[]{excluded};RefreshTranslationHealth();if(translationHealth.Visibility!=Visibility.Collapsed)throw new Exception("Inactive/paused/stopped source kept a global warning");}
        var active=Snapshot("翻译失败：渠道未连接",activeOnly:true);if(!TranslationProblem(active).Contains("渠道未连接"))throw new Exception("In-progress row translation error was not detected");
        var recovered=Snapshot("");tile.Update(recovered,null);snapshots=new[]{recovered};RefreshTranslationHealth();
        if(warning.Visibility!=Visibility.Collapsed||translationHealth.Visibility!=Visibility.Collapsed)throw new Exception("Recovered translation left a stale warning");
        var recognition=Snapshot("","GPU unavailable");tile.Update(recognition,null);texts=Descendants(tile.Container).OfType<TextBlock>().ToArray();if(!texts.Any(x=>x.Text=="识别错误：GPU unavailable")||warning.Visibility!=Visibility.Collapsed)throw new Exception("ASR and translation errors were conflated");
        if(TranslationProblemLabel("翻译失败："+new string('x',2000)).Length>181)throw new Exception("Long provider response expanded the warning indefinitely");
        tile.Close();snapshots=Array.Empty<JsonElement>();Console.WriteLine("PASS compact 429 warning, separate ASR errors, connected-source footer health without overwriting operation messages, active-row detection, recovery clearing and unchanged-text no-op. Synthetic WPF objects only; no visible window, capture or network request.");
    }
}
public static class TranslationWarningRegressionTest {
    public static void Run(){var app=new Application();var window=new MainWindow();try{window.VerifyTranslationWarnings();}finally{window.Close();}}
}
