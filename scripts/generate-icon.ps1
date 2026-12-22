param([string]$OutputDirectory = (Join-Path $PSScriptRoot '..\src\MessageReader.App\Assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,PresentationFramework,WindowsBase
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$drawing = [Windows.Markup.XamlReader]::Parse(@'
<DrawingImage xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
  <DrawingImage.Drawing><DrawingGroup>
    <GeometryDrawing Geometry="M 62,8 L 194,8 Q 248,8 248,62 L 248,194 Q 248,248 194,248 L 62,248 Q 8,248 8,194 L 8,62 Q 8,8 62,8 Z">
      <GeometryDrawing.Brush><LinearGradientBrush StartPoint="0,0" EndPoint="1,1"><GradientStop Color="#183C65" Offset="0" /><GradientStop Color="#0D1A2D" Offset="1" /></LinearGradientBrush></GeometryDrawing.Brush>
      <GeometryDrawing.Pen><Pen Brush="#386EA4" Thickness="3" /></GeometryDrawing.Pen>
    </GeometryDrawing>
    <GeometryDrawing Geometry="M 47,64 L 47,203 L 211,203 M 47,157 L 211,157 M 47,111 L 211,111 M 93,52 L 93,203 M 139,52 L 139,203 M 185,52 L 185,203"><GeometryDrawing.Pen><Pen Brush="#284460" Thickness="3" /></GeometryDrawing.Pen></GeometryDrawing>
    <GeometryDrawing Brush="#337AC0" Geometry="M 64,155 L 88,155 L 88,196 L 64,196 Z M 108,125 L 132,125 L 132,196 L 108,196 Z M 152,91 L 176,91 L 176,196 L 152,196 Z" />
    <GeometryDrawing Geometry="M 49,140 L 90,108 L 125,126 L 169,69 L 209,55"><GeometryDrawing.Pen><Pen Brush="#65E0DA" Thickness="11" StartLineCap="Round" EndLineCap="Round" LineJoin="Round" /></GeometryDrawing.Pen></GeometryDrawing>
    <GeometryDrawing Brush="#E0FCFF" Geometry="M 98,108 A 8,8 0 1 1 82,108 A 8,8 0 1 1 98,108 M 133,126 A 8,8 0 1 1 117,126 A 8,8 0 1 1 133,126 M 177,69 A 8,8 0 1 1 161,69 A 8,8 0 1 1 177,69 M 217,55 A 8,8 0 1 1 201,55 A 8,8 0 1 1 217,55" />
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
Write-Output 'Generated seven-size data-analysis icon.'
