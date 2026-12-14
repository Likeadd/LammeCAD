# Symbols

## Inserting a symbol

- **Insert a symbol** (`symbol.insert`, partial): places a library symbol on the sheet.
- **Browse the symbol library** (partial).
- The library contains 581 symbols in JSON format: 421 IEC, 80 ANSI, 50 JIC and 30 ISO.

## Replacing

- **Replace the symbol** (`symbol.replace`): changes the symbol of an element while keeping its device tag, component, position and wires. Pins are matched by name; if a connected pin no longer exists, the replacement is refused unless confirmed (the links are then detached). A window shows the symbols by their drawing; those that keep the connected wires come first.
- **Replace the component** (`component.replace`): same operation on all occurrences of a symbol in the selection, the sheet or the project, in one undo step.

## Symbol libraries

A **library** is a collection of symbols, blocks and macros. Each project chooses its own: only their content is offered in the lists and in search.

- **Open**: `symbol.bases` (Symbols space of the rail, ≡ menu › Insert); for a quick change, the "Libraries: …" button at the top of the Library panel.
- **Shipped libraries**: IEC, ANSI, JIC and ISO, read-only. **My library**: your symbols, blocks and macros, on this computer (nothing has been moved). **New library…**: one per customer, trade or machine. **Add a shared library…**: a network or synchronised folder read and extended by the whole team.
- **Tick box**: activates the library in the open project (one undo step). The arrows set the priority: when identifiers match, the higher library wins. "Use this choice for new projects" keeps it as the starting point.
- **Content**: choose Symbols, Blocks or Macros, then insert, edit or rename, copy or move to another library, delete; Ctrl or Shift + click to take several. "Compare with…" shows the differences between two libraries.
- **Removing** a local library sets its files aside in the `_retirees` folder; a shared library is only forgotten. Symbols already used stay saved in the project.
- **Update the project symbols** (`symbol.project.update`): takes the library version after confirmation. A symbol whose connected pin has changed is left as it is and reported.
- **Blocks and macros**: `block.create` and `macro.create` save into the default library; when several of your libraries are active, the "Save in" field lets you pick another one. When names match, the higher library wins.
- A block or macro **takes along the personal symbols** missing from the library it is saved or copied to; a symbol already there is never replaced.
- Starter macros follow the IEC library, whose symbols they use. Copy them into one of your libraries to change them.
- In a library folder: symbols at the root, subfolders `blocs` and `macros`.

## Editing the drawing of a placed symbol

`symbol.edit.drawing` (right-click the symbol) opens the editor. "Save in" chooses **this project only** or a library; a tick box replaces every identical occurrence in the project. A shipped symbol is never modified: a copy replaces it.

## Link and datasheet

- **Link** (`component.link.set`): http(s) address or document (PDF, image, Word, Excel, DXF…). A document stored in the project folder is saved as a relative path. `component.link.open` opens it; a document asks for confirmation, a program is always refused.
- **Datasheet** (`component.datasheet.open`): opens the address saved in the assigned article.

## Creating or editing a symbol (symbol editor)

- **New symbol** (`symbol.editor.new`): "New symbol" tile in the Symbols space of the rail, right-click in the library, or ≡ menu › Insert. Opens the editor on an empty symbol.
- **Edit a copy of the symbol** (`symbol.editor.copy`, right-click "Edit a copy…"): copies any symbol (supplied or user) under a free `user.…` identifier. A supplied symbol is never modified or replaced.
- **Edit the user symbol** (`symbol.editor.edit`, right-click "Edit…"): only for a `user.…` symbol.
- **Tools**: selection, line, polyline (double-click, right-click or Enter to finish), rectangle, circle, arc (centre, start, end, clockwise), text, pin, insertion point. Grid displayed at a 1 mm step (5 mm emphasised), snapping chosen among 0.5 / 1 / 2.5 / 5 mm, wheel = zoom, middle button or Space + drag = pan, "Fit" = see everything. The origin (insertion point) is the blue cross.
- **Pins**: always placed on the 5 mm connection grid (a selection containing a pin moves in 5 mm steps). Identifier, terminal label (A1, 13…), position and type are set in the **Properties** tab.
- **Properties**: coordinates, radius, angles, text, height, fill and thickness of the selected primitive; an invalid entry is refused.
- **Metadata**: identifier (`user.…`, unique), French and English name, category, standard, type (coil, NO contact, NF, changeover, power contact… : drives the contact table under the coil), tag letter, device family, associated symbols (informative), keywords, insertion point.
- **Editor shortcuts** (specific to its window, same meaning as on the sheet): Ctrl+Z / Ctrl+Y undo / redo, Ctrl+C / Ctrl+X / Ctrl+V, Ctrl+A select all, Delete, R rotation by 90°, M mirror, Esc (abandons the current drawing, then the selection tool), Ctrl+S save, Ctrl+0 fit.
- **Anomalies**: list updated at every change (pin off the 5 mm grid, duplicate pin, empty primitive, symbol too large, invalid or already taken identifier, number of pins of the role…). A click selects the faulty element. **Save** is refused as long as an error remains; a pin inherited from a supplied symbol on the 2.5 mm grid is only a warning as long as it does not move.
- **Preview**: the device tag ("-K1") and terminal numbers are placed automatically by LammeCAD, as on the sheet; the "Preview tag and terminals" checkbox shows them.
- **Symbol already used in the open project**: on saving, each connected pin (wire, terminal, cable core, PLC channel) must remain; if it disappears, or if it moves while a wire ends on it, the save is **refused** with the list of affected wires. Otherwise LammeCAD asks whether to update the occurrences (all follow the symbol identifier).
- **User library**: `%APPDATA%\LammeCAD\symbols` (one `.vsym` file per symbol, atomic write). The symbol appears immediately in the library (thumbnail) and in quick search (S).
- **Import symbols** (`symbol.user.import`): a `.vsym` or a `.json` batch (`lammecad-symbols/1`, 1,000 symbols at most). Files are checked in full; an identifier already present refuses the whole batch.
- **Export symbols** (`symbol.user.export`): the selected user symbol (`.vsym`) or all of them (`.json`). **Delete the user symbol** (`symbol.user.delete`): refused if it is used in the open project.
- **Tag and terminal number positions**: in the metadata, "Tag position" (x;y, in mm in the symbol's own frame) sets the bottom-right point of the device tag; in a pin's properties, "Number position" sets the bottom-left point of its number. Empty: automatic placement. The editor preview, the screen, printing, PDF and DXF use the same position, moved, rotated and mirrored with the symbol. Renaming a pin keeps its number position.

## Limits

- The designation is not displayed on the symbol.
- Associated symbols and the device family are saved but not yet used by the contact table.
- User symbols in use are **saved in the project** at each save: the project opens identically on another workstation. Its version is authoritative for that project; if your local library has a different one, it is not used and the difference is reported in the log on opening. A project containing embedded symbols does not open with a LammeCAD version prior to this feature. "Save a copy" and the recovery copy only embed the symbols already present in the project.
- Symbols have not been reviewed against standards by an electrician. Check each symbol before real use.
