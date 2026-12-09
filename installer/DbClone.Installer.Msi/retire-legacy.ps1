# retire-legacy.ps1 - retires the Apps & features registrations the MSI does not own (Bug 04).
#
# Started detached by the RetireLegacyRegistrations custom action, as LocalSystem,
# while this installation still holds the installer's global execute mutex. A nested
# uninstaller cannot run under that mutex, so the script waits (bounded) for it to be
# released and only then runs the leftover's own uninstaller:
#
#   - the row a previous Burn bundle registered under its ProviderKey (the bundle
#     registers no MSI product there, so a major upgrade of the MSI cannot remove it).
#
# A legacy Inno Setup installation is not handled here: its uninstaller deletes the
# files it recorded, and the record is what INSTALLFOLDER was pre-filled from, so it
# is retired by the MSI itself before its files land (Package.wxs, RetireLegacyInno).
#
# The row is retired through its own uninstaller, so its registration and its package
# cache leave together; an absent row is a no-op. The outcome is appended to
# %ProgramData%\DbClone\installer\DbClone-legacy-retire.log - a stable path, because
# the account is LocalSystem when the service performs the install, and %TEMP% there
# is the service's own temp folder, not the operator's. Only read-only registry
# access is used here: no key is written or deleted by this script.

$logDirectory = Join-Path $env:ProgramData 'DbClone\installer'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$log = Join-Path $logDirectory 'DbClone-legacy-retire.log'

# Wait for the installation that started us to finish. Bounded: a child that never
# gets the mutex gives up instead of outliving its purpose.
$mutex = New-Object System.Threading.Mutex -ArgumentList @($false, 'Global\_MSIExecute')
$released = $mutex.WaitOne(300000)
Add-Content -Path $log -Value ('wait for Global\_MSIExecute released: ' + $released)
if (-not $released) { exit 9 }

# Burn bundle registration, both registry views: a per-machine bundle writes into the
# view that matches its platform, so at most one view answers.
$bundleKeys = @(
    'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{144F1143-5DED-4593-9B7F-1129DE11B7EA}',
    'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{144F1143-5DED-4593-9B7F-1129DE11B7EA}'
)
$bundleCommand = $null
foreach ($key in $bundleKeys) {
    $value = (Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).QuietUninstallString
    if ($value) { $bundleCommand = $value; break }
}
if ($bundleCommand) {
    Add-Content -Path $log -Value ('bundle: ' + $bundleCommand)
    Start-Process -FilePath cmd.exe -ArgumentList @('/c', $bundleCommand) -Wait -WindowStyle Hidden
    Add-Content -Path $log -Value 'bundle: done'
}
else {
    Add-Content -Path $log -Value 'bundle: absent'
}
