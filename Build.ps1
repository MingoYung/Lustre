param([switch]$OnlyHost,[switch]$OnlyPanel)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
[void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'work'))
$framework="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$compiler="$framework\csc.exe"
& "$PSScriptRoot\src\Icon.ps1"
$flags=@('/nologo','/codepage:65001','/optimize+','/platform:x64','/target:winexe','/warn:4','/win32icon:work\Glass.ico')
if(-not $OnlyPanel){
    & $compiler @flags '/out:Lustre.Host.exe' '/win32manifest:src\Lustre.Host.manifest' /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Folders.cs src\FolderLayer.cs src\WallpaperGlass.cs src\Desktop.cs src\Options.cs src\Taskbar.cs
    if($LASTEXITCODE){throw '文件夹组件编译失败'}
}
if(-not $OnlyHost){
    $libs='WindowsBase','PresentationCore','PresentationFramework'
    $refs=@($libs | ForEach-Object {"/r:$framework\WPF\$_.dll"})
    & $compiler @flags @refs '/out:Lustre.exe' '/resource:src\Panel.xaml,Panel.xaml' '/resource:work\Glass.ico,Lustre.ico' /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll src\Panel.cs src\Desktop.cs src\Options.cs src\ApplyProfile.cs src\Gallery.cs src\Scene.cs src\Library.cs
    if($LASTEXITCODE){throw '面板编译失败'}
}
