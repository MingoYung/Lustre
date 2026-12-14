$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$refs = @('WindowsBase', 'PresentationCore', 'PresentationFramework') |
    ForEach-Object { "/r:$framework\WPF\$_.dll" }
$sources = @('src\Library.cs', 'src\Scene.cs', 'src\WallpaperGlass.cs', 'tests\Offline.cs') |
    ForEach-Object { Join-Path $root $_ }

# Build in a new directory even if the user already has a gallery beside Lustre.exe.
$work = Join-Path $root 'work'
[void][IO.Directory]::CreateDirectory($work)
if ((Get-Item -LiteralPath $work).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'The test output directory must be local to the checkout.'
}
$run = Join-Path $work ('checks-' + [Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $run)
try {
    $exe = Join-Path $run 'Offline.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /target:exe "/out:$exe" @refs /r:System.Xaml.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll @sources
    if ($LASTEXITCODE -ne 0) { throw "Test build failed ($LASTEXITCODE)" }
    & $exe
    if ($LASTEXITCODE -ne 0) { throw "Offline tests failed ($LASTEXITCODE)" }
} finally {
    $target = (Resolve-Path -LiteralPath $run).Path
    if ($target -eq $run -and (Split-Path -Parent $target) -eq $work -and
        -not ((Get-Item -LiteralPath $target).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
