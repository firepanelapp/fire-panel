# Makes a complete release out of the source, on this PC only. It uploads nothing.
#   make-release.ps1 -Site https://NAME.github.io/fire-panel/ -Reports https://github.com/NAME/fire-panel/issues -Name "YOUR NAME" -KeyFile FILE -Web FOLDER -Loop FILE -Out FOLDER
# Out\release holds the three files for the release on GitHub, Out\site is the website, Out\source the source with its license, Out\repo both together the way GitHub wants them (Pages from the folder docs).
param([Parameter(Mandatory)][string]$Site, [Parameter(Mandatory)][string]$Reports, [Parameter(Mandatory)][string]$Name, [Parameter(Mandatory)][string]$KeyFile, [Parameter(Mandatory)][string]$Web, [Parameter(Mandatory)][string]$Loop, [Parameter(Mandatory)][string]$Out, [string]$News = '')
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $utf = New-Object Text.UTF8Encoding($false)
if ($Site -notmatch '^https://[^ ]+/$' -or $Reports -notmatch '^https://') { throw 'The addresses need https, and the site a / at the end.' }
if (Test-Path -LiteralPath $Out) { throw 'Out is there already.' }
function Put-Text([string]$File, [string]$Old, [string]$New) { $x = [IO.File]::ReadAllText($File); if (($x.Length - $x.Replace($Old, '').Length) -ne $Old.Length) { throw "Not exactly once in $(Split-Path $File -Leaf): $Old" }; [IO.File]::WriteAllText($File, $x.Replace($Old, $New), $utf) }
$src = "$Out\source"; $web2 = "$Out\site"; New-Item -ItemType Directory $src, "$web2\files" -Force | Out-Null

# 1. the source, without anything built or written while running
# Only what stands in public-files.txt. What a build leaves behind is known and stays out, anything else stops the release.
$public = @(Get-Content -LiteralPath "$here\public-files.txt" | Where-Object { $_ -match '^(source|site)/' }); $strange = @()
foreach ($d in 'panel-app', 'sensor-helper', 'frame-helper', 'reset-helper', 'setup', 'icon', 'repo') { foreach ($x in Get-ChildItem -LiteralPath "$here\$d" -Recurse -File -Force) { $r = 'source/' + $x.FullName.Substring($here.Length + 1).Replace('\', '/'); if ($public -notcontains $r -and $x.Name -notmatch '\.(exe|loop|json)$|^panel\.log$|^beat-test\.cmd$|^Cinder-credits\.md$') { $strange += $r } } }
foreach ($x in Get-ChildItem -LiteralPath $Web -Recurse -File -Force) { $r = 'site/' + $x.FullName.Substring((Resolve-Path -LiteralPath $Web).Path.TrimEnd('\').Length + 1).Replace('\', '/'); if ($public -notcontains $r) { $strange += $r } }
if ($strange) { throw "These files are not in public-files.txt, so nothing was made: $($strange -join ', ')" }
foreach ($r in $public) { $from = if ($r -like 'source/*') { Join-Path $here $r.Substring(7) } else { Join-Path $Web $r.Substring(5) }; $to = if ($r -like 'source/*') { Join-Path $src $r.Substring(7) } else { Join-Path $web2 $r.Substring(5) }; New-Item -ItemType Directory (Split-Path $to) -Force | Out-Null; Copy-Item -LiteralPath $from $to }
Copy-Item "$here\make-release.ps1", "$here\README.md", "$here\public-files.txt" $src; Copy-Item -LiteralPath $Loop "$src\panel-app\fire.loop"
$license = [IO.File]::ReadAllText("$here\setup\License of Fire Panel.txt").Replace('[YEAR]', "$((Get-Date).Year)").Replace('[NAME]', $Name)
[IO.File]::WriteAllText("$src\setup\License of Fire Panel.txt", $license, $utf); [IO.File]::WriteAllText("$src\LICENSE", $license, $utf)

# 2. the address and the public key for updates, then build
Add-Type -AssemblyName System.Security; $r = New-Object Security.Cryptography.RSACryptoServiceProvider((New-Object Security.Cryptography.CspParameters(24))); $r.PersistKeyInCsp = $false
$r.FromXmlString($utf.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile), $null, 'CurrentUser'))); $public = $r.ToXmlString($false); $r.Dispose()
$tally = ($Reports -replace '/issues$', '') + '/releases/latest/download/'
Put-Text "$src\panel-app\Updater.cs" 'public static string Feed = "", Key = "";' "public static string Feed = `"${Site}offer.txt`", Key = `"$public`";"; Put-Text "$src\panel-app\Updater.cs" 'public static string Tally = "";' "public static string Tally = `"$tally`";"
$b = & "$src\panel-app\build.ps1"; if (@($b | Where-Object { $_ -match 'exit 0$' }).Count -ne 3) { throw "build: $b" }
$b = & "$src\setup\build-setup.ps1" -Loop "$src\panel-app\fire.loop" -Out "$src\Fire Panel Setup.exe"; $b | Where-Object { $_ -match '^setup ready|error' }
& "$src\setup\inspect-setup.ps1" -Loop "$src\panel-app\fire.loop"

# 3. the website, the files for updates and their signed note
$setup = "$web2\Fire-Panel-Setup.exe"; Copy-Item -LiteralPath "$src\Fire Panel Setup.exe" $setup
foreach ($p in 'PanelApp.exe', 'Fire Panel.exe', 'Fire Panel Remote.exe') { Copy-Item -LiteralPath "$src\panel-app\$p" "$web2\files\$($p.Replace(' ', '-'))" }
& "$src\setup\sign-update.ps1" -KeyFile $KeyFile -Address "${Site}files/" -From "$src\panel-app" -Out "$web2\offer.txt" -News $News
$hash = (Get-FileHash -LiteralPath $setup).Hash; $mb = [math]::Ceiling((Get-Item -LiteralPath $setup).Length / 1MB); $v = [Reflection.AssemblyName]::GetAssemblyName($setup).Version.ToString(3)
Put-Text "$web2\index.html" '<div class="draft">Preview, not public yet. The download comes with the first release.</div>' ''
foreach ($p in 'guide', 'privacy', 'licenses') { Put-Text "$web2\$p.html" '<div class="draft">Preview, not public yet.</div>' '' }
Put-Text "$web2\index.html" '<!-- release: what a shared link shows -->' "<link rel=`"canonical`" href=`"$Site`">`n<meta property=`"og:type`" content=`"website`">`n<meta property=`"og:title`" content=`"Fire Panel`">`n<meta property=`"og:description`" content=`"Your PC's numbers, over a real fire. Free for Windows 10 and 11.`">`n<meta property=`"og:url`" content=`"$Site`">`n<meta property=`"og:image`" content=`"${Site}img/share.jpg`">`n<meta property=`"og:image:width`" content=`"1200`">`n<meta property=`"og:image:height`" content=`"630`">`n<meta name=`"twitter:card`" content=`"summary_large_image`">"
Put-Text "$web2\404.html" '<!-- release: where the pages are -->' "<base href=`"$Site`">"
Put-Text "$web2\index.html" '<!-- release: replace this line with the real link, the size and the SHA-256 of the file -->' ''
Put-Text "$web2\index.html" '<a class="btn" aria-disabled="true" role="link">Not released yet</a>' "<a class=`"btn`" href=`"${tally}Fire-Panel-Setup.exe`">Download beta $v</a>"
Put-Text "$web2\index.html" '<dd>About 6 MB</dd>' "<dd>About $mb MB</dd>"
Put-Text "$web2\index.html" 'so Windows may warn you that it does not know it.</p>' "so Windows may warn you that it does not know it.</p>`r`n<p class=`"small sum`">SHA-256 of the file: $hash</p>"
Put-Text "$web2\guide.html" '<!-- release: the way to send a report goes here -->' ''
Put-Text "$web2\guide.html" 'Where to send it is announced with the first release.' "Send it here: <a href=`"$Reports`">problem reports</a>. Everybody can read them there."
Put-Text "$web2\licenses.html" '<!-- release: the owner chooses the license, then its text goes here -->' ''
Put-Text "$web2\licenses.html" '<p>The license is chosen before the first release.</p>' "<p>Fire Panel is free and open source under the <a href=`"license.txt`">MIT License</a>. You may use, change and share it. It comes without any warranty. <a href=`"Fire-Panel-source.zip`">The source</a> lies beside the download.</p>"
[IO.File]::WriteAllText("$web2\license.txt", $license, $utf); [IO.File]::WriteAllText("$web2\.nojekyll", '')

# 4. the source goes on the website as one file, without the programs
Put-Text "$src\panel-app\Updater.cs" "public static string Feed = `"${Site}offer.txt`", Key = `"$public`";" 'public static string Feed = "", Key = "";'; Put-Text "$src\panel-app\Updater.cs" "public static string Tally = `"$tally`";" 'public static string Tally = "";'; Get-ChildItem $src -Recurse -File -Include *.exe, *.json | Remove-Item; Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$z = [IO.Compression.ZipFile]::Open("$src\panel-app\fire.loop.zip", 'Create'); [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$src\panel-app\fire.loop", 'fire.loop', 'Optimal'); $z.Dispose(); Remove-Item "$src\panel-app\fire.loop"      # GitHub takes at most 25 MB for one file
[IO.Compression.ZipFile]::CreateFromDirectory($src, "$web2\Fire-Panel-source.zip", 'Optimal', $false)

# 5. the last look: the note must be good for the program inside, and nothing personal may be in any file
$a = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes("$web2\files\PanelApp.exe")); $u = $a.GetType('PanelApp.Updater'); if (-not $u::On) { throw 'updates are off' }
$o = $u::Parse([IO.File]::ReadAllText("$web2\offer.txt"), $u.GetField('Key').GetValue($null))
foreach ($f in $o.Files) { if (-not $f.Url.StartsWith("${Site}files/")) { throw 'address' }; if ((Get-FileHash -LiteralPath "$web2\files\$(Split-Path $f.Url -Leaf)").Hash -ne $f.Hash) { throw "note and file differ: $($f.Name)" } }
$secret = @($env:USERNAME, $env:COMPUTERNAME) + @($env:USERNAME.Split(' ') | Where-Object { $_ -ne $Name -and $_.Length -gt 3 }); $found = @()
foreach ($f in Get-ChildItem $web2, $src -Recurse -File | Where-Object { $_.Extension -notin '.loop', '.zip' }) {
    # letters of one byte, and of two bytes at even and odd places
    $raw = [IO.File]::ReadAllBytes($f.FullName); $texts = @([Text.Encoding]::GetEncoding(28591).GetString($raw), [Text.Encoding]::Unicode.GetString($raw)); if ($raw.Length -gt 1) { $texts += [Text.Encoding]::Unicode.GetString($raw, 1, $raw.Length - 1) }
    foreach ($x in $texts) { if ($x -match '[A-Z]:\\Users\\[A-Za-z0-9]') { $found += "$($f.Name): a user folder" } }
    # the owner's name as it is written in public is fine, every other spelling (mail address, folder) is not
    $texts = @($texts | ForEach-Object { $_.Replace($Name, '').Replace($Name.Split(' ')[0], '') })
    for ($i = 0; $i -lt $secret.Count; $i++) { foreach ($x in $texts) { if ($x.IndexOf($secret[$i], [StringComparison]::OrdinalIgnoreCase) -ge 0) { $found += "$($f.Name): word $($i + 1)" } } }
}
# 6. one folder for GitHub: the source on top, the website in docs
if ($found) { Rename-Item -LiteralPath $Out ((Split-Path $Out -Leaf) + '-DO-NOT-PUBLISH'); throw "Perhaps personal, so this is no release: $(($found | Select-Object -Unique) -join '; ')" }
$repo = "$Out\repo"; Copy-Item $src $repo -Recurse; Copy-Item $web2 "$repo\docs" -Recurse; New-Item -ItemType Directory "$repo\.github\ISSUE_TEMPLATE" -Force | Out-Null; Move-Item "$repo\repo\*" "$repo\.github\ISSUE_TEMPLATE"; Remove-Item "$repo\repo"
# 7. the three files for the release on GitHub, which counts how often each is loaded. Its tag has to be the newest one, because the programs ask for "latest".
$rel = "$Out\release"; New-Item -ItemType Directory $rel | Out-Null; Copy-Item "$web2\Fire-Panel-Setup.exe" $rel; foreach ($x in 'update-check-first.txt', 'update-check.txt') { Copy-Item "$web2\offer.txt" "$rel\$x" }
'nothing personal found'
$all = Get-ChildItem $web2 -Recurse -File; $sum = $all | Measure-Object Length -Sum -Maximum
"release $v ready: $($all.Count) files, $([math]::Round($sum.Sum / 1MB, 1)) MB, largest $([math]::Round($sum.Maximum / 1MB, 1)) MB, setup SHA-256 $hash"
