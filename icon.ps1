# Draws src\app.ico (only needed when the icon changes).
Add-Type -AssemblyName System.Drawing
$pngs = foreach ($n in 16,20,24,32,48,64,128,256) {
  $b = New-Object Drawing.Bitmap $n,$n; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode='AntiAlias'; $g.ScaleTransform($n/256,$n/256)
  $p = New-Object Drawing.Drawing2D.GraphicsPath; $r=116
  $p.AddArc(8,8,$r,$r,180,90); $p.AddArc(248-$r,8,$r,$r,270,90); $p.AddArc(248-$r,248-$r,$r,$r,0,90); $p.AddArc(8,248-$r,$r,$r,90,90); $p.CloseFigure()
  $top=[Drawing.Color]::FromArgb(255,164,72); $bot=[Drawing.Color]::FromArgb(240,104,16)
  $g.FillPath((New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0,0),(New-Object Drawing.Point 0,256),$top,$bot),$p)
  $pen = New-Object Drawing.Pen ([Drawing.Color]::White),30; $pen.StartCap='Round'; $pen.EndCap='Round'; $w=[Drawing.Brushes]::White
  $g.FillEllipse($w,48,62,72,72); $g.DrawLine($pen,104,104,104,186)
  $g.FillEllipse($w,136,62,72,72); $g.DrawLine($pen,152,104,152,186)
  $m = New-Object IO.MemoryStream; $b.Save($m,[Drawing.Imaging.ImageFormat]::Png); ,@($n,$m.ToArray())
}
$o = New-Object IO.BinaryWriter ([IO.File]::Create("$PSScriptRoot\src\app.ico"))
$o.Write([uint16]0); $o.Write([uint16]1); $o.Write([uint16]$pngs.Count); $at = 6 + 16*$pngs.Count
foreach ($i in $pngs) { $s=[byte]($i[0] % 256); $o.Write($s); $o.Write($s); $o.Write([uint16]0); $o.Write([uint16]1); $o.Write([uint16]32); $o.Write([uint32]$i[1].Length); $o.Write([uint32]$at); $at += $i[1].Length }
foreach ($i in $pngs) { $o.Write([byte[]]$i[1]) }
$o.Close()
