# build-installer-wix.ps1 — Build DbClone WiX installer
# Requires: .NET SDK 10+ (WiX builds via WixToolset.Sdk — no WiX CLI needed)
#
# Single source of truth: ONE installer definition produces both artifacts
# per platform - the Burn bundle exe (individual users, custom WPF wizard)
# and the MSI (enterprise deployments, SCCM/Intune/GPO). Both are built in
# this one pipeline from the same sources; the MSI is simultaneously the
# bundle's payload. The only legitimate variant dimension is the target
# platform (Runtime), which flows through every build step.
#
# Usage:
#   .\build-installer-wix.ps1                          # win-x64, GitVersion version
#   .\build-installer-wix.ps1 -Version 2.1.0           # explicit version
#   .\build-installer-wix.ps1 -Runtime win-arm64       # different platform
#
# Requires network access once: the WebView2 Evergreen bootstrapper is downloaded
# into artifacts\prerequisites and reused on later runs (see step 1).

param(
    [string]$Version = "",
    [ValidateSet("win-x64", "win-x86", "win-arm64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$Root = $PSScriptRoot

# MSI/bundle InstallerPlatform derived from the runtime (single source of truth)
$MsiPlatform = switch ($Runtime) {
    "win-x64"   { "x64" }
    "win-x86"   { "x86" }
    "win-arm64" { "arm64" }
}

# --- Determine version ---
# GitVersion.Tool is declared in .config/dotnet-tools.json (6.x, matching
# GitVersion.MsBuild), so local builds resolve the same version as CI
# without requiring a global tool install.
$explicitVersion = [bool]$Version
if (-not $Version) {
    try {
        Push-Location $Root
        dotnet tool restore | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed" }
        $gv = dotnet gitversion /output json | ConvertFrom-Json
        if (-not $gv.MajorMinorPatch) { throw "GitVersion returned no version" }
        $Version = $gv.MajorMinorPatch
        Write-Host "GitVersion: $Version" -ForegroundColor Cyan
    }
    catch {
        $Version = "0.0.1"
        Write-Host "GitVersion not available, using fallback: $Version" -ForegroundColor Yellow
    }
    finally {
        Pop-Location
    }
}

Write-Host "`n=== Building DbClone WiX Installer v$Version ($Runtime) ===" -ForegroundColor Green

# A requested version must reach the payload, not only the package's own fields.
# GitVersion.MsBuild sets AssemblyVersion/FileVersion/InformationalVersion from the repository, and a
# task's assignment beats a value the build script passes unless the value is a global property, which
# the task cannot overwrite. Without these, `-Version 1.5.4` produced an MSI whose ProductVersion was
# 1.5.4 and whose installed DbClone.exe reported `1.0.0+Branch.master...` - read by feature 17's first
# live reading of a clean install (M1's `exeVersion`) and by the in-application update check. A run
# without -Version keeps GitVersion's own values, build metadata included.
$publishVersionArguments = @("-p:Version=$Version")
if ($explicitVersion) {
    $publishVersionArguments += @(
        "-p:AssemblyVersion=$Version",
        "-p:FileVersion=$Version",
        "-p:InformationalVersion=$Version"
    )
}

# The default platform keeps the historical artifact name (no suffix) so
# existing links, docs and the autoupdate fallback keep working; other
# platforms are suffixed, e.g. DbClone-Setup-2.0.0-win-arm64.exe.
$ArtifactName = if ($Runtime -eq "win-x64") { "DbClone-Setup-$Version.exe" } else { "DbClone-Setup-$Version-$Runtime.exe" }
$MsiArtifactName = if ($Runtime -eq "win-x64") { "DbClone-$Version.msi" } else { "DbClone-$Version-$Runtime.msi" }

New-Item -ItemType Directory -Path "$Root\artifacts" -Force | Out-Null

# Report the resolved version back to build-installer.bat for its summary
Set-Content -Path "$Root\artifacts\.last-version" -Value $Version

# --- Step 1: Fetch the WebView2 prerequisite ---
# Microsoft's Evergreen bootstrapper is vendored into artifacts\prerequisites and
# bound by the bundle project, so the WiX build itself never reaches the network
# (the same pattern the repo uses for the WiX extensions). The file is reused when
# present: a local rebuild does not download it again.
Write-Host "`n[1/5] Fetching the WebView2 prerequisite..." -ForegroundColor Cyan

$Prerequisites = "$Root\artifacts\prerequisites"
$WebView2Setup = "$Prerequisites\MicrosoftEdgeWebView2Setup.exe"

New-Item -ItemType Directory -Path $Prerequisites -Force | Out-Null

if (Test-Path $WebView2Setup) {
    Write-Host "WebView2 bootstrapper already present, reusing it." -ForegroundColor DarkGray
}
else {
    Write-Host "Downloading the WebView2 Evergreen bootstrapper..." -ForegroundColor Gray
    Invoke-WebRequest -Uri "https://go.microsoft.com/fwlink/p/?LinkId=2124703" -OutFile $WebView2Setup -UseBasicParsing

    if (-not (Test-Path $WebView2Setup)) { throw "WebView2 bootstrapper download failed" }
}

# --- Step 2: Publish the app ---
Write-Host "`n[2/5] Publishing self-contained ($Runtime)..." -ForegroundColor Cyan
dotnet publish "$Root\src\DbClone.UI\DbClone.UI.csproj" `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishDir=bin/publish `
    @publishVersionArguments

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# The publish folder is what the MSI harvests; it must carry the database engine, or the installer
# produces an application that starts with no engine available.
& "$Root\installer\verify-installer-payload.ps1" -PublishDir "$Root\src\DbClone.UI\bin\publish"
if ($LASTEXITCODE -ne 0) { throw "The publish folder carries no database engine; the MSI would install without one" }

# --- Step 3: Build MSI ---
Write-Host "`n[3/5] Building MSI package..." -ForegroundColor Cyan
dotnet build "$Root\installer\DbClone.Installer.Msi\DbClone.Installer.Msi.wixproj" `
    -c Release `
    -p:Version=$Version `
    -p:InstallerPlatform=$MsiPlatform

if ($LASTEXITCODE -ne 0) { throw "MSI build failed" }

# The MSI is the artifact that installs; checking the folder above is not enough, the harvested
# tables are what the user receives.
& "$Root\installer\verify-installer-payload.ps1" -MsiPath "$Root\installer\DbClone.Installer.Msi\bin\Release\DbClone.msi"
if ($LASTEXITCODE -ne 0) { throw "The built MSI carries no database engine" }

# The declarations the package makes about itself, and the pair it forms with the bundle, are checked on
# the MSI this run built: identity, payload, folder, icon and the bundle<->MSI pair table (feature 17).
& "$Root\installer\Test-InstallerDeclarations.ps1" `
    -MsiPath "$Root\installer\DbClone.Installer.Msi\bin\Release\DbClone.msi" `
    -Version $Version `
    -PublishDir "$Root\src\DbClone.UI\bin\publish" `
    -Runtime $Runtime
if ($LASTEXITCODE -ne 0) { throw "The built MSI does not declare what the bundle and the product require" }

# --- Step 4: Publish Installer UI (self-contained single-file) ---
Write-Host "`n[4/5] Publishing Installer UI..." -ForegroundColor Cyan
dotnet publish "$Root\installer\DbClone.Installer.UI\DbClone.Installer.UI.csproj" `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishDir=bin/publish

if ($LASTEXITCODE -ne 0) { throw "Installer UI publish failed" }

$BaPublishDir = "$Root\installer\DbClone.Installer.UI\bin\publish"
$BaExecutable = Get-Item -LiteralPath "$BaPublishDir\DbClone.Installer.UI.exe"
$BaPayloads = @(Get-ChildItem -LiteralPath $BaPublishDir -File |
    Where-Object { $_.Name -ne $BaExecutable.Name } | Sort-Object Name)
# Keep the generated include outside the harvested folder, including on repeated builds.
$BaPayloadInclude = "$Root\installer\DbClone.Installer.UI\bin\BootstrapperApplicationPayloads.wxi"
$xmlSettings = [System.Xml.XmlWriterSettings]::new()
$xmlSettings.Indent = $true
$payloadWriter = [System.Xml.XmlWriter]::Create($BaPayloadInclude, $xmlSettings)
try {
    $payloadWriter.WriteStartDocument()
    $payloadWriter.WriteStartElement("Include", "http://wixtoolset.org/schemas/v4/wxs")
    foreach ($payload in $BaPayloads) {
        $payloadWriter.WriteStartElement("Payload", "http://wixtoolset.org/schemas/v4/wxs")
        $payloadWriter.WriteAttributeString("SourceFile", $payload.FullName)
        $payloadWriter.WriteEndElement()
    }
    $payloadWriter.WriteEndElement()
    $payloadWriter.WriteEndDocument()
}
finally {
    $payloadWriter.Dispose()
}
Write-Host "BA payloads: $($BaPayloads.Count) top-level files plus $($BaExecutable.Name) ($($BaExecutable.Length) bytes)." -ForegroundColor Gray

# --- Step 5: Build Bundle (bootstrapper) ---
Write-Host "`n[5/5] Building Burn bundle..." -ForegroundColor Cyan
dotnet build "$Root\installer\DbClone.Installer.Bundle\DbClone.Installer.Bundle.wixproj" `
    -c Release `
    -p:Version=$Version `
    -p:InstallerPlatform=$MsiPlatform

if ($LASTEXITCODE -ne 0) { throw "Bundle build failed" }

# --- Copy outputs to artifacts ---
# Both artifacts come from this single pipeline: the bundle exe (individual
# users) and the MSI (enterprise deployments; also the bundle's payload).
# Copy-Item preserves the source LastWriteTime and incremental builds may not
# touch the outputs, so stamp the artifacts with the current time; they
# always reflect when the build script was last run.
$msiFile = "$Root\installer\DbClone.Installer.Msi\bin\Release\DbClone.msi"
if (Test-Path $msiFile) {
    Copy-Item $msiFile "$Root\artifacts\$MsiArtifactName" -Force
    (Get-Item "$Root\artifacts\$MsiArtifactName").LastWriteTime = Get-Date
    Write-Host "MSI created: artifacts\$MsiArtifactName" -ForegroundColor Green
}
else {
    throw "MSI not found in expected location: $msiFile"
}

$bundleOutput = "$Root\installer\DbClone.Installer.Bundle\bin\Release\DbClone-Setup-$Version.exe"

if (Test-Path -LiteralPath $bundleOutput -PathType Leaf) {
    Copy-Item -LiteralPath $bundleOutput -Destination "$Root\artifacts\$ArtifactName" -Force
    (Get-Item "$Root\artifacts\$ArtifactName").LastWriteTime = Get-Date
    Write-Host "Installer created: artifacts\$ArtifactName" -ForegroundColor Green
}
else {
    throw "Bundle not found in expected location: $bundleOutput"
}
