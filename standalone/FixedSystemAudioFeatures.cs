using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;

public sealed partial class MainWindow {
    internal const string FixedSystemAudioKey="builtin:system-audio";
    Border? fixedSystemAudioCard;Button? fixedSystemStart,fixedSystemClose,fixedSystemWindows,fixedSystemSettings;
    readonly TextBlock fixedSystemState=new(){FontSize=12,Foreground=Brushes.LightSlateGray,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
    readonly TextBlock fixedSystemNote=new(){Text="系统播放声音（不含麦克风）。关闭收音后，这个固定入口仍会保留。",FontSize=12,Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)};
    readonly TextBlock fixedSystemOriginal=new(){TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,4,0,0),Visibility=Visibility.Collapsed};
    readonly TextBlock fixedSystemTranslation=new(){TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,2,0,0),Visibility=Visibility.Collapsed};
    string? fixedSystemId;bool fixedSystemBusy;string fixedSystemStyle="";
    // Only hidden regression tests supply this delegate. Production always uses WASAPI.
    internal Func<LiveSource,string,Task>? fixedSystemCaptureForTest;

    UIElement BuildFixedSystemAudioCard(){
        var box=new StackPanel();var header=new DockPanel();
        var actions=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(actions,Dock.Right);header.Children.Add(actions);
        Button Control(string label,Func<Task> action){var button=new Button{Content=label,Padding=new Thickness(8,4,8,4),Margin=new Thickness(2,0,0,0),FontSize=12,MinHeight=26};button.Click+=async(_,_)=>{try{await action();}catch(Exception e){status.Text="全部音频操作未完成："+e.Message;}finally{RefreshFixedSystemAudioCard();}};actions.Children.Add(button);return button;}
        fixedSystemStart=Control("开始收音",StartFixedSystemAudio);fixedSystemStart.IsEnabled=false;sourceButtons.Add(fixedSystemStart);
        fixedSystemClose=Control("关闭",CloseFixedSystemAudio);fixedSystemClose.ToolTip="停止全部音频收音并关闭该路字幕，保留固定入口和历史";
        fixedSystemWindows=Control("窗口",()=>{if(fixedSystemId!=null)OpenWindowManager(fixedSystemId);return Task.CompletedTask;});
        fixedSystemSettings=Control("设置",()=>{var task=FixedSystemSnapshot();if(task.ValueKind==JsonValueKind.Object)TaskSettings(task);return Task.CompletedTask;});
        var label=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};label.Children.Add(new TextBlock{Text="全部音频",FontSize=15,FontWeight=FontWeights.SemiBold});label.Children.Add(fixedSystemState);header.Children.Add(label);
        box.Children.Add(header);box.Children.Add(fixedSystemNote);box.Children.Add(fixedSystemOriginal);box.Children.Add(fixedSystemTranslation);
        fixedSystemAudioCard=new Border{Child=box,Background=new SolidColorBrush(Color.FromRgb(32,45,63)),BorderBrush=new SolidColorBrush(Color.FromRgb(159,184,211)),BorderThickness=new Thickness(2,0,0,0),Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,12)};
        DockPanel.SetDock(fixedSystemAudioCard,Dock.Top);RefreshFixedSystemAudioCard();return fixedSystemAudioCard;
    }
    bool IsFixedSystemAudioTask(JsonElement task)=>task.TryGetProperty("source_key",out var key)&&key.GetString()==FixedSystemAudioKey;
    bool IsFixedSystemAudioId(string id)=>fixedSystemId==id||snapshots.Any(task=>task.GetProperty("id").GetString()==id&&IsFixedSystemAudioTask(task));
    JsonElement FixedSystemSnapshot()=>snapshots.FirstOrDefault(IsFixedSystemAudioTask);
    bool FixedSystemRunning=>fixedSystemId!=null&&live.ContainsKey(fixedSystemId)||FixedSystemSnapshot() is var task&&task.ValueKind==JsonValueKind.Object&&task.TryGetProperty("connected",out var connected)&&connected.GetBoolean();
    void RefreshFixedSystemAudioCard(){
        if(fixedSystemAudioCard==null)return;
        var task=FixedSystemSnapshot();if(task.ValueKind==JsonValueKind.Object)fixedSystemId=task.GetProperty("id").GetString();
        var running=FixedSystemRunning;var message=fixedSystemBusy?"处理中…":!ready?"等待识别就绪":running?"正在收音":"已关闭 · 固定入口";
        if(fixedSystemState.Text!=message)fixedSystemState.Text=message;
        fixedSystemStart!.IsEnabled=ready&&!fixedSystemBusy&&!running;fixedSystemClose!.IsEnabled=!fixedSystemBusy&&running;
        fixedSystemWindows!.IsEnabled=!fixedSystemBusy&&fixedSystemId!=null&&windowsSession.CanChoose(fixedSystemId);fixedSystemSettings!.IsEnabled=ready&&!fixedSystemBusy&&task.ValueKind==JsonValueKind.Object;
        var note=running?"正在捕获系统播放的全部声音；各网页需要独立字幕时，请使用网页收音。":"系统播放声音（不含麦克风）。关闭收音后，这个固定入口仍会保留。";
        if(running&&fixedSystemId!=null&&live.TryGetValue(fixedSystemId,out var source)&&source.Error!=null)note="收音错误："+source.Error+"。可先关闭，再重新开始。";
        if(fixedSystemNote.Text!=note)fixedSystemNote.Text=note;
        if(running&&task.ValueKind==JsonValueKind.Object){
            var style=SourceStyle(fixedSystemId!);var caption=CaptionFor(task,style);SetFixedText(fixedSystemOriginal,caption.Original);SetFixedText(fixedSystemTranslation,caption.Translated);
            var sourceSize=double.IsFinite(ui.PanelOriginalSize)?Math.Clamp(ui.PanelOriginalSize,10,40):14;var targetSize=double.IsFinite(ui.PanelTranslationSize)?Math.Clamp(ui.PanelTranslationSize,10,40):17;var lines=Math.Clamp(ui.PanelPreviewLines,1,8);
            var signature=$"{style.FontFor(true)}\0{style.FontFor(false)}\0{style.ColorFor(true)}\0{style.ColorFor(false)}\0{sourceSize}\0{targetSize}\0{lines}";
            if(fixedSystemStyle!=signature){fixedSystemStyle=signature;fixedSystemOriginal.FontFamily=new FontFamily(style.FontFor(true));fixedSystemTranslation.FontFamily=new FontFamily(style.FontFor(false));fixedSystemOriginal.FontSize=sourceSize;fixedSystemTranslation.FontSize=targetSize;fixedSystemOriginal.LineHeight=Math.Ceiling(sourceSize*1.25);fixedSystemTranslation.LineHeight=Math.Ceiling(targetSize*1.25);fixedSystemOriginal.MaxHeight=fixedSystemOriginal.LineHeight*lines;fixedSystemTranslation.MaxHeight=fixedSystemTranslation.LineHeight*lines;fixedSystemOriginal.Foreground=(Brush)new BrushConverter().ConvertFromString(style.ColorFor(true))!;fixedSystemTranslation.Foreground=(Brush)new BrushConverter().ConvertFromString(style.ColorFor(false))!;}
            fixedSystemOriginal.Visibility=style.VisibleFor(true)&&caption.Original.Length>0?Visibility.Visible:Visibility.Collapsed;fixedSystemTranslation.Visibility=style.VisibleFor(false)&&caption.Translated.Length>0?Visibility.Visible:Visibility.Collapsed;
        }else{fixedSystemOriginal.Visibility=fixedSystemTranslation.Visibility=Visibility.Collapsed;}
    }
    static void SetFixedText(TextBlock target,string value){if(target.Text!=value)target.Text=value;}
    async Task StartFixedSystemAudio(){
        if(fixedSystemBusy)return;if(!ready)throw new InvalidOperationException("本地识别尚未就绪");
        if(FixedSystemRunning){status.Text="全部音频已在收音，没有重复创建任务。";return;}
        fixedSystemBusy=true;RefreshFixedSystemAudioCard();
        try{
            using var response=await Request(HttpMethod.Post,"/tasks",JsonContent.Create(new{name="全部音频",language=SelectedLanguage,source_kind="system",source_key=FixedSystemAudioKey,client_key="builtin-system-audio"}));response.EnsureSuccessStatusCode();using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var id=fixedSystemId=doc.RootElement.GetProperty("id").GetString()!;windowsSession.MarkCurrent(id);
            if(doc.RootElement.TryGetProperty("connected",out var connected)&&connected.GetBoolean()){status.Text="全部音频已在收音，复用固定任务。";return;}
            var source=new LiveSource();
            try{if(fixedSystemCaptureForTest!=null)await fixedSystemCaptureForTest(source,id);else await source.Start((uint)Environment.ProcessId,id,token,true);live[id]=source;}
            catch{source.Dispose();using var stop=await Request(HttpMethod.Post,$"/tasks/{id}/control",JsonContent.Create(new{stop=true}));throw;}
            status.Text="已开始捕获系统播放声音，全部音频固定入口和历史会保留。";
        }finally{fixedSystemBusy=false;RefreshFixedSystemAudioCard();}
        await Poll();
    }
    async Task CloseFixedSystemAudio(){
        if(fixedSystemBusy||fixedSystemId==null)return;fixedSystemBusy=true;RefreshFixedSystemAudioCard();var id=fixedSystemId;
        try{
            if(live.Remove(id,out var source))await Task.Run(source.Dispose);
            windowsSession.LeaveGroup(id);ui.Modes[id]="隐藏";PersistUiSoon();SyncOverlays();
            using var response=await Request(HttpMethod.Post,$"/tasks/{id}/control",JsonContent.Create(new{stop=true}));response.EnsureSuccessStatusCode();status.Text="全部音频已关闭，固定入口和双语历史仍保留。";
        }finally{fixedSystemBusy=false;RefreshFixedSystemAudioCard();}
        await Poll();
    }
}
