# Windows Sandbox runner — install matrix (feature 17)

The local path of the install matrix. It installs the package on a machine nobody minds losing, reads
what the install left, and writes one JSON per case where the host can read it. The CI `state` job
(`.github/workflows/ci.yml`) is the automated runner; this folder is for the operator's own host.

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
   seed is missing prints `SKIP <case> — no previous package <path>` and the run continues.
3. Edit the two `<HostFolder>` paths in `installer-state.wsb`: one to the clone (mounted read-only at
   `C:\DbClone`), one to an **empty** results folder (mounted writable at `C:\results`).
4. Optionally write the case into `case.txt` in that results folder — one line, `M4` or `M1,M6`. With no
   file, `M1,M6` runs, which is the pair `M6` requires (`D5`).
5. Open `installer-state.wsb`. No step inside the sandbox is needed: the `LogonCommand` runs
   `Run-Case.ps1`, which resolves the built pair, records `run.log` and `<case>.json` per case into the
   results folder, and ends.

## What runs here

`M1`–`M6`. `M7`, `M8` and `M9` write to a second drive (`D:\Test`, `D:\DbCloneTest`), which a Windows
Sandbox does not have, so they are CI-only and the wrapper refuses them by name.

Modes are the runner's, not the wrapper's: `Run-Case.ps1` passes `-Enforce`, and each case runs in the
mode its row in `Test-InstallerState.ps1` registers — `report` today for all nine, because a baseline
is written from a passing run and `M4`/`M8`/`M9` wait on changes outside this folder (`D8`, `D9`).

## Writing baselines

A baseline (`installer\tests\<case>.expected.json`) is written with `-WriteBaseline` from a passing run,
on a clone the run can write. The `.wsb` maps the repository read-only, so baselines are written on an
operator-supplied machine or by the maintainer from a recorded run — never by the sandbox itself.
