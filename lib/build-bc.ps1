# Builds BouncyCastle 1.9.0 (TLS) for the .NET Compact Framework 3.5.
# $Source: the unpacked "bc-csharp-release-1.9.0" folder from
# https://github.com/bcgit/bc-csharp/archive/refs/tags/release-1.9.0.zip
# $Work: an empty folder for the patched copies. $Source is not changed.
param([Parameter(Mandatory=$true)][string]$Source, [Parameter(Mandatory=$true)][string]$Work)
$ErrorActionPreference = 'Stop'
$src = (Resolve-Path "$Source\crypto\src").Path
$ref = (Resolve-Path "$PSScriptRoot\..\netcf").Path
$csc = "$env:windir\Microsoft.NET\Framework\v3.5\csc.exe"
New-Item -ItemType Directory -Force $Work | Out-Null

# The Compact Framework has no Interlocked.Increment(ref long) and no SocketError.
# Do NOT define NETCF_1_0 instead: that also switches SecureRandom to weak seeding.
$oldCounter = 'return Interlocked.Increment(ref counter);'
$newCounter = 'lock (typeof(Times)) { return ++counter; }'
$patches = @(
    @('security\SecureRandom.cs', $oldCounter, $newCounter),
    @('tls\AbstractTlsContext.cs', $oldCounter, $newCounter),
    @('tls\TlsUtilities.cs', 'return SocketError.TimedOut == e.SocketErrorCode;', 'return 10060 == e.ErrorCode;'),
    @('crypto\generators\OpenBsdBCrypt.cs', '"bcryptString", nfe);', '"bcryptString");'),
    @('cms\CMSSignedHelper.cs', 'using Org.BouncyCastle.Crypto.Tls;', '')
)
$replaced = @{}
foreach ($p in $patches) {
    $text = [IO.File]::ReadAllText("$src\$($p[0])")
    if (($text.Length - $text.Replace($p[1], '').Length) -ne $p[1].Length) { throw "Patch does not fit: $($p[0])" }
    $out = Join-Path $Work (Split-Path $p[0] -Leaf)
    [IO.File]::WriteAllText($out, $text.Replace($p[1], $p[2]))
    $replaced["$src\$($p[0])"] = $out
}

# Not needed for a TLS client: the old TLS API and OpenPGP
$skip = '\\src\\(crypto\\tls|bcpg|openpgp)\\|\\src\\AssemblyInfo\.cs$'
$files = Get-ChildItem $src -Recurse -Filter *.cs | Where-Object { $_.FullName -notmatch $skip } | ForEach-Object {
    if ($replaced.ContainsKey($_.FullName)) { $replaced[$_.FullName] } else { $_.FullName } }

$rsp = @('/nologo', '/nostdlib', '/target:library', '/optimize', '/warn:0', '/define:NETCF_2_0',
    "/out:`"$PSScriptRoot\BouncyCastle.CF.dll`"", "/r:`"$ref\mscorlib.dll`"", "/r:`"$ref\System.dll`"")
$rsp += $files | ForEach-Object { "`"$_`"" }
$rsp | Set-Content "$Work\bc.rsp" -Encoding UTF8
& $csc /noconfig "@$Work\bc.rsp"
if ($LASTEXITCODE) { throw 'BouncyCastle build failed' }
Copy-Item "$Source\crypto\License.html" "$PSScriptRoot\BouncyCastle-License.html"
"Built BouncyCastle.CF.dll: $((Get-Item "$PSScriptRoot\BouncyCastle.CF.dll").Length) bytes from $(@($files).Count) files"
