param([string]$Tag="build",[string]$Method="TideBuild.Windows")
$ErrorActionPreference="Stop"
$root=Get-Location
$log=Join-Path $root ".ops/$Tag.log"
$exe="C:/Program Files/Unity/Hub/Editor/6000.5.7f1/Editor/Unity.exe"
$proc=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList "-batchmode -quit -projectPath `"$root`" -executeMethod $Method -logFile `"$log`"" -PassThru
if (!$proc.WaitForExit(300000)) {throw "Timeout $($proc.Id)"}
Select-String -Path $log -Pattern 'error CS|warning CS|error [0-9]|TideChecks:|Windows x64 Mono build|Build completed|Aborting batchmode|Build failed|Exiting batchmode|error building' | Select-Object -Last 18 -ExpandProperty Line
if ($proc.ExitCode) {throw "Editor exit $($proc.ExitCode)"}
