# Authoring regression, run with Windows PowerShell 5.1 and FFmpeg with libvpx.
param([string]$Ffmpeg = 'ffmpeg', [string]$Ffprobe = 'ffprobe')
$ErrorActionPreference = 'Stop'
$packer = Join-Path (Split-Path $PSScriptRoot) 'tools\pack_idle_video.ps1'
Add-Type -AssemblyName System.Drawing
$tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$fixture = Join-Path $tempRoot ('ZhihuDeskPet-pack-test-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $fixture

function New-Video([string]$Name, [System.Drawing.Color]$Background, [string]$PixelFormat) {
    $frame = Join-Path $fixture ($Name + '.png')
    $video = Join-Path $fixture ($Name + '.webm')
    $image = [Drawing.Bitmap]::new(32, 32, [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($image)
        try {
            $graphics.Clear($Background)
            $graphics.FillRectangle([Drawing.Brushes]::White, 8, 8, 16, 16)
        } finally { $graphics.Dispose() }
        $image.Save($frame, [Drawing.Imaging.ImageFormat]::Png)
    } finally { $image.Dispose() }
    & $Ffmpeg -hide_banner -nostdin -v error -loop 1 -framerate 24 -i $frame -frames:v 2 -c:v libvpx-vp9 -pix_fmt $PixelFormat $video
    if ($LASTEXITCODE -ne 0) { throw 'Could not generate the VP9 authoring fixture.' }
    return $video
}

try {
    $transparent = New-Video 'transparent' ([Drawing.Color]::Transparent) 'yuva420p'
    $opaque = New-Video 'opaque' ([Drawing.Color]::Black) 'yuv420p'
    $pack = Join-Path $fixture 'clip.zip'
    $poster = Join-Path $fixture 'poster.png'
    $arguments = @{ Output = $pack; Poster = $poster; Width = 32; Ffmpeg = $Ffmpeg; Ffprobe = $Ffprobe }
    & $packer -Source $transparent @arguments | Out-Null
    $mov = Join-Path $fixture 'pet.mov'
    & $Ffmpeg -hide_banner -nostdin -v error -loop 1 -framerate 24 -i (Join-Path $fixture 'transparent.png') -frames:v 2 -c:v qtrle -pix_fmt argb $mov
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the transparent MOV fixture.' }
    & $packer -Source $mov @arguments | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($pack)
    try {
        if ($archive.Entries.Count -ne 3 -or !$archive.GetEntry('f001.wdp')) { throw 'Expected both MOV frames.' }
    } finally { $archive.Dispose() }
    $packHash = (Get-FileHash -LiteralPath $pack).Hash
    $posterHash = (Get-FileHash -LiteralPath $poster).Hash
    try {
        & $packer -Source $opaque @arguments | Out-Null
        throw 'An opaque VP9 source produced replacement assets.'
    } catch {
        if ($_.Exception.Message -notlike '*transparent background and visible artwork*') { throw }
    }
    if ($packHash -ne (Get-FileHash -LiteralPath $pack).Hash -or
        $posterHash -ne (Get-FileHash -LiteralPath $poster).Hash) {
        throw 'Rejecting opaque footage must preserve the current animation and poster.'
    }
    Write-Output 'Idle authoring tests passed: valid alpha accepted, synthetic alpha rejected, existing output preserved.'
} finally {
    if ((Split-Path ([IO.Path]::GetFullPath($fixture))) -eq $tempRoot -and (Test-Path -LiteralPath $fixture)) {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
