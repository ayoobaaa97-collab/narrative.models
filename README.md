# narrative.models

The Narrative Design Studio (Bahrain) asset library. This repository holds two products built from the same published data:

| Product | Folder | What it is |
|---|---|---|
| Website | `dist/` | The faithful, independently hostable copy of the production site (Material Journal design, 163,748-entry catalogue, Quixel Megascans on Fab). Deploy the folder as-is to GitHub Pages or any static host. |
| Windows app | `desktop/` | A self-contained .NET 10 WPF staff app with SQLite full-text search, versioned weekly catalogue updates, offline use and a per-user installer. |

Authoring-side tools (never deployed) are in `scripts/` and `authoring/`. Handoff documents are in `docs/`.

## Live

- Website: **https://ayoobaaa97-collab.github.io/narrative.models/** (GitHub Pages, deployed by `.github/workflows/pages.yml` on every push to `main`)
- Staff app release feed: `https://ayoobaaa97-collab.github.io/narrative.models/desktop-release.json` (the Windows app's default since 1.1.0)
- Repository: https://github.com/ayoobaaa97-collab/narrative.models (published under the collaborator account; transfer to `ayoobaaa` later via Settings → Transfer if wanted)

## Quick start

```powershell
node scripts/serve.cjs 8765 narrative.models     # preview the site at http://localhost:8765/narrative.models/ (GitHub Pages subpath)
node scripts/check_site.cjs                      # static website checks
node scripts/validate_shared_import.cjs          # shared-library contract
node scripts/check_catalogue_loading.cjs         # runs the deployed app.js against the data
node scripts/build-desktop-release.cjs --check   # desktop-release.json matches the data
node scripts/weekly-update.cjs                   # dry-run weekly source check → updater-runs/<date>/audit.html
node scripts/check_moodboard.cjs                 # moodboard reader self-tests (synthetic fixture)
cd desktop; ./release.ps1 -Version 1.0.0         # test, publish, build installer + SHA-256
```

## Documents

- [docs/STAFF_GUIDE.md](docs/STAFF_GUIDE.md): one-page guide for staff (install, browse, projects, backup, offline, updates).
- [docs/WEEKLY_UPDATE.md](docs/WEEKLY_UPDATE.md): weekly research and publication procedure for the single publisher.
- [docs/BUILD.md](docs/BUILD.md): build, signing, release, install, upgrade and uninstall steps.
- [docs/RELEASE_1.1.md](docs/RELEASE_1.1.md): redesign, category tree, S/M/L, infinite scroll, signing (current release).
- [docs/taxonomy-report.md](docs/taxonomy-report.md): category tree placement counts and examples.
- [docs/ACCEPTANCE.md](docs/ACCEPTANCE.md): what was tested, the measured results, verified links, and what still needs owner access.

## What is not in this repository

Telegram sessions and API credentials, raw private exports, unpublished quarantine audits (`import_audit/`), the upload hold folder and any staff workspace data. These stay on the authoring PC (`C:\Users\Ayoob\Documents\ChatGPT\Agent Builder\sites\narrative-model-library-trial`) or on each staff PC under `%LOCALAPPDATA%\NarrativeModels`.
