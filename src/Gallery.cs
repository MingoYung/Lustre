using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Effects;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Shape=System.Windows.Shapes.Path;
using WPath=System.IO.Path;

partial class Panel {
    Catalog library;
    Picture current;
    Material material;
    readonly List<Picture> visible=new List<Picture>();
    readonly Dictionary<Picture,Button> buttons=new Dictionary<Picture,Button>();
    readonly Dictionary<string,BitmapSource> thumbs=new Dictionary<string,BitmapSource>();
    readonly List<Tuple<Picture,Image>> requests=new List<Tuple<Picture,Image>>();
    bool reading,requested;
    readonly SemaphoreSlim decode=new SemaphoreSlim(1);
    int pageCount=64,filter,variant,version,tilesVersion,scanVersion;
    bool building,showCurrent,scanning;
    readonly DispatcherTimer scrub=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(320)};
    readonly DispatcherTimer query=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(140)};
    readonly DispatcherTimer choose=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(85)};
    readonly DispatcherTimer release=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(310)};
    const string Heart="M12,21 C10,19 2,14 2,8.7 A5.4,5.4 0 0 1 12,6 A5.4,5.4 0 0 1 22,8.7 C22,14 14,19 12,21 Z";
    void GalleryEvents(){
        var scroll=UI<ScrollViewer>("GridScroll");
        scroll.ScrollChanged+=delegate{QueueThumbnails();};
        scroll.IsVisibleChanged+=delegate{if(scroll.IsVisible)QueueThumbnails();};
        Click("Import",Browse);Click("Refresh",()=>Rescan(current==null?null:current.Key));
        Click("Current",()=>{if(library!=null){var active=library.Items.FirstOrDefault(v=>v.Active);ResetView(active==null?null:active.Key);}});Click("ResetFilter",()=>ResetView(null));
        release.Tick+=delegate{
            release.Stop();Img("Prior").Source=null;
            if(GC.GetTotalMemory(false)>48L*1024*1024)GC.Collect(2,GCCollectionMode.Forced,false);
        };
        Click("Use",()=>Execute(true));Click("Keep",()=>Execute(false));Click("Favorite",Star);Click("More",Menu);
        Click("ClearSearch",()=>{UI<TextBox>("Search").Clear();UI<TextBox>("Search").Focus();});
        Click("Prev",()=>Step(-1));Click("Next",()=>Step(1));Click("BigPrev",()=>Step(-1));Click("BigNext",()=>Step(1));
        Click("Zoom",()=>Zoom(true));Click("CloseZoom",()=>Zoom(false));
        Click("Variant",()=>{if(current!=null)Select(current,variant==2?(current.Saved?0:1):2,true);});
        Click("RevealHere",()=>{showCurrent=true;Select(current,variant,true);});
        Click("Privacy",()=>{
            if(library==null)return;
            library.State.Reveal=!library.State.Reveal;
            try{library.Persist();}catch{library.State.Reveal=!library.State.Reveal;throw;}
            showCurrent=false;Rebuild(null,false);Select(current,variant,true);
        });
        Click("LoadMore",()=>{pageCount+=64;BuildTiles();});
        E("Screen").MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){
            if(e.ClickCount==2&&!glass&&material!=null)Zoom(true);
        };
        E("Big").MouseLeftButtonDown+=delegate(object s,MouseButtonEventArgs e){if(e.ClickCount==2)Zoom(false);};
        for(int i=0;i<4;i++){
            int pos=i;
            UI<RadioButton>("Filter"+i).Checked+=delegate{
                filter=pos;if(!building){pageCount=64;Rebuild(null,true);}
            };
        }
        var search=UI<TextBox>("Search");
        search.GotKeyboardFocus+=delegate{UI<Border>("SearchBox").BorderBrush=Ink("#A0CFFF");};
        search.LostKeyboardFocus+=delegate{UI<Border>("SearchBox").BorderBrush=Ink("#1DFFFFFF");};
        search.TextChanged+=delegate{
            Show("Hint",search.Text.Length==0);Show("ClearSearch",search.Text.Length!=0);
            query.Stop();if(!building)query.Start();
        };
        query.Tick+=delegate{query.Stop();if(!busy){pageCount=64;Rebuild(null,true);}};
        search.KeyDown+=delegate(object s,KeyEventArgs ev){if(ev.Key==Key.Enter){query.Stop();Rebuild(null,true);if(current!=null&&buttons.ContainsKey(current))buttons[current].Focus();ev.Handled=true;}};
        scrub.Tick+=delegate{scrub.Stop();if(!busy&&current!=null&&current.Kind=="video")Select(current,1,true);};
        UI<Slider>("VideoFrame").ValueChanged+=delegate{
            T("FrameNum").Text=Value("VideoFrame")+"%";
            if(building||current==null||current.Kind!="video")return;
            version++;choose.Stop();scrub.Stop();scrub.Start();material=null;variant=1;Commands();
        };
        choose.Tick+=delegate{choose.Stop();LoadSelection();};
        w.PreviewDragOver+=delegate(object s,DragEventArgs e){
            bool yes=!busy&&e.Data.GetDataPresent(DataFormats.FileDrop);
            Show("DropHint",yes);e.Effects=yes?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
        };
        w.DragLeave+=delegate{Show("DropHint",false);};
        w.Drop+=delegate(object s,DragEventArgs e){
            Show("DropHint",false);
            if(e.Data.GetDataPresent(DataFormats.FileDrop))Import((string[])e.Data.GetData(DataFormats.FileDrop));
            e.Handled=true;
        };
    }
    void Zoom(bool active){
        if(active&&(material==null||glass||!CanShow()))return;
        zoom=active;Show("Big",active);E("Work").IsHitTestVisible=!active;
        E("Work").IsEnabled=!active&&!busy;
        Img("ZoomPhoto").Source=active?material.Preview:null;
        if(active){T("BigCaption").Text=current.Title;Fade(E("Big"),0.35,1,200);B("CloseZoom").Focus();}
    }
    void Browse(){
        if(busy||scanning)return;
        var dialog=new OpenFileDialog{Title="导入壁纸 · 可多选，也可直接拖入文件夹",Multiselect=true,CheckFileExists=true,
          Filter="图片、视频及工坊项目|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.jfif;*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.avi;project.json;scene.pkg|图片|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif;*.webp|Wallpaper Engine 项目|project.json;scene.pkg|视频|*.mp4;*.webm;*.mov;*.m4v;*.mkv;*.avi"};
        if(dialog.ShowDialog(w)==true)Import(dialog.FileNames);
    }
    async void Import(string[] paths){
        if(busy||scanning||library==null||paths==null||paths.Length==0)return;
        Zoom(false);Page(false);Lock(true);
        string first=null,problem=null;int added=0;
        try{
            var inputs=new List<string>();
            foreach(var p in paths){
                if(Directory.Exists(p)&&!File.Exists(WPath.Combine(p,"project.json"))){
                    var pics=Directory.EnumerateFiles(p).Where(v=>Pictures.ImageFile(v)||Pictures.VideoFile(v)).Take(501).ToArray();
                    if(pics.Length>500)throw new IOException("请选择最多 500 个图片或视频文件。");
                    if(pics.Length>0){inputs.AddRange(pics);continue;}
                }
                inputs.Add(p);
            }
            for(int i=0;i<inputs.Count;i++){
                string file=inputs[i];Msg("正在导入  "+(i+1)+" / "+inputs.Count);
                try{string key=await Task.Run(()=>library.Import(file));if(first==null)first=key;added++;}
                catch(Exception ex){problem=ex.Message;}
            }
            if(added>0){
                await Task.Run(()=>library.Scan());thumbs.Clear();ResetView(first);
                Msg("已处理 "+added+" 项，相同图片只保留一份。"+(problem==null?"":" 部分文件未导入。"+problem),problem!=null);
            }else Msg(problem??"未找到可导入的项目。",true);
        }catch(Exception ex){Msg(ex.Message,true);}
        finally{Lock(false);}
    }
    async void Rescan(string key){
        if(busy||scanning)return;
        scanning=true;int req=++scanVersion;Lock(true);
        B("Refresh").IsEnabled=false;Msg("正在读取本机壁纸…");
        try{
            var next=await Task.Run(()=>{var c=new Catalog();c.Scan();return c;});
            if(closed||req!=scanVersion)return;
            library=next;thumbs.Clear();pageCount=64;
            Rebuild(key,true);
            if(library.Error.Length!=0)Msg(library.Error,true);
        }catch(Exception ex){Msg("读取失败，请刷新重试。"+ex.Message,true);}
        finally{scanning=false;B("Refresh").IsEnabled=true;Lock(false);}
    }
    void ResetView(string key){
        query.Stop();building=true;
        UI<TextBox>("Search").Clear();UI<RadioButton>("Filter0").IsChecked=true;filter=0;
        building=false;pageCount=64;Rebuild(key,true);
    }
    void Rebuild(string key,bool pick){
        if(library==null)return;
        string text=UI<TextBox>("Search").Text.Trim();
        visible.Clear();
        foreach(Picture e in library.Items){
            if((filter==1&&!e.Star)||(filter==2&&!e.Saved)||(filter==3&&!e.Workshop))continue;
            if(text!=""&&(e.Title+" "+e.Key+" "+e.TypeName).IndexOf(text,StringComparison.OrdinalIgnoreCase)<0)continue;
            visible.Add(e);
        }
        Show("Empty",visible.Count==0);
        T("EmptyText").Text=text!=""?"没有找到匹配的壁纸":filter==1?"还没有收藏":filter==2?"还没有本地副本":"没有找到项目";
        T("EmptyHint").Text=text!=""?"换个关键词或工坊 ID 试试":filter==1?"点击壁纸名称旁的爱心加入收藏":"可拖入图片或 Wallpaper Engine 项目文件夹";
        T("Total").Text=visible.Count+" 张壁纸";
        T("Total").ToolTip="本机工坊及项目共 "+library.Items.Count(p=>p.Workshop)+" 项"+(library.Skipped>0?"，跳过 "+library.Skipped+" 个无法读取的目录":"");
        E("Privacy").ToolTip=library.State.Reveal?"模糊有内容分级的缩略图":"显示有内容分级的缩略图";
        B("Privacy").Foreground=Ink(library.State.Reveal?"#B9D9FF":"#A7B3C6");
        UI<Shape>("PrivacyGlyph").Data=Geometry.Parse(library.State.Reveal?"M2,12 Q12,-2 22,12 Q12,26 2,12 Z M15,12 A3,3 0 1 0 9,12 A3,3 0 1 0 15,12":"M3,3 L21,21 M3,9 Q1,12 2,13 Q8,20 14,18 M8,6 Q16,3 22,12 L20,15 M10,10 Q8,14 14,14");
        if(pick){
            var next=visible.FirstOrDefault(p=>p.Key==key)??visible.FirstOrDefault();
            if(next!=null){pageCount=Math.Max(pageCount,visible.IndexOf(next)+1);Select(next,next.Saved?0:1,true);}
            else if(current==null||!library.Items.Contains(current)){
                choose.Stop();scrub.Stop();version++;current=null;material=null;SetPicture(null,false);
                T("PhotoTitle").Text="暂无壁纸";T("Meta").Text="";Show("Masked",false);Show("VideoStrip",false);
                Show("Loading",false);UI<ProgressBar>("Progress").IsIndeterminate=false;
                Notice("拖入图片或项目文件夹开始使用。");Commands();
            }
            UI<ScrollViewer>("GridScroll").ScrollToTop();
        }
        BuildTiles();TitleState();
        if(key!=null&&current!=null&&buttons.ContainsKey(current))w.Dispatcher.InvokeAsync(()=>{Button item;if(current!=null&&buttons.TryGetValue(current,out item))item.BringIntoView();},DispatcherPriority.Loaded);
    }
    static Border Symbol(string code,bool right){
        return new Border{Background=Ink("#D21B2532"),CornerRadius=new CornerRadius(6),Padding=new Thickness(6,4,6,4),Margin=new Thickness(7),HorizontalAlignment=right?HorizontalAlignment.Right:HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Child=new TextBlock{Text=code,FontFamily=new FontFamily("Segoe Fluent Icons"),FontSize=12,Foreground=Ink(right?"#FFBDCD":"#BDE2FF")}};
    }
    bool Private(Picture p){return p.Rated&&!library.State.Reveal&&!p.Active;}
    void BuildTiles(){
        ++tilesVersion;requests.Clear();
        var panel=UI<WrapPanel>("Tiles");panel.Children.Clear();buttons.Clear();
        Show("LoadMore",visible.Count>pageCount);
        foreach(var p in visible.Take(pageCount)){
            var preview=new Image{Stretch=Stretch.UniformToFill,RenderTransformOrigin=new Point(.5,.5),RenderTransform=new ScaleTransform(1,1)};
            var block=new Grid{Background=Ink("#273040"),ClipToBounds=true};
            block.Children.Add(preview);
            var shade=new Border{Background=new LinearGradientBrush(Colors.Transparent,Color.FromArgb(230,7,11,18),90),Opacity=0,Height=42,VerticalAlignment=VerticalAlignment.Bottom,
             Child=new TextBlock{Text=p.Title,FontSize=12,VerticalAlignment=VerticalAlignment.Bottom,TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(10,0,10,8),Foreground=Brushes.White}};
            if(p.Rated&&!library.State.Reveal){
                block.Children.Add(new Border{Background=Ink("#4D182033"),Child=new TextBlock{Text="\uED1A",FontSize=17,FontFamily=new FontFamily("Segoe Fluent Icons"),Foreground=Ink("#DBEAFB"),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}});
            }
            block.Children.Add(shade);
            if(p.Active)block.Children.Add(Symbol("\uE7F4",false));
            else if(p.Saved)block.Children.Add(Symbol("\uE74E",false));
            else if(p.Kind=="video")block.Children.Add(Symbol("\uE768",false));
            if(p.Star)block.Children.Add(Symbol("\uEB52",true));
            block.SizeChanged+=delegate{block.Clip=new RectangleGeometry(new Rect(0,0,block.ActualWidth,block.ActualHeight),9,9);};
            var button=new Button{Content=block,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Padding=new Thickness(3),Margin=new Thickness(2),Cursor=Cursors.Hand,ToolTip=p.Title+"  ·  "+p.TypeName,Tag=p,Style=(Style)w.FindResource("Tile")};
            AutomationProperties.SetName(button,p.Title);
            AutomationProperties.SetAutomationId(button,"Item_"+p.Key);
            Action<bool> hover=active=>{
                var sc=(ScaleTransform)preview.RenderTransform;
                Ease(sc,ScaleTransform.ScaleXProperty,active?1.055:1,280);Ease(sc,ScaleTransform.ScaleYProperty,active?1.055:1,280);
                Fade(shade,shade.Opacity,active?1:0,155);
            };
            button.MouseEnter+=delegate{hover(true);};button.MouseLeave+=delegate{hover(false);};
            button.GotKeyboardFocus+=delegate{hover(true);};button.LostKeyboardFocus+=delegate{hover(false);};
            button.Click+=delegate{if(!busy)Select(p,p.Saved?0:1,false);};
            button.MouseDoubleClick+=delegate{if(current==p)Zoom(true);};
            panel.Children.Add(button);buttons[p]=button;
            requests.Add(Tuple.Create(p,preview));
        }
        SizeTiles();Highlight();QueueThumbnails();
    }
    void QueueThumbnails(){
        if(requested||closed||requests.Count==0)return;
        requested=true;
        if(!reading)w.Dispatcher.InvokeAsync(ReadThumbnails,DispatcherPriority.Background);
    }
    async void ReadThumbnails(){
        if(reading||closed)return;
        requested=false;reading=true;
        int batch=tilesVersion;
        var view=UI<ScrollViewer>("GridScroll");
        var wrap=UI<WrapPanel>("Tiles");
        try{
        if(!view.IsVisible||view.ViewportHeight<=0||wrap.ItemHeight<1||Double.IsNaN(wrap.ItemHeight))return;
        int cols=Math.Max(1,(int)Math.Floor(wrap.ActualWidth/wrap.ItemWidth));
        int first=Math.Max(0,(int)(view.VerticalOffset/wrap.ItemHeight)-1)*cols;
        int last=Math.Min(requests.Count,((int)Math.Ceiling((view.VerticalOffset+view.ViewportHeight)/wrap.ItemHeight)+1)*cols);
        for(int i=first;i<last;i++){
            if(closed||batch!=tilesVersion||!view.IsVisible)return;
            var task=requests[i];
            if(task.Item2.Source!=null)continue;
            Picture p=task.Item1;string path=p.Small;
            if(path==null)continue;
            bool blurred=p.Rated&&!library.State.Reveal;
            string cache=path+(blurred?"-concealed":"-full");
            BitmapSource source;
            if(!thumbs.TryGetValue(cache,out source)){
                try{
                    source=await Task.Run(()=>Pictures.Thumb(path,blurred?8:320));
                    if(closed||batch!=tilesVersion)return;
                    if(thumbs.Count>96)thumbs.Clear();
                    if(source!=null)thumbs[cache]=source;
                }catch{continue;}
            }
            task.Item2.Source=source;
            RenderOptions.SetBitmapScalingMode(task.Item2,BitmapScalingMode.HighQuality);
        }
        }finally{
            reading=false;
            if(requested&&!closed){requested=false;QueueThumbnails();}
        }
    }
    void Highlight(){
        foreach(var pair in buttons){
            pair.Value.BorderBrush=pair.Key==current?Ink("#BCDDFF"):Brushes.Transparent;
            pair.Value.Background=pair.Key==current?Ink("#192E43"):Brushes.Transparent;
        }
    }
    void SizeTiles(){
        var wrap=UI<WrapPanel>("Tiles");if(wrap==null)return;
        double space=E("TileArea").ActualWidth-5;
        int columns=space>600?4:space>450?3:2;
        double width=Math.Floor(space/columns);
        if(width<50)return;
        wrap.ItemWidth=width;wrap.ItemHeight=Math.Round((width-12)*9/16)+12;
        QueueThumbnails();
    }
    void Step(int by){
        if(busy||visible.Count==0)return;
        int i=(visible.IndexOf(current)+by+visible.Count)%visible.Count;
        var next=visible[i];
        if(i>=pageCount){pageCount=i+30;BuildTiles();}
        Select(next,next.Saved?0:1,false);
        if(buttons.ContainsKey(next))buttons[next].BringIntoView();
    }
    void TitleState(){
        int i=visible.IndexOf(current);
        T("Position").Text=i<0?"—  /  "+visible.Count:(i+1).ToString("00")+"  /  "+visible.Count.ToString("00");
        B("Next").IsEnabled=B("Prev").IsEnabled=visible.Count>1;
        if(current==null)return;
        bool active=current.Active&&variant==0;
        T("StageTitle").Text=glass?"玻璃效果预览":active?"当前桌面":current.Workshop?"Wallpaper Engine":"本地壁纸";
        UI<System.Windows.Shapes.Ellipse>("StateDot").Fill=Ink(active?"#88E3C0":"#A6CCFF");
        T("PhotoTitle").Text=current.Title;T("PhotoTitle").ToolTip=current.Title;
        T("BigCaption").Text=current.Title;
        var fav=UI<Shape>("FavoriteGlyph");
        fav.Fill=current.Star?Ink("#FFB5CC"):Brushes.Transparent;B("Favorite").Foreground=Ink(current.Star?"#FFB5CC":"#D7E2F3");
        B("Favorite").ToolTip=current.Star?"取消收藏  Ctrl+D":"加入收藏  Ctrl+D";
        if(glass)Msg("左侧模拟材质效果。实际外观以 Windows 显示为准。");
        else if(material!=null)Describe();
        Commands();
    }
    bool CanShow(){return current!=null&&(!Private(current)||showCurrent);}
    void Commands(){
        bool enabled=current!=null&&material!=null&&CanShow()&&visible.Contains(current);
        bool active=current!=null&&current.Active&&variant==0;
        bool savedHere=current!=null&&current.Saved&&variant==0;
        B("Use").IsEnabled=enabled&&!active;
        T("UseIconLabel").Text=active?"正在使用":"设为壁纸";
        T("SaveIconLabel").Text=savedHere?"已保存":"保存到本地";
        B("Keep").ToolTip=savedHere?"打开本地图片所在文件夹":"仅保存，不切换桌面";
        B("Keep").IsEnabled=enabled;
        AutomationProperties.SetName(B("Keep"),savedHere?"打开本地文件夹":"保存到本地");
        B("Favorite").IsEnabled=current!=null;B("More").IsEnabled=current!=null;
        Show("ZoomFrame",enabled&&!glass);
        Show("Variant",current!=null&&current.HasCover && CanShow());
        B("Variant").Content=variant==2?(current!=null&&current.Saved?"返回原图":"返回源文件"):"工坊封面";
    }
    void Notice(string text){T("NoticeText").Text=text;Show("Notice",true);}
    void Select(Picture next,int nextVariant,bool force){
        if(next==null)return;
        if(!force&&next==current&&variant==nextVariant&&material!=null)return;
        choose.Stop();scrub.Stop();version++;
        if(next!=current){showCurrent=false;building=true;UI<Slider>("VideoFrame").Value=10;building=false;}
        current=next;variant=nextVariant;material=null;
        bool permitted=CanShow();
        Show("Masked",!permitted);Show("Notice",false);Show("VideoStrip",!glass&&permitted&&current.Kind=="video"&&variant!=2);
        Show("Loading",false);UI<ProgressBar>("Progress").IsIndeterminate=false;
        T("FrameNum").Text=Value("VideoFrame")+"%";
        T("Meta").Text=current.TypeName+"    ·    "+(permitted?"正在读取…":"内容分级预览已模糊");
        Highlight();Msg("");TitleState();
        if(!permitted){
            Zoom(false);Img("Prior").Source=null;
            try{SetPicture(Pictures.Thumb(next.Small,8),false);}catch{SetPicture(null,false);}
            Msg("可单独查看，或使用图库右上角的眼睛按钮切换预览。");
            return;
        }
        if(zoom)Img("ZoomPhoto").Source=null;
        if(Img("Photo").Source==null||next.Kind=="video"){
            Show("Loading",true);UI<ProgressBar>("Progress").IsIndeterminate=Motion;
        }
        choose.Start();
    }
    void SetPicture(BitmapSource image,bool animate){
        var photo=Img("Photo");var old=Img("Prior");
        release.Stop();old.Source=animate&&Motion?photo.Source:null;
        if(old.Source!=null||image!=null)release.Start();
        photo.Source=image;Img("Backdrop").Source=image;
        if(image!=null){
            double ratio=Math.Min(1,14.0/image.PixelWidth);
            var tiny=new TransformedBitmap(image,new ScaleTransform(ratio,ratio));tiny.Freeze();Img("Ambient").Source=tiny;
        }else Img("Ambient").Source=null;
        Fade(old,animate?1:0,0,265);
        if(zoom)Img("ZoomPhoto").Source=image;
    }
    async void LoadSelection(){
        if(current==null||!CanShow())return;
        int id=version,mode=variant,frame=Value("VideoFrame");
        Picture pick=current;
        await decode.WaitAsync();
        try{
            if(closed||id!=version)return;
            var m=await Task.Run(()=>Pictures.Load(pick,mode,frame));
            if(closed||id!=version)return;
            material=m;SetPicture(m.Preview,true);Describe();Commands();
        }catch(Exception ex){
            if(closed||id!=version)return;
            material=null;Zoom(false);SetPicture(null,false);Commands();
            T("Meta").Text=pick.TypeName+"    ·    无法读取";
            Notice(pick.HasCover&&variant!=2?"无法读取原图，可试试下方的工坊封面。":"无法读取此图片，请刷新图库或重新导入。");Msg(ex.Message,true);
        }finally{
            decode.Release();
            if(id==version&&!closed){Show("Loading",false);UI<ProgressBar>("Progress").IsIndeterminate=false;}
        }
    }
    void Describe(){
        if(material==null||current==null)return;
        T("Meta").Text=material.SizeText+"     ·     "+material.Label+"     ·     "+(material.Bytes.Length/1048576.0).ToString("0.##")+" MB";
        if(glass)return;
        if(library.Error!=""){Msg(library.Error,true);return;}
        Msg(material.Layers?"此场景含多个图层。将保存当前底图，也可切换到工坊封面。":
            variant==2||current.Kind=="web"?"当前为静态封面，不会运行网页或脚本。":
            current.Active&&variant==0?"Windows 静态壁纸，关闭 Lustre 后继续显示。":
            current.Saved&&variant==0?"已保存在本地，可直接切换。":
            current.Kind=="video"?"拖动滑块选择画面，只保存单张静帧。":"设为壁纸时会自动保存一份本地副本。");
    }
    void Star(){
        if(current==null||busy)return;
        try{
            library.Favorite(current);bool starred=current.Star;
            if(filter==1&&!starred)Rebuild(null,true);else{TitleState();BuildTiles();}
            Msg(starred?"已加入收藏。":"已取消收藏。");
        }catch(Exception ex){Msg(ex.Message,true);}
    }
    void OpenFolder(string dir){
        if(!Directory.Exists(dir))throw new IOException("目录已移动，请刷新图库。");
        Process.Start("explorer.exe","\""+dir+"\"");
    }
    async void Execute(bool use){
        if(current==null||material==null||busy||!CanShow()||scanning||!visible.Contains(current))return;
        Picture p=current;Material img=material;int source=variant;
        if(!use&&p.Saved&&source==0){OpenFolder(WPath.GetDirectoryName(p.Local));return;}
        if(use&&p.Active&&variant==0)return;
        if(!use&&p.Active&&variant!=0){Msg("请直接设为壁纸，或先切换到另一张再保存。");return;}
        Zoom(false);Lock(true);Msg(use?"正在切换壁纸…":"正在保存原图…");
        try{
            await Task.Run(()=>{if(use)library.Apply(p,img,source);else library.Save(p,img);});
            variant=0;showCurrent=true;
            if(p.Kind=="video")Show("VideoStrip",!glass);
            Rebuild(null,false);TitleState();
            Msg(use?"已设为主屏壁纸。关闭面板后仍会显示。":"已保存到本地，桌面未更改。");
        }catch(Exception ex){Msg(ex.Message,true);}
        finally{Lock(false);}
    }
    void Menu(){
        if(current==null)return;
        var menu=new ContextMenu{PlacementTarget=B("More"),Placement=PlacementMode.Bottom,Background=Ink("#232A36"),Foreground=Ink("#EEF3FA"),BorderBrush=Ink("#394251"),Padding=new Thickness(5)};
        Action<string,Action> entry=(text,action)=>{
            var item=new MenuItem{Header=text,Padding=new Thickness(10,7,12,7),Foreground=Ink("#EEF3FA")};
            item.Click+=delegate{try{action();}catch(Exception ex){Msg(ex.Message,true);}};
            menu.Items.Add(item);
        };
        entry("大图预览",()=>Zoom(true));
        if(current.Saved)entry("打开本地文件夹",()=>OpenFolder(WPath.GetDirectoryName(current.Local)));
        if(current.Workshop){
            entry("打开工坊项目位置",()=>OpenFolder(current.Project));
            if(current.Saved)entry("重新读取工坊源文件",()=>Select(current,1,true));
        }
        if(library.InStore(current)&&!current.Active)entry("移出本地图库",()=>{
            library.Remove(current);Rebuild(null,true);Msg("已移出本地图库，保留工坊源文件。");
        });
        menu.IsOpen=true;
    }
}
