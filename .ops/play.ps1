param([string]$Tag="play",[string]$Shots="1,3",[int]$Duration=4,[string]$Options="-seed 17",[int]$Width=1280,[int]$Height=720)
$ErrorActionPreference="Stop"
$log=Join-Path (Get-Location) ".ops/$Tag.log"
$extra=$Options.Split(' ',[StringSplitOptions]::RemoveEmptyEntries)
& '.\Builds\StarTide\StarTide.exe' -screen-fullscreen 0 -screen-width $Width -screen-height $Height -tideQA -qaTag "$($Tag)_" -shots $Shots -testFor $Duration @extra -logFile $log | Out-Null
$code=$LASTEXITCODE
Select-String -Path $log -Pattern "QA |Tide |Error|Exception|Warning" | Select-Object -First 25 -ExpandProperty Line
Get-ChildItem "Captures/$($Tag)_*.png" | Format-Table Name,Length
if ($code) {throw "Player exit $code"}
