# Acceptance report — 28 November 2026

**Build machine:** Windows 11 Pro 26100, x64, 3840×2160 at 200% scaling, owner's PC. **.NET SDK:** 10.0.404. **Node:** 24.14.1.

## 1. Data: the verified release
The source was the production release, `https://narrative-model-library-trial.yobyob97.chatgpt.site/desktop-release.json`, revision `71140aa9e810c32be7bb80fcafe1c3e6f725e7c25b8ba1d2bdf48189f988ff1d` (227 data files). `dist/desktop-release.json` in this repository is **byte-identical** to the live file (checked with `diff`). All counts below are *calculated from the data*, not copied from the brief.

| Measure | This release |
|---|---|
| Catalogue entries | **163,748** = 6,162 base + 157,586 shared |
| Quarantined (held outside browsing) | 1,654 |
| Linked Fab listings (Quixel Megascans) | 6 |
| Shared-library metadata corrections | 141 (manifest `taxonomyCorrections`) |
| By section | models 148,681 · materials 10,080 · full scenes 2,949 · unclassified 986 · plugins/scripts 475 · HDRI 202 · courses 189 · apps 180 · Revit 6 |
| Indexed channels | 24 |

The 29 visual category corrections and 149 restored "physical crack" records are documented by the source release. They are preserved through `reviewed_overrides.json` and the shared index's correction field, and were not re-derived here.

## 2. Website (`dist/`)
**Changes from production**
- Added the Quixel Megascans **seller link** `https://www.fab.com/sellers/Quixel%20Megascans`, as the owner requested, in the navigation rail and in the Quixel section, next to **Browse free Megascans on Fab** (`?is_free=1`).
- Each Fab card now shows *Licence: unknown*, *Studio account: unknown* and *On disk: not mapped*, plus an explicit **Open Fab listing** action.
- Remote thumbnail failures show "Preview unavailable at source" instead of a broken image.
- Focus returns to the opening card after a dialog closes, even when the grid re-renders.
- Archive filenames are no longer duplicated in the detail view.
- Each archive link now shows its association evidence.
- Palette tokens stone, clay and earth were added.

Everything else is unchanged: the design, fonts, wordmark and mark, the featured Nook Studio scene and its original link, data, the v2 backup format and the localStorage keys.

| Check | Result |
|---|---|
| `node scripts/validate_shared_import.cjs` | passed: 157,586 shared records, 163,748 total, 158 detail shards |
| `node scripts/check_catalogue_loading.cjs` | passed: count 163,748; "white desk" 6,121; courses 189; plugins 475; existing selections retained |
| `node scripts/check_site.cjs` (new) | passed: 8 references, 13,542 local previews present, 6,589 deployable files, no private or authoring files, no root-absolute paths |
| `node scripts/build-desktop-release.cjs` and `--check` | passed: 227 files |
| GitHub Pages subpath | served at `/narrative.models/`; catalogue, shards and images all load (screenshot `web-wide-1440.png`) |
| Quixel deep link, fresh load | `/#quixel` opens Collections with the heading focused and 6 Fab cards (`web-quixel-deeplink-1440.png`) |
| Mobile (375 px) | no horizontal page overflow; type navigation scrolls horizontally as designed (`web-narrow-375.jpg`) |
| RevitOne TAISHA detail | two archive posts, each with its evidence; "Model ID unavailable"; reviewed, high confidence |

## 3. Windows app (`desktop/`)
**Installer:** `desktop/artifacts/narrative.models-1.0.0-win-x64-internal-unsigned-setup.exe`, version **1.0.0**, 47,823,038 bytes.
**SHA-256:** `bd3c69c7932397dbd570fde559e2fa950497c14798edc3592919567e2d257a4c`
**Signing:** **unsigned internal build** (no studio signing identity was available). It is labelled as such in the file name and on the About screen.
**Build command:** `cd desktop; ./release.ps1 -Version 1.0.0`

**Automated tests: 35 passed, 0 failed** (`desktop/artifacts/test-results.trx`)
- Text and taxonomy rules match `app.js`: accents and harakat, Arabic and Russian aliases, type rules, category aliases, and URL and image allowlists.
- Real release contract: the inventory parses and its hashes verify. Traversal and unsafe paths are rejected. A tampered revision is rejected. An unsupported schema is reported visibly. gzip is detected by magic bytes, with a size limit.
- `expandShared` and `loadSharedDetails` semantics on the real tuple `1375941084:715`: the key, detail shard, source category `c` kept beside the corrected category, the archive filename *not* treated as an archive post, and the source-stated version.
- TAISHA: two attachments map to `RevitOne/2872` and `RevitOne/2873`, each with evidence. An identity conflict disables the verified ID and keeps the claims.
- Sync and recovery:
  - The mini release syncs, and repeating it is idempotent.
  - A **corrupt shard** is rejected and the previous generation is kept.
  - A **missing shard** is rejected with no staging left behind.
  - A **mixed release** (republished mid-download) is never activated.
  - **Duplicate IDs** are rejected.
  - An **interrupted upgrade** plus a damaged newest generation fall back to the previous one.
  - A catalogue snapshot exported on one "PC" imports on another.
  - HTTP: redirects are rejected, a **slow shard** times out after retries, a missing file reports clearly.
- Workspace:
  - An **old web v2 backup with aliases** restores, with unresolved and withdrawn references kept and quantities and statuses normalised.
  - **Repeated restore is safe.**
  - Backups round-trip, and data persists across a restart.
  - Unsupported backups are rejected.
  - CSV formula cells are neutralised.
- **Full release:** 163,748 records imported and validated. The quarantined record `shared-1873350519-44` is absent. Category and section checks match the website.

**Measured on this machine**
- Cold first sync from the live production site: about **46 s** from launch to the activated catalogue, including download, SHA-256 verification and import. The base catalogue was browseable before that finished.
- Import from a local release folder: 29.6 s.
- Later launches: window shown in **about 1 s** from the Start menu.
- Searches across 163,748 records: "chair" in models 25,282 results in 196 ms; "marble" in materials 3,081 results in 84 ms; "white desk" 6,121 results in 70 ms; كرسي 25,424 results in 169 ms; диван 11,300 results in 84 ms; a section filter takes 1 ms; sorting everything by name takes 135 ms. Searches are cancellable, and the gallery is paginated (120 per page) and virtualised.

**Interactive run** (test profile, live production URL; screenshots `desktop-wide-browse.png` and `desktop-detail-revitone-taisha.png`)
- First launch synced and showed 163,748 entries, the full lockup, the serif heading and the featured scene.
- Searched "TAISHA" and opened the real detail: two archive posts, each with its evidence, and ID copy disabled.
- Saved it as a favourite, added it to the project, then set quantity 6 and the note "Reception double-height void".
- Restarted with the release host unreachable. The status read "Offline — the published catalogue could not be reached", the cached release and previews stayed in use, and the project item kept its quantity and note.

**Installer smoke test** (owner's account)
- A silent per-user install took 6 s. It created the HKCU uninstall key and the Start-menu shortcut. No HKLM entry was created and no elevation was requested.
- Launched from the Start-menu shortcut.
- An in-place upgrade while the app was running exited 0, and the workspace database was byte-identical afterwards.
- Silent uninstall removed the app, shortcut and registry key and kept the data.

## 4. Records checked, one per asset type
Each record's primary action link was fetched from the public Telegram web preview on 28 November 2026.

| Type | Record | Action | Link | Public check |
|---|---|---|---|---|
| Model | `6135973.65b6ac637b1db` Hallway | Open archive post | https://t.me/nookstudio/345 | readable |
| Full scene | `ch2549271708-m359` Model BEDROOM CORONA | Open archive post | https://t.me/nookstudio/363 | readable |
| Material | `2034043.5b4634a904d56` Bricklaying 447 | Open archive post | https://t.me/nookstudio/656 | readable |
| HDRI | `shared-1495206648-2436` Spherical HDRI Map 53 | Open source post | https://t.me/Oasis3d/2436 | readable |
| Revit | `web-revitone-2871` TAISHA pendant fixtures | Open archive post | https://t.me/RevitOne/2872 (and 2873) | readable; filenames verified below |
| App | `shared-1755696001-1276` RhinoArtisan 6.4 | Open source post | https://t.me/cgplugdump/1276 | readable |
| Course | `shared-1375941084-722` 3ds Max Modeling Course | Open source post | https://t.me/install3d/722 | readable |
| Plugin | `shared-1375941084-715` Corona 11 Renderer Plugin | Open source post | https://t.me/install3d/715 | readable |
| Unclassified | `ch1495206648-m8469` | View preview post | https://t.me/Oasis3d/8469 | readable |

**TAISHA attachment evidence:** `RevitOne/2872?single` is "Подвес TAISHA 792790.rfa" (860 KB) and `RevitOne/2873?single` is "Подвес TAISHA 832425L.rfa" (556 KB). Both match the catalogue's archive mapping. The preview post 2871 shows both profiles labelled with those codes.

## 5. Weekly updater (dry run, 28 November 2026)
- 13 public channels were checked and 4 were inaccessible (AID_Inspire, MAXSCRIPTnMCG, Arch_Program, Block_2D_3D); those keep their cursors. No partial checks.
- 2 new posts were found: Oasis3d/8599 (a lighting preview) and 8600 (`3D Oasis.rar`). They were **not** associated, because being adjacent is not evidence.
- No duplicates and no held IDs.
- Poly Haven and ambientCG were read successfully, with CC0 licences recorded.
- The 6 Fab records are structurally valid. Their price checks are dated today; rechecking them is a manual browser step.
- The classifier passes its self-tests on all 10 cases, including the four tricky ones.

## 6. Still needs the owner
- **GitHub (update, release 1.1):** published to **ayoobaaa97-collab/narrative.models** and live at https://ayoobaaa97-collab.github.io/narrative.models/. The owner account was not signed in on this PC. See docs/RELEASE_1.1.md. Original note: `ayoobaaa/narrative.models` is public and **empty**, and `gh` is not signed in on this PC, so nothing was pushed and no Pages URL exists yet. To publish: push this repository, then in Settings → Pages set the source to **GitHub Actions**. A live URL will only be reported after it is verified.
- **Production publisher:** the existing ChatGPT-hosted site and its Sunday task were not changed. Decide whether this repository becomes the single publisher (`docs/WEEKLY_UPDATE.md`).
- **Code signing:** a studio certificate is needed for a signed build (`release.ps1 -CertificateThumbprint`).
- **Physical staff PC under a standard (non-admin) account:** install and test there. Also check high-contrast mode and screen-reader passes, and the interactive "erase workspace?" uninstall prompt (the logic is in `installer/NarrativeModels.iss` but was not clicked through here).
- **Telegram:** 17 newly requested channels and all private or joined channels need the owner-connected collector or Desktop exports. No credentials were requested or stored.
- **Fab:** acquisitions and the bulk-claim extension remain outside this system. There is no verified studio-wide claim result.
