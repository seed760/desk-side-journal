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
