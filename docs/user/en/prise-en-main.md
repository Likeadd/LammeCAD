# Getting started

## Project

- **At launch**, the window opens maximized and the start screen asks you to create or open a project. A new project must be saved on the computer before you start; closing the start screen quits LammeCAD. A project opened by double-click skips this screen; a recovery copy of a project that was never saved must be saved first (refusing brings back the start screen).
- **Screen size**: every window fits the screen that shows it (never larger, never partly off screen); a window that is too tall scrolls its content. On a short screen (under 700 points once the interface scale is applied, for example 1366 × 768 at 125 % or 1024 × 600), stacked panels become tabs of one pane: Properties, Library and Preview on the right, Explorer, History and Layers on the left. A saved layout takes precedence.
- **New project** (`file.new`, partial) and **Open project** (`file.open`, partial): a project is a `.vcad` file (SQLite database).
- **Save** (`file.save`) and **Save as** (`file.save.as`): atomic write (temporary file then replacement), integrity check on opening.
- **Open read-only** (`file.open.readonly`): no change possible (banner at the top, "(lecture seule)" in the title, i.e. "(read-only)"); navigation, search, export and printing remain possible. A project already open elsewhere is offered read-only; a file that is read-only on disk opens this way automatically. **Save** then goes through **Save as**: the saved copy is editable, the original is never overwritten.
- **Recent projects list** (partial).
- The project cannot yet be closed by a dedicated command, nor saved automatically or backed up for recovery (see [Known limitations](limites.md)).

## Undo and redo

- **Undo** (`edit.undo`, Ctrl+Z) and **Redo** (`edit.redo`, Ctrl+Y, partial).
- Each editing action forms one undo step. Undo restores the exact previous state.
- The undo history is not kept between two sessions.

## Display

- Zoom in and out with the mouse wheel (`view.zoom.in`, `view.zoom.out`, partial).
- Fit to sheet (`view.zoom.fit`, partial).
- Pan the view: hold the middle mouse button (partial).

## Language and theme

- **Choose the language** (`env.language.set`): French or English. The language is applied at the **next startup**. English covers the interface only; calculation, exception and export messages remain in French.
- **Choose the theme** (`view.theme.toggle`): the button cycles through light, dark, high contrast and system. There is no direct selector yet.

## Where to find commands

Commands are grouped in menus, including "Reports" (Rapports), "Parts catalogue" (Catalogue d'articles), "Boards and circuits" (Tableaux et circuits) and "Panel layout" (Implantation). Each command has a registry identifier (e.g. `power.balance`), shown in parentheses in this documentation.

## Workspace layouts and panels

- **Workspace layout** (`window.workspace.preset`, Window menu): "Schematic editing" (Édition schématique), "Panel layout" (Implantation armoire, opens the panel layout window), "Verification" (Vérification) and "Wiring" (Câblage). Open sheets and the project do not change.
- **Personal layouts**: `window.workspace.save`, `window.workspace.load`, `window.workspace.delete`; `window.workspace.reset` restores the default layout. The names `schematic`, `layout`, `verification` and `wiring` are reserved.
- **Show or hide a panel**: `window.panel.explorer`, `window.panel.history`, `window.panel.layers`, `window.panel.results`, `window.panel.properties`, `window.panel.library`, `window.panel.preview` (Window menu).

## Streamlined interface (rail and dock)

At first launch, LammeCAD opens in the **streamlined** interface; your saved layouts are not modified. The choice is made in View › Interface (`view.interface.set`): "Streamlined" (Épuré) or "Classic" (Classique: docked panels, two rows of domains, status bar). The layouts "Schematic editing", "Panel layout", "Verification" and "Wiring" rely on docked panels and switch to the classic look.

- **Top bar**: active project and sheet (one click renames the sheet, `folio.rename`), save indicator (green: saved; orange: modified), search `tools.search` (Ctrl+K), undo / redo, appearance, "≡" menu containing all menus.
- **Rail** (`window.space.toggle`): Project, Symbols, Terminals, Cables, PLCs, Panel layout, Reports, Check. One click opens the space's flyout panel; a second click or Esc closes it. The tiles launch existing commands from the registry.
- **Tool dock**: selection, symbol, wire, cable, text, tagging; the active tool is highlighted. The "+" button adds or removes any registry command that has an icon; a right-click on a button moves or removes it; `view.dock.reset` restores the default tools.
- **Mini toolbar** near the selection, **properties card** at the top right ("All properties" opens the full inspector), **position, zoom and grid** at the bottom left.
- **Options** (View › Interface menu): `view.dock.toggle`, `view.card.toggle`, `view.minibar.toggle`, `view.statusbar.toggle`, `view.rail.labels.toggle`. Everything remains accessible via Ctrl+K and the "≡" menu.
