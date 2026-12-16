# Generate the original corner bracket / W icon at native small and large sizes.
Add-Type -AssemblyName System.Drawing
$frames = foreach ($n in @(16,20,24,32,40,48,64,128,256)) {
    $bmp = [Drawing.Bitmap]::new($n,$n)
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform(($n/64),($n/64))
    $shape = [Drawing.Drawing2D.GraphicsPath]::new()
    foreach ($corner in @(@(1,1,180),@(35,1,270),@(35,35,0),@(1,35,90))) {
        $shape.AddArc($corner[0],$corner[1],28,28,$corner[2],90)
    }
    $shape.CloseFigure()
    $gradient = [Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(16,0),[Drawing.Point]::new(48,64),[Drawing.Color]::FromArgb(8,185,158),[Drawing.Color]::FromArgb(0,85,101))
    $g.FillPath($gradient,$shape)
    $pen = [Drawing.Pen]::new([Drawing.Color]::White,6)
    $pen.LineJoin = 'Round'
    $pen.StartCap = $pen.EndCap = 'Round'
    $g.DrawLines($pen,[Drawing.Point[]]@('15,25','23,47','32,28','41,47','49,25'))
    $pen.Color = [Drawing.Color]::FromArgb(170,255,214)
    $pen.Width = 4
    $g.DrawLines($pen,[Drawing.Point[]]@('13,17','13,13','23,13'))
    $g.DrawLines($pen,[Drawing.Point[]]@('41,13','51,13','51,17'))
    $stream = [IO.MemoryStream]::new()
    $bmp.Save($stream,[Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{ Size=$n; Bytes=$stream.ToArray() }
    $stream.Dispose()
    $pen.Dispose()
    $gradient.Dispose()
    $shape.Dispose()
    $g.Dispose()
    $bmp.Dispose()
}
$out = [IO.BinaryWriter]::new([IO.File]::OpenWrite((Join-Path $PSScriptRoot '..\src\WorKit.ico')))
try {
    $out.Write([uint16]0)
    $out.Write([uint16]1)
    $out.Write([uint16]$frames.Count)
    $start = 6 + 16*$frames.Count
    foreach ($frame in $frames) {
        $out.Write([byte]($frame.Size % 256))
        $out.Write([byte]($frame.Size % 256))
        $out.Write([uint16]0)
        $out.Write([uint16]1)
        $out.Write([uint16]32)
        $out.Write([int]$frame.Bytes.Length)
        $out.Write([int]$start)
        $start += $frame.Bytes.Length
    }
    foreach ($frame in $frames) { $out.Write($frame.Bytes) }
} finally { $out.Dispose() }
