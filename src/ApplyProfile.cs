using System;
using Microsoft.Win32;
using System.IO;
using System.Diagnostics;
using System.Threading;
internal static class ApplyProfile {
    static void Sync(Options o) {
        o.EnsureRun();
        IntPtr h=Options.HostWindow();
        if(!o.NeedHost){
            if(h!=IntPtr.Zero){
                Options.PostMessage(h,16,IntPtr.Zero,IntPtr.Zero);
                for(int i=0;i<48&&Options.HostWindow()!=IntPtr.Zero;i++)Thread.Sleep(50);
                if(Options.HostWindow()!=IntPtr.Zero)throw new IOException("材质组件还在运行，请重试。");
            }
            return;
        }
        if(h==IntPtr.Zero) {
            Process.Start(new ProcessStartInfo(Options.Host){WorkingDirectory=Options.Base,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden}).Dispose();
            for(int i=0;i<70 && (h=Options.HostWindow())==IntPtr.Zero;i++)Thread.Sleep(50);
            if(h==IntPtr.Zero)throw new IOException("后台组件未启动，请检查 Lustre.Host.exe。");
        }else Options.RefreshHost();
        Thread.Sleep(260);
        if(o.Taskbar!=2 && File.Exists(Options.Health))throw new IOException("任务栏组件暂不可用，请稍后重试。");
    }
    public static void Set(Options o){
        if(o.NeedHost&&!File.Exists(Options.Host))throw new FileNotFoundException("请将 Lustre.Host.exe 放回安装目录。");
        if(o.Taskbar!=2 && !File.Exists(Options.Renderer))throw new FileNotFoundException("缺少 ExplorerTAP.dll。请按 Engine 目录中的说明安装，或选择「系统」任务栏。");
        Options prev=Options.Load();
        using(RegistryKey colors=Registry.CurrentUser.OpenSubKey(Options.Colors,true)){
            if(colors==null)throw new IOException("无法打开 Windows 个性化设置。");
            try{
                o.Save();
                if(o.Menus!=prev.Menus){colors.SetValue("EnableTransparency",o.Menus?1:0);Desktop.RefreshColors();}
                Sync(o);
            }catch{
                prev.Save();
                if(o.Menus!=prev.Menus){colors.SetValue("EnableTransparency",prev.Menus?1:0);Desktop.RefreshColors();}
                try{Sync(prev);}catch{}
                throw;
            }
        }
    }
}
