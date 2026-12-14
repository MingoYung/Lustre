using System;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
public static class Desktop {
    [ComImport,Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string file);
        [return:MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string id);
        [return:MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
        uint GetMonitorDevicePathCount();
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string id,out Rect r);
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect {public int x,y,r,b;}
    public static bool Primary(string id) {
        IDesktopWallpaper d=Shell();Rect r;
        try{return d.GetMonitorRECT(id,out r)==0 && r.x==0 && r.y==0 && r.r>0 && r.b>0;}
        finally{Marshal.FinalReleaseComObject(d);}
    }
    public static bool Connected(string id) {
        IDesktopWallpaper d=Shell(); Rect r;
        try{return d.GetMonitorRECT(id,out r)==0 && r.r>r.x && r.b>r.y;}
        finally{Marshal.FinalReleaseComObject(d);}
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    public static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string text, uint flags,uint timeout,out IntPtr result);
    public static void RefreshColors() {
        IntPtr ignore;
        SendMessageTimeout(new IntPtr(65535),0x1A,IntPtr.Zero,"ImmersiveColorSet",2,250,out ignore);
    }
    static IDesktopWallpaper Shell(){
        return (IDesktopWallpaper)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD")));
    }
    public static string[] Monitors() {
        IDesktopWallpaper d=Shell();
        try {
            string[] result=new string[d.GetMonitorDevicePathCount()];
            for(uint i=0;i<result.Length;i++)result[i]=d.GetMonitorDevicePathAt(i);
            return result;
        } finally { Marshal.FinalReleaseComObject(d); }
    }
    public static string Current(string id) {
        IDesktopWallpaper d=Shell();
        try{return d.GetWallpaper(id);}
        finally {Marshal.FinalReleaseComObject(d);}
    }
    public static void Apply(string file,string id) {
        if(!System.IO.File.Exists(file))throw new System.IO.FileNotFoundException("找不到壁纸",file);
        IDesktopWallpaper d=Shell();
        try{d.SetWallpaper(String.IsNullOrEmpty(id)?null:id,file);}
        finally {Marshal.FinalReleaseComObject(d);}
    }
}
