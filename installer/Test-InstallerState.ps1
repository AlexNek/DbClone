# Test-InstallerState.ps1 — the install matrix (feature 17, plan `D4`–`D9`)
#
# Installs the artifacts and reads the machine, on a disposable runner only: a Windows Sandbox (see
# `installer/WindowsSandbox/`) or an operator-supplied machine that nobody minds losing. This machine is
# never a test bed: `D4`'s guard refuses a machine that still carries DbClone state unless `-Force` is
# given.
#
#   .\Test-InstallerState.ps1 -List
#   .\Test-InstallerState.ps1 -Case "clean MSI install, then read it" -BuiltMsi ..\artifacts\DbClone-2.1.0.msi -Enforce
#   .\Test-InstallerState.ps1 -Case all -BuiltMsi <msi> -BuiltSetup <exe> -PreviousDir ..\artifacts\previous -Enforce
#   .\Test-InstallerState.ps1 -Case "an update keeps the custom folder" -BuiltMsi <msi> -BuiltSetup <exe> -TransitionFolder C:\DbCloneTest -Report
#   .\Test-InstallerState.ps1 -Case "previous MSI upgraded by the built MSI" -BuiltMsi <msi> -SeedFolder C:\DbClonePrev -Report
#
# A case is named by its description: that is what a run prints and what `-Case` takes (a piece of it is
# enough when it names one case). The plan's table calls the same cases `M1`-`M9`; those references cannot
# be renamed, so they stay in the record's file name and its `case` field — where a run is matched back to
# the table — and nowhere a person reads.
#
# Every case is a count or an exact value, and `D2`'s one-spelling rule is applied to every path it
# compares: one trailing backslash trimmed. A case ends by returning the machine to `D4`'s clean state.
#
# Modes (`D9`): a case is `enforce` only when it is registered that way in the table below AND
# `-Enforce` is given; `-Report` records and never exits 1. The table registers every case as `report`
# today, because a baseline is written from a passing run -- the first live run (2026-12-11) left M1 and
# M4 mismatched -- and because the bundle-seeded transition and the downgrade control wait for a change
# outside this folder (`bugs/04`, `bugs/06`). The comment on each row names the phase that flips it.
#
# A record says what the case read AND what it expected: `outcome` is what the case did, `verdict` is
# whether what it read is what the plan fixes, and `checks` carries one row per observation with its
# expected value beside the observed one. Without those three a run's result is nine files a person has
# to read by hand -- which is what the first live run was. The console text of the run is written to
# `<OutDir>\run.log` beside the records, the run's own last sweep is `<OutDir>\run.json`, and
# `Reset-AfterRun.ps1` leaves its verdict in `reset.json`.

param(
    [string[]]$Case = @(),
    [string]$BuiltMsi = "",
    [string]$BuiltSetup = "",
    [string]$PreviousMsi = "",
    [string]$PreviousSetup = "",
    [string]$PreviousDir = "",
    [string]$CustomFolder = "",
    [string]$TransitionFolder = "",
    [string]$SeedFolder = "",
    [string]$OutDir = "",
    [switch]$List,
    [switch]$Enforce,
    [switch]$Report,
    [switch]$WriteBaseline,
    [switch]$NoTranscript,
    [switch]$Force
)

$ErrorActionPreference = "Stop"

. "$PSScriptRoot\Read-InstallerState.ps1"

# --- constants the product owns -------------------------------------------------------------------

$script:Prefix = "DbClone"
$script:BundleProviderKey = "0A456B98-678F-49F7-887D-484F24F29398"
$script:ControlSeedName = "DbClone-1.0.0.msi"
$script:ControlSetupName = "DbClone-Setup-1.5.2.exe"
$script:TransitionSeedName = "DbClone-1.5.2.msi"
$script:RetireHardBoundSeconds = 300   # the bound the helper itself waits (retire-legacy.ps1)
$script:RetireQuietSeconds = 60        # no new line for this long: the part never opened
$script:RebootExitCodes = @(0, 3010, 1641)

$script:ProductRoot = Join-Path $env:ProgramFiles "DbClone"
$script:DefaultStartMenu = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\DbClone"

# The folders a case installs into are parameters, never constants: a constant names one machine's volumes,
# and any writable volume is valid. What matters is that the folder is not the product's default one.
# An empty value fails the case with the switch it needs rather than installing to a guessed path.
$script:CustomFolder = if ($CustomFolder) { $CustomFolder.TrimEnd("\") } else { "" }
$script:TransitionFolder = if ($TransitionFolder) { $TransitionFolder.TrimEnd("\") } else { "" }
$script:SeedFolder = if ($SeedFolder) { $SeedFolder.TrimEnd("\") } else { "" }

# The run's first moment: the cutoff a started application's own log is kept by
# (`Save-RunApplicationEvidence`). The relaunch the run must end is identified by the executable the
# bootstrapper reports, never by a folder it configured or by how recently a process started.
$script:RunStart = Get-Date

if (-not $OutDir) { $OutDir = Join-Path (Split-Path -Parent $PSScriptRoot) "artifacts\installer-state" }
$script:BaselineDir = Join-Path $PSScriptRoot "tests"

# --- the matrix, and each case's own mode ---------------------------------------------------------

# Two names per case. `Name` is the description — the only name a person reads or types, and the one a line
# of output carries. `Id` is the plan's table reference: fixed by a table that cannot be renamed, so it is
# never printed and never needed to run a case. It survives in the record's file name (`<id>.json`) and its
# `case` field, which is where a report is matched back to the table.
$script:Cases = @(
    # Phase 3 flips the clean-install pair to `enforce` in the change that records their first baselines.
    [ordered]@{ Id = "M1"; Name = "clean MSI install, then read it"; Mode = "report" },
    [ordered]@{ Id = "M2"; Name = "clean bundle install, then read it"; Mode = "report" },
    # Phase 4: a transition case runs only where the built version is above its seed (D5's ordering).
    [ordered]@{ Id = "M3"; Name = "previous MSI upgraded by the built MSI"; Mode = "report" },
    # Bug 04's remedy now finds the row by its provider key, so this case's assertion is the corrected
    # requirement; it stays `report` until a live run passes it, and that run's record is where the flip
    # to `enforce` lands (E22, D9).
    [ordered]@{ Id = "M4"; Name = "bundle-seeded machine, then the built MSI"; Mode = "report" },
    [ordered]@{ Id = "M5"; Name = "the same MSI installed twice"; Mode = "report" },
    [ordered]@{ Id = "M6"; Name = "uninstall after a clean install leaves nothing"; Mode = "report" },
    [ordered]@{ Id = "M7"; Name = "custom install folder"; Mode = "report" },
    # Stays `report` until bugs/06's owed live update is recorded (D9).
    [ordered]@{ Id = "M8"; Name = "an update keeps the custom folder"; Mode = "report" },
    # The recorded control: its failure is the point, so it is never enforced (D8, D9). `Control` keeps its
    # verdict `recorded` even when every check matches -- on this case a match means the defect reproduced.
    [ordered]@{ Id = "M9"; Name = "the downgrade control (its failure is the result)"; Mode = "report"; Control = $true }
)

# The clean install and its uninstall are one pair, and the pair runs first (D5, W37): the uninstall
# case's `msiexec /x` is the clean install case's reset.
$script:Schedule = @("M1", "M6", "M2", "M3", "M4", "M5", "M7", "M8", "M9")

# A request is a description, a piece of one, or — when a run is matched back to the plan's table — a
# reference. It resolves to one case or to nothing: a piece that names two is refused by name, and the
# caller says which cases it could have meant.
function Resolve-CaseRequest([string]$Value) {
    $needle = $Value.Trim()

    $hits = @($script:Cases | Where-Object { $_.Id -ieq $needle })
    if ($hits.Count -eq 0) { $hits = @($script:Cases | Where-Object { $_.Name -ieq $needle }) }
    if ($hits.Count -eq 0 -and $needle) {
        $hits = @($script:Cases | Where-Object { $_.Name.IndexOf($needle, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 })
    }

    if ($hits.Count -eq 1) { return [string]$hits[0].Id }

    if ($hits.Count -eq 0) {
        Write-Host "No case is called '$Value'. -List prints the names." -ForegroundColor Red
        return ""
    }

    Write-Host "'$Value' names $($hits.Count) cases — say more: $(($hits | ForEach-Object { $_.Name }) -join ' | ')" -ForegroundColor Red
    return ""
}

# --- output ---------------------------------------------------------------------------------------

function Write-Step([string]$message) {
    Write-Host "    $message" -ForegroundColor DarkGray
}

function Get-CaseName([string]$id) {
    $row = @($script:Cases | Where-Object { $_.Id -eq $id }) | Select-Object -First 1
    if ($row) { return [string]$row.Name }
    return $id
}

function Write-CasePass([string]$id) {
    Write-Host "PASS    $(Get-CaseName $id)" -ForegroundColor Green
}

function Write-CaseReport([string]$id, [string]$detail) {
    Write-Host "REPORT  $(Get-CaseName $id) — $detail" -ForegroundColor Yellow
}

# A failure and a skip carry their reason into the record: the console line is gone when the window
# closes, and a record that says `failed` without saying why is the defect the first live run exposed.
function Write-CaseFail([string]$id, [string]$rule, [string]$detail) {
    Write-Host "FAILED  $(Get-CaseName $id) — ${rule}: $detail" -ForegroundColor Red
    [void]$script:Reasons.Add("${rule}: $detail")
}

function Write-Skip([string]$id, [string]$reason) {
    Write-Host "SKIP    $(Get-CaseName $id) — $reason" -ForegroundColor Yellow
    [void]$script:Reasons.Add("skipped: $reason")
}

# The run's own console text, written beside the records (`D3`): a `reported` case's reason used to exist
# only in the window it scrolled past, and the README's two commands have no wrapper to keep one for them.
$script:OwnTranscript = $false

function Exit-Run([int]$code) {
    if ($script:OwnTranscript) {
        try { Stop-Transcript | Out-Null } catch { }
    }
    exit $code
}

# --- processes and versions -----------------------------------------------------------------------

# The started process's own exit code, and no wait beyond that process: `Start-Process -Wait` under
# Windows PowerShell 5.1 does not return when the started process exits -- it returns when everything the
# start left behind has gone too. The live run of 2026-12-12 measured it on `M8`: the bundle logged
# `Exit code: 0x0` at 21:28:04 and its `/relaunch` started the application at 21:28:12, the case did not
# move again until that window was closed by hand at 21:30:24, and the sweep sent to end the window
# therefore ran after it was already gone. `/relaunch` is a detached `cmd start` by design, so the wait
# must be the started process's own: `Process.WaitForExit()` waits for that process only (measured here:
# 0.6 s against a parent whose detached child ran 25 s, where `-Wait` took 31 s).
#
# `$File` is a program name (`msiexec.exe`, `cmd.exe`) or a path its caller resolved with `Get-InputPath`:
# a process start resolves a relative path against the process working directory, and `Set-Location` moves
# the PowerShell location without moving that one.
function Invoke-Process([string]$File, [string]$Arguments) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $File
    $info.Arguments = $Arguments
    $info.UseShellExecute = $false

    $process = [System.Diagnostics.Process]::Start($info)
    try {
        $process.WaitForExit()
        return $process.ExitCode
    }
    finally { $process.Dispose() }
}

# The executable a `QuietUninstallString` names. Burn writes it quoted
# (`"C:\ProgramData\Package Cache\{…}\DbClone-Setup-1.5.2.exe" /quiet /norestart`); an unquoted string
# is taken whole when it is a file, and only then up to its first space.
function Get-UninstallerPath([string]$Line) {
    if (-not $Line) { return "" }
    $text = $Line.Trim()

    if ($text.StartsWith('"')) {
        $end = $text.IndexOf('"', 1)
        if ($end -gt 1) { return $text.Substring(1, $end - 1) }
        return ""
    }

    if (Test-FileExists $text) { return $text }
    $space = $text.IndexOf(" ")
    if ($space -gt 0) { return $text.Substring(0, $space) }
    return $text
}

function Get-VersionValue([string]$Value) {
    if ($Value -match "^(\d+)\.(\d+)\.(\d+)") {
        return [version]::new([int]$matches[1], [int]$matches[2], [int]$matches[3])
    }
    if ($Value -match "^(\d+)\.(\d+)") {
        return [version]::new([int]$matches[1], [int]$matches[2], 0)
    }
    return [version]::new(0, 0, 0)
}

# A package's version comes from the package itself (D6), never from its name: an MSI's
# `ProductVersion`, a bundle's file version (its package row is compressed inside the exe).
function Get-PackageVersion([string]$Path) {
    if ($Path -like "*.msi") { return (Get-PackageState -MsiPath $Path).productVersion }
    return (Get-BundleState -BundlePath $Path).fileVersion
}

function Get-PackageIdentity([string]$Path) {
    if (-not $Path) { return $null }
    if ($Path -like "*.msi") {
        $state = Get-PackageState -MsiPath $Path
        return [ordered]@{
            kind           = "msi"
            sha256         = $state.sha256
            productVersion = $state.productVersion
            productCode    = $state.productCode
            packageCode    = $state.packageCode
        }
    }

    $bundle = Get-BundleState -BundlePath $Path
    return [ordered]@{ kind = "bundle"; sha256 = $bundle.sha256; fileVersion = $bundle.fileVersion }
}

# D6: a released package is chosen by its file name, never by sorting tag names — `v1.5` carries
# 1.1.1 assets. Its version is still read from the package.
function Resolve-PreviousPackage([string]$Explicit, [string]$FileName) {
    if ($Explicit) { return $Explicit }
    if (-not $PreviousDir) { return "" }
    $candidate = Join-Path $PreviousDir $FileName
    if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    return ""
}

# The path a skip line names when the package is not on disk: what was passed, else where the run looked.
function Get-ExpectedPackagePath([string]$Explicit, [string]$FileName) {
    if ($Explicit) { return $Explicit }
    if ($PreviousDir) { return (Join-Path $PreviousDir $FileName) }
    return $FileName
}

# --- the machine ----------------------------------------------------------------------------------

function Get-State([string[]]$Roots) {
    return (New-InstallerState -DeclaredRoot $Roots -StartMenuFolder $script:DefaultStartMenu)
}

function Get-RegisteredProducts($State, [string]$Prefix = $script:Prefix) {
    return @($State.products | Where-Object { $_.displayName -like "$Prefix*" })
}

function Get-VisibleRows($State) {
    return @(Get-RegisteredProducts $State | Where-Object { -not $_.systemComponent -or $_.systemComponent -eq "0" })
}

function Get-PayloadEntry($State, [string]$Root) {
    $probe = $Root.TrimEnd("\")
    foreach ($entry in $State.payload) {
        if (([string]$entry.root).TrimEnd("\") -ieq $probe) { return $entry }
    }
    return $null
}

# The payload root the machine shows, not the one the case asked for: a root echoed from a constant can
# never be wrong, and it says nothing about where the install went. One existing root is the value,
# several are all of them, and none is the empty string.
function Get-ObservedPayloadRoot($State) {
    $roots = @($State.payload | Where-Object { $_.exists } | ForEach-Object { ([string]$_.root).TrimEnd("\") })
    if ($roots.Count -eq 0) { return "" }
    return ($roots -join " | ")
}

function Get-MarkerValue($State, [string]$Name) {
    foreach ($marker in $State.markers) {
        if ($marker.name -ieq $Name) { return ([string]$marker.value).TrimEnd("\") }
    }
    return ""
}

# D2's predicate: exactly one entry is the root, and every other entry lies below it or names the
# product's own Start Menu folder. The raw key is never asserted, and never a count from elsewhere.
function Test-FoldersRooted($Folders, [string]$Root) {
    $rootValue = $Root.TrimEnd("\")
    $menu = $script:DefaultStartMenu.TrimEnd("\")
    $rootCount = 0

    foreach ($entry in @($Folders)) {
        $path = ([string]$entry.path).TrimEnd("\")
        if ($path -ieq $rootValue) { $rootCount++; continue }
        if ($path -ieq $menu) { continue }
        if ($path.StartsWith("$rootValue\", [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        return $false
    }

    return ($rootCount -eq 1)
}

function Get-FolderCountUnder($Folders, [string]$Root) {
    $rootValue = $Root.TrimEnd("\")
    return @($Folders | Where-Object {
            $path = ([string]$_.path).TrimEnd("\")
            $path -ieq $rootValue -or $path.StartsWith("$rootValue\", [System.StringComparison]::OrdinalIgnoreCase)
        }).Count
}

# D4's guard: each of these means the machine carries DbClone state, and on this machine a test install
# destroys bug 04's evidence. `Program Files\DbClone` is tested on every fixed drive — this machine's
# payload is `E:\Program Files\DbClone`, so a guard that tests `C:` alone reports it clean. The guard
# reads the registrations, the marker and the cache folder's *names*; it deliberately does not build the
# whole state, because it runs before every case and sizes nothing.
function Get-GuardFindings {
    $findings = New-Object System.Collections.ArrayList

    foreach ($row in @(Get-ProductRows)) {
        if ($row.displayName -like "$($script:Prefix)*") {
            [void]$findings.Add("an Apps & features entry '$($row.displayName)' in $($row.hive)")
        }
        if ($row.bundleProviderKey -ieq $script:BundleProviderKey) {
            [void]$findings.Add("the bundle provider key on '$($row.displayName)' in $($row.hive)")
        }
    }

    foreach ($marker in @(Get-MarkerRows)) {
        if ($marker.name -ieq "InstallPath" -and $marker.value) {
            [void]$findings.Add("the HKLM\SOFTWARE\DbClone InstallPath marker '$(([string]$marker.value).TrimEnd('\'))'")
        }
    }

    $cacheRoot = Join-Path $env:ProgramData "Package Cache"
    if (Test-FolderExists $cacheRoot) {
        foreach ($item in (Get-ChildItem -LiteralPath $cacheRoot -ErrorAction SilentlyContinue)) {
            if ($item.Name -like "$($script:Prefix)*") { [void]$findings.Add("the Package Cache folder '$($item.Name)'") }
        }
    }

    foreach ($drive in (Get-PSDrive -PSProvider FileSystem | Where-Object { $_.Root -match '^[A-Za-z]:\\$' })) {
        $candidate = Join-Path $drive.Root "Program Files\DbClone"
        if (Test-FolderExists $candidate) { [void]$findings.Add("the payload folder '$candidate'") }
    }

    return @($findings)
}

function Assert-CleanMachine([string]$Id) {
    $findings = Get-GuardFindings
    if ($findings.Count -eq 0) { return $true }
    if ($Force) {
        Write-Step "$(Get-CaseName $Id) runs over a machine that carries DbClone state (-Force): $($findings -join '; ')"
        return $true
    }

    Write-CaseFail $Id "guard" "the machine is not disposable — $($findings -join '; ') (use -Force only on a runner that may be destroyed)"
    return $false
}

# --- installing and uninstalling ------------------------------------------------------------------

$script:Uninstall = New-Object System.Collections.ArrayList     # captured ProductCodes
$script:BundleUninstall = New-Object System.Collections.ArrayList # captured bundle uninstall strings
$script:InstallAttempted = $false                                # did this case start an install at all
$script:CurrentCaseId = ""                                       # names this case's package logs
$script:InstallOrdinal = 0

# Every install and uninstall this run performs leaves its own log (`<OutDir>\logs\<case>-<n>-<package>.log`).
# A silent install that misbehaves keeps no other account of what it executed, and a live run that fails to
# explain itself is the expensive kind: the run of 2026-12-11 (M4) read no retire log, and nothing on the
# machine could say whether the package's custom action had run at all.
function Get-PackageLogPath([string]$Path) {
    $directory = Join-Path $OutDir "logs"
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }
    $script:InstallOrdinal++
    $name = if ($script:CurrentCaseId) { $script:CurrentCaseId } else { "run" }
    $leaf = [System.IO.Path]::GetFileNameWithoutExtension($Path)
    # A log path is handed to msiexec and to a bundle, which resolve a relative one against the process
    # working directory -- not the location `-OutDir` was typed in.
    return (Get-InputPath (Join-Path $directory "$name-$($script:InstallOrdinal)-$leaf.log"))
}

function Add-InstalledProduct([string]$MsiPath) {
    $code = (Get-PackageState -MsiPath $MsiPath).productCode
    if ($code) { [void]$script:Uninstall.Add($code) }
}

function Add-InstalledBundle($State) {
    foreach ($row in @(Get-RegisteredProducts $State)) {
        if ($row.quietUninstallString) { [void]$script:BundleUninstall.Add($row.quietUninstallString) }
    }
}

function Install-Msi([string]$MsiPath, [string]$Properties = "") {
    $script:InstallAttempted = $true
    $MsiPath = Get-InputPath $MsiPath
    $log = Get-PackageLogPath $MsiPath
    $arguments = "/i `"$($MsiPath)`" /qn /norestart /l*v `"$log`""
    if ($Properties) { $arguments += " $Properties" }
    Write-Step "package log: $log"
    return (Invoke-Process "msiexec.exe" $arguments)
}

function Install-Package([string]$Path, [string]$Properties = "") {
    $script:InstallAttempted = $true
    $Path = Get-InputPath $Path
    if ($Path -like "*.msi") { return (Install-Msi $Path $Properties) }
    $log = Get-PackageLogPath $Path
    $arguments = "/quiet /norestart -log `"$log`""
    if ($Properties) { $arguments = "$Properties /norestart -log `"$log`"" }
    Write-Step "package log: $log"
    return (Invoke-Process $Path $arguments)
}

function Uninstall-Msi([string]$ProductCode) {
    $log = Get-PackageLogPath "uninstall-$ProductCode"
    Write-Step "package log: $log"
    return (Invoke-Process "msiexec.exe" "/x $ProductCode /qn /norestart /l*v `"$log`"")
}

# Every step runs even after one of them fails -- stopping at the first failure leaves more residue, not
# less -- and the return value is what the steps read: a case whose reset did not clean the machine is a
# failed case, and a reset that reported a failure but returned success is exactly that defect.
function Reset-Machine([string]$Id) {
    $clean = $true

    # Before the uninstalls: an application the run started holds the payload it has to be removed from, and
    # a window left open is the one residue an operator should never have to clear. The case that starts an
    # application ends it itself; this pass catches what that case missed, and two seconds is the grace a
    # `cmd start` needs before it is given up on.
    $sweep = Stop-RunStartedApplications $Id 2
    if ($sweep.state -eq "unknown") {
        Write-CaseFail $Id "reset" "the run's /relaunch named no executable, so an application it started cannot be recognised or ended"
        $clean = $false
    }
    elseif (-not $sweep.ended) {
        Write-CaseFail $Id "reset" "an application the run started is still running, so the uninstalls below may be refused"
        $clean = $false
    }

    # A bundle's `QuietUninstallString` names the copy in `%ProgramData%\Package Cache`, and the case
    # whose built package retires that bundle deletes the copy -- `M4` records `seedCacheExists` false.
    # The step then has nothing to run, and `cmd /c` answered `The system cannot find the path
    # specified.` into a run that had passed. So the path is read from the string, a path that is gone is
    # a settled no-op, and the exit code of one that runs is a verdict instead of being dropped.
    foreach ($line in $script:BundleUninstall) {
        $exe = Get-UninstallerPath $line
        if (-not $exe -or -not (Test-FileExists $exe)) {
            Write-Step "$(Get-CaseName $Id) reset: no bundle uninstaller to run — '$exe' is gone, retired with the registration it belonged to"
            continue
        }
        Write-Step "$(Get-CaseName $Id) reset: the bundle's own uninstaller"
        $code = Invoke-Process "cmd.exe" "/c `"$line`""
        if ($script:RebootExitCodes -notcontains $code) {
            Write-CaseFail $Id "reset" "the bundle's own uninstaller returned $code"
            $clean = $false
        }
    }

    # Best effort, and the residue guard below is the verdict: a major upgrade has already removed the
    # seed this list also names, and `msiexec /x` answers 1605 for it on a machine that is clean.
    foreach ($productCode in $script:Uninstall) {
        Write-Step "$(Get-CaseName $Id) reset: msiexec /x $productCode"
        $null = Uninstall-Msi $productCode
    }

    $script:Uninstall.Clear()
    $script:BundleUninstall.Clear()

    $findings = Get-GuardFindings
    if ($findings.Count -gt 0) {
        Write-CaseFail $Id "reset" "the machine still carries DbClone state after the reset — $($findings -join '; ')"
        return $false
    }

    return $clean
}

# --- the case's observations ----------------------------------------------------------------------

# Every assertion is a count or an exact value. `Expected` is the value the plan itself fixes; a value
# the plan leaves to the run (`$null`) is recorded and compared against the baseline's `structure`.
# Every observation also lands in `$script:Checks` as one row -- name, expected, actual, ok -- because
# the record is read by a person after the window is gone, and `observations` alone cannot say which of
# nine numbers was the one out of place.
$script:Observations = [ordered]@{}
$script:Checks = New-Object System.Collections.ArrayList
$script:Mismatches = New-Object System.Collections.ArrayList
$script:Reasons = New-Object System.Collections.ArrayList

function Assert-Observed([string]$Name, $Actual, $Expected = $null) {
    $script:Observations[$Name] = $Actual
    $ok = $null
    if ($null -ne $Expected) {
        $ok = ([string]$Actual -eq [string]$Expected)
        if (-not $ok) {
            [void]$script:Mismatches.Add("${Name}: expected '$Expected', got '$Actual'")
        }
    }
    [void]$script:Checks.Add([ordered]@{
            name     = $Name
            expected = $Expected
            actual   = $Actual
            ok       = $ok
        })
}

function Reset-Observations {
    $script:Observations = [ordered]@{}
    $script:Checks = New-Object System.Collections.ArrayList
    $script:Mismatches = New-Object System.Collections.ArrayList
    $script:Reasons = New-Object System.Collections.ArrayList
}

# The `DbClone.exe` the package installed, as the package's own version. A maintenance install rewrites
# the file, so the reading is of the file on disk after the case's last install.
function Get-ExecutableVersion([string]$Root) {
    $exe = Join-Path $Root "DbClone.exe"
    if (-not (Test-FileExists $exe)) { return "" }
    $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
    $value = if ($info.ProductVersion) { $info.ProductVersion } else { $info.FileVersion }
    return (Get-VersionValue $value).ToString()
}

# Recorded, never asserted: how many files live under a folder (M8's engine: `plugins\`). A window that
# opens with "No database engine is installed" is answered by this number and by nothing else a record
# carries, so the case reads it even though the plan fixes no value for it.
function Get-FileCountUnder([string]$Folder) {
    if (-not (Test-FolderExists $Folder)) { return 0 }
    return @(Get-ChildItem -LiteralPath $Folder -Recurse -File -ErrorAction SilentlyContinue).Count
}

# `DisplayIcon` is `%path%` or `%path%,<index>`; the payload-root assertion is about the path.
function Get-IconPath([string]$DisplayIcon) {
    if (-not $DisplayIcon) { return "" }
    $probe = $DisplayIcon.Trim('"')
    $comma = $probe.LastIndexOf(",")
    if ($comma -gt 0) { $probe = $probe.Substring(0, $comma) }
    return $probe.Trim('"').TrimEnd("\")
}

# --- the cases ------------------------------------------------------------------------------------

function Invoke-M1 {
    $id = "M1"

    if (-not (Assert-CleanMachine $id)) { return "failed" }
    # The product code is captured before the attempt, here and in every case below: an install that fails
    # can still register the product, and this list is the only thing that can remove it.
    Add-InstalledProduct $BuiltMsi
    $code = Install-Msi $BuiltMsi
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "msiexec /i returned $code"
        return "failed"
    }

    $state = Get-State @($script:ProductRoot)
    $rows = @(Get-RegisteredProducts $state)
    $entry = Get-PayloadEntry $state $script:ProductRoot
    $iconPath = if ($rows.Count -gt 0) { Get-IconPath $rows[0].displayIcon } else { "" }

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "registrations" $rows.Count 1
    # Which product answered, not only how many: bug 05's `P4` has two explanations -- the property did
    # not reach ARP, or the install is not the package that was built -- and the registration's key is
    # the answer to the second one.
    Assert-Observed "registeredProduct" $(if ($rows.Count -gt 0) { [string]$rows[0].key } else { "" }) ([string]$builtIdentity.productCode)
    Assert-Observed "displayIcon" $iconPath $null
    # Two facts, never one: an empty `DisplayIcon` and an icon inside the payload are different failures,
    # and one boolean over both of them reported them as the same mismatch.
    Assert-Observed "displayIconPresent" ([bool]$iconPath) $true
    if ($iconPath) {
        Assert-Observed "displayIconOutsidePayload" ([bool](-not $iconPath.StartsWith($script:ProductRoot.TrimEnd("\"), [System.StringComparison]::OrdinalIgnoreCase))) $true
    }
    # The measured root, asserted against the path the plan fixes (`M1`'s row: `%ProgramFiles%\DbClone`).
    Assert-Observed "payloadRoot" (Get-ObservedPayloadRoot $state) $script:ProductRoot
    Assert-Observed "payloadExists" ([bool]($entry -and $entry.exists)) $true
    Assert-Observed "files" $(if ($entry) { [int]$entry.fileCount } else { 0 }) $null
    Assert-Observed "foldersRooted" (Test-FoldersRooted $state.folders $script:ProductRoot) $true
    # The payload's own version, which is what the updater reads. A package built with a version the tree
    # does not carry (`build-installer-wix.ps1 -Version` above `GitVersion.yml`'s `increment: None`) shows
    # 1.0.0 here while its `ProductVersion` says otherwise, and this row is where that shows.
    Assert-Observed "exeVersion" (Get-ExecutableVersion $script:ProductRoot) (Get-VersionValue (Get-PackageVersion $BuiltMsi)).ToString()

    return "installed"
}

function Invoke-M2 {
    $id = "M2"

    if (-not (Assert-CleanMachine $id)) { return "failed" }
    $code = Install-Package $BuiltSetup
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "$(Split-Path -Leaf $BuiltSetup) returned $code"
        return "failed"
    }

    $state = Get-State @($script:ProductRoot)
    Add-InstalledBundle $state

    $visible = @(Get-VisibleRows $state)
    $iconPath = if ($visible.Count -gt 0) { Get-IconPath $visible[0].displayIcon } else { "" }
    $payloads = @($state.payload | Where-Object { $_.exists })

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "visibleRegistrations" $visible.Count 1
    Assert-Observed "displayIconInCache" ([bool]($iconPath -and $iconPath -match "Package Cache")) $true
    Assert-Observed "payloads" $payloads.Count 1

    return "installed"
}

function Invoke-M3 {
    $id = "M3"

    $seed = Resolve-PreviousPackage $PreviousMsi $script:TransitionSeedName
    if (-not $seed -or -not (Test-FileExists $seed)) {
        Write-Skip $id "no previous package $(Get-ExpectedPackagePath $PreviousMsi $script:TransitionSeedName)"
        return "skipped"
    }

    $seedVersion = Get-PackageVersion $seed
    $builtVersion = Get-PackageVersion $BuiltMsi
    if ((Get-VersionValue $seedVersion) -ge (Get-VersionValue $builtVersion)) {
        Write-Skip $id "built $builtVersion is not higher than previous $seedVersion"
        return "skipped"
    }

    if (-not $script:SeedFolder) {
        Write-CaseFail $id "folder" "pass -SeedFolder <folder for the previous MSI>; nothing installs to a guessed path"
        return "failed"
    }
    if (-not (Test-FolderExists (Split-Path -Qualifier $script:SeedFolder))) {
        Write-CaseFail $id "folder" "$($script:SeedFolder)'s volume does not exist"
        return "failed"
    }

    if (-not (Assert-CleanMachine $id)) { return "failed" }

    Add-InstalledProduct $seed
    $code = Install-Msi $seed "INSTALLFOLDER=`"$($script:SeedFolder)`""
    if ($script:RebootExitCodes -notcontains $code) {
        Write-Skip $id "predecessor could not install: msiexec /i returned $code"
        return "skipped"
    }

    $seedState = Get-State @($script:ProductRoot, $script:SeedFolder)
    # The cached packages the seed left, by key: after the upgrade none of them may remain. Read from
    # `installerCache`, not from the Apps & features rows, which carry no cache key.
    $seedCacheKeys = @($seedState.installerCache | ForEach-Object { $_.productKey })

    Add-InstalledProduct $BuiltMsi
    $code = Install-Msi $BuiltMsi
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "msiexec /i returned $code"
        return "failed"
    }

    $state = Get-State @($script:ProductRoot, $script:SeedFolder)
    $rows = @(Get-RegisteredProducts $state)
    $seedEntry = Get-PayloadEntry $state $script:SeedFolder
    $payloads = @($state.payload | Where-Object { $_.exists })
    $seedCacheRows = @($state.installerCache | Where-Object { $seedCacheKeys -contains $_.productKey })

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "registrations" $rows.Count 1
    Assert-Observed "payloads" $payloads.Count 1
    Assert-Observed "seedRootExists" ([bool]($seedEntry -and $seedEntry.exists)) $false
    Assert-Observed "foldersRooted" (Test-FoldersRooted $state.folders $script:ProductRoot) $true
    Assert-Observed "foldersNamingSeed" (Get-FolderCountUnder $state.folders $script:SeedFolder) 0
    Assert-Observed "seedCacheRows" $seedCacheRows.Count 0

    return "installed"
}

function Invoke-M4 {
    $id = "M4"

    $seed = Resolve-PreviousPackage $PreviousSetup $script:ControlSetupName
    if (-not $seed -or -not (Test-FileExists $seed)) {
        Write-Skip $id "no previous package $(Get-ExpectedPackagePath $PreviousSetup $script:ControlSetupName)"
        return "skipped"
    }

    $seedVersion = Get-PackageVersion $seed
    $builtVersion = Get-PackageVersion $BuiltMsi
    if ((Get-VersionValue $seedVersion) -ge (Get-VersionValue $builtVersion)) {
        Write-Skip $id "built $builtVersion is not higher than previous $seedVersion"
        return "skipped"
    }

    if (-not (Assert-CleanMachine $id)) { return "failed" }

    # D5's settle rule: the reading is taken before the install — the line count and the last line — and
    # only a closing line appended after it closes the part.
    $reading = Get-RetirePart

    $code = Install-Package $seed
    if ($script:RebootExitCodes -notcontains $code) {
        Write-Skip $id "predecessor could not install: $(Split-Path -Leaf $seed) returned $code"
        return "skipped"
    }
    $seeded = Get-State @($script:ProductRoot)
    Add-InstalledBundle $seeded
    $seedRow = @(Get-RegisteredProducts $seeded | Where-Object { $_.bundleProviderKey -ieq $script:BundleProviderKey })
    $seedCachePath = if ($seedRow.Count -gt 0) { $seedRow[0].bundleCachePath } else { "" }

    Add-InstalledProduct $BuiltMsi
    $code = Install-Msi $BuiltMsi
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "msiexec /i returned $code"
        return "failed"
    }

    $opened = $false
    $retireState = ""
    $deadline = (Get-Date).AddSeconds($script:RetireHardBoundSeconds)
    $quiet = (Get-Date).AddSeconds($script:RetireQuietSeconds)
    while ((Get-Date) -lt $deadline) {
        $now = Get-RetirePart
        if ($now.lineCount -gt $reading.lineCount) {
            $opened = $true
            if ($now.state -ne "pending") { $retireState = $now.state; break }
        }
        elseif ((Get-Date) -gt $quiet) {
            break
        }
        Start-Sleep -Seconds 5
    }

    $state = Get-State @($script:ProductRoot)
    $rows = @(Get-RegisteredProducts $state)
    $payloads = @($state.payload | Where-Object { $_.exists })
    $bundleRows = @($rows | Where-Object { $_.bundleProviderKey -ieq $script:BundleProviderKey })

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "registrations" $rows.Count 1
    Assert-Observed "payloads" $payloads.Count 1
    Assert-Observed "bundleRows" $bundleRows.Count 0
    # The part must CLOSE with the helper's `bundle: done`; its `error:` line is a failure of its own,
    # and a log that never grew is a third outcome. The delta was once asserted as 0, which asserted
    # the failure this case exists to catch (live run 2026-12-11, M4).
    Assert-Observed "retirePart" $(if (-not $opened) { "not-opened" } elseif ($retireState -eq "done") { "settled" } else { "failed" }) "settled"
    Assert-Observed "retireLineCountDelta" ((Get-RetirePart).lineCount - $reading.lineCount) $null
    Assert-Observed "seedCacheExists" $(if ($seedCachePath) { Test-FileExists $seedCachePath } else { $false }) $false

    if ($opened -and $retireState -ne "done") {
        Write-CaseFail $id "retire" "the log grew but closed with no 'bundle: done' (state '$retireState', last line '$($now.lastLine)') within $($script:RetireHardBoundSeconds) s"
        return "failed"
    }

    return "installed"
}

function Invoke-M5 {
    $id = "M5"

    if (-not (Assert-CleanMachine $id)) { return "failed" }

    Add-InstalledProduct $BuiltMsi
    $code = Install-Msi $BuiltMsi
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "the first msiexec /i returned $code"
        return "failed"
    }

    $code = Install-Msi $BuiltMsi
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "the second msiexec /i returned $code, and a same-version re-run is maintenance, not a failure"
        return "failed"
    }

    $state = Get-State @($script:ProductRoot)
    $rows = @(Get-RegisteredProducts $state)
    $entry = Get-PayloadEntry $state $script:ProductRoot

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "registrations" $rows.Count 1
    Assert-Observed "files" $(if ($entry) { [int]$entry.fileCount } else { 0 }) $null

    return "installed"
}

function Invoke-M6 {
    $id = "M6"

    if (-not $script:M1Ran) {
        Write-Skip $id "no seeded installation"
        return "skipped"
    }

    $code = Uninstall-Msi $script:M1ProductCode
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "uninstall" "msiexec /x returned $code"
        return "failed"
    }
    $script:Uninstall.Clear()

    $state = Get-State @($script:ProductRoot)
    $entry = Get-PayloadEntry $state $script:ProductRoot

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "registrations" @(Get-RegisteredProducts $state).Count 0
    Assert-Observed "folders" (Get-FolderCountUnder $state.folders $script:ProductRoot) 0
    Assert-Observed "payloadExists" ([bool]($entry -and $entry.exists)) $false
    Assert-Observed "cacheRows" @($state.installerCache | Where-Object { $_ }).Count 0

    return "installed"
}

function Invoke-M7 {
    $id = "M7"

    if (-not $script:CustomFolder) {
        Write-CaseFail $id "folder" "pass -CustomFolder <folder on any writable volume>; nothing installs to a guessed path"
        return "failed"
    }
    if (-not (Test-FolderExists (Split-Path -Qualifier $script:CustomFolder))) {
        Write-CaseFail $id "folder" "$($script:CustomFolder)'s volume does not exist"
        return "failed"
    }

    if (-not (Assert-CleanMachine $id)) { return "failed" }
    Add-InstalledProduct $BuiltMsi
    $code = Install-Msi $BuiltMsi "INSTALLFOLDER=`"$($script:CustomFolder)`""
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "msiexec /i returned $code"
        return "failed"
    }

    $state = Get-State @($script:CustomFolder)
    $entry = Get-PayloadEntry $state $script:CustomFolder

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    Assert-Observed "payloadRoot" (Get-ObservedPayloadRoot $state) $script:CustomFolder
    Assert-Observed "payloadExists" ([bool]($entry -and $entry.exists)) $true
    Assert-Observed "foldersRooted" (Test-FoldersRooted $state.folders $script:CustomFolder) $true
    Assert-Observed "registrations" @(Get-RegisteredProducts $state).Count 1

    return "installed"
}

# The run starts one process and must end it. `/relaunch` hands the application to `cmd start`, so it
# lands detached a moment after the bundle exits and a single look loses that race; the folder it lands in
# is the product's own reading, not the folder the case installed into. The live run of 2026-12-12 showed
# both limits at once: M8 read `relaunchFolder = C:\DbCloneTest`, its search there found nothing, and an
# application the run had started was left open for the operator to close.
#
# So the question is never "is it under a folder I configured". The relaunch channel names the executable
# it started (`exe=`), and the ids on the machine when the relaunch was attempted bound what is new: a
# process is the run's only when both agree -- it was not there before that launch, and its own path is the
# executable the bootstrapper reported, wherever the update put the application. A configured root or a
# recent start time alone qualifies nothing: the first also takes an operator's own installation, the second
# takes any window opened during the run. `Get-Process` is the source, not WMI: a Winmgmt that stalls or
# refuses an answer is one more way to lose the process the run must end.
$script:LaunchIds = @()
$script:LaunchTargets = New-Object System.Collections.ArrayList
$script:LaunchAttempted = $false

# The ids that exist when the relaunch is attempted: whatever is running now is not this launch's. It is
# also the record that the attempt was made -- a sweep that finds no target after this line cannot say
# which application would have been the run's, and must not answer as if nothing were left behind.
function Save-LaunchBaseline {
    $script:LaunchAttempted = $true
    $script:LaunchIds = @(Get-Process -Name "DbClone" -ErrorAction SilentlyContinue | ForEach-Object { [int]$_.Id })
}

# The executable this run's relaunch reported. An update may put the application in another folder than
# the case installed into, so the executable's own path is the identity, never the folder.
function Add-LaunchTarget([string]$Executable) {
    if (-not $Executable) { return }
    $value = $Executable.TrimEnd("\")
    if (-not $value) { return }
    if (@($script:LaunchTargets) -notcontains $value) { [void]$script:LaunchTargets.Add($value) }
}

function Get-RunStartedApplication {
    if (@($script:LaunchTargets).Count -eq 0) { return @() }

    $rows = New-Object System.Collections.ArrayList
    foreach ($process in @(Get-Process -Name "DbClone" -ErrorAction SilentlyContinue)) {
        if ($script:LaunchIds -contains $process.Id) { continue }

        $path = ""
        try { $path = [string]$process.Path } catch { }
        if (-not $path) { continue }
        if (@($script:LaunchTargets) -notcontains $path.TrimEnd("\")) { continue }

        [void]$rows.Add([pscustomobject]@{
                processId = $process.Id
                path      = $path
            })
    }
    return @($rows)
}

# A copy whose failure is recorded rather than swallowed. The reset deletes both files as "written by
# this run", so a log that was not kept has to be named: an earlier run's copy at the same path would
# otherwise read as this run's evidence.
function Copy-EvidenceFile([string]$Source, [string]$Target) {
    try {
        Copy-Item -LiteralPath $Source -Destination $Target -Force -ErrorAction Stop
        return $true
    }
    catch {
        [void]$script:Reasons.Add("evidence: '$Source' was not kept at '$Target' — $($_.Exception.Message)")
        Write-Step "not kept (copy failed): $Target — $($_.Exception.Message); a file from an earlier run may still sit there"
        return $false
    }
}

# Both files a started application is known by: the bootstrapper's relaunch channel in `%TEMP%` and the
# application's own log under `%LOCALAPPDATA%\DbClone\logs`. The reset deletes exactly those as "written by
# this run", so a case that starts an application copies them into the records first -- `run-all.ps1`
# returns `<records>\logs\*.log` to the operator, and which executable ran is the one fact a missing window
# cannot be reconstructed without.
function Save-RunApplicationEvidence([string]$Id) {
    $directory = Join-Path $OutDir "logs"
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
        New-Item -ItemType Directory -Path $directory -Force | Out-Null
    }

    $channel = Join-Path $env:TEMP "dbclone-relaunch.log"
    if (Test-FileExists $channel) {
        $target = Join-Path $directory "$Id-relaunch-channel.log"
        if (Copy-EvidenceFile $channel $target) { Write-Step "kept the bootstrapper's relaunch channel: $target" }
    }

    $appLogs = Join-Path (Join-Path $env:LOCALAPPDATA "DbClone") "logs"
    foreach ($file in @(Get-ChildItem -LiteralPath $appLogs -Filter *.log -File -ErrorAction SilentlyContinue |
                Where-Object { $_.LastWriteTime -ge $script:RunStart })) {
        $target = Join-Path $directory "$Id-app-$($file.Name)"
        if (Copy-EvidenceFile $file.FullName $target) { Write-Step "kept the application's own log: $target" }
    }
}

# How many applications the sweep found and whether they are gone. A found process is ended on the next
# poll (250 ms), not after the wait; `WaitSeconds` is only how long an application is allowed to take to
# appear. Zero is the "has one appeared by now" question a reset asks; a case that starts one gives it the
# time to wait. A sweep with no target answers at once -- nothing can appear for it to match -- and says
# `unknown` when this run attempted a relaunch whose channel named no executable.
function Stop-RunStartedApplications([string]$Id, [int]$WaitSeconds = 30) {
    $label = if ($Id) { Get-CaseName $Id } else { "the run" }

    # No target, no question to ask: nothing can appear for a sweep that has no executable to match. When
    # this run attempted `/relaunch`, that empty list is ownership it could not establish, and "nothing to
    # end" would report the one residue an operator must never have to clear as cleaned. Waiting cannot
    # change it either, so the wait below is only owed to a sweep that has something to look for.
    if (@($script:LaunchTargets).Count -eq 0) {
        if ($script:LaunchAttempted) {
            Write-Step "${label}: the relaunch channel named no executable, so no application can be recognised as this run's"
            return [ordered]@{ found = 0; ended = $false; state = "unknown" }
        }
        return [ordered]@{ found = 0; ended = $true; state = "none" }
    }

    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $targets = @(Get-RunStartedApplication)
    while ($targets.Count -eq 0 -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $targets = @(Get-RunStartedApplication)
    }

    if ($targets.Count -eq 0) {
        return [ordered]@{ found = 0; ended = $true; state = "none" }
    }

    foreach ($target in $targets) {
        $where = if ($target.path) { $target.path } else { "(path not readable)" }
        Write-Step "$label ends the application it started: $where (pid $($target.processId))"
        Stop-Process -Id $target.processId -Force -ErrorAction SilentlyContinue
    }

    # A forced stop is a request; the evidence is the process being gone.
    $ids = @($targets | ForEach-Object { $_.processId })
    $deadline = (Get-Date).AddSeconds(30)
    while ($true) {
        $left = @(Get-RunStartedApplication | Where-Object { $ids -contains $_.processId })
        if ($left.Count -eq 0) {
            Write-Step "${label}: the application it started is gone"
            return [ordered]@{ found = $targets.Count; ended = $true; state = "ended" }
        }
        if ((Get-Date) -ge $deadline) {
            Write-Step "${label}: pid $(($left | ForEach-Object { $_.processId }) -join ', ') is still running after a forced stop"
            return [ordered]@{ found = $targets.Count; ended = $false; state = "running" }
        }
        Start-Sleep -Milliseconds 250
    }
}

function Invoke-M8 {
    $id = "M8"

    $seed = Resolve-PreviousPackage $PreviousMsi $script:TransitionSeedName
    if (-not $seed -or -not (Test-FileExists $seed)) {
        Write-Skip $id "no previous package $(Get-ExpectedPackagePath $PreviousMsi $script:TransitionSeedName)"
        return "skipped"
    }

    $seedVersion = Get-PackageVersion $seed
    $builtVersion = Get-PackageVersion $BuiltSetup
    if ((Get-VersionValue $seedVersion) -ge (Get-VersionValue $builtVersion)) {
        Write-Skip $id "built $builtVersion is not higher than previous $seedVersion"
        return "skipped"
    }

    if (-not $script:TransitionFolder) {
        Write-CaseFail $id "folder" "pass -TransitionFolder <folder on any writable volume>; nothing installs to a guessed path"
        return "failed"
    }
    if (-not (Test-FolderExists (Split-Path -Qualifier $script:TransitionFolder))) {
        Write-CaseFail $id "folder" "$($script:TransitionFolder)'s volume does not exist"
        return "failed"
    }
    if (-not (Assert-CleanMachine $id)) { return "failed" }

    Add-InstalledProduct $seed
    $code = Install-Msi $seed "INSTALLFOLDER=`"$($script:TransitionFolder)`""
    if ($script:RebootExitCodes -notcontains $code) {
        Write-Skip $id "predecessor could not install: msiexec /i returned $code"
        return "skipped"
    }

    # D5's settle rule applied to the relaunch channel: the reading is taken before the update, and only a
    # line appended after it is this update's own (W44). `%TEMP%\dbclone-relaunch.log` is append-only and
    # outlives the product, so without this an earlier run's `exists=True` names its folder for this one and
    # the search goes where nothing was started.
    $reading = Get-RelaunchPart

    # The updater's own switches -- no /quiet, and /relaunch is what starts the application -- plus the
    # bundle's own log: the live run of 2026-12-12 held this case for five and a half minutes and its
    # record carried no Burn log for the update, so nothing could say what happened inside it.
    $log = Get-PackageLogPath $BuiltSetup
    Write-Step "package log: $log"
    # What is running now is not what this launch starts: the sweep below ends only what appears after it.
    Save-LaunchBaseline
    $code = Invoke-Process (Get-InputPath $BuiltSetup) "/passive /norestart /relaunch -log `"$log`""
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "$(Split-Path -Leaf $BuiltSetup) returned $code"
        return "failed"
    }

    # The record and the executable it names are read before anything else can throw: the sweep below must
    # know what to end even when the state reading does not answer.
    $relaunchNow = Get-RelaunchPart
    # The record itself must be this update's, not merely the file bigger: the parsed `relaunch:` line has
    # to lie beyond the lines the reading before the update saw (W44). Growth alone proves only that
    # something was appended -- an `ApplyComplete` line, or another part's entry.
    $relaunchFresh = ($relaunchNow.recordLine -gt $reading.lineCount)
    $relaunch = if ($relaunchFresh) { ([string]$relaunchNow.folder).TrimEnd("\") } else { "" }
    if ($relaunchFresh) { Add-LaunchTarget ([string]$relaunchNow.exe) }

    $state = Get-State @($script:ProductRoot, $script:TransitionFolder)
    Add-InstalledBundle $state

    $visible = @(Get-VisibleRows $state)
    $payloads = @($state.payload | Where-Object { $_.exists })
    $defaultEntry = Get-PayloadEntry $state $script:ProductRoot
    $marker = Get-MarkerValue $state "InstallPath"

    Assert-Observed "upgradeCode" (Get-PackageState -MsiPath $BuiltMsi).upgradeCode $null
    $transitionEntry = Get-PayloadEntry $state $script:TransitionFolder
    Assert-Observed "payloadRoot" (Get-ObservedPayloadRoot $state) $script:TransitionFolder
    Assert-Observed "payloadExists" ([bool]($transitionEntry -and $transitionEntry.exists)) $true
    Assert-Observed "payloads" $payloads.Count 1
    Assert-Observed "defaultRootExists" ([bool]($defaultEntry -and $defaultEntry.exists)) $false
    Assert-Observed "foldersRooted" (Test-FoldersRooted $state.folders $script:TransitionFolder) $true
    Assert-Observed "foldersNamingDefault" (Get-FolderCountUnder $state.folders $script:ProductRoot) 0
    Assert-Observed "visibleRegistrations" $visible.Count 1
    Assert-Observed "markerInstallPath" $marker $null
    Assert-Observed "relaunchFolder" $relaunch $null
    # Recorded, never asserted: how much the channel grew. A diagnostic beside the record's own line
    # number, which is what proves the freshness above.
    Assert-Observed "relaunchLines" ($relaunchNow.lineCount - $reading.lineCount) $null
    # Recorded, never asserted: the engine's files under the folder the update kept. This is the reading
    # that answers a window opened with "No database engine is installed", and the live run of 2026-12-12
    # carried nothing that could say whether the update had installed the engine at all.
    Assert-Observed "engineFiles" (Get-FileCountUnder (Join-Path $script:TransitionFolder "plugins")) $null

    # The update's own cleanup runs before the reset: a process the run started is not the prohibition on
    # uninstalling what the run did not install (W40). The sweep is given no folder -- it ends the
    # executable this update's relaunch reported, wherever the product's own reading put it -- and the
    # application's logs are copied into the records before the reset deletes them.
    $sweep = Stop-RunStartedApplications $id
    Save-RunApplicationEvidence $id
    Assert-Observed "applicationsFound" $sweep.found $null

    if (-not $relaunchFresh) {
        Write-CaseFail $id "relaunch" "the update wrote no line to the bootstrapper's relaunch channel: its folder and exists= reading would be an earlier run's"
        return "failed"
    }
    if ($sweep.state -eq "unknown") {
        Write-CaseFail $id "relaunch" "the update's relaunch record named no executable, so an application it started cannot be recognised or ended"
        return "failed"
    }
    if ($sweep.found -eq 0 -and $relaunchNow.exists -eq "True") {
        Write-CaseFail $id "relaunch" "the bootstrapper logged exists=True and no DbClone.exe appeared within the wait"
        return "failed"
    }
    if (-not $sweep.ended) {
        Write-CaseFail $id "relaunch" "the application the run's /relaunch started is still running after a forced stop"
        return "failed"
    }

    return "installed"
}

function Invoke-M9 {
    $id = "M9"

    $seed = Resolve-PreviousPackage "" $script:ControlSeedName
    $control = Resolve-PreviousPackage "" $script:ControlSetupName
    if (-not $seed -or -not (Test-FileExists $seed)) {
        Write-Skip $id "no previous package $(Get-ExpectedPackagePath '' $script:ControlSeedName)"
        return "skipped"
    }
    if (-not $control -or -not (Test-FileExists $control)) {
        Write-Skip $id "no previous package $(Get-ExpectedPackagePath '' $script:ControlSetupName)"
        return "skipped"
    }

    $seedVersion = Get-PackageVersion $seed
    $controlVersion = Get-PackageVersion $control
    if ((Get-VersionValue $seedVersion) -ge (Get-VersionValue $controlVersion)) {
        Write-Skip $id "built $controlVersion is not higher than previous $seedVersion"
        return "skipped"
    }

    if (-not $script:TransitionFolder) {
        Write-CaseFail $id "folder" "pass -TransitionFolder <folder on any writable volume>; nothing installs to a guessed path"
        return "failed"
    }
    if (-not (Test-FolderExists (Split-Path -Qualifier $script:TransitionFolder))) {
        Write-CaseFail $id "folder" "$($script:TransitionFolder)'s volume does not exist"
        return "failed"
    }
    if (-not (Assert-CleanMachine $id)) { return "failed" }

    Add-InstalledProduct $seed
    $code = Install-Msi $seed "INSTALLFOLDER=`"$($script:TransitionFolder)`""
    if ($script:RebootExitCodes -notcontains $code) {
        Write-Skip $id "predecessor could not install: msiexec /i returned $code"
        return "skipped"
    }

    # No /relaunch, so the control leaves no process behind (W40).
    $code = Install-Package $control "/quiet"
    if ($script:RebootExitCodes -notcontains $code) {
        Write-CaseFail $id "install" "$(Split-Path -Leaf $control) returned $code"
        return "failed"
    }
    $state = Get-State @($script:ProductRoot, $script:TransitionFolder)
    Add-InstalledBundle $state

    $defaultEntry = Get-PayloadEntry $state $script:ProductRoot

    # The folder the seed was given is the discriminator, so both sides are measured: which roots exist,
    # and how many. A control that reports only the default root cannot show where the install went, and
    # the folder it was given is the one fact the case exists to record.
    Assert-Observed "payloadRoot" (Get-ObservedPayloadRoot $state) $null
    Assert-Observed "payloads" @($state.payload | Where-Object { $_.exists }).Count $null
    Assert-Observed "payloadExists" ([bool]($defaultEntry -and $defaultEntry.exists)) $true
    Assert-Observed "markerInstallPath" (Get-MarkerValue $state "InstallPath") $null

    return "installed"
}

# --- baselines ------------------------------------------------------------------------------------

function Get-BaselinePath([string]$Id) {
    return Join-Path $script:BaselineDir "$Id.expected.json"
}

function Read-Baseline([string]$Id) {
    $path = Get-BaselinePath $Id
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $null }
    return (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json)
}

# `structure` is compared; `identity` is recorded. A baseline declared against a fixed released package
# keeps that package's `sha256` as its one refusal (D8).
function Compare-Baseline([string]$Id, $Baseline, $Identity) {
    if ($null -eq $Baseline) { return }

    foreach ($property in $Baseline.structure.PSObject.Properties) {
        if (-not $script:Observations.Contains($property.Name)) {
            [void]$script:Mismatches.Add("structure.$($property.Name): the baseline records it, this run does not")
            continue
        }
        if ([string]$script:Observations[$property.Name] -ne [string]$property.Value) {
            [void]$script:Mismatches.Add("structure.$($property.Name): baseline '$($property.Value)', this run '$($script:Observations[$property.Name])'")
        }
    }

    if ($Baseline.identity -and $Baseline.identity.seed -and $Identity.seed) {
        if ($Baseline.identity.seed.sha256 -and $Identity.seed.sha256 -ne $Baseline.identity.seed.sha256) {
            [void]$script:Mismatches.Add("identity.seed.sha256: the baseline was written against '$($Baseline.identity.seed.sha256)', this run installed '$($Identity.seed.sha256)'")
        }
    }
}

# The one word a record was missing. `outcome` says what the case did (`installed`, `passed`,
# `reported`); `verdict` says whether what it read is what the plan fixes, and it never reads `ok` for a
# control case -- on M9 a match means the defect reproduced.
function Get-CaseVerdict([string]$Id, [string]$Outcome) {
    if ($Outcome -eq "skipped") { return "skipped" }
    if ($Outcome -eq "failed") { return "failed" }

    $row = @($script:Cases | Where-Object { $_.Id -eq $Id }) | Select-Object -First 1
    if ($row -and $row["Control"]) { return "recorded" }
    if ($script:Mismatches.Count -gt 0) { return "mismatch" }
    if (@($script:Checks | Where-Object { $null -ne $_["ok"] }).Count -eq 0) { return "recorded" }
    return "ok"
}

function Write-RunRecord([string]$Id, $Mode, [string]$Outcome, $Identity, $Baseline) {
    if (-not (Test-Path -LiteralPath $OutDir -PathType Container)) {
        New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    }

    $record = [ordered]@{
        case         = $Id
        name         = (Get-CaseName $Id)
        mode         = $Mode
        outcome      = $Outcome
        verdict      = (Get-CaseVerdict $Id $Outcome)
        startedUtc   = $script:CaseStarted
        finishedUtc  = (Get-Date).ToUniversalTime().ToString("o")
        reasons      = @($script:Reasons)
        checks       = @($script:Checks)
        observations = $script:Observations
        identity     = $Identity
        baseline     = $Baseline
    }

    $path = Join-Path $OutDir "$Id.json"
    Set-Content -LiteralPath $path -Value ($record | ConvertTo-Json -Depth 10) -Encoding utf8
    Write-Step "record: $path"
}

# The run's own result, beside the case records: `cleanup` is the last sweep's answer, and a run whose
# application survived the stop request must not read as a clean run once the window is gone. It is a
# record, never an exit-code rule -- the reported mode's policy is unchanged (`D9`).
function Write-RunSummary([string[]]$Cases, [string[]]$Failed, $Cleanup) {
    if (-not (Test-Path -LiteralPath $OutDir -PathType Container)) {
        New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    }

    $record = [ordered]@{
        case        = "run"
        name        = "the matrix run itself"
        cases       = @($Cases)
        failed      = @($Failed)
        cleanup     = $Cleanup
        finishedUtc = (Get-Date).ToUniversalTime().ToString("o")
    }

    $path = Join-Path $OutDir "run.json"
    Set-Content -LiteralPath $path -Value ($record | ConvertTo-Json -Depth 6) -Encoding utf8
    Write-Step "run record: $path"
}

function Save-Baseline([string]$Id, $Identity) {
    $baseline = [ordered]@{
        case      = $Id
        name      = (Get-CaseName $Id)
        written   = (Get-Date).ToUniversalTime().ToString("o")
        structure = $script:Observations
        identity  = $Identity
    }

    $path = Get-BaselinePath $Id
    if (-not (Test-Path -LiteralPath $script:BaselineDir -PathType Container)) {
        New-Item -ItemType Directory -Path $script:BaselineDir -Force | Out-Null
    }
    Set-Content -LiteralPath $path -Value ($baseline | ConvertTo-Json -Depth 10) -Encoding utf8
    Write-Step "baseline written from this passing run: $path"
}

# --- the run --------------------------------------------------------------------------------------

# A case's own name carries a comma (`clean MSI install, then read it`), so a request that is already a
# complete case name is kept whole; only a value that is no case name is read as a comma-separated
# list (`pwsh -File` hands `-Case "a,b"` over as one string). Every request then resolves to a case
# id below, and the id is what the run carries.
$requested = New-Object System.Collections.ArrayList
foreach ($value in @($Case | Where-Object { $_ })) {
    $probe = $value.Trim()
    if (-not $probe) { continue }
    $exact = @($script:Cases | Where-Object { $_.Name -ieq $probe -or $_.Id -ieq $probe })
    if ($exact.Count -gt 0 -or $probe.IndexOf(",") -lt 0) { [void]$requested.Add($probe); continue }
    foreach ($piece in ($probe -split ",")) {
        $trimmed = $piece.Trim()
        if ($trimmed) { [void]$requested.Add($trimmed) }
    }
}
$requested = @($requested)

if ($List) {
    # `$case` is the typed parameter, not a loop variable: reusing it here would coerce each row to a string.
    foreach ($row in $script:Cases) { Write-Host "  $($row.Name)" }
    exit 0
}

# The run writes the transcript the README's two commands are expected to leave (`D3`): beside the
# records, so a `reported` case still has its reason after the window closes. A wrapper that already
# transcribes passes `-NoTranscript` and keeps ownership of its own log.
if (-not $NoTranscript) {
    if (-not (Test-Path -LiteralPath $OutDir -PathType Container)) {
        New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
    }
    try {
        Start-Transcript -Path (Join-Path $OutDir "run.log") -Append -ErrorAction Stop | Out-Null
        $script:OwnTranscript = $true
        Write-Step "transcript: $(Join-Path $OutDir 'run.log')"
    }
    catch {
        Write-Step "no transcript written: $($_.Exception.Message)"
    }
}

if ($requested.Count -eq 0 -or $requested -contains "all") {
    $selected = $script:Schedule
}
else {
    $wanted = New-Object System.Collections.ArrayList
    foreach ($value in $requested) {
        $resolved = Resolve-CaseRequest $value
        if (-not $resolved) { Exit-Run 1 }
        if (-not $wanted.Contains($resolved)) { [void]$wanted.Add($resolved) }
    }
    # The order is the schedule's, never the order the operator typed (D5: the reset pair runs first).
    $selected = @($script:Schedule | Where-Object { $wanted -contains $_ })
}

if (-not $BuiltMsi -or -not (Test-FileExists $BuiltMsi)) {
    Write-Host "Test-InstallerState.ps1 needs -BuiltMsi <file> (D6): the installer a case installs." -ForegroundColor Red
    Exit-Run 1
}

if (($selected -contains "M2" -or $selected -contains "M8") -and (-not $BuiltSetup -or -not (Test-FileExists $BuiltSetup))) {
    Write-Host "The clean bundle install and the custom-folder update install the bundle, so they need -BuiltSetup <file> (D6)." -ForegroundColor Red
    Exit-Run 1
}

Write-Host "Installer state matrix: $($selected.Count) case(s) — mode $(if ($Enforce) { 'enforce' } else { 'report' })" -ForegroundColor Cyan

# A run's record set is this run's: the case records an earlier matrix left are removed before the
# first case runs, because `Reset-AfterRun.ps1` dates its user-data cleanup from the earliest record
# and a stale one would reach back past the files an operator saved between the two runs. A partial
# run (`-Case ...`) therefore leaves the cases it did not run with no record -- which the reset reads
# as "not this run's package", never as an older starting point. The baselines under `tests\` and the
# transcript are not touched.
#
# Those records are also the earlier run's recovery: the reset uninstalls exactly what they name. They
# are rotated only by a run that will actually start, so a machine that still carries DbClone state is
# refused here, before a single record is removed, and keeps the records that describe it. `-Force`
# accepts such a machine; the run it accepts writes its own records, and keeping the stale ones would
# drag the reset's cleanup cutoff backwards.
$leftover = @(Get-GuardFindings)
if ($leftover.Count -gt 0 -and -not $Force) {
    Write-Host "The machine is not disposable: $($leftover -join '; '). The records of the previous run are kept for Reset-AfterRun.ps1. Use -Force only on a runner that may be destroyed." -ForegroundColor Red
    Exit-Run 1
}

if (Test-Path -LiteralPath $OutDir -PathType Container) {
    foreach ($row in $script:Cases) {
        $stale = Join-Path $OutDir "$($row.Id).json"
        if (Test-Path -LiteralPath $stale -PathType Leaf) {
            Remove-Item -LiteralPath $stale -Force -ErrorAction SilentlyContinue
        }
    }
    # The run's own result is rotated too: an earlier run's `run.json` must not describe a cleanup this
    # run has not performed yet.
    $staleRun = Join-Path $OutDir "run.json"
    if (Test-Path -LiteralPath $staleRun -PathType Leaf) {
        Remove-Item -LiteralPath $staleRun -Force -ErrorAction SilentlyContinue
    }
}

# The uninstall case only runs as the clean install's pair; its premise is that installation (D5, W37).
$script:M1Ran = $false
$script:M1ProductCode = ""
$script:CaseStarted = ""

$failed = New-Object System.Collections.ArrayList
$enforcedFailure = $false

foreach ($id in $selected) {
    $info = @($script:Cases | Where-Object { $_.Id -eq $id })[0]
    $mode = if ($Report) { "report" } elseif ($Enforce -and $info.Mode -eq "enforce") { "enforce" } else { "report" }

    Reset-Observations
    $script:InstallAttempted = $false
    $script:CurrentCaseId = $id
    $script:InstallOrdinal = 0
    $script:CaseStarted = (Get-Date).ToUniversalTime().ToString("o")
    Write-Host "`n--- $($info.Name)  [$mode]" -ForegroundColor Cyan

    # A package the reader cannot open is this case's failure, not the run's: nothing has been installed
    # yet, so the case is recorded as failed and the loop goes on instead of ending the matrix here.
    $identity = [ordered]@{}
    try {
        $builtIdentity = if ($id -in @("M1", "M3", "M4", "M5", "M6", "M7")) { Get-PackageIdentity $BuiltMsi } else { Get-PackageIdentity $BuiltSetup }
        $identity = [ordered]@{ built = $builtIdentity }
        if ($id -eq "M3") { $identity.seed = Get-PackageIdentity (Resolve-PreviousPackage $PreviousMsi $script:TransitionSeedName) }
        if ($id -eq "M4") { $identity.seed = Get-PackageIdentity (Resolve-PreviousPackage $PreviousSetup $script:ControlSetupName) }
        if ($id -eq "M8") { $identity.seed = Get-PackageIdentity (Resolve-PreviousPackage $PreviousMsi $script:TransitionSeedName) }
        if ($id -eq "M9") {
            $identity.seed = Get-PackageIdentity (Resolve-PreviousPackage "" $script:ControlSeedName)
            $identity.control = Get-PackageIdentity (Resolve-PreviousPackage "" $script:ControlSetupName)
        }
    }
    catch {
        Write-CaseFail $id "identity" $_.Exception.Message
        [void]$failed.Add($id)
        if ($mode -eq "enforce") { $enforcedFailure = $true }
        Write-RunRecord $id $mode "failed" $identity $null
        continue
    }

    $outcome = "failed"
    try {
        $outcome = & "Invoke-$id"
    }
    catch {
        Write-CaseFail $id "exception" $_.Exception.Message
    }

    # The pair only covers an install that succeeded: when M1 fails, M6 has nothing to uninstall and
    # skips, so M1's own reset has to run.
    $paired = ($id -eq "M1" -and $selected -contains "M6" -and $outcome -eq "installed")

    if ($outcome -eq "installed") {
        if ($id -eq "M1") {
            $script:M1Ran = $true
            $script:M1ProductCode = (Get-PackageState -MsiPath $BuiltMsi).productCode
        }
        if ($id -eq "M6") { $script:M1Ran = $false }
    }

    # Cleanup runs after every case that started an install, whatever it then reported: a failed, thrown
    # or skipped case has still installed what it captured, and the next case's guard would see it. A case
    # that never reached an install has nothing to undo, and its own guard already named the state it found.
    # The clean install and its uninstall are one pair (D5): M6's `/x` is M1's reset.
    if ($script:InstallAttempted -and -not $paired -and $id -ne "M6") {
        try {
            if (-not (Reset-Machine $id)) { $outcome = "failed" }
        }
        catch {
            Write-CaseFail $id "reset" $_.Exception.Message
            $outcome = "failed"
        }
    }

    if ($outcome -eq "skipped") {
        Write-RunRecord $id $mode "skipped" $identity $null
        continue
    }

    if ($outcome -eq "failed") {
        [void]$failed.Add($id)
        Write-RunRecord $id $mode "failed" $identity $null
        if ($mode -eq "enforce") { $enforcedFailure = $true }
        continue
    }

    # The same rule as the identity above: a baseline this run cannot read fails the case, not the run.
    $baseline = $null
    try {
        $baseline = Read-Baseline $id
        Compare-Baseline $id $baseline $identity
    }
    catch {
        Write-CaseFail $id "baseline" $_.Exception.Message
        [void]$failed.Add($id)
        if ($mode -eq "enforce") { $enforcedFailure = $true }
        Write-RunRecord $id $mode "failed" $identity $null
        continue
    }

    if ($script:Mismatches.Count -eq 0) {
        Write-CasePass $id
        if ($WriteBaseline) { Save-Baseline $id $identity }
        Write-RunRecord $id $mode "passed" $identity $baseline
        continue
    }

    if ($mode -eq "enforce") {
        Write-CaseFail $id "assertions" ($script:Mismatches -join '; ')
        [void]$failed.Add($id)
        $enforcedFailure = $true
    }
    else {
        Write-CaseReport $id ($script:Mismatches -join '; ')
    }
    Write-RunRecord $id $mode "reported" $identity $baseline
}

# The run's last look, and the only one after the loop: a `/relaunch` application that was still starting
# when its case gave up would land here. `Reset-AfterRun.ps1` ends files and registrations, never a process,
# so the matrix ends its own before it reports -- and records that answer in `run.json`, because the console
# line is gone when the window closes.
$finalSweep = Stop-RunStartedApplications "" 10
$cleanup = [ordered]@{ found = $finalSweep.found; ended = $finalSweep.ended; state = $finalSweep.state }
Write-RunSummary @($selected) @($failed) $cleanup

Write-Host "`nInstaller state matrix finished: $($selected.Count) case(s), $($failed.Count) failed." -ForegroundColor Cyan
if ($failed.Count -gt 0) {
    Write-Host "  failed: $(($failed | ForEach-Object { Get-CaseName $_ }) -join ' | ')" -ForegroundColor Red
}
if ($finalSweep.state -eq "unknown") {
    Write-Host "  cleanup: the run attempted /relaunch and its channel named no executable, so a window it started cannot be recognised -- recorded in run.json; the exit code is unchanged (D9)" -ForegroundColor Red
}
elseif (-not $finalSweep.ended) {
    Write-Host "  cleanup: an application this run started is still running after a forced stop -- recorded in run.json; the exit code is unchanged (D9)" -ForegroundColor Red
}
if ($enforcedFailure) { Exit-Run 1 }
Exit-Run 0
