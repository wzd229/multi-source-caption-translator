using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;
public sealed partial class MainWindow {
    readonly StackPanel windowRows=new();readonly Dictionary<string,WindowChoiceRow> windowChoices=new();
    readonly TextBlock windowSummary=new(){Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,12)};
    readonly TextBlock noWindowSources=new(){Text="本次还没有开始收音。到“网页与软件”开始收音后，再选择字幕显示位置。",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,24,0,0)};
    Button? groupToggleButton;
    void OpenWindowManager(string? id=null){showWindowManager?.Invoke();if(id!=null&&windowChoices.TryGetValue(id,out var row))row.Container.BringIntoView();}
    void RefreshCurrentTiles(){foreach(var task in snapshots){var id=task.GetProperty("id").GetString()!;if(windowsSession.IsCurrent(id)&&tiles.TryGetValue(id,out var tile))tile.Update(task,live.TryGetValue(id,out var source)?source:null);}}
    void ObserveWindowSources(){
        bool Flag(JsonElement task,string key)=>task.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.True;
        bool NewWork(JsonElement task){
            if(task.TryGetProperty("active",out var active)&&active.ValueKind==JsonValueKind.Object&&active.TryGetProperty("time",out var time)&&time.ValueKind==JsonValueKind.Number&&time.GetDouble()>=windowSessionStarted)return true;
            return task.TryGetProperty("history",out var history)&&history.ValueKind==JsonValueKind.Array&&history.EnumerateArray().Any(row=>row.TryGetProperty("time",out var stamp)&&stamp.ValueKind==JsonValueKind.Number&&stamp.GetDouble()>=windowSessionStarted);
        }
        windowsSession.Observe(snapshots.Select(task=>new SessionSource(task.GetProperty("id").GetString()!,Flag(task,"connected"),Flag(task,"stopped"),NewWork(task))));
    }
    UIElement WindowManagerPage(){
        var panel=new DockPanel{Margin=new Thickness(0,0,0,4)};var header=new StackPanel();
        header.Children.Add(new TextBlock{Text="本次字幕窗口",FontSize=23,FontWeight=FontWeights.SemiBold});
        header.Children.Add(new TextBlock{Text="总窗每次重启都会清空。只选择这次要显示的音源，旧记录继续保存在双语历史中。",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)});
        var tools=new WrapPanel();groupToggleButton=ActionButton("显示总窗",()=>{if(windowsSession.GroupIds.Count==0){status.Text="请先勾选要加入总窗的音源。";return Task.CompletedTask;}groupVisible=!groupVisible;SyncOverlays();return Task.CompletedTask;});tools.Children.Add(groupToggleButton);
        tools.Children.Add(ActionButton("清空本次总窗",()=>{windowsSession.ClearGroup();groupVisible=false;SyncOverlays();status.Text="本次总窗已清空，收音任务和历史仍保留。";return Task.CompletedTask;}));
        tools.Children.Add(ActionButton("总窗样式",()=>{EditStyle(null);return Task.CompletedTask;}));header.Children.Add(tools);header.Children.Add(windowSummary);DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        var body=new Grid();body.Children.Add(new ScrollViewer{Content=windowRows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});body.Children.Add(noWindowSources);panel.Children.Add(body);return panel;
    }
    void SetGroupMembership(string id,bool included){
        if(included){if(!windowsSession.CanChoose(id)){status.Text="请先开始这一路收音，再加入总窗。";return;}windowsSession.JoinGroup(id);ui.Modes[id]="隐藏";groupVisible=true;PersistUiSoon();}
        else windowsSession.LeaveGroup(id);
        SyncOverlays();
    }
    void SetIndependentWindow(string id){if(!windowsSession.CanChoose(id))return;windowsSession.LeaveGroup(id);ui.Modes[id]="独立悬浮窗";PersistUiSoon();SyncOverlays();}
    void HideSourceWindows(string id){windowsSession.LeaveGroup(id);ui.Modes[id]="隐藏";PersistUiSoon();SyncOverlays();}
    void RefreshWindowManager(){
        if(groupToggleButton!=null){var label=groupVisible?"隐藏总窗":"显示总窗";if(!Equals(groupToggleButton.Content,label))groupToggleButton.Content=label;}
        if(!windowPageActive)return;
        var sources=snapshots.Where(task=>windowsSession.IsCurrent(task.GetProperty("id").GetString()!)).ToArray();var ids=sources.Select(task=>task.GetProperty("id").GetString()!).ToHashSet();
        foreach(var removed in windowChoices.Keys.Where(id=>!ids.Contains(id)).ToArray()){windowRows.Children.Remove(windowChoices[removed].Container);windowChoices.Remove(removed);}
        foreach(var task in sources){var id=task.GetProperty("id").GetString()!;if(!windowChoices.TryGetValue(id,out var row)){row=new WindowChoiceRow(this,id);windowChoices[id]=row;windowRows.Children.Add(row.Container);}row.Update(task);}
        var summary=$"本次音源 {sources.Length} 路，已加入总窗 {windowsSession.GroupIds.Count} 路。总窗选择不会恢复到下一次启动。";if(windowSummary.Text!=summary)windowSummary.Text=summary;
        noWindowSources.Visibility=sources.Length==0?Visibility.Visible:Visibility.Collapsed;
    }
    sealed class WindowChoiceRow {
        readonly MainWindow owner;readonly string id;readonly TextBlock name=new(){FontSize=15,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};readonly TextBlock note=new(){Foreground=Brushes.LightSlateGray,FontSize=12,Margin=new Thickness(0,5,0,0)};
        readonly CheckBox inGroup=new(){Content="加入总窗",Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,8,0)};readonly Button independent,hidden;bool updating;
        public Border Container{get;}
        public WindowChoiceRow(MainWindow owner,string id){this.owner=owner;this.id=id;var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var title=new StackPanel{VerticalAlignment=VerticalAlignment.Center};title.Children.Add(name);title.Children.Add(note);grid.Children.Add(title);var actions=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};actions.Children.Add(inGroup);independent=owner.ActionButton("独立浮窗",()=>{owner.SetIndependentWindow(id);return Task.CompletedTask;});hidden=owner.ActionButton("隐藏",()=>{owner.HideSourceWindows(id);return Task.CompletedTask;});actions.Children.Add(independent);actions.Children.Add(hidden);Grid.SetColumn(actions,1);grid.Children.Add(actions);inGroup.Checked+=(_,_)=>{if(!updating)owner.SetGroupMembership(id,true);};inGroup.Unchecked+=(_,_)=>{if(!updating)owner.SetGroupMembership(id,false);};Container=new Border{Padding=new Thickness(14,10,10,10),Margin=new Thickness(0,0,0,8),Background=new SolidColorBrush(Color.FromRgb(32,45,63)),CornerRadius=new CornerRadius(5),Child=grid};}
        public void Update(JsonElement task){updating=true;try{var title=task.GetProperty("name").GetString()??"音源";if(name.Text!=title){name.Text=title;name.ToolTip=title;}var selected=owner.windowsSession.GroupIds.Contains(id);if(inGroup.IsChecked!=selected)inGroup.IsChecked=selected;var eligible=owner.windowsSession.CanChoose(id);inGroup.IsEnabled=independent.IsEnabled=eligible;var mode=selected?"总窗":owner.SavedIndependentMode(id)=="独立悬浮窗"?"独立浮窗":"隐藏";var live=task.TryGetProperty("connected",out var c)&&c.ValueKind==JsonValueKind.True;var state=!eligible?"已停止":live?"收音中":"本次音源";var text=state+"  /  "+mode;if(note.Text!=text)note.Text=text;}finally{updating=false;}}
    }
    ComboBox PanelDensitySelector(){var selector=new ComboBox{ItemsSource=new[]{"紧凑列表","完整预览"},SelectedIndex=ui.CompactPanel?0:1,Width=130,Margin=new Thickness(4)};selector.SelectionChanged+=(_,_)=>{ui.CompactPanel=selector.SelectedIndex==0;foreach(var tile in tiles.Values)tile.ApplyPanelPreferences(true);PersistUiSoon();};return selector;}
    void EditPanelStyle(){
        var window=new Window{Title="主面板预览",Width=410,Height=360,Owner=this,Background=Background,Foreground=Foreground,FontFamily=FontFamily};window.Resources.MergedDictionaries.Add(Theme.Create());var panel=Page("面板字号","只调整主面板的预览大小；悬浮字幕继续使用各自的样式。");
        void SizeControl(string label,double min,double max,double value,Action<double> set){var slider=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true};Label(panel,label,slider);slider.ValueChanged+=(_,_)=>{set(slider.Value);foreach(var tile in tiles.Values)tile.ApplyPanelPreferences();PersistUiSoon();};}
        SizeControl("原文预览字号",10,24,ui.PanelOriginalSize,value=>ui.PanelOriginalSize=value);SizeControl("译文预览字号",12,28,ui.PanelTranslationSize,value=>ui.PanelTranslationSize=value);SizeControl("紧凑预览每种文字最多显示几行",1,4,ui.PanelPreviewLines,value=>ui.PanelPreviewLines=(int)value);
        window.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};window.Show();
    }
}
