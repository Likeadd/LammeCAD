# Complete electrical dossier

A dossier groups, in order: **cover page, contents, schematics, terminal strips, cables and wires, panel layout, bill of materials**. LammeCAD manages sheets (create, number, sort by section) and automatically produces the cover, the contents and the closing sheets; the PDF export follows the tree structure.

## Managing sheets

Commands of the Insert and Edit menus, and of the context menu of a sheet in the project explorer. Each one is **a single undo step**.

- **New sheet** (`folio.add`): a window offers the type — drawing sheets (multiwire schematic, single line, synoptic, layout, PLC, fluid, other) or generated sheets (cover page, sheet list, bill of materials, terminal plan, cable list, wire list) — then the name and position (at the end or after the active sheet).
- **Insert sheet before / after** (`folio.insert.before`, `folio.insert.after`): inserts next to the current sheet. The neighbouring number is taken if free; otherwise the following sheets are shifted by 1. The new sheet stays in the explicit section of its neighbour.
- **Duplicate sheet** (`folio.duplicate`): copies format, title block, section and content just after the sheet. Copied devices are new devices (device tags recalculated in case of conflict, as with paste). A **generated** sheet (dossier, tables) is not duplicated: it is regenerated.
- **Move sheet up / down** (`folio.move.up`, `folio.move.down`): swaps the sheet with its neighbour; free numbers (gaps) are kept.
- **Drag and drop in the explorer**: dragging a sheet onto another sheet places it at that location (after the target when moving down, before when moving up) **and files it in the target's section**; dragging it onto a section name puts it **at the end of that section**. Same numbering logic as move up / down (numbers remain those of the positions; in automatic mode, immediate renumbering), **a single undo step**. A drop that changes neither the place nor the section writes nothing.
- **Delete sheet** (`folio.delete`): deletes the sheet and its content (never the last sheet of the project).
- **Renumber sheets** (`folio.renumber`): numbers from 1 to n in the current order.

## Numbering

The **number** of a sheet is an integer (it is used for order, cross-references and printing). The **displayed number** (title block, explorer, contents, PDF bookmarks) is derived from it:

- **Prefix and digits**: in Project settings (`file.project.properties`), "Sheet numbering prefix" (e.g. `E-`) and "Sheet number digits" (0 to 4: 2 gives 01, 02…). Number 2 is displayed as "E-02".
- **From a sheet** (`folio.renumber.from`): gives the chosen sheet its number, then numbers the following ones with the step you want (100, 110, 120…). The previous sheets do not change; automatic numbering is then turned off.
- **Revision letter**: `folio.number.set` adds a suffix to the calculated number (sheet 2, suffix "a": "2a").
- **Free number**: the same dialog accepts a free displayed number ("Annex 1") that replaces the calculated number.
- **Mode**: "free" (default, historical behaviour: gaps are kept, `folio.renumber` renumbers on demand) or "automatic" (insertion, duplication, move and deletion renumber immediately from 1 to n in the same undo step).

The displayed number is used **everywhere**: title block, explorer, contents, PDF bookmarks, "Sheet list" report (column "N°"; the order number remains available in column "N° d'ordre"), **print footer**, **cross-reference texts** (under the coil, under the contacts, contact tables, potential cross-references, reports, I/O lists, terminal strip plans) and PDF links of cross-references. "Go to" accepts the displayed number (`E-02`, `2a`) and the location `/E-02.3`, as well as the order number (`2`, `/2.3`). The **calculation** of cross-references (sheet and column of the contact box) does not change: only the text changes. With the default numbering, the texts are identical to those before.

Wire numbers and device tags do not depend on the displayed number.

## Sections

The **section** of a sheet is: the one you give it (`folio.section.set`), otherwise that of its type (cover, schematics, terminal strips, panel layout, bill of materials), otherwise that of its group for a generated sheet (cables and wires, contents…). A free section ("Power", "Control") is filed among the schematics. Entering the name of a built-in section ("Terminal strips" / "Borniers") or a free name; empty restores the automatic section.

The project explorer groups sheets by section, in the dossier order; the contents has a "Section" column.

## Generating the dossier

"Reports" space of the rail (tiles "Complete dossier" and "Update dossier") and Reports menu.

- **Generate the dossier** (`report.dossier.generate`): choose the closing sheets wanted (terminal strip plans, bill of materials, cable list, wire tags) and the format. The **cover page** and the **contents** are always produced. A confirmation reminds you that **all** sheets are classified by section and renumbered from 1 to n. Existing panel layout sheets and schematics are included in the contents. Everything is **a single undo step**.
- **Sort the sheets of each section by displayed number** (option of the form, "No" by default): before the 1 to n numbering, drawn sheets of the same section are sorted by displayed number in **natural order** (2 before 10, `E-2` before `E-10`); generated sheets remain after. The sort reads the displayed number **before** renumbering: a number derived from the order (without free number) changes at each renumbering, so rerunning the sort may reorder a mix of free and calculated numbers; with free numbers, the result is stable.
- **Multi-level terminal strip plan**: a terminal with several levels occupies a **6 mm column per level**; wires, cores, cables and targets of each level are read in their column, under a "Level" line that gives the name of the level. A **bridge that changes page** is drawn up to the edge of the page (line and cross-reference `P1 → 2`), resumed at the edge of the next page (`← 1 P1`) and crossing the intermediate pages.
- **Update the dossier** (`report.dossier.update`): regenerates the already generated sheets (pages added or removed, new drawn sheets, new client, new date), reclassifies and renumbers. No write if the dossier is up to date.
- **Cover page**: project name, client, job, address, author, date of the day of generation, current revision index (if the revision table is not empty) and project description, taken from the project properties. The **logo** is that of the title block (the "full" title block displays one); the cover page does not redraw a logo.
- **Bill of materials**: one line per part, grouped by manufacturer then reference, with complete device tags, sheets, designation from the parts database, quantity (with "m" for parts sold by the metre). A part absent from the database is listed with "(article inconnu)" (unknown part); nothing is omitted (devices, terminals, cables, PLCs, panel layout elements, accessories). A symbol without a part is not hardware and does not appear.
- As with all generated sheets, the cover and the tables are **never overwritten if they have been modified by hand**: the operation is refused and the sheets are listed; they can be **detached** (they become ordinary sheets). A detached cover is no longer updated; "Generate the dossier" creates a new one.
- To generate only closing sheets **without** renumbering the drawn sheets, use the commands of [end-of-dossier sheets](rapports-catalogue.md#end-of-dossier-sheets).

## Variants

A **variant** is one version of the same cabinet: 4 kW or 7.5 kW, with or without an option. They all stay in a single project.

- **Create**: `variant.manage` (Revisions menu), then New variant. Duplicate takes over the absences and equipment of an existing variant.
- **Presence**: right-click a symbol, a wire or a sheet, then `variant.assign`. Without a setting, an item is present everywhere; an absent sheet takes its content with it.
- **Equipment**: `variant.article` gives the selected device other equipment, in the active variant only. The same tag keeps its common equipment elsewhere.
- **Choose**: the “Variant: …” button in the status bar, or the window. Absent items are dimmed on the sheets; they can still be selected.
- **What follows the active variant**: printing, PDF, DXF, XML, lists, bill of materials, generated sheets, cabinet checks and verification. The same tag used in two different variants is not a duplicate.
- **Compare**: the window shows the bill of materials differences between two variants and exports them.
- **Separate**: `variant.extract` writes a variant to its own project.
- **Title block**: the variable `VARIANTE` shows the name of the active variant.

Good to know:

- An item you draw, copy or duplicate is present everywhere until you set its presence.
- Sheet numbers do not change: a variant may have missing numbers. General renumbering by the generated sheets is then suspended.
- After changing variant, update the generated list sheets (Reports menu).
- The explorer, search and the content of cabinet views on screen always show the whole project.

## PDF export

The PDF export (`file.export.pdf`) with the "bookmarks" option produces a **Section › sheet** plan: one bookmark per section (cover page, contents, schematics, free sections, terminal strips, cables and wires, panel layout, bill of materials), in the dossier order, and under each one the sheets "3 – Motor control" (displayed number and title). Cross-reference links and the PDF/A option remain available.

PDF metadata: **title** = project name, **author** = project author, **subject** = client – job.

## Limits

- The "Sheet" columns of the other reports (wires, anomalies, cross-references) remain the integer order number (numeric sorting and filters).
- A PDF cross-reference link is recognised only if the displayed number cited is that of an exported sheet; two sheets with the same displayed number lead to the first one.
- Sorting by displayed number does not apply to generated sheets, which follow the drawn sheets of their section.
- A multi-level terminal strip plan holds fewer terminals per page (6 mm × number of levels per terminal); beyond 4 levels, the following levels are read in the 4th column.
