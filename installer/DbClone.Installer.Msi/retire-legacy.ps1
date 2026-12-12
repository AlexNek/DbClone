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
#
# %ProgramData% itself is where that path can be taken away: it lets a standard user create a folder
# there and keep it. A folder this product did not create is therefore not trusted (see
# `Test-OwnedPath`), and on such a machine this copy writes no log and retires nothing.

param(
    [switch]$Detached
)

$ErrorActionPreference = 'Stop'

$productNamePrefix = 'DbClone'
$logStore = Join-Path $env:ProgramData 'DbClone'
$logDirectory = Join-Path $logStore 'installer'
$log = Join-Path $logDirectory 'DbClone-legacy-retire.log'

# A path that already exists is not thereby this product's: a line appended through a folder a
# standard user planted - or through a reparse point they placed in it - is a SYSTEM write nobody
# asked for, and a log they can still edit is not evidence. Every existing part of the path must be
# owned by SYSTEM, Administrators or TrustedInstaller and carry no reparse point. The owner cannot be
# forged into that set: giving a file an owner other than yourself needs a privilege a standard user
# does not hold. A refused path gets no log and no retirement - silence is the one outcome the log
# exists to rule out, so it is chosen only for a machine whose ProgramData this product does not own.
function Test-OwnedPath([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) { return $false }
    try { $owner = (Get-Acl -LiteralPath $Path).GetOwner([System.Security.Principal.SecurityIdentifier]).Value }
    catch { return $false }
    return @(
        'S-1-5-18',
        'S-1-5-32-544',
        'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464'
    ) -contains $owner
}

if (-not (Test-OwnedPath $logStore) -or -not (Test-OwnedPath $logDirectory)) { exit 1 }

New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null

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
        # Nothing is appended after the launch: the detached copy is the log's only writer from this
        # point, so a line written from this side can never land after the child's closing marker.
        # The child's own `started:` line names the pid this copy would have named.
        $null = [System.Diagnostics.Process]::Start($relaunch)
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
    if (-not $released) {
        # Gave up for good: nothing is appended after this line, so without it the log stops on the
        # wait itself -- which the reader cannot tell from a copy that is still waiting, and the part
        # stays open instead of failing. Only the terminal errors, not the recoverable registry view
        # notes, classify as `failed`.
        Add-Part 'error: Global\_MSIExecute was not released within 300 s'
        exit 9
    }

    # The wait is the whole acquisition: the leftover's uninstaller takes this same mutex itself, so
    # holding it here would block that uninstaller for as long as it runs.
    $mutex.ReleaseMutex()

    Add-Part ('bundle: ' + $command)
    $run = New-Object System.Diagnostics.ProcessStartInfo
    $run.FileName = $uninstaller
    $run.Arguments = $arguments
    $run.UseShellExecute = $false
    $run.CreateNoWindow = $true
    $process = [System.Diagnostics.Process]::Start($run)
    $process.WaitForExit()
    Add-Part ('bundle: exit ' + $process.ExitCode)
    # The uninstaller's own success codes, the ones the harness accepts for an uninstall: 0, "already
    # absent" (1605) and the two reboot results. Anything else did not retire the row, so the log must
    # not close with `bundle: done` -- the one line the harness reads as the part having settled.
    if (@(0, 1605, 3010, 1641) -notcontains $process.ExitCode) {
        Add-Part ('error: bundle uninstaller exit ' + $process.ExitCode)
        exit 1
    }
    Add-Part 'bundle: done'
}
catch {
    Add-Part ('error: ' + $_.Exception.Message)
    exit 1
}
finally {
    $mutex.Dispose()
}
