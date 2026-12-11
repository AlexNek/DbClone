# MsiTables.ps1 — the Windows Installer COM reading both installer scripts share
#
# Functions only, no side effects: `verify-installer-payload.ps1` and `Read-InstallerState.ps1`
# dot-source this file and call `Read-MsiRows`, `Get-LongName` and `Get-InstalledPath` rather than
# each owning a copy. The payload gate's verdict is unchanged — the three functions are the ones it
# carried before they moved here.
#
# A database is opened by the caller (`$installer.OpenDatabase($path, 0)`) and closed by it too;
# nothing here owns a COM object.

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
