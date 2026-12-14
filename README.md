# Lustre

Windows 11 桌面工具，把壁纸库、透明任务栏和资源管理器磨砂放在同一个面板里。

选好画面后，Lustre 将它保存为本地静态图片，交给 Windows 显示。关掉面板和 Wallpaper Engine，壁纸依然保留。只想换壁纸时，无需启动后台组件。

**Windows 11 x64** · **C# / WPF** · [GPL-3.0](LICENSE) · [任务栏组件安装说明](Engine/README.md)

## 从源码运行

需要 Windows 11 x64、.NET Framework 4.8 或更高版本，以及 Windows PowerShell 5.1 或 PowerShell 7。在有写入权限的目录中运行以下命令。

```powershell
git clone https://github.com/MingoYung/Lustre.git
Set-Location .\Lustre
.\Build.ps1
.\Lustre.exe
```

构建脚本调用 .NET Framework 自带的 x64 C# 编译器，生成面板 `Lustre.exe` 和材质组件 `Lustre.Host.exe`。首次使用建议先导入一张本地图片。开启任务栏全透明或磨砂前，请先[安装并校验 ExplorerTAP.dll](Engine/README.md)。

## 两个工作区

| 操作 | 使用方法 |
| --- | --- |
| 添加壁纸 | 在「壁纸库」拖入图片、视频或 Wallpaper Engine 项目文件夹，也可按 `Ctrl+O` 选择文件。 |
| 保存静帧 | 拖动视频进度条选择画面。点「保存到本地」保留副本，点「设为壁纸」切换主屏。 |
| 查找与收藏 | `Ctrl+F` 搜索标题或工坊 ID，`Ctrl+D` 切换收藏，方向键切换图片，空格查看大图。 |
| 调整材质 | 按 `Ctrl+2` 打开「玻璃效果」，调整任务栏样式、文件夹透光度和模糊程度，点「应用效果」。按 `Ctrl+1` 返回图库。 |
| 恢复系统样式 | 任务栏选「系统」，关闭「文件夹磨砂」，按需恢复 Windows 透明效果，再点「应用效果」。后台组件会退出并移除自己的登录启动项。 |

## 可选依赖

- **Wallpaper Engine**。Lustre 从当前用户的 Steam 安装位置查找工坊项目和自建项目。其他库可直接拖入项目文件夹，或将 `LUSTRE_STEAMAPPS` 指向对应的 `steamapps` 目录。部分场景只能读取底图或封面。网页项目仅使用封面。
- **FFmpeg**。视频取帧和 WebP 导入需要 `ffmpeg.exe`。把它和 `ffprobe.exe` 放在同一目录，将该目录加入 `PATH`，或将 `LUSTRE_FFMPEG` 设为 `ffmpeg.exe` 的绝对路径。修改变量后重新打开面板。
- **TranslucentTB 的 ExplorerTAP**。仅任务栏全透明、磨砂模式需要这个组件。仓库保留[上游许可和源码链接](Engine/README.md)，不分发 DLL。无需运行独立的 TranslucentTB 应用。

## 工作方式与限制

- 文件夹磨砂取自主屏静态壁纸。后台线程预先计算模糊图，拖动资源管理器时更新图层位置。效果以主屏为准，跨屏与不同缩放比例下的显示可能有差异。高对比度模式下暂停文件夹磨砂。
- 「开始菜单与系统浮层」使用 Windows 的透明效果开关，也会影响其他支持该设置的应用。实际样式由 Windows 决定。
- 应用任务栏或文件夹效果后，Lustre 在当前用户的登录启动项中注册 `Lustre.Host.exe`。移动目录或删除程序前，请先恢复系统样式。如果壁纸文件也要删除，请先在 Windows 中换一张壁纸。
- 图库、索引和本地副本位于 `wallpapers/`，上次索引备份位于 `latest_backup/`，构建缓存和诊断日志位于 `work/`。个人媒体和运行数据已列入 `.gitignore`。提交问题时，请先检查日志和截图中的路径与图片。

## 开发

`src/Panel.xaml` 与 `src/Panel.cs` 定义面板。`Gallery.cs`、`Library.cs` 和 `Scene.cs` 负责图库与静帧读取。`Folders.cs`、`FolderLayer.cs` 和 `WallpaperGlass.cs` 负责文件夹材质，`Taskbar.cs` 管理原生任务栏。

可分别使用 `.\Build.ps1 -OnlyPanel` 或 `.\Build.ps1 -OnlyHost`。以下命令只检查面板、图标及 XAML 初始化，退出码为 0 表示通过。

```powershell
$check = Start-Process -FilePath .\Lustre.exe -ArgumentList '--check' -Wait -PassThru
$check.ExitCode
```

### 离线回归测试

在仓库根目录运行 `.\tests\Run.ps1`。脚本使用相同的编译器，在 `work/` 下创建独立临时目录，生成测试图片与模拟工坊项目，退出时清理该目录。无需 Steam、Wallpaper Engine、FFmpeg 或 ExplorerTAP。

若 Windows PowerShell 5.1 的默认策略禁止运行本地脚本，请先检查源码。在设备策略允许时，可用 `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\Run.ps1` 仅为本次运行指定策略。构建时将脚本路径换成 `.\Build.ps1` 即可。

测试替换了桌面与后台通信接口，覆盖图库去重、收藏持久化、切换失败回退、索引保护和磨砂图像处理。测试不会切换实际壁纸或操作资源管理器。窗口跟随延迟、遮挡恢复与任务栏外观仍需在真实桌面上验证。

## 许可

Lustre 源码采用 [GNU General Public License v3.0](LICENSE)（`GPL-3.0-only`）。第三方组件归各自的作者所有。仓库不包含壁纸、工坊资源或视频。
