# Packs the BouncyCastle 1.9.0 source, patched for the .NET Compact Framework 3.5, into
# bouncycastle-src.zip. build.ps1 compiles it into the app. Only needed to change that zip.
# $Source: the unpacked "bc-csharp-release-1.9.0" folder from
# https://github.com/bcgit/bc-csharp/archive/refs/tags/release-1.9.0.zip
# $Work: an empty folder for the patched copies. $Source is not changed.
param([Parameter(Mandatory=$true)][string]$Source, [Parameter(Mandatory=$true)][string]$Work)
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path "$Source\crypto\src").Path
$Work = (New-Item -ItemType Directory -Force $Work).FullName
if (Get-ChildItem $Work) { throw "Not empty: $Work" }

# The Compact Framework has no Interlocked.Increment(ref long) and no SocketError.
# Do NOT define NETCF_1_0 in build.ps1: that also switches SecureRandom to weak seeding.
$oldCounter = 'return Interlocked.Increment(ref counter);'
$newCounter = 'lock (typeof(Times)) { return ++counter; }'
$patches = @(
    @('security\SecureRandom.cs', $oldCounter, $newCounter),
    @('tls\AbstractTlsContext.cs', $oldCounter, $newCounter),
    @('tls\TlsUtilities.cs', 'return SocketError.TimedOut == e.SocketErrorCode;', 'return 10060 == e.ErrorCode;'),
    @('crypto\generators\OpenBsdBCrypt.cs', '"bcryptString", nfe);', '"bcryptString");'),
    @('cms\CMSSignedHelper.cs', 'using Org.BouncyCastle.Crypto.Tls;', '')
)
# Not needed for a TLS client: the old TLS API and OpenPGP
$skip = '\\src\\(crypto\\tls|bcpg|openpgp)\\|\\src\\AssemblyInfo\.cs$'
$files = @(Get-ChildItem $src -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch $skip })
foreach ($f in $files) {
    $to = $Work + $f.FullName.Substring($src.Length)
    New-Item -ItemType Directory -Force (Split-Path $to) | Out-Null
    Copy-Item $f.FullName $to
}
foreach ($p in $patches) {
    $text = [IO.File]::ReadAllText("$Work\$($p[0])")
    if (($text.Length - $text.Replace($p[1], '').Length) -ne $p[1].Length) { throw "Patch does not fit: $($p[0])" }
    [IO.File]::WriteAllText("$Work\$($p[0])", $text.Replace($p[1], $p[2]))
}

$zip = "$PSScriptRoot\bouncycastle-src.zip"
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($Work, $zip)
Copy-Item "$Source\crypto\License.html" "$PSScriptRoot\BouncyCastle-License.html"
"Packed $($files.Count) files into $zip"
