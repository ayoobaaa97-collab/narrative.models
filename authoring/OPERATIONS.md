# narrative.models operations

The weekly public-source check is scheduled for Sunday mornings around 08:00 Asia/Bahrain, first run 22 November 2026. It checks model, full-scene, material/texture, HDRI, Revit, app, course, and plugin/script sources. A check is not proof of a completed import or live account synchronization.

Each weekly run also checks the Quixel Megascans seller's Free filter on Fab and original publishers of free architectural visualization resources. Match marketplace entries on publisher and canonical listing ID. Check the listing for the price, eligible tier, formats, license if shown, and availability. Record the actual check date. Keep expired offers out of free browsing. A public listing establishes neither an account entitlement nor a local download. Use the collection in `dist/fab-resources.json` for verified Fab links. Keep other publishers and their terms separately attributed. When partial retrieval or a failed import leaves a gap, retain that source's previous successful coverage and report the exact links still pending.

After catalogue or Fab data changes, regenerate the desktop data inventory with `node scripts/build-desktop-release.cjs`. Validate it with `node scripts/build-desktop-release.cjs --check` before packaging. It lists the same published JSON files used by the web catalogue. Each SHA-256 and byte length covers the original UTF-8 JSON bytes after any gzip compression is decoded. Staff app clients can detect mixed releases, retain their last successful offline catalogue, and transfer only the data files that changed. Thumbnail images and model binaries are outside this inventory.

## Public preview collection

`scripts/collect_public_previews.py` collects actual preview photos and message metadata from readable public Telegram pages without an account login. It stages data for visual review and never downloads ZIP/RAR model archives or runs software. For example, run it with `--output ../public-staging --channels Free3Dinteriorpublic Textures_Album REvit_LIbrary --pages 1 --catalog dist/catalog.json`. An import of one page is a partial snapshot, not a complete historical channel import.

Review the staged contact sheet, exclude promotions, distinguish room illustrations from material assets, and check claimed IDs against image/content evidence. Preserve exact source URLs and association evidence. Only approved staged records should be promoted into the published catalogue; retain original photographs outside dist alongside source manifests. A repeat import must conserve manual reviews and avoid duplicating assets or source records.

Private and joined-channel history requires an owner-connected local collector or supplied Desktop exports. Complete that connection locally; never place API hashes, login codes, passwords or session files in this repository or chat. See scripts/TELEGRAM_COLLECTOR.md.

Public resource sources are in dist/resources.json. Source-directory cards are distinct from imported catalogue assets. AID_Inspire history remains inaccessible in public retrieval. Do not assume any suggested alternate username is the same channel without native identity verification.

Preserve original post links and images. Never merge conflicting products on claimed ID alone, or group adjacent posts as an album without evidence. Retain manual classification reviews, conflict records and legacy references during imports.

Favorites and project collections in the static site are browser-local. Export a backup for transfer between devices; shared team synchronization requires a separately implemented authenticated backend. No software or course purchases, bot messages, or installer execution are performed by the collector.

Before publishing, validate source-image existence, stable references, conflict handling, aliases, source-action labels, and source-specific format filters. Publish to the existing project and preserve its public audience. Record exact coverage instead of claiming all channels were imported.

## Shared library snapshot, 26 November 2026

The owner authorized importing the supplied password-protected library into this existing public Site. The password and derived keys are never included in source or published files. `dist/shared-library/manifest.json` records snapshot provenance and counts. This is an external catalogue snapshot, not a Telegram account sync or a verified count of distinct models.

`node scripts/import_shared_library.cjs ABSOLUTE_DECODED_SNAPSHOT_PATH` creates compact index shards and separate details. Preserve `dist/catalog.json` and its manual corrections/aliases. External stable references start with `shared-`. Source-provided titles/classifications remain explicitly unverified; thumbnail URLs are loaded from the original library host. Do not present inherited archive filenames as verified archive-post associations. The source host must remain available for these remote preview images.

Possible cracked-software records are excluded. Claimed IDs matching existing catalogue entries and cross-type conflicts are held in `import_audit/shared-library-20261126.json`, outside published assets; do not auto-merge them. Repeated IDs in compatible source contexts remain separate source entries pending image/context review. No model ZIP/RAR files are downloaded. Use `scripts/validate_shared_import.cjs` and `scripts/check_catalogue_loading.cjs` to check complete shard coverage, detail references, safe preview URLs, retained local selections and section/search behaviour. These checks do not replace browser or individual visual review.
