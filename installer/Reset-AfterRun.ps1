# Reset-AfterRun.ps1 -- the room a run used, and the way back to the machine's own state (feature 17)
#
# Test-InstallerState.ps1 uninstalls after every case and fails a case whose reset left DbClone
# state. Two things stay outside that: residue no MSI owns (the retire log, the relaunch log, the
# files an app started by `/relaunch` wrote), and whatever a reset that failed could not remove.
# This script is the run's last step and closes both.
#
#   .\Reset-AfterRun.ps1                        # this run's packages, then the room they left
#   .\Reset-AfterRun.ps1 -WhatIf                # every action printed, nothing changed
#   .\Reset-AfterRun.ps1 -CustomFolder C:\DbCloneTest -TransitionFolder C:\DbCloneTest
#   .\Reset-AfterRun.ps1 -ResetUserData         # also take %LOCALAPPDATA%\DbClone whole
#
# It uninstalls only what the run's own records name: `identity.<role>.productCode` in
# `<OutDir>\<case>.json`, and a bundle row only when a record says the run installed a bundle *and*
# the row carries that version. A DbClone registration the records do not name is reported and left
# alone -- on this machine such a row is bug 04's evidence, and a reset script is the last thing that
# may destroy it.
#
# It never deletes a run result, and never touches the harness: the folder above this script and
# `<OutDir>` are refused as delete targets, and any folder that holds one of them is refused too.
# `%LOCALAPPDATA%\DbClone` holds the user's own settings and connections, so it is kept; only the
# files the run itself wrote (a write time at or after the run's first record) are removed unless
# -ResetUserData is given.
#
# A WebView2 runtime the bundle installed is permanent by design (Bundle.wxs: `Permanent="yes"`): it
# is shared with other software. No uninstaller of this product removes it, and neither does this.
#
# Exit 0: the machine answers the clean test of `D4`. Exit 1: something remains, and is named. Either
# way the verdict is written to `<OutDir>\reset.json`, beside the records it was read from.

[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$OutDir = "",
    [string]$CustomFolder = "",
    [string]$TransitionFolder = "",
    [string]$SeedFolder = "",
    [switch]$ResetUserData
)

$ErrorActionPreference = "Stop"

. "$PSScriptRoot\Read-InstallerState.ps1"

$script:Prefix = "DbClone"
$script:HarnessRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutDir) { $OutDir = Join-Path $script:HarnessRoot "artifacts\installer-state" }
$script:OutDir = $OutDir

$script:ProgramFilesTree = Join-Path $env:ProgramFiles "DbClone"
$script:ProgramDataTree = Join-Path $env:ProgramData "DbClone"
$script:UserDataTree = Join-Path $env:LOCALAPPDATA "DbClone"
$script:PackageCache = Join-Path $env:ProgramData "Package Cache"
$script:RelaunchLog = Join-Path $env:TEMP "dbclone-relaunch.log"
$script:StartMenuTree = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\DbClone"
$script:UninstalledExitCodes = @(0, 1605, 3010, 1641)   # 1605: the product was already absent
$script:Left = New-Object System.Collections.ArrayList    # what the verdict will report

# --- output ---------------------------------------------------------------------------------------

function Write-Step([string]$Message) {
    Write-Host "    $Message" -ForegroundColor DarkGray
}

function Write-Done([string]$Message) {
    Write-Host "OK      $Message" -ForegroundColor Green
}

function Write-Kept([string]$Message) {
    Write-Host "KEPT    $Message" -ForegroundColor Yellow
}

function Write-Left([string]$Message) {
    Write-Host "LEFT    $Message" -ForegroundColor Red
    [void]$script:Left.Add($Message)
}

# A removal that was attempted and failed, or was skipped by -WhatIf: the verdict below is what decides
# the exit code, so this line only says what happened to that one path.
function Write-Stuck([string]$Message) {
    Write-Host "STUCK   $Message" -ForegroundColor Red
}

# The run's last step leaves its own verdict beside the records: without it, "the reset ran" is a claim
# in a console window that closes, and `D4`'s clean test has no result anyone can read afterwards. Written
# under `apply` only -- a what-if pass changes nothing, and that includes the record of it.
function Write-ResetRecord([int]$Code) {
    if ($WhatIfPreference) { return }
    if (-not (Test-Path -LiteralPath $script:OutDir -PathType Container)) {
        New-Item -ItemType Directory -Path $script:OutDir -Force | Out-Null
    }

    $record = [ordered]@{
        case        = "reset"
        name        = "the machine after the run"
        mode        = "apply"
        verdict     = $(if ($Code -eq 0) { "clean" } else { "residue" })
        exitCode    = $Code
        records     = $records.Count
        startedUtc  = $(if ($runStart) { $runStart.ToString("o") } else { $null })
        finishedUtc = (Get-Date).ToUniversalTime().ToString("o")
        left        = @($script:Left)
    }

    $path = Join-Path $script:OutDir "reset.json"
    Set-Content -LiteralPath $path -Value ($record | ConvertTo-Json -Depth 6) -Encoding utf8
    Write-Step "verdict: $path"
}

# --- deletion, and the two paths it may not cross -------------------------------------------------

# A drive root keeps its separator (`C:\`), every other path loses it, so a comparison never reads
# `C:` as a folder name and never misses that `C:\` holds the harness.
function ConvertTo-NormalPath([string]$Path) {
    $full = Get-InputPath $Path
    if ($full.Length -gt 3) { $full = $full.TrimEnd("\") }
    return $full
}

function Test-Inside([string]$Path, [string]$Root) {
    if (-not $Path -or -not $Root) { return $false }
    $probe = ConvertTo-NormalPath $Path
    $anchor = ConvertTo-NormalPath $Root
    $prefix = if ($anchor.EndsWith("\")) { $anchor } else { "$anchor\" }
    return ($probe -ieq $anchor) -or $probe.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)
}

# A run result and the harness are never delete targets, and neither is a folder that holds them.
function Test-Protected([string]$Path) {
    return (Test-Inside $Path $script:HarnessRoot) -or (Test-Inside $script:HarnessRoot $Path) -or
           (Test-Inside $Path $script:OutDir) -or (Test-Inside $script:OutDir $Path)
}

function Get-TreeSize([string]$Path) {
    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File -Force -ErrorAction SilentlyContinue)
    $sum = ($files | Measure-Object -Property Length -Sum).Sum
    return [pscustomobject]@{ Count = $files.Count; Bytes = [long]$(if ($sum) { $sum } else { 0 }) }
}

# A folder this product may own: absent, empty, or carrying `DbClone.exe`. Anything else is the
# operator's own data, so it is neither removed nor read as a payload root.
function Test-ProductFolder([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    if (Test-Path -LiteralPath (Join-Path $Path "DbClone.exe")) { return $true }
    return (Get-TreeSize $Path).Count -eq 0
}

function Remove-Tree([string]$Path, [string]$Reason) {
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    if (Test-Protected $Path) {
        Write-Kept "$Path -- the harness or a run result lives there, so it is never a delete target"
        return $false
    }

    $size = Get-TreeSize $Path
    $action = "remove $Reason ($($size.Count) file(s), $($size.Bytes) bytes)"
    if (-not $PSCmdlet.ShouldProcess($Path, $action)) { return $false }

    Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $Path) {
        Write-Stuck "$Path -- still there after the removal ($Reason)"
        return $false
    }
    Write-Done "removed $Path ($Reason)"
    return $true
}

function Remove-Log([string]$Path, [string]$Reason) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $true }
    if (-not $PSCmdlet.ShouldProcess($Path, "remove $Reason")) { return $false }

    Remove-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $Path) {
        Write-Stuck "$Path -- still there after the removal ($Reason)"
        return $false
    }
    Write-Done "removed $Path ($Reason)"
    return $true
}

# --- the run's own records: what may be uninstalled, and from when ---------------------------------

function Get-RunRecords {
    if (-not (Test-Path -LiteralPath $script:OutDir -PathType Container)) { return @() }
    $rows = New-Object System.Collections.ArrayList
    foreach ($file in (Get-ChildItem -LiteralPath $script:OutDir -Filter *.json -File -ErrorAction SilentlyContinue)) {
        # `reset.json` and `run.json` are the scripts' own verdicts, never case records: counting one
        # would add a record the run never wrote, and an older run's reset would date this run's
        # cleanup window.
        if ($file.Name -in @("reset.json", "run.json")) { continue }
        try { [void]$rows.Add((Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json)) }
        catch { Write-Step "unreadable record, skipped: $($file.Name)" }
    }
    return @($rows)
}

function Get-RecordIdentity($Record, [string]$Role) {
    if (-not $Record.identity) { return $null }
    $property = $Record.identity.PSObject.Properties[$Role]
    if ($null -eq $property) { return $null }
    return $property.Value
}

function Get-RunProductCodes($Records) {
    $codes = [ordered]@{}
    foreach ($record in $Records) {
        foreach ($role in @("built", "seed", "control")) {
            $identity = Get-RecordIdentity $record $role
            if (-not $identity -or $identity.kind -ne "msi" -or -not $identity.productCode) { continue }
            $code = ([string]$identity.productCode).ToUpperInvariant()
            if (-not $codes.Contains($code)) { $codes[$code] = "$($record.case)/$role" }
        }
    }
    return $codes
}

function Get-RunBundleVersions($Records) {
    $versions = New-Object System.Collections.ArrayList
    foreach ($record in $Records) {
        foreach ($role in @("built", "seed", "control")) {
            $identity = Get-RecordIdentity $record $role
            if (-not $identity -or $identity.kind -ne "bundle" -or -not $identity.fileVersion) { continue }
            $version = ([string]$identity.fileVersion).Trim()
            if (-not $versions.Contains($version)) { [void]$versions.Add($version) }
        }
    }
    return @($versions)
}

function Get-RunStartUtc($Records) {
    $stamps = New-Object System.Collections.ArrayList
    foreach ($record in $Records) {
        if (-not $record.startedUtc) { continue }
        try { [void]$stamps.Add(([datetime]::Parse([string]$record.startedUtc, [System.Globalization.CultureInfo]::InvariantCulture)).ToUniversalTime()) }
        catch { }
    }
    if ($stamps.Count -eq 0) { return $null }
    return ($stamps | Measure-Object -Minimum).Minimum
}

# --- uninstalling, only what the records name ------------------------------------------------------

function Invoke-MsiUninstall([string]$Code, [string]$Origin) {
    Write-Step "msiexec /x $Code ($Origin)"
    if ($PSCmdlet.ShouldProcess($Code, "uninstall the package this run installed ($Origin)")) {
        $process = Start-Process -FilePath "msiexec.exe" -ArgumentList "/x $Code /qn /norestart" -Wait -PassThru -NoNewWindow
        if ($script:UninstalledExitCodes -notcontains $process.ExitCode) {
            Write-Left "msiexec /x $Code returned $($process.ExitCode) ($Origin)"
            return
        }
        Write-Done "uninstalled $Code (exit $($process.ExitCode), $Origin)"
    }
}

function Invoke-BundleUninstall($Records) {
    $versions = Get-RunBundleVersions $Records
    if ($versions.Count -eq 0) { return }

    $rows = @(Get-ProductRows | Where-Object {
            $_.displayName -like "$($script:Prefix)*" -and $_.quietUninstallString -and
            ($_.displayVersion -and $versions -contains ([string]$_.displayVersion).Trim())
        })
    if ($rows.Count -eq 0) { return }

    foreach ($row in $rows) {
        Write-Step "the bundle the run installed: $($row.displayName) $($row.displayVersion)"
        if ($PSCmdlet.ShouldProcess($row.displayName, "run the bundle's own uninstaller")) {
            $null = Start-Process -FilePath "cmd.exe" -ArgumentList "/c `"$($row.quietUninstallString)`"" -Wait -PassThru -NoNewWindow
        }
    }
}

# --- the run ---------------------------------------------------------------------------------------

Write-Host "Reset after an installer-state run -- $(if ($WhatIfPreference) { 'what-if' } else { 'apply' })" -ForegroundColor Cyan
Write-Step "harness (never deleted): $($script:HarnessRoot)"
Write-Step "run results (never deleted): $($script:OutDir)"

$isElevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isElevated) {
    Write-Kept "this shell is not elevated: a per-machine uninstall will be refused by msiexec, and reported below"
}

$records = @(Get-RunRecords)
$runStart = Get-RunStartUtc $records
Write-Step "$($records.Count) run record(s)$(if ($runStart) { ", first started $($runStart.ToString('o'))" })"

Write-Host "`n--- the packages this run installed" -ForegroundColor Cyan
if ($records.Count -eq 0) {
    Write-Step "no record names a package, so nothing is uninstalled; only the room below is taken back"
}
Invoke-BundleUninstall $records
$codes = Get-RunProductCodes $records
foreach ($code in $codes.Keys) {
    Invoke-MsiUninstall $code $codes[$code]
}

# What no install owns is taken back whether or not a registration remains: the relaunch channel is
# the bootstrapper's own. `%ProgramData%\DbClone` is different -- the package installs its icon there and
# registers it as the entry's own, so while a registration remains that file is an installation's, not the
# run's: only the retire log this run's update wrote goes, and the tree leaves with the registration.
Write-Host "`n--- what no install owns" -ForegroundColor Cyan
$null = Remove-Log $script:RelaunchLog "the bootstrapper's relaunch channel"

$registrations = @(Get-ProductRows | Where-Object { $_.displayName -like "$($script:Prefix)*" })
$retireWritten = $false
if ($runStart -and (Test-Path -LiteralPath $script:LegacyRetireLog -PathType Leaf)) {
    $retireWritten = (Get-Item -LiteralPath $script:LegacyRetireLog).LastWriteTimeUtc -ge $runStart
}
if ($registrations.Count -eq 0) {
    $null = Remove-Tree $script:ProgramDataTree "the installer's own record, owned by no MSI"
}
elseif ($retireWritten) {
    $null = Remove-Log $script:LegacyRetireLog "the retire log this run's update wrote, beside a registration that owns $($script:ProgramDataTree)"
}
else {
    Write-Kept "$($script:ProgramDataTree) -- older than this run, and an install still owns it"
}

# A cached package, a payload folder and a Start Menu folder are an install's own property: they are
# orphans only when no DbClone registration remains. While one does, they belong to that install, and
# a reset script is not the tool that repairs it.
Write-Host "`n--- what an install owns" -ForegroundColor Cyan
if ($registrations.Count -gt 0) {
    Write-Kept "a DbClone registration remains ($(($registrations | ForEach-Object { $_.displayName }) -join ', ')): its cache, payload and Start Menu folders stay"
}
else {
    if (Test-Path -LiteralPath $script:PackageCache -PathType Container) {
        foreach ($item in @(Get-ChildItem -LiteralPath $script:PackageCache -Directory -ErrorAction SilentlyContinue)) {
            if ($item.Name -like "$($script:Prefix)*") { $null = Remove-Tree $item.FullName "a cached package no registration names" }
        }
    }
    foreach ($drive in @(Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -match '^[A-Za-z]:\\$' })) {
        $candidate = Join-Path $drive.Root "Program Files\DbClone"
        if ($candidate -ine $script:ProgramFilesTree) { $null = Remove-Tree $candidate "a payload folder no registration names" }
    }
    $null = Remove-Tree $script:ProgramFilesTree "a payload folder no registration names"
    $null = Remove-Tree $script:StartMenuTree "a Start Menu folder no uninstall is left to remove"
}

# The user's own data is theirs: -ResetUserData takes it whole, otherwise only the files this run
# wrote go, and only the folders those files lived in while they are empty. WebView2, settings and
# connections are never swept.
Write-Host "`n--- the user's own data" -ForegroundColor Cyan
if ($ResetUserData) {
    $null = Remove-Tree $script:UserDataTree "the operator asked for the user's own data to go (-ResetUserData)"
}
elseif (-not $runStart) {
    Write-Kept "$($script:UserDataTree) -- no record dates this run, so nothing in it is attributed to it"
}
elseif (-not (Test-Path -LiteralPath $script:UserDataTree -PathType Container)) {
    Write-Step "absent: $($script:UserDataTree)"
}
else {
    $written = @(Get-ChildItem -LiteralPath $script:UserDataTree -Recurse -File -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTimeUtc -ge $runStart })
    $parents = New-Object System.Collections.ArrayList
    foreach ($file in $written) {
        if (Remove-Log $file.FullName "written by this run") { [void]$parents.Add($file.DirectoryName) }
    }
    foreach ($start in @($parents | Sort-Object -Unique)) {
        $current = $start
        while ($current -and (Test-Inside $current $script:UserDataTree)) {
            if (-not (Test-Path -LiteralPath $current -PathType Container)) { $current = Split-Path -Parent $current; continue }
            if (@(Get-ChildItem -LiteralPath $current -Force -ErrorAction SilentlyContinue).Count -gt 0) { break }
            if (-not $PSCmdlet.ShouldProcess($current, "remove a folder this run emptied")) { break }
            Remove-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
            $current = Split-Path -Parent $current
        }
    }
    Write-Step "kept: $($script:UserDataTree) minus the $($written.Count) file(s) this run wrote"
}

$folders = @(@{ Path = $CustomFolder; Reason = "-CustomFolder" },
             @{ Path = $TransitionFolder; Reason = "-TransitionFolder" },
             @{ Path = $SeedFolder; Reason = "-SeedFolder" })
foreach ($folder in $folders) {
    if (-not $folder.Path) { continue }
    $path = ConvertTo-NormalPath $folder.Path
    if (-not (Test-Path -LiteralPath $path)) { continue }

    if (-not (Test-ProductFolder $path)) {
        Write-Kept "$path -- holds files that are not this product's ($($folder.Reason)), so it is left alone"
        continue
    }
    $null = Remove-Tree $path "$($folder.Reason) folder the run installed into"
}

# --- the verdict: the same clean test `D4` applies before every case --------------------------------

Write-Host "`n--- the machine's own state" -ForegroundColor Cyan

$roots = New-Object System.Collections.ArrayList
[void]$roots.Add($script:ProgramFilesTree)
foreach ($drive in @(Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -match '^[A-Za-z]:\\$' })) {
    [void]$roots.Add((Join-Path $drive.Root "Program Files\DbClone"))
}
foreach ($folder in $folders) {
    if (-not $folder.Path) { continue }
    $path = ConvertTo-NormalPath $folder.Path
    if (Test-ProductFolder $path) { [void]$roots.Add($path) }
}

$state = New-InstallerState -DeclaredRoot $roots.ToArray() -StartMenuFolder $script:StartMenuTree

foreach ($row in @($state.products)) {
    if ($row.displayName -like "$($script:Prefix)*") { [void]$script:Left.Add("an Apps & features entry '$($row.displayName)' in $($row.hive)") }
}
foreach ($marker in @($state.markers)) {
    if ($marker.name -ieq "InstallPath" -and $marker.value) { [void]$script:Left.Add("the HKLM\SOFTWARE\DbClone InstallPath marker '$(([string]$marker.value).TrimEnd('\'))'") }
}
foreach ($row in @($state.cache)) {
    if ($row.name -like "$($script:Prefix)*") { [void]$script:Left.Add("the Package Cache folder '$($row.name)'") }
}
foreach ($entry in @($state.payload)) {
    if ($entry.exists) { [void]$script:Left.Add("the payload folder '$(([string]$entry.root).TrimEnd('\'))'") }
}
if (Test-Path -LiteralPath $script:ProgramDataTree) { [void]$script:Left.Add("the folder '$($script:ProgramDataTree)'") }
if (Test-Path -LiteralPath $script:RelaunchLog) { [void]$script:Left.Add("the file '$($script:RelaunchLog)'") }

Write-Step "kept: $($script:OutDir) ($($records.Count) record(s), untouched)"
Write-Step "kept: WebView2, if the bundle installed it -- permanent by design, shared with other software"

if ($script:Left.Count -eq 0) {
    Write-Host "`nThe machine answers the clean test: no DbClone state is left." -ForegroundColor Green
    Write-ResetRecord 0
    exit 0
}

Write-Host "`nThe machine still carries DbClone state:" -ForegroundColor Red
if ($registrations.Count -gt 0) {
    Write-Host "  note: a DbClone install this run did not create is registered ($(($registrations | ForEach-Object { $_.displayName }) -join ', ')); what it owns is not this run's residue." -ForegroundColor Yellow
}
foreach ($item in $script:Left) { Write-Host "  - $item" -ForegroundColor Red }
Write-ResetRecord 1
exit 1
