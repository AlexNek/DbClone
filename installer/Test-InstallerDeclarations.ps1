# Test-InstallerDeclarations.ps1 — the declarations the package makes about itself
#
# One call from `build-installer-wix.ps1`, after the MSI is built, reading the MSI just built, the version
# the build was given and the publish folder the same run filled (feature 17, plan `D3`). The four rules
# below each name themselves on failure, then the bundle↔MSI pair table is checked by
# `Test-InstallerParity.ps1` (`D7`), whose verdict is part of this call's exit code.
#
# Both checks are engine-neutral: no adapter project, dialect name or assembly name is written here.
# The payload rule compares path sets and prints the count as a shape note — never a pass/fail constant —
# so a legitimate publish change does not redden the gate and no constant is edited to clear it.
#
# Usage:
#   .\Test-InstallerDeclarations.ps1 -MsiPath ..\installer\DbClone.Installer.Msi\bin\Release\DbClone.msi `
#       -Version 2.1.0 -PublishDir ..\src\DbClone.UI\bin\publish

param(
    [Parameter(Mandatory = $true)]
    [string]$MsiPath,
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [Parameter(Mandatory = $true)]
    [string]$PublishDir,
    [string]$BundlePath = "",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

. "$PSScriptRoot\MsiTables.ps1"

# The product's own identity, as declared in Package.wxs. A change here is a deliberate product
# decision, not a build detail, so the rule reads it from one place rather than from the machine.
$script:ExpectedUpgradeCode = "{A3F7C2E1-9B4D-4E8A-B6F1-2D5C8A3E7F90}"
$script:InstallFolderKey = "INSTALLFOLDER"
$script:HandAuthoredFile = "retire-legacy.ps1"

function Write-Pass([string]$message) {
    Write-Host "OK      $message" -ForegroundColor Green
}

function Write-Fail([string]$message) {
    Write-Host "FAILED  $message" -ForegroundColor Red
}

function Get-PropertyValue($Properties, [string]$Name) {
    if ($Properties.ContainsKey($Name)) { return [string]$Properties[$Name] }
    return ""
}

# A file's path below `INSTALLFOLDER`: walk `Directory_Parent` up, reading `DefaultDir` at every step,
# and stop at the install folder itself. A directory's readable name is never its `Directory` key — the
# WiX harvest generates a key — so the walk is the only way to the table's own path.
function Get-RelativeInstalledPath([string]$DirectoryKey, $Directories) {
    $segments = New-Object System.Collections.ArrayList
    $key = $DirectoryKey
    $guard = 0

    while ($key -and $key -ne $script:InstallFolderKey -and $Directories.ContainsKey($key) -and $guard -lt 64) {
        [void]$segments.Insert(0, $Directories[$key].Name)
        $key = $Directories[$key].Parent
        $guard++
    }

    return ($segments -join "\")
}

# Every file the package installs, as a path relative to the folder it installs into.
function Read-PackagePayload([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "MSI '$full' does not exist"
    }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $null
    try {
        $database = $installer.OpenDatabase($full, 0)

        $directories = @{}
        foreach ($row in @(Read-MsiRows $database "SELECT Directory, Directory_Parent, DefaultDir FROM Directory")) {
            $directories[$row[0]] = @{ Parent = $row[1]; Name = (Get-LongName $row[2]) }
        }

        $components = @{}
        foreach ($row in @(Read-MsiRows $database "SELECT Component, Directory_ FROM Component")) {
            $components[$row[0]] = $row[1]
        }

        $files = @()
        $outside = New-Object System.Collections.ArrayList
        foreach ($row in @(Read-MsiRows $database "SELECT File, Component_, FileName FROM File")) {
            $directoryKey = $components[$row[1]]
            $name = Get-LongName $row[2]
            if (-not $directoryKey) {
                [void]$outside.Add($name)
                continue
            }

            $relative = Get-RelativeInstalledPath $directoryKey $directories
            $files += if ($relative) { "$relative\$name" } else { $name }
        }

        return [ordered]@{ Files = @($files); OutsideInstallFolder = @($outside); Directories = $directories }
    }
    finally {
        if ($null -ne $database) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($database) }
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
    }
}

# The publish folder the same run filled, as relative paths.
function Read-PublishPayload([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    if (-not (Test-Path -LiteralPath $full -PathType Container)) {
        throw "publish folder '$full' does not exist"
    }

    $prefix = $full.TrimEnd("\") + "\"
    $files = @()
    foreach ($item in (Get-ChildItem -LiteralPath $full -Recurse -File)) {
        $files += $item.FullName.Substring($prefix.Length)
    }
    return @($files)
}

$checks = 0
$failures = New-Object System.Collections.ArrayList

$fullMsi = [System.IO.Path]::GetFullPath($MsiPath)

# --- the package's tables, read once -------------------------------------------------------------

$installer = New-Object -ComObject WindowsInstaller.Installer
$database = $null
try {
    $database = $installer.OpenDatabase($fullMsi, 0)

    $properties = @{}
    foreach ($row in @(Read-MsiRows $database "SELECT Property, Value FROM Property")) {
        $properties[$row[0]] = $row[1]
    }

    $icons = @()
    foreach ($row in @(Read-MsiRows $database "SELECT Name FROM Icon")) { $icons += [string]$row[0] }

    $upgrades = @(Read-MsiRows $database "SELECT UpgradeCode, VersionMin, VersionMax, Attributes FROM Upgrade")
    $directoryRows = @(Read-MsiRows $database "SELECT Directory, Directory_Parent, DefaultDir FROM Directory")
}
finally {
    if ($null -ne $database) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($database) }
    [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
}

# --- rule: identity ------------------------------------------------------------------------------

$checks++
$problems = New-Object System.Collections.ArrayList

$upgradeCode = Get-PropertyValue $properties "UpgradeCode"
if ($upgradeCode -ine $script:ExpectedUpgradeCode) {
    [void]$problems.Add("UpgradeCode is '$upgradeCode', not '$($script:ExpectedUpgradeCode)'")
}

$productVersion = Get-PropertyValue $properties "ProductVersion"
if ($productVersion -ne $Version) {
    [void]$problems.Add("ProductVersion is '$productVersion', not the build's version '$Version'")
}

$allUsers = Get-PropertyValue $properties "ALLUSERS"
if ($allUsers -ne "1") {
    [void]$problems.Add("ALLUSERS is '$allUsers', not 1, so the product is not a per-machine install")
}

$onCode = @($upgrades | Where-Object { $_[0] -ieq $script:ExpectedUpgradeCode })
$upgradeRows = @($onCode | Where-Object { -not $_[1] })
$downgradeRows = @($onCode | Where-Object { -not $_[2] })
if ($upgradeRows.Count -ne 1) {
    [void]$problems.Add("the Upgrade table carries $($upgradeRows.Count) upgrade row(s) on the code, not exactly one")
}
if ($downgradeRows.Count -ne 1) {
    [void]$problems.Add("the Upgrade table carries $($downgradeRows.Count) downgrade row(s) on the code, not exactly one")
}

if ($problems.Count -gt 0) {
    Write-Fail "identity: $($problems -join '; ')"
    [void]$failures.Add("identity")
}
else {
    Write-Pass "identity: UpgradeCode $upgradeCode, ProductVersion $productVersion, ALLUSERS 1, one upgrade/downgrade pair"
}

# --- rule: payload -------------------------------------------------------------------------------

$checks++
$package = Read-PackagePayload $fullMsi
$publish = @(Read-PublishPayload $PublishDir) + $script:HandAuthoredFile

$packageSet = @($package.Files | Sort-Object -Unique)
$expectedSet = @($publish | Sort-Object -Unique)

$missing = @($expectedSet | Where-Object { $packageSet -notcontains $_ })
$extra = @($packageSet | Where-Object { $expectedSet -notcontains $_ })

if ($missing.Count -gt 0 -or $extra.Count -gt 0 -or $package.OutsideInstallFolder.Count -gt 0) {
    $detail = New-Object System.Collections.ArrayList
    if ($missing.Count -gt 0) {
        [void]$detail.Add("$($missing.Count) published file(s) missing from the package, e.g. $($missing[0..([Math]::Min(4, $missing.Count - 1))] -join ', ')")
    }
    if ($extra.Count -gt 0) {
        [void]$detail.Add("$($extra.Count) installed file(s) the publish folder does not carry, e.g. $($extra[0..([Math]::Min(4, $extra.Count - 1))] -join ', ')")
    }
    if ($package.OutsideInstallFolder.Count -gt 0) {
        [void]$detail.Add("$($package.OutsideInstallFolder.Count) file(s) install into no directory")
    }
    Write-Fail "payload: $($detail -join '; ')"
    [void]$failures.Add("payload")
}
else {
    Write-Pass "payload: $($packageSet.Count) installed file(s) equal the publish folder's set plus '$($script:HandAuthoredFile)' (shape note: $Runtime = $($packageSet.Count))"
}

# --- rule: folder --------------------------------------------------------------------------------

$checks++
$installFolderRows = @($directoryRows | Where-Object { $_[0] -eq $script:InstallFolderKey })

if ($installFolderRows.Count -ne 1) {
    Write-Fail "folder: the Directory table carries $($installFolderRows.Count) '$($script:InstallFolderKey)' row(s), not exactly one"
    [void]$failures.Add("folder")
}
else {
    $row = $installFolderRows[0]
    $problems = New-Object System.Collections.ArrayList
    if ($row[1] -ne "ProgramFiles6432Folder") {
        [void]$problems.Add("its parent is '$($row[1])', not ProgramFiles6432Folder")
    }
    $longName = Get-LongName $row[2]
    if ($longName -cne "DbClone") {
        [void]$problems.Add("its long name is '$longName', not DbClone")
    }

    if ($problems.Count -gt 0) {
        Write-Fail "folder: $($problems -join '; ')"
        [void]$failures.Add("folder")
    }
    else {
        Write-Pass "folder: one '$($script:InstallFolderKey)' row under ProgramFiles6432Folder, long name '$longName'"
    }
}

# --- rule: icon ----------------------------------------------------------------------------------

$checks++
if (-not $properties.ContainsKey("ARPPRODUCTICON")) {
    Write-Fail "icon: ARPPRODUCTICON is absent, so Apps & features draws no icon for the product"
    [void]$failures.Add("icon")
}
else {
    $iconId = [string]$properties["ARPPRODUCTICON"]
    if (@($icons | Where-Object { $_ -ieq $iconId }).Count -eq 0) {
        Write-Fail "icon: ARPPRODUCTICON names '$iconId', which is no row of the Icon table ($($icons.Count) row(s))"
        [void]$failures.Add("icon")
    }
    else {
        Write-Pass "icon: ARPPRODUCTICON -> Icon row '$iconId'"
    }
}

# --- rule: parity (the bundle↔MSI pair table, D7) -----------------------------------------------

$checks++
$null = & "$PSScriptRoot\Test-InstallerParity.ps1" -MsiPath $fullMsi -BundlePath $BundlePath
if ($LASTEXITCODE -ne 0) {
    [void]$failures.Add("parity")
}

# --- the verdict ----------------------------------------------------------------------------------

if ($failures.Count -gt 0) {
    Write-Host "Installer declarations: $($failures.Count) of $checks rule(s) failed ($($failures -join ', '))." -ForegroundColor Red
    exit 1
}

Write-Host "Installer declarations: $checks rule(s) passed." -ForegroundColor Green
exit 0
