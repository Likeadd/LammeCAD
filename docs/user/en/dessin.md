# Drawing and display

## Drawing tools

- **Draw a wire** (`draw.wire`, partial): orthogonal wire between two connection points. Wires follow a moved symbol (see [Wiring and potentials](cablage-potentiels.md)).
- **Draw a polyline** (`draw.polyline`, partial).
- **Bus** (`draw.bus`): thick orthogonal line (1 mm) standing for a bundle of conductors, named at the end (name optional). It is graphical: conductors leaving it are joined by off-page links with the same label.
- **Select all** (`edit.select.all`, partial) and **Delete selection** (`edit.delete`, partial, Delete key).
- **Pan the view**: hold the middle mouse button. Panning the view does not change the project.
- **Draw quickly**: tool keys (W, S, C, T, N…), repeat last command (Enter), last symbols (Shift+S, Ctrl+1 to 9), orthogonal mode (F8), zoom to selection (Z): see [Settings and drawing shortcuts](parametres.md).

## Grid and snapping

- **Show grid** (`view.grid.toggle`, F7) and **Snap to grid** (`view.snap.toggle`, F9): view settings, kept from one session to the next, never saved in the project. Without grid snapping, pins and wire ends remain snapped. The status bar shows "ACCR. : actif" (snap: active) or "inactif" (inactive).
- **Rulers** (`view.rulers.toggle`, Ctrl+R): rulers in mm of the sheet at the top and on the left.

## Editing

- **Cut**, **Copy**, **Paste** (Ctrl+X, Ctrl+C, Ctrl+V): the pasted content follows the cursor; R and Shift+R rotate, M mirrors, a click places, Esc cancels. **Paste in place** (Ctrl+Shift+V) keeps the coordinates. **Duplicate** (Ctrl+D) pastes a copy offset by two grid steps without touching the clipboard.
- Pasted symbols always form a **new device**: a contact copied alone is not attached to the original coil. A free device tag is kept (cut-paste), otherwise it is recalculated. Wire numbers are not copied. Terminals, cables and PLCs are not copied: the number of lost links is displayed.
- **Rotate** (R, Shift+R) and **Mirror** (M) transform the selection; connected wires follow the pins.
- **Rename** (F2): device tag, text content, or sheet name if nothing is selected.
- **Invert selection** (Ctrl+Shift+I), **Find** (Ctrl+F), **Find and replace** (Ctrl+H, preview before applying, a single undo step).

## Graphic outputs

- PDF export and printing: see [Import, export and printing](import-export-impression.md).

## Rendering

- Drawing is computed by the processor (Skia). The graphics card can take over, on trial: Settings › Drawing › Draw with the graphics card. The setting turns itself off on a remote desktop, a virtual machine or an unsuitable card.
- The theme (light, dark, high contrast) applies to the canvas and menus.
