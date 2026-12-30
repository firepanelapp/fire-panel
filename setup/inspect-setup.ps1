param([string]$Loop = "$HOME\Documents\Fire Panel\fire.loop")
$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression
Push-Location (Split-Path $PSScriptRoot)      # the setup lies beside the source folders
try {
 $exe=(Resolve-Path 'Fire Panel Setup.exe').Path
 $asm=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
 if($asm.GetName().Version.ToString() -ne '0.21.0.0'){throw 'Setup version'}
 # Setup gets admin rights while it lies in Downloads: system files may only come from Windows' own folder
 $paths=@($asm.GetCustomAttributes([Runtime.InteropServices.DefaultDllImportSearchPathsAttribute],$false)); if($paths.Count -ne 1 -or $paths[0].Paths -ne 'System32'){throw 'Planted system files would be possible'}
 $zip=[IO.Compression.ZipArchive]::new($asm.GetManifestResourceStream('payload.zip'),[IO.Compression.ZipArchiveMode]::Read)
 $seen=@{}
 try {
 foreach($entry in $zip.Entries){
   $name=$entry.FullName.Replace('\','/')
   if($seen.ContainsKey($name) -or $name -notmatch '^(app|port|frames|sensors|reset)/[^/]+$'){throw $name}
   $stream=$entry.Open()
   try {$seen[$name]=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash} finally {$stream.Dispose()}
 }
 } finally {$zip.Dispose()}
 if (-not ('FirePanelInventory' -as [type])) { Add-Type -Path "$PSScriptRoot\Inventory.cs" }
 [FirePanelInventory]::Require([string[]]$seen.Keys)
 $record = Get-Content -LiteralPath "$exe.payload.json" -Raw | ConvertFrom-Json
 [FirePanelInventory]::Require([string[]]$record.PSObject.Properties.Name)
 foreach ($key in $seen.Keys) {
   if ($record.$key -cne $seen[$key]) { throw "Payload differs from staged input: $key" }
   $leaf = Split-Path $key -Leaf
   $source = if ($key -like 'sensors/*' -and $key -ne 'sensors/SensorHelper.exe') { "sensor-helper\files\$leaf" }
             elseif ($key -eq 'app/remote.ico') { "panel-app\$leaf" }
             elseif ($key -match '^app/.+\.(txt|md)$') { "setup\$leaf" }
   if ($source -and (Get-FileHash -LiteralPath $source).Hash -ne $seen[$key]) { throw "Source changed: $key" }
 }
 foreach($key in 'app/PanelApp.exe','app/Fire Panel.exe','app/Fire Panel Remote.exe','app/settings.ini','app/fire.loop'){
   $file=Split-Path $key -Leaf
   $src=switch($file){'settings.ini'{'setup\settings.ini'} 'fire.loop'{$Loop} default {"panel-app\$file"}}
   if((Get-FileHash $src).Hash -ne $seen[$key]){throw $key}
 }
 if (!$seen['app/Mozilla Public License 2.0.txt']) { throw 'Missing MPL text' }
 $seen.Keys|Sort-Object|ForEach-Object {"$($seen[$_])  $_"}|Out-Null
 "PASS $($asm.GetName().Version) / $($seen.Count) entries / $((Get-FileHash $exe).Hash)"
}finally {Pop-Location}
