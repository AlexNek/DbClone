# Read-InstallerState.ps1 — one reader, one shape (feature 17, plan `D2`)
#
# Read-only. It opens no connection, writes nothing but the JSON file it is asked for, and never
# installs, uninstalls or edits a registry value. Its parts:
#
#   packages[]        a package given by path: an MSI's tables and hashes, or a bundle exe's hash
#                     and file version — a Burn package's own row is compressed inside the exe
#   products[]        the machine's Apps & features registrations, both registry views
#   folders[]         the `Installer\Folders` values the run is about, filtered
#   payload[]         one entry per root, an absent root kept as `exists: false`
#   cache[]           `%ProgramData%\Package Cache`, which a bundle install writes
#   installerCache[]  each registration's cached package under `Installer\UserData`
#   shortcuts[]       the installed `.lnk` files and their targets
#   markers[]         `HKLM\SOFTWARE\DbClone`: the product's own record of where it lives
#   relaunch          `%TEMP%\dbclone-relaunch.log`, the bootstrapper's own channel
#   retire            `%ProgramData%\DbClone\installer\DbClone-legacy-retire.log`, its last line
#
# The file is functions only: dot-sourcing it defines them and runs nothing. Invoked as a script it
# writes the JSON of `New-InstallerState` for the arguments given.
#
# Usage:
#   .\Read-InstallerState.ps1 -MsiPath ..\..\artifacts\DbClone-1.5.2.msi -OutFile state.json
#   .\Read-InstallerState.ps1 -BundlePath ..\..\artifacts\DbClone-Setup-1.5.2.exe -Stable
#   .\Read-InstallerState.ps1 -DeclaredRoot "$env:ProgramFiles\DbClone" -OutFile machine.json

param(
    [string]$MsiPath = "",
    [string]$BundlePath = "",
    [string[]]$DeclaredRoot = @(),
    [string]$StartMenuFolder = "",
    [string]$OutFile = "",
    [switch]$Stable
)

$ErrorActionPreference = "Stop"

. "$PSScriptRoot\MsiTables.ps1"

$script:ProductNamePrefix = "DbClone"
$script:InstallFolderRegistry = "SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\Folders"
$script:UninstallRegistry = "SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
$script:InstallerProductsRegistry = "SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\UserData"
$script:LegacyRetireLog = Join-Path $env:ProgramData "DbClone\installer\DbClone-legacy-retire.log"

# One value of a package's `Property` table, or the empty string when the row is absent.
function Get-PropertyValue($Properties, [string]$Name) {
    if ($Properties.Contains($Name)) { return [string]$Properties[$Name] }
    return ""
}

function Get-FileSha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

# The package code is not a `Property` row: Windows Installer keeps it in the package's summary
# information (property id 9). A `ProductCode` property row exists; a `PackageCode` one never does.
function Get-SummaryValue($Database, [int]$Id) {
    $summary = $null
    try {
        $summary = $Database.SummaryInformation(0)
        return [string]$summary.Property($Id)
    }
    catch { return "" }
    finally { if ($null -ne $summary) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($summary) } }
}

# `Installer\Folders` and install locations are written by many installers, and a value carrying an
# embedded null character is not a path: `Test-Path` throws on it, so a malformed value is reported
# as absent rather than ending the read.
function Test-FolderExists([string]$Path) {
    if (-not $Path) { return $false }
    if ($Path.IndexOf([char]0) -ge 0) { return $false }
    try { return (Test-Path -LiteralPath $Path -PathType Container) } catch { return $false }
}

function Test-FileExists([string]$Path) {
    if (-not $Path) { return $false }
    if ($Path.IndexOf([char]0) -ge 0) { return $false }
    try { return (Test-Path -LiteralPath $Path -PathType Leaf) } catch { return $false }
}

# --- packages[] ---------------------------------------------------------------------------------

function Get-PackageState([string]$MsiPath) {
    $full = Get-InputPath $MsiPath
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "MSI '$full' does not exist"
    }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $null

    try {
        $database = $installer.OpenDatabase($full, 0)

        $properties = [ordered]@{}
        foreach ($row in @(Read-MsiRows $database "SELECT Property, Value FROM Property")) {
            $properties[$row[0]] = $row[1]
        }

        $files = @(Read-MsiRows $database "SELECT File, Component_, FileName FROM File")
        # Only the icon's `Name` is read: the `Data` column is a binary stream, which `StringData`
        # cannot return, and the icon rule compares the id the property names, not the image.
        $icons = @(Read-MsiRows $database "SELECT Name FROM Icon")
        $shortcuts = @(Read-MsiRows $database "SELECT Shortcut, Directory_, Name, Target, Component_, Icon_ FROM Shortcut")

        return [ordered]@{
            role           = "package"
            kind           = "msi"
            path           = $full
            sha256         = Get-FileSha256 $full
            productCode    = Get-PropertyValue $properties "ProductCode"
            packageCode    = Get-SummaryValue $database 9
            productVersion = Get-PropertyValue $properties "ProductVersion"
            upgradeCode    = Get-PropertyValue $properties "UpgradeCode"
            allUsers       = Get-PropertyValue $properties "ALLUSERS"
            fileRows       = $files.Count
            propertyRows   = $properties.Count
            iconRows       = $icons.Count
            shortcutRows   = $shortcuts.Count
            properties     = $properties
        }
    }
    finally {
        if ($null -ne $database) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($database) }
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
    }
}

# A bundle exe has no readable tables: its package row is compressed inside the executable. The
# version a bundle does report is its file version, which is the package's own version.
function Get-BundleState([string]$BundlePath) {
    $full = Get-InputPath $BundlePath
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "bundle '$full' does not exist"
    }

    $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($full)

    return [ordered]@{
        role        = "package"
        kind        = "bundle"
        path        = $full
        sha256      = Get-FileSha256 $full
        fileVersion = [string]$info.FileVersion
    }
}

# --- the machine --------------------------------------------------------------------------------

function Get-RegistryValueMap([string]$Root, [string]$View, [string]$SubKey) {
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::$Root, [Microsoft.Win32.RegistryView]::$View)
    try {
        $key = $base.OpenSubKey($SubKey)
        if ($null -eq $key) { return $null }
        try {
            $values = [ordered]@{}
            foreach ($name in $key.GetValueNames()) {
                $values[$name] = [string]$key.GetValue($name)
            }
            return $values
        }
        finally { $key.Dispose() }
    }
    finally { $base.Dispose() }
}

function Get-RegistrySubKeyNames([string]$Root, [string]$View, [string]$SubKey) {
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::$Root, [Microsoft.Win32.RegistryView]::$View)
    try {
        $key = $base.OpenSubKey($SubKey)
        if ($null -eq $key) { return @() }
        try { return @($key.GetSubKeyNames()) }
        finally { $key.Dispose() }
    }
    finally { $base.Dispose() }
}

function Get-RegistryValue($Values, [string]$Name) {
    if ($null -eq $Values -or -not $Values.Contains($Name)) { return "" }
    return [string]$Values[$Name]
}

# Apps & features rows. `HKLM64` and `HKLM32` are one hive each; a user's own view is labelled
# `UserData` and read from both of its redirections, de-duplicated by key because a 32-bit installer
# writes the same row under `WOW6432Node`.
function Get-ProductRows {
    $rows = New-Object System.Collections.ArrayList
    $seen = @{}

    foreach ($view in @(@{ Hive = "HKLM64"; Root = "LocalMachine"; View = "Registry64" },
                        @{ Hive = "HKLM32"; Root = "LocalMachine"; View = "Registry32" },
                        @{ Hive = "UserData"; Root = "CurrentUser"; View = "Registry64" },
                        @{ Hive = "UserData"; Root = "CurrentUser"; View = "Registry32" })) {

        foreach ($key in (Get-RegistrySubKeyNames $view.Root $view.View $script:UninstallRegistry)) {
            $identity = "$($view.Hive)\$key".ToLowerInvariant()
            if ($seen.ContainsKey($identity)) { continue }
            $seen[$identity] = $true

            $values = Get-RegistryValueMap $view.Root $view.View "$($script:UninstallRegistry)\$key"
            if ($null -eq $values) { continue }

            $displayName = Get-RegistryValue $values "DisplayName"
            if (-not $displayName) { continue }

            [void]$rows.Add([ordered]@{
                    hive                 = $view.Hive
                    key                  = $key
                    displayName          = $displayName
                    displayVersion       = Get-RegistryValue $values "DisplayVersion"
                    displayIcon          = Get-RegistryValue $values "DisplayIcon"
                    installLocation      = Get-RegistryValue $values "InstallLocation"
                    estimatedSize        = Get-RegistryValue $values "EstimatedSize"
                    quietUninstallString = Get-RegistryValue $values "QuietUninstallString"
                    uninstallString      = Get-RegistryValue $values "UninstallString"
                    bundleCachePath      = Get-RegistryValue $values "BundleCachePath"
                    bundleProviderKey    = Get-RegistryValue $values "BundleProviderKey"
                    systemComponent      = Get-RegistryValue $values "SystemComponent"
                    installDate          = Get-RegistryValue $values "InstallDate"
                })
        }
    }

    return @($rows | Sort-Object -Property @{ Expression = { $_.hive } }, @{ Expression = { $_.key } })
}

# `Installer\Folders` holds every folder Windows Installer has ever created — 52,428 values on one
# machine — so the part is filtered: the roots the run declared, everything below them, and the
# product's own Start Menu folder. Each value keeps the trailing backslash as it is written.
function Get-FolderRows([string[]]$Roots, [string]$StartMenuFolder) {
    $values = Get-RegistryValueMap "LocalMachine" "Registry64" $script:InstallFolderRegistry
    if ($null -eq $values) { return @() }

    $trimmed = @($Roots | Where-Object { $_ } | ForEach-Object { $_.TrimEnd("\") })
    $menu = if ($StartMenuFolder) { $StartMenuFolder.TrimEnd("\") } else { "" }

    $rows = New-Object System.Collections.ArrayList
    foreach ($path in $values.Keys) {
        $probe = $path.TrimEnd("\")
        if ($probe.IndexOf([char]0) -ge 0) { continue }
        $keep = ($menu -and $probe -ieq $menu)
        if (-not $keep) {
            foreach ($root in $trimmed) {
                if ($probe -ieq $root -or $probe.StartsWith("$root\", [System.StringComparison]::OrdinalIgnoreCase)) {
                    $keep = $true
                    break
                }
            }
        }
        if (-not $keep) { continue }

        [void]$rows.Add([ordered]@{
                path   = $path
                exists = (Test-FolderExists $probe)
            })
    }

    return @($rows | Sort-Object -Property @{ Expression = { $_.path } })
}

function Get-PayloadRows([string[]]$Roots) {
    $rows = New-Object System.Collections.ArrayList
    $seen = @{}

    foreach ($root in $Roots) {
        if (-not $root) { continue }
        $probe = $root.TrimEnd("\")
        if ($probe.IndexOf([char]0) -ge 0) { continue }
        $identity = $probe.ToLowerInvariant()
        if ($seen.ContainsKey($identity)) { continue }
        $seen[$identity] = $true

        $exists = Test-FolderExists $probe
        $count = 0
        $bytes = [long]0
        $newest = ""
        if ($exists) {
            $files = @(Get-ChildItem -LiteralPath $probe -Recurse -File -ErrorAction SilentlyContinue)
            $count = $files.Count
            foreach ($file in $files) { $bytes += $file.Length }
            if ($files.Count -gt 0) {
                $newest = ($files | Sort-Object -Property LastWriteTimeUtc -Descending | Select-Object -First 1).LastWriteTimeUtc.ToString("o")
            }
        }

        [void]$rows.Add([ordered]@{
                root       = $probe
                exists     = $exists
                fileCount  = $count
                totalBytes = $bytes
                newestFile = $newest
            })
    }

    return @($rows | Sort-Object -Property @{ Expression = { $_.root } })
}

function Get-CacheRows {
    $root = Join-Path $env:ProgramData "Package Cache"
    if (-not (Test-Path -LiteralPath $root -PathType Container)) { return @() }

    $rows = New-Object System.Collections.ArrayList
    foreach ($item in (Get-ChildItem -LiteralPath $root -ErrorAction SilentlyContinue)) {
        $bytes = [long]0
        if ($item.PSIsContainer) {
            foreach ($file in (Get-ChildItem -LiteralPath $item.FullName -Recurse -File -ErrorAction SilentlyContinue)) {
                $bytes += $file.Length
            }
        }
        else {
            $bytes = $item.Length
        }

        [void]$rows.Add([ordered]@{ name = $item.Name; bytes = $bytes })
    }

    return @($rows | Sort-Object -Property @{ Expression = { $_.name } })
}

# The cached package behind each registration: `Installer\UserData\<SID>\Products\<key>\InstallProperties`
# carries `LocalPackage`, and a package that outlives its product is visible here.
function Get-InstallerCacheRows {
    $rows = New-Object System.Collections.ArrayList

    foreach ($sid in (Get-RegistrySubKeyNames "LocalMachine" "Registry64" $script:InstallerProductsRegistry)) {
        $productsKey = "$($script:InstallerProductsRegistry)\$sid\Products"
        foreach ($packed in (Get-RegistrySubKeyNames "LocalMachine" "Registry64" $productsKey)) {
            $values = Get-RegistryValueMap "LocalMachine" "Registry64" "$productsKey\$packed\InstallProperties"
            if ($null -eq $values) { continue }

            $name = Get-RegistryValue $values "DisplayName"
            if ($name -notlike "$($script:ProductNamePrefix)*") { continue }

            $localPackage = Get-RegistryValue $values "LocalPackage"
            $exists = (Test-FileExists $localPackage)
            $bytes = 0
            if ($exists) { $bytes = (Get-Item -LiteralPath $localPackage).Length }

            [void]$rows.Add([ordered]@{
                    name           = $name
                    productKey     = $packed
                    localPackage   = $localPackage
                    exists         = [bool]$exists
                    bytes          = $bytes
                })
        }
    }

    return @($rows | Sort-Object -Property @{ Expression = { $_.name } }, @{ Expression = { $_.productKey } })
}

# A shortcut's target is resolved the way the shell resolves it; a `.lnk` that cannot be read is
# still a row, with an empty target.
function Get-ShortcutRows([string]$StartMenuFolder) {
    $rows = New-Object System.Collections.ArrayList
    $wsh = $null
    try {
        $wsh = New-Object -ComObject WScript.Shell
    }
    catch {
        $wsh = $null
    }

    $folders = @()
    if ($StartMenuFolder) { $folders += $StartMenuFolder }
    if ($env:PUBLIC) { $folders += (Join-Path $env:PUBLIC "Desktop") }

    foreach ($folder in $folders) {
        if (-not (Test-FolderExists $folder)) { continue }
        foreach ($link in (Get-ChildItem -LiteralPath $folder -Filter "$($script:ProductNamePrefix)*.lnk" -File -ErrorAction SilentlyContinue)) {
            $target = ""
            if ($null -ne $wsh) {
                try { $target = [string]$wsh.CreateShortcut($link.FullName).TargetPath }
                catch { $target = "" }
            }
            [void]$rows.Add([ordered]@{ path = $link.FullName; target = $target })
        }
    }

    if ($null -ne $wsh) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($wsh) }

    return @($rows | Sort-Object -Property @{ Expression = { $_.path } })
}

function Get-MarkerRows {
    $values = Get-RegistryValueMap "LocalMachine" "Registry64" "SOFTWARE\DbClone"
    if ($null -eq $values) { return @() }

    $rows = New-Object System.Collections.ArrayList
    foreach ($name in $values.Keys) {
        [void]$rows.Add([ordered]@{ name = $name; value = $values[$name] })
    }
    return @($rows | Sort-Object -Property @{ Expression = { $_.name } })
}

# The bootstrapper appends one line per event to `%TEMP%\dbclone-relaunch.log`; a run without
# `/relaunch` writes no `relaunch:` line at all, leaving the fields empty. `lineCount` and `recordLine`
# exist for the reason the retire part carries a count: the file is append-only and outlives the product,
# so a run may only trust the record itself being appended after the reading it took before the install
# (`W44`) -- a bigger file proves only that something was written. `exe` is the executable the launch
# started, which is how a sweep recognises the process after an update moved the application.
function Get-RelaunchPart {
    $path = Join-Path $env:TEMP "dbclone-relaunch.log"
    $present = Test-Path -LiteralPath $path -PathType Leaf
    $folder = ""
    $exe = ""
    $exists = ""
    $lines = @()
    $recordLine = 0

    if ($present) {
        $lines = @(Get-Content -LiteralPath $path -ErrorAction SilentlyContinue)
        for ($index = $lines.Count; $index -ge 1; $index--) {
            if ([string]$lines[$index - 1] -notmatch "^[^\s]+\s+relaunch: ") { continue }
            # The values are logged raw between quotes and a folder may itself carry one (`C:\DbClone'O`),
            # so each field ends at the quote the next field name follows, not at the first quote seen.
            $match = [regex]::Match([string]$lines[$index - 1], "folder='(?<folder>.*?)'\s+exe='(?<exe>.*?)'\s+exists=(?<exists>\w+)")
            if (-not $match.Success) { continue }
            $folder = $match.Groups["folder"].Value
            $exe = $match.Groups["exe"].Value
            $exists = $match.Groups["exists"].Value
            $recordLine = $index
            break
        }
    }

    return [ordered]@{ present = $present; folder = $folder; exe = $exe; exists = $exists; lineCount = $lines.Count; recordLine = $recordLine }
}

# The helper appends `started for <name>`, the mutex wait's result and `bundle: <command>`, then
# closes with `bundle: done` — or `error: <message>` when a step failed. A view's read failure is
# recoverable (`error: Registry64: ...` and the helper goes on to the other view), so it is never a
# verdict by itself. A machine without a DbClone bundle row gets no log at all, so a missing log is
# `pending`, never a verdict. `lineCount` exists so a run can tell its own closing line from one an
# earlier run left.
function Get-RetirePart {
    $present = Test-Path -LiteralPath $script:LegacyRetireLog -PathType Leaf
    $lines = @()
    if ($present) {
        $lines = @(Get-Content -LiteralPath $script:LegacyRetireLog -ErrorAction SilentlyContinue)
    }

    $last = ""
    if ($lines.Count -gt 0) { $last = [string]$lines[$lines.Count - 1] }

    $state = "pending"
    if ($last -match "^bundle: done") { $state = "done" }
    elseif ($last -match "^bundle: none") { $state = "none" }
    elseif ($last -match "^error: " -and $last -notmatch "^error: Registry(?:32|64): ") { $state = "failed" }

    return [ordered]@{
        present   = $present
        lineCount = $lines.Count
        lastLine  = $last
        state     = $state
    }
}

function Get-MachineState([string[]]$DeclaredRoot = @(), [string]$StartMenuFolder = "") {
    # Every collection is an array here, empty or not: a one-row result unrolls to the row itself, and
    # then a count reads its keys and a `foreach` walks its entries instead of the one row.
    $products = @(Get-ProductRows)
    $markers = @(Get-MarkerRows)

    # Two root sets, because the two parts answer different questions. `folders[]` is the key the
    # case is about, so it is rooted at the roots the case declares (D2) — nothing else. `payload[]`
    # is where the product is on disk, so it takes every root the run can see: the roots the case
    # declares, the product's own registrations, and the `InstallPath` marker. Registrations of
    # other products stay in `products[]` but are not payload roots: scanning an unrelated install
    # location adds minutes and a count nothing asserts.
    $payloadRoots = New-Object System.Collections.ArrayList
    foreach ($root in $DeclaredRoot) { if ($root) { [void]$payloadRoots.Add($root) } }
    foreach ($product in $products) {
        if ($product.installLocation -and $product.displayName -like "$($script:ProductNamePrefix)*") {
            [void]$payloadRoots.Add($product.installLocation)
        }
    }
    foreach ($marker in $markers) {
        if ($marker.name -ieq "InstallPath" -and $marker.value) { [void]$payloadRoots.Add($marker.value) }
    }

    return [ordered]@{
        products       = @($products)
        folders        = @(Get-FolderRows -Roots $DeclaredRoot -StartMenuFolder $StartMenuFolder)
        payload        = @(Get-PayloadRows -Roots $payloadRoots.ToArray())
        cache          = @(Get-CacheRows)
        installerCache = @(Get-InstallerCacheRows)
        shortcuts      = @(Get-ShortcutRows -StartMenuFolder $StartMenuFolder)
        markers        = @($markers)
        relaunch       = Get-RelaunchPart
        retire         = Get-RetirePart
    }
}

# --- the one shape --------------------------------------------------------------------------------

function New-InstallerState {
    param(
        [string]$MsiPath = "",
        [string]$BundlePath = "",
        [string[]]$DeclaredRoot = @(),
        [string]$StartMenuFolder = ""
    )

    $packages = New-Object System.Collections.ArrayList
    if ($MsiPath) { [void]$packages.Add((Get-PackageState -MsiPath $MsiPath)) }
    if ($BundlePath) { [void]$packages.Add((Get-BundleState -BundlePath $BundlePath)) }

    $machine = Get-MachineState -DeclaredRoot $DeclaredRoot -StartMenuFolder $StartMenuFolder

    $state = [ordered]@{ packages = @($packages) }
    foreach ($name in $machine.Keys) { $state[$name] = $machine[$name] }
    return $state
}

# The fields excluded from pass/fail by name (plan `D2`): they change between two identical installs
# and would make the diff noisy.
function Select-StableState($State) {
    $stable = [ordered]@{}

    $stable.packages = @($State.packages | ForEach-Object { $_ })

    $stable.products = @($State.products | ForEach-Object {
            $row = [ordered]@{}
            foreach ($name in $_.Keys) {
                if ($name -in @("estimatedSize", "installDate")) { continue }
                $row[$name] = $_[$name]
            }
            $row
        })

    $stable.folders = @($State.folders | ForEach-Object { $_ })

    $stable.payload = @($State.payload | ForEach-Object {
            $row = [ordered]@{}
            foreach ($name in $_.Keys) {
                if ($name -eq "newestFile") { continue }
                $row[$name] = $_[$name]
            }
            $row
        })

    foreach ($name in @("cache", "installerCache", "shortcuts", "markers", "relaunch", "retire")) {
        $stable[$name] = $State[$name]
    }

    return $stable
}

# --- invoked as a script: write what the reader sees ----------------------------------------------

if ($MyInvocation.InvocationName -ne ".") {
    $state = New-InstallerState -MsiPath $MsiPath -BundlePath $BundlePath -DeclaredRoot $DeclaredRoot -StartMenuFolder $StartMenuFolder
    if ($Stable) { $state = Select-StableState $state }

    $json = $state | ConvertTo-Json -Depth 12
    if ($OutFile) {
        $full = Get-InputPath $OutFile
        $parent = [System.IO.Path]::GetDirectoryName($full)
        if ($parent -and -not (Test-Path -LiteralPath $parent -PathType Container)) {
            New-Item -ItemType Directory -Path $parent -Force | Out-Null
        }
        Set-Content -LiteralPath $full -Value $json -Encoding utf8
        Write-Host "State written to $full" -ForegroundColor Green
    }
    else {
        Write-Output $json
    }
}
