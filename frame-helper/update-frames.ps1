# Replaces the installed frame counter with a newer checked file. Undo: copy FrameHelper-v097.exe back the same way.
$to = "$env:ProgramFiles\Fire Panel Frames\FrameHelper.exe"; $from = "$PSScriptRoot\FrameHelper-new.exe"
if ((Get-FileHash -LiteralPath $from).Hash -ne '11FA95625198A7854580CC0AD1A297F0279F518505375F082BE9D58EFD175E19') { exit 11 }
Stop-ScheduledTask -TaskName 'Fire Panel Frames' -ErrorAction SilentlyContinue; Get-Process FrameHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $to } | Stop-Process -Force; Start-Sleep 1
Copy-Item -LiteralPath $from $to -Force; if ((Get-FileHash -LiteralPath $to).Hash -ne '11FA95625198A7854580CC0AD1A297F0279F518505375F082BE9D58EFD175E19') { exit 12 }; exit 0
