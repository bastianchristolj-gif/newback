# Dessine le logo de newback : Logo.png (256 px) et newback.ico (toutes les tailles).
# Un « n » pose sur une barre des taches flottante. Les petites tailles ont des traits plus epais.
Add-Type -AssemblyName PresentationCore, WindowsBase

function New-Brush([string]$top, [string]$bottom) {
  $c = [Windows.Media.ColorConverter]
  New-Object Windows.Media.LinearGradientBrush $c::ConvertFromString($top), $c::ConvertFromString($bottom), 90
}

function New-Logo([int]$size) {
  $small = $size -le 24
  $dv = New-Object Windows.Media.DrawingVisual
  $dc = $dv.RenderOpen()
  $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 256), ($size / 256)))
  if ($small) { $edge = 2; $radius = 52 } else { $edge = 10; $radius = 56 }
  $side = 256 - 2 * $edge
  $tile = New-Object Windows.Rect $edge, $edge, $side, $side
  $dc.DrawRoundedRectangle((New-Brush '#FF4A55' '#B90D20'), $null, $tile, $radius, $radius)
  if (-not $small) {
    # lisere clair en haut, comme une touche de clavier
    $rim = New-Object Windows.Media.Pen (New-Brush '#80FFFFFF' '#00FFFFFF'), 3
    $dc.DrawRoundedRectangle($null, $rim, (New-Object Windows.Rect ($edge + 1.5), ($edge + 1.5), ($side - 3), ($side - 3)), ($radius - 1.5), ($radius - 1.5))
  }
  if ($small) { $stroke = 40; $n = 'M84,70 V148 M84,114 A44,44 0 0 1 172,114 V148'; $bar = New-Object Windows.Rect 48, 188, 160, 32 }
  else { $stroke = 36; $n = 'M84,66 V140 M84,110 A44,44 0 0 1 172,110 V140'; $bar = New-Object Windows.Rect 54, 180, 148, 27 }
  $pen = New-Object Windows.Media.Pen ([Windows.Media.Brushes]::White), $stroke
  $pen.StartLineCap = 'Round'; $pen.EndLineCap = 'Round'; $pen.LineJoin = 'Round'
  $dc.DrawGeometry($null, $pen, [Windows.Media.Geometry]::Parse($n))
  # la barre : un bouton Demarrer carre, puis les applis
  $h = $bar.Height; $gap = $h * 0.5; $start = $h
  $dc.DrawRoundedRectangle([Windows.Media.Brushes]::White, $null, (New-Object Windows.Rect $bar.X, $bar.Y, $start, $h), ($h * 0.28), ($h * 0.28))
  $dc.DrawRoundedRectangle([Windows.Media.Brushes]::White, $null, (New-Object Windows.Rect ($bar.X + $start + $gap), $bar.Y, ($bar.Width - $start - $gap), $h), ($h * 0.28), ($h * 0.28))
  $dc.Close()
  $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
  $bmp.Render($dv)
  $bmp
}

function Get-Png($bmp) {
  $enc = New-Object Windows.Media.Imaging.PngBitmapEncoder
  $enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
  $ms = New-Object IO.MemoryStream
  $enc.Save($ms)
  , $ms.ToArray()
}

# image d'icone classique (BMP 32 bits, de bas en haut, puis masque vide)
function Get-Dib($bmp) {
  $s = $bmp.PixelWidth
  $flip = New-Object Windows.Media.Imaging.TransformedBitmap $bmp, (New-Object Windows.Media.ScaleTransform 1, -1)
  $src = New-Object Windows.Media.Imaging.FormatConvertedBitmap $flip, ([Windows.Media.PixelFormats]::Bgra32), $null, 0
  $px = New-Object byte[] ($s * $s * 4)
  $src.CopyPixels($px, $s * 4, 0)
  $ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
  $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
  $w.Write([int]0); $w.Write([int]$px.Length); 1..4 | ForEach-Object { $w.Write([int]0) }
  $w.Write($px)
  $w.Write((New-Object byte[] ([int][Math]::Ceiling($s / 32) * 4 * $s)))
  , $ms.ToArray()
}

[IO.File]::WriteAllBytes("$PSScriptRoot\Logo.png", (Get-Png (New-Logo 256)))

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { $b = New-Logo $s; if ($s -eq 256) { , (Get-Png $b) } else { , (Get-Dib $b) } }
$ms = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $ms
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$sizes.Count)
$at = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $d = [byte]($sizes[$i] % 256)
  $w.Write($d); $w.Write($d); $w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]32)
  $w.Write([int]$images[$i].Length); $w.Write([int]$at)
  $at += $images[$i].Length
}
foreach ($img in $images) { $w.Write([byte[]]$img) }
[IO.File]::WriteAllBytes("$PSScriptRoot\newback.ico", $ms.ToArray())
