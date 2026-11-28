"""Optional local, user-authenticated Telegram preview collector.

No Telegram Desktop session is read. Login is interactive and must be performed
by the account owner. Run --self-test for offline checks without dependencies.
"""
from __future__ import annotations

import argparse
import asyncio
import getpass
import json
import os
import re
import sqlite3
import sys
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
TERMS = re.compile(
    r"3\s*d|3ds|3ddd|3dsky|model|scene|archmodel|furniture|chair|sofa|"
    r"sketchup|revit|corona|vray|v-ray|archviz|archiviz|maxtree|"
    r"aid[_\s-]*inspire|hdir|hd[_\s-]*dir|hdri|pbr|texture|maxscript|\bmcg\b|"
    r"\b(?:app|apps|program|programs|plugin|plugins|script|scripts|course|courses|tutorial|tutorials|resource|resources|tool|tools)\b|"
    r"плагин|скрипт|курс|урок|текстур|софт|програм|"
    r"برامج|تطبيقات|دورات|كورس|سكربت|بلجن|إضافات|اضافات|"
    r"модел|сцен|мебел|стул|кресл|диван|интерьер|"
    r"модел|сцен|мебл|стілец|інтер'єр|"
    r"موديل|مودل|مشاهد|اثاث|أثاث|كرسي|ماكس|معمار|رويت|"
    r"فمیلی|مدل|صحنه|مبلمان", re.I)
ARCHIVE = re.compile(r"\.(zip|rar|7z)(?:\.\d+)?$", re.I)
PROMPT = None


def prompt(label, secret=False):
    if PROMPT is not None:
        return PROMPT(label, secret)
    return getpass.getpass(label) if secret else input(label)


def utc_now():
    return datetime.now(timezone.utc).isoformat()


def normalize_display_name(value):
    # Match only case and whitespace differences, never guessed usernames/URLs.
    return " ".join(str(value or "").split()).casefold()


def registry_candidate_names(path=None):
    """Use only observed display names in the site's explicit channel registry."""
    registry = Path(path) if path else ROOT / "dist" / "channels.json"
    if not registry.is_file():
        return set()
    data = json.loads(registry.read_text("utf-8-sig"))
    rows = data.get("channels", []) if isinstance(data, dict) else data
    return {normalize_display_name(row["name"]) for row in rows
            if isinstance(row, dict) and isinstance(row.get("name"), str) and row["name"].strip()}


def is_candidate_display_name(name, registry_names):
    return bool(TERMS.search(name or "")) or normalize_display_name(name) in registry_names


def public_channel_username(value):
    """Accept only a literal HTTPS public channel URL, never invite/post links."""
    parsed = urlparse(str(value).strip())
    if (parsed.scheme != "https" or parsed.netloc.casefold() != "t.me" or
            parsed.query or parsed.fragment or parsed.params):
        raise ValueError("Use an exact public channel URL such as https://t.me/channel_name")
    path = parsed.path.strip("/")
    if not re.fullmatch(r"[A-Za-z][A-Za-z0-9_]{3,63}", path):
        raise ValueError("Only a public channel username URL is supported, not an invite or post URL")
    if path.casefold() in {"joinchat", "addlist", "addstickers", "proxy", "share", "login", "boost", "s", "c"}:
        raise ValueError("This is a Telegram action URL, not a public channel")
    return path


def entity_has_username(entity, username):
    actual = {str(getattr(entity, "username", "") or "").casefold()}
    actual.update(str(row.username).casefold() for row in getattr(entity, "usernames", None) or []
                  if getattr(row, "active", False))
    return username.casefold() in actual


async def join_explicit_public_channels(client, errors, urls):
    """Optional owner-driven joins; normal discovery never calls this."""
    from telethon.tl.functions.channels import GetParticipantRequest, JoinChannelRequest
    from telethon.tl.types import Channel

    joined_ids = set()
    for supplied in urls:
        username = public_channel_username(supplied)
        entity = await guarded(lambda: client.get_entity(username), errors)
        if (not isinstance(entity, Channel) or not getattr(entity, "broadcast", False) or
                not entity_has_username(entity, username)):
            print(f"Skipped https://t.me/{username}: did not resolve to that public broadcast channel.")
            continue
        if getattr(entity, "noforwards", False):
            print(f"Skipped https://t.me/{username}: protected content; no join or export attempted.")
            continue
        try:
            await guarded(lambda: client(GetParticipantRequest(entity, "me")), errors)
            joined_ids.add(raw_channel_id(entity.id))
            print(f"Already joined: {entity.title} — https://t.me/{username}")
            continue
        except errors.UserNotParticipantError:
            pass
        # The exact URL is resolved above and its identity is visible before any
        # membership mutation. No queued/weekly discovery automatically joins.
        print(f"Public channel: {entity.title} — https://t.me/{username}")
        answer = prompt(f"Type JOIN {username} to join this exact channel, or press Enter to skip: ")
        if answer.strip() != f"JOIN {username}":
            print("Join skipped.")
            continue
        try:
            await guarded(lambda: client(JoinChannelRequest(entity)), errors)
            # Confirm actual membership; a pending approval request is not joined.
            await guarded(lambda: client(GetParticipantRequest(entity, "me")), errors)
            joined_ids.add(raw_channel_id(entity.id))
            print(f"Joined: https://t.me/{username}")
        except errors.RPCError as exc:
            print(f"Join not confirmed: {type(exc).__name__}; no retry or alternate account used.")
    return joined_ids


def atomic_json(path, value):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_suffix(path.suffix + ".tmp")
    temp.write_text(json.dumps(value, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(temp, path)


def raw_channel_id(value):
    """Require raw MTProto positive channel IDs; reject Bot API marked IDs."""
    result = int(value)
    if result <= 0:
        raise ValueError("Use positive raw channel IDs from discovery, not -100 IDs")
    return result


def message_link(channel, message_id):
    mid = int(message_id)
    if mid <= 0:
        raise ValueError("Message ID must be positive")
    username = channel.get("username")
    if username:
        if not re.fullmatch(r"[a-zA-Z0-9_]+", username):
            raise ValueError("Invalid channel username")
        return f"https://t.me/{username}/{mid}"
    return f"https://t.me/c/{raw_channel_id(channel['id'])}/{mid}"


def utf16_slice(text, offset, length):
    """Telegram entity offsets are UTF-16 code units, not Python positions."""
    return text.encode("utf-16-le")[offset * 2:(offset + length) * 2].decode("utf-16-le")


def entity_records(message):
    text = getattr(message, "message", None) or ""
    rows = []
    for entity in getattr(message, "entities", None) or []:
        kind = type(entity).__name__
        if kind not in {"MessageEntityTextUrl", "MessageEntityUrl", "MessageEntityHashtag"}:
            continue
        try:
            label = utf16_slice(text, entity.offset, entity.length)
        except (UnicodeError, AttributeError):
            continue
        row = {"type": {"MessageEntityTextUrl": "text_link", "MessageEntityUrl": "link",
                        "MessageEntityHashtag": "hashtag"}[kind], "text": label}
        if kind == "MessageEntityTextUrl":
            row["href"] = entity.url
        elif kind == "MessageEntityUrl":
            row["href"] = label
        rows.append(row)
    return rows


def metadata(message, channel):
    date = getattr(message, "date", None)
    row = {"id": int(message.id), "type": "service" if getattr(message, "action", None) else "message",
           "date": date.isoformat() if date else "", "text": getattr(message, "message", None) or "",
           "text_entities": entity_records(message), "source": message_link(channel, message.id)}
    if getattr(message, "grouped_id", None):
        row["grouped_id"] = str(message.grouped_id)
    if getattr(message, "reply_to_msg_id", None):
        row["reply_to_message_id"] = int(message.reply_to_msg_id)
    document = getattr(message, "document", None)
    if document:
        for attr in getattr(document, "attributes", []):
            if hasattr(attr, "file_name"):
                row["file_name"] = str(attr.file_name)
                row["file"] = "(File not downloaded. Metadata only.)"
                row["file_size"] = int(document.size)
                row["resource_file_kind"] = "archive" if ARCHIVE.search(row["file_name"]) else Path(row["file_name"]).suffix.lower().lstrip(".") or "file"
                break
    return row


def open_database(path):
    db = sqlite3.connect(path)
    db.execute("PRAGMA journal_mode=WAL")
    db.execute("CREATE TABLE IF NOT EXISTS messages (id INTEGER PRIMARY KEY, body TEXT NOT NULL, pending_photo INTEGER NOT NULL DEFAULT 0)")
    db.execute("CREATE TABLE IF NOT EXISTS state (key TEXT PRIMARY KEY, value TEXT NOT NULL)")
    db.commit()
    return db


def database_value(db, key, fallback=None):
    row = db.execute("SELECT value FROM state WHERE key=?", (key,)).fetchone()
    return json.loads(row[0]) if row else fallback


def save_state(db, key, value):
    db.execute("INSERT OR REPLACE INTO state(key,value) VALUES(?,?)", (key, json.dumps(value)))
    db.commit()


def save_message(db, row, pending_photo=False):
    db.execute("INSERT OR REPLACE INTO messages VALUES(?,?,?)",
               (row["id"], json.dumps(row, ensure_ascii=False), int(pending_photo)))
    db.commit()  # each durable row is also the restart checkpoint


def export_snapshot(db, folder, channel, status):
    data = {"name": channel["name"], "type": "public_channel" if channel.get("username") else "private_channel",
            "id": raw_channel_id(channel["id"]), "messages": [],
            "collector": {"status": status, "exportedAt": utc_now(), "scope": "photos_and_message_metadata_only",
                          "snapshotMaxMessageId": database_value(db, "snapshot_max_id", 0)}}
    # Stream instead of building a million-message JSON document in RAM.
    destination = folder / "result.json"
    temporary = folder / "result.json.tmp"
    with temporary.open("w", encoding="utf-8") as handle:
        prefix = json.dumps({k: v for k, v in data.items() if k != "messages"}, ensure_ascii=False)
        handle.write(prefix[:-1] + ',"messages":[')
        first = True
        for (body,) in db.execute("SELECT body FROM messages ORDER BY id"):
            if not first:
                handle.write(",")
            handle.write(body)
            first = False
        handle.write("]}")
    os.replace(temporary, destination)


async def telegram_wait(seconds):
    # This is an unattended collector's required server-directed wait, not a
    # strategy for bypassing rate limits. There is only one API worker.
    remaining = max(0, int(seconds)) + 1
    print(f"Telegram requested a wait of {remaining} seconds; collection is paused.", flush=True)
    while remaining:
        step = min(60, remaining)
        await asyncio.sleep(step)
        remaining -= step


async def guarded(factory, errors):
    while True:
        try:
            return await factory()
        except errors.FloodWaitError as exc:
            await telegram_wait(exc.seconds)


async def download_photo(client, errors, message, folder):
    destination = folder / "photos" / f"{message.id}.jpg"
    if destination.is_file() and destination.stat().st_size > 0:
        return destination.relative_to(folder).as_posix(), False
    destination.parent.mkdir(parents=True, exist_ok=True)
    temporary = folder / "photos" / f"{message.id}.partial.jpg"
    try:
        # Called only for actual Telegram Photo media: never downloads archives,
        # video, thumbnails embedded in documents, executables or profile photos.
        saved = await guarded(lambda: client.download_media(message, file=str(temporary)), errors)
        if not saved or not Path(saved).is_file() or not Path(saved).stat().st_size:
            return "(Photo unavailable)", True
        os.replace(saved, destination)
        return destination.relative_to(folder).as_posix(), False
    except errors.RPCError as exc:
        # Names only: exception messages can contain user/account data.
        print(f"Photo {message.id}: {type(exc).__name__}; marked unavailable.", flush=True)
        return "(Photo unavailable)", True


async def collect_channel(client, errors, entity, channel, data_dir, preview_delay):
    folder = data_dir / "exports" / str(channel["id"])
    folder.mkdir(parents=True, exist_ok=True)
    if getattr(entity, "noforwards", False):
        channel.update(status="Protected content skipped", notes="Channel content protection is enabled. No export attempted.")
        return
    db = open_database(folder / "checkpoint.sqlite3")
    previous_count = db.execute("SELECT COUNT(*) FROM messages").fetchone()[0]
    previous_photos = sum(1 for (body,) in db.execute("SELECT body FROM messages")
                          if json.loads(body).get("photo_status") == "downloaded")
    status = "Partial"
    try:
        latest = await guarded(lambda: client.get_messages(entity, limit=1), errors)
        snapshot = latest[0].id if latest else 0
        save_state(db, "snapshot_max_id", snapshot)
        channel.update(status="Collecting", snapshotMaxMessageId=snapshot)
        # Retry photos missing from interrupted downloads before moving ahead.
        pending_ids = [r[0] for r in db.execute("SELECT id FROM messages WHERE pending_photo=1 ORDER BY id")]
        for start in range(0, len(pending_ids), 100):
            ids = pending_ids[start:start + 100]
            found = await guarded(lambda: client.get_messages(entity, ids=ids), errors)
            for mid, message in zip(ids, found):
                if message is None:
                    old = json.loads(db.execute("SELECT body FROM messages WHERE id=?", (mid,)).fetchone()[0])
                    old["photo_status"] = "message_deleted_or_inaccessible"
                    save_message(db, old, False)
                elif getattr(message, "photo", None) and not getattr(message, "noforwards", False):
                    row = metadata(message, channel)
                    row["photo"], pending = await download_photo(client, errors, message, folder)
                    row["photo_status"] = "unavailable" if pending else "downloaded"
                    save_message(db, row, pending)
                    await asyncio.sleep(preview_delay)
        checkpoint = db.execute("SELECT COALESCE(MAX(id),0) FROM messages").fetchone()[0]
        while checkpoint < snapshot:
            try:
                async for message in client.iter_messages(entity, min_id=checkpoint, max_id=snapshot + 1,
                                                          reverse=True, wait_time=2):
                    row = metadata(message, channel)
                    pending = False
                    if getattr(message, "noforwards", False):
                        row = {"id": int(message.id), "type": "message", "date": row["date"],
                               "text": "", "photo_status": "protected_content_skipped"}
                    elif getattr(message, "photo", None) and not getattr(message, "action", None):
                        row["photo"], pending = await download_photo(client, errors, message, folder)
                        row["photo_status"] = "unavailable" if pending else "downloaded"
                        await asyncio.sleep(preview_delay)
                    save_message(db, row, pending)
                    checkpoint = row["id"]
                    count = db.execute("SELECT COUNT(*) FROM messages").fetchone()[0]
                    if count % 100 == 0:
                        export_snapshot(db, folder, channel, "partial")
                        print(f"{channel['name']}: {count} messages indexed, through message {checkpoint}.", flush=True)
                break
            except errors.FloodWaitError as exc:
                export_snapshot(db, folder, channel, "rate_limit_wait")
                await telegram_wait(exc.seconds)
        missing = db.execute("SELECT COUNT(*) FROM messages WHERE pending_photo=1").fetchone()[0]
        count = db.execute("SELECT COUNT(*) FROM messages").fetchone()[0]
        photos = sum(1 for (body,) in db.execute("SELECT body FROM messages") if json.loads(body).get("photo_status") == "downloaded")
        status = "History indexed; some photos unavailable" if missing else "Snapshot collected"
        channel.update(status=status, messages=count, previews=photos, unavailablePhotos=missing,
                       newMessages=count - previous_count, newPreviews=photos - previous_photos,
                       notes="All API-accessible history through this snapshot; archives remain in Telegram.",
                       full_history=True, checkedAt=utc_now(), exportedAt=utc_now(), exportDirectory=str(folder))
    except (errors.ChannelPrivateError, errors.ChatAdminRequiredError):
        channel.update(status="Inaccessible", notes="The signed-in account cannot read this channel history.")
    except errors.RPCError as exc:
        channel.update(status="Partial: " + type(exc).__name__, notes="Checkpoint retained; rerun to resume.")
    finally:
        export_snapshot(db, folder, channel, channel.get("status", status))
        db.close()


def read_selection(path):
    data = json.loads(Path(path).read_text("utf-8-sig"))
    rows = data.get("channels", []) if isinstance(data, dict) else data
    return {raw_channel_id(row["id"]) for row in rows if row.get("selected", False)}


async def run(args):
    local_packages = ROOT / ".telegram-collector" / "packages"
    if local_packages.is_dir():
        sys.path.insert(0, str(local_packages))
    try:
        from telethon import TelegramClient, errors
        from telethon.tl.types import Channel
    except ImportError:
        raise SystemExit("Telethon is not installed. Follow scripts/TELEGRAM_COLLECTOR.md locally first.")
    if not args.gui and not sys.stdin.isatty():
        raise SystemExit("Run locally in your own interactive terminal; do not enter login codes through an agent.")
    data_dir = Path(args.data_dir).expanduser().resolve()
    dist = (ROOT / "dist").resolve()
    if data_dir == dist or dist in data_dir.parents:
        raise SystemExit("Private collector data must stay outside dist/ and must never be published.")
    data_dir.mkdir(parents=True, exist_ok=True)
    print("This uses a NEW local Telegram session. It never reads Telegram Desktop credentials.")
    print("The session is a login credential; keep its data folder private and outside cloud sharing.")
    api_id = prompt("Your own Telegram API ID (my.telegram.org): ").strip()
    api_hash = prompt("Your own Telegram API hash (hidden, not saved): ", True).strip()
    if not api_id.isdigit() or not re.fullmatch(r"[a-fA-F0-9]{32}", api_hash):
        raise SystemExit("API ID/hash format is invalid; no login attempted.")
    client = TelegramClient(str(data_dir / "owner"), int(api_id), api_hash,
                            device_model="Narrative local preview collector", app_version="1.0",
                            flood_sleep_threshold=60, request_retries=5, receive_updates=False)
    await client.connect()
    try:
        if not await client.is_user_authorized():
            print("Sign in yourself below. Collection sends no messages, bot commands, invitations or uploads.")
            phone = prompt("Telegram phone number, including country code: ").strip()
            await client.send_code_request(phone)
            try:
                await client.sign_in(phone=phone, code=prompt("Telegram login code (hidden): ", True).strip())
            except errors.SessionPasswordNeededError:
                await client.sign_in(password=prompt("Telegram two-step password (hidden): ", True))
        candidates, entities = [], {}
        observed_names = registry_candidate_names()
        extras = {raw_channel_id(x) for x in args.include_id}
        if args.join_public:
            extras.update(await join_explicit_public_channels(client, errors, args.join_public))
        selected_ids = read_selection(args.collect_selected) if args.collect_selected else set()
        async for dialog in client.iter_dialogs():
            entity = dialog.entity
            if not isinstance(entity, Channel) or not getattr(entity, "broadcast", False) or getattr(entity, "left", False):
                continue  # no users, bots, personal chats, groups or unjoined channels
            cid = raw_channel_id(entity.id)
            candidate = is_candidate_display_name(dialog.name, observed_names) or cid in extras or cid in selected_ids
            if not candidate:
                continue
            channel = {"id": str(cid), "name": dialog.name, "username": entity.username or "",
                       "selected": cid in selected_ids if args.collect_selected else True,
                       "status": "Protected content skipped" if getattr(entity, "noforwards", False) else "Pending collection",
                       "linkAccess": "public" if entity.username else "Telegram membership required"}
            if not entity.username:
                channel["private_link_id"] = str(cid)
            candidates.append(channel)
            entities[cid] = entity
        discovery = data_dir / "channels_manifest.json"
        manifest = {"updatedAt": utc_now(), "discovery": "Joined broadcast channels matching multilingual model/scene/resource/Revit terms, observed display names from dist/channels.json, or explicit selected IDs. Display names use case/whitespace normalization only. Candidate names do not prove content, file compatibility or usage rights.",
                    "channels": candidates}
        atomic_json(discovery, manifest)
        print(f"Found {len(candidates)} candidate joined channels. Manifest: {discovery}")
        if not args.collect_selected:
            print("Discovery complete. Review selected flags, then rerun with --collect-selected PATH.")
            return
        unavailable = sorted(selected_ids - set(entities))
        if unavailable:
            print(f"{len(unavailable)} selected channels are no longer joined/accesssible; skipped.")
        for channel in candidates:
            if not channel["selected"]:
                continue
            await collect_channel(client, errors, entities[int(channel["id"])], channel, data_dir, args.preview_delay)
            manifest["updatedAt"] = utc_now()
            atomic_json(discovery, manifest)
        print("Selected-channel pass finished. Inspect manifest statuses; this is not a claim that all Telegram models exist here.")
    finally:
        await client.disconnect()


def launch_gui(args):
    """Owner-driven local UI. Login values stay in memory, outside agent tools."""
    import queue
    import threading
    import tkinter as tk
    from tkinter import messagebox, simpledialog, ttk

    global PROMPT
    events = queue.Queue()
    window = tk.Tk()
    window.title("Narrative · Local Telegram collector")
    window.geometry("850x670")
    window.minsize(650, 500)
    frame = ttk.Frame(window, padding=18)
    frame.pack(fill="both", expand=True)
    ttk.Label(frame, text="Telegram model & resource library", font=("Segoe UI", 18, "bold")).pack(anchor="w")
    ttk.Label(frame, text="1. Sign in and discover joined channels.  2. Select channels.  3. Collect previews.", wraplength=790).pack(anchor="w", pady=(6, 12))
    ttk.Label(frame, text="Local export only. No ZIP downloads, messages sent, uploads, website publication or new channel joins.", wraplength=790).pack(anchor="w")
    ttk.Label(frame, text="A private login session is saved in .telegram-collector. Keep that folder out of shared drives.", wraplength=790).pack(anchor="w", pady=(3, 12))
    buttons = ttk.Frame(frame)
    buttons.pack(fill="x", pady=(0, 12))
    discover = ttk.Button(buttons, text="Sign in & discover channels")
    discover.pack(side="left")
    collect = ttk.Button(buttons, text="Collect selected channels", state="disabled")
    collect.pack(side="left", padx=8)
    status = ttk.Label(frame, text="Not connected. Obtain your own API ID/hash at my.telegram.org first.", wraplength=790)
    status.pack(anchor="w", pady=(0, 8))
    selection = tk.Listbox(frame, selectmode="extended", exportselection=False, height=12)
    selection.pack(fill="both", expand=True)
    ttk.Label(frame, text="Ctrl-click to change selection. Protected channels are skipped. Stop with the button below; checkpoints remain.", wraplength=790).pack(anchor="w", pady=8)
    log = tk.Text(frame, height=9, state="disabled", wrap="word")
    log.pack(fill="both", expand=True)
    stop = ttk.Button(frame, text="Stop collection", state="disabled")
    stop.pack(anchor="e", pady=(10, 0))
    active = {"thread": None, "loop": None, "task": None, "rows": [], "stopping": False}

    def gui_prompt(label, secret):
        response = queue.Queue(maxsize=1)
        events.put(("prompt", label, secret, response))
        answer = response.get()
        if answer is None:
            raise KeyboardInterrupt()
        return answer

    class Output:
        def write(self, value):
            if value:
                events.put(("log", value))
        def flush(self):
            pass

    def finish():
        discover.configure(state="normal")
        collect.configure(state="normal" if active["rows"] else "disabled")
        stop.configure(state="disabled")
        active["thread"] = None
        active["loop"] = None
        active["task"] = None

    def worker():
        global PROMPT
        previous_out, previous_err = sys.stdout, sys.stderr
        PROMPT = gui_prompt
        sys.stdout = sys.stderr = Output()
        loop = asyncio.new_event_loop()
        active["loop"] = loop
        asyncio.set_event_loop(loop)
        task = loop.create_task(run(args))
        active["task"] = task
        try:
            loop.run_until_complete(task)
        except (KeyboardInterrupt, asyncio.CancelledError):
            events.put(("log", "Stopped. Message checkpoints and downloaded previews are retained.\n"))
        except BaseException as exc:
            # The exception text is deliberately omitted to prevent credential leakage.
            events.put(("log", f"Stopped: {type(exc).__name__}. Check dependency and connection instructions.\n"))
        finally:
            loop.run_until_complete(loop.shutdown_asyncgens())
            loop.close()
            PROMPT = None
            sys.stdout, sys.stderr = previous_out, previous_err
            events.put(("done",))

    def start(collection=False):
        if active["thread"]:
            return
        if not collection and not messagebox.askokcancel("Local Telegram sign-in", "You will sign in to a new local Telegram client session. Enter API credentials and login codes only in the local prompts. The session grants this local client access to your account. Continue?", parent=window):
            return
        args.collect_selected = None
        if collection:
            chosen = set(selection.curselection())
            if not chosen:
                messagebox.showinfo("Choose channels", "Select at least one channel.", parent=window)
                return
            reviewed = []
            for index, channel in enumerate(active["rows"]):
                reviewed.append({**channel, "selected": index in chosen})
            path = Path(args.data_dir).expanduser().resolve() / "selection.json"
            atomic_json(path, {"channels": reviewed})
            args.collect_selected = path
        discover.configure(state="disabled")
        collect.configure(state="disabled")
        stop.configure(state="normal")
        status.configure(text="Working locally. Keep this window open; large histories can take hours.")
        active["thread"] = threading.Thread(target=worker, daemon=True)
        active["thread"].start()

    def stop_work():
        if active["loop"] and active["task"]:
            active["loop"].call_soon_threadsafe(active["task"].cancel)

    def close_window():
        if active["thread"]:
            if not messagebox.askokcancel("Stop collector", "Stop now? Completed message checkpoints will remain for resuming.", parent=window):
                return
            stop_work()
            active["stopping"] = True
            status.configure(text="Stopping and saving the current checkpoint…")
        else:
            window.destroy()

    def poll():
        try:
            while True:
                event = events.get_nowait()
                if event[0] == "prompt":
                    _, label, secret, response = event
                    answer = simpledialog.askstring("Local Telegram sign-in", label, parent=window, show="*" if secret else None)
                    response.put(answer)
                elif event[0] == "log":
                    log.configure(state="normal")
                    log.insert("end", event[1])
                    log.see("end")
                    log.configure(state="disabled")
                elif event[0] == "done":
                    manifest = Path(args.data_dir).expanduser().resolve() / "channels_manifest.json"
                    if manifest.exists():
                        data = json.loads(manifest.read_text("utf-8"))
                        active["rows"] = data.get("channels", [])
                        selection.delete(0, "end")
                        for channel in active["rows"]:
                            selection.insert("end", f"{channel['name']} — {channel.get('status', 'Pending')}")
                        for index, channel in enumerate(active["rows"]):
                            if channel.get("selected", False) and channel.get("status") != "Protected content skipped":
                                selection.selection_set(index)
                        status.configure(text=f"{len(active['rows'])} candidate joined channels. Review selection and statuses before collecting.")
                    finish()
                    if active["stopping"]:
                        window.destroy()
                        return
        except queue.Empty:
            pass
        window.after(100, poll)

    discover.configure(command=lambda: start(False))
    collect.configure(command=lambda: start(True))
    stop.configure(command=stop_work)
    window.protocol("WM_DELETE_WINDOW", close_window)
    window.after(100, poll)
    window.mainloop()


def self_test():
    import tempfile
    from types import SimpleNamespace
    assert message_link({"id": "123456", "username": "example"}, 42) == "https://t.me/example/42"
    assert message_link({"id": "123456"}, 42) == "https://t.me/c/123456/42"
    try:
        raw_channel_id(-100123456)
    except ValueError:
        pass
    else:
        raise AssertionError("Bot API ID was accepted")
    assert utf16_slice("🪑 https://example.com", 3, 19) == "https://example.com"
    assert TERMS.search("3D scene library") and TERMS.search("Мебель модели") and TERMS.search("أثاث موديلات")
    assert not TERMS.search("Family photographs")
    assert all(TERMS.search(name) for name in ["AID_Inspire", "CG plugins", "Maxscripts/MCG", "CG Courses", "Revit HDIR", "HDIR"])
    assert public_channel_username("https://t.me/AID_Inspire") == "AID_Inspire"
    for rejected in ["@AID_Inspire", "http://t.me/AID_Inspire", "https://t.me/+invite", "https://t.me/channel/12",
                     "https://example.com/channel", "https://t.me/channel?start=1", "https://t.me/12345"]:
        try:
            public_channel_username(rejected)
        except ValueError:
            pass
        else:
            raise AssertionError("Unsafe/non-public URL accepted")
    assert entity_has_username(SimpleNamespace(username="AID_Inspire", usernames=None), "aid_inspire")
    observed = {normalize_display_name(name) for name in ["Nook Studio", "AAA | Library", "Maxfile", "Meros_design"]}
    assert is_candidate_display_name(" Nook   STUDIO ", observed)
    assert is_candidate_display_name("AAA | Library", observed)
    assert is_candidate_display_name("maxfile", observed)
    assert is_candidate_display_name("Meros_design", observed)
    assert not is_candidate_display_name("NookStudio", observed)  # no invented alias
    assert not is_candidate_display_name("AAA Library", observed)  # punctuation stays exact
    now = datetime.now(timezone.utc)
    msg = SimpleNamespace(id=9, date=now, message="Chair 123", entities=[], action=None,
                          document=SimpleNamespace(size=50, attributes=[SimpleNamespace(file_name="chair.rar")]))
    row = metadata(msg, {"id": "123456", "username": "example"})
    assert row["file_name"] == "chair.rar" and "not downloaded" in row["file"]
    assert "photo" not in row
    test_root = ROOT / ".telegram-collector" / "offline-tests"
    test_root.mkdir(parents=True, exist_ok=True)
    # All temporary test files are confined to the ignored local data folder.
    assert test_root.resolve().is_relative_to(ROOT.resolve())
    with tempfile.TemporaryDirectory(dir=test_root) as temporary:
        folder = Path(temporary)
        atomic_json(folder / "registry.json", {"channels": [{"name": "Nook Studio"}, {"id": "legacy", "name": "AAA | Library"}, {"name": "Nook Studio"}]})
        assert registry_candidate_names(folder / "registry.json") == {"nook studio", "aaa | library"}
        db = open_database(folder / "checkpoint.sqlite3")
        save_message(db, row, True)
        save_message(db, row, False)
        assert db.execute("SELECT COUNT(*) FROM messages").fetchone()[0] == 1
        export_snapshot(db, folder, {"id": "123456", "name": "Example", "username": "example"}, "partial")
        result = json.loads((folder / "result.json").read_text("utf-8"))
        assert result["messages"][0]["file_name"] == "chair.rar" and result["collector"]["status"] == "partial"
        db.close()
        class FakeErrors:
            class RPCError(Exception):
                pass
            class ChannelPrivateError(RPCError):
                pass
            class ChatAdminRequiredError(RPCError):
                pass
            class FloodWaitError(RPCError):
                pass

        class FakeClient:
            latest = 2
            observed_min_ids = []

            async def get_messages(self, entity, limit=None, ids=None):
                assert ids is None  # this test has no failed-photo retry queue
                return [SimpleNamespace(id=self.latest)]

            async def iter_messages(self, entity, min_id, max_id, reverse, wait_time):
                assert reverse is True and wait_time >= 1
                self.observed_min_ids.append(min_id)
                for mid in range(min_id + 1, max_id):
                    yield SimpleNamespace(id=mid, date=now, message=f"Resource {mid}", entities=[], action=None,
                                          document=None, photo=None, noforwards=False)

        async def incremental_check():
            fake = FakeClient()
            channel = {"id": "654321", "name": "Resource example", "username": "resource_example"}
            entity = SimpleNamespace(noforwards=False)
            await collect_channel(fake, FakeErrors, entity, channel, folder, 0.2)
            assert channel["newMessages"] == 2
            fake.latest = 3
            await collect_channel(fake, FakeErrors, entity, channel, folder, 0.2)
            assert channel["newMessages"] == 1 and fake.observed_min_ids == [0, 2]
            await collect_channel(fake, FakeErrors, entity, channel, folder, 0.2)
            assert channel["newMessages"] == 0 and channel["full_history"] is True
        asyncio.run(incremental_check())
    print("Offline collector checks passed: links, UTF-16 captions, model/resource/registry discovery, explicit join URL validation, archive metadata, checkpoint dedup, incremental reruns, snapshot JSON.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data-dir", default=str(ROOT / ".telegram-collector"))
    parser.add_argument("--include-id", action="append", default=[], help="Explicit positive channel ID already in your joined dialogs")
    parser.add_argument("--join-public", action="append", default=[], metavar="HTTPS_URL",
                        help="Optional exact public t.me channel URL; resolve and require owner confirmation before joining. Default: never join.")
    parser.add_argument("--collect-selected", type=Path, help="Reviewed channels_manifest.json; without this option only discovers")
    parser.add_argument("--preview-delay", type=float, default=0.4, help="Minimum delay between photo requests, at least 0.2 seconds")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--gui", action="store_true", help="Open the owner-operated local sign-in and collection interface")
    args = parser.parse_args()
    if args.self_test:
        self_test()
        return
    if args.preview_delay < 0.2:
        parser.error("--preview-delay must be at least 0.2; do not evade Telegram rate limits")
    for supplied in args.join_public:
        try:
            public_channel_username(supplied)
        except ValueError as exc:
            parser.error(str(exc))
    if args.gui and args.join_public:
        parser.error("--join-public is an explicit interactive CLI operation, not an automatic GUI/background action")
    if args.gui:
        launch_gui(args)
        return
    try:
        asyncio.run(run(args))
    except KeyboardInterrupt:
        print("Stopped. Committed message checkpoints are retained. Rerun to resume.")
    except Exception as exc:
        print(f"Stopped: {type(exc).__name__}. Checkpoints retained; no credential details printed.", file=sys.stderr)
        raise SystemExit(1)


if __name__ == "__main__":
    main()
