# What's new

## Next version

- **Cable length and voltage drop**: the cross-section of the cables drawn takes their length into account, in the assisted motor feeder and in the schematic from a list. A motor cable that is too long is reported in the suggestions.

## 0.5.0

- **Automation driven by the reference**: assisted motor feeder (`auto.motor.feeder`), complete schematic from the list of motors, lighting, sockets and heating (`auto.installation`), suggestions corrected in one click (`auto.proposals`), remaining contacts of a device (`auto.device.complete`), reference data copied to the schematic (`auto.reference.sync`). See [Drawing automation](automatismes.md).
- **Startup**: the application is published precompiled and without unused languages.
- **Typical diagrams**: the variable speed drive feeder has its line contactor and start/stop control; the labels of the reversing and star-delta feeders no longer overlap.

## 0.4.0

- **DWG files**: import a drawing (`file.import.dxf`) and export the sheets (`file.export.dwg`), with no other software.
- **Online workshop**: its file opens directly (`file.open.web`), with the title block, the cables and the wire cross-sections; no account is needed.
- **Graphics card**: accelerated drawing on trial, to be turned on in Settings › Drawing.
- **Getting started**: a panel guides the first diagram and shows the areas of the screen, the automations and the useful settings; it opens at each launch until “Do not show at launch” is ticked (`help.gettingstarted.toggle`). The help (`F1`) opens in a LammeCAD window, with a search and a page [Your first diagram](premiers-pas.md).
- **An easier start**: the **simple view** reduces the menus, the bar and the rail to the essentials; it is on at the very first launch and **Show everything** brings back every command (`view.simple.toggle`). **Sample project** with four sheets, to explore safely (`file.sample`).
- **Typical diagrams**: six more starter macros (reversing, star-delta, soft starter, lifting pump, impulse relay, safety relay). The simulation handles impulse relays, latching relays and double delays.
- **As in a professional schematic package**: error badges on the sheet during the live check (red error, orange warning); cross-reference jump contact ↔ coil and between sheet links, Ctrl+Shift+X (`tag.xref.goto`, a coil cycles through its contacts); project spreadsheet (tags, wires, terminals, cables) with sorting, filtering and bulk editing in one undo step (`window.data.table`).
- **Terminal strips**: bridges on several ranks (left/right), jumpers converted to bridges (`terminal.jumper.convert`), renumbering from a terminal (`terminal.renumber.from`), level numbering (`terminal.levels.naming`), wires per side (`terminal.capacity`), methods per root (`terminal.method.edit`, `terminal.method.update`), terminal sheet configurations (`terminal.genconfig`), placing a strip terminal (`terminal.place`).
- **Articles**: pin labels per channel, check and apply (`article.pins.check`, `article.pins.apply`), insertion by article (`article.insert`).
- **Tagging**: IEC 81346 aspect order (`tag.aspects.settings`), tree picker for function or location (`tag.aspect.pick`), aspect view (`tag.aspect.view`).
- **Macros**: variant families, filters and option points (`macro.smart.edit`, `macro.filter`, `macro.variant`, `macro.option.fill`); project generation from an XML description with options (`project.recipe.run`).
- **Export**: selection to Excel (`file.export.selection`) and named export configurations (`file.export.config.save`, `file.export.config.run`).
- **Panel layout**: automatic generation (`layout.generate`), equipment dimensions (`layout.dimension.auto`), ducts sized from the wires, ventilation or air-conditioning need in the thermal balance.
- **PLCs**: extension racks, common terminals on card sheets, cards in the bill of materials, linking a symbol to a channel (`plc.symbol.link`), I/O cross-references (`plc.io.cross.reference`), comparison with a program symbol table (`plc.program.link`).
- **Symbols**: tag and pin number positions adjustable in the editor.
- **Reports**: custom report created from a form (`report.custom.create`).
- **Terminal strips**: terminal diagram view (`terminal.diagram.view`).
- **Check**: repair of links to a missing symbol or wire (`project.repair`).
- **Help**: event log (`help.log.open`), search in the help (`help.search`), guided tutorial (`help.tutorial.start`), report a problem (`help.report.issue`).
- **Display and settings**: hideable toolbar (`view.toolbar.toggle`), refresh (`view.refresh`), display units mm or inches (`env.units.set`), project drawing standard (`env.standards.set`).
- **Equipment catalogue**: no manufacturer article is shipped any more, the starter database is empty; import the manufacturer's official file (BMEcat, Excel, CSV). Your existing databases are unchanged. **Help**: full third-party licences (`help.license.thirdparty`).

## 0.2.1

- Message boxes and third-party components in the interface language.

## 0.2.0

- Search for and install updates from the published releases (`help.update.check`).
