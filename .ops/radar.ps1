param([string]$File,[ValidateRange(0,3)][int[]]$Teams=@(0,1,2,3))
$shot = [System.Drawing.Bitmap]::new((Resolve-Path -LiteralPath $File).Path)
try {
    $scale = [Math]::Min($shot.Width/852, $shot.Height/480)
    # DrawRadarPage uses y=247 on the 852 by 480 reference canvas.
    $mid = [int]($shot.Height/2 + $scale*7)
    $passed=0
    foreach ($team in $Teams) {
        $pos=114+208*$team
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
    if ($passed -lt $Teams.Count) { throw "$passed/$($Teams.Count) radar centers filled" }
} finally { $shot.Dispose() }
