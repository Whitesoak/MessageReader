param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\src\MessageReader.App\Assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$drawing = [Windows.Markup.XamlReader]::Parse(@'
<DrawingImage xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
  <DrawingImage.Drawing><DrawingGroup>
    <GeometryDrawing Geometry="M 62,8 L 194,8 Q 248,8 248,62 L 248,194 Q 248,248 194,248 L 62,248 Q 8,248 8,194 L 8,62 Q 8,8 62,8 Z">
      <GeometryDrawing.Brush><LinearGradientBrush StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#89E1D9" Offset="0" /><GradientStop Color="#C6A5FF" Offset=".72" /></LinearGradientBrush></GeometryDrawing.Brush>
    </GeometryDrawing>
    <GeometryDrawing Geometry="M 34,132 H 68 L 94,72 L 130,188 L 164,55 L 188,132 H 222">
      <GeometryDrawing.Pen><Pen Brush="#261D36" Thickness="18" StartLineCap="Round" EndLineCap="Round" LineJoin="Round" /></GeometryDrawing.Pen>
    </GeometryDrawing>
  </DrawingGroup></DrawingImage.Drawing>
</DrawingImage>
'@)
$images = @()
foreach ($size in @(16,24,32,48,64,128,256)) {
    $visual = New-Object Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $context.DrawImage($drawing, (New-Object Windows.Rect(0,0,$size,$size)))
    $context.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $buffer = New-Object IO.MemoryStream
    $png.Save($buffer)
    $images += ,([pscustomobject]@{ Size=$size; Bytes=$buffer.ToArray() })
    $buffer.Dispose()
}
$file = [IO.File]::Create((Join-Path $OutputDirectory 'analysis.ico'))
$writer = New-Object IO.BinaryWriter($file)
try {
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$images.Count)
    $offset = 6 + 16 * $images.Count
    foreach ($entry in $images) {
        $dimension = if ($entry.Size -eq 256) { 0 } else { $entry.Size }
        $writer.Write([byte]$dimension); $writer.Write([byte]$dimension)
        $writer.Write([byte]0); $writer.Write([byte]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
        $writer.Write([uint32]$entry.Bytes.Length); $writer.Write([uint32]$offset)
        $offset += $entry.Bytes.Length
    }
    foreach ($entry in $images) { $writer.Write([byte[]]$entry.Bytes) }
} finally { $writer.Dispose() }
[IO.File]::WriteAllBytes((Join-Path $OutputDirectory 'analysis-preview.png'), $images[-1].Bytes)
Write-Output 'Generated seven-size waveform icon.'
