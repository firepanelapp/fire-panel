# Installs the read-only CPU sensor helper. Needs one admin approval. Undo with uninstall-sensors.ps1.
# It 1) copies the listed files to Program Files and checks each one, 2) reads the processor for 8 seconds,
# 3) only if that worked, adds one Task Scheduler entry without an automatic start. It installs no driver.
# If anything fails it removes only what this run added. Exit codes: 0 fine, 10 something is already there,
# 11 a file is not the checked one, 12 reading took too long, 20 and up reading failed, 13 anything else.
$ErrorActionPreference = 'Stop'; $to = "$env:ProgramFiles\Fire Panel Sensors"; $from = "$PSScriptRoot\files"; $task = 'Fire Panel Sensors'
$files = @{
    'BlackSharp.Core.dll' = 'CAFB93AFCC8D8A367E21F619673D05C06887D8964867FED1371F02DED1CD3E23'
    'DiskInfoToolkit.dll' = '1ACBF51B3C10C51C986CF43021680D34A2E38D9A5BA652BCFA9A1B5F7FC09800'
    'HidSharp.dll' = 'D86690EFDE30EA9179F669320F39148853793B743A98B531AFEAF30598E22F54'
    'LibreHardwareMonitorLib.dll' = '6EBC194316536BA61AF5BE24508AD9FCBB2ECC685E716C12E787C79530F66BF0'
    'RAMSPDToolkit-NDD.dll' = 'B6882354C7C8EC186617E421507743DBFAE09C5C1FC24CEF76A1D0C0C26651DE'
    'SensorHelper.exe' = '519F17AE11267B045B96F6A8A947FDC1CA19441E9EC7A7C47EA37D47C1BEFDD1'
    'SensorHelper.exe.config' = '4BBAAA8B819DF40BB190DA1A2EFE721C5AC717C2CF9BC5E05EFB781434538E2E'
    'System.Buffers.dll' = '2D78D770C9CB997199154AE8C018B9F1D1EFBC86729F7264DDE6DBAD2A12CAC3'
    'System.Memory.dll' = 'D5E8E4866F9CFA66F7765660F84B210198893E55335487AFE5EBDA342C0E913D'
    'System.Numerics.Vectors.dll' = '20C2FA81B8C70D651099D762954F285FD4F942E63B2D7217C145DAB8D4B2F4C9'
    'System.Runtime.CompilerServices.Unsafe.dll' = '08CBD7278B66F1E68425A82D4B97181A4130D93E3DD91831407ABA7212CCDACF'
}
if ((Test-Path -LiteralPath $to) -or (Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue)) { exit 10 }
$code = 13; $made = $false; $added = $false
try {
    $dir = New-Item -ItemType Directory $to; $made = $true
    if ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'link' }
    foreach ($n in $files.Keys) { Copy-Item -LiteralPath "$from\$n" "$to\$n"; if ((Get-FileHash -LiteralPath "$to\$n" -Algorithm SHA256).Hash -ne $files[$n]) { $code = 11; throw $n } }
    $r = Start-Process "$to\SensorHelper.exe" '--probe 8' -PassThru -NoNewWindow -RedirectStandardOutput "$to\probe.txt"; $null = $r.Handle
    if (-not $r.WaitForExit(40000)) { $r.Kill(); $code = 12; throw 'slow' }
    if ($r.ExitCode -ne 0) { $code = 20 + [math]::Abs($r.ExitCode % 100); throw 'probe' }
    $do = New-ScheduledTaskAction -Execute "$to\SensorHelper.exe" -Argument '--serve' -WorkingDirectory $to
    $who = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
    $how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
    Register-ScheduledTask -TaskName $task -Action $do -Principal $who -Settings $how -Description 'Shares CPU temperature with Fire Panel. Read only.' | Out-Null; $added = $true
    exit 0
} catch {
    if ($added) { Unregister-ScheduledTask -TaskName $task -Confirm:$false -ErrorAction SilentlyContinue }
    if ($made) { Start-Sleep 1; foreach ($n in @($files.Keys) + 'probe.txt') { Remove-Item -LiteralPath "$to\$n" -Force -ErrorAction SilentlyContinue }; if (-not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force } }
    exit $code
}
