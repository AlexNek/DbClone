# MsiTables.ps1 — the Windows Installer COM reading both installer scripts share
#
# Functions only, no side effects: `verify-installer-payload.ps1` and `Read-InstallerState.ps1`
# dot-source this file and call `Read-MsiRows`, `Get-LongName` and `Get-InstalledPath` rather than
# each owning a copy. The payload gate's verdict is unchanged — the three functions are the ones it
# carried before they moved here.
#
# A database is opened by the caller (`$installer.OpenDatabase($path, 0)`) and closed by it too;
# nothing here owns a COM object.
#
# `Get-InputPath` is here because every script in this folder takes paths as the operator typed them,
# relative to the folder the operator is standing in, and one copy of that rule serves them all.

# A path argument is relative to the PowerShell location. `[System.IO.Path]::GetFullPath($path)` resolves
# against the *process* working directory instead, and `Set-Location` moves the one without the other: a
# session started in the repository, then `cd installer`, would look for `..\artifacts\x.msi` beside the
# repository. This resolves the way every cmdlet in these scripts already does; a rooted path and an
# empty one come back unchanged, and a path on a drive that does not exist is left for the caller's own
# "does not exist" check rather than throwing here.
function Get-InputPath([string]$Path) {
    if (-not $Path) { return $Path }
    try { return $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path) }
    catch { return $Path }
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

# A directory's `DefaultDir` is `target:source`, each side `short|long`, and a file's `FileName` is
# `short|long` alone. The readable name is the long part of the target side, or the value itself.
function Get-LongName([string]$Value, [switch]$Directory) {
    $name = $Value
    if ($Directory) {
        $colon = $name.IndexOf(':')
        if ($colon -ge 0) { $name = $name.Substring(0, $colon) }
    }
    $bar = $name.LastIndexOf('|')
    if ($bar -ge 0) { return $name.Substring($bar + 1) }
    return $name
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
