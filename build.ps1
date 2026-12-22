# Builds bin\ (everything the Dolphin needs), then tests it on this PC.
# Needs only the C# compilers that come with Windows' .NET Framework 3.5 and 4.
$ErrorActionPreference = 'Stop'
$csc35 = "$env:windir\Microsoft.NET\Framework\v3.5\csc.exe"
$csc4 = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$ref = "$PSScriptRoot\netcf"
$bin = "$PSScriptRoot\bin"
$test = "$PSScriptRoot\tests\out"
New-Item -ItemType Directory -Force $bin, $test | Out-Null

$bc = "$PSScriptRoot\obj\bc"
if (Test-Path $bc) { Remove-Item $bc -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory("$PSScriptRoot\lib\bouncycastle-src.zip", $bc)

# Left by older builds, which had BouncyCastle in a file of its own
foreach ($old in "$bin\BouncyCastle.CF.dll", "$test\BouncyCastle.CF.dll") { if (Test-Path $old) { Remove-Item $old } }
Copy-Item "$PSScriptRoot\lib\roots.pem" $bin -Force
$refs = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms' | ForEach-Object { "/r:$ref\$_.dll" })
# BouncyCastle is compiled into the program, so that the device has no DLL to find.
# Warnings about its code are left out.
& $csc35 /nologo /noconfig /nostdlib /target:winexe /main:PartDbScanner.Program /optimize /warn:4 /define:NETCF_2_0 "/win32icon:$PSScriptRoot\src\app.ico" "/out:$bin\PartDbScanner.exe" $refs "$PSScriptRoot\src\*.cs" "/recurse:$bc\*.cs" |
    Where-Object { $_ -notmatch '^(.*\\)?obj\\bc\\.*(: warning |Location of symbol)' }
if ($LASTEXITCODE) { throw 'Device build failed' }

Copy-Item "$bin\PartDbScanner.exe" $test -Force
& $csc35 /nologo /noconfig /nostdlib "/out:$test\Tests.exe" $refs "/r:$bin\PartDbScanner.exe" "$PSScriptRoot\tests\Tests.cs" "$PSScriptRoot\tools\QrCode.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
& $csc4 /nologo "/out:$test\FakeServer.exe" "$PSScriptRoot\tests\FakeServer.cs"
if ($LASTEXITCODE) { throw 'Fake server build failed' }

# For the PC: shows a setup code to scan with the Dolphin
New-Item -ItemType Directory -Force "$PSScriptRoot\tools\out" | Out-Null
& $csc4 /nologo /target:winexe /optimize "/out:$PSScriptRoot\tools\out\SetupCode.exe" "$PSScriptRoot\tools\SetupCode.cs" "$PSScriptRoot\tools\QrCode.cs"
if ($LASTEXITCODE) { throw 'SetupCode build failed' }
# For the PC: copies files over USB, used by deploy.ps1
& $csc4 /nologo /platform:x64 /optimize "/out:$PSScriptRoot\tools\out\Deploy.exe" "$PSScriptRoot\tools\Deploy.cs"
if ($LASTEXITCODE) { throw 'Deploy build failed' }

$certs = "$test\certs"
New-Item -ItemType Directory -Force $certs | Out-Null
$i = New-Object Diagnostics.ProcessStartInfo "$test\FakeServer.exe", "`"$certs`""
$i.UseShellExecute = $false; $i.RedirectStandardOutput = $true; $i.CreateNoWindow = $true
$server = [Diagnostics.Process]::Start($i)
try {
    $ports = @()
    while (($line = $server.StandardOutput.ReadLine()) -ne 'ready') {
        if ($null -eq $line) { throw 'Fake server did not start' }
        $ports += $line.Replace(' ', '=')
    }
    & "$test\Tests.exe" $certs $ports
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
finally { if (-not $server.HasExited) { $server.Kill() } }
"Built $bin"
