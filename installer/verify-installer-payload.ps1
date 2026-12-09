# verify-installer-payload.ps1 — refuse a package that would install with no database engine
#
# One question, two checks:
#   -PublishDir <path>  the publish folder the MSI harvests
#   -MsiPath <path>     a built MSI, read through the Windows Installer COM API
#
# Both checks are engine-neutral: no adapter project, dialect name or assembly name is written here.
# The engine-neutral mark of a published adapter is an assembly with the `.deps.json` a publish writes
# beside it: a `plugins\<dialect>` folder holding such a pair satisfies the first check, and a file
# installed into a directory named `plugins` whose own folder holds such a pair satisfies the second.
# A folder holding dependency assemblies alone is a payload with no engine and fails both. Offline and
# local, non-zero exit on failure — CI reaches it through build-installer-wix.ps1, which
# .github/actions/build-installer already runs.
#
# Usage:
#   .\verify-installer-payload.ps1 -PublishDir ..\..\src\DbClone.UI\bin\publish
#   .\verify-installer-payload.ps1 -MsiPath ..\..\artifacts\DbClone-1.5.1.msi
#   .\verify-installer-payload.ps1 -PublishDir <folder> -MsiPath <file>

param(
    [string]$PublishDir = "",
    [string]$MsiPath = ""
)

$ErrorActionPreference = "Stop"

function Write-Pass([string]$message) {
    Write-Host "OK      $message" -ForegroundColor Green
}

function Write-Fail([string]$message) {
    Write-Host "FAILED  $message" -ForegroundColor Red
}

# A published adapter is an assembly with the `.deps.json` the publish writes beside it. The pair is
# what tells an adapter apart from the dependency assemblies and platform files that share its folder.
function Get-EntryAssembly([System.IO.DirectoryInfo]$Folder) {
    foreach ($assembly in (Get-ChildItem -LiteralPath $Folder.FullName -Filter *.dll -File)) {
        if (Test-Path -LiteralPath (Join-Path $Folder.FullName ($assembly.BaseName + ".deps.json")) -PathType Leaf) {
            return $assembly.Name
        }
    }
    return ""
}

function Test-PublishPayload([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)

    if (-not (Test-Path -LiteralPath $full -PathType Container)) {
        Write-Fail "publish folder '$full' does not exist"
        return $false
    }

    $plugins = Join-Path $full "plugins"
    if (-not (Test-Path -LiteralPath $plugins -PathType Container)) {
        Write-Fail "publish folder '$full' has no 'plugins' folder, so an installed copy would carry no engine"
        return $false
    }

    $carrying = @()
    foreach ($folder in (Get-ChildItem -LiteralPath $plugins -Directory)) {
        $entry = Get-EntryAssembly $folder
        if ($entry) { $carrying += "$($folder.Name)\$entry" }
    }

    if ($carrying.Count -eq 0) {
        Write-Fail "publish folder '$full' holds no 'plugins\<dialect>' folder with a published adapter (an assembly and its '.deps.json' beside it), so an installed copy would carry no engine"
        return $false
    }

    Write-Pass "publish folder '$full' carries the plugin in plugins\: $($carrying -join ', ')"
    return $true
}

function Read-MsiRows($Database, [string]$Sql) {
    $view = $Database.OpenView($Sql)
    $rows = New-Object System.Collections.ArrayList

    try {
        # $null = on every void COM call: Execute and Close otherwise each put a $null into this
        # function's output, once before and once after the rows.
        $null = $view.Execute()
        while ($true) {
            $record = $view.Fetch()
            if ($null -eq $record) { break }

            # $record.StringData(n) binds; the record's FieldCount does not, so it is read through
            # reflection rather than hard-coding the number of columns each query selects.
            $fieldCount = [int]$record.GetType().InvokeMember(
                "FieldCount", [System.Reflection.BindingFlags]::GetProperty, $null, $record, $null)

            $fields = New-Object System.Collections.ArrayList
            for ($i = 1; $i -le $fieldCount; $i++) {
                [void]$fields.Add([string]$record.StringData($i))
            }
            [void]$rows.Add($fields.ToArray())
            [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($record)
        }
    }
    finally {
        $null = $view.Close()
    }

    return $rows.ToArray()
}

# A DefaultDir is `short|long`; the readable name is the part after the bar, or the value itself.
function Get-LongName([string]$DefaultDir) {
    $bar = $DefaultDir.LastIndexOf('|')
    if ($bar -ge 0) { return $DefaultDir.Substring($bar + 1) }
    return $DefaultDir
}

# The directory a component installs into, as a path of DefaultDir long names from the root down.
function Get-InstalledPath([string]$Key, $Directories) {
    $segments = New-Object System.Collections.ArrayList
    $guard = 0

    while ($Key -and $Directories.ContainsKey($Key) -and $guard -lt 64) {
        $entry = $Directories[$Key]
        [void]$segments.Insert(0, $entry.Name)
        $Key = $entry.Parent
        $guard++
    }

    return ($segments -join "\")
}

# An installed path that carries a directory named `plugins` at any depth.
function Test-PluginPath([string]$Path) {
    foreach ($segment in ($Path -split '\\')) {
        if ($segment -ieq "plugins") { return $true }
    }
    return $false
}

function Test-MsiPayload([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)

    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
        Write-Fail "MSI '$full' does not exist"
        return $false
    }

    $installer = New-Object -ComObject WindowsInstaller.Installer
    $database = $null

    try {
        $database = $installer.OpenDatabase($full, 0)

        # A directory's readable name is never its `Directory` key: the WiX harvest generates a key
        # (e.g. `d7C_YGZt0EL9maH0_RkdLV4dpUyU`) and keeps the name in `DefaultDir`, so the location of
        # a file is walked through `Directory_Parent` reading `DefaultDir` at every step.
        $directories = @{}
        foreach ($row in @(Read-MsiRows $database "SELECT Directory, Directory_Parent, DefaultDir FROM Directory")) {
            $directories[$row[0]] = @{ Parent = $row[1]; Name = (Get-LongName $row[2]) }
        }

        $components = @{}
        foreach ($row in @(Read-MsiRows $database "SELECT Component, Directory_ FROM Component")) {
            $components[$row[0]] = $row[1]
        }

        $files = @(Read-MsiRows $database "SELECT File, Component_, FileName FROM File")

        $paths = @{}
        foreach ($key in $directories.Keys) {
            $paths[$key] = Get-InstalledPath $key $directories
        }

        # File names per installed directory: a plugin is a pair inside one directory, so a file
        # somewhere below a `plugins` folder is not enough.
        $namesByDirectory = @{}
        foreach ($file in $files) {
            $directoryKey = $components[$file[1]]
            if (-not $directoryKey) { continue }

            $path = $paths[$directoryKey]
            if (-not $path) { continue }

            if (-not $namesByDirectory.ContainsKey($path)) {
                $namesByDirectory[$path] = New-Object System.Collections.ArrayList
            }
            [void]$namesByDirectory[$path].Add((Get-LongName $file[2]))
        }

        $entry = ""
        foreach ($path in $namesByDirectory.Keys) {
            if (-not (Test-PluginPath $path)) { continue }

            $names = $namesByDirectory[$path]
            foreach ($name in $names) {
                if ($name -notlike "*.dll") { continue }

                $deps = [System.IO.Path]::GetFileNameWithoutExtension($name) + ".deps.json"
                if (@($names | Where-Object { $_ -ieq $deps }).Count -gt 0) {
                    $entry = "$path\$name"
                    break
                }
            }

            if ($entry) { break }
        }

        if (-not $entry) {
            Write-Fail "MSI '$full' installs $($files.Count) file(s) and none of them as a published adapter (an assembly and its '.deps.json' in one directory) under a 'plugins' directory, so the installed product would carry no engine"
            return $false
        }

        Write-Pass "MSI '$full' installs $($files.Count) file(s), among them the plugin '$entry'"
        return $true
    }
    finally {
        if ($null -ne $database) { [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($database) }
        [void][System.Runtime.InteropServices.Marshal]::ReleaseComObject($installer)
    }
}

if (-not $PublishDir -and -not $MsiPath) {
    Write-Host "Usage: verify-installer-payload.ps1 -PublishDir <folder> and/or -MsiPath <file>" -ForegroundColor Yellow
    exit 1
}

$checks = 0
$failed = $false

if ($PublishDir) {
    $checks++
    if (-not (Test-PublishPayload $PublishDir)) { $failed = $true }
}

if ($MsiPath) {
    $checks++
    if (-not (Test-MsiPayload $MsiPath)) { $failed = $true }
}

if ($failed) {
    Write-Host "The package carries no database engine (see the FAILED line above)." -ForegroundColor Red
    exit 1
}

Write-Host "Payload verified: $checks check(s) passed." -ForegroundColor Green
exit 0
