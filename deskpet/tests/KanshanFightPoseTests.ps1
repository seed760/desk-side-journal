$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$assets = Join-Path (Split-Path $PSScriptRoot) 'minigames\kanshan-fight\assets'

function Measure-Pose([string]$name) {
    $bitmap = [Drawing.Bitmap]::new((Join-Path $assets ($name + '.png')))
    try {
        if ($bitmap.Width -ne 384 -or $bitmap.Height -ne 320) { throw "$name has a different sprite anchor." }
        $top = $bitmap.Height
        $bottom = 0
        $shins = $nearPaw = 0
        $noseRowSum = $nosePixels = 0
        # Sample the near paw against the pale cheek. The far paw is partially
        # hidden by the muzzle in the reference art.
        $cover = [Collections.Generic.HashSet[int]]::new()
        for ($y = 0; $y -lt $bitmap.Height; $y += 2) {
            for ($x = 0; $x -lt $bitmap.Width; $x += 2) {
                $p = $bitmap.GetPixel($x, $y)
                if ($p.A -le 160) { continue }
                if ($y -lt $top) { $top = $y }
                if ($y -gt $bottom) { $bottom = $y }
                if ($p.R -ge 94 -or $p.G -ge 94 -or $p.B -ge 94) { continue }
                if ($y -ge 283 -and $y -lt 314) { $shins++ }
                if ($x -ge 174 -and $x -lt 222 -and $y -ge 168 -and $y -lt 230) { $nearPaw++ }
                if ($x -ge 260 -and $y -ge 128 -and $y -lt 232) { $nosePixels++; $noseRowSum += $y }
                if ($x -ge 144 -and $x -lt 265 -and $y -ge 154 -and $y -lt 246) {
                    $null = $cover.Add($y * $bitmap.Width + $x)
                }
            }
        }
        # Count paw-width runs just above the floor. The hanging sash can
        # cross this row between the two planted feet in the low guard.
        $soles = [Collections.Generic.List[int]]::new()
        $widest = $run = 0
        for ($x = 0; $x -lt $bitmap.Width; $x++) {
            $p = $bitmap.GetPixel($x, 310)
            if ($p.A -gt 160 -and $p.R -lt 94 -and $p.G -lt 94 -and $p.B -lt 94) {
                $run++
            } else {
                if ($run -ge 22) { $soles.Add($x - [int]($run / 2)) }
                $widest = [Math]::Max($run, $widest)
                $run = 0
            }
        }
        if ($bottom -lt 314 -or $bottom -gt 318) { throw "$name missed the common floor." }
        return [pscustomobject]@{
            Top = $top; Shins = $shins; NearPaw = $nearPaw; Cover = $cover
            NoseY = $noseRowSum / [Math]::Max(1, $nosePixels); Soles = $soles; Widest = $widest
        }
    } finally { $bitmap.Dispose() }
}

foreach ($fighter in 'hero','rival') {
    $idle = Measure-Pose "$fighter-idle"
    $low = Measure-Pose "$fighter-low"
    $guard = Measure-Pose "$fighter-crouch"
    if ($guard.Top -lt $idle.Top + 36 -or [Math]::Abs($low.Top - $guard.Top) -gt 18 -or $guard.Soles.Count -ne 2) {
        throw "$fighter must stay in the planted squat when guarding or countering low."
    }
    if ($guard.NearPaw -lt $low.NearPaw + 125) {
        throw "$fighter must have a visible paw beside the cheek when holding guard."
    }
    $seenPoses = @($guard)
    foreach ($phase in 'guard-raise','guard-impact') {
        $pose = Measure-Pose "$fighter-$phase"
        if ($pose.Top -lt $idle.Top + 30 -or $pose.Soles.Count -ne 2) { throw "$fighter $phase left the squat." }
        if (($phase -eq 'guard-raise' -and $pose.NoseY -gt $guard.NoseY - 2) -or
            ($phase -eq 'guard-impact' -and $pose.NoseY -lt $guard.NoseY + 2)) {
            throw "$fighter must tuck the muzzle progressively from raising guard to absorbing the blow."
        }
        for ($foot = 0; $foot -lt 2; $foot++) {
            if ([Math]::Abs($pose.Soles[$foot] - $guard.Soles[$foot]) -gt 4) {
                throw "$fighter $phase shifted a planted foot."
            }
        }
        foreach ($previous in $seenPoses) {
            $changed = [Collections.Generic.HashSet[int]]::new($pose.Cover)
            $changed.SymmetricExceptWith($previous.Cover)
            if ($changed.Count -lt 60) { throw "$fighter $phase lacks distinct movement around the guarding arm." }
        }
        $seenPoses += $pose
    }
    for ($i = 1; $i -le 4; $i++) {
        $walk = Measure-Pose "$fighter-walk$i"
        $expectedFeet = 1 + ($i % 2)
        if ($walk.Soles.Count -ne $expectedFeet -or $walk.Shins -lt .73 * $idle.Shins -or $walk.Widest -lt .62 * $idle.Widest) {
            throw "$fighter stride $i must keep a broad planted paw and the leg mass of the idle model."
        }
    }
}
Write-Output 'Kanshan Fight pose tests passed (six guard cels and all eight walking cels).'
