param([switch]$Test)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $framework 'csc.exe'))) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
}
$compiler = Join-Path $framework 'csc.exe'
$wpf = Join-Path $framework 'WPF'
$outDir = Join-Path $project 'dist'
$null = New-Item -ItemType Directory -Force -Path $outDir
$argsBase = @('/nologo','/langversion:5','/utf8output','/codepage:65001','/optimize+','/platform:anycpu')
foreach ($lib in @('System','System.Core','System.Xaml','System.Drawing','System.Windows.Forms','System.Net.Http','System.Web.Extensions','System.Security')) {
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
if ($Test) {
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
