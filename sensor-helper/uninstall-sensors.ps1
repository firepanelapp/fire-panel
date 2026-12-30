# Removes the sensor helper again. Needs one admin approval. Fire Panel then shows -- for CPU temperature.
# Removes only the files this helper brought, and the folder only if it is then empty.
$to = "$env:ProgramFiles\Fire Panel Sensors"; $task = Get-ScheduledTask -TaskName 'Fire Panel Sensors' -ErrorAction SilentlyContinue
if ($task -and $task.Actions[0].Execute -eq "$to\SensorHelper.exe") { $task | Stop-ScheduledTask; $task | Unregister-ScheduledTask -Confirm:$false }
Get-Process SensorHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$to\SensorHelper.exe" } | Stop-Process -Force
Start-Sleep 1
foreach ($n in 'BlackSharp.Core.dll','DiskInfoToolkit.dll','HidSharp.dll','LibreHardwareMonitorLib.dll','RAMSPDToolkit-NDD.dll','SensorHelper.exe','SensorHelper.exe.config','System.Buffers.dll','System.Memory.dll','System.Numerics.Vectors.dll','System.Runtime.CompilerServices.Unsafe.dll','probe.txt') { Remove-Item -LiteralPath "$to\$n" -Force -ErrorAction SilentlyContinue }
if ((Test-Path -LiteralPath $to) -and -not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force }
