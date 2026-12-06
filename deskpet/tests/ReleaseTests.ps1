# Run standalone or through build.ps1 -Test. All Git operations use a temporary repository.
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
$fixture = Join-Path $tempRoot ('ZhihuDeskPet-release-test-' + [Guid]::NewGuid().ToString('N'))
$repo = Join-Path $fixture 'repo'
$worktree = Join-Path $fixture 'linked checkout'
$pet = Join-Path $repo 'deskpet'
$build = Join-Path $worktree 'deskpet\build.ps1'
$ignoreHooks = Join-Path $fixture 'no-hooks'

function Invoke-FixtureGit([string[]]$Arguments) {
    & git.exe -C $repo -c "core.hooksPath=$ignoreHooks" -c 'user.name=Release Test' -c 'user.email=test@example.invalid' -c commit.gpgsign=false -c tag.gpgsign=false @Arguments
    if ($LASTEXITCODE -ne 0) { throw ('Git command failed: ' + ($Arguments -join ' ')) }
}

function ExpectFailure([string]$Reason) {
    try { & $build -Release | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        return
    }
    throw ('Expected release rejection: ' + $Reason)
}

try {
    $null = New-Item -ItemType Directory -Path (Join-Path $pet 'src'),(Join-Path $pet 'tests'),$ignoreHooks
    $null = New-Item -ItemType Directory -Path (Join-Path $pet 'docs')
    Copy-Item -LiteralPath (Join-Path (Split-Path $project) 'LICENSE') -Destination $repo
    Copy-Item -LiteralPath (Join-Path $project 'docs\asset-licenses.md') -Destination (Join-Path $pet 'docs')
    Copy-Item -LiteralPath (Join-Path $project 'build.ps1'),(Join-Path $project 'app.manifest') -Destination $pet
    $fixtureArt = Join-Path $pet 'art'
    $fixtureMotions = Join-Path $fixtureArt 'motions'
    $null = New-Item -ItemType Directory -Path $fixtureMotions -Force
    Get-ChildItem -LiteralPath (Join-Path $project 'art') | Where-Object { $_.Name -notin @('motions','bgm') } | Copy-Item -Destination $fixtureArt -Recurse
    $fixtureMusic = Join-Path $fixtureArt 'bgm'
    $null = New-Item -ItemType Directory -Path $fixtureMusic
    foreach ($track in Get-ChildItem -LiteralPath (Join-Path $project 'art\bgm') -File -Filter '*.mp3') {
        [IO.File]::WriteAllText((Join-Path $fixtureMusic $track.Name), 'tagged ' + $track.Name)
    }
    # IdleMotionTests decodes the real clips. This fixture tracks tagged, distinguishable
    # files through the release pipeline without re-archiving every animation in a dummy repo.
    foreach ($clip in Get-ChildItem -LiteralPath (Join-Path $project 'art\motions') -Filter '*.zip') {
        [IO.File]::WriteAllText((Join-Path $fixtureMotions $clip.Name), 'tagged ' + $clip.Name)
    }
    Copy-Item -LiteralPath (Join-Path $project 'vendor') -Destination $pet -Recurse
    Copy-Item -LiteralPath (Join-Path $project 'minigames') -Destination $pet -Recurse
    $releaseInfo = Join-Path $project 'src\ReleaseInfo.cs'
    Copy-Item -LiteralPath $releaseInfo -Destination (Join-Path $pet 'src')
    $version = [regex]::Match([IO.File]::ReadAllText($releaseInfo), 'const string Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
    $tag = 'v' + $version
    $null = New-Item -ItemType Directory -Path (Join-Path $pet 'resources')
    [IO.File]::WriteAllText((Join-Path $pet 'resources\default-persona.md'), 'Fixture release persona.')
    $null = New-Item -ItemType Directory -Path (Join-Path $pet 'media')
    $intro = Join-Path $pet 'media\intro.mp4'
    [IO.File]::WriteAllBytes($intro, [byte[]](0,0,0,20,102,116,121,112,105,115,111,109,0,0,0,1,105,115,111,109))
    $introHash = (Get-FileHash -LiteralPath $intro).Hash
    [IO.File]::WriteAllText((Join-Path $repo 'private-draft.md'), 'A workspace file outside the release inputs.')
    [IO.File]::WriteAllText((Join-Path $pet 'src\App.cs'), 'namespace ZhihuPet { class AppEntry { static void Main() {} } }')
    [IO.File]::WriteAllText((Join-Path $pet 'tests\FixtureTests.cs'), 'public class FixtureTests { public static void Main() {} }')
    [IO.File]::WriteAllLines((Join-Path $repo '.gitignore'), @('/releases/','/deskpet/dist/','LocalOnly.cs','*.key'))
    Invoke-FixtureGit @('init','-q')
    Invoke-FixtureGit @('add','.')
    Invoke-FixtureGit @('commit','-qm','Initial fixture')
    Invoke-FixtureGit @('tag','-a',$tag,'-m','Old fixture tag')
    [IO.File]::WriteAllText((Join-Path $repo 'README.md'), 'Second commit.')
    Invoke-FixtureGit @('add','README.md')
    Invoke-FixtureGit @('commit','-qm','Ready to release')
    Invoke-FixtureGit @('worktree','add','-q','--detach',$worktree,'HEAD')
    ExpectFailure 'must point to HEAD'
    Invoke-FixtureGit @('tag','-d',$tag) | Out-Null
    ExpectFailure 'Missing release tag'
    Invoke-FixtureGit @('tag','-a',$tag,'-m','Test release')

    $dirty = Join-Path $worktree 'README.md'
    [IO.File]::AppendAllText($dirty, 'Uncommitted edit.')
    ExpectFailure 'working tree changes'
    [IO.File]::WriteAllText($dirty, 'Second commit.')
    # Even an ignored source in the checkout must never reach the compiler or the ZIP.
    [IO.File]::WriteAllText((Join-Path $worktree 'deskpet\src\LocalOnly.cs'), '#error local-only source compiled')
    [IO.File]::WriteAllText((Join-Path $worktree 'local.key'), 'test marker')
    & $build -Release | Out-Null

    $archive = Join-Path $worktree ('releases\' + $tag)
    $name = 'ZhihuDeskPet-' + $tag
    $released = Join-Path $archive $name
    $zipPath = Join-Path $archive ('source-' + $tag + '.zip')
    $download = Join-Path $archive ($name+'-windows.zip')
    $exePath = Join-Path $released 'ZhihuDeskPet.exe'
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exePath))
    $reader = New-Object IO.StreamReader($assembly.GetManifestResourceStream('pet.persona'))
    try { if ($reader.ReadToEnd() -cne 'Fixture release persona.') { throw 'Wrong bundled persona.' } } finally { $reader.Dispose() }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $allHashes = Get-Content -Encoding UTF8 -LiteralPath (Join-Path $archive 'SHA256SUMS.txt')
    $checksums = $allHashes | ForEach-Object { $_.Replace(('  '+$name+'/'),'  ') }
    $portableZip = [IO.Compression.ZipFile]::OpenRead($download)
    try {
        $runtimeFiles = @(Get-ChildItem -LiteralPath $released -File -Recurse)
        if ($portableZip.Entries.Count -ne $runtimeFiles.Count -or !$portableZip.GetEntry('portable.ini') -or !$portableZip.GetEntry('intro.mp4') -or
            !$portableZip.GetEntry('ZhihuDeskPet.exe') -or $portableZip.Entries.FullName -match '(^|/)(data|branches|src|tests|docs|\.git)(/|$)|source-.*\.zip|\.key$|companion\.json$|desktop\.json$') {
            throw 'Download must contain only the pristine portable runtime.'
        }
        foreach ($entry in $portableZip.Entries) {
            $stream = $entry.Open()
            try { $entryHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
            if ($checksums -notcontains ($entryHash+'  '+$entry.FullName.Replace('\','/'))) { throw ('Download differs from runtime: '+$entry.FullName) }
        }
    } finally { $portableZip.Dispose() }
    $zip = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $sourceIntro = $zip.GetEntry('deskpet/media/intro.mp4')
        if (!$sourceIntro) { throw 'Missing tutorial film in tagged source.' }
        $stream = $sourceIntro.Open()
        try { $sourceIntroHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        if ($sourceIntroHash -ne $introHash -or (Get-FileHash -LiteralPath (Join-Path $released 'intro.mp4')).Hash -ne $introHash) {
            throw 'The portable tutorial film must match the bytes from the release tag.'
        }
        if (!$zip.GetEntry('deskpet/src/App.cs') -or !$zip.GetEntry('deskpet/resources/default-persona.md') -or $zip.GetEntry('private-draft.md') -or
            !$zip.GetEntry('deskpet/vendor/mood-tone/LICENSE.txt') -or
            !$zip.GetEntry('deskpet/art/motions/idle2.zip') -or !$zip.GetEntry('deskpet/art/idle.png') -or
            !$zip.GetEntry('deskpet/art/chillround/ChillRoundF.ttf') -or !$zip.GetEntry('deskpet/art/chillround/LICENSE.txt') -or
            !$zip.GetEntry('deskpet/art/fontqu-smile/Smile.ttf') -or !$zip.GetEntry('deskpet/art/fontqu-smile/LICENSE.txt') -or
            !$zip.GetEntry('deskpet/art/maoken-zhuyuan/Zhuyuan.ttf') -or !$zip.GetEntry('deskpet/art/maoken-zhuyuan/LICENSE.txt') -or
            !$zip.GetEntry('deskpet/art/851mkpop/851MkPOP.ttf') -or !$zip.GetEntry('deskpet/art/851mkpop/NOTICE.txt') -or
            !$zip.GetEntry('deskpet/art/notebook/sounds/paper-page.wav') -or !$zip.GetEntry('deskpet/art/notebook/sounds/NOTICE.txt') -or
            !$zip.GetEntry('deskpet/art/naikai/NaikaiLight.ttf') -or !$zip.GetEntry('deskpet/art/naikai/LICENSE.txt') -or
            !$zip.GetEntry('deskpet/art/notebook/sounds/mouse-click.wav') -or !$zip.GetEntry('deskpet/art/notebook/sounds/button-tap.wav') -or
            $zip.GetEntry('local.key') -or $zip.GetEntry('deskpet/src/LocalOnly.cs')) { throw 'Incorrect Git archive contents.' }
        foreach ($slug in @('kanshan-run','kanshan-fight')) {
            if (!$zip.GetEntry("deskpet/minigames/$slug/index.html")) { throw "Missing game in tagged source: $slug" }
        }
        $fixtureTracks = @(Get-ChildItem -LiteralPath $fixtureMusic -Filter '*.mp3' -File)
        $releasedTracks = @(Get-ChildItem -LiteralPath (Join-Path $released 'bgm') -Filter '*.mp3' -File)
        if (!$fixtureTracks.Count -or $releasedTracks.Count -ne $fixtureTracks.Count) { throw 'Packaged music inventory differs from source.' }
        foreach ($track in $fixtureTracks) {
            $file = 'bgm/' + $track.Name
            if (!$zip.GetEntry('deskpet/art/' + $file) -or
                [IO.File]::ReadAllText((Join-Path $released $file)) -cne ('tagged ' + $track.Name) -or
                $checksums -notcontains ((Get-FileHash -LiteralPath (Join-Path $released $file)).Hash + '  ' + $file)) {
                throw "Missing tagged music or checksum: $file"
            }
        }
        # Compare with the tagged bytes used by the build. Git can convert line endings when archiving.
        foreach ($entry in $zip.Entries) {
            if (!$entry.Name -or !$entry.FullName.StartsWith('deskpet/minigames/')) { continue }
            $gameAsset = $entry.FullName.Substring('deskpet/'.Length)
            $packagedAsset = Join-Path $released $gameAsset
            if ($entry.Name -like '*.test.cjs') {
                if (Test-Path -LiteralPath $packagedAsset) { throw "Packaged game test: $gameAsset" }
                continue
            }
            $stream = $entry.Open()
            try { $sourceHash = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
            if ((Get-FileHash -LiteralPath $packagedAsset).Hash -ne $sourceHash -or
                $checksums -notcontains ($sourceHash + '  ' + $gameAsset)) {
                throw "Missing or changed game asset: $gameAsset"
            }
        }
    } finally { $zip.Dispose() }
    foreach ($name in @('Microsoft.Web.WebView2.Wpf.dll','Microsoft.Web.WebView2.Core.dll','runtimes/win-x64/native/WebView2Loader.dll','runtimes/win-arm64/native/WebView2Loader.dll','runtimes/win-x86/native/WebView2Loader.dll','WebView2-LICENSE.txt','WebView2-NOTICE.txt')) {
        if ($checksums -notcontains ((Get-FileHash -LiteralPath (Join-Path $released $name)).Hash + '  ' + $name)) { throw "Missing WebView2 package asset $name" }
    }
    foreach ($document in @(@('LICENSE','LICENSE'), @('deskpet/docs/asset-licenses.md','ASSET-LICENSES.md'))) {
        $releaseFile = Join-Path $released $document[1]
        if ([IO.File]::ReadAllText($releaseFile).Replace("`r`n","`n") -cne
            [IO.File]::ReadAllText((Join-Path $repo $document[0])).Replace("`r`n","`n") -or
            $checksums -notcontains ((Get-FileHash -LiteralPath $releaseFile).Hash + '  ' + $document[1])) {
            throw ('Missing or changed release terms: ' + $document[1])
        }
    }
    foreach ($clip in Get-ChildItem -LiteralPath $fixtureMotions -Filter '*.zip') {
        $file = 'motions/' + $clip.Name
        if ([IO.File]::ReadAllText((Join-Path $released $file)) -cne ('tagged ' + $clip.Name)) { throw "Wrong tagged motion $file" }
        if ($checksums -notcontains ((Get-FileHash -LiteralPath (Join-Path $released $file)).Hash + '  ' + $file)) { throw "Missing pet motion $file" }
    }
    $fontLicense = Join-Path $released 'ChillRound-LICENSE.txt'
    $sourceLicense = [IO.File]::ReadAllText((Join-Path $pet 'art\chillround\LICENSE.txt'))
    if ([IO.File]::ReadAllText($fontLicense).Replace("`r`n","`n") -cne $sourceLicense.Replace("`r`n","`n")) {
        throw 'Released font license must match the distributed font.'
    }
    foreach ($path in @($exePath,$zipPath,$download,$fontLicense,(Join-Path $released 'FontQuSmile-LICENSE.txt'),(Join-Path $released 'MaokenZhuyuan-LICENSE.txt'),
        (Join-Path $released '851MkPOP-NOTICE.txt'),(Join-Path $released 'Kenney-Audio-NOTICE.txt'),(Join-Path $released 'mood-tone-LICENSE.txt'))) {
        $expected = (Get-FileHash -LiteralPath $path).Hash + '  ' + [IO.Path]::GetFileName($path)
        if ($checksums -notcontains $expected) { throw ('Checksum mismatch: ' + $path) }
    }
    ExpectFailure 'Version already archived'
    Write-Output 'Release tests passed: annotated tag, matching HEAD, clean linked worktree, tagged sources, hashes, immutable package.'
} finally {
    if ((Split-Path ([IO.Path]::GetFullPath($fixture))) -eq $tempRoot -and (Test-Path -LiteralPath $fixture)) {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
