# Your first diagram

This page is for someone who has never used LammeCAD. At the end you will have a button that controls a lamp, with their tags.

## Getting started panel

At launch, the **Getting started** panel (`help.gettingstarted.toggle`) appears to the right of the sheet. It has four tabs:

- **Draw**: the steps of the first diagram. They are ticked by themselves.
- **Screen**: click a line and the area is framed in the window.
- **Automatic**: what LammeCAD does for you.
- **Settings**: the settings useful at the beginning.

Tick **Do not show at launch** when you no longer need it. To see it again: **Help** menu, **Getting started**. The setting is also in **Settings**, **General** section.

## Simple view and sample project

At the first launch, LammeCAD only shows the commands useful to begin with. **Show everything**, at the bottom of the menu, brings them all back; **Simple view**, in the **View** menu, does the reverse (`view.simple.toggle`). Even in simple view, `Ctrl+K` finds every command.

To see a finished project, open the **Sample project** from the start screen or the **File** menu (`file.sample`): supply and safety, pump, conveyor, lighting. You can change anything in it; nothing is saved without your agreement.

## Words to know

| Word | What it is |
|---|---|
| Sheet | One page of the project |
| Symbol | The drawing of a device: button, relay, motor |
| Pin | The end of a symbol, where a wire arrives |
| Tag | The name of the device: S1, K1, M1 |
| Terminal strip | The row of terminals that connects the cabinet to the outside |
| Title block | The frame at the bottom of the sheet: title, client, date |

## Drawing

1. Press `S`, type “button”, choose a symbol and click on the sheet (`symbol.insert`).
2. Place a lamp below it in the same way. `Esc` stops placing.
3. Click the bottom pin of the button, then the top pin of the lamp: the wire ends by itself (`draw.wire`, `W` key, to choose the bends yourself).
4. Press `N`: each device gets its tag (`tag.auto`). To change one, click the device and edit **Tag** in Properties.
5. Save with `Ctrl+S` (`file.save`).

A mistake? `Ctrl+Z` undoes as many times as needed (`edit.undo`).

## How do I…

- **Rotate a symbol**: `R`. Mirror it: `M`.
- **Add a sheet**: **Insert** menu, new sheet (`folio.add`). With the phases already drawn: power sheet (`folio.add.power`). With 24 V and 0 V: control sheet (`folio.add.control`).
- **Draw three phases at once**: `Shift+W` (`draw.wire.multi`).
- **Add a relay contact**: select the coil, then `Shift+C` (`contact.from.coil`).
- **See the whole sheet**: `Ctrl+0`. Zoom: the mouse wheel.
- **Find a command**: `Ctrl+K`, then type what you are looking for.
- **Give the diagram to someone**: **File** menu, export to PDF (`file.export.pdf`).

## What LammeCAD does for you

- **Number the wires**: `Shift+N` (`wire.number.auto`). Wires connected together have the same number.
- **Look for mistakes**: `F6` (`check.conformity`). A double-click goes to the fault.
- **Try the diagram**: `Ctrl+F6` (`sim.toggle`). Click the button: the lamp lights up.
- **Prepare the cabinet**: generate the panel layout (`layout.generate`).
- **Create the project file**: **Reports** menu, generate the project file (`report.dossier.generate`).

Checks and calculations are indicative. Have a real diagram validated by an electrician or a design office.

## Going further

- [Fast drawing](dessin-rapide.md)
- [Symbols](symboles.md)
- [Terminals, cables and PLCs](bornes-cables-automates.md)
- [Keyboard shortcuts](raccourcis.md)
