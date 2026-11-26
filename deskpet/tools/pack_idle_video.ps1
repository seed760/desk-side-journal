# Run with Windows PowerShell 5.1. FFmpeg and ffprobe are authoring dependencies.
param(
    [Parameter(Mandatory=$true)][string]$Source,
    [Parameter(Mandatory=$true)][string]$Output,
    [Parameter(Mandatory=$true)][string]$Poster,
    [Parameter(Mandatory=$true)][ValidateRange(16,2048)][int]$Width,
    [int[]]$Crop,
    [string]$Ffmpeg = 'ffmpeg',
    [string]$Ffprobe = 'ffprobe'
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase,PresentationCore,System.IO.Compression
$sourcePath = (Resolve-Path -LiteralPath $Source).ProviderPath
$outputPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$posterPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Poster)
if (($sourcePath -eq $outputPath) -or ($sourcePath -eq $posterPath) -or
    ([IO.Path]::GetExtension($outputPath) -ne '.zip') -or ([IO.Path]::GetExtension($posterPath) -ne '.png')) {
    throw 'Choose a separate .zip archive and .png poster.'
}

$metadata = & $Ffprobe -v error -select_streams 'v:0' -show_entries 'stream=codec_name,width,height,avg_frame_rate,r_frame_rate' -of json $sourcePath
if ($LASTEXITCODE -ne 0) { throw 'Could not read source video information.' }
$video = ($metadata | ConvertFrom-Json).streams[0]
if ($video.codec_name -cnotin @('vp9','qtrle') -or $video.avg_frame_rate -cne $video.r_frame_rate -or
    $video.avg_frame_rate -cnotmatch '^[1-9][0-9]*/[1-9][0-9]*$') {
    throw 'Expected a constant-rate VP9 WebM or QuickTime Animation MOV with alpha.'
}
$filters = @('format=rgba')
$cropWidth = $video.width
$cropHeight = $video.height
if ($Crop) {
    if ($Crop.Count -ne 4 -or $Crop[0] -lt 0 -or $Crop[1] -lt 0 -or $Crop[2] -lt 1 -or $Crop[3] -lt 1 -or
        $Crop[0] + $Crop[2] -gt $video.width -or $Crop[1] + $Crop[3] -gt $video.height) {
        throw 'Crop must contain x, y, width, height within the source canvas.'
    }
    $cropWidth = $Crop[2]
    $cropHeight = $Crop[3]
    $filters += 'crop={0}:{1}:{2}:{3}' -f $cropWidth,$cropHeight,$Crop[0],$Crop[1]
}
$height = [int][Math]::Round($cropHeight * $Width / [double]$cropWidth)
$filters += 'scale={0}:{1}:flags=lanczos,format=rgba' -f $Width,$height
$scratchRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$scratch = Join-Path $scratchRoot ('ZhihuDeskPet-frames-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$packPath = Join-Path $scratch 'clip.zip'
$stillPath = Join-Path $scratch 'poster.png'
$entryDate = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)

function Assert-TransparentFrame($Frame) {
    if ($Frame.Format -ne [Windows.Media.PixelFormats]::Bgra32) { throw 'Expected BGRA pixels.' }
    $stride = $Frame.PixelWidth * 4
    $pixels = [byte[]]::new($stride * $Frame.PixelHeight)
    $Frame.CopyPixels($pixels, $stride, 0)
    $hasClearPixel = $false
    $hasVisiblePixel = $false
    for ($p = 3; $p -lt $pixels.Length; $p += 4) {
        if ($pixels[$p] -eq 0) { $hasClearPixel = $true }
        if ($pixels[$p] -gt 128) { $hasVisiblePixel = $true }
        if ($hasClearPixel -and $hasVisiblePixel) { return }
    }
    throw 'Expected both transparent background and visible artwork in the first frame.'
}

try {
    # FFmpeg's native VP9 decoder discards WebM alpha. MOV uses its own decoder.
    $decoder = @()
    if ($video.codec_name -ceq 'vp9') { $decoder = @('-c:v','libvpx-vp9') }
    & $Ffmpeg -hide_banner -nostdin -v error @decoder -i $sourcePath -map '0:v:0' -an -vf ($filters -join ',') -fps_mode passthrough -start_number 0 (Join-Path $scratch 'f%03d.png')
    if ($LASTEXITCODE -ne 0) { throw 'Could not decode the source animation frames.' }
    $frames = @(Get-ChildItem -LiteralPath $scratch -Filter 'f*.png' -File)
    if ($frames.Count -lt 2) { throw 'Expected at least two source frames.' }
    $file = [IO.File]::Create($packPath)
    try {
        $pack = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            $metadata = $pack.CreateEntry('clip.txt')
            $metadata.LastWriteTime = $entryDate
            $writer = [IO.StreamWriter]::new($metadata.Open())
            try { $writer.WriteLine(('{0} {1}' -f $frames.Count,$video.avg_frame_rate.Replace('/',' '))) }
            finally { $writer.Dispose() }
            for ($i = 0; $i -lt $frames.Count; $i++) {
                $name = 'f{0:D3}' -f $i
                $frameFile = [IO.File]::OpenRead((Join-Path $scratch ($name + '.png')))
                try {
                    $image = [Windows.Media.Imaging.PngBitmapDecoder]::new($frameFile, 'PreservePixelFormat', 'OnLoad').Frames[0]
                } finally { $frameFile.Dispose() }
                $encoder = [Windows.Media.Imaging.WmpBitmapEncoder]::new()
                $encoder.ImageQualityLevel = .90
                $encoder.AlphaQualityLevel = 1
                $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($image))
                $compressed = [IO.MemoryStream]::new()
                try {
                    $encoder.Save($compressed)
                    $compressed.Position = 0
                    if ($i -eq 0) {
                        # Decode the exact displayed first frame so sleep and wake share the same still.
                        $first = [Windows.Media.Imaging.WmpBitmapDecoder]::new($compressed, 'PreservePixelFormat', 'OnLoad').Frames[0]
                        Assert-TransparentFrame $first
                        $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
                        $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($first))
                        $still = [IO.File]::Create($stillPath)
                        try { $png.Save($still) } finally { $still.Dispose() }
                        $compressed.Position = 0
                    }
                    $entry = $pack.CreateEntry($name + '.wdp', [IO.Compression.CompressionLevel]::NoCompression)
                    $entry.LastWriteTime = $entryDate
                    $destination = $entry.Open()
                    try { $compressed.CopyTo($destination) } finally { $destination.Dispose() }
                } finally { $compressed.Dispose() }
            }
        } finally { $pack.Dispose() }
    } finally { $file.Dispose() }
    Copy-Item -LiteralPath $packPath -Destination $outputPath -Force
    Copy-Item -LiteralPath $stillPath -Destination $posterPath -Force
    Write-Output ('{0} frames, {1} x {2}, {3} fps, {4:N0} bytes' -f $frames.Count,$Width,$height,$video.avg_frame_rate,(Get-Item -LiteralPath $outputPath).Length)
} finally {
    if ((Split-Path ([IO.Path]::GetFullPath($scratch))) -eq $scratchRoot -and (Test-Path -LiteralPath $scratch)) {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
