param([string]$Tag="build",[string]$Method="TideBuild.Windows",[ValidateRange(1,2147483)][int]$TimeoutSeconds=1200)
$ErrorActionPreference="Stop"
$root=Get-Location
$log=Join-Path $root ".ops/$Tag.log"
$exe="C:/Program Files/Unity/Hub/Editor/6000.5.7f1/Editor/Unity.exe"
$proc=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList "-batchmode -quit -projectPath `"$root`" -executeMethod $Method -logFile `"$log`"" -PassThru
if (!$proc.WaitForExit($TimeoutSeconds * 1000)) {throw "Unity is still running after $TimeoutSeconds s (PID $($proc.Id)). See $log"}
Select-String -Path $log -Pattern 'error CS|warning CS|error [0-9]|shader (error|warning)|TideChecks:|Windows x64 Mono build|Build completed|Aborting batchmode|Build failed|Exiting batchmode|error building' | Select-Object -Last 22 -ExpandProperty Line
if ($proc.ExitCode) {throw "Editor exit $($proc.ExitCode)"}
# Unity can report a successful player build with a broken Resources shader.
if (Select-String -LiteralPath $log -Pattern 'shader error' -Quiet) {throw "Shader compilation failed. See $log"}
