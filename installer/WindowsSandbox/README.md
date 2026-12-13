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
   `DbClone-<version>.msi` and `DbClone-Setup-<version>.exe`. The version comes from GitVersion: a
   clone whose tags yield a version **at or below** the seed's `1.5.2` makes all three seed cases print
   `SKIP` (`built <v> is not higher than previous 1.5.2`), and a `1.0.0` build overwrites this record's
   negative fixture (`artifacts\DbClone-1.0.0.msi`). Pass `-Version` explicitly whenever the run has to
   sit above the seeds.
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
   folder, and ends. The window itself is the reset — nothing outlives the sandbox — so
   `Reset-AfterRun.ps1` is the host path's last step (`## A host you supply`), not this one.

## A host you supply — a laptop, no Sandbox

`Test-InstallerState.ps1` wants PowerShell and admin rights and nothing else, so any Windows the
operator can lose is a host: a Windows 11 **Home** laptop reached over remote desktop included. The
`.wsb` is a convenient room, not a requirement, and on such a host **all nine cases run** — the four
that name their own folder take `-CustomFolder`, `-TransitionFolder` and `-SeedFolder`, because there is
no default folder by design.

Carry four things to that host and keep their shape: `installer\` as it is (`Test-InstallerState.ps1`,
`Read-InstallerState.ps1`, `MsiTables.ps1`, `Reset-AfterRun.ps1`), the built pair under `artifacts\`,
the three seeds from `Use` step 2 under `artifacts\previous\`, and nothing else. Records and baselines
are resolved from the script's own folder (`artifacts\installer-state\`, `installer\tests\`), so the
folder may sit at any path; the runs so far used `C:\f17`.

The whole matrix in one elevated command:

```powershell
.\installer\Test-InstallerState.ps1 -Case all `
    -BuiltMsi artifacts\DbClone-<v>.msi -BuiltSetup artifacts\DbClone-Setup-<v>.exe `
    -PreviousDir artifacts\previous `
    -CustomFolder C:\DbCloneTest -TransitionFolder C:\DbCloneTest -SeedFolder C:\DbClonePrev `
    -Report
```

`-Report` records and never fails, which is what the first run must be while no baseline exists. Each
record names its own result: `outcome` is what the case did, `verdict` is `ok`, `mismatch`, `failed`,
`skipped` or `recorded` (a control case, whose matching result *is* the defect), and `checks` is one row
per observation with `expected` beside `actual`. A `failed` or `skipped` case carries its reason in
`reasons`. The run's console text is written to `artifacts\installer-state\run.log` beside the records, so
nothing has to be read from a window that has closed.

The run's **last step** is the reset, and it is not optional: it uninstalls what the records name, clears
what no MSI owns (the retire log, the relaunch log, the files an app started by `/relaunch` wrote) and
answers `D4`'s clean test on exit — `0` clean, `1` names what remains. Either way it writes its verdict to
`artifacts\installer-state\reset.json`: `verdict` `clean` or `residue`, and `left` naming what remains.

```powershell
.\installer\Reset-AfterRun.ps1 -CustomFolder C:\DbCloneTest -TransitionFolder C:\DbCloneTest `
    -SeedFolder C:\DbClonePrev
```

**Copy the folder as bytes.** `Test-InstallerState.ps1` is UTF-8 **with** BOM because its output carries
an em dash; a copy re-saved without the BOM is decoded as ANSI by Windows PowerShell 5.1, the em dash
turns into `â€”`, and the parser reports a missing string delimiter at the end of the file. Zip or
`Copy-Item`, never an editor's save-as. `Reset-AfterRun.ps1` is pure ASCII for the same reason and does
not depend on the BOM.

Making the host a nightly matrix needs no more than the two commands above; both write their result into
`artifacts\installer-state\`, so a copy is all a kit needs. A wrapper that runs both in one elevated session
is what a transfer kit carries beside the scripts — that kit lives in `artifacts\`, which is not tracked, so
the two commands are the instruction and the wrapper is a convenience. A wrapper that keeps its own
transcript passes the runner `-NoTranscript`, so one log has one writer. One scheduled task is then the whole
automation —

```bat
schtasks /Create /TN "DbClone f17 cases" /SC DAILY /ST 03:00 /RL HIGHEST ^
  /TR "powershell -NoProfile -ExecutionPolicy Bypass -File C:\f17\run-all.ps1" /F
```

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
| the downgrade control (its failure is the result) | the custom-folder regression control: a control version higher than the seed's installs over it, and the payload is expected in the default folder |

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

## When `artifacts\` is deleted

`artifacts/` is git-ignored and is expected to go away after a run. Everything in it except one file comes
back; that file is the reason to read this before deleting the folder entire.

| Taken away | Comes back by |
|---|---|
| the built pair | `.\build-installer-wix.ps1 -Version <v>`; the bytes differ, and that is fine — the record keeps the sha256 the run measured |
| `artifacts\previous\` | the two public assets, byte-exact: `v1.5.2/DbClone-1.5.2.msi` (64 971 882 B, `20DB651C…524942F3`, equal to the release's own digest) and `v1.5.2/DbClone-Setup-1.5.2.exe` (118 131 512 B, `985AA94A…4D1FBF23`, the release's `.sha256`), plus the 1.0.0 MSI below |
| `artifacts\installer-state\`, `run.log`, `build-f17-*.log` | nothing — they are the evidence; summarise them into the record before deleting |
| the transfer kit and its `READ-ME.txt` | the sections above are the durable instruction; the kit is `installer\*.ps1` copied as bytes plus the four packages |
| `refactor-build\`, `wt-r18\` | build output of other work, rebuilt by its own build |

**One file does not come back.** `artifacts\DbClone-1.0.0.msi` (64 044 261 B, `CC520099…464FBE4E`) is the
negative fixture `P3` scores the icon rule against — a local build of an earlier tree, **not** the published
`v1.0.0` asset (63 273 138 B, `1043C1FF…E81B3ADA`). Deleting it retires `P3`'s failing half for good. Keep
`artifacts\fixture\` when the rest goes; nothing else in `artifacts\` has that property.

