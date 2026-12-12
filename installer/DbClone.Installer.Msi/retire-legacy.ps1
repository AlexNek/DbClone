# retire-legacy.ps1 - retires the Apps & features registration a previous Burn bundle left (Bug 04).
#
# Started by the RetireLegacyRegistrations custom action, as LocalSystem, while this installation
# still holds the installer's global execute mutex. A nested uninstaller cannot run under that
# mutex, so the copy the action starts only detaches a second copy of this script and returns; that
# copy waits (bounded) for the mutex to be released and only then runs the leftover's own
# uninstaller.
#
# Every run says what it did, and that is the point of this file's shape: the live run of
# 2026-12-11 (installer/Test-InstallerState.ps1, M4) read no log at all, and a helper that stays
# silent both when it is never started and when it finds nothing cannot tell the two apart. So the
# first line is written before anything else is attempted, a machine without a DbClone bundle row
# closes with `bundle: none`, and a completed retirement closes with `bundle: done` - the only line
# the harness treats as the part having settled.
#
# The row is found by the value Burn writes into it, `BundleProviderKey` - never by its key name:
# that name is a GUID Burn derives from the ProviderKey, and the AppSearch that searched for the
# derived name produced nothing on machines that carried the row. Both views are opened explicitly
# through RegistryView: a 32-bit process's `HKLM:\SOFTWARE\...` path is redirected into WOW6432Node,
# so the two hard-coded paths this file used to walk could both read the same (empty) view.
#
# Every step is appended to %ProgramData%\DbClone\installer\DbClone-legacy-retire.log - a stable
# path, because the account is LocalSystem when the service performs the install, and %TEMP% there
# is the service's own temp folder, not the operator's. Only read access is used on the machine's
# registrations: no key is written or deleted by this script. The leftover's own uninstaller owns
# that.

param(
    [switch]$Detached
)

$ErrorActionPreference = 'Stop'

$productNamePrefix = 'DbClone'
$logDirectory = Join-Path $env:ProgramData 'DbClone\installer'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$log = Join-Path $logDirectory 'DbClone-legacy-retire.log'

function Add-Part([string]$Text) {
    Add-Content -LiteralPath $log -Value $Text
}

$detachedValue = if ($Detached) { 'yes' } else { 'no' }
$systemValue = [System.Security.Principal.WindowsIdentity]::GetCurrent().IsSystem
Add-Part ('started: pid=' + $PID + ' detached=' + $detachedValue + ' system=' + $systemValue + ' script=' + $PSCommandPath)

# The action must not wait for the work, and the work must not run under the action's session: this
# installation holds Global\_MSIExecute until its script is finalized, so the copy the action started
# hands the wait to a detached copy and returns at once.
if (-not $Detached) {
    try {
        $relaunch = New-Object System.Diagnostics.ProcessStartInfo
        $relaunch.FileName = Join-Path $PSHOME 'powershell.exe'
        $relaunch.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" -Detached'
        $relaunch.WorkingDirectory = $PSScriptRoot
        $relaunch.UseShellExecute = $false
        $relaunch.CreateNoWindow = $true
        $child = [System.Diagnostics.Process]::Start($relaunch)
        Add-Part ('detached: pid=' + $child.Id)
        exit 0
    }
    catch {
        Add-Part ('error: detaching: ' + $_.Exception.Message)
        exit 1
    }
}

$views = @(
    [Microsoft.Win32.RegistryView]::Registry64,
    [Microsoft.Win32.RegistryView]::Registry32
)

$command = $null
$found = ''
$foundWhere = ''

foreach ($view in $views) {
    $base = $null
    $uninstall = $null
    try {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, $view)
        $uninstall = $base.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
        if (-not $uninstall) { continue }

        foreach ($name in @($uninstall.GetSubKeyNames())) {
            $row = $uninstall.OpenSubKey($name)
            if (-not $row) { continue }
            try {
                $displayName = [string]$row.GetValue('DisplayName', '')
                if (-not $displayName.StartsWith($productNamePrefix, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
                if (-not $row.GetValue('BundleProviderKey', $null)) { continue }
                $quiet = [string]$row.GetValue('QuietUninstallString', '')
                if (-not $quiet) { continue }

                $command = $quiet
                $found = $displayName
                $foundWhere = $view.ToString() + ' ' + $name
                break
            }
            finally {
                $row.Dispose()
            }
        }
    }
    catch {
        Add-Part ('error: ' + $view.ToString() + ': ' + $_.Exception.Message)
    }
    finally {
        if ($uninstall) { $uninstall.Dispose() }
        if ($base) { $base.Dispose() }
    }

    if ($command) { break }
}

if (-not $command) {
    Add-Part 'bundle: none'
    exit 0
}

Add-Part ('found: ' + $found + ' at ' + $foundWhere)

# `QuietUninstallString` is an executable path and its arguments; a quoted path may hold spaces, so
# the program is separated here instead of being handed to a shell that re-parses it.
$uninstaller = $command
$arguments = ''
if ($command.StartsWith('"')) {
    $close = $command.IndexOf('"', 1)
    if ($close -gt 0) {
        $uninstaller = $command.Substring(1, $close - 1)
        $arguments = $command.Substring($close + 1).Trim()
    }
}
else {
    $space = $command.IndexOf(' ')
    if ($space -gt 0) {
        $uninstaller = $command.Substring(0, $space)
        $arguments = $command.Substring($space + 1).Trim()
    }
}

$mutex = New-Object System.Threading.Mutex -ArgumentList @($false, 'Global\_MSIExecute')
try {
    # Bounded: a child that never gets the mutex gives up instead of outliving its purpose.
    $released = $mutex.WaitOne(300000)
    Add-Part ('wait for Global\_MSIExecute released: ' + $released)
    if (-not $released) { exit 9 }

    Add-Part ('bundle: ' + $command)
    $run = New-Object System.Diagnostics.ProcessStartInfo
    $run.FileName = $uninstaller
    $run.Arguments = $arguments
    $run.UseShellExecute = $false
    $run.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($run)
    $process.WaitForExit()
    Add-Part ('bundle: exit ' + $process.ExitCode)
    Add-Part 'bundle: done'
}
catch {
    Add-Part ('error: ' + $_.Exception.Message)
    exit 1
}
finally {
    $mutex.Dispose()
}
