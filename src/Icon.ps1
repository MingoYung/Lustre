# Lustre monogram drawn as three overlapping, folded glass ribbons.
Add-Type -AssemblyName System.Drawing
$images=[Collections.Generic.List[byte[]]]::new()
$sizes=@(16,24,32,48,64,128,256)
foreach($n in $sizes) {
    $b=[Drawing.Bitmap]::new($n,$n)
    $g=[Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform([single]($n/64),[single]($n/64))

    $pieces=@(
        @('M 8 50 C 16 35 10 17 26 8 C 31 5 39 4 47 5 C 30 13 41 39 15 53 C 11 55 7 54 8 50','#DAFEFF','#337BE7',71),
        @('M 10 52 C 28 50 30 25 45 21 C 49 20 53 20 57 22 C 43 29 45 53 24 57 C 17 58 12 56 10 52','#E1E7FF','#8879FB',86),
        @('M 8 52 C 25 58 39 40 55 40 C 58 40 61 41 62 43 C 49 44 44 59 24 59 C 16 59 11 56 8 52','#E4FFFF','#69DDF0',38)
    )
    foreach($z in $pieces){
        $p=[Drawing.Drawing2D.GraphicsPath]::new()
        $coords=$z[0].Split(' ')
        $x=[float]$coords[1]
        $y=[float]$coords[2]
        for($ix=3;$ix -lt $coords.Length;$ix+=7){
            $p.AddBezier($x,$y,[float]$coords[$ix+1],[float]$coords[$ix+2],[float]$coords[$ix+3],[float]$coords[$ix+4],[float]$coords[$ix+5],[float]$coords[$ix+6])
            $x=[float]$coords[$ix+5]
            $y=[float]$coords[$ix+6]
        }
        $p.CloseFigure()
        $brush=[Drawing.Drawing2D.LinearGradientBrush]::new($p.GetBounds(),[Drawing.ColorTranslator]::FromHtml($z[1]),[Drawing.ColorTranslator]::FromHtml($z[2]),[float]$z[3])
        $edge=[Drawing.Pen]::new([Drawing.Color]::FromArgb(155,225,248,255),[float]0.8)
        $g.FillPath($brush,$p)
        $g.DrawPath($edge,$p)
        $brush.Dispose()
        $edge.Dispose()
        $p.Dispose()
    }
    $m=[IO.MemoryStream]::new()
    $b.Save($m,[Drawing.Imaging.ImageFormat]::Png)
    $images.Add($m.ToArray())
    $m.Dispose();$g.Dispose();$b.Dispose()
}
$bytes=[IO.MemoryStream]::new()
$bw=[IO.BinaryWriter]::new($bytes)
$bw.Write([uint16]0);$bw.Write([uint16]1);$bw.Write([uint16]$sizes.Count)
$offset=6+16*$sizes.Count
for($idx=0;$idx -lt $sizes.Count;$idx++){
    $n=[byte]($sizes[$idx]%256)
    $bw.Write($n);$bw.Write($n);$bw.Write([uint16]0)
    $bw.Write([uint16]1);$bw.Write([uint16]32)
    $bw.Write([int]$images[$idx].Length);$bw.Write([int]$offset)
    $offset+=$images[$idx].Length
}
foreach($frame in $images){$bw.Write($frame)}
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot '..\work\Glass.ico'),$bytes.ToArray())
$bw.Dispose();$bytes.Dispose()
