# Reports and parts catalogue

## Reports

- **Bill of materials** (`report.bom`, partial): grouping, totals, before/after comparison (`report.bom.compare`). An unknown price remains empty.
- **Report templates** (`report.run`, partial): 16 templates, including cables, terminals, I/O, wires and sheets.
- **Wiring and purchase lists** (`report.run`): priced purchase list by supplier, cables by location, cable types with total length, wiring list (one wire per line, both ends, sorted by wire number) and wire-marker labels (one label at each end).
- **Report definitions** (`report.definition.load`, partial): format `lammecad-report/1`. To create one without writing JSON: **Create a custom report** (`report.custom.create`). Choose the title and the data (components, wires, cables, terminals, I/O, bill of materials…), then the columns (comma-separated identifiers, prefilled with every field; « attr.nom » for an attribute), sorting, grouping and totals (sum of numeric columns). The report opens at once in the Reports window and can be saved to a file to be loaded in another project.
- **Insert a report into sheets** (`report.insert`, partial): a warning signals that text added by hand on a generated sheet is deleted on regeneration.
- **Export** (`report.export`): Excel (`.xlsx`, done) and CSV (done). Cells are protected against formula injection.

## End-of-dossier sheets

For a complete dossier (cover page, contents, classification by section, numbering 1 to n, hierarchical PDF bookmarks), see [Complete electrical dossier](dossier.md): `report.dossier.generate`.

"Reports" space of the rail (tiles "End-of-dossier sheets" (Fin de dossier) and "Update" (Mettre à jour)) and Reports menu.

- **Generate the end-of-dossier sheets** (`report.endfolios.generate`): choose the types, the location (at the end of the project, or after the sheet whose number is given) and the format (A3 landscape by default, A4, A2). The sheets carry the frame and title block of the project.
  - **Sheet list**: number, designation, type, revision of all sheets, generated sheets included.
  - **Terminal strip plan**: one per terminal strip, at a 6 mm pitch (60 terminals per A3 sheet). Rail (one box per level, numbers, "RES." for the spares, bridges connected by dots with a page cross-reference). Above (upstream) and below (downstream), four bands from the rail: wire number, core (number and colour), cable (brace: tag, type, cross-section) and cross-reference (target with its location "/sheet.column", vertical text of 2.5 mm; an unknown tag is written "—").
  - **Bill of materials**: one line per part (complete device tags on several lines, sheet, designation, reference, manufacturer, quantity), from the parts database.
  - **Cable list**: tag, type/cross-section, number of cores, length if known, origin, destination.
  - **Wire tags**: wire number, origin (the most upstream end of the schematic: sheet, column, row), destination, cross-section/colour, cable/core, sheet; "—" when the wire is not connected.
- Tables are spread over as many sheets as necessary; the header is repeated on each sheet.
- **Update the generated sheets** (`report.endfolios.update`): regenerates the sheets already generated without duplicating them (pages added or removed, new terminal strips, renumbered sheet numbers). A generation or an update is **a single undo step**; no write if everything is already up to date.
- Generated sheets are identified in the explorer by the gear icon. They are exported to PDF and printed like the other sheets; their content is not counted in the reports.
- **A generated sheet is never overwritten if it has been modified by hand** (content added, moved or deleted): the operation is refused and the sheets concerned are listed. The group can then be **detached**: its sheets become ordinary drawn sheets (kept as they are) and new sheets are generated.
- Numbering: **drawn sheets are never renumbered** (device tags and wire numbers `{F}` and cross-references remain correct). Generated sheets take free numbers: in the gap that follows the chosen sheet if it is large enough, otherwise at the end of the project (a message flags it). On update, each page keeps its number; added pages take the next free numbers. The format (A3, A4, A2) chosen at generation is kept on update.
- Limits: the levels of the same terminal share its connections (at most two targets per terminal, then "+n"); the sheet list is a simple table without revision columns A/B/C; a bridge that changes page has only a page cross-reference; no progress bar (about 1.5 s for 2,000 wires). Detaching a modified group: the sheet and its content keep their identifiers, the generated content moves to layer "0", and a new group is generated. The content of generated sheets is not affected by "Find and replace". No normative review; layout verified by raster rendering, not on screen.

## Data explorer

- **Data explorer** (`window.data.explorer`, done): lists, search, sort, double-click to open, bulk editing with preview.
- **Go to an element** (`window.goto`, Ctrl+G, done): by sheet number or by element.
- **Go to the linked element** (`window.goto.related`, Ctrl+Shift+G): from a symbol, a terminal, a terminal strip, a cable or a panel layout element, opens the other view of the same object (schematic, terminal strip, panel layout); a choice in a list if there are several.

## Parts catalogue

- The catalogue is a `.vlib` file. It contains 342 **fictitious** parts (prefix `DEMO-`) supplied as examples. They are not real manufacturer references.
- **Update the library** (`library.update`, partial): updates the project's references from the catalogue, after preview; a stale plan is refused. The symbol library is not affected.
- **Import a manufacturer catalogue (BMEcat)** (`catalog.import.bmecat`): reads a BMEcat 1.2 or 2005 file (ETIM included) as a stream, without DTD or external entity, bounded size. Choose the merge rule: *add only*, *update* (adds and merges, keeping local symbols, channels, prices and panel layout) or *replace* (overwrites entirely). "Analyse" displays the report (added, updated, unchanged, ignored with the reason, warnings). Imported parts carry `Statut = À VALIDER` (status: to be validated) and the ETIM class, the characteristics (name, value, unit) and the http(s) technical sheet. The family comes from the table `assets/etim/etim-classes-familles.json` (**shipped empty, to be completed and validated**; a class absent from the table leaves the family empty).
- The import is a **catalogue version**: file saved before writing, reversible by "Revert to a catalogue version" (not by Ctrl+Z).
- **CSV/Excel import**: any column can become a free characteristic (choice "Attribut:…" (Attribute:…) in the wizard); column "Articles associés" (Associated parts) in the format `[n*]RÉF; …`.
- **Associated parts**: *suggested* parts (e.g. contactor → auxiliary block), distinct from the accessories counted automatically. They appear in the part record (catalogue window) and in the properties card; when a part is assigned, LammeCAD offers to add them to the component's reference (hence to the bill of materials), in the same undo step.
- Catalogue writes do not go through the project's undo history.

### Choosing equipment

- **Double-click a symbol** (Select tool) or press Alt+Enter: the "Component properties" window opens. Edit the name (tag), the references and their quantities, the function code, function and location. "Save" writes everything in a single undo step. Double-clicking any other object opens the inspector.
- **Add…** (next to the references), or **Choose equipment** (`component.article.choose`, property card, right-click, Components module): selection window.
  - Top: type a reference or keywords. A reference that is not in the catalogue can be used as is.
  - Left: categories (circuit breakers, motor circuit breakers, relays, contactors, drives, terminal blocks, cables, wiring ducts, enclosures…) with the number of items. The category and the number of poles come from the selected symbol when they are known.
  - Centre: criteria specific to the category (poles, rated current, curve, coil voltage, cross-section, dimensions…). Only values compatible with the other choices are offered.
  - An item with an unknown characteristic disappears as soon as that criterion is chosen.
- **Shipped catalogue**: about 10,300 WAGO, Doepke and Fibox references collected from the web, **TO BE VALIDATED** before real use, plus the starter database (Schneider, Siemens, ABB, Legrand…). They are added only once to the articles.vlib database; an existing article is never modified and a deleted one does not come back. `catalog.starter` adds the missing references again.
- No wiring duct is shipped, and the only cables are pre-assembled leads: import the manufacturer's official catalogue (`catalog.import.bmecat`, Excel or CSV).

### Part connectivity

- Each channel of a part can carry the device terminal markings (A1, A2; 13, 14, 23, 24 for two contacts) and one channel can be marked as master.
- **Insert by part** (`article.insert`): places with one click the master symbol of the chosen part, tagged, with the part and its pin labels.
- **Check pin labels** (`article.pins.check`, also in the project check) and **Apply part pin labels** (`article.pins.apply`, one undo step).

## Limits

- Creating a custom report (`report.custom.create`) not available.
- Visual editing of the bill of materials columns not available.
- An I/O card cannot carry a part.
- Report windows have not been checked on screen.
