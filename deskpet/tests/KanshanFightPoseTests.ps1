$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assets = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-fight\assets'

function Measure-Pose([string]$name) {
    $bitmap = [Drawing.Bitmap]::new((Join-Path $assets ($name + '.png')))
    try {
        if ($bitmap.Width -ne 384 -or $bitmap.Height -ne 320) { throw "$name has a different sprite anchor." }
        $top = $bitmap.Height
        $bottom = 0
        $shins = $temple = $cheek = 0
        # Sample the opaque artwork on a two-pixel grid. The near and far paw
        # regions flank the eye and leave the large black nose out of the count.
        for ($y = 0; $y -lt $bitmap.Height; $y += 2) {
            for ($x = 0; $x -lt $bitmap.Width; $x += 2) {
                $p = $bitmap.GetPixel($x, $y)
                if ($p.A -le 160) { continue }
                if ($y -lt $top) { $top = $y }
                if ($y -gt $bottom) { $bottom = $y }
                if ($p.R -ge 94 -or $p.G -ge 94 -or $p.B -ge 94) { continue }
                if ($y -ge 283 -and $y -lt 314) { $shins++ }
                if ($x -ge 142 -and $x -lt 195 -and $y -ge 145 -and $y -lt 188) { $temple++ }
                if ($x -ge 227 -and $x -lt 262 -and $y -ge 155 -and $y -lt 196) { $cheek++ }
            }
        }
        # Count paw-width runs just above the floor. The hanging sash can
        # cross this row between the two planted feet in the low guard.
        $feet = $widest = $run = 0
        for ($x = 0; $x -lt $bitmap.Width; $x++) {
            $p = $bitmap.GetPixel($x, 310)
            if ($p.A -gt 160 -and $p.R -lt 94 -and $p.G -lt 94 -and $p.B -lt 94) {
                $run++
            } else {
                if ($run -ge 22) { $feet++ }
                $widest = [Math]::Max($run, $widest)
                $run = 0
            }
        }
        if ($bottom -lt 314 -or $bottom -gt 318) { throw "$name missed the common floor." }
        return [pscustomobject]@{ Top = $top; Shins = $shins; Temple = $temple; Cheek = $cheek; Feet = $feet; Widest = $widest }
    } finally { $bitmap.Dispose() }
}

foreach ($fighter in 'hero','rival') {
    $idle = Measure-Pose "$fighter-idle"
    $low = Measure-Pose "$fighter-low"
    $guard = Measure-Pose "$fighter-crouch"
    if ($guard.Top -lt $idle.Top + 36 -or [Math]::Abs($low.Top - $guard.Top) -gt 18 -or $guard.Feet -ne 2) {
        throw "$fighter must stay in the planted squat when guarding or countering low."
    }
    if ($guard.Temple -lt $low.Temple + 125 -or $guard.Cheek -lt $low.Cheek + 80) {
        throw "$fighter must raise two distinct dark paws to cover the head."
    }
    for ($i = 1; $i -le 4; $i++) {
        $walk = Measure-Pose "$fighter-walk$i"
        $expectedFeet = 1 + ($i % 2)
        if ($walk.Feet -ne $expectedFeet -or $walk.Shins -lt .73 * $idle.Shins -or $walk.Widest -lt .62 * $idle.Widest) {
            throw "$fighter stride $i must keep a broad planted paw and the leg mass of the idle model."
        }
    }
}
Write-Output 'Kanshan Fight pose tests passed (both guards and all eight walking cels).'
