# Builds the programs next to the source with the compiler that ships with Windows.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$bad = 0; Push-Location $PSScriptRoot
try {
    $refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Management.dll', '/r:System.Device.dll', '/r:System.Web.Extensions.dll', '..\frame-helper\FrameRates.cs', 'Team.cs'
    & $csc /nologo /optimize+ /warn:4 /platform:x64 /target:exe /out:PanelApp.exe $refs /r:System.Windows.Forms.dll Panel.cs Raw.cs Sensors.cs Delay.cs Monitor.cs Weather.cs Place.cs Look.cs Stats.cs Face.cs Big.cs Gpu.cs Names.cs Doctor.cs Discreet.cs Stamina.cs Updater.cs Pictures.cs Fire.cs Embers.cs Sparks.cs Rims.cs Burner.cs Link.cs Sitter.cs Power.cs Program.cs Audit.cs
    "build exit $LASTEXITCODE"; $bad += $LASTEXITCODE
    & $csc /nologo /optimize+ /warn:4 /platform:x64 /target:winexe /win32icon:remote.ico "/out:Fire Panel.exe" $refs /r:System.Windows.Forms.dll Panel.cs Raw.cs Sensors.cs Delay.cs Monitor.cs Weather.cs Place.cs Look.cs Stats.cs Face.cs Big.cs Gpu.cs Names.cs Doctor.cs Discreet.cs Stamina.cs Updater.cs Pictures.cs Fire.cs Embers.cs Sparks.cs Rims.cs Burner.cs Link.cs Sitter.cs Power.cs Program.cs Audit.cs
    "startup build exit $LASTEXITCODE"; $bad += $LASTEXITCODE
    & $csc /nologo /optimize+ /warn:4 /platform:x64 /target:winexe /win32icon:remote.ico "/out:Fire Panel Remote.exe" $refs /r:System.Windows.Forms.dll Panel.cs Raw.cs Sensors.cs Delay.cs Monitor.cs Weather.cs Place.cs Look.cs Stats.cs Face.cs Big.cs Gpu.cs Names.cs Doctor.cs Discreet.cs Stamina.cs Updater.cs Pictures.cs Fire.cs Embers.cs Sparks.cs Rims.cs Burner.cs Link.cs Sitter.cs Parts.cs Backdrop.cs Align.cs Customize.cs Comfort.cs Health.cs Town.cs SmallScreens.cs SmallTest.cs Wall.cs Remote.cs
    "remote build exit $LASTEXITCODE"; $bad += $LASTEXITCODE
} finally { Pop-Location }
if ($bad) { throw 'The build failed, see above. The programs in this folder may be old ones.' }
