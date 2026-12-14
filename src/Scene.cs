using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dict=System.Collections.Generic.Dictionary<string,object>;

// A bounded reader for static image layers. No scene code or paths from the package
// are executed or extracted to the filesystem.
internal static class Scene {
    sealed class Entry {
        internal string Name;
        internal long Start;
        internal int Size,Order,Width,Height,FrameW,FrameH,Format,Length,Compressed;
        internal long Payload;
    }
    static int Int(byte[] bytes,int p){return BitConverter.ToInt32(bytes,p);}
    static string Tag(byte[] bytes,int p){return Encoding.ASCII.GetString(bytes,p,8);}
    static string Field(BinaryReader r){
        int n=r.ReadInt32();if(n<1||n>4096)throw new InvalidDataException();
        return Encoding.UTF8.GetString(r.ReadBytes(n)).Replace('\\','/').TrimEnd('\0');
    }
    static void Check(bool valid){if(!valid)throw new InvalidDataException("场景纹理不受支持，请改用工坊封面。");}
    static bool Header(BinaryReader r,Entry e){
        if(e.Size<95)return false;
        r.BaseStream.Position=e.Start;
        byte[] h=r.ReadBytes(95);
        if(Tag(h,0)!="TEXV0005" || Tag(h,9)!="TEXI0001")return false;
        string box=Tag(h,46);
        int p=box=="TEXB0002"?63:box=="TEXB0003"?67:box=="TEXB0004"?71:0;
        if(p==0||Int(h,p-4)<=0)return false;
        e.Format=Int(h,18);e.Width=Int(h,34);e.Height=Int(h,38);
        e.FrameW=Int(h,p);e.FrameH=Int(h,p+4);
        e.Length=Int(h,p+16);e.Payload=e.Start+p+20;
        e.Compressed=Int(h,p+8)==1?Int(h,p+12):0;
        return e.Width>=96 && e.Height>=96 && e.FrameW>0 && e.FrameH>0 &&
            e.FrameW<=16384 && e.FrameH<=16384 && (long)e.FrameW*e.FrameH<=80000000 &&
            e.Width<=e.FrameW && e.Height<=e.FrameH && e.Length>16 && e.Length<=160*1024*1024 &&
            e.Payload+e.Length<=e.Start+e.Size && e.Compressed>=0 && e.Compressed<=256*1024*1024 &&
            (e.Format==0||e.Format==4||e.Format==6||e.Format==7);
    }
    internal static byte[] Read(string file,out bool layers){
        using(var f=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        using(var br=new BinaryReader(f)){
            Check(Field(br).StartsWith("PKGV",StringComparison.Ordinal));
            int n=br.ReadInt32();Check(n>0 && n<=30000);
            var entries=new List<Entry>();
            for(int i=0;i<n;i++){
                string name=Field(br);
                int offset=br.ReadInt32(),length=br.ReadInt32();
                Check(offset>=0&&length>=0&&f.Position<=12*1024*1024);
                if(name.EndsWith(".tex",StringComparison.OrdinalIgnoreCase)||name=="scene.json")
                    entries.Add(new Entry{Name=name,Start=offset,Size=length});
            }
            long start=f.Position;
            foreach(var e in entries){e.Start+=start;Check(e.Start+e.Size<=f.Length);}
            var models=new List<string>();
            Entry scene=entries.FirstOrDefault(v=>v.Name=="scene.json");
            if(scene!=null && scene.Size<6*1024*1024)try{
                f.Position=scene.Start;
                var doc=new JavaScriptSerializer{MaxJsonLength=6300000,RecursionLimit=90}.Deserialize<Dict>(Encoding.UTF8.GetString(br.ReadBytes(scene.Size)));
                foreach(var raw in (System.Collections.IEnumerable)doc["objects"]){
                    var row=raw as Dict;
                    if(row!=null && row.ContainsKey("image") && (!row.ContainsKey("visible")||!Object.Equals(row["visible"],false))){
                        string name=Path.GetFileNameWithoutExtension(Convert.ToString(row["image"]));
                        if(!String.IsNullOrEmpty(name))models.Add(name.ToLowerInvariant());
                    }
                }
            }catch{models.Clear();}
            var candidates=new List<Entry>();
            foreach(var e in entries){
                string name=e.Name.ToLowerInvariant();
                if(!name.EndsWith(".tex")||name.Contains("_mask_")||name.Contains("materials/util/")||name.Contains("normalmap")||name.Contains("ripple")||name.Contains("flowmap")||!Header(br,e))continue;
                int k=models.IndexOf(Path.GetFileNameWithoutExtension(name));
                e.Order=k<0?Int32.MaxValue:k;
                candidates.Add(e);
            }
            Check(candidates.Count>0);
            long max=candidates.Max(v=>(long)v.Width*v.Height);
            var best=candidates.Where(v=>(long)v.Width*v.Height*3>=max).OrderBy(v=>v.Order).ThenByDescending(v=>(long)v.Width*v.Height).First();
            layers=candidates.Count(v=>(long)v.Width*v.Height*3>=max)>1;
            f.Position=best.Payload;byte[] b=br.ReadBytes(best.Length);Check(b.Length==best.Length);
            if(best.Compressed!=0)b=Unblock(b,best.Compressed);
            if(b.Length>8 && ((b[0]==255&&b[1]==216&&b[2]==255)||(b[0]==137&&b[1]==80&&b[2]==78&&b[3]==71)))return b;
            return ToPng(best,b);
        }
    }
    static int More(byte[] data,ref int p,int value){
        if(value==15){int extra;do{Check(p<data.Length);extra=data[p++];value=checked(value+extra);}while(extra==255);}
        return value;
    }
    static byte[] Unblock(byte[] b,int capacity){
        byte[] raw=new byte[capacity];int i=0,j=0;
        while(i<b.Length){
            int tag=b[i++],n=More(b,ref i,tag>>4);
            Check(n<=b.Length-i&&n<=capacity-j);
            Buffer.BlockCopy(b,i,raw,j,n);i+=n;j+=n;
            if(i==b.Length)break;
            Check(i+1<b.Length);
            int offset=b[i]+(b[i+1]<<8);i+=2;
            int count=checked(4+More(b,ref i,tag&15));
            Check(offset!=0&&offset<=j&&count<=capacity-j);
            for(int a=0;a<count;a++){raw[j]=raw[j-offset];j++;}
        }
        Check(j==capacity);return raw;
    }
    static byte[] ToPng(Entry e,byte[] b){
        int w=e.Width,h=e.Height;
        Check((long)w*h<=45000000);
        byte[] px=new byte[w*h*4];
        if(e.Format==0){
            Check((long)e.FrameW*e.FrameH*4==b.Length);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int p=(y*e.FrameW+x)*4,q=(y*w+x)*4;
                px[q]=b[p+2];px[q+1]=b[p+1];px[q+2]=b[p];px[q+3]=b[p+3];
            }
        }else{
            int stride=e.Format==7?8:16, blocks=(e.FrameW+3)/4;
            Check((long)blocks*((e.FrameH+3)/4)*stride==b.Length);
            int[] colors=new int[12];int[] alpha=new int[8];
            for(int by=0;by<h;by+=4)for(int bx=0;bx<w;bx+=4){
                int p=((by/4)*blocks+bx/4)*stride,c=p+stride-8;
                int a0=BitConverter.ToUInt16(b,c),a1=BitConverter.ToUInt16(b,c+2);
                bool shortPalette=e.Format==7&&a0<=a1;
                for(int k=0;k<3;k++){
                    int shift=k==0?0:k==1?5:11,mask=k==1?63:31;
                    int v0=((a0>>shift)&mask)*255/mask,v1=((a1>>shift)&mask)*255/mask;
                    colors[k]=v0;colors[k+3]=v1;
                    colors[k+6]=shortPalette?(v0+v1)/2:(v0*2+v1)/3;colors[k+9]=shortPalette?0:(v0+2*v1)/3;
                }
                ulong bits=BitConverter.ToUInt64(b,p);
                uint indices=BitConverter.ToUInt32(b,c+4);
                if(e.Format==4){
                    alpha[0]=b[p];alpha[1]=b[p+1];int m=alpha[0]>alpha[1]?7:5;
                    for(int n=1;n<m;n++)alpha[n+1]=((m-n)*alpha[0]+n*alpha[1])/m;
                    if(m==5){alpha[6]=0;alpha[7]=255;}bits>>=16;
                }
                for(int y=0;y<4 && by+y<h;y++)for(int x=0;x<4 && bx+x<w;x++){
                    int u=y*4+x,k=(int)((indices>>(u*2))&3),d=((by+y)*w+bx+x)*4;
                    px[d]=(byte)colors[k*3];px[d+1]=(byte)colors[k*3+1];px[d+2]=(byte)colors[k*3+2];
                    px[d+3]=(byte)(e.Format==4?alpha[(int)((bits>>(u*3))&7)]:e.Format==6?((int)((bits>>(u*4))&15)*17):shortPalette&&k==3?0:255);
                }
            }
        }
        var bmp=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,px,w*4);
        return Pictures.Png(bmp);
    }
}
