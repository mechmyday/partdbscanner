# Sets up the Dolphin over USB (needs Windows Mobile Device Center, and build.ps1 run once).
#   setup-device.ps1                 Start menu shortcut for the app, and ScanWedge starts by itself
#   setup-device.ps1 -Button Left    also opens the app with that button, and starts HotKeys by itself
#   setup-device.ps1 -ListButtons    only lists the buttons and what they do now
#   setup-device.ps1 -Undo           puts back what this script changed
#   -WhatIf   only reads the device and prints what would be done
#   -Force    replaces a different shortcut or button assignment (needed for any button in use)
# The old values are kept in bin\device-undo.json. Do not delete it if you may want -Undo.
param([string]$Button, [string]$Folder = '\My Documents', [switch]$ListButtons, [switch]$Undo, [switch]$Force, [switch]$WhatIf)
$ErrorActionPreference = 'Stop'
$tool = "$PSScriptRoot\tools\out\Deploy.exe"
$undoFile = "$PSScriptRoot\bin\device-undo.json"
$temp = "$PSScriptRoot\tools\out\setup.tmp"
$keys = 'HKLM\Software\Microsoft\Shell\Keys'
$tools = '\Program Files\Power Tools'
$app = "$($Folder.TrimEnd('\'))\PartDbScanner.exe"
$startMenu = '\Windows\Start Menu\Programs\Part-DB.lnk'
$scanWedge = '\Windows\StartUp\ScanWedge.lnk'
$hotKeys = '\Windows\StartUp\HotKeys.lnk'
if (-not (Test-Path $tool)) { throw 'Run build.ps1 first: it makes tools\out\Deploy.exe' }

function Invoke-Tool([string[]]$Arguments) {
    # Not with &, because PowerShell 5.1 garbles arguments with quotes in them, and button values have those
    $quoted = $Arguments | ForEach-Object { '"' + (($_ -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1') + '"' }
    $i = New-Object Diagnostics.ProcessStartInfo $tool, ($quoted -join ' ')
    $i.UseShellExecute = $false; $i.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($i)
    $output = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    if ($p.ExitCode) { throw "Deploy.exe $($Arguments[0]) failed (exit code $($p.ExitCode))" }
    $output -split "`r?`n" | Where-Object { $_ }
}

function Test-DeviceFile([string]$Path) {
    $parent = Split-Path $Path
    $lines = @(Invoke-Tool 'list', $parent)
    # None of the folders used here is ever empty, so this is a failed read, not a missing file
    if (-not $lines) { throw "Cannot list $parent on the Dolphin" }
    $name = [regex]::Escape((Split-Path $Path -Leaf))
    [bool]($lines -match "^ *[\d.,\s]+ \d{4}-\d\d-\d\d \d\d:\d\d $name$")
}

# The text of a shortcut on the device, or $null if there is none
function Get-Shortcut([string]$Path) {
    if (-not (Test-DeviceFile $Path)) { return $null }
    Invoke-Tool 'get', $Path, $temp | Out-Null
    $text = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($temp))
    Remove-Item $temp
    $text
}

function Set-Shortcut([string]$Path, [string]$Text) {
    [IO.File]::WriteAllBytes($temp, [Text.Encoding]::GetEncoding(28591).GetBytes($Text))
    Invoke-Tool 'copy', $temp, $Path | Out-Null
    Remove-Item $temp
}

function Get-ShortcutText([string]$Program) { $quoted = "`"$Program`""; "$($quoted.Length)#$quoted" }

function Get-Buttons {
    $list = @(); $current = $null
    foreach ($line in Invoke-Tool 'reg', $keys, '1') {
        if ($line -match '^\[(.+)\]$') {
            $current = [pscustomobject]@{ Name = ''; Key = $Matches[1]; Runs = $null }
            if ($current.Key -ne $keys) { $list += $current }
        }
        else {
            $name, $type, $data = $line -split "`t", 3
            if ($name -eq 'Name') { $current.Name = $data }
            if ($name -eq '@' -and $type -eq 'string') { $current.Runs = $data }
        }
    }
    $list | Sort-Object Key
}

# What is on the device now, for either kind of change
function Get-Current($Change) {
    if ($Change.Kind -eq 'file') { return Get-Shortcut $Change.Target }
    $found = @(Get-Buttons | Where-Object { $_.Key -eq $Change.Target })
    if (-not $found) { throw "$($Change.Target) is not on this Dolphin" }
    $found[0].Runs
}

function Set-Current($Change, $Value) {
    if ($Change.Kind -eq 'button') { Invoke-Tool 'setreg', $Change.Target, '@', $Value | Out-Null }
    elseif ($null -eq $Value) { Invoke-Tool 'delete', $Change.Target | Out-Null }
    else { Set-Shortcut $Change.Target $Value }
    if ((Get-Current $Change) -cne $Value) { throw "$($Change.Target) on the Dolphin is not what was written" }
}

function Format-Value($Value) { if ($null -eq $Value) { '(nothing)' } else { $Value } }

function Read-Undo {
    if (Test-Path $undoFile) { @((Get-Content $undoFile -Raw -Encoding UTF8 | ConvertFrom-Json).Changes) }
}

function Write-Undo($Changes) {
    if (-not $Changes) { if (Test-Path $undoFile) { Remove-Item $undoFile }; return }
    New-Item -ItemType Directory -Force (Split-Path $undoFile) | Out-Null
    ConvertTo-Json @{ Changes = @($Changes) } -Depth 4 | Set-Content $undoFile -Encoding UTF8
}

if ($ListButtons) {
    Get-Buttons | Format-Table Name, @{ n = 'Runs'; e = { Format-Value $_.Runs } }, Key -AutoSize | Out-String -Width 200
    "HotKeys starts by itself: $(if (Test-DeviceFile $hotKeys) { 'yes' } else { 'no' })"
    return
}

if ($Undo) {
    $saved = @(Read-Undo)
    if (-not $saved) { "Nothing to undo: $undoFile does not exist"; return }
    # Look at everything first, so that a refusal leaves nothing half done
    $todo = @(); $refused = @()
    foreach ($c in $saved) {
        $now = Get-Current $c
        if ($now -ceq $c.Old) { "Already back: $($c.Target)"; continue }
        "To put back: $($c.Target)`n  now:    $(Format-Value $now)`n  before: $(Format-Value $c.Old)"
        if ($now -cne $c.New) { $refused += $c.Target }
        $todo += $c
    }
    if ($refused -and -not $Force) {
        $text = "Changed since by something else, so -Force is needed: $($refused -join ', ')"
        if ($WhatIf) { $text } else { throw "$text. Nothing was changed." }
    }
    if ($WhatIf) { 'Nothing was changed (-WhatIf).'; return }
    foreach ($c in $todo) { Set-Current $c $c.Old }
    Write-Undo @()
    'Undone and verified.'
    return
}

$plan = @(
    [pscustomobject]@{ Kind = 'file'; Target = $startMenu; Old = $null; New = Get-ShortcutText $app; Needs = $app }
    [pscustomobject]@{ Kind = 'file'; Target = $scanWedge; Old = $null; New = Get-ShortcutText "$tools\ScanWedge.exe"; Needs = "$tools\ScanWedge.exe" }
)
if ($Button) {
    $all = @(Get-Buttons)
    $chosen = @($all | Where-Object { $_.Name -eq $Button })
    if ($chosen.Count -ne 1) { throw "No button is called $Button. There are: $(($all | ForEach-Object { $_.Name }) -join ', ')" }
    # Honeywell's manual: button assignments work only while HotKeys runs
    $plan += [pscustomobject]@{ Kind = 'file'; Target = $hotKeys; Old = $null; New = Get-ShortcutText "$tools\HotKeys.exe"; Needs = "$tools\HotKeys.exe" }
    $plan += [pscustomobject]@{ Kind = 'button'; Target = $chosen[0].Key; Old = $null; New = "`"$startMenu`""; Needs = $null }
    if ($chosen[0].Runs -like '*<Scan*') { "Note: the $Button button scans now, and would no longer. The SCAN key is not affected." }
}

# Look at everything first, so that a refusal leaves nothing half done
$todo = @(); $refused = @()
foreach ($c in $plan) {
    if ($c.Needs -and -not (Test-DeviceFile $c.Needs)) { throw "$($c.Needs) is not on the Dolphin. Nothing was changed." }
    $c.Old = Get-Current $c
    if ($c.Old -ceq $c.New) { "Already set: $($c.Target)"; continue }
    "To set: $($c.Target)`n  now: $(Format-Value $c.Old)`n  new: $($c.New)"
    if ($c.Old) { $refused += $c.Target }
    $todo += $c
}
if ($refused -and -not $Force) {
    $text = "Already in use, so -Force is needed: $($refused -join ', ')"
    if ($WhatIf) { $text } else { throw "$text. Nothing was changed." }
}
if ($WhatIf) { 'Nothing was changed (-WhatIf).'; return }

foreach ($c in $todo) {
    # Saved before the change. A second run keeps the oldest value, which is the one to go back to.
    $saved = @(Read-Undo)
    $known = @($saved | Where-Object { $_.Target -eq $c.Target })
    if ($known) { $known[0].New = $c.New } else { $saved += $c | Select-Object Kind, Target, Old, New }
    Write-Undo $saved
    Set-Current $c $c.New
}
if ($todo) { "Done and verified. The old values are in $undoFile. Restart the Dolphin to start the new programs." }
else { 'Nothing to do.' }
