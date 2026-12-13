# Run-Case.ps1 — the Windows Sandbox entry point for the install matrix (feature 17, plan `D4`)
#
# `installer-state.wsb` runs this from its `LogonCommand` on a host the operator declares disposable.
# It resolves the built pair inside the repository the sandbox mapped read-only, records into the
# results folder the sandbox mapped writable, and calls `installer\Test-InstallerState.ps1`. It decides
# nothing the runner decides: the guard, the modes and the assert vocabulary are the runner's.
#
# The sandbox maps one repository folder and one results folder, so it runs the five cases that install into
# the product's own folder. The cases that install into a folder the operator names cannot run here, and
# the wrapper refuses them (plan `D4`).

param(
    [string[]]$Case = @(),
    [string]$Repository = "C:\DbClone",
    [string]$OutDir = "C:\results",
    [string]$PreviousDir = "",
    [switch]$Report
)

$ErrorActionPreference = "Stop"

# The case is requested without editing the `.wsb`: a `case.txt` in the results folder with one request per
# line - a case name (`custom install folder`), a piece of one, or an id (`M1`). With neither a parameter
# nor that file, the clean install and its uninstall run, because the uninstall requires it (`D5`).
# One request per line, never two names joined by a comma: a case's own name carries a comma
# (`clean MSI install, then read it`), so a name is forwarded whole and the runner reads a comma as a
# separator only in a value that is no case name of its own. Every value is forwarded as it was written.
$requested = @($Case | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($requested.Count -eq 0) {
    $requestFile = Join-Path $OutDir "case.txt"
    if (Test-Path -LiteralPath $requestFile -PathType Leaf) {
        $requested = @(Get-Content -LiteralPath $requestFile | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }
}
if ($requested.Count -eq 0) { $requested = @("clean MSI install, then read it", "uninstall after a clean install leaves nothing") }

# The runner owns the case table; this list repeats only the cases that install into a folder the operator
# names, because the wrapper has to refuse them before the runner is called. Both spellings are here: the
# names a run prints, and the plan's references, which the runner still resolves.
$hostOnly = @("M3", "previous MSI upgraded by the built MSI",
    "M7", "custom install folder",
    "M8", "an update keeps the custom folder",
    "M9", "the downgrade control")
$refused = @($requested | Where-Object {
        $asked = $_
        # Either direction counts: a full name contains a shortened request, and a shortened name is
        # contained in the full one.
        @($hostOnly | Where-Object {
                $_.IndexOf($asked, [System.StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                $asked.IndexOf($_, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
            }).Count -gt 0
    })
if ($refused.Count -gt 0) {
    Write-Host "Windows Sandbox has no folder of its own to offer, and these install into a folder you name — run them on a host, not here: $($refused -join ' | ')." -ForegroundColor Red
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
        Case         = $requested
        BuiltMsi     = $msi.FullName
        OutDir       = $OutDir
        # This script owns `run.log` here (it writes the banner above into it, and the sandbox folder is
        # the only place the run's text can go), so the runner must not start a second one at that path.
        NoTranscript = $true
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
