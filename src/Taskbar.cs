using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.IO;
using System.Text;

// Thin client for the signed, unchanged TranslucentTB 2026.4 ExplorerTAP renderer.
// Its only target is the local desktop shell's own taskbar. No path or HWND comes from the library.
internal sealed class Taskbar : IDisposable {
    const string Renderer=@"Engine\ExplorerTAP.dll";
    const string Hash="EE4051D9E1805DC9B940CAA77816423F9CBA31A9F9B5EA51DB840405D365D19C";
    [ComImport,Guid("5BCF9150-C28A-4EF2-913C-4C3EA2F5EAD0"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAppearance {
        void SetTaskbarAppearance(IntPtr bar, int material, uint abgr);
        void SetTaskbarBlur(IntPtr bar, uint abgr, float strength);
        void ReturnTaskbarToDefaultAppearance(IntPtr bar);
        void SetTaskbarBorderVisibility(IntPtr bar, [MarshalAs(UnmanagedType.Bool)] bool visible);
        void RestoreAllTaskbarsToDefault();
        [PreserveSig] int RestoreAllTaskbarsToDefaultWhenProcessDies(int process);
    }
    [DllImport(Renderer,EntryPoint="InjectExplorerTAP",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory|DllImportSearchPath.System32)]
    static extern int OpenAppearanceService(IntPtr taskbar,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IAppearance appearance);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string title);
    [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]internal static extern int RegisterWindowMessage(string name);
    internal static readonly int Created=RegisterWindowMessage("TaskbarCreated");
    IAppearance api;
    IntPtr main;
    int owner;
    static int Pid(IntPtr hwnd){int id=0;if(hwnd!=IntPtr.Zero)Options.GetWindowThreadProcessId(hwnd,out id);return id;}
    static void Verify(){
        using(var dll=File.OpenRead(Options.Renderer))
        using(var sha=SHA256.Create())
            if(BitConverter.ToString(sha.ComputeHash(dll)).Replace("-","")!=Hash)
                throw new InvalidDataException("任务栏组件校验失败。");
    }
    internal void Set(int mode,int tint){
        if(mode==2){Dispose();return;}
        int pid=Pid(GetShellWindow());
        IntPtr tray=Options.FindWindow("Shell_TrayWnd",null);
        if(pid<=0 || Pid(tray)!=pid)throw new InvalidOperationException("等待 Windows 任务栏就绪。");
        if(api==null||tray!=main||owner!=pid){
            Release();
            using(Process explorer=Process.GetProcessById(pid)){
                if(!String.Equals(explorer.MainModule.FileName,Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("仅支持 Windows 原生任务栏。");
            }
            Verify();
            Guid id=typeof(IAppearance).GUID;
            int hr=OpenAppearanceService(tray,ref id,out api);
            Marshal.ThrowExceptionForHR(hr);
            if(api==null)throw new InvalidOperationException("任务栏组件还未就绪。");
            main=tray;owner=pid;
            using(var self=Process.GetCurrentProcess())api.RestoreAllTaskbarsToDefaultWhenProcessDies(self.Id);
        }
        uint abgr=mode==0?0u:0x00422A1Bu|((uint)Math.Round(Options.Range(tint,5,90)*255/100.0)<<24);
        try{
            Style(tray,mode,abgr);
            IntPtr other=IntPtr.Zero;
            while((other=FindWindowEx(IntPtr.Zero,other,"Shell_SecondaryTrayWnd",null))!=IntPtr.Zero){
                if(Pid(other)==pid)Style(other,mode,abgr);
            }
        }catch{Release();throw;}
    }
    void Style(IntPtr bar,int mode,uint abgr){
        api.SetTaskbarAppearance(bar,mode==0?1:0,abgr);
        api.SetTaskbarBorderVisibility(bar,false);
    }
    void Release(){
        if(api!=null){try{Marshal.ReleaseComObject(api);}catch{}api=null;}
        main=IntPtr.Zero;owner=0;
    }
    public void Dispose(){
        if(api!=null)try{api.RestoreAllTaskbarsToDefault();}catch{}
        Release();
    }
}
