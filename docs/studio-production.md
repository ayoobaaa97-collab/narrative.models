# Narrative production workspace

The public website has five areas: Moodboard, Models, SketchUp, 3ds Max and Revit. Production uses the same IndexedDB project as the moodboard, including stable room, element and catalogue identifiers. Existing boards are extended lazily and remain compatible with board backups.

SketchUp registers source file metadata, source units, optional local path and design revision. The 3ds Max area records renderer, materials, lighting and camera briefs, plus local asset paths and source-rights confirmations. Revit records design approval and the working-drawing scope.

The browser prepares a JSON workflow handoff; it does not launch native applications, convert geometry, download catalogue archives, render, or generate BIM drawings. File inputs register names, sizes and modification dates only. Original CAD binaries must be supplied separately to the desktop assistant. No connector credentials or project files are sent to the public host.

Readiness is derived from current inputs. Native results are explicitly user-registered and not inspected by the website. Approval is bound to the current design snapshot and registered Max result. A changed room, selected asset, source metadata, units, revision or visualization brief makes previous results and approval stale. Drawing-scope changes invalidate the Revit result without invalidating the design approval. A restored backup becomes a new project and clears previous approvals and output records.

The exported manifest distinguishes blocked jobs from jobs awaiting desktop execution. A desktop executor must verify source paths and file contents, native app/renderer capabilities, licenses, scene scale and room mappings before edits. It must preserve source files, use separate native outputs, checkpoint completed actions, and check the current design approval before drawing production. File names and browser metadata are not verification of native contents or geometry.

Checks: `node scripts/check_studio_workspace.cjs` and `node scripts/check_studio_workflow.cjs`, plus the repository's existing Pages checks. Review responsive layouts and keyboard/input persistence through the browser.
