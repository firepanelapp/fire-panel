# Installs the screen reset for Fire Panel. Needs one admin approval. Undo with uninstall-reset.ps1.
# It 1) copies one file to Program Files and checks it, 2) lets it find the screen without changing anything,
# 3) only if that worked, adds one Task Scheduler entry without an automatic start. No driver.
# If anything fails it removes only what this run added. Exit codes: 0 fine, 10 something is already there,
# 11 not the checked file, 12 the check took too long, 20 and up the check failed, 13 anything else.
param([Parameter(Mandatory)][ValidatePattern('^[0-9A-F]{64}$')][string]$Sum)
$ErrorActionPreference = 'Stop'; $to = "$env:ProgramFiles\Fire Panel Reset"; $from = "$PSScriptRoot\FirePanelReset.exe"; $task = 'Fire Panel Reset'
if ((Test-Path -LiteralPath $to) -or (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue)) { exit 10 }
$code = 13; $made = $false; $added = $false
try {
    $dir = New-Item -ItemType Directory $to; $made = $true
    if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'link' }
    Copy-Item -LiteralPath $from "$to\FirePanelReset.exe"; if ((Get-FileHash -LiteralPath "$to\FirePanelReset.exe" -Algorithm SHA256).Hash -ne $Sum) { $code = 11; throw 'hash' }
    $r = Start-Process "$to\FirePanelReset.exe" '--check' -PassThru -WindowStyle Hidden; $null = $r.Handle
    if (-not $r.WaitForExit(15000)) { $r.Kill(); $code = 12; throw 'slow' }
    if ($r.ExitCode -ne 0) { $code = 20 + [math]::Abs($r.ExitCode % 100); throw 'check' }
    $do = New-ScheduledTaskAction -Execute "$to\FirePanelReset.exe" -Argument '--reset' -WorkingDirectory $to
    $who = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
    $how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::FromMinutes(4)) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $task -Action $do -Principal $who -Settings $how -Description 'On demand only. Switches the Fire Panel screen off and on again in Windows after a full freeze. Touches no other device.' | Out-Null; $added = $true
    exit 0
} catch {
    if ($added) { Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue }
    if ($made) { Start-Sleep 1; Remove-Item -LiteralPath "$to\FirePanelReset.exe" -Force -ErrorAction SilentlyContinue; if (-not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force } }
    exit $code
}
