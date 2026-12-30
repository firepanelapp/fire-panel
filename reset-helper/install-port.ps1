# Installs or renews the port helper for Fire Panel (WinUSB only). Needs admin rights, runs hidden. Undo: install-port.ps1 -Remove
param([string]$Sum, [string]$Note, [switch]$Remove)
$ErrorActionPreference = 'Stop'; $to = "$env:ProgramFiles\Fire Panel Reset"; $exe = "$to\PortHelper.exe"; $task = 'Fire Panel Port'
function Quit-Helper { Stop-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue; Get-Process PortHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force; Start-Sleep -Milliseconds 500 }
try {
    if ($Remove) { Quit-Helper; Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue; foreach ($n in 'PortHelper.exe','port.log','port.log.old') { if (Test-Path -LiteralPath "$to\$n") { Remove-Item -LiteralPath "$to\$n" -Force } }; Set-Content $Note 'removed'; exit 0 }
    if (-not (Test-Path -LiteralPath $to)) { throw 'the reset helper is not installed' }
    if ((Get-FileHash -LiteralPath "$PSScriptRoot\PortHelper.exe").Hash -ne $Sum) { throw 'not the checked file' }
    Quit-Helper; Copy-Item -LiteralPath "$PSScriptRoot\PortHelper.exe" $exe -Force; if ((Get-FileHash -LiteralPath $exe).Hash -ne $Sum) { throw 'copy differs' }
    $r = Start-Process $exe '--check' -PassThru -WindowStyle Hidden; $null = $r.Handle; if (-not $r.WaitForExit(15000)) { $r.Kill(); throw 'the check took too long' }; $found = $r.ExitCode
    $do = New-ScheduledTaskAction -Execute $exe -Argument '--wait' -WorkingDirectory $to
    $who = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
    $how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -Priority 4
    Register-ScheduledTask -TaskName $task -Action $do -Principal $who -Settings $how -Force -Description 'Started by Fire Panel. Switches the USB port of the Fire Panel screen on again when the PC has switched it off. Touches no other device.' | Out-Null
    Set-Content $Note "installed, check $found (0 is fine), task $((Get-ScheduledTask -TaskName $task).State)"; exit 0
} catch { Set-Content $Note "failed: $($_.Exception.Message)"; exit 13 }
