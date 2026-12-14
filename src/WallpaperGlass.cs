using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.ComponentModel;
using System.Runtime.InteropServices;

// Immutable, shared between window threads. All filtering is done off the UI threads.
internal sealed class WallpaperGlass {
    internal readonly Rectangle Bounds;
    internal readonly byte Opacity;
    readonly int[] pixels;
    readonly int width,height;
    public WallpaperGlass(string path, Rectangle screen, int blur, int transmission){
        Bounds=screen;
        Opacity=(byte)Math.Round(255.0*transmission/100);
        double reduce=Math.Max(2.0,Math.Max(screen.Width/1536.0,screen.Height/1080.0));
        width=Math.Max(2,(int)Math.Round(screen.Width/reduce));
        height=Math.Max(2,(int)Math.Round(screen.Height/reduce));
        pixels=new int[checked(width*height)];
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var source=Image.FromStream(file,false,false))
        using(var small=new Bitmap(width,height,PixelFormat.Format32bppRgb)){
            double scale=Math.Max((double)width/source.Width,(double)height/source.Height);
            int w=(int)Math.Ceiling(source.Width*scale),h=(int)Math.Ceiling(source.Height*scale);
            using(var g=Graphics.FromImage(small))
            using(var a=new ImageAttributes()){
                a.SetWrapMode(WrapMode.TileFlipXY);
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode=PixelOffsetMode.Half;
                g.DrawImage(source,new Rectangle((width-w)/2,(height-h)/2,w,h),0,0,source.Width,source.Height,GraphicsUnit.Pixel,a);
            }
            var data=small.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{Marshal.Copy(data.Scan0,pixels,0,pixels.Length);}finally{small.UnlockBits(data);}
        }
        // Three separable, edge-clamped passes approximate a Gaussian. No block-sized pixels.
        int[] scratch=new int[pixels.Length];
        double size=Math.Max(1,blur*.56/reduce-.5);
        for(int k=0;k<3;k++){
            int r=Math.Max(1,(int)Math.Floor(size+(k+.5)/3));
            Pass(pixels,scratch,width,height,r);
            Pass(scratch,pixels,height,width,r);
        }
    }
    // Write the transpose so both filter directions read contiguous rows.
    static void Pass(int[] src,int[] dst,int w,int h,int r){
        int count=2*r+1;
        for(int y=0;y<h;y++){
            int row=y*w,red=0,green=0,blue=0;
            for(int k=-r;k<=r;k++){
                int value=src[row+Math.Min(w-1,Math.Max(0,k))];
                red+=(value>>16)&255;green+=(value>>8)&255;blue+=value&255;
            }
            for(int x=0;x<w;x++){
                dst[x*h+y]=unchecked((int)0xff000000)|((red+r)/count<<16)|((green+r)/count<<8)|((blue+r)/count);
                int a=src[row+Math.Max(0,x-r)],b=src[row+Math.Min(w-1,x+r+1)];
                red+=((b>>16)&255)-((a>>16)&255);
                green+=((b>>8)&255)-((a>>8)&255);
                blue+=(b&255)-(a&255);
            }
        }
    }

    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)]static extern IntPtr SelectObject(IntPtr dc,IntPtr bitmap);
    [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr bitmap);
    [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr h,IntPtr dst,IntPtr pos,ref Size size,IntPtr src,ref Point origin,int key,ref uint blend,int flags);
    // Upload once on attachment or a real material change. Moving never calls this method.
    internal void Upload(IntPtr h){
        IntPtr zero=IntPtr.Zero,bitmap=zero,dc=zero,old=zero;
        GCHandle pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try{
            using(var src=new Bitmap(width,height,width*4,PixelFormat.Format32bppRgb,pin.AddrOfPinnedObject()))
            using(var dst=new Bitmap(Bounds.Width,Bounds.Height,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(dst))
                using(var a=new ImageAttributes()){
                    g.InterpolationMode=InterpolationMode.Bilinear;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    a.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src,new Rectangle(Point.Empty,Bounds.Size),0,0,width,height,GraphicsUnit.Pixel,a);
                }
                bitmap=dst.GetHbitmap();
            }
            dc=CreateCompatibleDC(zero);
            if(dc==zero||bitmap==zero)throw new Win32Exception();
            old=SelectObject(dc,bitmap);
            if(old==zero||old==new IntPtr(-1))throw new Win32Exception();
            var size=Bounds.Size;var origin=Point.Empty;
            uint blend=(uint)Opacity<<16;
            if(!UpdateLayeredWindow(h,zero,zero,ref size,dc,ref origin,0,ref blend,2))throw new Win32Exception();
        }finally{
            if(old!=zero&&old!=new IntPtr(-1))SelectObject(dc,old);
            if(dc!=zero)DeleteDC(dc);
            if(bitmap!=zero)DeleteObject(bitmap);
            pin.Free();
        }
    }
}
