# Run-Case.ps1 — the Windows Sandbox entry point for the install matrix (feature 17, plan `D4`)
#
# `installer-state.wsb` runs this from its `LogonCommand` on a host the operator declares disposable.
# It resolves the built pair inside the repository the sandbox mapped read-only, records into the
# results folder the sandbox mapped writable, and calls `installer\Test-InstallerState.ps1`. It decides
# nothing the runner decides: the guard, the modes and the assert vocabulary are the runner's.
#
# The sandbox has one mapped folder and no second drive, so it runs `M1`–`M6` only — `M7`, `M8` and
# `M9` need `D:` and are CI-only (plan `D4`).

param(
    [string[]]$Case = @(),
    [string]$Repository = "C:\DbClone",
    [string]$OutDir = "C:\results",
    [string]$PreviousDir = "",
    [switch]$Report
)

$ErrorActionPreference = "Stop"

# The case is requested without editing the `.wsb`: a `case.txt` in the results folder holding one line
# (`M4`, or `M1,M6`). With neither a parameter nor that file, the pair `M1,M6` runs, which is the pair
# `M6` requires (`D5`).
$requested = @($Case | ForEach-Object { $_ -split "," } | Where-Object { $_ })
if ($requested.Count -eq 0) {
    $requestFile = Join-Path $OutDir "case.txt"
    if (Test-Path -LiteralPath $requestFile -PathType Leaf) {
        $firstLine = Get-Content -LiteralPath $requestFile | Where-Object { $_.Trim() } | Select-Object -First 1
        if ($firstLine) { $requested = @($firstLine -split "," | ForEach-Object { $_.Trim() } | Where-Object { $_ }) }
    }
}
if ($requested.Count -eq 0) { $requested = @("M1", "M6") }

$needsSecondDrive = @($requested | Where-Object { $_ -in @("M7", "M8", "M9") })
if ($needsSecondDrive.Count -gt 0) {
    Write-Host "Windows Sandbox has no second drive: M7, M8 and M9 are CI-only (asked: $($needsSecondDrive -join ', '))." -ForegroundColor Red
    exit 1
}

$artifacts = Join-Path $Repository "artifacts"
$msi = Get-ChildItem -Path $artifacts -Filter "DbClone-*.msi" -File -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $msi) {
    Write-Host "No DbClone-*.msi under $artifacts — build the installer on the host first (build-installer-wix.ps1)." -ForegroundColor Red
    exit 1
}
$setup = Get-ChildItem -Path $artifacts -Filter "DbClone-Setup-*.exe" -File -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1

# The released pairs the transition cases seed from (`D6`): the operator puts them in `artifacts\previous`
# on the host, which the read-only mapping leaves readable here.
if (-not $PreviousDir) {
    $candidate = Join-Path $artifacts "previous"
    if (Test-Path -LiteralPath $candidate -PathType Container) { $PreviousDir = $candidate }
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
$transcript = Join-Path $OutDir "run.log"
try { Start-Transcript -LiteralPath $transcript -Force | Out-Null } catch { }

try {
    Write-Host "Windows Sandbox run — repository $Repository (read-only), results $OutDir" -ForegroundColor Cyan
    Write-Host "  built MSI:   $($msi.FullName)"
    if ($setup) { Write-Host "  built setup: $($setup.FullName)" }
    if ($PreviousDir) { Write-Host "  previous:    $PreviousDir" }
    Write-Host "  cases:       $($requested -join ', ')"

    $arguments = @{
        Case     = $requested
        BuiltMsi = $msi.FullName
        OutDir   = $OutDir
    }
    if ($setup) { $arguments.BuiltSetup = $setup.FullName }
    if ($PreviousDir) { $arguments.PreviousDir = $PreviousDir }
    # `-Enforce` is what a disposable host wants: each case still runs in the mode its own row
    # registers (`D9`), so today's `report` rows record and never fail the run.
    if (-not $Report) { $arguments.Enforce = $true }

    & (Join-Path $Repository "installer\Test-InstallerState.ps1") @arguments
    $code = $LASTEXITCODE
}
finally {
    try { Stop-Transcript | Out-Null } catch { }
}

exit $code
