# Generates app.ico (and PNG previews) for ESeries Wiring, in the family look of E-Series Studio and ESeriesSwitch:
# orange "E" in the top-left half, the app's own colour (green) and sign (a component with its wires) in the bottom-right half.
# Usage (Windows PowerShell, STA):  powershell -STA -File make-icon.ps1 -OutDir .\Assets
param([string]$OutDir)
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'

function New-Brush($c1, $c2) {
    $b = New-Object System.Windows.Media.LinearGradientBrush
    $b.StartPoint = New-Object System.Windows.Point(0, 0)
    $b.EndPoint = New-Object System.Windows.Point(1, 1)
    $b.GradientStops.Add((New-Object System.Windows.Media.GradientStop([System.Windows.Media.ColorConverter]::ConvertFromString($c1), 0)))
    $b.GradientStops.Add((New-Object System.Windows.Media.GradientStop([System.Windows.Media.ColorConverter]::ConvertFromString($c2), 1)))
    $b.Freeze(); $b
}

function P($x, $y) { New-Object System.Windows.Point($x, $y) }

function Render([int]$size) {
    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $s = $size / 256.0
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($s, $s)))

    $small = $size -lt 48
    $margin = if ($small) { 4 } else { 10 }
    $side = 256 - 2 * $margin
    $rect = [System.Windows.Rect]::new($margin, $margin, $side, $side)
    $clip = New-Object System.Windows.Media.RectangleGeometry($rect, 52, 52)
    $dc.PushClip($clip)

    $orange = New-Brush '#FF8A3D' '#D9480F'
    $green = New-Brush '#34D399' '#047857'
    $white = [System.Windows.Media.Brushes]::White

    # Split along the diagonal: top-left orange (E-series), bottom-right green (Wiring)
    $dc.DrawRectangle($green, $null, $rect)
    $tri = New-Object System.Windows.Media.StreamGeometry
    $tc = $tri.Open()
    $tc.BeginFigure((P 0 0), $true, $true)
    $tc.LineTo((P 256 0), $true, $false)
    $tc.LineTo((P 0 256), $true, $false)
    $tc.Close()
    $dc.DrawGeometry($orange, $null, $tri)
    $dc.Pop()

    $typeface = New-Object System.Windows.Media.Typeface(
        (New-Object System.Windows.Media.FontFamily('Segoe UI')),
        [System.Windows.FontStyles]::Normal, [System.Windows.FontWeights]::Black, [System.Windows.FontStretches]::Normal)

    function Draw-Text($text, $em, $cx, $cy) {
        $ft = New-Object System.Windows.Media.FormattedText($text, [Globalization.CultureInfo]::InvariantCulture,
            [System.Windows.FlowDirection]::LeftToRight, $typeface, $em, $white, 1.0)
        $geo = $ft.BuildGeometry((P 0 0))
        $bb = $geo.Bounds
        $geo.Transform = New-Object System.Windows.Media.TranslateTransform(($cx - $bb.X - $bb.Width / 2), ($cy - $bb.Y - $bb.Height / 2))
        $dc.DrawGeometry($white, $null, $geo)
    }

    # A component in the bottom-right corner, its wires running out to terminals along the diagonal
    function Draw-Wire($pen, $x0, $y0, $x1, $y1, $r) {
        $dc.DrawLine($pen, (P $x0 $y0), (P $x1 $y1))
        $dc.DrawEllipse($white, $null, (P $x1 $y1), $r, $r)
    }
    if ($small) {
        Draw-Text 'E' 150 88 88
        $pen = New-Object System.Windows.Media.Pen($white, 20)
        $dc.DrawRoundedRectangle($white, $null, [System.Windows.Rect]::new(166, 166, 66, 66), 12, 12)
        Draw-Wire $pen 199 180 199 124 19
        Draw-Wire $pen 180 199 124 199 19
    }
    else {
        Draw-Text 'E' 100 68 66
        $pen = New-Object System.Windows.Media.Pen($white, 12)
        $dc.DrawRoundedRectangle($white, $null, [System.Windows.Rect]::new(164, 164, 58, 58), 11, 11)
        Draw-Wire $pen 206 170 206 98 13
        Draw-Wire $pen 172 172 137 137 13
        Draw-Wire $pen 170 206 98 206 13
    }

    $dc.Pop()
    $dc.Close()
    $bmp = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($size, $size, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($dv)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object System.IO.MemoryStream
    $enc.Save($ms)
    , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @{}
foreach ($sz in $sizes) { $pngs[$sz] = Render $sz }
# Only the previews the app uses are kept as PNG files
foreach ($sz in 64, 256) { [IO.File]::WriteAllBytes((Join-Path $OutDir "icon_$sz.png"), $pngs[$sz]) }

# Build the ICO from PNG entries
$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($sz in $sizes) {
    $d = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$sz].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$sz].Length
}
foreach ($sz in $sizes) { $bw.Write($pngs[$sz]) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $OutDir 'app.ico'), $ms.ToArray())
"ok"
