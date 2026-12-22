# Builds the app and copies it to the Dolphin over USB (needs Windows Mobile Device Center).
#   deploy.ps1            build, test, copy
#   deploy.ps1 -NoBuild   copy what is in bin\
#   deploy.ps1 -GetLog    only fetch log.txt from the Dolphin, to bin\device-log.txt
param([string]$Folder = '\My Documents', [switch]$NoBuild, [switch]$GetLog)
$ErrorActionPreference = 'Stop'
$tool = "$PSScriptRoot\tools\out\Deploy.exe"
$Folder = $Folder.TrimEnd('\')

if ($GetLog) {
    & $tool get "$Folder\log.txt" "$PSScriptRoot\bin\device-log.txt"
    if ($LASTEXITCODE) { throw 'Could not fetch the log' }
    return
}

if (-not $NoBuild) { & "$PSScriptRoot\build.ps1" }

# settings.txt on the device is never touched
$check = "$PSScriptRoot\tools\out\readback.tmp"
foreach ($name in 'roots.pem', 'PartDbScanner.exe') {
    $file = "$PSScriptRoot\bin\$name"
    & $tool copy $file "$Folder\$name"
    if ($LASTEXITCODE) { throw "$name was not copied" }
    & $tool get "$Folder\$name" $check | Out-Null
    if ($LASTEXITCODE -or (Get-FileHash $check).Hash -ne (Get-FileHash $file).Hash) { throw "$name on the Dolphin differs from the PC's copy" }
    Remove-Item $check
}
"Verified. Start $Folder\PartDbScanner.exe on the Dolphin."
