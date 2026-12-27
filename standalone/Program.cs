using System.Windows;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
namespace WzdCaptions;
public static class Program {
    [STAThread] public static void Main(string[] args) {
        int exitCode=0;
        try {
            if(args.Length==3 && args[0]=="--timeline-check"){
                var testApp=new Application();
                var window=new MainWindow();
                window.CheckTimeline(args[1],args[2]);return;
            }
            if(args.Length==1 && args[0]=="--term-regression"){
                if(new UiState().OnlineTerms || TermSearch.Valid("http://bad.example") || TermSearch.Valid("a\nb"))throw new Exception("privacy");
                var output=new List<string>();
                foreach(var term in new[]{"初音ミク","宝鐘マリン","草"}){
                    var report=TermSearch.Find(term,"ja",CancellationToken.None).GetAwaiter().GetResult();
                    output.Add(term+" failed="+report.Failed+" "+string.Join(" | ",report.Hits.Select(x=>x.Source+" "+x.Name)));
                }
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory,"term-test.txt"),output);return;}
            if(args.Length>0 && args[0]=="--translation-warning-regression"){TranslationWarningRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--color-menu-regression"){ColorMenuRegressionTest.Run(args.Length>1?args[1]:null);return;}
            if(args.Length>0 && args[0]=="--fixed-system-regression"){FixedSystemAudioRegressionTest.Run(args.Length>1?args[1]:null);return;}
            if(args.Length>0 && args[0]=="--release-self-check"){ReleaseSetupRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--window-manager-regression"){WindowManagerRegressionTest.Run(args.Length>1?args[1]:null);return;}
            if(args.Length>0 && args[0]=="--group-window-regression"){GroupWindowRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--compact-panel-regression"){CompactPanelRegressionTest.Run(args.Length>1?args[1]:null);return;}
            if(args.Length>0 && args[0]=="--performance-regression"){PerformanceRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--history-performance-regression"){HistoryPerformanceRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--styles-regression"){StylesRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--about-regression"){AboutRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--extension-icons"){ExtensionAssets.Build(args[1],args[2]);return;}
            if(args.Length>0 && args[0]=="--layout-regression"){LayoutRegressionTest.Run(args[1]);return;}
            if(args.Length>0 && args[0]=="--history-regression"){HistoryRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--display-regression"){DisplayRegressionTest.Run();return;}
            if(args.Length>0 && args[0]=="--ui-check"){BackgroundUiTest.Run(args[1]);return;}
            if(args.Length>0 && args[0]=="--play-test") { using var p=new SoundPlayer(args[1]);p.Load();p.PlayLooping();Thread.Sleep(20000);p.Stop();return; }
            if(args.Length>0 && args[0]=="--capture-test") {
                using var stream=File.Create(args[2]);using var capture=new ProcessAudio();
                capture.Data+=bytes=>stream.Write(bytes);
                capture.Failed+=e=>File.WriteAllText(args[2]+".error",e.ToString());
                capture.Start(uint.Parse(args[1])).GetAwaiter().GetResult();Thread.Sleep(int.Parse(args[3])*1000);return;
            }
            if(args.Length>0 && args[0]=="--stream-test") {
                using var source=new LiveSource();source.Start(uint.Parse(args[1]),args[2],args[3]).GetAwaiter().GetResult();
                Thread.Sleep(int.Parse(args[4])*1000);
                if(source.Error!=null)throw new Exception(source.Error);return;
            }
            using var single=new Mutex(true,"Local\\WzdCaptionsDesktop",out var first);
            if(!first){var window=FindWindow(null,"多源字幕时间轴助手");if(window==IntPtr.Zero)window=FindWindow(null,"多源字幕助手");if(window!=IntPtr.Zero){ShowWindow(window,9);SetForegroundWindow(window);}return;}
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException+=(_,e)=>{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"error.log"),e.Exception.ToString());};
            app.Run(new MainWindow());
        } catch(Exception e) { exitCode=1;File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"error.log"),e.ToString()); }
        finally { Environment.Exit(exitCode); }
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string? cls,string title);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int mode);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);
}
