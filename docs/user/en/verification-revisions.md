# Verification and revisions

## Verification

- **Verify the project** (`check.project`, done): aggregates the project checks in a panel.
- **Verification settings** (`check.settings`, done): severity and activation of each rule. Each change forms an undo step.
- **Detect duplicate device tags** (`check.duplicate.tags`, done).
- **Export the verification report** (`check.export`, done): Excel, CSV, PDF and JSON (`lammecad-check/1`). A stale report is recalculated before export.

## Revisions

A revision is a named snapshot of the project.

- **Create a revision** (`project.revision.create`, done).
- **Revision list** (`project.revision.list`, done).
- **Compare revisions** (`project.revision.compare`, done): format `lammecad-diff/1`.
- **Restore a revision** (`project.revision.restore`, done): restoration in one undo step.
- **Delete a revision** (`project.revision.delete`, done).

## Extensions

- **Manage extensions** (`env.plugins.manage`, partial): declarative extensions (`lammecad-plugin/1`, `lammecad-rules/1`). An extension is approved by fingerprint; a modified extension is disabled.
- **No extension code is loaded.** See [Known limitations](limites.md).

## Limits

- **Repair the project** (`project.repair`, Check menu): looks for links pointing to a symbol or wire that no longer exists (terminal level, PLC channel, end or wire of a cable core), for example after the file was changed outside LammeCAD. Each fix is listed in the log; after confirmation the links are cleared in one undo step. Nothing else is changed (tags, addresses, numbers): other issues stay reported by the check.
- **Event log** (`help.log.open`, Help menu): everything shown in the Log panel, plus unexpected errors, is also written to « events.log » (settings folder, `%APPDATA%\LammeCAD`), from one session to the next; past 2 MB the file becomes « events.1.log ». Useful for support.
- Merging revisions, ignoring a finding and overlaid graphical comparison are not available.
- The undo history is not persistent: after reopening, only the revision allows going back.
