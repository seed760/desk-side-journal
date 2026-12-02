# Keep the user-facing inventory aligned with the release, including inside the tagged source archive.
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$doc = Join-Path $project 'docs/model-usage.md'
$report = [IO.File]::ReadAllText($doc)
$settings = [IO.File]::ReadAllText((Join-Path $project 'src/ReleaseInfo.cs'))
$version = [regex]::Match($settings, 'const string Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
if (!$version -or !($report -match ('(?m)^<!-- release: v' + [regex]::Escape($version) + ' -->\r?$'))) {
    throw 'Review docs/model-usage.md for this release and update its version marker.'
}
foreach ($match in [regex]::Matches($report, '\]\((\.\./(?:src|tests)/[^)#]+)\)')) {
    $target = Join-Path (Split-Path $doc) $match.Groups[1].Value
    if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw ('Missing inventory source: ' + $target) }
}
Write-Output "Model usage inventory matches v$version and its code references resolve."
