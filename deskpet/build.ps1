param([switch]$Test, [switch]$Release)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
function Copy-WebViewSdk([string]$target) {
    $sdk = Join-Path $project 'vendor\webview2'
    foreach ($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','runtimes')) {
        Copy-Item -LiteralPath (Join-Path $sdk $name) -Destination $target -Recurse -Force
    }
    foreach ($name in @('LICENSE.txt','NOTICE.txt')) {
        Copy-Item -LiteralPath (Join-Path $sdk $name) -Destination (Join-Path $target ('WebView2-' + $name)) -Force
    }
}
function Copy-MotionClips([string]$artDirectory, [string]$target) {
    $destination = Join-Path $target 'motions'
    $null = New-Item -ItemType Directory -Path $destination -Force
    foreach ($name in @('idle2','idle1','cookie','book','spin','hug','pat','phone','sleep','think','thanks','idle1to2','idle2to1',
        'bubbles','flowers','tease','magic','wind','sad','dance','chess')) {
        Copy-Item -LiteralPath (Join-Path $artDirectory ("motions\" + $name + '.zip')) -Destination $destination -Force
    }
}
function Copy-KanshanRun([string]$from, [string]$target) {
    $game = 'minigames\kanshan-run'
    $destination = Join-Path $target $game
    $null = New-Item -ItemType Directory -Force -Path (Join-Path $destination 'assets')
    foreach ($file in @('index.html','style.css','engine.js','hazards.js','scenery.js','runner.js','assets\kanshan.png',
        'assets\lettering.woff','assets\lettering-LICENSE.txt')) {
        Copy-Item -LiteralPath (Join-Path (Join-Path $from $game) $file) -Destination (Join-Path $destination $file) -Force
    }
}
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
if ($Release) {
    $tag = 'v' + $version
    $root = & git -C $parent rev-parse --show-toplevel
    if ($LASTEXITCODE -ne 0 -or !$root -or [IO.Path]::GetFullPath($root) -ne [IO.Path]::GetFullPath($parent)) {
        throw 'A release requires a Git checkout of the project root.'
    }
    & git -C $parent show-ref --verify --quiet "refs/tags/$tag"
    if ($LASTEXITCODE -ne 0) { throw "Missing release tag $tag. Tag the tested commit before packaging." }
    $commit = & git -C $parent rev-parse --verify "refs/tags/${tag}^{commit}"
    if ($LASTEXITCODE -ne 0) { throw "Tag $tag must identify a commit." }
    $head = & git -C $parent rev-parse --verify HEAD
    if ($LASTEXITCODE -ne 0 -or $commit -ne $head) { throw "Release tag $tag must point to HEAD." }
    $changes = & git -C $parent status --porcelain --untracked-files=normal
    if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Commit or set aside working tree changes before releasing.' }

    $archiveRoot = Split-Path $releaseDir
    $null = New-Item -ItemType Directory -Force -Path $archiveRoot
    $package = Join-Path $archiveRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $package
    $tempRoot = [IO.Path]::GetTempPath()
    $export = Join-Path $tempRoot ('ZhihuDeskPet-export-' + [Guid]::NewGuid().ToString('N'))
    try {
        $zip = Join-Path $package ('source-' + $tag + '.zip')
        & git -C $parent archive --format=zip "--output=$zip" $commit
        if ($LASTEXITCODE -ne 0) { throw 'Git source archive failed.' }
        Expand-Archive -LiteralPath $zip -DestinationPath $export
        # Only compile files exported from this commit, including its tests.
        & (Join-Path $export 'deskpet\build.ps1') -Test
        $built = Join-Path $export ('deskpet\dist\' + $tag + '\ZhihuDeskPet.exe')
        $binary = Join-Path $package ('ZhihuDeskPet-' + $tag + '.exe')
        Copy-Item -LiteralPath $built -Destination $binary
        Copy-KanshanRun (Split-Path $built) $package
        Copy-Item -LiteralPath (Join-Path (Split-Path $built) 'KanshanRun.exe') -Destination $package
        $fontLicense = Join-Path $package 'ChillRound-LICENSE.txt'
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\chillround\LICENSE.txt') -Destination $fontLicense
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\fontqu-smile\LICENSE.txt') -Destination (Join-Path $package 'FontQuSmile-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\maoken-zhuyuan\LICENSE.txt') -Destination (Join-Path $package 'MaokenZhuyuan-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\851mkpop\NOTICE.txt') -Destination (Join-Path $package '851MkPOP-NOTICE.txt')
        Copy-MotionClips (Join-Path $export "deskpet\art") $package
        Copy-WebViewSdk $package
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\vendor\mood-tone\LICENSE.txt') -Destination (Join-Path $package 'mood-tone-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\naikai\LICENSE.txt') -Destination (Join-Path $package 'Naikai-LICENSE.txt')
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\art\notebook\sounds\NOTICE.txt') -Destination (Join-Path $package 'Kenney-Audio-NOTICE.txt')
        $hashes = Get-ChildItem -LiteralPath $package -File -Recurse | ForEach-Object {
            (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash + '  ' + $_.FullName.Substring($package.Length + 1).Replace('\','/')
        }
        [IO.File]::WriteAllLines((Join-Path $package 'SHA256SUMS.txt'),[string[]]$hashes)
        if ((Split-Path ([IO.Path]::GetFullPath($package))) -ne $archiveRoot -or
            (Split-Path ([IO.Path]::GetFullPath($releaseDir))) -ne $archiveRoot) { throw 'Invalid release destination.' }
        [IO.Directory]::Move($package, $releaseDir)
        Write-Output $releaseDir
    } finally {
        if ((Split-Path ([IO.Path]::GetFullPath($export))) -eq (Get-Item -LiteralPath $tempRoot).FullName.TrimEnd('\') -and
            (Test-Path -LiteralPath $export)) { Remove-Item -LiteralPath $export -Recurse -Force }
        if ((Split-Path ([IO.Path]::GetFullPath($package))) -eq $archiveRoot -and
            (Test-Path -LiteralPath $package)) { Remove-Item -LiteralPath $package -Recurse -Force }
    }
    return
}
$outDir = Join-Path $project ('dist\v' + $version)
$null = New-Item -ItemType Directory -Force -Path $outDir
$argsBase = @('/nologo','/langversion:5','/utf8output','/codepage:65001','/optimize+','/platform:anycpu')
Copy-WebViewSdk $outDir
Copy-KanshanRun $project $outDir
Copy-MotionClips (Join-Path $project "art") $outDir
foreach ($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll')) {
    $argsBase += '/reference:' + (Join-Path $outDir $name)
}
foreach ($lib in @('System','System.Core','System.Xaml','System.Drawing','System.Windows.Forms','System.Net.Http','System.Web.Extensions','System.Security','System.Device','System.IO.Compression')) {
    $argsBase += '/reference:' + (Join-Path $framework ($lib + '.dll'))
}
foreach ($lib in @('PresentationFramework','PresentationCore','WindowsBase','System.Speech','UIAutomationClient','UIAutomationTypes','UIAutomationProvider')) {
    $argsBase += '/reference:' + (Join-Path $wpf ($lib + '.dll'))
}
# Keep the build script ASCII-compatible with Windows PowerShell 5.1.
$personaName = ([char]0x77e5).ToString() + [char]0x4e4e + [char]0x5a18 + '-' + [char]0x521d + [char]0x59cb + [char]0x4eba + [char]0x683c + '.md'
$persona = Join-Path (Split-Path $project) $personaName
$cardFolder = ([char]0x4eba).ToString() + [char]0x683c
$editedCard = Join-Path (Join-Path (Split-Path $project) $cardFolder) $personaName
if (Test-Path -LiteralPath $editedCard -PathType Leaf) { $persona = $editedCard }
$argsBase += @('/resource:' + (Join-Path $project 'art\idle.png') + ',pet.idle')
$argsBase += @('/resource:' + (Join-Path $project 'art\portrait.png') + ',pet.portrait')
$argsBase += @('/resource:' + (Join-Path $project 'art\pet.ico') + ',pet.ico')
$argsBase += @('/resource:' + (Join-Path $project 'art\tray.ico') + ',pet.tray')
foreach ($effect in @('paper-arrow.cur','pencil.cur','pickers.xaml')) {
    $argsBase += '/resource:' + (Join-Path $project ('art\notebook\' + $effect)) + ',notebook.' + $effect
}
$argsBase += @('/resource:' + $persona + ',pet.persona')
$sounds = Join-Path $project 'art\notebook\sounds'
foreach ($name in @('paper-page.wav','button-tap.wav','mouse-click.wav')) {
    $argsBase += '/resource:' + (Join-Path $sounds $name) + ',notebook.' + $name
}
$argsBase += '/resource:' + (Join-Path $sounds 'NOTICE.txt') + ',Kenney-Audio-NOTICE.txt'
$argsBase += @('/resource:' + (Join-Path $project 'art\notebook\stationery.xaml') + ',notebook.stationery.xaml')
$fontDir = Join-Path $project 'art\chillround'
$fontPack = Join-Path $outDir 'fonts.g.resources'
# WPF resolves pack://application:,,,/fonts/ in <assembly name>.g.resources.
$fontWriter = New-Object System.Resources.ResourceWriter($fontPack)
try {
    $fontWriter.AddResource('fonts/chillroundf.ttf', [IO.File]::OpenRead((Join-Path $fontDir 'ChillRoundF.ttf')), $true)
    $fontWriter.AddResource('fonts/smile.ttf', [IO.File]::OpenRead((Join-Path $project 'art\fontqu-smile\Smile.ttf')), $true)
    $fontWriter.AddResource('fonts/zhuyuan.ttf', [IO.File]::OpenRead((Join-Path $project 'art\maoken-zhuyuan\Zhuyuan.ttf')), $true)
    $fontWriter.AddResource('fonts/851mkpop.ttf', [IO.File]::OpenRead((Join-Path $project 'art\851mkpop\851MkPOP.ttf')), $true)
    $fontWriter.AddResource('fonts/naikai-light.ttf', [IO.File]::OpenRead((Join-Path $project 'art\naikai\NaikaiLight.ttf')), $true)
    $fontWriter.Generate()
} finally { $fontWriter.Dispose() }
$argsBase += @('/resource:' + (Join-Path $fontDir 'LICENSE.txt') + ',ChillRound.LICENSE.txt')
$argsBase += @('/resource:' + (Join-Path $project 'art\fontqu-smile\LICENSE.txt') + ',FontQuSmile.LICENSE.txt')
$argsBase += @('/resource:' + (Join-Path $project 'art\maoken-zhuyuan\LICENSE.txt') + ',MaokenZhuyuan.LICENSE.txt')
$sources = @(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' | ForEach-Object FullName)
$argsBase += '/resource:' + (Join-Path $project 'art\851mkpop\NOTICE.txt') + ',851MkPOP-NOTICE.txt'
$exe = Join-Path $outDir 'ZhihuDeskPet.exe'
$argsBase += '/resource:' + (Join-Path $project 'art\naikai\LICENSE.txt') + ',Naikai.LICENSE.txt'
$argsBase += '/resource:' + (Join-Path $project 'vendor\mood-tone\LICENSE.txt') + ',mood-tone.LICENSE.txt'
& $compiler @argsBase ('/resource:' + $fontPack + ',ZhihuDeskPet.g.resources') '/target:winexe' '/main:ZhihuPet.AppEntry' ('/win32manifest:' + (Join-Path $project 'app.manifest')) ('/win32icon:' + (Join-Path $project 'art\pet.ico')) ('/out:' + $exe) @sources
if ($LASTEXITCODE -ne 0) { throw 'Desktop app build failed.' }
$gamePage = [IO.File]::ReadAllText((Join-Path $outDir 'minigames\kanshan-run\index.html'))
$gameVersion = [regex]::Match($gamePage, '<title>[^<]* v(\d+\.\d+\.\d+)</title>').Groups[1].Value
if (!$gameVersion) { throw 'Game title must contain the game version.' }
$metadata = Join-Path $outDir ('RunnerBuild-' + [Guid]::NewGuid().ToString('N') + '.cs')
try {
    [IO.File]::WriteAllText($metadata, ('namespace ZhihuPet { static class RunnerBuild { internal const string GameVersion = "' +
        $gameVersion + '", PetVersion = "' + $version + '"; } }'))
    & $compiler '/nologo' '/target:winexe' '/codepage:65001' '/reference:System.Windows.Forms.dll' ('/win32icon:' + (Join-Path $project 'art\pet.ico')) ('/out:' + (Join-Path $outDir 'KanshanRun.exe')) $metadata (Join-Path $project 'tools\KanshanRunEntry.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Game launcher build failed.' }
} finally { if ([IO.File]::Exists($metadata)) { [IO.File]::Delete($metadata) } }
Write-Output $exe
if ($Test) {
    $testTempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
    $testDir = Join-Path $testTempRoot ('ZhihuDeskPet-tests-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $testDir
    try {
        Copy-WebViewSdk $testDir
        Copy-KanshanRun $outDir $testDir
        Copy-MotionClips (Join-Path $project "art") $testDir
        foreach ($suite in (Get-ChildItem -LiteralPath (Join-Path $project 'tests') -Filter '*Tests.cs')) {
            $testExe = Join-Path $testDir ($suite.BaseName + '.exe')
            $raw = [IO.File]::ReadAllText($suite.FullName)
            $className = [regex]::Match($raw, '\bclass\s+(\w+Tests)\b').Groups[1].Value
            $namespace = [regex]::Match($raw, '\bnamespace\s+([\w.]+)').Groups[1].Value
            if ($namespace) { $className = $namespace + '.' + $className }
            & $compiler @argsBase ('/resource:' + $fontPack + ',' + $suite.BaseName + '.g.resources') '/target:exe' ('/main:' + $className) ('/out:' + $testExe) @sources $suite.FullName
            if ($LASTEXITCODE -ne 0) { throw ('Test build failed: ' + $suite.Name) }
            & $testExe
            if ($LASTEXITCODE -ne 0) { throw ('Test failed: ' + $suite.Name) }
        }
        foreach ($suite in (Get-ChildItem -LiteralPath (Join-Path $project 'tests') -Filter '*Tests.ps1')) {
            & $suite.FullName
        }
    } finally {
        if ((Split-Path ([IO.Path]::GetFullPath($testDir))) -eq $testTempRoot -and (Test-Path -LiteralPath $testDir)) {
            Remove-Item -LiteralPath $testDir -Recurse -Force
        }
    }
}
