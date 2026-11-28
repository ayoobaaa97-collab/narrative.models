# Importing Telegram model collections

The catalogue indexes preview photos and source posts. It does not download model archives or contact Telegram bots.

1. Export each authorized model channel from Telegram Desktop as JSON, with photos enabled and archive/files disabled. Retain the complete export folder.
2. Add the channel to a manifest. `id` is the numeric id in its `result.json`. Supply `username` only after verifying it in Telegram. For a private channel, `private_link_id` must be a verified `/c/` link id. Without a verified mapping the record is retained with an unavailable link; no source URL is guessed.
3. Import into a staging folder and inspect `catalog.json` and `channels.json` before updating the website assets.

```json
{
  "channels": [
    {
      "id": "2549271708",
      "name": "Nook Studio",
      "username": "nookstudio",
      "full_history": true,
      "note": "Complete supplied Desktop export; later posts may not be included."
    },
    {
      "id": "ANOTHER_EXPORTED_ID",
      "name": "Another authorized collection",
      "status": "pending_export"
    }
  ]
}
```

```text
python import_exports.py EXPORT_FOLDER_1 EXPORT_FOLDER_2 --manifest channels_manifest.json --existing dist/catalog.json --output-dir staging
```

The default output is `staging`, not `dist`. To update the website assets after review, repeat with `--output-dir dist`. Use the same existing catalogue to preserve all previous records and the same manifest to retain pending-channel coverage. This supports both individual-chat and account JSON export structures, but account exports can omit other people's posts in public channels; use complete individual-channel exports for those channels.

New thumbnails default to WebP. Use `--preview-format jpg` only when a JPEG-only workflow requires it. Existing valid content-addressed WebP or JPEG thumbnails are reused, so a subsequent import preserves already optimized website assets. Original exported photo bytes are unchanged.

For a still-running single-channel export, explicitly add `--allow-partial`. The importer copies the source bytes into an immutable scratch snapshot and decodes only complete message objects, discarding the incomplete trailing object. Its channel coverage is always **Exporting / partial snapshot**, even if the manifest says `full_history: true`. The byte count and SHA-256 identify the snapshot used. Reimport the finished export without that flag to obtain normal coverage. Partial account exports are unsupported. Missing media remains flagged and can be replaced on a later import when the original photo is available.

## What the importer retains

- Every candidate message photo, excluding service messages such as channel profile photos. Explicit training, course-module, trading-advertisement and other nonasset posts are excluded from model browsing with a rejection audit; ambiguous unnamed previews remain available for review.
- Original captions, filenames, message ids, channel names, dates, exact photo SHA-256 hashes and source provenance for each duplicate.
- All explicit model ids. A missing id gets a stable internal `ch<channel-id>-m<message-id>` reference; it is flagged as missing and must not be presented as a real model id.
- Matching archive-post links only when there is a shared explicit model id, an explicit archive-post hyperlink, or an exact unique title/filename match. Adjacency alone is insufficient. An archive filename inherited from the earlier trial is retained, but is not upgraded to a verified download link.
- Scene/model type, category and material tags inferred from captions. These are unverified and need visual review, especially ambiguous or multilingual posts.
- A neutral “Preview unavailable in export” placeholder for unavailable media. This is not a generated model image.

Reimporting the same source updates its provenance record without multiplying model or source records. Explicit model ids and identical original-photo hashes merge duplicates; visually similar but different photos remain separate unless they share a model id. Existing records and images are retained.

`full_history: true` means the supplied export was declared complete. It does not assert a live Telegram sync, current post accessibility, commercial usage rights, or an account-wide import. `channels.json` records the source message/photo counts and import scope so the website can report actual coverage.

## Approved visual review

Pass `--overrides reviewed_overrides.json` only after the reviewer/root approves the decisions. It accepts `{"models":{"ch<channel-id>-m<message-id>":{"decision":"include","type":"Full scene","category":"Full scenes","reason":"Visual review..."}}}`. Exclusions use `"decision":"exclude"` with a reason. Reviewers may set an accurately descriptive name, but must not invent a real model id, product identity or source URL. The raw caption is retained unchanged.

Approved visual decisions stored on imported records and exclusions are preserved on later imports. Rejection metadata is written to `import_audit/excluded_items.json` beside `dist/`, so it is not a published website asset. Staging outputs instead place the audit in their own `audit/` subfolder. Original exported photos and messages are never deleted by the importer.

## Channel-specific numeric scene ids

For a verified source that explicitly labels scene ids, set `allow_numeric_source_ids: true` on that channel's manifest entry. Labels such as `ID_832602` and `Model ID -833062` populate `sourceModelIds` as a string array, separately from globally recognisable hexadecimal model ids. Per-source metadata also retains `sourceModelIdScope` and `sourceModelIdsVerified`. Prices and dimensions are not parsed as ids. Numeric ids merge only within the same channel; equal numeric ids in different channels do not merge unless their actual preview bytes are identical.

A numeric archive basename or archive caption carrying the same explicit numeric id can provide a scoped archive association. A post asking readers to contact/DM/buy without such archive evidence receives `downloadStatus: "Source inquiry required"`; no price or free-access claim is invented.

## Russian source taxonomy

Exact Russian hashtag translations enrich categories before broad caption keyword matching. For example, `Освещение`, `ПотолочныйСв`, `ПодвеснойСв`, `Бра` and `Торшеры` map to Lighting; `Кровати`/`КроватиДет` to Beds; `Тумбыикомоды`, `Шкафы` and `Стеллаж` to Storage. Bathroom and Kitchen categories retain explicit room taxonomy. Room-only tags do not prove a full scene or an individual object; clear object tags do support Individual model. Explicit scene titles and approved visual reviews take priority. These remain caption-based inferences, not independent visual verification.
