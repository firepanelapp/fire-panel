# Installs the read-only frame counter. Needs one admin approval. Undo with uninstall-frames.ps1.
# It 1) copies one file to Program Files and checks it, 2) lets it count its own test pictures for 6 seconds,
# 3) only if that worked, adds one Task Scheduler entry without an automatic start. No driver, nothing touches a game.
# If anything fails it removes only what this run added. Exit codes: 0 fine, 10 something is already there,
# 11 not the checked file, 12 the check took too long, 20 and up the check failed, 13 anything else.
$ErrorActionPreference = 'Stop'; $to = "$env:ProgramFiles\Fire Panel Frames"; $from = "$PSScriptRoot\files\FrameHelper.exe"; $task = 'Fire Panel Frames'
$sum = 'D23A732E9E1EE515FFCC7AD6D1EE0662075A64A44290A310F151687D8117B863'
if ((Test-Path -LiteralPath $to) -or (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue)) { exit 10 }
$code = 13; $made = $false; $added = $false
try {
    $dir = New-Item -ItemType Directory $to; $made = $true
    if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'link' }
    Copy-Item -LiteralPath $from "$to\FrameHelper.exe"; if ((Get-FileHash -LiteralPath "$to\FrameHelper.exe" -Algorithm SHA256).Hash -ne $sum) { $code = 11; throw 'hash' }
    $r = Start-Process "$to\FrameHelper.exe" '--probe' -PassThru -NoNewWindow -RedirectStandardOutput "$to\probe.txt"; $null = $r.Handle
    if (-not $r.WaitForExit(30000)) { $r.Kill(); $code = 12; throw 'slow' }
    if ($r.ExitCode -ne 0) { $code = 20 + [math]::Abs($r.ExitCode % 100); throw 'probe' }
    $do = New-ScheduledTaskAction -Execute "$to\FrameHelper.exe" -Argument '--serve' -WorkingDirectory $to
    $who = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
    $how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $task -Action $do -Principal $who -Settings $how -Description 'Shares the frame rate of the game in front with Fire Panel. Read only.' | Out-Null; $added = $true
    exit 0
} catch {
    if ($added) { Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue }
    if ($made) { Start-Sleep 1; foreach ($n in 'FrameHelper.exe', 'probe.txt') { Remove-Item -LiteralPath "$to\$n" -Force -ErrorAction SilentlyContinue }; if (-not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force } }
    exit $code
}
