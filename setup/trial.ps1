# Builds and runs the checks of the setup with a pretend Windows (Trial.cs). The setup itself is not built and not started.
#   trial.ps1                the checks
#   trial.ps1 -Look FOLDER   also draws the window in its different states
param([string]$Look = '')
$ErrorActionPreference = 'Stop'; $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"; $root = Split-Path $PSScriptRoot
$at = Join-Path $PSScriptRoot "firepanel-trialbuild-$([Guid]::NewGuid().ToString('N').Substring(0,8))"; New-Item -ItemType Directory $at | Out-Null; $temp = $env:TEMP; $tmp = $env:TMP
try {
  $env:TEMP = $at; $env:TMP = $at
  $icon = "$root\panel-app\remote.ico"
  if (!(Test-Path -LiteralPath $icon)) {
    Add-Type -AssemblyName System.Drawing
    $icon = "$at\trial.ico"; $iconStream = [IO.File]::Create($icon)
    try { [Drawing.SystemIcons]::Application.Save($iconStream) } finally { $iconStream.Dispose() }
  }
  # a payload with the right names and nothing inside
  Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem; $zip = [IO.Compression.ZipFile]::Open("$at\payload.zip", 'Create')
  foreach ($n in 'app/Fire Panel.exe', 'app/Fire Panel Remote.exe', 'app/PanelApp.exe', 'app/fire.loop', 'app/settings.ini', 'app/remote.ico', 'sensors/SensorHelper.exe', 'frames/FrameHelper.exe', 'reset/FirePanelReset.exe', 'port/PortHelper.exe', 'app/Mozilla Public License 2.0.txt', 'app/License of Fire Panel.txt') { $s = $zip.CreateEntry($n).Open(); $s.WriteByte(120); $s.Dispose() }
  $zip.Dispose()
  & $csc /nologo /warn:4 /platform:x64 /target:exe /main:Trial "/win32manifest:$PSScriptRoot\setup.manifest" "/resource:$at\payload.zip,payload.zip" "/resource:${icon},icon.ico" "/out:$at\Trial.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.Xml.dll /r:System.IO.Compression.dll "$PSScriptRoot\Inventory.cs" "$PSScriptRoot\Trial.cs" "$PSScriptRoot\Setup.cs" "$root\panel-app\Discreet.cs" "$PSScriptRoot\Windows.cs" "$PSScriptRoot\DriverPlan.cs" "$PSScriptRoot\DriverSwitch.cs"
  if ($LASTEXITCODE) { throw 'trial' }
  $elapsed = [Diagnostics.Stopwatch]::StartNew()
  # the parts do not need each other, so they run side by side
  $run = foreach ($p in '', '--part first', '--part update', '--part remove', '--part anyway', '--part abroad') { $i = New-Object Diagnostics.ProcessStartInfo("$at\Trial.exe", $p); $i.UseShellExecute = $false; $i.RedirectStandardOutput = $true; $i.CreateNoWindow = $true; [Diagnostics.Process]::Start($i) }
  $code = 0; foreach ($p in $run) { $p.StandardOutput.ReadToEnd().Trim(); $p.WaitForExit(); if ($p.ExitCode) { $code = 1 } }
  "Simulated trial took $([math]::Round($elapsed.Elapsed.TotalSeconds,1)) seconds."
  if ($Look -ne '') { & "$at\Trial.exe" --look $Look }
} finally {
  $env:TEMP = $temp; $env:TMP = $tmp
  $absolute = [IO.Path]::GetFullPath($at)
  if ((Split-Path $absolute -Parent) -ne $PSScriptRoot -or (Split-Path $absolute -Leaf) -notmatch '^firepanel-trialbuild-[a-f0-9]{8}$') { throw 'Unexpected trial path' }
  Remove-Item -LiteralPath $absolute -Recurse -Force
}
exit $code
