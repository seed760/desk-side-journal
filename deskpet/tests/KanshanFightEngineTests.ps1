$ErrorActionPreference = 'Stop'
$game = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-fight'
$suites = 'engine.test.cjs', 'wallet.test.cjs', 'arena.test.cjs', 'controls.test.cjs', 'audio.test.cjs'
$testFiles = $suites | ForEach-Object { Join-Path $game $_ }
& node --test @testFiles
if ($LASTEXITCODE -ne 0) { throw 'Kanshan Fight tests failed.' }
