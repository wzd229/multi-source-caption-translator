using System.IO;
using System.Text.Json;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
namespace WzdCaptions;

public sealed class CaptionStyle {
    public string Font {get;set;}="Microsoft YaHei UI";public double Size {get;set;}=30;
    public string Color {get;set;}="#FFFFFFFF";public string SourceColor {get;set;}="#FFD0D9E5";
    public double Outline {get;set;}=2;public double Background {get;set;}=.2;
    public bool Topmost {get;set;}=true;public bool ClickThrough {get;set;}=false;public bool Locked {get;set;}=false;
    public int Sentences {get;set;}=3;public int MaxLines {get;set;}=0;public double FixedHeight {get;set;}=0;
    public double Left {get;set;}=120;public double Top {get;set;}=600;public double Width {get;set;}=800;
    // Nullable overrides retain the exact look of existing ui-state.json files.
    public string? OriginalFont {get;set;} public double? OriginalSize {get;set;} public string? OriginalColor {get;set;} public double? OriginalOutline {get;set;}
    public string? TranslationFont {get;set;} public double? TranslationSize {get;set;} public string? TranslationColor {get;set;} public double? TranslationOutline {get;set;}
    public bool ShowOriginal {get;set;}=true;public bool ShowTranslation {get;set;}=true;
    public string FontFor(bool original){var value=original?OriginalFont:TranslationFont;return !string.IsNullOrWhiteSpace(value)?value:!string.IsNullOrWhiteSpace(Font)?Font:"Microsoft YaHei UI";}
    public double SizeFor(bool original){var value=original?OriginalSize??Size*.70:TranslationSize??Size;return double.IsFinite(value)&&value>0?value:original?21:30;}
    public string ColorFor(bool original)=>original?OriginalColor??SourceColor:TranslationColor??Color;
    public double OutlineFor(bool original){var value=(original?OriginalOutline:TranslationOutline)??Outline;return double.IsFinite(value)&&value>=0?value:2;}
    public bool VisibleFor(bool original)=>original?ShowOriginal:ShowTranslation;
}
public sealed class UiState {
    public bool AutoTerms {get;set;}
    public bool OnlineTerms {get;set;}
    public CaptionStyle GroupStyle {get;set;}=new();
    public bool CompactPanel {get;set;}=true;public double PanelOriginalSize {get;set;}=14;public double PanelTranslationSize {get;set;}=17;public int PanelPreviewLines {get;set;}=2;
    public Dictionary<string,CaptionStyle> Styles {get;set;}=new();public Dictionary<string,string> Modes {get;set;}=new();
    public static UiState Load(){try{return JsonSerializer.Deserialize<UiState>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"ui-state.json")))??new();}catch{return new();}}
    public void Save()=>File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"ui-state.json"),JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true}));
}
public sealed class OutlinedCaption : FrameworkElement {
    string text="";public string Text {get=>text;set{if(value==text)return;text=value;layouts.Clear();InvalidateMeasure();InvalidateVisual();}}
    public CaptionStyle CaptionStyle=new();public bool Original;
    sealed class Layout {public required FormattedText Text;public Geometry? Geometry;}
    readonly Dictionary<string,Layout> layouts=new();string measureStyle="",paintStyle="";Brush fill=Brushes.White;Pen stroke=new(Brushes.Black,2);
    internal int FormatBuilds {get;private set;} internal int GeometryBuilds {get;private set;}
    public void ApplyStyle(){var s=CaptionStyle;var measure=$"{Original}\0{s.FontFor(Original)}\0{s.SizeFor(Original)}";var paint=$"{s.ColorFor(Original)}\0{s.OutlineFor(Original)}";
        if(measureStyle!=measure){measureStyle=measure;layouts.Clear();InvalidateMeasure();InvalidateVisual();}
        if(paintStyle!=paint){paintStyle=paint;try{fill=(Brush)new BrushConverter().ConvertFromString(s.ColorFor(Original))!;}catch{fill=Brushes.White;}if(fill.CanFreeze)fill.Freeze();stroke=new Pen(Brushes.Black,s.OutlineFor(Original)){LineJoin=PenLineJoin.Round};if(stroke.CanFreeze)stroke.Freeze();InvalidateVisual();}}
    Layout Format(double width){var s=CaptionStyle;var size=s.SizeFor(Original);var font=s.FontFor(Original);var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;var key=$"{width}\0{font}\0{size}\0{dpi}";
        if(!layouts.TryGetValue(key,out var layout)){if(layouts.Count>=4)layouts.Clear();layout=new Layout{Text=new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface(font),size,Brushes.White,dpi){MaxTextWidth=Math.Max(30,width-8)}};layouts[key]=layout;FormatBuilds++;}return layout;}
    protected override Size MeasureOverride(Size available){var width=double.IsInfinity(available.Width)?760:available.Width;var layout=Format(width);return new Size(width,layout.Text.Height+6);}
    protected override void OnRender(DrawingContext dc){base.OnRender(dc);if(text.Length==0)return;ApplyStyle();var layout=Format(ActualWidth);if(layout.Geometry==null){layout.Geometry=layout.Text.BuildGeometry(new Point(3,2));if(layout.Geometry.CanFreeze)layout.Geometry.Freeze();GeometryBuilds++;}if(stroke.Thickness>0)dc.DrawGeometry(null,stroke,layout.Geometry);dc.DrawGeometry(fill,null,layout.Geometry);}

}
public sealed class CaptionOverlay : Window {
    sealed class CaptionRow {public TextBlock Name=new(){Foreground=Brushes.LightSkyBlue,FontSize=11,Margin=new Thickness(3,1,0,4),TextTrimming=TextTrimming.CharacterEllipsis};public OutlinedCaption Original=new(){Original=true};public OutlinedCaption Translation=new();}
    readonly List<CaptionRow> views=new();
    readonly StackPanel lines=new();readonly Border surface;readonly ScrollViewer scroll;CaptionStyle style;string lastContent="";bool dragging,applying;
    ((string Name,string Original,string Translated)[] Rows,bool ShowNames)? pending;
    public CaptionOverlay(CaptionStyle style){this.style=style;Resources.MergedDictionaries.Add(Theme.Create());WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;ResizeMode=ResizeMode.NoResize;SizeToContent=SizeToContent.Height;MinHeight=42;
        scroll=new ScrollViewer{Content=lines,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};surface=new Border{Padding=new Thickness(12,8,12,8),CornerRadius=new CornerRadius(6),Child=scroll};Content=surface;
        AddHandler(Mouse.PreviewMouseDownEvent,new MouseButtonEventHandler((_,e)=>{
            if(e.ChangedButton!=MouseButton.Left||style.Locked||style.ClickThrough||IsScrollControl(e.OriginalSource as DependencyObject))return;
            e.Handled=true;dragging=true;try{DragMove();}catch(InvalidOperationException){}finally{dragging=false;style.Left=Left;style.Top=Top;if(pending is { } latest){pending=null;Update(latest.Rows,latest.ShowNames);}}
        }),true);
        var menu=new ContextMenu();var lockItem=new MenuItem{Header="锁定 / 解锁位置"};lockItem.Click+=(_,_)=>{style.Locked=!style.Locked;};menu.Items.Add(lockItem);var close=new MenuItem{Header="关闭字幕窗"};close.Click+=(_,_)=>Close();menu.Items.Add(close);ContextMenu=menu;
        SourceInitialized+=(_,_)=>Apply();LocationChanged+=(_,_)=>{if(!applying){style.Left=Left;style.Top=Top;}};SizeChanged+=(_,_)=>{if(!applying)style.Width=Width;};Apply();
    }
    internal static bool IsScrollControl(DependencyObject? target){for(var node=target;node!=null;node=node is Visual||node is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))if(node is ScrollBar||node is Thumb)return true;return false;}
    public void Apply(){applying=true;try{if(!dragging){Left=double.IsFinite(style.Left)?style.Left:120;Top=double.IsFinite(style.Top)?style.Top:600;}Width=Math.Clamp(style.Width,260,Math.Max(260,SystemParameters.VirtualScreenWidth));var screen=Math.Max(160,SystemParameters.VirtualScreenHeight);var largestSize=Math.Max(style.VisibleFor(true)?style.SizeFor(true):0,style.VisibleFor(false)?style.SizeFor(false):0);MaxHeight=style.MaxLines>0?Math.Min(screen,style.MaxLines*Math.Max(1,largestSize)*1.5+30):screen;SizeToContent=style.FixedHeight>0?SizeToContent.Manual:SizeToContent.Height;if(style.FixedHeight>0)Height=Math.Clamp(style.FixedHeight,42,MaxHeight);Topmost=style.Topmost;surface.Background=new SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(Math.Clamp(style.Background,0,1)*255),10,15,24));
        var handle=new WindowInteropHelper(this).Handle;if(handle!=IntPtr.Zero){var value=GetWindowLongPtr(handle,-20).ToInt64();SetWindowLongPtr(handle,-20,new IntPtr(style.ClickThrough?value|0x20:value&~0x20));}
        foreach(var view in views){view.Original.CaptionStyle=style;view.Translation.CaptionStyle=style;view.Original.ApplyStyle();view.Translation.ApplyStyle();ApplyVisibility(view);}}finally{applying=false;}
    }
    void ApplyVisibility(CaptionRow view){view.Original.Visibility=style.ShowOriginal&&!string.IsNullOrWhiteSpace(view.Original.Text)?Visibility.Visible:Visibility.Collapsed;view.Translation.Visibility=style.ShowTranslation&&!string.IsNullOrWhiteSpace(view.Translation.Text)?Visibility.Visible:Visibility.Collapsed;}
    public void Update(IEnumerable<(string Name,string Original,string Translated)> captions,bool showNames){
        var rows=captions.ToArray();if(dragging){pending=(rows,showNames);return;}var key=showNames+string.Join("\0",rows.Select(c=>c.Name+"\0"+c.Original+"\0"+c.Translated));if(key==lastContent)return;lastContent=key;
        while(views.Count>rows.Length){var old=views[^1];lines.Children.Remove(old.Name);lines.Children.Remove(old.Original);lines.Children.Remove(old.Translation);views.RemoveAt(views.Count-1);}
        while(views.Count<rows.Length){var view=new CaptionRow();views.Add(view);lines.Children.Add(view.Name);lines.Children.Add(view.Original);lines.Children.Add(view.Translation);}
        for(var i=0;i<rows.Length;i++){var view=views[i];var row=rows[i];view.Name.Text=row.Name;view.Name.Visibility=showNames?Visibility.Visible:Visibility.Collapsed;view.Original.CaptionStyle=style;view.Translation.CaptionStyle=style;view.Original.ApplyStyle();view.Translation.ApplyStyle();view.Original.Text=row.Original;view.Translation.Text=row.Translated;ApplyVisibility(view);}
    }
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr h,int i);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr h,int i,IntPtr value);
}
public sealed class CaptionColorPicker : StackPanel {
    static readonly (string Name,string Value)[] colors={
        ("白色","#FFFFFFFF"),("柔白","#FFF3F0E8"),("银灰","#FFD0D9E5"),("深灰","#FF303845"),("黑色","#FF111111"),
        ("黄色","#FFFFE16A"),("金色","#FFFFC55C"),("浅橙","#FFFFB78B"),("粉色","#FFFFB4D8"),("珊瑚红","#FFFF8D92"),
        ("浅绿","#FFB1E5A1"),("青色","#FF8FE2DE"),("浅蓝","#FFA3D9FF"),("淡紫","#FFD0B8FF")};
    readonly ComboBox palette=new(){Width=190,MaxDropDownHeight=320};readonly Window owner;readonly Action<string> selected;bool loading;
    public CaptionColorPicker(Window owner,string value,Action<string> selected){this.owner=owner;this.selected=selected;Orientation=Orientation.Horizontal;Margin=new Thickness(0,6,0,0);Children.Add(palette);var more=new Button{Content="更多颜色…",Margin=new Thickness(8,0,0,0),Padding=new Thickness(10,6,10,6)};Children.Add(more);
        palette.SelectionChanged+=(_,_)=>{if(!loading&&palette.SelectedItem is ComboBoxItem item&&item.Tag is string color)selected(color);};SetColor(value);
        more.Click+=(_,_)=>{var initial=ParseColor((palette.SelectedItem as ComboBoxItem)?.Tag as string??value);if(Choose(owner,initial,out var choice)){SetColor(choice);selected(choice);}};
    }
    static System.Windows.Media.Color ParseColor(string value){try{return (System.Windows.Media.Color)ColorConverter.ConvertFromString(value);}catch{return Colors.White;}}
    static ComboBoxItem Item(string name,string value){var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(new Border{Width=22,Height=16,CornerRadius=new CornerRadius(3),Background=new SolidColorBrush(ParseColor(value)),BorderBrush=Brushes.SlateGray,BorderThickness=new Thickness(1),Margin=new Thickness(0,0,10,0)});row.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center});return new ComboBoxItem{Content=row,Tag=value};}
    void SetColor(string value){loading=true;palette.Items.Clear();ComboBoxItem? current=null;foreach(var color in colors){var item=Item(color.Name,color.Value);palette.Items.Add(item);if(ParseColor(value)==ParseColor(color.Value))current=item;}if(current==null){current=Item("当前自定义颜色",value);palette.Items.Insert(0,current);}palette.SelectedItem=current;loading=false;}
    static bool Choose(Window owner,System.Windows.Media.Color initial,out string result){var custom=Marshal.AllocHGlobal(16*4);try{for(var i=0;i<16;i++)Marshal.WriteInt32(custom,i*4,0x00ffffff);var request=new ChooseColorData{Size=Marshal.SizeOf<ChooseColorData>(),Owner=new WindowInteropHelper(owner).EnsureHandle(),Rgb=(uint)(initial.R|initial.G<<8|initial.B<<16),Custom=custom,Flags=0x1|0x2};if(ChooseColor(ref request)){result=$"#FF{request.Rgb&255:X2}{request.Rgb>>8&255:X2}{request.Rgb>>16&255:X2}";return true;}result="";return false;}finally{Marshal.FreeHGlobal(custom);}}
    [StructLayout(LayoutKind.Sequential)]struct ChooseColorData{public int Size;public IntPtr Owner,Instance;public uint Rgb;public IntPtr Custom;public uint Flags;public IntPtr Data,Hook,Template;}
    [DllImport("comdlg32.dll",EntryPoint="ChooseColorW")]static extern bool ChooseColor(ref ChooseColorData data);
}
public sealed class StyleEditor : Window {
    public StyleEditor(CaptionStyle s,Action changed){Resources.MergedDictionaries.Add(Theme.Create());Title="字幕样式";Width=520;Height=800;Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(27,38,54));Foreground=Brushes.White;var p=new StackPanel{Margin=new Thickness(22)};Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        p.Children.Add(new TextBlock{Text="字幕样式",FontSize=24,FontWeight=FontWeights.SemiBold});p.Children.Add(new TextBlock{Text="原文和译文分别设置，修改后立即应用。",Foreground=Brushes.LightSlateGray,Margin=new Thickness(0,8,0,8)});
        StackPanel Section(string title){var body=new StackPanel{Margin=new Thickness(16)};body.Children.Add(new TextBlock{Text=title,FontSize=19,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,4)});p.Children.Add(new Border{Background=new SolidColorBrush(System.Windows.Media.Color.FromRgb(33,48,67)),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,12,0,0),Child=body});return body;}
        void Number(StackPanel body,string label,double value,Action<double> update){body.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,12,0,4),TextWrapping=TextWrapping.Wrap});var input=new TextBox{Text=value.ToString(CultureInfo.InvariantCulture)};input.LostFocus+=(_,_)=>{if(double.TryParse(input.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number)&&number>=0){update(number);changed();}else input.Text=value.ToString(CultureInfo.InvariantCulture);};body.Children.Add(input);}
        void Slider(StackPanel body,string label,double min,double max,double value,Action<double> update){var text=new TextBlock{Text=$"{label}  {value:0.#}",Margin=new Thickness(0,12,0,4)};body.Children.Add(text);var control=new Slider{Minimum=min,Maximum=Math.Max(max,value),Value=Math.Clamp(value,min,Math.Max(max,value))};control.ValueChanged+=(_,_)=>{text.Text=$"{label}  {control.Value:0.#}";update(control.Value);changed();};body.Children.Add(control);}
        CheckBox Check(StackPanel body,string label,bool value,Action<bool> update){var control=new CheckBox{Content=label,IsChecked=value,Foreground=Brushes.White,Margin=new Thickness(0,10,0,0)};control.Click+=(_,_)=>{update(control.IsChecked==true);changed();};body.Children.Add(control);return control;}
        void TextStyle(bool original){var body=Section(original?"识别原文":"翻译译文");Check(body,original?"显示原文":"显示译文",s.VisibleFor(original),v=>{if(original)s.ShowOriginal=v;else s.ShowTranslation=v;});body.Children.Add(new TextBlock{Text="字体",Margin=new Thickness(0,12,0,4)});var fonts=new[]{"Microsoft YaHei UI","Microsoft YaHei","SimHei","Segoe UI","Yu Gothic UI","Meiryo"}.Append(s.FontFor(original)).Distinct().ToArray();var font=new ComboBox{ItemsSource=fonts,SelectedItem=s.FontFor(original),Tag=original?"original-font":"translation-font"};font.SelectionChanged+=(_,_)=>{if(original)s.OriginalFont=font.SelectedItem?.ToString();else s.TranslationFont=font.SelectedItem?.ToString();changed();};body.Children.Add(font);
            Slider(body,"字号",12,72,s.SizeFor(original),v=>{if(original)s.OriginalSize=v;else s.TranslationSize=v;});Slider(body,"描边粗细",0,6,s.OutlineFor(original),v=>{if(original)s.OriginalOutline=v;else s.TranslationOutline=v;});body.Children.Add(new TextBlock{Text="文字颜色",Margin=new Thickness(0,12,0,0)});body.Children.Add(new CaptionColorPicker(this,s.ColorFor(original),v=>{if(original)s.OriginalColor=v;else s.TranslationColor=v;changed();}){Tag=original?"original-color":"translation-color"});
        }
        TextStyle(true);TextStyle(false);
        var window=Section("窗口与显示范围");Number(window,"保留最近几句（0 = 全部已有内容）",s.Sentences,v=>s.Sentences=(int)Math.Min(int.MaxValue,v));Number(window,"窗口宽度（像素）",s.Width,v=>s.Width=Math.Max(260,v));Number(window,"最多可见行数（0 = 自动）",s.MaxLines,v=>s.MaxLines=(int)Math.Min(int.MaxValue,v));Number(window,"固定窗口高度（0 = 自动适应）",s.FixedHeight,v=>s.FixedHeight=v);Slider(window,"背景不透明度",0,.85,s.Background,v=>s.Background=v);
        Check(window,"始终置顶",s.Topmost,v=>s.Topmost=v);var through=Check(window,"鼠标穿透（在主窗口取消）",s.ClickThrough,v=>s.ClickThrough=v);var locked=Check(window,"锁定位置",s.Locked,v=>s.Locked=v);var unlock=new Button{Content="启用拖动（解锁并取消穿透）",Margin=new Thickness(0,14,0,0),Padding=new Thickness(10)};unlock.Click+=(_,_)=>{s.ClickThrough=false;s.Locked=false;through.IsChecked=false;locked.IsChecked=false;changed();};window.Children.Add(unlock);var reset=new Button{Content="重置字幕位置",Margin=new Thickness(0,10,0,0),Padding=new Thickness(10)};reset.Click+=(_,_)=>{s.Left=120;s.Top=300;s.Width=800;s.ClickThrough=false;s.Locked=false;through.IsChecked=false;locked.IsChecked=false;changed();};window.Children.Add(reset);
    }
}
