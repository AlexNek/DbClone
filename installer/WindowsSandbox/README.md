# Windows Sandbox runner — install matrix (feature 17)

The local path of the install matrix. It installs the package on a machine nobody minds losing, reads
what the install left, and writes one JSON per case where the host can read it. There is no build-server
runner: this folder and an operator-supplied machine are the whole path.

## Host requirement

- **Windows 11 Pro, Enterprise or Education** (or Windows 10 Pro/Enterprise 1903+), virtualization
  enabled, with the **Windows Sandbox** optional feature on.
- **This machine is Windows 11 Home**, where Windows Sandbox does not exist. Here only the read-only
  layers run — `installer\Read-InstallerState.ps1`, `installer\Test-InstallerDeclarations.ps1` and
  `installer\Test-InstallerParity.ps1` — and `Test-InstallerState.ps1` answers with `D4`'s guard
  refusing the machine. Nothing installs here.
- An **operator-supplied disposable machine** is equally valid: run `Test-InstallerState.ps1` directly
  on it (with a writable clone) instead of opening the `.wsb`.

## Never on a machine that carries DbClone state

`D4`'s guard checks both registry views for a `DbClone` Apps & features entry, the bundle provider key
`0A456B98-…`, the `HKLM\SOFTWARE\DbClone` `InstallPath` marker, the `Package Cache` row, and
`Program Files\DbClone` **on every fixed drive**, and refuses every case until the machine is clean.
The wrapper has no switch that bypasses it: `-Force` exists only for a machine whose state the operator
has already accounted for, and never for a host used for anything else.

## Use

1. On the host, build the pair: `.\build-installer-wix.ps1`. `artifacts\` then holds
   `DbClone-<version>.msi` and `DbClone-Setup-<version>.exe`.
2. Put the released pairs the transition cases seed from into `artifacts\previous`, by their file
   names — `DbClone-1.5.2.msi`, `DbClone-Setup-1.5.2.exe`, `DbClone-1.0.0.msi` (`D6`). A case whose
   seed is missing prints `SKIP`, the case's name and the path it looked for, and the run continues.
3. Edit the two `<HostFolder>` paths in `installer-state.wsb`: one to the clone (mounted read-only at
   `C:\DbClone`), one to an **empty** results folder (mounted writable at `C:\results`).
4. Optionally write the case into `case.txt` in that results folder — one line of names, e.g.
   `previous MSI upgraded by the built MSI`. With no file, the clean install and its uninstall run, which
   is the pair the uninstall requires (`D5`).
5. Open `installer-state.wsb`. No step inside the sandbox is needed: the `LogonCommand` runs
   `Run-Case.ps1`, which resolves the built pair, records `run.log` and one JSON per case into the results
   folder, and ends.

## What runs here

Nine cases, each named by what it checks. `Test-InstallerState.ps1 -List` prints the same names:

| Case | What it does |
|---|---|
| clean MSI install, then read it | installs the built MSI into the product's own folder and reads what it left |
| clean bundle install, then read it | the same for the built setup (the bundle) |
| previous MSI upgraded by the built MSI | installs a released MSI first, then the built MSI over it |
| bundle-seeded machine, then the built MSI | a released setup first, then the built MSI over it |
| the same MSI installed twice | the second install must not leave a second product |
| uninstall after a clean install leaves nothing | uninstalls the clean install and reads the machine again |
| custom install folder | installs into a folder you name |
| an update keeps the custom folder | updates a custom-folder install and checks the folder survived |
| the downgrade control (its failure is the result) | an older package over a newer one must be refused |

Four of them need a folder **you** name — there is no default, because a default would describe one
machine's volumes:

```powershell
.\Test-InstallerState.ps1 -Case "previous MSI upgraded by the built MSI" -BuiltMsi <msi> -SeedFolder C:\DbClonePrev -Report
.\Test-InstallerState.ps1 -Case "custom install folder" -BuiltMsi <msi> -CustomFolder C:\DbCloneTest -Enforce
.\Test-InstallerState.ps1 -Case "an update keeps the custom folder" -BuiltMsi <msi> -BuiltSetup <exe> -TransitionFolder C:\DbCloneTest -Report
.\Test-InstallerState.ps1 -Case "the downgrade control (its failure is the result)" -BuiltMsi <msi> -TransitionFolder C:\DbCloneTest -Report
```

A name may be shortened to a piece that still names one case (`-Case downgrade`); a piece that names two
is refused, and both names are printed. Any writable volume works; what matters is that the folder is not
the product's own default (`C:\Program Files\DbClone`). A case whose folder was not given fails as
`folder` and installs nothing. The sandbox has no folder of its own to offer, so the wrapper refuses those
four; run them on a host.

The plan's table calls the same cases `M1`–`M9`, and that table cannot be renamed: the references survive
in the record's file name (`M7.json`), its `case` field and the baseline's file name, which is where a run
is matched back to the plan. Nothing a person types or reads uses them — every record also carries the
name as `name`.

Modes are the runner's, not the wrapper's: `Run-Case.ps1` passes `-Enforce`, and each case runs in the
mode its row registers — `report` today for all nine, because a baseline is written from a passing run and
the bundle-seeded transition and the downgrade control wait on changes outside this folder (`D8`, `D9`).

## Writing baselines

A baseline (`installer\tests\<reference>.expected.json` — `M7.expected.json`) is written with
`-WriteBaseline` from a passing run, on a clone the run can write. The `.wsb` maps the repository
read-only, so baselines are written on an operator-supplied machine or by the maintainer from a recorded
run — never by the sandbox itself.
