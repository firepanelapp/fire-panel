# Makes "offer.txt", the signed note on the website that tells every Fire Panel about a new version.
#   sign-update.ps1 -NewKey -KeyFile FILE                                   once: makes the key pair, shows the public part for Updater.cs
#   sign-update.ps1 -KeyFile FILE -Address https://.../files/ -From FOLDER -Out offer.txt [-News "..."]     the three programs are offered as an update
#   sign-update.ps1 -KeyFile FILE -Page https://.../ -Version 1.2.0.0 -Out offer.txt [-News "..."]          only a notice that opens the page, for versions that need the setup
#   sign-update.ps1 -KeyFile FILE -Backup FILE -CodeFile FILE               a copy for another PC or a new Windows. It needs the code, which goes into a file of its own: keep the two apart
#   sign-update.ps1 -KeyFile NEWFILE -Restore FILE -CodeFile FILE           brings the key back out of the copy
# The key file can only be opened by this Windows account on this PC. Whoever has it can send programs to every user, so it never goes online and never into the chat.
param([switch]$NewKey, [Parameter(Mandatory)][string]$KeyFile, [string]$Address = '', [string]$Page = '', [string]$From = '', [string]$Version = '', [string]$News = '', [string]$Out = '', [string]$Backup = '', [string]$Restore = '', [string]$CodeFile = '')
$ErrorActionPreference = 'Stop'; Add-Type -AssemblyName System.Security; $utf = New-Object Text.UTF8Encoding($false); $me = [Security.Cryptography.DataProtectionScope]::CurrentUser
$csp = New-Object Security.Cryptography.CspParameters(24)
# Two of these must never be the same file: the key would be written over, and nobody could ever get an update again.
# Every place is worked out once, so what is checked is also what is written. New files are only made where none is.
function Full-Path([string]$p) { if ($p -eq '') { '' } else { $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($p) } }
$KeyFile = Full-Path $KeyFile; $Out = Full-Path $Out; $Backup = Full-Path $Backup; $Restore = Full-Path $Restore; $CodeFile = Full-Path $CodeFile; $From = Full-Path $From
$used = @($KeyFile, $Out, $Backup, $Restore, $CodeFile | Where-Object { $_ -ne '' } | ForEach-Object { $_.ToLowerInvariant() }); if (@($used | Select-Object -Unique).Count -ne $used.Count) { throw 'The same file is named twice.' }
function Write-New([string]$p, [byte[]]$b) { $s = New-Object IO.FileStream($p, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write); try { $s.Write($b, 0, $b.Length); $s.Flush($true) } finally { $s.Dispose() } }
if ($NewKey) {
    if (Test-Path -LiteralPath $KeyFile) { throw 'There is a key already. A second one would cut off everybody who has the first.' }
    $rsa = New-Object Security.Cryptography.RSACryptoServiceProvider(3072, $csp); $rsa.PersistKeyInCsp = $false
    try { Write-New $KeyFile ([Security.Cryptography.ProtectedData]::Protect($utf.GetBytes($rsa.ToXmlString($true)), $null, $me)); $rsa.ToXmlString($false) } finally { $rsa.Dispose() }
    return
}
function Get-Keys([string]$Code, [byte[]]$Salt) { $d = New-Object Security.Cryptography.Rfc2898DeriveBytes(($Code -replace '[^A-Z0-9]', ''), $Salt, 300000, [Security.Cryptography.HashAlgorithmName]::SHA256); try { , $d.GetBytes(64) } finally { $d.Dispose() } }
# the copy: 16 bytes salt, 16 bytes start, the locked key, and 32 bytes that show whether the code is right and nothing was changed
if ($Backup -ne '') {
    if ((Test-Path -LiteralPath $Backup) -or $CodeFile -eq '' -or (Test-Path -LiteralPath $CodeFile)) { throw 'Backup and CodeFile must both be new files.' }
    $plain = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile), $null, $me); $r = New-Object Security.Cryptography.RNGCryptoServiceProvider; $s = New-Object byte[] 16; $r.GetBytes($s); $b = New-Object byte[] 30; $r.GetBytes($b); $r.Dispose()
    $letters = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789'; $code = ((0..29 | ForEach-Object { $letters[$b[$_] % 32] }) -join '') -replace '(.{5})(?!$)', '$1-'
    $k = Get-Keys $code $s; $aes = New-Object Security.Cryptography.AesCryptoServiceProvider; $aes.Key = [byte[]]$k[0..31]; $e = $aes.CreateEncryptor().TransformFinalBlock($plain, 0, $plain.Length); [byte[]]$all = $s + $aes.IV + $e; $aes.Dispose()
    $h = New-Object Security.Cryptography.HMACSHA256(, [byte[]]$k[32..63]); Write-New $Backup ([byte[]]($all + $h.ComputeHash($all))); $h.Dispose(); Write-New $CodeFile $utf.GetBytes("Code for the Fire Panel update key. Keep it apart from the copy of the key.`r`n`r`n$code`r`n"); 'copy ready'; return
}
if ($Restore -ne '') {
    if (Test-Path -LiteralPath $KeyFile) { throw 'There is a key already.' }; $m = [regex]::Match([IO.File]::ReadAllText($CodeFile), '(?m)^([A-Z2-9]{5}-){5}[A-Z2-9]{5}'); if (-not $m.Success) { throw 'No code in that file.' }
    [byte[]]$all = [IO.File]::ReadAllBytes($Restore); if ($all.Length -lt 100) { throw 'This is no copy of a key.' }; $k = Get-Keys $m.Value ([byte[]]$all[0..15]); $n = $all.Length - 32; $h = New-Object Security.Cryptography.HMACSHA256(, [byte[]]$k[32..63]); $sum = $h.ComputeHash($all, 0, $n); $h.Dispose()
    if ([BitConverter]::ToString($sum) -ne [BitConverter]::ToString($all, $n)) { throw 'The code is wrong or the copy is damaged.' }
    $aes = New-Object Security.Cryptography.AesCryptoServiceProvider; $aes.Key = [byte[]]$k[0..31]; $aes.IV = [byte[]]$all[16..31]; $plain = $aes.CreateDecryptor().TransformFinalBlock($all, 32, $n - 32); $aes.Dispose()
    Write-New $KeyFile ([Security.Cryptography.ProtectedData]::Protect($plain, $null, $me)); 'key is back'; return
}
if ($Out -eq '') { throw 'Where to?' }
if ($News.Length -gt 400 -or $News -match "[\r\n]") { throw 'News: one line, 400 letters at most.' }
$rsa = New-Object Security.Cryptography.RSACryptoServiceProvider($csp); $rsa.PersistKeyInCsp = $false
try {
    $rsa.FromXmlString($utf.GetString([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($KeyFile), $null, $me)))
    $names = 'PanelApp.exe', 'Fire Panel.exe', 'Fire Panel Remote.exe'; $lines = @()
    if ($Page -ne '') { if ($Page -notmatch '^https://') { throw 'The page needs https.' }; if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw 'Version?' }; $lines += "page=$Page" }
    else {
        if ($Address -cnotmatch '^https://.+/$') { throw 'The address needs https and a / at the end.' }
        # the number comes from the program itself, so the note can never say another one
        $Version = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $From 'PanelApp.exe')).Version.ToString()
        foreach ($n in $names) { if ([Reflection.AssemblyName]::GetAssemblyName((Join-Path $From $n)).Version.ToString() -ne $Version) { throw "$n has another version." } }
        foreach ($n in $names) { $p = Join-Path $From $n; $lines += "file=$n|$Address$($n.Replace(' ', '-'))|$((Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash)|$((Get-Item -LiteralPath $p).Length)" }
    }
    $body = "version=$Version`n" + $(if ($News -ne '') { "news=$News`n" }) + ($lines -join "`n") + "`n"
    Write-New $Out $utf.GetBytes($body + 'sign=' + [Convert]::ToBase64String($rsa.SignData($utf.GetBytes($body), 'SHA256'))); "offer ready: $Version"
} finally { $rsa.Dispose() }