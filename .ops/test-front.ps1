param([string]$Tag='shell')
$log=Join-Path (Get-Location) ".ops/$Tag.log"
& .\Builds\StarTide\StarTide.exe -tideQA -menuProbe -qaTag "$($Tag)_" -shots '1,3,5,7,9,11,13,17' -testFor 18 -logFile $log | Out-Null
$code=$LASTEXITCODE
Select-String -Path $log -Pattern 'QA |Tide |Error|Exception|Warning' | Select-Object -First 28 -ExpandProperty Line
if ($code) {throw "QA exit $code"}
