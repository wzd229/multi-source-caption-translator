using System.IO;
using System.Text.Json;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace WzdCaptions;

public sealed class ProjectLinks {
    public string Repository{get;set;}="";
    public string Downloads=>Repository.Length==0?"":Repository+"/releases";
    public string Issues=>Repository.Length==0?"":Repository+"/issues";
    public static string Normalize(string value){
        if(string.IsNullOrWhiteSpace(value))return "";
        if(!Uri.TryCreate(value.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.Host!="github.com"||uri.UserInfo.Length>0)throw new ArgumentException("请填写 https://github.com/用户名/仓库名 形式的项目地址");
        var parts=uri.AbsolutePath.Trim('/').Split('/');
        if(parts.Length!=2||parts.Any(x=>x is "" or "." or "..")||!System.Text.RegularExpressions.Regex.IsMatch(parts[0],"^[A-Za-z0-9-]+$")||!System.Text.RegularExpressions.Regex.IsMatch(parts[1],"^[A-Za-z0-9_.-]+$"))throw new ArgumentException("请填写仓库首页地址，不要填写某个文件或下载页面");
        var repository=parts[1].EndsWith(".git",StringComparison.OrdinalIgnoreCase)?parts[1][..^4]:parts[1];if(repository.Length==0)throw new ArgumentException("仓库名不能为空");
        return "https://github.com/"+parts[0]+"/"+repository;
    }
    public static ProjectLinks Load(string path){try{var links=JsonSerializer.Deserialize<ProjectLinks>(File.ReadAllText(path))??new();links.Repository=Normalize(links.Repository);return links;}catch{return new();}}
    public void Save(string path)=>File.WriteAllText(path,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
}
public sealed partial class MainWindow {
    UIElement AboutPage(){
        var panel=Page("多源字幕时间轴助手","本地识别歌回时间轴，审核并导出歌单。支持网页、软件及设备音源的实时字幕与翻译。");
        var path=Path.Combine(root,"project-links.json");var links=ProjectLinks.Load(path);
        var linkStatus=new TextBlock{Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,12)};
        panel.Children.Add(linkStatus);var buttons=new WrapPanel();
        Button LinkButton(string label,Func<string> url){var button=ActionButton(label,()=>{var target=url();if(target.Length>0)Process.Start(new ProcessStartInfo(target){UseShellExecute=true});return Task.CompletedTask;});buttons.Children.Add(button);return button;}
        var repositoryButton=LinkButton("GitHub 项目",()=>links.Repository);var downloadButton=LinkButton("下载与更新",()=>links.Downloads);var issuesButton=LinkButton("问题反馈",()=>links.Issues);panel.Children.Add(buttons);
        void Refresh(){var available=links.Repository.Length>0;repositoryButton.IsEnabled=downloadButton.IsEnabled=issuesButton.IsEnabled=available;linkStatus.Text=available?links.Repository:"项目尚未正式发布。发布后，这里会提供项目、下载更新和问题反馈入口。";}
        Refresh();
        panel.Children.Add(ActionButton("本地识别环境与模型",async()=>{if(await ReleaseSetup.ConfigureAsync(this,root)!=null)status.Text="识别环境已保存，重新打开软件后生效。";}));
        var address=new TextBox{Text=links.Repository};Label(panel,"GitHub 仓库地址（正式发布后填写）",address);panel.Children.Add(ActionButton("保存项目地址",()=>{links.Repository=ProjectLinks.Normalize(address.Text);links.Save(path);address.Text=links.Repository;Refresh();status.Text="项目入口已保存。";return Task.CompletedTask;}));
        panel.Children.Add(new TextBlock{Text="开源信息",FontSize=20,Margin=new Thickness(0,28,0,8)});
        panel.Children.Add(new TextBlock{Text="基于 SakiRinn / LiveCaptions-Translator 二次开发，保留原 Apache-2.0 许可证。",Foreground=Brushes.LightSlateGray,TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(ActionButton("查看原项目",()=>{Process.Start(new ProcessStartInfo("https://github.com/SakiRinn/LiveCaptions-Translator"){UseShellExecute=true});return Task.CompletedTask;}));
        panel.Children.Add(ActionButton("查看许可证",()=>{Process.Start(new ProcessStartInfo(Path.Combine(root,"LICENSE")){UseShellExecute=true});return Task.CompletedTask;}));
        return new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    }
}
public static class AboutRegressionTest {
    public static void Run(){
        if(ProjectLinks.Normalize("https://github.com/example/captions.git")!="https://github.com/example/captions")throw new Exception("GitHub URL normalization failed");
        foreach(var invalid in new[]{"https://github.com.evil.test/user/repo","http://github.com/user/repo","https://github.com/user/repo/tree/main"}){try{ProjectLinks.Normalize(invalid);throw new Exception("Invalid URL accepted");}catch(ArgumentException){}}
        var empty=new ProjectLinks();if(empty.Downloads.Length!=0||empty.Issues.Length!=0)throw new Exception("Unpublished project produced fake links");
        var app=new Application();var main=new MainWindow();var labels=Walk((DependencyObject)main.Content).OfType<TextBlock>().Select(x=>x.Text).ToArray();if(labels.Any(x=>x.Contains("Mea & Sakuna")))throw new Exception("Brand subtitle still present");if(!labels.Contains("多源字幕时间轴助手"))throw new Exception("Application brand is incorrect");main.Close();
        Console.WriteLine("PASS brand text removed, GitHub/Release/Issues entry validation, and no fabricated unpublished project links. No visible window opened.");
    }
    static IEnumerable<DependencyObject> Walk(DependencyObject parent){for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){var child=VisualTreeHelper.GetChild(parent,i);yield return child;foreach(var item in Walk(child))yield return item;}}
}
