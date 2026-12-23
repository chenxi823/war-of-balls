param([string]$File)
$shot = [System.Drawing.Bitmap]::new((Resolve-Path -LiteralPath $File).Path)
try {
    $scale = [Math]::Min($shot.Width/852, $shot.Height/480)
    $mid = [int]($shot.Height/2 - $scale*8)
    $passed=0
    foreach ($pos in 114,322,530,738) {
        $col=[int]($shot.Width/2 + ($pos-426)*$scale)
        $tinted=0
        foreach ($x in ($col-3)..($col+3)) {
            foreach ($y in ($mid-3)..($mid+3)) {
                $c=$shot.GetPixel($x,$y)
                if ([Math]::Max($c.R,[Math]::Max($c.G,$c.B)) - [Math]::Min($c.R,[Math]::Min($c.G,$c.B)) -gt 24) { $tinted++ }
            }
        }
        Write-Output "Radar ($col,$mid) $tinted/49 colored samples"
        if ($tinted -ge 20) {$passed++}
    }
    if ($passed -lt 4) { throw "$passed/4 radar centers filled" }
} finally { $shot.Dispose() }
