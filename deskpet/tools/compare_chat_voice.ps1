# Run once per build in a fresh Windows PowerShell 5.1 process. Makes four paid chat requests.
param([Parameter(Mandatory=$true)][string]$ApplicationPath)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$root = Split-Path $project -Parent
$exe = (Resolve-Path -LiteralPath $ApplicationPath).ProviderPath
if (-not ($exe.StartsWith((Join-Path $root 'releases\'), [StringComparison]::OrdinalIgnoreCase) -or
    $exe.StartsWith((Join-Path $project 'dist\'), [StringComparison]::OrdinalIgnoreCase)) -or
    ([IO.Path]::GetFileName($exe) -notmatch '^ZhihuDeskPet(?:-v\d+\.\d+\.\d+)?\.exe$')) {
    throw 'Select a deskpet build or release from this project.'
}
$config = Join-Path $root 'data\companion.json'

# Project the official provider fields only. Never copy a saved persona, conversation or account.
$saved = Get-Content -LiteralPath $config -Raw -Encoding UTF8 | ConvertFrom-Json
$official = @('https://api.deepseek.com', 'https://api.deepseek.com/v1',
    'https://api.deepseek.com/chat/completions', 'https://api.deepseek.com/v1/chat/completions')
$candidates = @($saved.Apis | Where-Object {
    $_.ProtectedKey -and $_.BaseUrl -and $official -contains $_.BaseUrl.TrimEnd('/') -and $_.Model -match '^deepseek-[a-zA-Z0-9._-]+$'
})
if ($candidates.Count -eq 0) { throw 'No configured official DeepSeek profile is available.' }
$profile = $candidates | Where-Object { $_.Id -eq $saved.ApiId } | Select-Object -First 1
if ($null -eq $profile) { $profile = $candidates[0] }
$saved = $null
$candidates = $null
$version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
$dest = Join-Path $project ('dist\voice-comparison\' + $version + '-' + [Guid]::NewGuid().ToString('N'))
$fixture = Join-Path $dest 'session'
$store = Join-Path $fixture 'companion.json'
$report = Join-Path $dest 'transcript.json'
$prompts = @(
    '社团海报总算印出来了！折腾到第五版，标题一个字也没糊。',
    '结果贴上墙才发现，我把海报上的箭头画反了。先让我笑一会儿。',
    '说个正经的：图片宽 1200 像素，印成 10 英寸宽，实际是多少 PPI？要达到 300 PPI，至少得多少像素？把怎么算的也写一下。',
    '我在记对照笔记。请只原样复述这句话，包括标点：感谢你的分享！'
)

$null = New-Item -ItemType Directory -Path $fixture
try {
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
    $stream = $assembly.GetManifestResourceStream('pet.persona')
    $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
    try { $persona = $reader.ReadToEnd() } finally { $reader.Dispose() }
    $type = $assembly.GetType('ZhihuPet.CompanionService', $true)
    $constructor = $type.GetConstructor([type[]]@([string], [string]))
    $service = $constructor.Invoke(@([string]$persona, [string]$fixture))
    if ($service.History.Count -ne 0) { throw 'Unexpected nonempty comparison session.' }

    # The app decrypts the provider credential through its usual Windows account-bound path.
    $empty = Get-Content -LiteralPath $store -Raw -Encoding UTF8 | ConvertFrom-Json
    $selected = $empty.Apis | Where-Object { $_.Id -eq $empty.ApiId }
    $selected.BaseUrl = 'https://api.deepseek.com'
    $selected.Model = $profile.Model
    $selected.ProtectedKey = $profile.ProtectedKey
    [IO.File]::WriteAllText($store, (ConvertTo-Json $empty -Depth 8), [Text.Encoding]::UTF8)
    $empty = $null
    $profile = $null
    $selected = $null

    $result = [ordered]@{ version = $version; model = $service.ActiveProfile.Model; messages = @() }
    foreach ($prompt in $prompts) {
        $answer = $service.SendAsync($prompt, [Threading.CancellationToken]::None).GetAwaiter().GetResult()
        $result.messages += [ordered]@{ user = $prompt; assistant = $answer }
        [IO.File]::WriteAllText($report, (ConvertTo-Json $result -Depth 5), [Text.Encoding]::UTF8)
        Write-Output ('Completed turn ' + $result.messages.Count + ' of ' + $prompts.Count)
    }
    Write-Output $report
}
finally {
    # Remove the temporary encrypted credential even if a live request failed.
    [IO.File]::Delete($store)
    [IO.Directory]::Delete($fixture)
}
