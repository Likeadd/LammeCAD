# Macros (standard circuits)

A macro is a reusable piece of schematic, already wired and tagged, placed in one click: motor feeder, control circuit, indicator light, power supply… It carries the symbols, wires, texts, shapes, components (with their part references and properties), the linked terminal strips and terminals, and the cables and their cores.

**Warning**: the supplied macros are principle schematics with fictitious `DEMO-…` parts; their values are indicative and marked "À VALIDER par un électricien/BE avant usage réel" (to be validated by an electrician/design office before real use).

## Macros space

- Streamlined interface: **Macros** button of the rail (under Symbols). The panel shows thumbnails, a search field (name, category, description; accents and case ignored) and the ★ button that keeps only favourites.
- Classic interface: **Insert › Insert a macro** (`macro.insert`, **Ctrl+Shift+M**); without a macro chosen, opens the panel in a window.
- Double-click or Enter: inserts the macro; **dragging** a thumbnail onto the sheet places it at the drop point (default values of the variables).
- Right-click: insert, add/remove favourites, edit, rename, delete, export. **Starter macros** are read-only (they can be exported, then the copy reimported to modify it).

## Starter macros

| Macro | Content |
|---|---|
| Direct motor starter (Départ moteur direct) | cross-references L1/L2/L3, motor circuit breaker, contactor, terminal strip -X1, 4G cable, motor M 3~, and start/stop control with self-holding on the same contactor (24V/0V cross-references) |
| Variable-speed motor feeder (Départ moteur variateur) | cross-references L1/L2/L3, motor circuit breaker, variable speed drive, terminal strip -X1, 4G cable, motor M 3~ |
| Self-holding start/stop control (Commande marche/arrêt auto-maintien) | stop (NC), start (NO), contact 13-14 of the contactor, coil |
| Emergency stop (Arrêt d'urgence) | NC mushroom push-button between 24V and an output cross-reference (variable `SORTIE`, default 24V-AU) |
| Signalling light (Voyant de signalisation) | light between 24V and 0V, label in a variable |
| 24 V power supply (Alimentation 24 V) | cross-references L1/N, 2-pole circuit breaker, switch-mode power supply, cross-references 24V/0V |
| Reversing motor starter (Départ moteur inverseur) | motor circuit breaker, two contactors (phases L1 and L3 swapped), terminal strip, cable, motor, control of both directions with electrical interlock |
| Star-delta motor starter (Départ moteur étoile-triangle) | line, star and delta contactors, timer relay, six-terminal motor, control |
| Soft starter motor feeder (Départ moteur démarreur progressif) | motor circuit breaker, contactor, soft starter, terminal strip, cable, motor, control |
| Lifting pump (Pompe de relevage) | protected motor feeder, float switch control, indicator lights |
| Impulse relay lighting (Éclairage par télérupteur) | circuit breaker, impulse relay, push buttons in parallel, lamps |
| Emergency stop with safety relay (Arrêt d'urgence avec relais de sécurité) | two-channel emergency stop, safety relay, reset, monitored contactors |

These diagrams are indicative: have them validated by an electrician or a design office before any real use.

## Inserting a macro

1. Choose the macro; if it has variables (power, label, parts…), a form proposes their default values.
2. The ghost follows the cursor, snapped to the grid: **R** / **Shift+R** rotates, **M** flips (mirror), **Esc** cancels.
3. A click places the macro in **a single undo step** (Ctrl+Z removes it entirely).

Rules applied at placement:

- **Device tags**: devices receive the next free tags according to the project's tagging rules (a "-Q?" or "-KM?" tag must always be assigned). The coil, poles and contacts of the same contactor keep **the same** tag. Letters written in the macro are kept when they specify that of the symbol ("-KM?" on a K coil gives KM1, which becomes the component's function code), except in an ANSI schematic or if the project translates the letter. A macro created without renumbering keeps its tags if they are free; a component without a symbol keeps its tag if it is free (it is not renumbered).
- **Terminal strips**: their tag follows the same template as the devices ("-X1" in the macro = terminal strip X no. 1 of the project: X1 or -X1 depending on the template). An existing terminal strip with this tag and of the same kind (terminal strip or connector, male or female) receives the terminals in sequence, numbered after its own; of a different kind, a new terminal strip is created at the next free tag, with a warning. A "-X?" tag always creates a new terminal strip. On the sheet, the first linked terminal displays the full designation ("-X1:1"), the following ones their number (":2").
- **Cables**: tag according to the same template; "-W?" or an already taken tag takes the next free one; the cores follow the new wires. The cross-section can come from a variable (attribute `macro.crossSection` of the cable, e.g. `{{SECTION}}`: number > 0 and ≤ 1000 mm², otherwise refused); a text `{{@CABLE}}` (or `{{@CABLE2}}`…) becomes the label of the generated cable taken from the entity (" -W1 H07RN-F 4G2,5 mm²") at the time of placement.
- **Wires**: placed without a number; numbered immediately if the setting "Number wires automatically" is active — like the Wire tool, this setting also numbers the other unnumbered wires of the project, in the same undo step. Wire numbers keep away from junctions and ends (screen and paper). Potentials are recalculated.
- **Cross-references**: their label is kept, so they join the potentials of the same name in the project (L1, 24V…).
- **Parts**: references are kept (or replaced by the value of the variable).

## Creating a macro

1. Select the piece of schematic on the sheet (symbols, wires, texts; the linked terminals and cables follow automatically).
2. **Insert › Create a macro…** (`macro.create`), also in the mini toolbar of the selection.
3. Enter the name, category, description, insertion point (bottom-left, top-left or centre corner) and the renumbering of device tags.
4. **Variables**: write `{{NAME}}` in a text, a device tag, an attribute or a part reference before creating the macro; each token becomes a variable whose default value is entered. `macro.edit` then modifies labels and defaults.

The macro is saved in `%APPDATA%\LammeCAD\macros` (`.vmacro` file); the project is not modified. `macro.import` and `macro.export` exchange `.vmacro` files; an imported file is fully checked (size, structure, references) and refused with a message if it is invalid.

## Generating sheets from a table

**Insert › Generate sheets from a table…** (`folio.generate.table`) creates feeders in series from an Excel (.xlsx) or CSV file.

- One row = one macro placed. The **macro** column gives the name of the macro (library or starter macros); without this column, the name is asked for and applies to all rows.
- The other columns whose header is the name of a variable of the macro fill it in (`DEPART`, `PUISSANCE`, `SECTION`… ; braces, case and accents ignored). An empty cell keeps the default value of the macro.
- Automatic placement, not configurable: the macros are placed side by side in the free area of the sheet (outside the frame and title block); a new sheet is created when the next one does not fit. Tagging follows the project rules.
- A preview lists the sheets and tags to create and the errors line by line (unknown macro, refused value, macro too large, Excel formula refused). Lines in error are ignored, the others are generated.
- Everything is a single undo step. 500 rows at most per generation.

## Generating the project from an XML description

**Insert › Generate the project from an XML description…** (`project.recipe.run`) creates sheets and macros from an editable XML file (written by hand or by another tool). **Save an XML description template…** (`project.recipe.template`) writes an example of the structure.

- Root `<lammecad-project version="1">`; `<property name="name|client|job" value="…"/>` fills in the project.
- `<group name="…">` groups `<folio name="…" title="…">` elements (the group becomes the dossier section). Each `<macro name="…">` is placed side by side; a continuation sheet is created when needed. `<var name="…" value="…"/>` sets a variable.
- `<option-point name="…" macro="…"/>` inside a macro places a sub-macro on that option point (the sub-macro must have the point's filter).
- `option="…"` on a group, sheet, macro or option point: the element is generated only if the option is ticked ("standard + options" projects).
- Preview with errors per file line, then a single undo step. DTD and entities are refused; 500 sheets and 2,000 macros at most.

## Project macros

A macro can be **embedded in the project file**: it travels with it and remains identical on another workstation. In the Macros panel, source **Project** (at the top of the list); a project macro hides the library or starter macro of the same name.

- `macro.create.project` creates a project macro from the selection (same fields as `macro.create`; nothing is written to the user library).
- `macro.project.save` copies the chosen macro (library or starter) into the project.
- `macro.delete` removes a macro from the project.
- `macro.rename` and `macro.edit` rename and modify (category, description, variables) a project macro **in place**: same entry, no deletion then recreation; the placed occurrences follow the new name and remain "up to date" (name, category and description are not part of the macro's fingerprint).
- `macro.replace` (**Replace the macro content from the selection**) replaces the content of a project or library macro with the selection of the sheet; name, category, description and variables are kept.
- Creation, addition, replacement, renaming and removal are project undo steps. 32 macros at most, 1 MiB each; the project file rechecks them on opening like an imported macro file and refuses invalid content.

## Multi-sheet macros

**Insert › Create a macro from whole sheets…** (`macro.create.folios`) creates a macro from all the copyable content (excluding generated content) of several sheets: enter the numbers (`3-5` or `2,4`), the name, the destination (project or library). A sheet without copyable content is ignored. Devices spread over several sheets (coil on one sheet, contacts on another) remain **a single device**. The insertion point is set on the first sheet; the other sheets keep the same coordinates.

On insertion, the first page is placed on the active sheet; the following ones are **created in sequence** (numbers shifted to the minimum, same format and same grid step as the placement sheet, name and title taken from the macro). Sheet cross-references, cross-references, device tags and wire numbers are recalculated; everything is **a single undo step**.

**Macro from a selection per sheet.** When only part of each sheet must enter the macro:

1. On the first sheet, select the elements then **Insert › Add the sheet selection to the current macro** (`macro.sources.add`); the first sheet added is **page 1**;
2. Go to the next sheet, select, add again (up to 32 sheets). Adding the same sheet a second time **replaces** its selection without changing its place; **Clear the macro's selections** (`macro.sources.clear`) starts from scratch;
3. **Insert › Create a macro from the stored selections…** (`macro.create.sources`) asks for the name, category, description, insertion point, tagging and destination (project or library).

Stored selections are not saved: they disappear when the project is closed, and once the macro is created. A refusal (invalid name, generated content, deleted sheet) keeps them.

**Placement ghost.** For a multi-sheet macro, the ghost shows **page 1** and a label "+N folio(s)" (+N sheet(s)) near the cursor (the following pages are created on click). The label has no effect on placement.

## Updating occurrences

A macro placed from the interface (placement tool, drag and drop, `macro.insert`) records a **linked occurrence**: macro name, fingerprint of the placed version, sheets, created entities, offset / rotation / mirror of the placement, variable values, device tags, terminals and cables. Sheet generation from a table and macros placed by script without a link (`link` false) do not record any.

**Update the macro's occurrences** (`macro.occurrences.update`, macro chosen in the panel) replaces the content of each occurrence whose version differs with the current version of the macro, replayed with the same placement parameters, in **a single undo step**. Kept when possible:

- the **device tags** of devices, terminals and cables (re-read from the drawing: a tag modified by hand is kept if it is free); the part and the attributes of the components;
- the **wire numbers** of the same route;
- the **external connections**: external wires that touched a pin or a wire end of the occurrence remain connected if the new version has a pin or an end at the same point; otherwise they are flagged as lost;
- the panel layout targets (`LayoutItem`) of the devices found.

The **report** (Results panel) gives, per occurrence, the update or the reason for refusal. An occurrence remains intact and appears in the report when: one of its sheets has been deleted; I/O channels, terminals or outer cores are linked to its content; a device is shared with external content; validation refuses the result. An occurrence whose whole content has been deleted has its link removed. If the new version has fewer pages, the surplus sheets remain, empty, and this is flagged.

## Variants, filters and option points

- **Macro variants, filters and option points** (`macro.smart.edit`): variant family, filters (separated by ",") and option points as `name@x,y:filter` (positions in mm in the macro frame, separated by ";").
- **Filter macros** (`macro.filter`): only macros with the chosen filter stay in the Macros space.
- **Change variant** (`macro.variant`): select an object placed by a macro, then pick another macro of the same family. Placement, variable values and tags with the same key are kept; one undo step.
- **Place a macro option** (`macro.option.fill`): pick an option point of the selected occurrence, then a macro with the point's filter; it is placed on that point with the same rotation and mirror.

## Pin labels per instance

A placed symbol can carry its own pin labels (successive contacts 13-14, 23-24…). In the **Inspector**, **Connections** section, each pin has an editable "Pin label X" line: a label of 16 characters at most replaces the one of the definition for this instance only (one undo step); emptying it restores that of the definition. The instance label also appears in the "Pin …" line of the inspector and in the anomaly lines of the Results panel ("pin not connected"…). The symbol definition is never modified.

## Limits

- The link of an occurrence is a project entity (`macroOccurrence`): a project containing one no longer opens in a previous version of the software (unknown entity type). 4,000 occurrences at most per project.
- A multi-sheet macro placed by a previous version of the software is read as a single-sheet macro (all entities on the placement sheet).
- The devices of an occurrence are found by their tag in the macro and their position (geometric rank); a version that profoundly reorganises the device may lose its tag.
- PLCs and I/O channels are not carried (their number is flagged at creation).
- The thumbnail is recalculated on display (no image is stored in the file).
- The `{{@CABLE}}` label is written at placement: it does not follow a later modification of the cable.

## Record and replay commands

Different from the schematic macros above: **Tools › Record commands** (`macro.record`) notes the commands you run (menus, shortcuts, buttons) with their simple parameter (text, yes/no, number); run it again to stop and save the sequence to a `.json` file. Drawing clicks are not recorded, and a command run through a form will open that form again on replay.

**Tools › Replay recorded commands** (`macro.run`) replays the session's sequence or a file. A file is checked (format, size, commands known to this version) and the list of commands is shown before anything runs. Each command keeps its own undo step; replay stops at the first command that cannot run in the project's current state. For safety, a text (file path…) or yes/no read from a file is never passed on: the command asks you again; only numbers are kept. A command that fails also stops the replay.
