# narrative.models — staff guide

**What it is.** The studio's library of models, full scenes, materials, HDRIs, Revit families, apps, courses and plugins. It indexes the *original source posts*: previews, captions, IDs and links. It does not store model files. Use it on the web or install the Windows app.

## Install (Windows 11, no administrator rights)
1. Run `narrative.models-1.0.0-win-x64-internal-unsigned-setup.exe`. The build is unsigned, so Windows SmartScreen may warn: choose **More info → Run anyway** only for the copy shared by the studio, and compare its SHA-256 against the `.sha256` file.
2. Open **narrative.models** from the Start menu. The first launch downloads the published catalogue (about 50 MB, roughly a minute). The reviewed base catalogue can be browsed before the shared library finishes importing.
3. **Upgrades:** run the newer installer. Your projects, notes and favourites are kept.
4. **Uninstall:** go to *Settings → Apps → narrative.models → Uninstall*. You'll be asked whether to also erase your workspace; the default is **No**. Export a backup first if in doubt.

## Browse and search
- Choose a type in the left rail. The **Category** list then shows only the choices valid for that type.
- Search with **Ctrl+F** (or `/` on the web). Search covers names, model IDs, captions, archive filenames and tags, in English, Arabic and Russian (for example كرسي or диван).
- Filter by channel and material, or open **More filters** for renderer, room, review status and source availability. Sort by newest or by name, and switch between comfortable and compact density.
- A card's link is the action the evidence supports: **Open archive post**, **View preview post**, **Open source post**, or **Open Fab listing**. An archive *filename* alone is not a download link.
- Links open in your browser. Some Telegram posts need channel membership.

## Details
The detail view shows the original images, category, the model ID (or "claimed", or "unavailable"), source channel and date, renderer, rooms, classification and its evidence, archive names, and the original caption. If the sources claim **different IDs**, ID copying is disabled on purpose. For apps and plugins, compatibility is shown only as the source states it; nothing has been installed or tested.

## Favourites and projects
- Use ♡ to save a favourite. Use **+** to add an item to the current project.
- In **Project** you can create and rename projects, set a project status, and set each item's quantity, status (Shortlisted / Approved / Alternative / Rejected) and note. **Export selection CSV** produces a CSV for the project.
- **Your review** and **Personal notes** in the detail view are private to your Windows account.
- If an item is withdrawn from a later release, it stays in your project as a *retained reference*.

## Moodboard and Models (website)

- Open **Moodboard**, create a project, and add rooms under their actual plan floor and label. Assemble the collage from image layers, add references and plans, and place the numbered markers for the element key.
- Choose **Send board to Models** to browse by room and numbered element. Open an asset and choose **Add to moodboard** to link it to that element and add it to the project's catalogue shortlist.
- Use **Print / save A3 PDF**, **Download web gallery**, or **Board backup** from the moodboard editor. Board drafts and uploaded images are held in this browser. The board backup includes uploaded images and can be restored as a separate copy.

## Moodboard PDF and image reader (website)
Use it to go from a moodboard or a reference image to library models.
1. Select **Moodboard** in the header and choose **Find models from a PDF or image**. Choose or drop a PDF, JPG or PNG. It is read inside your browser and never uploaded. Use **Create editable moodboard** to copy the room and element keys into a new draft.
2. Each page gives one zone: its number and name (for example *01 / Foyer*), floor and board type. The numbered **Material + Element Key** gives the zone's elements.
3. For every element you see:
   - its zone;
   - a close-up cut from the collage around its number;
   - its kind (Furniture, Lighting, Material / finish, Architectural idea…);
   - **Similar looking**: six records that look like the close-up, matched by image and nudged towards the element's own category;
   - the library category it belongs to, with the six closest records and **See all** for the whole category.
4. Each zone also suggests complete scenes for that type of room.
5. In **Add to project**, choose a project or create *NI_xxx · Moodboard*. Then use **+** on a record, or **Add best match per element to project**. Each item's project note records its zone and element, for example `NI_128 · 01 Foyer · 02 Oak console + bench`.
6. **Element schedule CSV** lists every element with its zone, category, top three category matches and top two visual matches.

**Images (JPG or PNG).** The whole image is searched straight away. To find one piece, such as a chair, a pendant or a stone, drag a box around it and choose **Find similar to the box**. Choose where to look (Models, Full scenes, Materials & textures, or Everything) and, optionally, type the zone, so that **+** writes it into the project note. Each search stays on the page, newest first.

Things to know:
- Category matches use the library's keyword rules on the moodboard's own words. **Similar looking** and image results compare pictures (CLIP image model) with every library preview. Neither checks size, brand or licence, so review each match before approving.
- The first image search downloads the image model and visual index once (about 130 MB), then the browser keeps them.
- Moodboards built on the studio template, with a numbered key on each page, read best. Other PDFs fall back to the page's caption and text.

## Backup, restore and moving PCs
**Backup & restore → Export workspace backup** writes a JSON file in the website's version 2 format. Restore merges it, keeps your existing items, and is safe to repeat. Web backups restore in the app and app backups restore on the web.

## Offline
Once the catalogue is installed, the app works offline from the last complete release, including previews you have viewed. Use **Project → Cache this project for offline use** before travelling. On a PC with no internet at first launch, a colleague can use **Backup & restore → Export catalogue snapshot**, and you then choose **Import catalogue snapshot…**.

## Updates
The studio publishes one release each week (Sunday morning, Bahrain time). The app checks weekly; a missed check runs at the next launch. Use **Refresh now** (F5) at any time. The footer shows the release ID and your last successful sync. Staff PCs only *read* releases: they never post, scrape channels or change the website.

## Quixel Megascans
**Collections → Quixel Megascans** lists the curated free listings. **Megascans seller on Fab** opens https://www.fab.com/sellers/Quixel%20Megascans and **Browse free Megascans on Fab** opens the free filter. The app keeps three states separate:
- **Free at last check** (with its date; the live listing is authoritative).
- **Studio account** (unknown unless you mark it).
- **On disk** (enabled only after you map an authorised local file that exists).

Get assets on Fab in your own browser and Epic account.
