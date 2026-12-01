$ErrorActionPreference = 'Stop'
$suite = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-run\engine.test.cjs'
& node --test $suite
if ($LASTEXITCODE -ne 0) { throw 'Kanshan Run engine tests failed.' }

# A magenta-matte export can look correct in the art editor and still show a
# colored box on the snow. Check the actual PNG reduced to game scale.
Add-Type -AssemblyName System.Drawing
function Test-SprintStudy([string]$study) {
    $source = [System.Drawing.Bitmap]::new($study)
    try {
        $width = [int][Math]::Round(80 * $source.Width / $source.Height)
        $icon = [System.Drawing.Bitmap]::new($source, $width, 80)
        try {
            $visible = 0
            $clear = 0
            for ($y = 0; $y -lt $icon.Height; $y++) {
                for ($x = 0; $x -lt $icon.Width; $x++) {
                    $pixel = $icon.GetPixel($x, $y)
                    if ($pixel.A -le 4) { $clear++; continue }
                    if ($pixel.A -gt 160) { $visible++ }
                    if ($pixel.A -ge 50 -and [Math]::Min($pixel.R, $pixel.B) -gt $pixel.G + 45) {
                        throw 'Pink matte visible on the sprint silhouette at game scale.'
                    }
                }
            }
            $area = $width * 80
            if ($visible -lt $area * 0.2 -or $clear -lt $area * 0.2) {
                throw 'The sprint pose must retain both its figure and its transparent surround.'
            }
        } finally { $icon.Dispose() }
    } finally { $source.Dispose() }
}

foreach ($name in @('sprint-v2.png', 'sprint-v3.png')) {
    Test-SprintStudy (Join-Path (Split-Path $suite) ('assets\studies\' + $name))
}

# Check the deployed character at game scale so empty cells, an old atlas, and
# crouch poses tall enough to overlap a low bird are caught by the regression.
$atlas = [System.Drawing.Bitmap]::new((Join-Path (Split-Path $suite) 'assets\kanshan.png'))
try {
    if ($atlas.Width -ne 13 * 240 -or $atlas.Height -ne 280) { throw 'Expected 13 character poses.' }
    $footprints = [System.Collections.Generic.HashSet[string]]::new()
    $runningArea = 0
    for ($i = 0; $i -lt 13; $i++) {
        $rect = [System.Drawing.Rectangle]::new($i * 240, 0, 240, 280)
        $cell = $atlas.Clone($rect, $atlas.PixelFormat)
        try {
            $icon = [System.Drawing.Bitmap]::new($cell, 84, 98)
            try {
                $footprint = [Text.StringBuilder]::new()
                $lowest = -1
                $highest = $icon.Height
                $area = 0
                for ($y = 0; $y -lt $icon.Height; $y++) {
                    for ($x = 0; $x -lt $icon.Width; $x++) {
                        $solid = $icon.GetPixel($x, $y).A -ge 128
                        if ($solid) {
                            $area++
                            if ($x -eq 0 -or $x -eq $icon.Width - 1 -or $y -eq 0 -or $y -eq $icon.Height - 1) {
                                throw "Character pose $i is clipped at its cell boundary."
                            }
                            $highest = [Math]::Min($highest, $y)
                            $lowest = $y
                        }
                        $null = $footprint.Append([int]$solid)
                    }
                }
                if ($lowest -lt 0 -or !$footprints.Add($footprint.ToString())) { throw "Empty or repeated character pose $i." }
                if ($i -eq 0) { $runningArea = $area }
                if ($i -ge 11) {
                    $heightAboveGround = 97 - $highest
                    if ($area -lt 0.65 * $runningArea -or $heightAboveGround -lt 48 -or $heightAboveGround -ge 55 -or $lowest -lt 94) {
                        throw "Crouch pose $i must keep Kanshan's bulk, with his feet on the ground and his ears below the bird."
                    }
                }
            } finally { $icon.Dispose() }
        } finally { $cell.Dispose() }
    }
} finally { $atlas.Dispose() }
