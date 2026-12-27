using System.Net.Http;
using System.Net.Http.Json;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;
public sealed partial class MainWindow
{
    readonly CheckBox onlineTerms=new(){Content="联网查词 · 人物与网络梗",Foreground=Brushes.White,Margin=new Thickness(0,12,0,6)};
    CancellationTokenSource onlineSession=new();
    readonly CheckBox autoTerms=new(){Content="自动发现网页人名与梗 · 中译",Foreground=Brushes.White,Margin=new Thickness(0,10,0,4),IsEnabled=false};
    readonly TextBlock autoStatus=Hint("");
    async Task SyncDiscovery(){
        onlineTerms.IsEnabled=autoTerms.IsEnabled=false;
        try{
            using var response=await Request(HttpMethod.Post,"/auto-terms",JsonContent.Create(new{enabled=ui.OnlineTerms&&ui.AutoTerms}));
            response.EnsureSuccessStatusCode();
            autoStatus.Text=ui.OnlineTerms&&ui.AutoTerms?"自动发现已开启 · 仅处理新收到的网页字幕":"自动发现已关闭";
        }catch{autoStatus.Text="无法确认自动发现状态，请关闭字幕助手后重开。";}
        finally{onlineTerms.IsEnabled=true;autoTerms.IsEnabled=ui.OnlineTerms;}
    }
    void AddSearchSetting(StackPanel panel){
        onlineTerms.IsChecked=ui.OnlineTerms;
        onlineTerms.IsEnabled=false;
        autoTerms.IsChecked=ui.OnlineTerms&&ui.AutoTerms;
        async void Changed(object sender,RoutedEventArgs args){
            ui.OnlineTerms=onlineTerms.IsChecked==true;
            if(!ui.OnlineTerms){
                autoTerms.IsChecked=false;
                onlineSession.Cancel();onlineSession.Dispose();onlineSession=new();
            }
            ui.AutoTerms=autoTerms.IsChecked==true;
            await SyncDiscovery();
            try{ui.Save();}catch{autoStatus.Text+=" · 保存失败，下次启动请检查开关。";}
        }
        onlineTerms.Click+=Changed;autoTerms.Click+=Changed;
        panel.Children.Add(onlineTerms);
        panel.Children.Add(Hint("允许手动查询。关闭总开关也会停止自动查词。此设置独立于翻译渠道。"));
        panel.Children.Add(autoTerms);
        panel.Children.Add(Hint("开启后会将所有网页新字幕中的疑似专名（可能包含真实姓名）发送给 Wikidata、维基百科和萌娘百科。只发送短词，不发送整段历史或音频。多站同名时用于后续字幕，手动词典优先。"));
        panel.Children.Add(autoStatus);
    }
    static TextBlock Hint(string text)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSteelBlue,Margin=new Thickness(0,4,0,6)};
    void TermPanel(Window window,StackPanel panel,TextBox glossary,TextBox language,JsonElement task){
        if(task.TryGetProperty("auto_names",out var names)&&names.EnumerateObject().Any()){
            panel.Children.Add(Hint("本次自动译名 · 可在上方词典覆盖\n"+string.Join("   ",names.EnumerateObject().TakeLast(12).Select(x=>x.Name+" → "+x.Value.GetString()))));
        }
        var section=new Expander{Header="查人名与梗 · 添加译名",Foreground=Brushes.White,Margin=new Thickness(0,10,0,0)};
        var p=new StackPanel();section.Content=p;panel.Children.Add(section);
        p.Children.Add(Hint("可选中下面原文中的词，再点「取选词」。只查询输入框里的词，请勿填写隐私信息。"));
        var recent=task.GetProperty("history").EnumerateArray().LastOrDefault();
        var original=new TextBox{IsReadOnly=true,TextWrapping=TextWrapping.Wrap,MaxHeight=86,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            Text=recent.ValueKind==JsonValueKind.Object?recent.GetProperty("text").GetString():""};
        var term=new TextBox{MaxLength=48};var target=new TextBox{MaxLength=64};
        var note=Hint("");var results=new StackPanel();
        var row=new WrapPanel();var actions=new WrapPanel();
        if(!string.IsNullOrEmpty(original.Text)){
            p.Children.Add(original);
            row.Children.Add(ActionButton("取选词",()=>{term.Text=original.SelectedText.Trim();return Task.CompletedTask;}));
        }
        Label(p,"原词",term);p.Children.Add(row);p.Children.Add(note);p.Children.Add(results);
        Label(p,"确认译名（可修改）",target);p.Children.Add(actions);
        CancellationTokenSource? pending=null;
        void Reset(){
            pending?.Cancel();pending?.Dispose();pending=null;
            results.Children.Clear();target.Clear();note.Text="";
        }
        term.TextChanged+=(_,_)=>{
            Reset();
            var usage=TermSearch.Usage(term.Text.Trim());
            if(usage.Length>0)note.Text="本地用法提示 · "+usage;
        };
        window.Closed+=(_,_)=>Reset();
        window.Activated+=(_,_)=>{if(!ui.OnlineTerms)Reset();};
        row.Children.Add(ActionButton("联网查词",async()=>{
            Reset();
            if(!ui.OnlineTerms){note.Text="请先在主窗口「翻译设置」开启联网查词。";return;}
            var word=term.Text.Trim();
            if(!TermSearch.Valid(word)){note.Text="请填写一个人名或术语，不要输入网址、整句或号码。";return;}
            pending=CancellationTokenSource.CreateLinkedTokenSource(onlineSession.Token);
            var ct=pending.Token;
            note.Text="正在查询三个百科来源…";
            try{
                var report=await TermSearch.Find(word,language.Text.Trim(),ct);
                ct.ThrowIfCancellationRequested();
                var hits=report.Hits;
                note.Text=(hits.Count==0?"没有找到匹配词条，可手动填写译名。":"点击候选填入译名。相同名称也可能指不同的人，请核对来源。")+
                    (report.Failed==0?"":$"  {report.Failed} 个来源不可用。");
                var usage=TermSearch.Usage(word);
                if(usage.Length>0)results.Children.Add(Hint("本地用法提示 · "+usage));
                foreach(var hit in hits){
                    var buttons=new WrapPanel();
                    var pick=ActionButton(hit.Name,()=>{target.Text=hit.Name;return Task.CompletedTask;});
                    pick.MaxWidth=235;pick.ToolTip=hit.Name;
                    buttons.Children.Add(pick);
                    buttons.Children.Add(ActionButton(hit.Source+" ↗",()=>{if(ui.OnlineTerms)Process.Start(new ProcessStartInfo(hit.Url){UseShellExecute=true});return Task.CompletedTask;}));
                    results.Children.Add(buttons);
                    var count=hits.Where(x=>x.Name==hit.Name).Select(x=>x.Source).Distinct().Count();
                    var info=(count>1?$"{count} 个网站同名 · ":"")+hit.Detail;
                    if(info.Length>0)results.Children.Add(Hint(info));
                }
                if(hits.Count>0){
                    var advice=Hint("可选。仅发送原词和候选资料给本机已启动的 Agent，不自动加载大模型。");
                    results.Children.Add(ActionButton("本地 Agent 辅助判断",async()=>{
                        if(ct.IsCancellationRequested)return;
                        advice.Text="正在整理候选资料…";
                        try{var message=await TermSearch.Review(word,hits,ct);advice.Text=message.Length>0?"仅供参考 · "+message:"没有可用建议。";}
                        catch{advice.Text="本机 Agent 未启动或暂不可用，可直接核对上面的词条。";}
                    }));results.Children.Add(advice);
                }
            }catch(OperationCanceledException){note.Text="查询已取消。";}
            catch{note.Text="查询失败，可手动填写译名。";}
        }));
        actions.Children.Add(ActionButton("加入本路词典",()=>{
            var key=term.Text.Trim();var value=target.Text.Trim();
            if(!TermSearch.Valid(key)||value.Length==0||value.IndexOfAny(new[]{'\r','\n','='})>=0){note.Text="请检查原词和译名。";return Task.CompletedTask;}
            if(glossary.Text.Split('\n').Any(x=>x.Split('=')[0].Trim()==key)){note.Text="这个原词已有译名，请直接修改上面的词典。";return Task.CompletedTask;}
            glossary.Text=(glossary.Text.TrimEnd()+"\n"+key+"="+value).TrimStart();
            glossary.ScrollToEnd();term.Clear();note.Text="已加入草稿，点击下方「保存这一路」后生效。";
            return Task.CompletedTask;
        }));
    }
}
