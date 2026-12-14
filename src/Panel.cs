using System;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using Shape=System.Windows.Shapes.Path;

partial class Panel {
    Window w;
    string saved,initial;
    bool busy,glass,filling,compact,zoom,closed;
    static bool Motion {get{return SystemParameters.ClientAreaAnimation&&!SystemParameters.HighContrast;}}
    T UI<T>(string id) where T:class {return (T)w.FindName(id);}
    FrameworkElement E(string id){return UI<FrameworkElement>(id);}
    TextBlock T(string id){return UI<TextBlock>(id);}
    Button B(string id){return UI<Button>(id);}
    Image Img(string id){return UI<Image>(id);}
    bool On(string id){return UI<ToggleButton>(id).IsChecked==true;}
    int Value(string id){return (int)UI<Slider>(id).Value;}
    void Show(string id,bool yes){E(id).Visibility=yes?Visibility.Visible:Visibility.Collapsed;}
    void Click(string id,Action a){B(id).Click+=delegate{try{a();}catch(Exception ex){Msg(ex.Message,true);}};}
    static SolidColorBrush Ink(string hex){
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));brush.Freeze();return brush;
    }
    static void Ease(Animatable a,DependencyProperty dp,double to,int ms){
        double from=(double)a.GetValue(dp);a.BeginAnimation(dp,null);a.SetValue(dp,to);
        if(Motion)a.BeginAnimation(dp,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    static void Fade(UIElement e,double from,double to,int ms){
        e.BeginAnimation(UIElement.OpacityProperty,null);e.Opacity=to;
        if(Motion)e.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
    }
    void SmoothScroll(ScrollViewer view){
        double end=0,origin=0;
        var clock=new Stopwatch();
        var ticks=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(15)};
        ticks.Tick+=delegate{
            double t=Math.Min(1,clock.Elapsed.TotalMilliseconds/184.0);
            if(t>=1||!view.IsVisible||!Motion){ticks.Stop();t=1;}
            view.ScrollToVerticalOffset(origin+(end-origin)*(1-Math.Pow(1-t,3)));
        };
        view.PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e){
            if(!Motion || view.ScrollableHeight<=0 || Keyboard.Modifiers!=ModifierKeys.None || SystemParameters.WheelScrollLines==0)return;
            origin=view.VerticalOffset;
            var step=SystemParameters.WheelScrollLines<0?view.ViewportHeight:Math.Min(view.ViewportHeight,SystemParameters.WheelScrollLines*34);
            end=Math.Max(0,Math.Min(view.ScrollableHeight,(ticks.IsEnabled?end:origin)-e.Delta*step/120.0));
            e.Handled=true;clock.Restart();ticks.Start();
        };
        view.PreviewMouseDown+=delegate{ticks.Stop();};
        view.IsVisibleChanged+=delegate{ticks.Stop();};
        w.PreviewKeyDown+=delegate{ticks.Stop();};
        w.Closed+=delegate{ticks.Stop();};
    }
    void SwitchMotion(ToggleButton control){
        if(!Motion||control.Template==null||!control.IsVisible)return;
        var knob=control.Template.FindName("Knob",control) as FrameworkElement;
        if(knob==null)return;
        var motion=new TranslateTransform(control.IsChecked==true?-20:20,0);
        knob.RenderTransform=motion;Ease(motion,TranslateTransform.XProperty,0,185);
    }
    void Msg(string s,bool error=false){
        T("Status").Text=s;T("Status").ToolTip=s;
        T("Status").Foreground=Ink(error?"#FFBDA6":"#AEBFD4");
    }
    void GlassMsg(string s,bool error=false){T("GlassStatus").Text=s;T("GlassStatus").Foreground=Ink(error?"#FFBDA6":"#B6C8DD");}
    void SizeFrame(){
        var slot=E("DisplayFrame");
        double width=Math.Floor(Math.Min(slot.ActualWidth,slot.ActualHeight*16/9));
        if(width<3)return;
        double height=Math.Round(width*9/16);
        foreach(string n in new[]{"Screen","Shadow"}){E(n).Width=width;E(n).Height=height;}
        E("Screen").Clip=new RectangleGeometry(new Rect(0,0,width,height),16,16);
        E("DemoFolder").Width=Math.Round(width*.65);E("DemoFolder").Height=Math.Round(height*.59);
        E("DemoFolder").Clip=new RectangleGeometry(new Rect(0,0,E("DemoFolder").Width,E("DemoFolder").Height),10,10);
        E("Backdrop").Width=width;E("Backdrop").Height=height;
        E("Backdrop").Margin=new Thickness((E("DemoFolder").Width-width)/2,(E("DemoFolder").Height-height)/2+8,(E("DemoFolder").Width-width)/2,(E("DemoFolder").Height-height)/2-8);
    }
    void Layout(){
        var host=E("Inspector");
        double width=w.ActualWidth, height=w.ActualHeight;
        compact=width<925 && height>=1040;
        bool small=height<665 || compact || width<1060;
        UI<ColumnDefinition>("SideCol").Width=new GridLength(compact?0:Math.Min(512,Math.Max(width<860?288:350,Math.Round(width*.352))));
        UI<RowDefinition>("SideRow").Height=new GridLength(compact?Math.Max(396,height-670):0);
        Grid.SetColumn(host,compact?0:1);Grid.SetRow(host,compact?1:0);
        E("Artwork").Margin=small?new Thickness(20,8,20,9):new Thickness(36,21,36,24);
        E("CaptionPanel").Margin=new Thickness(0,small?0:9,0,0);
        E("DisplayFrame").Margin=new Thickness(0,small?1:8,0,small?3:12);
        E("Actions").Margin=new Thickness(0,small?10:21,0,0);
        E("Gallery").Margin=small?new Thickness(14,12,10,0):new Thickness(22,24,16,0);
        E("Glass").Margin=small?new Thickness(15,10,15,12):new Thickness(26,25,26,23);
        T("PhotoTitle").FontSize=small?20:26;
        T("Status").Margin=new Thickness(0,small?4:12,0,0);
        E("Variant").MaxWidth=width<1000&&!compact?95:160;
        B("Use").MinWidth=width<1000&&!compact?115:146;
        E("VideoStrip").MaxHeight=small?31:42;
        bool narrow=width<860&&!compact;
        T("SaveIconLabel").Visibility=narrow?Visibility.Collapsed:Visibility.Visible;
        B("Keep").MinWidth=narrow?44:112;
        B("Keep").Padding=narrow?new Thickness(9,0,9,0):new Thickness(16,0,16,0);
        E("TopLine").Visibility=Visibility.Visible;
        ((Grid)E("Artwork")).RowDefinitions[0].Height=new GridLength(E("TopLine").Visibility==Visibility.Visible?(small?35:42):0);
        SizeFrame();SizeTiles();
    }
    void Page(bool effects){
        if(busy||glass==effects)return;
        Point before=E("Screen").TranslatePoint(new Point(0,0),E("Artwork"));
        Zoom(false);glass=effects;
        Show("Gallery",!effects);Show("Glass",effects);
        Show("Simulation",effects);Show("ZoomFrame",!effects && material!=null);
        Show("Actions",!effects);Show("VideoStrip",!effects && current!=null&&current.Kind=="video"&&variant!=2&&CanShow());
        Show("Favorite",!effects);Show("More",!effects);
        Ease((TranslateTransform)E("TabSlide").RenderTransform,TranslateTransform.XProperty,glass?129:0,255);
        B("TabLibrary").Foreground=Ink(glass?"#B7C2D3":"#FFFFFF");B("TabGlass").Foreground=Ink(!glass?"#B7C2D3":"#FFFFFF");
        B("TabLibrary").FontWeight=glass?FontWeights.Normal:FontWeights.SemiBold;
        B("TabGlass").FontWeight=!glass?FontWeights.Normal:FontWeights.SemiBold;
        var dest=E(effects?"Glass":"Gallery");
        Fade(dest,0.25,1,240);
        var tr=new TranslateTransform(0,9);dest.RenderTransform=tr;Ease(tr,TranslateTransform.YProperty,0,280);
        if(effects){Fade(E("Simulation"),0,1,250);UpdatePreview();}
        TitleState();Layout();
        if(Motion){
            E("DisplayFrame").RenderTransform=null;w.UpdateLayout();
            var dy=before.Y-E("Screen").TranslatePoint(new Point(0,0),E("Artwork")).Y;
            var move=new TranslateTransform(0,dy);E("DisplayFrame").RenderTransform=move;
            Ease(move,TranslateTransform.YProperty,0,270);
        }
    }
    Options Read(){return new Options{Folders=On("Folders"),Menus=On("Menus"),Taskbar=On("Clear")?0:On("Acrylic")?1:2,Transmission=Value("Transmission"),Blur=Value("Blur"),TaskTint=Value("BarTint")};}
    string Signature(){return new JavaScriptSerializer().Serialize(Read());}
    void Fill(Options o){
        filling=true;
        UI<RadioButton>(new[]{"Clear","Acrylic","Normal"}[o.Taskbar]).IsChecked=true;
        UI<ToggleButton>("Folders").IsChecked=o.Folders;UI<ToggleButton>("Menus").IsChecked=o.Menus;
        UI<Slider>("Transmission").Value=o.Transmission;UI<Slider>("Blur").Value=o.Blur;UI<Slider>("BarTint").Value=o.TaskTint;
        filling=false;UpdatePreview();
    }
    void UpdatePreview(){
        if(filling)return;
        var o=Read();
        Show("BarDetail",o.Taskbar==1);
        E("FolderDetail").IsEnabled=o.Folders;E("FolderDetail").Opacity=o.Folders?1:.48;
        T("FolderHint").Text=o.Folders?"主屏文件夹保持磨砂，透光度越高，壁纸越明显。":"已选择使用 Windows 原生文件夹样式。";
        T("LightNumber").Text=o.Transmission+"%";T("BlurNumber").Text=o.Blur.ToString();T("TintNumber").Text=o.TaskTint+"%";
        double depth=o.Folders?o.Transmission/100.0:0;
        UI<Border>("Tint").Background=new SolidColorBrush(Color.FromArgb((byte)(255*(1-depth)),25,28,36));
        Img("Backdrop").Effect=new BlurEffect{Radius=o.Blur*.84,RenderingBias=RenderingBias.Performance};
        UI<Border>("TaskSample").Background=new SolidColorBrush(Color.FromArgb((byte)(o.Taskbar==0?0:o.Taskbar==1?85+o.TaskTint*1.75:223),26,36,54));
        GlassMsg(Signature()!=saved?"预览中，应用后生效":o.NeedHost?"当前设置已生效":"已使用系统样式，后台组件已退出");
    }
    async void Commit(){
        if(busy)return;
        var o=Read();string key=Signature();
        Lock(true);GlassMsg("正在应用…");
        try{
            await Task.Run(()=>ApplyProfile.Set(o));
            saved=key;UpdatePreview();
            if(Options.HostWindow()==IntPtr.Zero&&o.NeedHost)GlassMsg("后台未连接，请重试。",true);
        }catch(Exception e){GlassMsg(e.Message,true);}
        finally{Lock(false);}
    }
    void Lock(bool v){busy=v;E("Work").IsEnabled=!v;E("TabLibrary").IsEnabled=E("TabGlass").IsEnabled=!v;}
    void Keys(object sender,KeyEventArgs e){
        if(busy)return;
        bool control=Keyboard.Modifiers==ModifierKeys.Control;
        if(e.Key==Key.Escape){
            if(zoom)Zoom(false);else if(UI<TextBox>("Search").IsKeyboardFocused){UI<TextBox>("Search").Clear();Keyboard.ClearFocus();}
            else if(glass)Page(false);else w.Close();
        }else if(control&&e.Key==Key.D1)Page(false);
        else if(control&&e.Key==Key.D2)Page(true);
        else if(control&&(e.Key==Key.K||e.Key==Key.F)){Zoom(false);Page(false);UI<TextBox>("Search").Focus();UI<TextBox>("Search").SelectAll();}
        else if(control&&e.Key==Key.O){Zoom(false);Page(false);Browse();}
        else if(glass||UI<TextBox>("Search").IsKeyboardFocused||UI<Slider>("VideoFrame").IsKeyboardFocusWithin)return;
        else if(e.Key==Key.F5)Rescan(current==null?null:current.Key);
        else if(e.Key==Key.Left)Step(-1);
        else if(e.Key==Key.Right)Step(1);
        else if(e.Key==Key.Space&&(zoom||!(Keyboard.FocusedElement is ButtonBase)))Zoom(!zoom);
        else if(control&&e.Key==Key.Enter)Execute(true);
        else if(control&&e.Key==Key.D)Star();
        else return;
        e.Handled=true;
    }
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int n,ref int val,int size);
    Panel(string first){
        initial=first;
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))w=(Window)XamlReader.Load(stream);
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Lustre.ico")){
            var ico=new IconBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            Img("Mark").Source=ico.Frames[ico.Frames.Count-1];w.Icon=ico.Frames[3];
        }
        var area=SystemParameters.WorkArea;
        w.MinWidth=Math.Min(815,area.Width);w.MinHeight=Math.Min(568,area.Height);
        w.Width=Math.Min(w.Width,area.Width-24);w.Height=Math.Min(w.Height,area.Height-30);
        w.SourceInitialized+=delegate{
            int dark=1,corners=2;
            var h=new WindowInteropHelper(w).Handle;
            DwmSetWindowAttribute(h,20,ref dark,4);DwmSetWindowAttribute(h,33,ref corners,4);
        };
        w.Closing+=delegate(object s,System.ComponentModel.CancelEventArgs e){if(busy)e.Cancel=true;else closed=true;};
        w.PreviewKeyDown+=Keys;
        w.SizeChanged+=delegate{Layout();};
        E("DisplayFrame").SizeChanged+=delegate{SizeFrame();};
        E("TileArea").SizeChanged+=delegate{SizeTiles();};
        w.StateChanged+=delegate{
            bool max=w.WindowState==WindowState.Maximized;
            E("Root").Margin=new Thickness(max?7:0);
            UI<Shape>("MaxWinGlyph").Data=Geometry.Parse(max?"M8,7 V4 H20 V16 H17 M4,8 H16 V20 H4 Z":"M5,5 H19 V19 H5 Z");
        };
        Click("MinWin",()=>w.WindowState=WindowState.Minimized);
        Click("MaxWin",()=>w.WindowState=w.WindowState==WindowState.Normal?WindowState.Maximized:WindowState.Normal);
        Click("CloseWin",w.Close);Click("TabLibrary",()=>{Zoom(false);Page(false);});Click("TabGlass",()=>Page(true));
        Fill(Options.Load());saved=Signature();UpdatePreview();
        foreach(string id in new[]{"Clear","Acrylic","Normal","Folders","Menus"}){
            var toggle=UI<ToggleButton>(id);
            RoutedEventHandler change=delegate{UpdatePreview();if(!(toggle is RadioButton))SwitchMotion(toggle);};
            toggle.Checked+=change;toggle.Unchecked+=change;
        }
        foreach(string id in new[]{"Transmission","Blur","BarTint"})UI<Slider>(id).ValueChanged+=delegate{UpdatePreview();};
        Click("Defaults",()=>Fill(new Options()));Click("Apply",Commit);
        Click("ColorsLink",()=>Process.Start(new ProcessStartInfo("ms-settings:colors"){UseShellExecute=true}));
        SmoothScroll(UI<ScrollViewer>("GridScroll"));SmoothScroll(UI<ScrollViewer>("SettingsScroll"));
        GalleryEvents();
        w.Loaded+=delegate{Layout();Rescan(initial);};
        w.Activated+=delegate{
            if(!busy&&Signature()==saved){
                var o=Options.Load();
                if(new JavaScriptSerializer().Serialize(o)!=saved){Fill(o);saved=Signature();UpdatePreview();}
                if(o.NeedHost&&(Options.HostWindow()==IntPtr.Zero||File.Exists(Options.Health)))GlassMsg("材质组件未就绪，请点击应用效果。",true);
            }
        };
    }
    [STAThread]
    public static int Main(string[] args){
        try{
            if(args.Length==1&&args[0]=="--install"){ApplyProfile.Set(new Options());return 0;}
            if(args.Length==1&&args[0]=="--check"){new Panel(null);return 0;}
            bool first;
            using(Mutex guard=new Mutex(true,@"Local\Lustre.Workspace.v2",out first)){
                if(!first){
                    foreach(Process other in Process.GetProcessesByName("Lustre"))if(other.Id!=Process.GetCurrentProcess().Id&&other.MainWindowHandle!=IntPtr.Zero){
                        if(IsIconic(other.MainWindowHandle))ShowWindow(other.MainWindowHandle,9);
                        SetForegroundWindow(other.MainWindowHandle);break;
                    }
                    return 0;
                }
                var a=new Application();
                var panel=new Panel(args.Length>0?args[0]:null);
                a.Run(panel.w);
            }
            return 0;
        }catch(Exception ex){
            try{File.WriteAllText(Path.Combine(Options.Base,"work","panel-error.log"),ex.ToString());}catch{}
            if(args.Length==0)MessageBox.Show(ex.GetBaseException().Message,"Lustre",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int how);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
}
