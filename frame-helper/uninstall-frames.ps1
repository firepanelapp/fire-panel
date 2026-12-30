# Removes the frame counter again. Needs one admin approval. Fire Panel then shows -- for FPS.
$to = "$env:ProgramFiles\Fire Panel Frames"; $task = Get-ScheduledTask -TaskName 'Fire Panel Frames' -ErrorAction SilentlyContinue
if ($task -and $task.Actions[0].Execute -eq "$to\FrameHelper.exe") { $task | Stop-ScheduledTask; $task | Unregister-ScheduledTask -Confirm:$false }
Get-Process FrameHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$to\FrameHelper.exe" } | Stop-Process -Force
Start-Sleep 1; & "$env:SystemRoot\System32\logman.exe" stop 'Fire Panel Frames' -ets | Out-Null
foreach ($n in 'FrameHelper.exe', 'probe.txt') { Remove-Item -LiteralPath "$to\$n" -Force -ErrorAction SilentlyContinue }
if ((Test-Path -LiteralPath $to) -and -not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force }
