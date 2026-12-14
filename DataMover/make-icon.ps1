# 生成 DataMover.ico (16/32/48/64/128/256 多尺寸) 和预览图 icon-preview.png
Add-Type -AssemblyName System.Drawing
$dir = $PSScriptRoot

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 256.0, $size / 256.0)

    # 背景: 蓝色渐变圆角方块
    $bg = New-RoundedPath 8 8 240 240 56
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        (New-Object System.Drawing.PointF(0, 0)), (New-Object System.Drawing.PointF(256, 256)),
        [System.Drawing.Color]::FromArgb(255, 56, 142, 255), [System.Drawing.Color]::FromArgb(255, 24, 70, 190))
    $g.FillPath($grad, $bg)

    # 文件夹(白色): 标签 + 主体
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $tab = New-RoundedPath 44 66 76 42 12
    $g.FillPath($white, $tab)
    $body = New-RoundedPath 44 88 168 112 16
    $g.FillPath($white, $body)
    # 文件夹主体上的淡蓝阴影条, 增加层次
    $shade = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(60, 30, 80, 200))
    $g.FillPath($shade, (New-RoundedPath 44 88 168 22 16))

    # 右下角橙色圆形徽章 + 白色右箭头(表示"移走")
    $ring = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 24, 70, 190))
    $g.FillEllipse($ring, 134, 134, 112, 112)
    $orange = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 153, 28))
    $g.FillEllipse($orange, 142, 142, 96, 96)
    $pts = @(
        (New-Object System.Drawing.PointF(160, 182)), (New-Object System.Drawing.PointF(192, 182)),
        (New-Object System.Drawing.PointF(192, 164)), (New-Object System.Drawing.PointF(222, 190)),
        (New-Object System.Drawing.PointF(192, 216)), (New-Object System.Drawing.PointF(192, 198)),
        (New-Object System.Drawing.PointF(160, 198)))
    $g.FillPolygon($white, [System.Drawing.PointF[]]$pts)

    $g.Dispose()
    return $bmp
}

$sizes = 16, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    if ($s -eq 256) { $bmp.Save("$dir\icon-preview.png", [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose(); $ms.Dispose()
}

# 写 ICO (每个尺寸内嵌 PNG)
$fs = [System.IO.File]::Create("$dir\DataMover.ico")
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $wh = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$wh); $bw.Write([byte]$wh); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close(); $fs.Close()
"已生成: $dir\DataMover.ico"
