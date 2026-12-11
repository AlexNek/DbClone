# Test-InstallerParity.ps1 — whatever the bundle provides for its own entry, the MSI provides for itself
#
# The lasting lesson of bugs 04 and 05: the two artifacts ship from one definition, but the bundle and the
# MSI each answer for the product's Apps & features entry. This script reads `Bundle.wxs` and a built MSI's
# tables and checks a table of pairs kept below (feature 17, plan `D7`).
#
#   .\Test-InstallerParity.ps1 -MsiPath .\DbClone.Installer.Msi\bin\Release\DbClone.msi
#   .\Test-InstallerParity.ps1 -MsiPath <file> -BundlePath <Bundle.wxs>
#
# Both checks are engine-neutral: no adapter project, dialect name or assembly name is written here.
# Exit 0 when every pair holds; exit 1 naming the pairs that do not.

param(
    [Parameter(Mandatory = $true)]
    [string]$MsiPath,
    [string]$BundlePath = ""
)

$ErrorActionPreference = "Stop"

. "$PSScriptRoot\MsiTables.ps1"

if (-not $BundlePath) { $BundlePath = Join-Path $PSScriptRoot "DbClone.Installer.Bundle\Bundle.wxs" }

function Write-Pass([string]$message) {
    Write-Host "OK      $message" -ForegroundColor Green
}

function Write-Fail([string]$message) {
    Write-Host "FAILED  $message" -ForegroundColor Red
}

# The table of pairs this script keeps. `Bundle` names the declaration in Bundle.wxs it is about; a row
# that is about an `MsiProperty` also carries its name, which is what makes an unclassified property
# visible below instead of being ignored. Every row that supplies a value the product must honour on
# every install-shaped action is `Unconditional`: bug 06's pair existed and was conditional, true in
# exactly the upgrade it exists for, so the compiled default reached the MSI and moved the product.
$script:ParityPairs = @(
    [ordered]@{
        Pair          = "icon"
        Bundle        = "IconSourceFile"
        Unconditional = $false
        Expectation   = "ARPPRODUCTICON names an Icon row"
    },
    [ordered]@{
        Pair          = "install folder"
        Bundle        = "MsiProperty INSTALLFOLDER"
        MsiProperty   = "INSTALLFOLDER"
        Unconditional = $true
        Expectation   = "value-less (no Property row), Secure (reported in SecureCustomProperties), supplied as [InstallFolder] with no Condition"
    },
    [ordered]@{
        Pair          = "recorded install path"
        Bundle        = "RegistrySearch RecordedInstallPath"
        Unconditional = $false
        Expectation   = "the same INSTALLFOLDER pair: Root=HKLM, Key=Software\DbClone, Value=InstallPath, Variable=InstallFolder, no After, no Bitness (or default), no Condition, Result=value"
    },
    [ordered]@{
        Pair          = "desktop shortcut"
        Bundle        = "MsiProperty INSTALLDESKTOPSHORTCUT"
        MsiProperty   = "INSTALLDESKTOPSHORTCUT"
        Unconditional = $true
        Expectation   = "supplies [InstallDesktopShortcut] with no Condition; the package carries a Property row with its default 0"
    },
    [ordered]@{
        Pair          = "bundle install guard"
        Bundle        = "MsiProperty DBCLONEBUNDLEINSTALL"
        MsiProperty   = "DBCLONEBUNDLEINSTALL"
        Unconditional = $true
        Expectation   = "value-less (no Property row), Secure (reported in SecureCustomProperties), supplied as 1 with no Condition"
    }
)

$script:WixNamespace = "http://wixtoolset.org/schemas/v4/wxs"
$script:UtilNamespace = "http://wixtoolset.org/schemas/v4/wxs/util"

# What the bundle declares. Read as XML, not as text: a `MsiProperty` is a declaration with attributes,
# and a pair the bundle stopped supplying is as much a change as a new one.
function Read-BundleDeclaration([string]$Path) {
    $full = Get-InputPath $Path
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "bundle source '$full' does not exist"
    }

    $xml = New-Object System.Xml.XmlDocument
    $xml.Load($full)

    $ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
    $ns.AddNamespace("wix", $script:WixNamespace)
    $ns.AddNamespace("util", $script:UtilNamespace)

    $bundle = $xml.SelectSingleNode("/wix:Wix/wix:Bundle", $ns)
    if ($null -eq $bundle) { throw "bundle source '$full' carries no Bundle element" }

    # Only this product's package: an MsiProperty under another MsiPackage is another artifact's input.
    $msiPackage = $bundle.SelectSingleNode(".//wix:MsiPackage[@Id='DbCloneMsi']", $ns)
    if ($null -eq $msiPackage) { throw "bundle source '$full' carries no MsiPackage Id=`"DbCloneMsi`"" }

    $properties = New-Object System.Collections.ArrayList
    foreach ($node in $msiPackage.SelectNodes(".//wix:MsiProperty", $ns)) {
        [void]$properties.Add([ordered]@{
                Name      = [string]$node.GetAttribute("Name")
                Value     = [string]$node.GetAttribute("Value")
                Condition = [string]$node.GetAttribute("Condition")
            })
    }

    $recordedPath = $null
    foreach ($node in $bundle.SelectNodes(".//util:RegistrySearch", $ns)) {
        if ([string]$node.GetAttribute("Id") -ne "RecordedInstallPath") { continue }
        $recordedPath = [ordered]@{
            Root      = [string]$node.GetAttribute("Root")
            Key       = [string]$node.GetAttribute("Key")
            Value     = [string]$node.GetAttribute("Value")
            Variable  = [string]$node.GetAttribute("Variable")
            After     = [string]$node.GetAttribute("After")
            Bitness   = [string]$node.GetAttribute("Bitness")
            Condition = [string]$node.GetAttribute("Condition")
            Result    = [string]$node.GetAttribute("Result")
        }
    }

    return [ordered]@{
        IconSourceFile    = [string]$bundle.GetAttribute("IconSourceFile")
        Properties        = @($properties)
        RecordedInstallPath = $recordedPath
    }
}

# What the package declares. WiX writes no `Property` row for a value-less property, so `INSTALLFOLDER`
# and `DBCLONEBUNDLEINSTALL` reach the tables only as names inside `SecureCustomProperties`.
function Read-PackageDeclaration([string]$Path) {
    $full = Get-InputPath $Path
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        throw "MSI '$full' does not exist"
    }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $null
    try {
        $database = $installer.OpenDatabase($full, 0)

        $properties = @{}
        foreach ($row in @(Read-MsiRows $database "SELECT Property, Value FROM Property")) {
            $properties[$row[0]] = $row[1]
        }

        $icons = @()
        foreach ($row in @(Read-MsiRows $database "SELECT Name FROM Icon")) { $icons += [string]$row[0] }

        $secure = @()
        if ($properties.ContainsKey("SecureCustomProperties")) {
            $secure = @($properties["SecureCustomProperties"] -split ";" | Where-Object { $_ })
        }

        return [ordered]@{
            Properties             = $properties
            Icons                  = $icons
            SecureCustomProperties = $secure
        }
    }
    finally {
        if ($null -ne $database) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($database) }
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
    }
}

function Test-Parity([string]$MsiPath, [string]$BundlePath) {
    $bundle = Read-BundleDeclaration $BundlePath
    $package = Read-PackageDeclaration $MsiPath
    $failures = New-Object System.Collections.ArrayList
    $checks = 0

    $bundleProperties = @($bundle.Properties | ForEach-Object { $_.Name })

    foreach ($pair in $script:ParityPairs) {
        $checks++

        switch ($pair.Pair) {

            "icon" {
                # The bundle draws its own wizard icon; the MSI draws the Apps & features icon. Both
                # must exist, and the package's must be reachable from the ARP property.
                if (-not $bundle.IconSourceFile) {
                    Write-Fail "parity/icon: the bundle declares no IconSourceFile"
                    [void]$failures.Add("parity/icon")
                    continue
                }

                if (-not $package.Properties.ContainsKey("ARPPRODUCTICON")) {
                    Write-Fail "parity/icon: ARPPRODUCTICON is absent, so the package names no Apps & features icon even though the bundle draws '$($bundle.IconSourceFile)'"
                    [void]$failures.Add("parity/icon")
                    continue
                }

                $iconId = [string]$package.Properties["ARPPRODUCTICON"]
                if (@($package.Icons | Where-Object { $_ -ieq $iconId }).Count -eq 0) {
                    Write-Fail "parity/icon: ARPPRODUCTICON names '$iconId', which is no row of the Icon table ($($package.Icons.Count) row(s))"
                    [void]$failures.Add("parity/icon")
                    continue
                }

                Write-Pass "parity/icon: bundle IconSourceFile '$($bundle.IconSourceFile)', package ARPPRODUCTICON -> Icon row '$iconId'"
            }

            "install folder" {
                # Bug 06's shape: the pair existed and was conditional. Three parts, and the third is
                # the one that would have failed on 7cddcd2's predecessor.
                $declaration = @($bundle.Properties | Where-Object { $_.Name -eq "INSTALLFOLDER" })
                if ($declaration.Count -eq 0) {
                    Write-Fail "parity/install folder: the bundle supplies no MsiProperty INSTALLFOLDER"
                    [void]$failures.Add("parity/install folder")
                    continue
                }

                $problems = New-Object System.Collections.ArrayList
                if ($package.Properties.ContainsKey("INSTALLFOLDER")) {
                    [void]$problems.Add("the package carries a Property row with the compiled value '$($package.Properties['INSTALLFOLDER'])', so the run's choice is not an input")
                }
                if (@($package.SecureCustomProperties | Where-Object { $_ -ieq "INSTALLFOLDER" }).Count -eq 0) {
                    [void]$problems.Add("INSTALLFOLDER is not a name in SecureCustomProperties, so a managed install would drop the run's choice")
                }
                foreach ($entry in $declaration) {
                    if ($entry.Value -ne "[InstallFolder]") {
                        [void]$problems.Add("the bundle supplies it with Value '$($entry.Value)', not [InstallFolder], so a fixed value overwrites the folder the machine recorded")
                    }
                    if ($entry.Condition) {
                        [void]$problems.Add("the bundle supplies it under Condition '$($entry.Condition)', so a compiled default reaches the MSI in every other action")
                    }
                }

                if ($problems.Count -gt 0) {
                    Write-Fail "parity/install folder: $($problems -join '; ')"
                    [void]$failures.Add("parity/install folder")
                    continue
                }

                Write-Pass "parity/install folder: bundle supplies MsiProperty INSTALLFOLDER unconditionally; package declares it value-less and secure"
            }

            "recorded install path" {
                $search = $bundle.RecordedInstallPath
                if ($null -eq $search) {
                    Write-Fail "parity/recorded install path: the bundle carries no util:RegistrySearch Id=`"RecordedInstallPath`", so an update derives the folder instead of reading it"
                    [void]$failures.Add("parity/recorded install path")
                    continue
                }

                $problems = New-Object System.Collections.ArrayList
                if ($search.Root -ne "HKLM") { [void]$problems.Add("Root is '$($search.Root)', not HKLM") }
                if ($search.Key -ne "Software\DbClone") { [void]$problems.Add("Key is '$($search.Key)', not Software\DbClone") }
                if ($search.Value -ne "InstallPath") { [void]$problems.Add("Value is '$($search.Value)', not InstallPath") }
                if ($search.Variable -ne "InstallFolder") { [void]$problems.Add("Variable is '$($search.Variable)', not InstallFolder") }
                if ($search.After) { [void]$problems.Add("it still carries After='$($search.After)', which orders it against a search that writes another variable") }
                if ($search.Bitness -and $search.Bitness -ne "default") { [void]$problems.Add("it still carries Bitness='$($search.Bitness)', which forces a registry view instead of the one the package wrote") }
                if ($search.Condition) { [void]$problems.Add("it runs under Condition '$($search.Condition)', so on every machine that condition excludes the folder is derived instead of read") }
                if ($search.Result -and $search.Result -ne "value") { [void]$problems.Add("its Result is '$($search.Result)', not value, so it does not read the recorded path into InstallFolder") }

                if ($problems.Count -gt 0) {
                    Write-Fail "parity/recorded install path: $($problems -join '; ')"
                    [void]$failures.Add("parity/recorded install path")
                    continue
                }

                Write-Pass "parity/recorded install path: RecordedInstallPath reads HKLM\Software\DbClone InstallPath into InstallFolder for INSTALLFOLDER"
            }

            "desktop shortcut" {
                $declaration = @($bundle.Properties | Where-Object { $_.Name -eq "INSTALLDESKTOPSHORTCUT" })
                if ($declaration.Count -eq 0) {
                    Write-Fail "parity/desktop shortcut: the bundle supplies no MsiProperty INSTALLDESKTOPSHORTCUT"
                    [void]$failures.Add("parity/desktop shortcut")
                    continue
                }

                if (-not $package.Properties.ContainsKey("INSTALLDESKTOPSHORTCUT")) {
                    Write-Fail "parity/desktop shortcut: the package carries no Property row INSTALLDESKTOPSHORTCUT, so the component that reads it has no default"
                    [void]$failures.Add("parity/desktop shortcut")
                    continue
                }

                $problems = New-Object System.Collections.ArrayList
                $default = [string]$package.Properties["INSTALLDESKTOPSHORTCUT"]
                if ($default -ne "0") {
                    [void]$problems.Add("the package's Property row is '$default', not the default 0 the bundle supplies on a machine without the checkbox")
                }
                foreach ($entry in $declaration) {
                    if ($entry.Value -ne "[InstallDesktopShortcut]") {
                        [void]$problems.Add("the bundle supplies it with Value '$($entry.Value)', not the run's [InstallDesktopShortcut]")
                    }
                    if ($entry.Condition) {
                        [void]$problems.Add("the bundle supplies it under Condition '$($entry.Condition)', so the package default reaches the MSI in every other action")
                    }
                }

                if ($problems.Count -gt 0) {
                    Write-Fail "parity/desktop shortcut: $($problems -join '; ')"
                    [void]$failures.Add("parity/desktop shortcut")
                    continue
                }

                Write-Pass "parity/desktop shortcut: bundle supplies [InstallDesktopShortcut] unconditionally; package declares Property default '$default'"
            }

            "bundle install guard" {
                $declaration = @($bundle.Properties | Where-Object { $_.Name -eq "DBCLONEBUNDLEINSTALL" })
                if ($declaration.Count -eq 0) {
                    Write-Fail "parity/bundle install guard: the bundle supplies no MsiProperty DBCLONEBUNDLEINSTALL, so the MSI would retire the bundle driving it"
                    [void]$failures.Add("parity/bundle install guard")
                    continue
                }

                $problems = New-Object System.Collections.ArrayList
                if ($package.Properties.ContainsKey("DBCLONEBUNDLEINSTALL")) {
                    [void]$problems.Add("the package carries a Property row with the value '$($package.Properties['DBCLONEBUNDLEINSTALL'])', so a bare install is not distinguishable by absence")
                }
                if (@($package.SecureCustomProperties | Where-Object { $_ -ieq "DBCLONEBUNDLEINSTALL" }).Count -eq 0) {
                    [void]$problems.Add("DBCLONEBUNDLEINSTALL is not a name in SecureCustomProperties, so the guard reaches no execute sequence")
                }
                foreach ($entry in $declaration) {
                    if ($entry.Value -ne "1") {
                        [void]$problems.Add("the bundle supplies it with Value '$($entry.Value)', not 1, so the MSI cannot tell a bundle-driven install by its value")
                    }
                    if ($entry.Condition) {
                        [void]$problems.Add("the bundle supplies it under Condition '$($entry.Condition)'")
                    }
                }

                if ($problems.Count -gt 0) {
                    Write-Fail "parity/bundle install guard: $($problems -join '; ')"
                    [void]$failures.Add("parity/bundle install guard")
                    continue
                }

                Write-Pass "parity/bundle install guard: bundle supplies MsiProperty DBCLONEBUNDLEINSTALL unconditionally; package declares it value-less and secure"
            }
        }
    }

    # A pair the table does not know is reported, not ignored: a property the bundle starts supplying is
    # a value the package must answer for, and silence is how a pair goes missing.
    $classified = @($script:ParityPairs | Where-Object { $_.MsiProperty } | ForEach-Object { $_.MsiProperty })
    foreach ($name in ($bundleProperties | Sort-Object -Unique)) {
        $checks++
        if (@($classified | Where-Object { $_ -ieq $name }).Count -eq 0) {
            Write-Fail "parity/unclassified: the bundle supplies MsiProperty '$name', which no row of this script's pair table classifies"
            [void]$failures.Add("parity/unclassified $name")
        }
        else {
            Write-Pass "parity/classified: MsiProperty '$name' is a row of the pair table"
        }
    }

    if ($failures.Count -gt 0) {
        Write-Host "Installer parity: $($failures.Count) of $checks check(s) failed." -ForegroundColor Red
        return $false
    }

    Write-Host "Installer parity: $checks check(s) passed." -ForegroundColor Green
    return $true
}

if ($MyInvocation.InvocationName -eq ".") { return }

if (Test-Parity -MsiPath $MsiPath -BundlePath $BundlePath) { exit 0 }
exit 1
