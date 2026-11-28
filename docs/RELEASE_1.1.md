# Release 1.1 — 28 November 2026

## What changed

### Website (`dist/`)
- **New catalogue layout** modelled on the structure of Zeel Project and 3dsky, keeping the narrative.models wordmark, triangle mark, Manrope, Instrument Serif and the Material Journal palette:
  - a utility strip with the Quixel Megascans links and channel coverage;
  - a header with the wordmark, a centred pill search box (`/` focuses it), Favourites, Backup & restore and Project;
  - a type navigation row (All assets, Models, Full scenes, Materials & textures, HDRI, Revit, Useful apps, Courses, Plugins & scripts, Unclassified);
  - a home hero with the serif "Asset library." heading and the genuine Nook Studio featured scene;
  - a **category tree sidebar** (group › subcategory, with counts), a breadcrumb, a serif page title, pill filters and a **Reset** chip.
- **Card sizes S / M / L.** Older backups that store `compact` or `comfortable` map to M and L.
- **Infinite scroll:** 48 more cards load automatically as you near the bottom. The "Load more" button remains only as a fallback for browsers without IntersectionObserver.
- **The full total shows immediately.** The headline reads 163,748 from the first second. A progress bar ("Loading the full library — x of 163,748") explains the shared library is still streaming in, then disappears. Previously the count started at 6,162 and climbed.
- The original source category is still available under **More filters → Source category**, and on every detail page.

### Category tree v2 (all 163,748 records)
- `scripts/taxonomy_v2.cjs` holds the rules and 20 self-tests. `scripts/apply_taxonomy.cjs` applies them. Matching uses English, Russian and Arabic terms, and checks the title first, then tags, then caption and filenames.
- 170 group › subcategory nodes, for example Furniture › Sofas, Lighting › Pendant lights, Decoration › Vases, Bathroom › Washbasins, Interior scenes › Bedrooms, Textures › Stone & marble, HDRI › Sunset & sunrise, Plugins & scripts › Scattering & procedural, Courses › Unreal & real-time.
- **158,882 records placed by keyword evidence, 4,866 by source-category fallback.** Each placement stores its evidence, for example `title: "Coffee Table"`. The full breakdown is in [taxonomy-report.md](taxonomy-report.md).
- **277 records flagged "Needs type review".** The source typed them as course, app or plugin, but they contain no such wording, for example "Children Playground Complex" listed as a plugin and "Chess Set Board" listed as a course. Their types were not changed.
- **The 986 Unclassified records now carry a suggested placement**, for example "suggested Textures › Brick". They still need review.
- **Data format: append-only.** Shared index tuples gain field 14 (tree node) and field 15 (evidence); base records gain `tree`; the manifest gains `dictionaries.tree`, `dictionaries.treeEvidence` and `treeOrder`. Older readers, including desktop 1.0.0 and the production site's `app.js`, ignore the new fields.
- These are **rule-based placements, not visual reviews.** The source category, the review status and the identity evidence are unchanged.

### Windows app 1.1.0
- A category tree in the left rail and as the main Category filter, S/M/L card sizes, and the tree shown on cards and in the detail view (with its evidence).
- **Upgrade from 1.0.0 works offline.** The older local database is rebuilt from the verified release files already on the PC, with no download needed. A unit test covers this.
- Fixed: two generations of the same revision activated in the same second could collide.
- **Signed** with the studio code-signing certificate:
  - CN=Narrative Design Studio, O=Narrative Design Studio, L=Manama, C=BH
  - thumbprint `5C949443692A29C61EAEE022B73FC64CBDDF9AE9`, valid until 2031-11-28
  - SHA-256 signatures with a DigiCert RFC 3161 timestamp

## Signing certificate — read this
- The certificate is **self-signed**. It proves the files came from the studio and were not altered, but Windows SmartScreen will still warn on PCs that don't trust it. To trust it on a staff PC, an administrator runs this once:
  ```powershell
  Import-Certificate -FilePath .\narrative-design-studio-codesign.cer -CertStoreLocation Cert:\LocalMachine\Root; Import-Certificate -FilePath .\narrative-design-studio-codesign.cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
  ```
  The public certificate is `desktop/installer/narrative-design-studio-codesign.cer`.
- The private key is **not in the repository**. It is in the owner's certificate store (Cert:\CurrentUser\My) and in `%USERPROFILE%\Documents\NarrativeSigning\narrative-design-studio-codesign.pfx`, protected with the password the owner chose. Back that file up somewhere safe; anyone holding it and the password can sign as the studio.
- To remove the SmartScreen warning entirely, buy a commercial (OV/EV) code-signing certificate and pass it to `release.ps1`. No code changes are needed.

## Verification (28 November 2026)
- Website: `validate_shared_import` ✓, `check_catalogue_loading` ✓ (163,748), `check_site` ✓, `build-desktop-release --check` ✓, `taxonomy_v2` self-tests ✓ (20), `classify_candidate` self-tests ✓ (10).
- In the browser at 1440 px and 375 px:
  - The tree, breadcrumb, filters and S/M/L sizes work.
  - Sofas shows 8,928 records, and Pendant lights 12,052.
  - Infinite scroll loads 48 → 384 cards without clicks.
  - The headline total shows 163,748 immediately.
  - No horizontal overflow at 375 px.
- Desktop: **42/42 tests pass**, including the full-release import (163,748 records in 34 s) and tree filtering. "white desk" returns 6,212 results on both the desktop app and the website.
- Installer `desktop/artifacts/narrative.models-1.1.0-win-x64-studio-signed-setup.exe`, SHA-256 `5599afd6929a07197e67d3ab556fd463250d5855d8da488c6a0b8267997420ca`. The signature and DigiCert timestamp are present on both the app and the installer. 43/43 tests passed in the release build.
- **Published:** https://ayoobaaa97-collab.github.io/narrative.models/ is live (GitHub Pages via Actions). Its `desktop-release.json` is byte-identical to the repository's. In the browser it loads all 163,748 entries and the category tree.
- **End-to-end:** a fresh Windows profile running the 1.1.0 build synced from the live GitHub Pages feed in 50 s and got 163,748 records with the tree (Sofas 8,928, Pendant lights 12,052, matching the website).
- **Upgrade from 1.0.0:** a PC whose settings still hold the old production address is moved to the GitHub Pages feed automatically and checks it at that launch. A custom address is kept. This is covered by a test.
- **Installed on the owner's PC (28 Nov 2026):** upgraded in place from the earlier test install. The update downloaded 66 changed files and reused 161 (incremental). Active release `88cbaae75d60` has 163,748 records with the category tree.

## Addendum: moodboard reader (28 November 2026)
- **Moodboard** button in the website header: upload a moodboard PDF and get every element listed under its zone, placed in the category tree, with the closest library records.
- **Privacy.** The PDF is read in the browser by PDF.js 6.5.438 (Apache-2.0, vendored in `dist/vendor/pdfjs/`). It is never uploaded or stored.
- **Shared rules.** Placement uses the same rules as the catalogue. `scripts/build_moodboard_rules.cjs` generates `dist/moodboard-rules.js` from `scripts/taxonomy_v2.cjs`, and CI fails if that file is stale. The rules add a small moodboard vocabulary (uplight, fittings, joinery, louvres, coping…) and zone context: in a kitchen, a sink becomes a kitchen sink.
- **Projects.** Matches can go to any project, or to a new *NI_xxx · Moodboard* project. Each project note records the zone and element. The element schedule exports as CSV.
- **Tests.** `scripts/check_moodboard.cjs` has 20 self-tests on a synthetic fixture and runs in CI. No client moodboard content is in the repository.
- **Checked against the NI_128 Rev02 moodboards (31 A3 pages):**
  - 31 zones and 186 elements read; 181 placed in a library category, and the rest flagged as architectural ideas;
  - all 186 element close-ups cut from the collage markers;
  - CSV schedule of 186 rows;
  - "See all" opens the category in the catalogue.
- **Not yet in the Windows app.**
