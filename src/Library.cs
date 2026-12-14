using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Threading;
using Microsoft.Win32;
using Dict=System.Collections.Generic.Dictionary<string,object>;

internal static class LocalTools {
    // Ignore relative entries, including the working directory, and network shares.
    static string LocalPath(string value){
        if(String.IsNullOrWhiteSpace(value))return null;
        string path=Environment.ExpandEnvironmentVariables(value.Trim().Trim('"')).Replace('/','\\');
        if(path.Length<3 || !Char.IsLetter(path[0]) || path[1]!=':' || path[2]!='\\')return null;
        try{return Path.GetFullPath(path);}
        catch(ArgumentException){return null;}
        catch(NotSupportedException){return null;}
        catch(IOException){return null;}
    }
    internal static string FFmpeg(){
        string selected=Environment.GetEnvironmentVariable("LUSTRE_FFMPEG");
        if(!String.IsNullOrWhiteSpace(selected))return LocalPath(selected);
        foreach(string entry in (Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)){
            string folder=LocalPath(entry);
            if(folder==null)continue;
            string exe=Path.Combine(folder,"ffmpeg.exe");
            if(File.Exists(exe))return exe;
        }
        return null;
    }
    internal static string SteamApps(){
        string selected=Environment.GetEnvironmentVariable("LUSTRE_STEAMAPPS");
        if(!String.IsNullOrWhiteSpace(selected))return LocalPath(selected);
        try{
            string root=LocalPath(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string);
            return root==null?null:Path.Combine(root,"steamapps");
        }catch(System.Security.SecurityException){return null;}
        catch(UnauthorizedAccessException){return null;}
        catch(IOException){return null;}
    }
}

internal class Picture {
    public string Key,Title,Project,Preview,Kind,Source,Local;
    public bool Star,Rated,Active;
    public bool Saved {get{return Local!=null&&File.Exists(Local);}}
    public bool Workshop {get{return Project!=null;}}
    public string TypeName {get{return Kind=="video"?"视频":Kind=="scene"?"场景":Kind=="web"?"网页":"图片";}}
    public string Small {get{return Saved?Local:Preview;}}
    public bool HasCover {get{return Workshop&&File.Exists(Preview)&&Kind!="web";}}
}
internal class Material {
    public BitmapSource Preview;
    public byte[] Bytes;
    public int W,H;
    public string Label;
    public bool Layers;
    public string SizeText {get{return W+" × "+H;}}
}
internal static class Pictures {
    const int Limit=160*1024*1024;
    static readonly string Ffmpeg=LocalTools.FFmpeg();
    public static bool ImageFile(string path){
        string ext=Path.GetExtension(path).ToLowerInvariant();
        return new[]{".jpg",".jpeg",".png",".bmp",".webp",".tiff",".tif",".gif",".jfif"}.Contains(ext);
    }
    public static bool VideoFile(string path){
        return new[]{".mp4",".webm",".m4v",".mov",".mkv",".avi"}.Contains(Path.GetExtension(path).ToLowerInvariant());
    }
    public static string Digest(byte[] b){
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(b)).Replace("-","").ToLowerInvariant();
    }
    public static BitmapSource Decode(Stream input,int maxWidth){
        var image=new BitmapImage();
        image.BeginInit();
        image.StreamSource=input;
        image.CacheOption=BitmapCacheOption.OnLoad;
        if(maxWidth>0)image.DecodePixelWidth=maxWidth;
        image.EndInit();image.Freeze();return image;
    }
    public static BitmapSource Thumb(string path,int width){
        if(String.IsNullOrEmpty(path)||!File.Exists(path))return null;
        using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            if(stream.Length>Limit)return null;
            var info=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            int w=info.PixelWidth,h=info.PixelHeight;
            if(w<=0||h<=0||w>32768||h>32768||(long)w*h>90000000)return null;
            int size=(int)Math.Max(1,Math.Min(w,Math.Min((double)width,width*1.25*w/h)));
            stream.Position=0;
            return Decode(stream,size);
        }
    }
    public static byte[] Png(BitmapSource bmp){
        using(var outStream=new MemoryStream()){
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));enc.Save(outStream);return outStream.ToArray();
        }
    }
    static string Tool(string binary,string args,int timeout){
        var opts=new ProcessStartInfo(binary,args){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Options.Base,RedirectStandardOutput=true,RedirectStandardError=true};
        using(var process=Process.Start(opts)){
            var stdout=process.StandardOutput.ReadToEndAsync();
            var err=process.StandardError.ReadToEndAsync();
            if(!process.WaitForExit(timeout)){
                try{process.Kill();}catch{}throw new IOException("读取视频超时，请重试或改用封面。");
            }
            if(process.ExitCode!=0)throw new IOException("无法读取这一帧，请选择其他时间或改用封面。");
            return stdout.Result.Trim();
        }
    }
    static byte[] Frame(string path,int percent,out string description){
        if(!File.Exists(Ffmpeg))throw new IOException("找不到 FFmpeg，请配置 LUSTRE_FFMPEG 或使用项目封面。");
        if(!File.Exists(path)||path.IndexOf('"')>=0)throw new FileNotFoundException();
        string src=" -protocol_whitelist file,pipe -i \""+Path.GetFullPath(path)+"\"";
        double duration=0;
        if(percent>0 && VideoFile(path)){
            string p=Path.Combine(Path.GetDirectoryName(Ffmpeg),"ffprobe.exe");
            if(!File.Exists(p))throw new IOException("请将 ffprobe.exe 和 ffmpeg.exe 放在同一目录。");
            double.TryParse(Tool(p,"-v error -show_entries format=duration -of csv=p=0"+src,8000),NumberStyles.Float,CultureInfo.InvariantCulture,out duration);
        }
        double seconds=Math.Max(0,Math.Min(duration-.15,duration*percent/100.0));
        if(Double.IsInfinity(seconds)||Double.IsNaN(seconds)||seconds>86400)seconds=0;
        description=VideoFile(path)?"视频静帧  "+TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"):"静态图片";
        Directory.CreateDirectory(Path.Combine(Options.Base,"work"));
        string temp=Path.Combine(Options.Base,"work","frame-"+Guid.NewGuid().ToString("N")+".png");
        try{
            Tool(Ffmpeg,"-v error -nostdin -threads 2 -ss "+seconds.ToString("0.###",CultureInfo.InvariantCulture)+src+" -map 0:v:0 -an -sn -frames:v 1 -threads 2 -compression_level 2 \""+temp+"\"",22000);
            return ReadFile(temp);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    public static byte[] ReadFile(string path){
        if(String.IsNullOrEmpty(path)||!File.Exists(path))throw new IOException("源文件不可用，请刷新图库或重新下载项目。");
        var info=new FileInfo(path);
        if(info.Length<8||info.Length>Limit)throw new IOException("图片为空或超出单图 160 MB 限制。");
        return File.ReadAllBytes(path);
    }
    internal static Material DecodeBytes(byte[] b,string label,int limit){
        var m=new Material{Bytes=b,Label=label};
        using(var input=new MemoryStream(b,false)){
            BitmapFrame header=BitmapFrame.Create(input,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            m.W=header.PixelWidth;m.H=header.PixelHeight;
            if(m.W<1||m.H<1||m.W>32768||m.H>32768||(long)m.W*m.H>90000000)throw new InvalidDataException("图片尺寸超出支持范围。");
        }
        int w=Math.Max(1,(int)Math.Min(Math.Min(m.W,limit),limit*(double)m.W/m.H));
        using(var input=new MemoryStream(b,false))m.Preview=Decode(input,w);
        if(!(b[0]==255&&b[1]==216) && !(b[0]==137&&b[1]==80&&b[2]==78&&b[3]==71)){
            using(var input=new MemoryStream(b,false))m.Bytes=Png(Decode(input,0));
        }
        return m;
    }
    // variant 0 is the saved copy when available. 1 is the original source. 2 is the project cover.
    public static Material Load(Picture e,int variant,int frame){
        string label;byte[] b;bool layers=false;
        if(variant==0 && e.Saved){
            label="本地原图";b=ReadFile(e.Local);
        }else if(variant==2||e.Kind=="web"){
            label="工坊封面";b=ReadFile(e.Preview);
        }else if(e.Kind=="scene" && File.Exists(e.Source)){
            label="场景底图";b=Scene.Read(e.Source,out layers);
        }else if(e.Kind=="video"){
            b=Frame(e.Source,frame,out label);
        }else if(!String.IsNullOrEmpty(e.Source) && ImageFile(e.Source)){
            label="本地图片";
            if(Path.GetExtension(e.Source).ToLowerInvariant()==".webp")b=Frame(e.Source,0,out label);
            else b=ReadFile(e.Source);
        }else{
            if(!File.Exists(e.Preview))throw new IOException("未找到可用的静态图片。");
            label="工坊封面";b=ReadFile(e.Preview);
        }
        Material m=DecodeBytes(b,label,1512);
        m.Layers=layers;
        return m;
    }
}
internal sealed class ArchiveItem {
    public string Id{get;set;}
    public string File{get;set;}
    public string VideoSource{get;set;}
    public string Title{get;set;}
    public string Kind{get;set;}
    public bool Star{get;set;}
    public bool Rated{get;set;}
    public long SavedAt{get;set;}
}
internal sealed class CatalogState {
    public List<ArchiveItem> Items{get;set;}
    public List<string> Roots{get;set;}
    public bool Reveal{get;set;}
    public CatalogState(){Items=new List<ArchiveItem>();Roots=new List<string>();}
}
internal sealed class Catalog {
    static readonly string Base=Options.Walls;
    static readonly string Store=Path.Combine(Base,"收藏库");
    static readonly string Index=Path.Combine(Base,"library.json");
    static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=4000000,RecursionLimit=90};
    public CatalogState State;
    public List<Picture> Items=new List<Picture>();
    public string Error="";
    public int Skipped;
    public Catalog(){
        State=new CatalogState();
        if(File.Exists(Index)){
            try{
                var s=Json.Deserialize<CatalogState>(File.ReadAllText(Index,Encoding.UTF8));
                if(s==null||s.Items==null||s.Roots==null||s.Items.Any(v=>v==null||String.IsNullOrEmpty(v.Id)))throw new InvalidDataException();
                State=s;
            }catch{Error="图库索引无法读取，请检查 wallpapers 下的 library.json。原文件已保留。";}
        }
    }
    public void Persist(){
        if(Error!="")throw new IOException(Error);
        Directory.CreateDirectory(Base);
        Directory.CreateDirectory(Path.Combine(Options.Base,"latest_backup"));
        string tmp=Index+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            string text=Json.Serialize(State);
            File.WriteAllText(tmp,text,new UTF8Encoding(false));
            Json.Deserialize<CatalogState>(File.ReadAllText(tmp));
            if(File.Exists(Index))File.Replace(tmp,Index,Path.Combine(Options.Base,"latest_backup","library.previous.json"),true);
            else File.Move(tmp,Index);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static string JsonText(Dict doc,string key){
        object val;return doc.TryGetValue(key,out val)&&val is string?((string)val).Trim():"";
    }
    static string Child(string folder,string name){
        if(String.IsNullOrWhiteSpace(name)||name.IndexOfAny(new[]{':','"','\0'})>=0||Path.IsPathRooted(name))return null;
        string[] parts=name.Split('\\','/');
        string dir=Path.GetFullPath(folder).TrimEnd('\\')+"\\",path=dir;
        foreach(var part in parts){
            if(part=="..")return null;
            if(part.Length==0||part==".")continue;
            path=Path.GetFullPath(Path.Combine(path,part));
            if(!path.StartsWith(dir,StringComparison.OrdinalIgnoreCase))return null;
            if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)return null;
        }
        return File.Exists(path)?path:null;
    }
    static string Stable(string path){return Pictures.Digest(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())).Substring(0,24);}
    public static Picture Project(string folder){
        string file=Child(folder,"project.json");if(file==null)return null;
        if(new FileInfo(file).Length>4000000)throw new InvalidDataException();
        Dict doc=Json.Deserialize<Dict>(File.ReadAllText(file,Encoding.UTF8));
        string kind=JsonText(doc,"type").ToLowerInvariant();
        string cover=Child(folder,JsonText(doc,"preview"))??Child(folder,"preview.jpg")??Child(folder,"preview.gif")??Child(folder,"preview.png");
        string actual=Child(folder,JsonText(doc,"file"));
        if(kind=="scene")actual=Child(folder,"scene.pkg");
        else if(kind=="video" && (actual==null||!Pictures.VideoFile(actual)))actual=null;
        else if(kind!="video" && kind!="image"){kind="web";actual=null;}
        if(cover==null && actual==null)return null;
        string id=Path.GetFileName(folder.TrimEnd('\\'));
        long parsed;
        string key=Int64.TryParse(id,out parsed)?"we-"+id:"proj-"+Stable(folder);
        string title=JsonText(doc,"title");if(title=="")title=id;
        string rating=JsonText(doc,"contentrating");
        return new Picture{Key=key,Title=title,Project=folder,Kind=kind,Preview=cover??(kind=="image"?actual:null),Source=actual,Rated=rating!=""&&!String.Equals(rating,"Everyone",StringComparison.OrdinalIgnoreCase)};
    }
    public static string Monitor(){
        var mon=Desktop.Monitors().FirstOrDefault(id=>Desktop.Connected(id)&&Desktop.Primary(id));
        if(mon==null)mon=Desktop.Monitors().FirstOrDefault(Desktop.Connected);
        if(mon==null)throw new InvalidOperationException("没有连接的显示器。");return mon;
    }
    static bool Same(string a,string b){return !String.IsNullOrEmpty(a)&&!String.IsNullOrEmpty(b)&&String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    public void Scan(){
        var list=new Dictionary<string,Picture>(StringComparer.OrdinalIgnoreCase);
        Skipped=0;
        var roots=new List<string>();
        string steam=LocalTools.SteamApps();
        if(steam!=null){
            roots.Add(Path.Combine(steam,@"workshop\content\431960"));
            roots.Add(Path.Combine(steam,@"common\wallpaper_engine\projects\myprojects"));
        }
        roots.AddRange(State.Roots);
        var dirs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string parent in roots)try{
            if(String.IsNullOrEmpty(parent)||parent.StartsWith(@"\\")||!Directory.Exists(parent))continue;
            if(File.Exists(Path.Combine(parent,"project.json")))dirs.Add(parent);
            else foreach(string dir in Directory.EnumerateDirectories(parent).Take(5000))if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)dirs.Add(dir);
        }catch{Skipped++;}
        foreach(string dir in dirs)try{Picture item=Project(dir);if(item!=null)list[item.Key]=item;}catch{Skipped++;}
        foreach(var m in State.Items){
            Picture v;
            string file=String.IsNullOrEmpty(m.File)?null:Child(Store,m.File);
            if(!list.TryGetValue(m.Id,out v)){
                if(file==null)continue;
                var video=m.VideoSource;
                bool present=!String.IsNullOrWhiteSpace(video)&&video.Length>3&&video[1]==':'&&video[2]=='\\'&&Pictures.VideoFile(video)&&File.Exists(video);
                list[m.Id]=v=new Picture{Key=m.Id,Title=m.Title??"本地壁纸",Kind=present?"video":"image",Source=present?video:null,Rated=m.Rated};
            }
            v.Star=m.Star;
            if(file!=null)v.Local=file;
        }
        if(Directory.Exists(Base))foreach(var f in Directory.EnumerateFiles(Base).Where(Pictures.ImageFile)){
            string id="drop-"+Stable(f);
            list[id]=new Picture{Key=id,Kind="image",Title=Path.GetFileNameWithoutExtension(f),Local=f,Star=State.Items.Any(x=>x.Id==id&&x.Star)};
        }
        string current=Desktop.Current(Monitor());
        if(!String.IsNullOrEmpty(current)&&File.Exists(current) && !list.Values.Any(v=>Same(v.Local,current))){
            string id="now-"+Stable(current);
            list[id]=new Picture{Key=id,Kind="image",Title=Path.GetFileNameWithoutExtension(current),Local=current,Star=State.Items.Any(x=>x.Id==id&&x.Star)};
        }
        foreach(var v in list.Values)v.Active=Same(v.Local,current);
        var recent=State.Items.GroupBy(i=>i.Id).ToDictionary(g=>g.Key,g=>g.First().SavedAt);
        Items=list.Values.OrderByDescending(p=>p.Active).ThenByDescending(p=>p.Saved).ThenByDescending(p=>recent.ContainsKey(p.Key)?recent[p.Key]:0).ThenBy(p=>p.Rated)
            .ThenBy(p=>p.Kind=="scene"?0:p.Kind=="image"?1:p.Kind=="video"?2:3).ThenBy(p=>p.Key).ToList();
    }
    ArchiveItem Memo(Picture item){
        var memo=State.Items.FirstOrDefault(m=>m.Id==item.Key);
        if(memo==null){memo=new ArchiveItem{Id=item.Key,Kind=item.Kind,Title=item.Title,Rated=item.Rated,Star=item.Star};State.Items.Add(memo);}
        return memo;
    }
    public void Favorite(Picture item){
        var m=Memo(item);m.Star=!item.Star;
        try{Persist();item.Star=m.Star;}catch{m.Star=item.Star;throw;}
    }
    public bool InStore(Picture item){return item.Saved&&Same(Path.GetDirectoryName(item.Local),Store);}
    public void Remove(Picture item){
        if(!InStore(item)||item.Active||Desktop.Monitors().Any(id=>Same(Desktop.Current(id),item.Local)))throw new InvalidOperationException("正在使用的壁纸不能移出，请先切换。");
        var m=Memo(item);
        string prior=m.File;m.File=null;long saved=m.SavedAt;m.SavedAt=0;
        try{Persist();}catch{m.File=prior;m.SavedAt=saved;throw;}
        if(!State.Items.Any(v=>Same(v.File,prior))){
            string removed=Path.Combine(Base,"已移除");Directory.CreateDirectory(removed);
            string archive=Path.Combine(removed,prior);
            if(!File.Exists(archive))File.Move(item.Local,archive);
        }
        item.Local=null;Scan();
    }
    public void Save(Picture item,Material m){
        if(Error!="")throw new IOException(Error);
        if(m==null||m.Bytes==null||m.Bytes.Length==0)throw new IOException("请等待预览加载。");
        string hash=Pictures.Digest(m.Bytes);
        string leaf=hash+(m.Bytes[0]==255?".jpg":".png");
        Directory.CreateDirectory(Store);
        string path=Path.Combine(Store,leaf);
        if(!File.Exists(path)){
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllBytes(tmp,m.Bytes);
                if(new FileInfo(tmp).Length!=m.Bytes.Length)throw new IOException("无法保存完整图片。");
                File.Move(tmp,path);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }else if(Pictures.Digest(Pictures.ReadFile(path))!=hash)throw new IOException("本地副本已修改，未覆盖。");
        var r=Memo(item);string old=r.File;long date=r.SavedAt;
        if(!item.Workshop&&item.Kind=="video"&&File.Exists(item.Source))r.VideoSource=item.Source;
        r.File=leaf;r.SavedAt=DateTime.UtcNow.Ticks;
        try{Persist();}catch{r.File=old;r.SavedAt=date;throw;}
        item.Local=path;
    }
    public void Apply(Picture p,Material m,int variant){
        string id=Monitor(),old=Desktop.Current(id);
        string prior=p.Local;
        if(!p.Saved || variant!=0)Save(p,m);
        try{
            Desktop.Apply(p.Local,id);
            if(!Same(Desktop.Current(id),p.Local))throw new IOException("Windows 未确认壁纸切换。");
        }catch{if(File.Exists(old))Desktop.Apply(old,id);if(Same(prior,old))Scan();throw;}
        foreach(var item in Items)item.Active=Same(item.Local,p.Local);
        Options.RefreshHost();
    }
    public string Import(string input){
        string path=Path.GetFullPath(input).TrimEnd('\\');
        if(path.StartsWith(@"\\"))throw new IOException("请选择本机文件。");
        if(Directory.Exists(path)||String.Equals(Path.GetFileName(path),"project.json",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(path).ToLowerInvariant()==".pkg"){
            string dir=Directory.Exists(path)?path:Path.GetDirectoryName(path);
            Picture proj=Project(dir);
            if(proj==null && !Directory.EnumerateDirectories(dir).Any(d=>File.Exists(Path.Combine(d,"project.json"))))
                throw new IOException("此文件夹没有 Wallpaper Engine 项目。");
            if(!State.Roots.Any(d=>Same(d,dir))&&!Items.Any(i=>Same(i.Project,dir))){State.Roots.Add(dir);Persist();}
            return proj==null?"":proj.Key;
        }
        if(!File.Exists(path)||(!Pictures.ImageFile(path)&&!Pictures.VideoFile(path)))throw new IOException("请选择图片、视频或工坊项目。");
        var photo=new Picture{Source=path,Kind=Pictures.VideoFile(path)?"video":"image",Title=Path.GetFileNameWithoutExtension(path)};
        Material m=Pictures.Load(photo,1,10);
        string h=Pictures.Digest(m.Bytes);
        var other=State.Items.FirstOrDefault(v=>v.File!=null&&v.File.StartsWith(h,StringComparison.OrdinalIgnoreCase)&&File.Exists(Path.Combine(Store,v.File)));
        if(other!=null)return other.Id;
        photo.Key="local-"+h;
        Save(photo,m);
        return photo.Key;
    }
}
