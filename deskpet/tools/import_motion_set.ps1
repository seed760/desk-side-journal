# Import finished transparent frame sequences. Windows PowerShell 5.1 + WPF.
param([Parameter(Mandatory=$true)][string]$SourceDirectory,
      [string]$ArtDirectory, [string[]]$Only)
if (!$ArtDirectory) { $ArtDirectory = Join-Path (Split-Path $PSScriptRoot) 'art' }
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore,WindowsBase,System.IO.Compression
# The source export uses a 832 x 768 fixed camera. All clips share its full canvas.
$motionDir = Join-Path $ArtDirectory 'motions'
$null = New-Item -ItemType Directory -Force -Path $motionDir
# Numeric character references keep the script readable by Windows PowerShell on any code page.
$catalog = [ordered]@{
    idle2 = [string]::Concat([char]0x5f85,[char]0x673a,'2')
    idle1 = [string]::Concat([char]0x5f85,[char]0x673a,'1')
    cookie = [string]::Concat([char]0x5403,[char]0x66f2,[char]0x5947)
    book = [string]::Concat([char]0x770b,[char]0x4e66)
    spin = [string]::Concat([char]0x8f6c,[char]0x5708,[char]0x5708)
    hug = [string]::Concat([char]0x62e5,[char]0x62b1)
    pat = [string]::Concat([char]0x6478,[char]0x5934)
    phone = [string]::Concat([char]0x73a9,[char]0x624b,[char]0x673a)
    sleep = [string]::Concat([char]0x7761,[char]0x89c9)
    think = [string]::Concat([char]0x601d,[char]0x8003)
    thanks = [string]::Concat([char]0x611f,[char]0x8c22)
    idle1to2 = [string]::Concat([char]0x5f85,[char]0x673a,'1',[char]0x5207,'2')
    idle2to1 = [string]::Concat([char]0x5f85,[char]0x673a,'2',[char]0x5207,'1')
    bubbles = [string]::Concat([char]0x5439,[char]0x6ce1,[char]0x6ce1)
    flowers = [string]::Concat([char]0x6234,[char]0x82b1,[char]0x82b1)
    tease = [string]::Concat([char]0x8c03,[char]0x620f)
    magic = [string]::Concat([char]0x9b54,[char]0x6cd5)
    wind = [string]::Concat([char]0x8d77,[char]0x98ce,[char]0x4e86)
    sad = [string]::Concat([char]0x4f24,[char]0x5fc3)
    dance = [string]::Concat([char]0x8df3,[char]0x821e)
    chess = [string]::Concat([char]0x4e0b,[char]0x68cb)
}
$entryDate = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
foreach ($id in $Only) { if (!$catalog.Contains($id)) { throw "Unknown action: $id" } }
foreach ($id in $catalog.Keys) {
    if ($Only -and $id -notin $Only) { continue }
    $folder = Join-Path (Join-Path $SourceDirectory $catalog[$id]) 'frames'
    $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $folder 'frames.json') | ConvertFrom-Json
    $frames = @($manifest.frames | Sort-Object index)
    if ($manifest.format -ne 'frame-sequence' -or $frames.Count -ne $manifest.frame_count -or $frames.Count -lt 2) { throw "Incomplete source: $id" }
    $ms = [int]$manifest.frame_duration_ms
    if ($ms -lt 10 -or $ms -gt 100 -or $ms * $frames.Count -ne $manifest.total_duration_ms) { throw "Unexpected timing: $id" }
    $path = Join-Path $motionDir ($id + '.zip')
    $temporary = $path + '.new'
    $archive = [IO.Compression.ZipArchive]::new([IO.File]::Create($temporary), 'Create')
    try {
        $entry = $archive.CreateEntry('clip.txt')
        $entry.LastWriteTime = $entryDate
        $writer = [IO.StreamWriter]::new($entry.Open())
        try { $writer.WriteLine(('{0} {1} {2}' -f $frames.Count,1000,$ms)) } finally { $writer.Dispose() }
        for ($i=0; $i -lt $frames.Count; $i++) {
            $item=$frames[$i]
            if ($item.index -ne $i -or $item.duration_ms -ne $ms -or $item.file -ne ('frame_{0:D3}.png' -f ($i+1))) { throw "Bad timing or frame index in $id" }
            $inputFile = [IO.File]::OpenRead((Join-Path $folder $item.file))
            try { $source = [Windows.Media.Imaging.PngBitmapDecoder]::new($inputFile,'PreservePixelFormat','OnLoad').Frames[0] } finally { $inputFile.Dispose() }
            if ($source.PixelWidth -ne 832 -or $source.PixelHeight -ne 768 -or $source.Format.Masks.Count -ne 4) { throw "Source must be 832 x 768 RGBA: $id" }
            $premultiplied = [Windows.Media.Imaging.FormatConvertedBitmap]::new($source,[Windows.Media.PixelFormats]::Pbgra32,$null,0)
            $scaled = [Windows.Media.Imaging.TransformedBitmap]::new($premultiplied,[Windows.Media.ScaleTransform]::new(.5,.5))
            $rgba = [Windows.Media.Imaging.FormatConvertedBitmap]::new($scaled,[Windows.Media.PixelFormats]::Bgra32,$null,0)
            $encoder = [Windows.Media.Imaging.WmpBitmapEncoder]::new()
            $encoder.ImageQualityLevel = .80
            $encoder.AlphaQualityLevel = 1
            $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($rgba))
            $stream = [IO.MemoryStream]::new()
            try {
                $encoder.Save($stream)
                $stream.Position = 0
                if ($id -eq 'idle2' -and $i -eq 0) {
                    $still = [Windows.Media.Imaging.WmpBitmapDecoder]::new($stream,'PreservePixelFormat','OnLoad').Frames[0]
                    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
                    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($still))
                    $poster = [IO.File]::Create((Join-Path $ArtDirectory 'idle.png'))
                    try { $png.Save($poster) } finally { $poster.Dispose() }
                    $stream.Position = 0
                }
                $entry = $archive.CreateEntry(('f{0:D3}.wdp' -f $i),[IO.Compression.CompressionLevel]::NoCompression)
                $entry.LastWriteTime = $entryDate
                $destination = $entry.Open()
                try { $stream.CopyTo($destination) } finally { $destination.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    Move-Item -LiteralPath $temporary -Destination $path -Force
    Write-Output ("{0}: {1} frames x {2}ms ({3:N1} MiB)" -f $id,$frames.Count,$ms,((Get-Item -LiteralPath $path).Length / 1MB))
}
