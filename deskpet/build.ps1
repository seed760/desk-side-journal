param([switch]$Test, [switch]$Release)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$versionText = [IO.File]::ReadAllText((Join-Path $project 'src\ReleaseInfo.cs'))
$version = [regex]::Match($versionText, 'const string Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
if (!$version) { throw 'Missing release version.' }
$manifest = [xml][IO.File]::ReadAllText((Join-Path $project 'app.manifest'))
if ($manifest.assembly.assemblyIdentity.version -ne ($version + '.0')) { throw 'Manifest and executable versions differ.' }
$parent = Split-Path $project
$releaseDir = Join-Path $parent ('releases\v' + $version)
if ($Release -and (Test-Path -LiteralPath $releaseDir)) { throw 'Version already archived. Choose a fresh version for the next release.' }
$outDir = Join-Path $project ('dist\v' + $version)
$null = New-Item -ItemType Directory -Force -Path $outDir
$argsBase = @('/nologo','/langversion:5','/utf8output','/codepage:65001','/optimize+','/platform:anycpu')
foreach ($lib in @('System','System.Core','System.Xaml','System.Drawing','System.Windows.Forms','System.Net.Http','System.Web.Extensions','System.Security','System.Device')) {
    $argsBase += '/reference:' + (Join-Path $framework ($lib + '.dll'))
}
foreach ($lib in @('PresentationFramework','PresentationCore','WindowsBase','System.Speech','UIAutomationClient','UIAutomationTypes')) {
    $argsBase += '/reference:' + (Join-Path $wpf ($lib + '.dll'))
}
# Keep the build script ASCII-compatible with Windows PowerShell 5.1.
$personaName = ([char]0x77e5).ToString() + [char]0x4e4e + [char]0x5a18 + '-' + [char]0x521d + [char]0x59cb + [char]0x4eba + [char]0x683c + '.md'
$persona = Join-Path (Split-Path $project) $personaName
$argsBase += @('/resource:' + (Join-Path $project 'art\idle.png') + ',pet.idle')
$argsBase += @('/resource:' + (Join-Path $project 'art\portrait.png') + ',pet.portrait')
$argsBase += @('/resource:' + (Join-Path $project 'art\pet.ico') + ',pet.ico')
$argsBase += @('/resource:' + $persona + ',pet.persona')
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' | ForEach-Object FullName)
$exe = Join-Path $outDir 'ZhihuDeskPet.exe'
& $compiler @argsBase '/target:winexe' '/main:ZhihuPet.AppEntry' ('/win32manifest:' + (Join-Path $project 'app.manifest')) ('/win32icon:' + (Join-Path $project 'art\pet.ico')) ('/out:' + $exe) @sources
if ($LASTEXITCODE -ne 0) { throw 'Desktop app build failed.' }
Write-Output $exe
if ($Test -or $Release) {
    $testDir = Join-Path ([IO.Path]::GetTempPath()) ('ZhihuDeskPet-tests-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $testDir
    foreach ($suite in (Get-ChildItem -LiteralPath (Join-Path $project 'tests') -Filter '*Tests.cs')) {
        $testExe = Join-Path $testDir ($suite.BaseName + '.exe')
        $raw = [IO.File]::ReadAllText($suite.FullName)
        $className = [regex]::Match($raw, '\bclass\s+(\w+Tests)\b').Groups[1].Value
        $namespace = [regex]::Match($raw, '\bnamespace\s+([\w.]+)').Groups[1].Value
        if ($namespace) { $className = $namespace + '.' + $className }
        & $compiler @argsBase '/target:exe' ('/main:' + $className) ('/out:' + $testExe) @sources $suite.FullName
        if ($LASTEXITCODE -ne 0) { throw ('Test build failed: ' + $suite.Name) }
        & $testExe
        if ($LASTEXITCODE -ne 0) { throw ('Test failed: ' + $suite.Name) }
    }
}
if ($Release) {
    $archiveRoot = Split-Path $releaseDir
    $null = New-Item -ItemType Directory -Force -Path $archiveRoot
    $package = Join-Path $archiveRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $package
    $binary = Join-Path $package ('ZhihuDeskPet-v' + $version + '.exe')
    Copy-Item -LiteralPath $exe -Destination $binary
    $zip = Join-Path $package ('source-v' + $version + '.zip')
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $inputs = @(Get-Item -LiteralPath $persona,(Join-Path $parent 'meishu\daiji.png'),(Join-Path $parent 'ba31e730-3450-4278-a674-76870f33390b.png'))
        foreach ($dir in @('art','src','tests','tools')) {
            $inputs += @(Get-ChildItem -LiteralPath (Join-Path $project $dir) -File -Recurse)
        }
        foreach ($file in @('build.ps1','README.md','WORKLOG.md','app.manifest')) {
            $inputs += Get-Item -LiteralPath (Join-Path $project $file)
        }
        foreach ($file in $inputs) {
            $name = $file.FullName.Substring($parent.Length + 1).Replace('\','/')
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$file.FullName,$name)
        }
    } finally { $archive.Dispose() }
    $hashes = @($binary,$zip) | ForEach-Object {
        (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash + '  ' + [IO.Path]::GetFileName($_)
    }
    [IO.File]::WriteAllLines((Join-Path $package 'SHA256SUMS.txt'),[string[]]$hashes)
    [IO.Directory]::Move($package, $releaseDir)
    Write-Output $releaseDir
}
