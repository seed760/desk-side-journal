$ErrorActionPreference = 'Stop'
$suite = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-run\engine.test.cjs'
& node --test $suite
if ($LASTEXITCODE -ne 0) { throw 'Kanshan Run engine tests failed.' }
