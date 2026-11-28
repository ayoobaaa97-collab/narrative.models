# Local Telegram model collector

This optional collector makes large imports practical without exporting each
channel manually. It discovers relevant channels already joined by your account,
then saves preview photos, captions, model IDs, archive filenames and original
Telegram message references. It also includes full room and exterior scenes,
Revit models/families, and resource channels for apps, courses, plugins, scripts,
textures and HDRI. Resource files are recorded as metadata with their original
post links; the collector does not install or execute anything.
It does **not** download ZIP/RAR model archives.

The collector and its pinned dependencies are installed locally. It has not been
connected to Telegram or started collecting channels.
The website and the collector are separate: collection exports locally only and
does not automatically publish anything or change website access.

## One-time owner setup

1. Open [Telegram's own API tools](https://my.telegram.org), sign in yourself,
   and use **API development tools** to obtain your own application `api_id` and
   `api_hash`. Any account creation or terms acceptance is yours to complete.
   Do not paste the hash, login code, password or session file into this chat.
2. The pinned dependency is already installed locally. For a future reinstall,
   install it from the normal Python package registry in your
   local Python environment. The existing Python interpreter on this computer is:

   ```powershell
   & 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' -m pip install --target '.telegram-collector\packages' -r 'scripts\requirements-collector.txt'
   ```

   Run this from the model-library project directory. This instruction does not
   itself install anything. Dependencies stay in an ignored local folder and do
   not modify the system Python installation. Tkinter must be present in Python;
   it is not installed by the dependency file.
3. Double-click **Start_Telegram_Collector.cmd** in this folder. Click **Sign in
   & discover channels** and complete the local prompts yourself. Secret fields
   are masked, values are kept in memory, and credentials are not printed or
   written into source files.
4. Review the discovered channel list. Ctrl-click to change the selection, then
   click **Collect selected channels**. The initial matching terms include 3D,
   model, scene, furniture, chair, Revit, apps/programs, plugins/scripts,
   courses/tutorials, resources/tools, textures, HDRI/HDIR and AID_Inspire, plus
   Russian, Ukrainian, Arabic and Persian
   equivalents. It also matches observed candidate display names already recorded
   in `dist/channels.json`, such as Nook Studio and AAA | Library. Only case and
   whitespace are normalized: no guessed URLs, aliases or unjoined sources are
   added. Registry entries without IDs and duplicate legacy entries are supported.
   Name matching is a discovery aid; it cannot prove that every
   custom-named channel contains models. Channels without matching names can be
   added by their verified numeric ID using the CLI `--include-id` option.

The GUI can ask again for your API ID/hash at the collection step because these
values are deliberately not saved. An existing collector session normally avoids
requesting another login code. The script never reads Telegram Desktop's session.
The connection has **not** been completed; preparing the collector or a weekly
check does not authorize it to sign in by itself.

## What is saved

The default private local data directory is `.telegram-collector` in the project:

- `owner.session`: a **login credential**, created only after your local sign-in.
- `channels_manifest.json`: candidate channels, IDs, source identities and progress.
- `selection.json`: your reviewed channel selection.
- `exports/<channel-id>/result.json`: compatible with the catalogue importer.
- `exports/<channel-id>/photos/`: downloaded original Telegram preview photos.
- `exports/<channel-id>/checkpoint.sqlite3`: durable progress and media status.

The entire directory is excluded from Git, along with session files. Keep it off
shared drives, out of `dist/`, and outside any website upload. Do not send the
session file to anyone. Telegram Settings → Devices lets you review and terminate
the collector session. Do that yourself if you no longer want it connected.

Private channel links use Telegram's member-only `/c/` form. Such previews and
sources should remain local until the website owner explicitly selects an
appropriate private audience; collecting them is not permission to publish them.

## Coverage, limits and resuming

- Normal discovery considers only joined broadcast channels. Personal chats,
  bots and groups are excluded. The expanded resource keywords can find broad
  candidates; review the selection to exclude unrelated courses or apps.
- Protected channels are skipped. This does not bypass restrictions on copying
  or exporting content.
- Every API-accessible message through the current snapshot is indexed so that
  archive filenames and captions remain available. Only actual photo media is
  downloaded. Videos, documents, installers and model archives are not fetched.
- A single worker processes channels sequentially with paced requests. Telegram's
  server-directed flood waits are obeyed. Large collections can still take hours
  or days; concurrency is not used to evade limits.
- Restarting the same selection reuses per-message checkpoints and existing
  photos, retries unavailable photos and collects newer messages. It does not
  re-scan edits or deletions in previously indexed history. Rebuild a channel
  snapshot separately when that is necessary.
- Stop with the GUI's **Stop collection** button. Completed message checkpoints
  remain. Interrupted partial photo files are not treated as finished previews.
- “Snapshot collected” means API-accessible history through that snapshot was
  processed. Missing/deleted posts and unavailable previews are flagged; it does
  not mean every model from the channel still exists or is licensed for use.

## Weekly checks

After the initial local sign-in and selection, rerun **Collect selected channels**
with the same data directory for a weekly incremental pass. Per-channel checkpoints
retain the highest processed message ID; a new pass fetches messages after that
ID and retries incomplete preview downloads. The manifest reports `checkedAt`,
`newMessages` and `newPreviews`. An already complete channel with no new messages
reports zero additions. A channel with no previous snapshot needs an initial
history import; it is not silently treated as already indexed.

Newly joined candidate channels appear on the next **Sign in & discover channels**
pass, but they are not automatically added to an existing reviewed selection.
Review and select them before collection. The collector itself does not schedule
tasks or create an operating-system job.

The separate weekly studio check can inspect public sources and import completed
local export snapshots wherever access is available. It cannot complete Telegram
sign-in, read an unavailable local session, silently join channels, or claim a
successful import when the local collector is not connected/running. This version
still asks for the API ID/hash locally on each launch rather than storing them for
unattended jobs. Scheduled API collection therefore requires a separately designed
and explicitly authorized local credential arrangement; it is not enabled here.

## Optional, explicit public-channel joining

Default discovery and the GUI never join channels. If you decide to add a new
public resource channel, first verify its exact Telegram URL and title. The CLI
has a separate opt-in operation:

```powershell
& 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' scripts/telegram_collector.py --join-public https://t.me/VERIFIED_CHANNEL_USERNAME
```

Replace the placeholder with the actual verified public URL. After your local
sign-in, the collector resolves that username, requires a matching public broadcast
channel identity, displays its title and URL, and asks you to type `JOIN username`
before changing membership. It confirms actual membership before marking the
channel as joined. It never pays, handles private invite links, joins groups,
accepts a changed username silently, or tries another account after an error.
Protected channels are skipped. Pending approval is not counted as a successful
join. The optional flag cannot be combined with `--gui` or a background task.

The URL argument must be an exact `https://t.me/username` channel URL. Bare names,
`@usernames`, invite links, post URLs, query strings and non-Telegram destinations
are rejected. There is no automatic join based on keyword search or registry rows.

The collector records model previews and provenance. The importer's conservative
matching connects an archive only when its ID, explicit URL or unique filename
association supports the relationship. It does not assume every adjacent ZIP is
the correct model. Check usage rights at the original source.

## Command-line use

No dependency or login is needed for the offline check:

```powershell
& 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' scripts/telegram_collector.py --self-test
```

Discover only (interactive local owner sign-in):

```powershell
& 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' scripts/telegram_collector.py
```

Review the manifest's `selected` flags, then collect:

```powershell
& 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' scripts/telegram_collector.py --collect-selected .telegram-collector/channels_manifest.json
```

Import a collected channel into a **staging folder**, using the collector's
verified identity manifest:

```powershell
& 'C:\Users\Ayoob\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' import_exports.py .telegram-collector/exports/CHANNEL_ID --manifest .telegram-collector/channels_manifest.json --output-dir staging --existing dist/catalog.json
```

Replace `CHANNEL_ID` with the exact discovered positive ID. Inspect staging and
coverage before updating the website. Do not place the collector's session or
checkpoint files in website assets.

## Primary documentation checked

- [Telegram: obtaining your API ID](https://core.telegram.org/api/obtaining_api_id)
- [Telegram: public and private message links](https://core.telegram.org/api/links#message-links)
- [Telethon: signing in](https://docs.telethon.dev/en/stable/basic/signing-in.html)
- [Telethon: history iteration, downloads and flood waits](https://docs.telethon.dev/en/stable/modules/client.html)
- [Telethon: session files](https://docs.telethon.dev/en/stable/concepts/sessions.html)
- [Telegram: joining a channel](https://core.telegram.org/method/channels.joinChannel)
- [Telegram: verifying membership](https://core.telegram.org/method/channels.getParticipant)

Pinned against Telethon 1.45.0 documentation checked 14 November 2026, with
Telegram joining/membership methods checked 15 November 2026. Network
collection and GUI interaction remain untested until the account owner completes
local setup. No claim of successful account connection is made.
