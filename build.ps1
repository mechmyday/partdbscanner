# Builds bin\ (everything the Dolphin needs), then tests it on this PC.
# Needs only the C# compilers that come with Windows' .NET Framework 3.5 and 4.
$ErrorActionPreference = 'Stop'
$csc35 = "$env:windir\Microsoft.NET\Framework\v3.5\csc.exe"
$csc4 = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$ref = "$PSScriptRoot\netcf"
$bin = "$PSScriptRoot\bin"
$test = "$PSScriptRoot\tests\out"
New-Item -ItemType Directory -Force $bin, $test | Out-Null

Copy-Item "$PSScriptRoot\lib\BouncyCastle.CF.dll", "$PSScriptRoot\lib\roots.pem" $bin -Force
$refs = @('mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms' | ForEach-Object { "/r:$ref\$_.dll" })
$refs += "/r:$bin\BouncyCastle.CF.dll"
& $csc35 /nologo /noconfig /nostdlib /target:winexe /optimize /warn:4 "/out:$bin\PartDbScanner.exe" $refs "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE) { throw 'Device build failed' }

Copy-Item "$bin\PartDbScanner.exe", "$bin\BouncyCastle.CF.dll" $test -Force
& $csc35 /nologo /noconfig /nostdlib "/out:$test\Tests.exe" $refs "/r:$bin\PartDbScanner.exe" "$PSScriptRoot\tests\Tests.cs"
if ($LASTEXITCODE) { throw 'Test build failed' }
& $csc4 /nologo "/out:$test\FakeServer.exe" "$PSScriptRoot\tests\FakeServer.cs"
if ($LASTEXITCODE) { throw 'Fake server build failed' }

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
