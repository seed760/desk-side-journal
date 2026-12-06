# Keep the user-facing inventory aligned with the release, including inside the tagged source archive.
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$root = Split-Path $project
$homePage = [IO.File]::ReadAllText((Join-Path $root 'README.md'))
# The same page ships in the source archive and renders on GitHub. Follow both a
# thumbnail and its full-size link, and check the explicit table-of-contents anchors.
foreach ($link in [regex]::Matches($homePage, '\]\(([^)]+)\)')) {
    $destination = $link.Groups[1].Value
    if ($destination -match '^https?://') { continue }
    if ($destination -match '^/|^[a-zA-Z]+:|\\') {
        throw "The project homepage needs a repository-relative link: $destination"
    }
    $parts = $destination -split '#', 2
    $linkedText = $homePage
    if ($parts[0]) {
        $path = Join-Path $root $parts[0]
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing homepage link: $destination" }
        if ($parts.Count -eq 2) { $linkedText = [IO.File]::ReadAllText($path) }
    }
    if ($parts.Count -eq 2) {
        $anchor = '<a\s+(?:id|name)=["'']' + [regex]::Escape($parts[1]) + '["''][^>]*>'
        if ([regex]::Matches($linkedText, $anchor).Count -ne 1) { throw "Missing or duplicate homepage anchor: $destination" }
    }
}
$doc = Join-Path $project 'docs/model-usage.md'
$report = [IO.File]::ReadAllText($doc)
$settings = [IO.File]::ReadAllText((Join-Path $project 'src/ReleaseInfo.cs'))
$version = [regex]::Match($settings, 'const string Version = "(\d+\.\d+\.\d+)"').Groups[1].Value
if (!$version -or !($report -match ('(?m)^<!-- release: v' + [regex]::Escape($version) + ' -->\r?$'))) {
    throw 'Review docs/model-usage.md for this release and update its version marker.'
}
$roadmap = [IO.File]::ReadAllText((Join-Path (Split-Path $doc) 'companion-roadmap.md'))
foreach ($name in @('model-usage.md', 'companion-roadmap.md', 'memory-and-recall.md', 'memory-plugin-comparison.md', 'agreement-and-compaction.md', 'asset-licenses.md')) {
    $path = Join-Path (Split-Path $doc) $name
    $markdown = [IO.File]::ReadAllText($path)
    foreach ($match in [regex]::Matches($markdown, '\]\((?![a-zA-Z][a-zA-Z0-9+.-]*:|#)([^)#]+)(?:#[^)]*)?\)')) {
        $target = Join-Path (Split-Path $path) $match.Groups[1].Value
        if (!(Test-Path -LiteralPath $target -PathType Leaf)) { throw ('Missing link from ' + $name + ': ' + $target) }
    }
    # Guides link to individual design proposals. Catch links whose file exists but section moved.
    $roadmapLink = if ($name -eq 'companion-roadmap.md') { '(?:companion-roadmap\.md)?' } else { 'companion-roadmap\.md' }
    foreach ($match in [regex]::Matches($markdown, '\]\(' + $roadmapLink + '#([a-z0-9-]+-plan)\)')) {
        $anchor = $match.Groups[1].Value
        $declaration = '<a\s+(?:id|name)=["'']' + [regex]::Escape($anchor) + '["''][^>]*>'
        if ([regex]::Matches($roadmap, $declaration).Count -ne 1) {
            throw "Expected one roadmap section for the link from $name to #$anchor."
        }
    }
}

# Task numbers are used to assign work. Every index entry must lead to one section in the same order.
$index = [regex]::Match($roadmap, '(?m)(?:^\|[ \t]*[0-9]+[ \t]*\|[^\r\n]*\r?\n)+').Value
$listed = @([regex]::Matches($index, '(?m)^\|[ \t]*([0-9]+)[ \t]*\|') | ForEach-Object { $_.Groups[1].Value })
$sections = @([regex]::Matches($roadmap, '(?m)^##[ \t]+([0-9]+)[^\S\r\n]+') | ForEach-Object { $_.Groups[1].Value })
if (!$listed.Count -or ($listed -join ',') -ne ($sections -join ',') -or (@($listed | Select-Object -Unique).Count -ne $listed.Count)) {
    throw 'Roadmap task numbers in the index must match unique numbered sections.'
}

$diaryTask = [regex]::Match($roadmap, '(?ms)^##[ \t]+11[^\S\r\n]+.*?(?=^##[ \t]+|\z)').Value
$diarySections = @{
    'memory-plugin-comparison.md' = @('diary-writing', 'diary-recall', 'diary-revision', 'diary-screening', 'diary-forgetting')
    'memory-and-recall.md' = @('current-compaction')
}
foreach ($name in $diarySections.Keys) {
    $markdown = [IO.File]::ReadAllText((Join-Path (Split-Path $doc) $name))
    $linkPattern = '\]\(' + [regex]::Escape($name) + '#((?:diary-|current-)[^\s)]+)\)'
    $fragments = @([regex]::Matches($diaryTask, $linkPattern) | ForEach-Object { $_.Groups[1].Value })
    foreach ($anchor in $diarySections[$name]) {
        if ($fragments -cnotcontains $anchor) { throw "Roadmap task 11 needs its link to $name#$anchor." }
    }
    foreach ($anchor in ($fragments | Select-Object -Unique)) {
        $declaration = '<a\s+(?:id|name)=["'']' + [regex]::Escape($anchor) + '["''][^>]*>'
        if ([regex]::Matches($markdown, $declaration).Count -ne 1) { throw "Expected one section anchor: $name#$anchor" }
    }
}
Write-Output "Model usage inventory matches v$version. Document links and $($listed.Count) roadmap task numbers resolve."
