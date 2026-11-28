# Build, release, install and uninstall

## Prerequisites (authoring PC)
- .NET SDK 10.0.404 or later (`winget install Microsoft.DotNet.SDK.10`), pinned by `desktop/global.json`.
- Inno Setup 6 (`winget install JRSoftware.InnoSetup`).
- Node.js 20+ for the website scripts.
- Optional: the Windows SDK `signtool.exe` and a studio code-signing certificate.

## Windows app
```powershell
cd desktop
./release.ps1 -Version 1.0.0                                   # unsigned internal build
./release.ps1 -Version 1.0.1 -CertificateThumbprint <SHA1>     # signed studio build
```
The script:
1. Restores locked dependencies (`packages.lock.json`).
2. Runs all tests, including the full 163,748-record release import.
3. Regenerates the multi-resolution icon from the shipped mark (16/24/32/48/64/256 px).
4. Publishes self-contained `win-x64`.
5. Writes `artifacts/dependency-manifest.json` and `build-environment.txt`.
6. Signs the app and installer if a certificate is given.
7. Builds `artifacts/narrative.models-<version>-win-x64-<signed|internal-unsigned>-setup.exe` and its `.sha256`.

The About screen states whether the build is signed.

**Dependencies:** Microsoft.Data.Sqlite 10.0.0 with SQLitePCLRaw.bundle_e_sqlite3 2.1.14 (pinned past advisory GHSA-2m69-gcr7-jv3q), plus xunit for tests. The full transitive list is in the dependency manifest.

## Installer behaviour
- Per-user install to `%LOCALAPPDATA%\Programs\narrative.models`, registered under HKCU. No administrator rights needed.
- Stable AppId `{6F2B8C41-7D1E-4C5A-9B3F-2E8A0D47C915}`. **Never change it.** Upgrades replace the program files and leave each user's data alone.
- Start menu shortcut **narrative.models**; desktop shortcut optional.
- Data lives under `%LOCALAPPDATA%\NarrativeModels\`: `catalogue\` holds versioned generations plus the previous one for recovery, `thumbnails\` is the bounded preview cache, and `workspace\` holds `workspace.db` and `settings.json`. Each Windows account has its own.

Silent install, upgrade and uninstall:
```powershell
.\narrative.models-1.0.0-win-x64-internal-unsigned-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
& "$env:LOCALAPPDATA\Programs\narrative.models\unins000.exe" /VERYSILENT
```
An interactive uninstall asks before erasing the workspace (default **No**). A silent uninstall never erases it.

## Website
`dist/` is the deployable folder. All routes and data paths are relative, so it works at a domain root or under a GitHub Pages project subpath (`/narrative.models/`). Preview it with `node scripts/serve.cjs 8765 narrative.models`.

`.github/workflows/pages.yml` runs the checks and deploys `dist/` to GitHub Pages on a push to `main`. It needs Pages enabled with the source set to **GitHub Actions**, and write access to `ayoobaaa/narrative.models` (see ACCEPTANCE.md).
