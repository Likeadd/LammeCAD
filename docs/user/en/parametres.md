# Settings and drawing shortcuts

## "Settings" window

Opening: **Settings…** (`settings.open`, Ctrl+Comma) or the ⚙ menu of the top bar. The window stays open while you work: **each setting is applied and saved immediately** (no "Apply" button). The search field filters the settings of all sections (case and accents ignored). The ↺ button of a line restores the default value of the setting; **Reset the section** restores the whole visible section. **Import…** and **Export…** exchange a JSON settings file (settings and shortcuts) between two installations; an unreadable file changes nothing; refused values are ignored one by one.

| Section | Settings |
|---|---|
| Drawing | show grid, snap to grid, snap to objects, rulers, grid step for new projects (mm), orthogonal mode, colour of drawn wires (IEC 60757 code), automatic numbering of drawn wires, height of typed text (mm), display of tags, wire numbers, pin names, cross-references, junction points and unconnected terminal markers |
| Project (new projects) | sheet format (A4 to A0), orientation, title block (standard or extended), tagging rule, wire numbering, sheet frame (band of numbered columns at the top, by default, or columns and rows on all four sides; editable afterwards via `view.frame.style`, with no effect on columns or cross-references), cross-reference format (`/6.9`, `6-9` or `6.9`; editable afterwards per project in the tagging settings, existing projects keep `/6.9`); heights of tags, wire numbers and terminal numbers (mm, from 1 to 10) **of the open project**, applied on screen, in printing and in exports, undoable with Ctrl+Z |
| Interface | Streamlined / Classic look, tool dock, properties card, mini toolbar, status bar, rail labels, language (at next startup), link to the **Appearance** window (`appearance.open`), dock reset |
| Files | automatic saving (enabled, interval from 30 to 1,800 s), number of backups kept per project, default folder for opening and saving, current parts database (open a database, load the starter database), folder of symbol libraries (information) |
| Shortcuts | shortcut editor (see below) |

The settings of the **Project** section, the grid step and the wire colour do not modify existing projects: the format, grid step, title block and tagging rules are written into each **new** project (project properties, editable afterwards); a new project remains "unmodified". The automatic numbering of a drawn wire is a separate undo operation.

## Quick drawing keys

These keys are active when the focus is neither in a text field nor in a list or a tree (where they serve for typing and navigation). Ctrl shortcuts remain active everywhere, except Ctrl+A, C, V, X, Y, Z and Ctrl+1 to 9 in a text field.

| Key | Command |
|---|---|
| W | Wire (`draw.wire`) |
| S | Symbol: search at the cursor (`symbol.insert`), Enter places the chosen symbol |
| Shift+S | Insert the last symbol (`symbol.last`) |
| Ctrl+1 to Ctrl+9 | Insert recent symbol no. 1 to 9 (`symbol.recent.1` to `symbol.recent.9`) |
| C | New cable (`cable.new`) |
| T | Text (`draw.text`) |
| N | Tag the whole project (`tag.auto`) |
| B | Add terminals (`terminal.add`, requires a terminal strip) |
| Esc | Selection tool (`draw.select`): cancels the current tool, then clears the selection |
| Enter | Repeat the last command (`edit.repeat`): only on an empty canvas (selection tool, nothing selected); otherwise Enter validates the current tool |
| R, Shift+R, M | Rotate, rotate counter-clockwise, mirror: on the selection, or on the symbol being placed |
| F8 | Orthogonal mode (`view.ortho.toggle`) for Line and Polyline; wires are always orthogonal |
| F7, F9 | Grid, snap to grid |
| Z | Zoom to selection (`view.zoom.selection`); without selection: zoom to extents |
| Ctrl+0 | Zoom to extents (`view.zoom.fit`) |
| Ctrl+D | Duplicate, offset copy of two grid steps (`edit.duplicate`) |
| Shift+F1 | Printable quick reference (`help.shortcuts.sheet`) |

Holding the space bar always serves to pan the view (with the left button); it is therefore not a command. "Cross-reference" has no key: cross-references are calculated, there is no placement tool.

## Shortcut editor

"Shortcuts" section of the settings, or **Configure shortcuts** (`env.shortcuts.config`): searchable list of all commands (title, menu, identifier or shortcut). Click in the cell of a command then press the combination; Backspace removes the shortcut, Esc abandons. If the key already belongs to another command, the editor says so and offers **Replace** (the other command loses its key) or **Cancel**. The keys Esc (reserved for the selection tool) and Alt+F4 cannot be assigned. ✕ removes the shortcut, ↺ restores the original one, **Reset all** restores all shortcuts. **Import…** and **Export…** exchange a JSON profile; unknown commands, malformed shortcuts and conflicts are ignored and counted. The dock, tooltips, menus and quick reference always display the actual shortcut.

Default shortcuts: see [Keyboard shortcuts](raccourcis.md).
