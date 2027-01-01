# Builds "Fire Panel Setup.exe" with everything inside. Nothing personal goes in: only the programs, the flames, default settings and the credits.
# PawnIO is optional and never included in the payload.
param([string]$Loop = "$env:USERPROFILE\Documents\Fire Panel\fire.loop", [string]$Out = "$PSScriptRoot\Fire Panel Setup.exe")
$ErrorActionPreference = 'Stop'; $root = Split-Path $PSScriptRoot; $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$stage = "$env:TEMP\firepanel-setup-$([Guid]::NewGuid().ToString('N').Substring(0,8))"; foreach ($d in 'app', 'sensors', 'frames', 'reset', 'port') { New-Item -ItemType Directory "$stage\payload\$d" | Out-Null }
# the four helpers, from their sources
& $csc /nologo /optimize+ /platform:x64 /target:winexe "/out:$stage\payload\sensors\SensorHelper.exe" "/r:$root\sensor-helper\files\LibreHardwareMonitorLib.dll" /r:System.dll /r:System.Core.dll "$root\sensor-helper\SensorHelper.cs" "$root\panel-app\Stamina.cs"; if ($LASTEXITCODE) { throw 'sensor helper' }
& $csc /nologo /optimize+ /platform:x64 /target:winexe "/out:$stage\payload\frames\FrameHelper.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "$root\frame-helper\FrameHelper.cs" "$root\frame-helper\FrameRates.cs" "$root\frame-helper\Lag.cs" "$root\frame-helper\Stage.cs" "$root\panel-app\Stamina.cs"; if ($LASTEXITCODE) { throw 'frame helper' }
& $csc /nologo /optimize+ /platform:x64 /target:winexe "/out:$stage\payload\reset\FirePanelReset.exe" /r:System.dll /r:System.Core.dll "$root\reset-helper\FirePanelReset.cs" "$root\panel-app\Stamina.cs"; if ($LASTEXITCODE) { throw 'reset helper' }      # always from its source: a copy left lying around was one version behind
& $csc /nologo /optimize+ /platform:x64 /target:winexe "/out:$stage\payload\port\PortHelper.exe" /r:System.dll /r:System.Core.dll "$root\reset-helper\PortHelper.cs"; if ($LASTEXITCODE) { throw 'port helper' }
foreach ($p in "port\PortHelper.exe", "sensors\SensorHelper.exe", "frames\FrameHelper.exe", "reset\FirePanelReset.exe") { $b = [IO.File]::ReadAllBytes("$stage\payload\$p"); if ([BitConverter]::ToInt16($b, [BitConverter]::ToInt32($b, 60) + 92) -ne 2) { throw "$p would show a window" } }      # happened once, on 28 December 2026
if (-not ('FirePanelInventory' -as [type])) { Add-Type -Path "$PSScriptRoot\Inventory.cs" }
foreach ($item in [FirePanelInventory]::Names()) {
    if ($item.StartsWith('sensors/') -and $item -ne 'sensors/SensorHelper.exe') {
        $leaf = Split-Path $item -Leaf
        Copy-Item -LiteralPath "$root\sensor-helper\files\$leaf" -Destination "$stage\payload\sensors"
    }
}
Copy-Item "$root\panel-app\Fire Panel.exe", "$root\panel-app\Fire Panel Remote.exe", "$root\panel-app\PanelApp.exe", "$root\panel-app\remote.ico", "$PSScriptRoot\settings.ini", "$PSScriptRoot\Flame credits.md", "$PSScriptRoot\Credits and licenses.txt", "$PSScriptRoot\Mozilla Public License 2.0.txt", "$PSScriptRoot\License of Fire Panel.txt", "$PSScriptRoot\Apache License 2.0.txt", "$PSScriptRoot\GNU GPL 2.0.txt", "$PSScriptRoot\GNU LGPL 2.1.txt" "$stage\payload\app"; Copy-Item -LiteralPath $Loop "$stage\payload\app\fire.loop"
$hashes = @{}; $stage = (Get-Item -LiteralPath $stage).Parent.FullName + "\" + (Split-Path $stage -Leaf); $base = (Get-ChildItem -LiteralPath "$stage\payload" -Directory | Select-Object -First 1).Parent.FullName + "\"
foreach ($item in Get-ChildItem -LiteralPath "$stage\payload" -File -Recurse) {
    $key = $item.FullName.Substring($base.Length).Replace('\','/')
    $hashes.Add($key, (Get-FileHash -LiteralPath $item.FullName).Hash)
}
[FirePanelInventory]::Require([string[]]$hashes.Keys)
Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory("$stage\payload", "$stage\payload.zip", 'Optimal', $false)
& $csc /nologo /optimize+ /warn:4 /platform:x64 /target:winexe "/win32icon:$root\panel-app\remote.ico" "/win32manifest:$PSScriptRoot\setup.manifest" "/resource:$stage\payload.zip,payload.zip" "/resource:$root\panel-app\remote.ico,icon.ico" "/out:$Out" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll /r:System.IO.Compression.dll "$PSScriptRoot\Setup.cs" "$root\panel-app\Discreet.cs" "$PSScriptRoot\Windows.cs" "$PSScriptRoot\DriverPlan.cs" "$PSScriptRoot\DriverSwitch.cs"; if ($LASTEXITCODE) { throw 'setup' }
# Internal verification record. No local source paths.
$hashes | ConvertTo-Json | Set-Content -LiteralPath "$Out.payload.json" -Encoding UTF8
"setup ready: $([math]::Round((Get-Item -LiteralPath $Out).Length / 1MB, 1)) MB"; Get-ChildItem "$stage\payload" -Recurse -File | ForEach-Object { "  $($_.Directory.Name)\$($_.Name) $($_.Length)" }; Remove-Item -LiteralPath $stage -Recurse -Force



