# Downloads Microsoft's .NET Compact Framework 3.5 and unpacks what the build needs into netcf\.
# Nothing is installed on this PC. The files are Microsoft's, so they are not in this repository.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$url = 'https://download.microsoft.com/download/d/7/c/d7cb75b4-2ee1-4a5e-9726-b41470af4297/NETCFSetupv35.msi'
$temp = Join-Path ([IO.Path]::GetTempPath()) ('netcf-' + [guid]::NewGuid())
New-Item -ItemType Directory $temp | Out-Null
try {
    $msi = "$temp\NETCFSetupv35.msi"
    Invoke-WebRequest -UseBasicParsing $url -OutFile $msi
    $sig = Get-AuthenticodeSignature $msi
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { throw 'The download is not signed by Microsoft' }
    $p = Start-Process msiexec.exe -ArgumentList "/a `"$msi`" /qn TARGETDIR=`"$temp\x`"" -Wait -PassThru
    if ($p.ExitCode) { throw "Unpacking failed ($($p.ExitCode))" }
    $out = "$PSScriptRoot\netcf"
    New-Item -ItemType Directory -Force $out | Out-Null
    $ce = "$temp\x\v3.5\WindowsCE"
    Copy-Item "$ce\mscorlib.dll", "$ce\System.dll", "$ce\System.Core.dll", "$ce\System.Drawing.dll", "$ce\System.Windows.Forms.dll",
        "$ce\NETCFv35.wm.armv4i.cab", "$temp\x\v3.5\EULA\netcf_eula_ENU.rtf" $out -Force
    "Unpacked to $out"
}
finally { Remove-Item $temp -Recurse -Force }
