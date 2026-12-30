# Removes the screen reset again: its task, its one program and its logs. Needs admin. Fire Panel keeps working without it.
$ErrorActionPreference = 'Stop'; $to = "$env:ProgramFiles\Fire Panel Reset"
if (Get-Process FirePanelReset -ErrorAction SilentlyContinue) { 'A reset is running. Try again in two minutes.'; exit 5 }
Unregister-ScheduledTask -TaskName 'Fire Panel Reset' -Confirm:$false -ErrorAction SilentlyContinue
foreach ($n in 'FirePanelReset.exe', 'reset.log', 'reset.log.old') { Remove-Item -LiteralPath "$to\$n" -Force -ErrorAction SilentlyContinue }
if ((Test-Path -LiteralPath $to) -and -not (Get-ChildItem -LiteralPath $to -Force)) { Remove-Item -LiteralPath $to -Force }
exit 0
