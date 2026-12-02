using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Runtime.InteropServices;
namespace WzdCaptions;
public sealed partial class MainWindow {
    internal void VerifyHistoryBehavior(){
        JsonElement Session(int count)=>JsonSerializer.SerializeToElement(new{id="a",name="测试会话",updated=1700000000,count,revision=count.ToString()});
        historyListLoading=true;ApplyHistorySessions(new[]{Session(2)});var selected=historyTask.SelectedItem;
        ApplyHistorySessions(new[]{Session(3)});historyListLoading=false;
        if(!ReferenceEquals(selected,historyTask.SelectedItem)||historyChoices.Count!=1||!historyChoices[0].Name.Contains("3条"))throw new Exception("History list selection was rebuilt");
        var rows=Enumerable.Range(0,100).Select(i=>JsonSerializer.SerializeToElement(new{text=$"原文{i:D3}",translations=new{zh=$"译文{i:D3}"},time=1700000000+i})).ToArray();
        historyWhole=FormatHistory(rows);FilterHistory();
        if(historyText.Text.IndexOf("原文099")>historyText.Text.IndexOf("原文000")||!historyText.Text.Contains("原文099\n译文099"))throw new Exception("Newest-first bilingual ordering failed");
        historyText.Select(10,5);if(historyFollow)throw new Exception("Selecting old text did not pause updates");
        var savedText=historyText.Text;historyText.CaretIndex=20;var caret=historyText.CaretIndex;FilterHistory();
        if(historyText.CaretIndex!=caret||historyText.Text!=savedText)throw new Exception("Unchanged history reset selection");
        historyText.Select(0,0);historyFollow=true;historyText.Measure(new Size(600,280));historyText.Arrange(new Rect(0,0,600,280));historyText.UpdateLayout();historyText.ScrollToVerticalOffset(400);historyText.UpdateLayout();
        if(historyFollow||historyText.VerticalOffset<=0)throw new Exception("Scrolling old history did not pause tracking");
        var offset=historyText.VerticalOffset;FilterHistory();historyText.UpdateLayout();if(historyText.VerticalOffset!=offset)throw new Exception("Unchanged text reset scroll position");
        ready=true;LoadHistorySessions().GetAwaiter().GetResult();ready=false;
        if(historyStatus.Text.Contains("读取历史失败"))throw new Exception("Paused history still accessed backend");
        historySearch.Text="原文050";FilterHistory();
        if(!historyText.Text.Contains("译文050")||historyText.Text.Contains("原文049"))throw new Exception("History search lost bilingual pairing");
    }
}
public static class HistoryRegressionTest {
    public static void Run(){var app=new Application();var main=new MainWindow();var handle=new WindowInteropHelper(main).EnsureHandle();if(IsWindowVisible(handle))throw new Exception("Visible test window");main.VerifyHistoryBehavior();main.Close();Console.WriteLine("PASS newest-first bilingual history, stable source selection, pause on text selection, unchanged-text caret preservation, paused backend polling, paired search. No visible window opened.");}
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
}
