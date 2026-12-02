$ErrorActionPreference = 'Stop'
$game = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-fight'
& node --test (Join-Path $game 'engine.test.cjs') (Join-Path $game 'wallet.test.cjs') (Join-Path $game 'arena.test.cjs') (Join-Path $game 'controls.test.cjs')
if ($LASTEXITCODE -ne 0) { throw 'Kanshan Fight tests failed.' }
