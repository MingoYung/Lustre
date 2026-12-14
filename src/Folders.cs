using System;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.IO;
using Timer=System.Windows.Forms.Timer;

internal static class WinEvents {
    internal delegate void Callback(IntPtr hook,uint ev,IntPtr hwnd,int obj,int child,uint tid,uint stamp);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWinEventHook(uint start,uint end,IntPtr module,Callback callback,uint pid,uint tid,int flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
    internal static IntPtr Listen(uint start,uint end,Callback cb,uint pid=0,uint tid=0){
        return SetWinEventHook(start,end,IntPtr.Zero,cb,pid,tid,2);
    }
    internal static void Off(ref IntPtr token){if(token!=IntPtr.Zero){UnhookWinEvent(token);token=IntPtr.Zero;}}
}

// A hidden settings/message window. The host never changes Explorer's alpha, styles or backdrop.
sealed class Backing : NativeWindow, IDisposable {
    const int SCAN=0x8000+22, WALLCHANGE=0x8000+23, READY=0x8000+24;
    const int WM_CLOSE=16, WM_SETTINGCHANGE=26;
    static readonly IntPtr Null=IntPtr.Zero;
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder b,int n);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] static extern int GetAttr(IntPtr h,int n,out int value,int size);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visit action,IntPtr state);
    delegate bool Visit(IntPtr h,IntPtr state);
    Options settings;
    readonly Dictionary<IntPtr,FolderLayer> layers=new Dictionary<IntPtr,FolderLayer>();
    readonly List<FolderLayer> retired=new List<FolderLayer>();
    readonly Timer settle=new Timer{Interval=145};
    readonly Timer wallTimer=new Timer{Interval=220};
    readonly Timer audit=new Timer{Interval=1250};
    readonly Timer renderDelay=new Timer();
    WinEvents.Callback callback;
    IntPtr focusHook,minHook,showHook,cloakHook;
    int explorerPid,revision,retries;
    bool pending,loading,closing;
    WallpaperGlass active;
    volatile WallpaperGlass built;
    volatile string buildError;
    volatile string builtKey;
    string activeKey;
    static readonly string ErrorPath=Path.Combine(Options.Base,"work","folder-error.log");
    internal static void Log(Exception e){
        string message=e.GetType().Name+" "+e.Message;
        ThreadPool.QueueUserWorkItem(delegate{try{File.WriteAllText(ErrorPath,message);}catch{}});
    }
    readonly Taskbar bar=new Taskbar();
    int attempts;
    bool reapplied;
    void ScheduleBar(int delay) {
        renderDelay.Stop();attempts=0;reapplied=false;
        if(settings.Taskbar==2){bar.Dispose();ClearError();return;}
        renderDelay.Interval=delay;renderDelay.Start();
    }
    static void ClearError(){try{if(File.Exists(Options.Health))File.Delete(Options.Health);}catch{}}
    void RenderBar() {
        renderDelay.Stop();
        if(closing)return;
        try{
            bar.Set(settings.Taskbar,settings.TaskTint);
            ClearError();
            if(!reapplied){reapplied=true;renderDelay.Interval=1250;renderDelay.Start();}
        }catch(Exception ex){
            if(++attempts<=5){renderDelay.Interval=Math.Min(8000,attempts*1450);renderDelay.Start();}
            try{File.WriteAllText(Options.Health,ex.Message);}catch{}
        }
    }
    static bool IsFolder(IntPtr h,out int p){
        p=0;if(h==Null)return false;
        StringBuilder name=new StringBuilder(64);
        if(GetClassName(h,name,64)==0||name.ToString()!="CabinetWClass")return false;
        Options.GetWindowThreadProcessId(h,out p);
        if(p<=0) return false;
        int shell;Options.GetWindowThreadProcessId(GetShellWindow(),out shell);
        if(p==shell)return true;
        try {using(var proc=Process.GetProcessById(p)){
            return string.Equals(proc.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase);
        }}catch{return false;}
    }
    public Backing(){
        settings=Options.Load();
        var cp=new CreateParams{Caption=Options.Caption,Style=unchecked((int)0x88000000),ExStyle=0x08000080};
        CreateHandle(cp);
        callback=OnChange;
        settle.Tick+=delegate{settle.Stop();QueueScan();};
        audit.Tick+=delegate{QueueScan();};
        wallTimer.Tick+=delegate{wallTimer.Stop();if(retries>0&&!loading&&settings.Folders)StartBuild();else RequestFrame();};
        renderDelay.Tick+=delegate{RenderBar();};
        try{if(File.Exists(ErrorPath))File.Delete(ErrorPath);}catch{}
        Track();RequestFrame();ScheduleBar(35);
    }
    void Track(){
        if(!settings.Folders){
            WinEvents.Off(ref focusHook);WinEvents.Off(ref minHook);WinEvents.Off(ref showHook);WinEvents.Off(ref cloakHook);
            explorerPid=0;settle.Stop();audit.Stop();wallTimer.Stop();
            foreach(var layer in layers.Values)Retire(layer);
            layers.Clear();active=null;activeKey=null;return;
        }
        if(focusHook==Null)focusHook=WinEvents.Listen(3,3,callback);
        if(minHook==Null)minHook=WinEvents.Listen(0x16,0x17,callback);
        int pid;Options.GetWindowThreadProcessId(GetShellWindow(),out pid);
        if(pid!=explorerPid||showHook==Null||cloakHook==Null){
            WinEvents.Off(ref showHook);WinEvents.Off(ref cloakHook);explorerPid=pid;
            if(pid!=0){
                showHook=WinEvents.Listen(0x8001,0x8003,callback,(uint)pid);
                cloakHook=WinEvents.Listen(0x8017,0x8018,callback,(uint)pid);
            }
        }
        QueueScan();
    }
    void OnChange(IntPtr hook,uint evt,IntPtr h,int obj,int child,uint t,uint stamp){
        if(closing||!settings.Folders)return;
        if(evt>=0x8000){
            if(obj!=0||child!=0||h==Null)return;
            if(!layers.ContainsKey(h)){
                int unused;if(evt==0x8001||!IsFolder(h,out unused))return;
            }
        }
        QueueScan();
        settle.Stop();settle.Start();
    }
    void QueueScan(){
        if(!pending&&!closing)pending=Options.PostMessage(Handle,SCAN,Null,Null);
    }
    void Retire(FolderLayer layer){layer.Stop();retired.Add(layer);}
    void Scan(){
        retired.RemoveAll(l=>l.Done);
        if(!settings.Folders||active==null||closing)return;
        var gone=new HashSet<IntPtr>(layers.Keys);
        if(!SystemInformation.HighContrast){
            EnumWindows(delegate(IntPtr h,IntPtr unused){
                int p,cloak;
                if(!IsWindowVisible(h)||!IsFolder(h,out p))return true;
                if(GetAttr(h,14,out cloak,4)==0&&cloak!=0)return true;
                uint tid=Options.GetWindowThreadProcessId(h,out p);
                if(tid==0)return true;
                FolderLayer layer;
                if(layers.TryGetValue(h,out layer)){
                    if(layer.Matches(p,tid)){
                        gone.Remove(h);layer.Check(active);return true;
                    }
                    Retire(layer);layers.Remove(h);gone.Remove(h);
                }
                if(!IsIconic(h))layers[h]=new FolderLayer(h,p,tid,active);
                return true;
            },Null);
        }
        foreach(var h in gone){Retire(layers[h]);layers.Remove(h);}
        // Only recheck open folders. No desktop-wide per-frame polling.
        audit.Enabled=layers.Count>0||focusHook==Null||minHook==Null;
    }
    void RequestFrame(){
        revision++;retries=0;
        if(settings.Folders&&!loading)StartBuild();
    }
    void StartBuild(){
        int id=revision,blur=settings.Blur,t=settings.Transmission;
        var area=Screen.PrimaryScreen.Bounds;IntPtr receiver=Handle;
        WallpaperGlass previous=active;string previousKey=activeKey;
        built=null;builtKey=null;buildError=null;loading=true;
        ThreadPool.QueueUserWorkItem(delegate{
            try{
                string path=null;
                foreach(string mon in Desktop.Monitors())if(Desktop.Connected(mon)&&Desktop.Primary(mon)){path=Desktop.Current(mon);break;}
                if(String.IsNullOrEmpty(path)||!File.Exists(path))throw new IOException("主屏静态壁纸暂时不可用。");
                var info=new FileInfo(path);
                builtKey=path+"|"+info.Length+"|"+info.LastWriteTimeUtc.Ticks+"|"+area+"|"+blur+"|"+t;
                built=previous!=null&&builtKey==previousKey?previous:new WallpaperGlass(path,area,blur,t);
            }catch(Exception e){buildError=e.Message;}
            Options.PostMessage(receiver,READY,new IntPtr(id),Null);
        });
    }
    void Accept(int id){
        loading=false;
        if(!settings.Folders||closing){built=null;return;}
        if(id!=revision){StartBuild();return;}
        if(built==null){
            if(++retries<=3){wallTimer.Interval=500*retries;wallTimer.Start();}
            else Log(new IOException(buildError??"无法读取壁纸。"));
            return;
        }
        active=built;activeKey=builtKey;built=null;retries=0;
        QueueScan();
    }
    protected override void WndProc(ref Message m){
        try{
            if(m.Msg==Taskbar.Created){
                Track();ScheduleBar(700);settle.Stop();settle.Start();return;
            }
            switch(m.Msg){
                case WM_CLOSE:closing=true;Application.ExitThread();return;
                case 0x11:m.Result=new IntPtr(1);return;
                case SCAN:pending=false;Scan();return;
                case READY:Accept(m.WParam.ToInt32());return;
                case WM_SETTINGCHANGE:
                    if(m.WParam.ToInt64()==20||m.WParam==Null){
                        wallTimer.Stop();wallTimer.Interval=220;retries=0;wallTimer.Start();
                    }
                    QueueScan();break;
                case 0x31A:QueueScan();break;
                case 0x31E:activeKey=null;RequestFrame();ScheduleBar(200);break;
                case 0x7E:case WALLCHANGE:case Options.Reload:
                    if(m.Msg==0x7E)activeKey=null;
                    settings=Options.Load();
                    if(!settings.NeedHost){closing=true;Application.ExitThread();return;}
                    wallTimer.Stop();Track();RequestFrame();ScheduleBar(m.Msg==0x7E?700:20);return;
            }
            base.WndProc(ref m);
        }catch(Exception e){Log(e);}
    }
    public void Dispose(){
        closing=true;
        WinEvents.Off(ref focusHook);WinEvents.Off(ref minHook);WinEvents.Off(ref showHook);WinEvents.Off(ref cloakHook);
        renderDelay.Dispose();settle.Dispose();wallTimer.Dispose();audit.Dispose();
        foreach(var layer in layers.Values)Retire(layer);
        var timer=Stopwatch.StartNew();
        foreach(var layer in retired){int remaining=900-(int)timer.ElapsedMilliseconds;if(remaining>0)layer.Wait(remaining);}
        bar.Dispose();
        if(Handle!=Null)DestroyHandle();
    }
    [STAThread]
    static void Main(string[] args){
        bool created;
        using(Mutex mutex=new Mutex(true,@"Local\Lustre.Materials.v2",out created)){
            if(!created || (args.Length>0&&args[0]=="--stop")){
                IntPtr h=Options.HostWindow();
                if(h!=Null)Options.PostMessage(h,(args.Length>0 && args[0]=="--stop")?WM_CLOSE:Options.Reload,Null,Null);
                return;
            }
            if(!Options.Load().NeedHost)return;
            SetProcessDpiAwarenessContext(new IntPtr(-4));
            Application.OleRequired();
            try{using(var b=new Backing())Application.Run();}
            catch(Exception e){try{File.WriteAllText(Path.Combine(Options.Base,"work","folder-error.log"),e.Message);}catch{}}
        }
    }
}
