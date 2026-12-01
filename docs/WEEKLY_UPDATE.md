# Weekly research and publication

**Schedule:** Sunday around 08:00 Asia/Bahrain (05:00 UTC).
**Publisher:** exactly one. Staff PCs only read the published `desktop-release.json`.

## Who runs it today
The existing weekly task (first run 22 November 2026) belongs to the current production workspace. It was **not visible** from this build environment: no scheduled task was listed here. This repository therefore ships an authoring-side updater, `scripts/weekly-update.cjs`, and **no schedule has been enabled**. Enable the option below only when the owner moves publishing to this repository, and disable the old task at the same time.

## Each week
1. **Dry run (always first):**
   ```powershell
   node scripts/weekly-update.cjs
   ```
   This reads the public web previews (`t.me/s/<channel>`) of every channel with a verified username, starting from that channel's last successful coverage cursor (`authoring/source-cursors.json`, seeded from `channels.json`). It also reads Poly Haven HDRIs and ambientCG materials from their public APIs and validates the curated Fab records. The output goes to `updater-runs/<date>/audit.html` and `audit.json`:
   - Each new post with its channel, exact URL, time, original caption, image, files, claimed IDs, explicit archive association and a suggested classification.
   - Duplicates (URL already catalogued), held IDs (a claimed ID that already belongs to another record; never auto-merged), excluded promotions and software cracks.
   - Inaccessible channels (their cursor is kept), partial checks (still marked partial), and requested channels whose identity is not verified.

   Nothing in `dist/` changes and no cursor moves.
2. **Review.** Open the actual previews. Classify using the caption, filenames, product, renderer and channel context. The classifier (`scripts/classify_candidate.cjs`, with self-tests) already separates HDRIs that show a room, installers with a hero image, sports "training" equipment, and cracked marble from software cracks. Record approved decisions in `authoring/reviewed_overrides.json`. Keep the original source URL and identity when you recategorise.
3. **Import approved previews** with the existing tools (`authoring/import_public_previews.py` or `authoring/import_exports.py`, see `authoring/IMPORTING.md`). Write to a staging folder first, then to `dist/`. Private or joined channels need the owner-connected collector (`authoring/TELEGRAM_COLLECTOR.md`) or a Telegram Desktop export. Never commit sessions or API hashes.
4. **Fab.** Open https://www.fab.com/sellers/Quixel%20Megascans?is_free=1 in a browser. Match listings by canonical UUID and update `dist/fab-resources.json`: price label and check date, tier, formats, and licence if shown. A listing is not an acquisition. Purchases, claims, bulk-claim extensions and model downloads stay outside the updater.
5. **Release:**
   ```powershell
   node scripts/weekly-update.cjs --release --commit-cursors
   ```
   This runs `validate_shared_import`, `check_catalogue_loading`, `check_site`, `build-desktop-release` and then `build-desktop-release --check`. It advances cursors only for channels that were fully covered, then writes the audit.

   Then update the visual index used by image search. It is incremental: only new records are embedded, at about 50 a second on the authoring PC. Thumbnails and the embedding cache stay in `%USERPROFILE%\NarrativeVisual`.
   ```powershell
   node scripts/list_visual_images.cjs > $env:USERPROFILE\NarrativeVisual\visual-list.jsonl
   python scripts/build_visual_index.py
   ```
6. **Publish** `dist/` to the existing production project (keeping its audience), or to GitHub Pages through `.github/workflows/pages.yml`. Verify the live `desktop-release.json` revision before announcing it. Staff apps pick it up within a week, or immediately with **Refresh now**.

## Scheduling option (only after ownership moves)
```powershell
$action  = New-ScheduledTaskAction -Execute "node.exe" -Argument "scripts\weekly-update.cjs" -WorkingDirectory "E:\narrative.models"
$trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Sunday -At "08:00"   # PC clock set to Asia/Bahrain
Register-ScheduledTask -TaskName "narrative.models weekly source check (dry run)" -Action $action -Trigger $trigger -Description "Single publisher. Disable the previous task before enabling."
```
The scheduled run is a dry run. Publishing stays a reviewed, manual step.

## Requested channels (28 November 2026)
All 48 channels named by the owner are in `authoring/source-registry.json`:
- 31 already appear in the release, most as *Pending import*.
- 9 have a verified identity: Oasis3d, nookstudio, scene3d and RevitOne by username, plus five shared-snapshot channel IDs.
- 17 are new requests (for example WT ARCH | DESIGN, MotionFX, Revit 3ddd, AAA | Programs, منصة العمارة "ساف"). They need the owner's Telegram account (collector or Desktop export) to verify identity before any check. Usernames are never guessed. "🆓↪️ FAB.COM / Game Assets Club" is a repost channel: Fab records come only from the official seller pages.
