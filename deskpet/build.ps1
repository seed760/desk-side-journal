param([switch]$Test, [switch]$Release, [switch]$IncludeKanshanRun)
$ErrorActionPreference = 'Stop'
$project = $PSScriptRoot
function Copy-WebViewSdk([string]$target,[string]$projectDirectory = $project) {
    $sdk = Join-Path $projectDirectory 'vendor\webview2'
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
    foreach ($clip in (Import-Csv -LiteralPath (Join-Path $artDirectory 'motion-sources.csv') -Encoding UTF8)) {
        Copy-Item -LiteralPath (Join-Path $artDirectory ("motions\" + $clip.Id + '.zip')) -Destination $destination -Force
    }
}
function Copy-ArcadeGames([string]$projectDirectory, [string]$target) {
    $games = Join-Path $target 'minigames'
    $null = New-Item -ItemType Directory -Path $games -Force
    foreach ($slug in @('kanshan-run','kanshan-fight')) {
        $source = Join-Path $projectDirectory ('minigames\' + $slug)
        $destination = Join-Path $games $slug
        $null = New-Item -ItemType Directory -Path $destination -Force
        Get-ChildItem -LiteralPath $source | Where-Object { $_.Name -notlike '*.test.cjs' } |
            Copy-Item -Destination $destination -Recurse -Force
    }
}
function Copy-BackgroundMusic([string]$projectDirectory, [string]$target) {
    $destination = Join-Path $target 'bgm'
    $null = New-Item -ItemType Directory -Path $destination -Force
    Get-ChildItem -LiteralPath (Join-Path $projectDirectory 'art\bgm') -Filter '*.mp3' -File |
        Copy-Item -Destination $destination -Force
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
    $inputs = @('deskpet','LICENSE','README.md')
    $changes = & git -C $parent status --porcelain --untracked-files=normal -- @inputs .gitattributes
    if ($LASTEXITCODE -ne 0 -or $changes) { throw 'Commit or set aside working tree changes before releasing.' }

    $archiveRoot = Split-Path $releaseDir
    $null = New-Item -ItemType Directory -Force -Path $archiveRoot
    $package = Join-Path $archiveRoot ('.staging-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $package
    $tempRoot = [IO.Path]::GetTempPath()
    $export = Join-Path $tempRoot ('ZhihuDeskPet-export-' + [Guid]::NewGuid().ToString('N'))
    try {
        $zip = Join-Path $package ('source-' + $tag + '.zip')
        & git -C $parent archive --format=zip "--output=$zip" $commit -- @inputs
        if ($LASTEXITCODE -ne 0) { throw 'Git source archive failed.' }
        Expand-Archive -LiteralPath $zip -DestinationPath $export
        # Only compile files exported from this commit, including its tests.
        & (Join-Path $export 'deskpet\build.ps1') -Test -IncludeKanshanRun:$IncludeKanshanRun
        $built = Join-Path $export ('deskpet\dist\' + $tag + '\ZhihuDeskPet.exe')
        $name = 'ZhihuDeskPet-' + $tag
        $portable = Join-Path $package $name
        $null = New-Item -ItemType Directory -Path $portable
        Copy-Item -LiteralPath $built -Destination (Join-Path $portable 'ZhihuDeskPet.exe')
        Copy-Item -LiteralPath (Join-Path (Split-Path $built) 'intro.mp4') -Destination $portable
        Copy-Item -LiteralPath (Join-Path $export 'LICENSE') -Destination (Join-Path $portable 'LICENSE')
        Copy-Item -LiteralPath (Join-Path $export 'deskpet\docs\asset-licenses.md') -Destination (Join-Path $portable 'ASSET-LICENSES.md')
        foreach ($notice in @(
            @('art\chillround\LICENSE.txt','ChillRound-LICENSE.txt'),
            @('art\fontqu-smile\LICENSE.txt','FontQuSmile-LICENSE.txt'),
            @('art\maoken-zhuyuan\LICENSE.txt','MaokenZhuyuan-LICENSE.txt'),
            @('art\851mkpop\NOTICE.txt','851MkPOP-NOTICE.txt'),
            @('vendor\mood-tone\LICENSE.txt','mood-tone-LICENSE.txt'),
            @('art\naikai\LICENSE.txt','Naikai-LICENSE.txt'),
            @('art\notebook\sounds\NOTICE.txt','Kenney-Audio-NOTICE.txt')
        )) {
            Copy-Item -LiteralPath (Join-Path $export ('deskpet\' + $notice[0])) -Destination (Join-Path $portable $notice[1])
        }
        Copy-MotionClips (Join-Path $export 'deskpet\art') $portable
        Copy-ArcadeGames (Join-Path $export 'deskpet') $portable
        Copy-BackgroundMusic (Join-Path $export 'deskpet') $portable
        Copy-WebViewSdk $portable (Join-Path $export 'deskpet')
        [IO.File]::WriteAllText((Join-Path $portable 'portable.ini'), "[storage]`r`nmode=portable`r`n", [Text.Encoding]::ASCII)
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::CreateFromDirectory($portable,(Join-Path $package ($name+'-windows.zip')),
            [IO.Compression.CompressionLevel]::Fastest,$false,[Text.Encoding]::UTF8)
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
$intro = Join-Path $project 'media\intro.mp4'
Copy-Item -LiteralPath $intro -Destination $outDir -Force
$argsBase = @('/nologo','/langversion:5','/utf8output','/codepage:65001','/optimize+','/platform:anycpu')
Copy-WebViewSdk $outDir
Copy-MotionClips (Join-Path $project "art") $outDir
Copy-ArcadeGames $project $outDir
Copy-BackgroundMusic $project $outDir
foreach ($name in @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll')) {
    $argsBase += '/reference:' + (Join-Path $outDir $name)
}
foreach ($lib in @('System','System.Core','System.Xaml','System.Drawing','System.Windows.Forms','System.Net.Http','System.Web.Extensions','System.Security','System.Device','System.IO.Compression')) {
    $argsBase += '/reference:' + (Join-Path $framework ($lib + '.dll'))
}
foreach ($lib in @('PresentationFramework','PresentationCore','WindowsBase','System.Speech','UIAutomationClient','UIAutomationTypes','UIAutomationProvider')) {
    $argsBase += '/reference:' + (Join-Path $wpf ($lib + '.dll'))
}
$persona = Join-Path $project 'resources\default-persona.md'
$argsBase += @('/resource:' + (Join-Path $project 'art\idle.png') + ',pet.idle')
$argsBase += @('/resource:' + (Join-Path $project 'art\portrait.png') + ',pet.portrait')
$argsBase += @('/resource:' + (Join-Path $project 'art\pet.ico') + ',pet.ico')
$argsBase += @('/resource:' + (Join-Path $project 'art\tray.ico') + ',pet.tray')
$argsBase += '/resource:' + (Join-Path $project 'minigames\kanshan-fight\assets\token.svg') + ',notebook.token.svg'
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
Write-Output $exe
if ($Test) {
    $testTempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
    $testDir = Join-Path $testTempRoot ('ZhihuDeskPet-tests-' + [Guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $testDir
    try {
        Copy-Item -LiteralPath $intro -Destination $testDir
        Copy-WebViewSdk $testDir
        Copy-MotionClips (Join-Path $project "art") $testDir
        Copy-ArcadeGames $project $testDir
        Copy-BackgroundMusic $project $testDir
        foreach ($suite in (Get-ChildItem -LiteralPath (Join-Path $project 'tests') -Filter '*Tests.cs')) {
            if (!$IncludeKanshanRun -and $suite.BaseName -eq 'KanshanRunLauncherTests') { continue }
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
            if (!$IncludeKanshanRun -and $suite.BaseName -eq 'KanshanRunEngineTests') { continue }
            & $suite.FullName
        }
    } finally {
        if ((Split-Path ([IO.Path]::GetFullPath($testDir))) -eq $testTempRoot -and (Test-Path -LiteralPath $testDir)) {
            Remove-Item -LiteralPath $testDir -Recurse -Force
        }
    }
}
