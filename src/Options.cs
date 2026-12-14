using System;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
internal sealed class Options {
    public const string Key=@"Software\DesktopGlass\Profile";
    public const string Colors=@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    public const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunName="Lustre";
    public const string Caption="Lustre.Desktop.Materials.v2";
    public const int Reload=0x8000+15;
    public static readonly string Base=AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string Host=Path.Combine(Base,"Lustre.Host.exe");
    public bool NeedHost {get{return Folders || Taskbar!=2;}}
    public static readonly string Health=Path.Combine(Base,"work","taskbar-error.log");
    public static readonly string Walls=Path.Combine(Base,"wallpapers");
    public static readonly string Renderer=Path.Combine(Base,@"Engine\ExplorerTAP.dll");
    public int Transmission=20, Blur=32, Taskbar=File.Exists(Renderer)?0:2, TaskTint=38;
    public bool Folders=true, Menus=true;
    public static int Range(int v,int low,int high){return Math.Min(Math.Max(v,low),high);}
    public static int Read(string path,string name,int fallback) {
        object n=Registry.GetValue("HKEY_CURRENT_USER\\"+path,name,null);
        return n is int ? (int)n : fallback;
    }
    public static Options Load() {
        Options o=new Options();
        o.Transmission=Range(Read(Key,"Transmission",20),5,32);
        o.Blur=Range(Read(Key,"Blur",32),8,64);
        o.Folders=Read(Key,"Folders",1)==1;
        o.Taskbar=Range(Read(Key,"Taskbar",o.Taskbar),0,2);
        o.TaskTint=Range(Read(Key,"TaskTint",38),5,90);
        o.Menus=Read(Colors,"EnableTransparency",1)!=0;
        return o;
    }
    public void Save() {
        using(var k=Registry.CurrentUser.CreateSubKey(Key)){
            k.SetValue("Transmission",Transmission);k.SetValue("Blur",Blur);
            k.SetValue("Folders",Folders?1:0);k.SetValue("Taskbar",Taskbar);
            k.SetValue("TaskTint",TaskTint);
        }
    }
    public void EnsureRun(){
        using(var k=Registry.CurrentUser.CreateSubKey(RunKey)){
            string command="\""+Host+"\"";
            var prev=k.GetValue(RunName);
            if(prev!=null && !String.Equals((string)prev,command,StringComparison.OrdinalIgnoreCase))throw new IOException("同名的启动项属于另一处安装，未覆盖。");
            if(NeedHost)k.SetValue(RunName,command);else k.DeleteValue(RunName,false);
        }
    }
    public static void RefreshHost(){
        IntPtr host=HostWindow();
        if(host!=IntPtr.Zero)PostMessage(host,Reload,IntPtr.Zero,IntPtr.Zero);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    internal static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")]
    internal static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    internal static IntPtr HostWindow() {
        IntPtr h=FindWindow(null,Caption);
        if(h==IntPtr.Zero)return h;
        int pid;GetWindowThreadProcessId(h,out pid);
        try{using(Process p=Process.GetProcessById(pid)){
            if(String.Equals(p.MainModule.FileName,Host,StringComparison.OrdinalIgnoreCase))return h;
        }}catch{}
        return IntPtr.Zero;
    }
}
