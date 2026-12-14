using System;
using System.Drawing;
using System.ComponentModel;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer=System.Windows.Forms.Timer;

// A disabled, pointer-transparent child is clipped and moved by Explorer's own window.
// Each parent gets its own message pump. No taskbar COM calls, file IO or wallpaper filtering here.
internal sealed class FolderLayer : NativeWindow {
    const string Mark="Lustre.Folder.Material.v3";
    const int Refresh=0x8000+41;
    const int ChildDisabled=0x48000000;
    const int LayeredPassThrough=0x08080024; // NOACTIVATE, LAYERED, TRANSPARENT, NOPARENTNOTIFY
    const int PlaceFlags=0x10|0x01|0x200; // NOACTIVATE, NOSIZE, NOOWNERZORDER
    static readonly IntPtr Zero=IntPtr.Zero;
    [DllImport("user32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(int ex,string cls,string name,int style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr module,IntPtr data);
    [DllImport("user32.dll")]static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,int n);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point p);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Box b);
    [StructLayout(LayoutKind.Sequential)]struct Box {public int x,y,r,b;}
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetProp(IntPtr h,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetProp(IntPtr h,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr RemoveProp(IntPtr h,string name);
    [DllImport("user32.dll")]static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    readonly IntPtr folder;
    readonly int process;
    readonly uint owner;
    readonly Thread thread;
    volatile WallpaperGlass desired;
    WallpaperGlass actual;
    volatile bool stopped;
    IntPtr inbox,child,positionHook,moveHook,orderHook;
    WinEvents.Callback callback;
    Timer follow;
    int moveSince;
    bool updating,shown;
    Point previous;
    internal FolderLayer(IntPtr parent,int pid,uint tid,WallpaperGlass glass){
        folder=parent;process=pid;owner=tid;desired=glass;
        thread=new Thread(Run){IsBackground=true,Name="Lustre.Folder"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
    internal bool Matches(int pid,uint tid){return !stopped&&thread.IsAlive&&process==pid&&owner==tid;}
    internal void Check(WallpaperGlass glass){desired=glass;Signal();}
    internal void Stop(){stopped=true;Signal();}
    internal bool Done{get{return !thread.IsAlive;}}
    internal void Wait(int ms){if(thread.IsAlive)thread.Join(ms);}
    void Signal(){
        var h=Interlocked.CompareExchange(ref inbox,Zero,Zero);
        if(h!=Zero)Options.PostMessage(h,Refresh,Zero,Zero);
    }
    bool Valid(){
        int pid;
        return Options.GetWindowThreadProcessId(folder,out pid)==owner&&pid==process&&IsWindow(folder);
    }
    bool Ours(){
        return child!=Zero&&GetParent(child)==folder&&GetProp(child,Mark)==folder;
    }
    void Release(){
        if(Ours()){RemoveProp(child,Mark);DestroyWindow(child);}
        child=Zero;actual=null;shown=false;
    }
    void Run(){
        try{
            if(stopped||!Valid())return;
            var awareness=GetWindowDpiAwarenessContext(folder);
            if(awareness!=Zero)SetThreadDpiAwarenessContext(awareness);
            CreateHandle(new CreateParams{Parent=new IntPtr(-3),Caption="Lustre.Folder.Events"});
            Interlocked.Exchange(ref inbox,Handle);
            follow=new Timer{Interval=15};
            follow.Tick+=delegate{
                if(unchecked((uint)(Environment.TickCount-moveSince))>2500)follow.Stop();
                Move(false);
            };
            callback=OnChange;
            positionHook=WinEvents.Listen(0x800B,0x800B,callback,(uint)process,owner);
            moveHook=WinEvents.Listen(10,11,callback,(uint)process,owner);
            orderHook=WinEvents.Listen(0x8004,0x8004,callback,(uint)process,owner);
            if(positionHook==Zero||moveHook==Zero)throw new Win32Exception();
            if(stopped)return;
            Signal();
            Application.Run();
        }catch(Exception e){Backing.Log(e);}
        finally{
            stopped=true;Interlocked.Exchange(ref inbox,Zero);
            WinEvents.Off(ref positionHook);WinEvents.Off(ref moveHook);WinEvents.Off(ref orderHook);
            if(follow!=null)follow.Dispose();
            Release();desired=null;if(Handle!=Zero)DestroyHandle();
        }
    }
    void OnChange(IntPtr hook,uint ev,IntPtr h,int obj,int id,uint tid,uint ts){
        if(stopped||h!=folder||updating)return;
        if(ev==0x8004){if(obj==0||obj==-4)Move(true);return;}
        if(ev==10){moveSince=Environment.TickCount;follow.Start();}
        else if(ev==11)follow.Stop();
        else if(obj!=0||id!=0)return;
        if(follow.Enabled)moveSince=Environment.TickCount;
        Move(false);
    }
    // Explorer keeps its small title-bar input proxies at the front. Leave those alone.
    bool CoversContents(){
        IntPtr above=GetWindow(child,3);
        for(int i=0;i<64&&above!=Zero;i++){
            Box r;
            if(IsWindowVisible(above)&&GetWindowRect(above,out r)&&r.r-r.x>96&&r.b-r.y>80)return false;
            above=GetWindow(above,3);
        }
        return true;
    }
    // Move relative to the client origin only. The parent does all clipping, even at screen edges.
    void Move(bool check){
        if(updating||stopped||actual==null)return;
        updating=true;
        try{
            if(!Ours()){if(check)Signal();return;}
            if(IsIconic(folder)||!IsWindowVisible(folder)){
                if(shown)SetWindowPos(child,Zero,0,0,0,0,PlaceFlags|0x80|2|4);
                shown=false;return;
            }
            var origin=Point.Empty;if(!ClientToScreen(folder,ref origin))return;
            var bounds=actual.Bounds;
            var offset=new Point(bounds.Left-origin.X,bounds.Top-origin.Y);
            bool front=!check||CoversContents();
            bool current=shown&&offset==previous;
            if(check&&current){
                Box r;
                current=IsWindowVisible(child)&&GetWindowRect(child,out r)&&r.x==bounds.X&&r.y==bounds.Y&&r.r-r.x==bounds.Width&&r.b-r.y==bounds.Height;
            }
            if(current&&front)return;
            int flags=PlaceFlags|(front&&shown?4:0)|(shown&&!check?0:0x40);
            if(SetWindowPos(child,Zero,offset.X,offset.Y,0,0,flags)){
                previous=offset;shown=true;
            }else shown=false;
        }finally{updating=false;}
    }
    void Maintain(){
        if(stopped||!Valid()){stopped=true;Application.ExitThread();return;}
        WallpaperGlass next=desired;
        if(IsIconic(folder)||!IsWindowVisible(folder)){Move(true);return;}
        if(!Ours()){
            actual=null;shown=false;
            Point p=Point.Empty;
            if(!ClientToScreen(folder,ref p))return;
            child=CreateWindowEx(LayeredPassThrough,"Static","",ChildDisabled,next.Bounds.X-p.X,next.Bounds.Y-p.Y,
                next.Bounds.Width,next.Bounds.Height,folder,Zero,Zero,Zero);
            if(child==Zero)throw new Win32Exception();
            if(!SetProp(child,Mark,folder)){
                int err=Marshal.GetLastWin32Error();DestroyWindow(child);child=Zero;throw new Win32Exception(err);
            }
        }
        if(actual!=next){
            next.Upload(child);
            actual=next;shown=false;
        }
        Move(true);
    }
    protected override void WndProc(ref Message m){
        if(m.Msg==Refresh){
            try{Maintain();}catch(Exception e){Backing.Log(e);if(actual==null)Release();}
            return;
        }
        base.WndProc(ref m);
    }
}
