# Quick drawing

Functions for drawing a schematic quickly and cleanly. Each is **a single undo step** (`edit.undo`). Shortcuts are the defaults; they can be changed in `env.shortcuts.config`, and the full list is in [Keyboard shortcuts](raccourcis.md).

## Placing a symbol on a wire

With the **Insert a symbol** tool (`symbol.insert`), the ghost hovering over a wire takes the wire's orientation (contact, coil, terminal, fuse…); on click, the wire is **cut under the symbol** and its two halves are connected to the through pins. A three-pole contact cuts a wire per pole. A typed wire number stays on the first half; if automatic wire numbering is active, the wires are renumbered immediately, **in the same undo step** as the placement.

- Holding **Alt** while clicking places the symbol without cutting the wire.
- **Settings › Drawing › "Cut the wire when a symbol is placed on it"** (setting key draw.insert.onwire) disables cutting for all placements; the command `draw.insert.onwire.toggle` toggles the setting (no default shortcut). The setting is stored in the interface preferences (never in the project).
- A symbol whose pin falls on an existing pin snaps to it first (pins take priority over any other snap point).
- Only an orthogonal wire is cut, and only if both through pins fall on the same segment.

## Separate grid snapping

- `view.snap.toggle` (`F9`): grid for wires and shapes (historical behaviour).
- `view.snap.symbols.toggle` (`Shift+F9`): grid for **equipment** (placing and moving symbols). When disabled, the symbol is placed freely, but its pins still snap to neighbouring pins, wire ends and midpoints.
- `view.snap.text.toggle` (`Ctrl+F9`): grid for text.

Quick key **`G`** (`view.snap.quick`): toggles grid snapping, like `F9`, and shows a short message in the status bar ("Grid: on, step 5 mm"). Held for more than 0.4 s, it only acts while pressed: on release the previous state comes back.

**`Shift+G`** (`view.grid.step.next`): next grid step of the active folio (1 / 2.5 / 5 / 10 mm), saved with the folio and undoable. The displayed grid thins out by itself when zooming out.

**Snap to the middle of frame columns** (`view.snap.frame.toggle`, no default shortcut): when placing or moving a symbol, the insertion point locks onto the middle of the nearest frame column (and row), within one grid step. Off by default.

The three settings are stored in the interface preferences (never in the project). If the general grid (`F9`) is off, no grid is applied.

## Multiple wires

**Multiple wires** (`draw.wire.multi`, `Shift+W`) draws a set of parallel conductors in one gesture: **L1 L2 L3**, **L1 L2 L3 N**, **L1 L2 L3 N PE** or **L+ M**. The form asks for the set and the **pitch** (1 to 100 mm, 5 mm by default; 10 mm to match the poles of a three-pole contactor).

The gesture is that of the Wire tool (L-shaped bends, `Ctrl` = vertical first, click on a pin or `Enter` to finish, `Esc` to cancel). The first conductor follows the cursor, the others are offset **to the left of the drawing direction**, and bends stay parallel. Each conductor receives the wire class of its role (power, neutral, PE, DC + control, 0 V) and the IEC 60757 colour of that class; the created conductors are selected. Classes and colours are drawing conventions: **À VALIDER** by the design office.

## Repeat at constant step

**Repeat at constant step…** (`edit.repeat.array`, `Ctrl+Shift+D`) copies the selection N times (1 to 200) with a horizontal and vertical step in mm (suggested: selection width plus one grid step). Conflicting device tags receive the next free numbers according to the project rules (`-K1` → `-K2`, `-K3`…), as with paste. **Terminals** whose level targets a repeated symbol are reproduced for each copy, in the same terminal strip, with the **incremented number** (`5` → `6`, `7`…: the final number, at the first free number of the strip; `X-9` → `X-10`). A number without a final digit (`PE`, `N`) gives a copy without a number, flagged. The copies are selected. For a simple offset copy, use `edit.duplicate` (`Ctrl+D`); to reinsert the last symbol, use `symbol.last` (`Shift+S`).

## Contact from a coil

Select the coil (or one of the contacts) of a tagged device, then **Place a contact of the device…** (`contact.from.coil`, `Shift+C`). The list offers one contact per kind (NO, NF, changeover, power) taken from the library of the coil's standard, with the number already placed and the declared capacity (attribute `contacts`, e.g. `2NO+1NF`); a kind whose capacity is reached is no longer offered, a kind without declared capacity remains offered. The contact is placed like an ordinary symbol (rotation `R`, mirror `M`, cutting a hovered wire) but it **joins the device**: device tag taken over, coil/contact cross-reference updated.

**Pin labels of successive contacts** (IEC 60445 / EN 50005): the rank digit (order of the contact among the device's auxiliary contacts) precedes the function digit of the definition: first NO `13-14`, second NO `23-24`, then NF `31-32`, changeover `41-42-44`…; power contacts: the poles follow each other (`1-2`, `3-4`, `5-6`…). The labels are carried by the **placed symbol** (attributes `pin.label.<pin>`); the library definition is never modified; they are shown on screen, on paper, in the contact table under the coil and in the connection lists. The first contact keeps the labels of its definition. Numbering convention: **À VALIDER** by the design office.

## Align and distribute

On a selection of symbols, texts and shapes (wires connected to pins follow):

| Command | Shortcut |
|---|---|
| Align left (`edit.align.left`) | `Alt+Shift+Left` |
| Align right (`edit.align.right`) | `Alt+Shift+Right` |
| Align top (`edit.align.top`) | `Alt+Shift+Up` |
| Align bottom (`edit.align.bottom`) | `Alt+Shift+Down` |
| Center horizontally (`edit.align.center.h`) | `Alt+Shift+H` |
| Center vertically (`edit.align.center.v`) | `Alt+Shift+V` |
| Distribute horizontally (`edit.distribute.h`) | `Alt+Shift+J` |
| Distribute vertically (`edit.distribute.v`) | `Alt+Shift+K` |

Alignment uses the bounding box of the selection; distribution equalises the gaps between bounding boxes (at least three elements; the extreme ones do not move). Generated content is refused.

## Live numbering and tagging

Already available: `wire.number.auto` and the "number wires when drawn" option number the potentials (a merged potential receives a single number); automatic tagging on placement and paste follows the project rules (`tag.settings`). Wires placed by a macro, a paste or a cut on a symbol follow the same rules.

## Project macros

See [Macros](macros.md): `macro.create.project` and `macro.project.save` embed a macro in the project file; multi-sheet macros, updating of occurrences, replacement and renaming are described there.

## Drawing faster

- **Wire from a pin**: with the selection tool, clicking a free pin starts a wire; the next click (another pin, a wire or a point) ends it with an orthogonal route around the symbols. Escape abandons it. A pin that is already wired is selected as before.
- **Alignment guides**: while placing or moving a symbol, dashed lines link its pins to aligned pins of other symbols.
- **Favourites on digits**: `1` to `9` place the n-th favourite symbol of the library (right-click a symbol, Add to favourites); `Ctrl+1` to `Ctrl+9` stay the recent symbols, `Enter` repeats the last placed symbol (next tag assigned automatically), `S` opens the quick search.
- **Template folios**: `folio.add.power` creates a folio with the L1, L2, L3, N and PE bars; `folio.add.control` a folio with 24 V at the top and 0 V above the title block. The bars are numbered wires (locked number) of the matching wire class.
- Already available: contact placed from the coil (`contact.from.coil`, `Shift+C`), multiple wires (`Shift+W`), placing on a wire that splits it, junction by ending a wire on another, copy-paste that renumbers tags.
