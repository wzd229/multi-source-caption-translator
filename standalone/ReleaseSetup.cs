using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
namespace WzdCaptions;

public static class ReleaseSetup {
    public static string UserRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WzdCaptions");
    public static string ConfigPath=>Path.Combine(UserRoot,"runtime.json");
    public static string SavePath(string root)=>File.Exists(Path.Combine(root,"local-runtime.json"))?Path.Combine(root,"local-runtime.json"):ConfigPath;
    public static string UserData=>Path.Combine(UserRoot,"data");
    public static string UserLogs=>Path.Combine(UserRoot,"logs");
    public static string Resolve(string root,string value)=>Path.GetFullPath(Path.IsPathRooted(Environment.ExpandEnvironmentVariables(value))?Environment.ExpandEnvironmentVariables(value):Path.Combine(root,Environment.ExpandEnvironmentVariables(value)));
    public static Dictionary<string,string> Normalize(string root,Dictionary<string,string> value){
        var cfg=new Dictionary<string,string>(value);cfg["python"]=Resolve(root,cfg.GetValueOrDefault("python","runtime/python.exe"));cfg["model"]=Resolve(root,cfg.GetValueOrDefault("model","models/base"));
        cfg["device"]=cfg.GetValueOrDefault("device",string.IsNullOrWhiteSpace(cfg.GetValueOrDefault("cudaDlls"))?"cpu":"cuda");
        cfg["cudaDlls"]=string.IsNullOrWhiteSpace(cfg.GetValueOrDefault("cudaDlls"))?"":Resolve(root,cfg["cudaDlls"]);
        cfg["dataDir"]=cfg.TryGetValue("dataDir",out var data)&&!string.IsNullOrWhiteSpace(data)?Resolve(root,data):UserData;
        cfg["logDir"]=cfg.TryGetValue("logDir",out var logs)&&!string.IsNullOrWhiteSpace(logs)?Resolve(root,logs):UserLogs;return cfg;
    }
    public static void ValidateFiles(Dictionary<string,string> config){
        if(!File.Exists(config["python"]))throw new InvalidOperationException("没有找到 Python 识别运行环境，请选择 runtime 文件夹中的 python.exe，或已安装识别依赖的 Python。");
        if(!new[]{"model.bin","config.json","tokenizer.json"}.All(name=>File.Exists(Path.Combine(config["model"],name))))throw new InvalidOperationException("请选择完整的 faster-whisper / CTranslate2 模型文件夹，里面应包含 model.bin、config.json 和 tokenizer.json。");
        if(config["device"] is not("cpu" or "cuda"))throw new InvalidOperationException("请选择 CPU 或 NVIDIA GPU。");
        if(config["device"]=="cuda"&&config["cudaDlls"].Length>0&&!Directory.Exists(config["cudaDlls"]))throw new InvalidOperationException("CUDA 库文件夹不存在。");
    }
    public static Dictionary<string,string>? LoadExisting(string root){
        foreach(var path in new[]{Path.Combine(root,"local-runtime.json"),ConfigPath}){
            if(!File.Exists(path))continue;
            try{var cfg=Normalize(root,JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(path))!);ValidateFiles(cfg);return cfg;}catch{}
        }return null;
    }
    public static async Task<Dictionary<string,string>?> LoadOrConfigureAsync(Window owner,string root){var existing=LoadExisting(root);if(existing!=null)return existing;return await ConfigureAsync(owner,root);}
    static string DiscoverModel(){
        foreach(var path in new[]{Path.Combine(UserRoot,"models","faster-whisper-base"),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".cache","huggingface","hub","models--Systran--faster-whisper-large-v3","snapshots")}){
            if(File.Exists(Path.Combine(path,"model.bin")))return path;
            if(Directory.Exists(path)){var candidate=Directory.EnumerateDirectories(path).FirstOrDefault(folder=>File.Exists(Path.Combine(folder,"model.bin")));if(candidate!=null)return candidate;}
        }return "";
    }
    public static ProcessStartInfo ProbeStartInfo(string root,string python,string device,string cuda,string? download=null){
        var psi=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,RedirectStandardOutput=true,RedirectStandardError=true};
        psi.ArgumentList.Add("-B");psi.ArgumentList.Add(Path.Combine(root,"release-tools","runtime_probe.py"));psi.ArgumentList.Add("--device");psi.ArgumentList.Add(device);
        if(cuda.Length>0){psi.ArgumentList.Add("--cuda-dlls");psi.ArgumentList.Add(cuda);psi.Environment["PATH"]=cuda+Path.PathSeparator+Environment.GetEnvironmentVariable("PATH");}
        if(download!=null){psi.ArgumentList.Add("--download-base");psi.ArgumentList.Add(download);}psi.Environment["PYTHONNOUSERSITE"]="1";psi.Environment["PYTHONDONTWRITEBYTECODE"]="1";return psi;
    }
    public static async Task<string> RunProbeAsync(ProcessStartInfo psi,TimeSpan timeout,CancellationToken cancellationToken=default){
        using var process=Process.Start(psi)??throw new InvalidOperationException("无法运行识别环境检查");var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        try{await process.WaitForExitAsync(cancellationToken).WaitAsync(timeout,cancellationToken);}catch{try{process.Kill(true);}catch{}throw;}
        var output=await stdout;var error=await stderr;if(process.ExitCode!=0)throw new InvalidOperationException((output+"\n"+error).Trim());return output.Trim();
    }
    public static async Task<Dictionary<string,string>?> ConfigureAsync(Window owner,string root){
        var prior=LoadExisting(root);var result=(Dictionary<string,string>?)null;var dialog=new Window{Title="首次使用：设置本地识别",Width=670,Height=690,Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=new SolidColorBrush(Color.FromRgb(24,34,49)),Foreground=Brushes.White,FontFamily=owner.FontFamily};dialog.Resources.MergedDictionaries.Add(Theme.Create());
        var panel=new StackPanel{Margin=new Thickness(24)};dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(new TextBlock{Text="本地识别环境",FontSize=24,FontWeight=FontWeights.SemiBold});panel.Children.Add(new TextBlock{Text="首次使用请选择已有模型，或明确点击下载基础模型。模型不会随软件重复下载。配对码、历史和翻译设置保存在你的用户目录。",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,10,0,12)});
        var bundled=Path.Combine(root,"runtime","python.exe");var python=new TextBox{Text=prior?.GetValueOrDefault("python")??(File.Exists(bundled)?bundled:"")};var model=new TextBox{Text=prior?.GetValueOrDefault("model")??DiscoverModel()};var cuda=new TextBox{Text=prior?.GetValueOrDefault("cudaDlls")??""};var devices=new ComboBox{ItemsSource=new[]{"CPU（无需 NVIDIA 环境）","NVIDIA GPU（需要兼容的 CUDA / cuDNN）"},SelectedIndex=prior?.GetValueOrDefault("device")=="cuda"?1:0};
        void Field(string label,UIElement control){panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,14,0,5)});panel.Children.Add(control);}
        Button Button(string text,Action action){var b=new Button{Content=text,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,6,0,0)};b.Click+=(_,_)=>action();return b;}
        Field("Python 识别运行环境",python);panel.Children.Add(Button("选择 python.exe",()=>{var pick=new OpenFileDialog{Title="选择 Python 识别运行环境",Filter="Python|python.exe|可执行文件|*.exe"};if(pick.ShowDialog(dialog)==true)python.Text=pick.FileName;}));
        Field("语音模型文件夹",model);panel.Children.Add(Button("选择已有模型",()=>{var pick=new OpenFolderDialog{Title="选择包含 model.bin 的模型文件夹"};if(pick.ShowDialog(dialog)==true)model.Text=pick.FolderName;}));
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,14,0,0)};var downloading=false;CancellationTokenSource? downloadCancellation=null;
        var download=new Button{Content="下载多语言基础模型（需联网，约 150MB）",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0)};
        download.Click+=async(_,_)=>{if(downloading)return;if(!File.Exists(python.Text)){message.Text="请先选择可用的 Python 运行环境。";return;}if(MessageBox.Show(dialog,"将从 Hugging Face 的 Systran/faster-whisper-base 下载公开多语言模型，约 150MB，保存到你的用户目录。确认下载？","下载基础模型",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;downloading=true;downloadCancellation=new CancellationTokenSource();download.IsEnabled=false;message.Text="正在下载基础模型，请稍候。可使用系统网络代理，文件已存在时会复用。";try{var dest=Path.Combine(UserRoot,"models","faster-whisper-base");await RunProbeAsync(ProbeStartInfo(root,python.Text,"cpu","",dest),TimeSpan.FromMinutes(30),downloadCancellation.Token);model.Text=dest;message.Text="模型已准备好，可保存并开始识别。";}catch(OperationCanceledException){message.Text="下载已取消。下次可继续复用已下载的部分。";}catch(Exception e){message.Text="下载未完成："+e.Message;}finally{downloading=false;download.IsEnabled=true;downloadCancellation.Dispose();downloadCancellation=null;}};panel.Children.Add(download);panel.Children.Add(Button("取消正在进行的下载",()=>downloadCancellation?.Cancel()));
        Field("识别设备",devices);Field("GPU 库文件夹（CPU 可留空）",cuda);panel.Children.Add(Button("选择 CUDA / cuDNN 库目录",()=>{var pick=new OpenFolderDialog{Title="选择包含兼容 cuBLAS / cuDNN DLL 的目录"};if(pick.ShowDialog(dialog)==true)cuda.Text=pick.FolderName;}));
        panel.Children.Add(Button("安装 / 修复微软 VC++ 运行库",()=>{var local=Path.Combine(root,"redist","VC_redist.x64.exe");Process.Start(new ProcessStartInfo(File.Exists(local)?local:"https://aka.ms/vs/17/release/vc_redist.x64.exe"){UseShellExecute=true});}));
        panel.Children.Add(message);var save=new Button{Content="检查并保存",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,18,0,0)};
        save.Click+=async(_,_)=>{if(downloading)return;save.IsEnabled=false;message.Text="正在检查本地识别依赖…";try{var cfg=Normalize(root,new(){["python"]=python.Text,["model"]=model.Text,["device"]=devices.SelectedIndex==1?"cuda":"cpu",["cudaDlls"]=cuda.Text,["dataDir"]=prior?.GetValueOrDefault("dataDir")??UserData,["logDir"]=prior?.GetValueOrDefault("logDir")??UserLogs});ValidateFiles(cfg);await RunProbeAsync(ProbeStartInfo(root,cfg["python"],cfg["device"],cfg["cudaDlls"]),TimeSpan.FromSeconds(60));Directory.CreateDirectory(UserRoot);Directory.CreateDirectory(cfg["dataDir"]);Directory.CreateDirectory(cfg["logDir"]);await File.WriteAllTextAsync(SavePath(root),JsonSerializer.Serialize(cfg,new JsonSerializerOptions{WriteIndented=true}));result=cfg;dialog.DialogResult=true;}catch(Exception e){message.Text="检查未通过："+e.Message+"\n若提示缺少 DLL，可先安装微软运行库；GPU 不可用时可先选择 CPU。";}finally{save.IsEnabled=true;}};panel.Children.Add(save);
        dialog.Closing+=(_,_)=>downloadCancellation?.Cancel();
        dialog.ShowDialog();await Task.CompletedTask;return result;
    }
}

public static class ReleaseSetupRegressionTest {
    public static void Run(){
        var root=Path.Combine(Path.GetTempPath(),"caption-setup-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{Directory.CreateDirectory(Path.Combine(root,"runtime"));Directory.CreateDirectory(Path.Combine(root,"model"));File.WriteAllText(Path.Combine(root,"runtime","python.exe"),"fixture");foreach(var name in new[]{"model.bin","config.json","tokenizer.json"})File.WriteAllText(Path.Combine(root,"model",name),"fixture");var cfg=ReleaseSetup.Normalize(root,new(){["python"]="runtime/python.exe",["model"]="model",["device"]="cpu"});ReleaseSetup.ValidateFiles(cfg);if(cfg["python"]!=Path.Combine(root,"runtime","python.exe")||cfg["dataDir"]!=ReleaseSetup.UserData||cfg["cudaDlls"]!="")throw new Exception("Portable paths or per-user defaults incorrect");var psi=ReleaseSetup.ProbeStartInfo(root,cfg["python"],"cpu","");if(psi.UseShellExecute||!psi.CreateNoWindow||psi.ArgumentList.Any(x=>x=="--download-base"))throw new Exception("Probe launched UI or implicitly downloaded model");var failed=false;try{ReleaseSetup.ValidateFiles(ReleaseSetup.Normalize(root,new(){["python"]="missing.exe",["model"]="model"}));}catch(InvalidOperationException){failed=true;}if(!failed)throw new Exception("Missing runtime was accepted");Console.WriteLine("PASS portable relative runtime resolution, complete-model checks, per-user data/log defaults and no implicit model download. No setup dialog, network call or visible window opened.");}
        finally{Directory.Delete(root,true);}
    }
}
