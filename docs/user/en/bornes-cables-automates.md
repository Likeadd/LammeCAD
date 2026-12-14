# Terminals, cables and PLCs

## Terminal strips

- **Generate a terminal rail** (`terminal.strip.generate`, partial).
- **Terminal diagram view** (`terminal.diagram.view`, right-click a terminal strip in the explorer): shows the strip's drawn sheet (terminals, bridges, wires and cables on each side). If it is missing or out of date it is first created or updated (one undo step); otherwise nothing is written.
- **Add a terminal** (`terminal.add`, partial) and **Automatic terminal numbering** (`terminal.number.auto`, partial).
- Terminals are numbered by level; the terminal-to-symbol link is limited to level 1.
- Not available: bridges between terminals (`terminal.bridge.add`), jumpers (`terminal.jumper.add`), reordering (`terminal.reorder`), schematic view of the terminals (`terminal.diagram.view`), connectors (`connector.create`, `connector.pin.assign`).

## Cables

- **Create a cable** (command `cable.new`, partial).
- **Assign a wire to a cable** (command `cable.assign-cores`, partial). The ends of a core are not yet connected to terminals by command.
- Cable checking (cores, IEC colours) is **À VALIDER**.
- **Cable properties** (`cable.properties`): unique tag, reference, type, number of cores (at least the assigned cores), cross-section, protective core, length, origin and destination (tag of a terminal strip, component or PLC); cable anomalies are displayed after validation.
- Not available: dedicated cable list (`cable.list.report`, see [Reports](rapports-catalogue.md)).

## PLCs

- **Input/output wizard** (`plc.io.wizard`, partial).
- **Automatic addressing** (`plc.address.auto`, partial). Addressing formats are configurable. The "Position" format writes addresses as station : rack : card : channel (fields `{R}`, `{M}` and `{C}`). On a mixed card, channels are numbered one after the other (8 inputs then 8 outputs: the first output is channel 8), so two channels never share an address.
- **Tag cables origin/destination** (`cable.tag.ends`): the selected cable, or every cable, takes the tag "origin/destination" from the tags of its ends (e.g. CABINET/PUMP); a tag already taken gets "-2". Undone in one step.
- **Pre-delivery checks** (`check.project`): project verification reports, as information, cables without length and assigned PLC channels without comment.
- **Import inputs/outputs** (`plc.io.import`, partial): columns Address (Adresse), Signal (mnemonic), Comment (Commentaire), Type (DI, DO, AI, AO) and PLC (Automate, optional). Channels are those of the cards already created; an unknown address is refused. Conflicts (different type, duplicate address, replaced value, signal already carried by another channel) are written to the log; a single undo step.
- **PLC configurator** (`plc.configure`, `plc.configure.new`): tag, CPU reference, cards entered by reference (designation and channels completed from the article base or cards already used, otherwise channels to enter: `DI16`, `DO8`, `DI8 DO8`, `AI4`), then symbolic name and comment of each channel (an Excel column can be pasted). "Apply" creates or updates the PLC, its cards, the addresses, a configuration sheet (rack and card table) and one sheet per card (16 channels per sheet) in a single undo step. Each named channel gets a channel symbol to which sensors and actuators are wired; channels without a name are drawn as "spare". Wiring added on these sheets is kept on every update (`plc.folios.cards`). Channel symbols are ordinary project symbols: checked, searchable and movable (their position is kept). A channel without a name is not reported as an issue. Deleting the PLC also removes its drawn sheets and channel symbols; an I/O list already generated as sheets (`plc.io.generate`) is refreshed with it.
- The library contains 40 generic PLC models (`assets/plc`). No manufacturer data is included.
- **Extension racks**: in the configurator, the "Rack" column puts a card on the main rack (0) or an extension rack (1, 2…); its position then reads "1.3". Two cards cannot share a slot on the same rack.
- **Common terminals**: each card sheet draws the common terminals after the channels: "M" for digital inputs, "L+" and "M" for the digital output supply, "M ana" for analog channels. This marking is generic (IEC 61131-2): check the actual pinout in the card's manual.
- **Bill of materials**: the reference of each card entered in the configurator is counted in the bill of materials (tag "plc:card").
- **Link symbol to an I/O** (`plc.symbol.link`): select a schematic symbol, then pick the channel from the list; same checks as `plc.io.assign`.
- **I/O cross-references** (`plc.io.cross.reference`): for each channel, the address, symbol name, channel symbol location and every use of the wired device (coil, contacts) with its sheet.column; written to the log, and exported to Excel/CSV when a file is given.
- **Link a PLC program** (`plc.program.link`): choose the symbol table exported by your programming software (CSV or Excel, columns Name, Address, Comment). "%IX0.0", "%I0.0", "I0.0" and "E0.0" are recognised as the same channel; markers, timers and blocks are ignored. Differences (address missing from the project or the program, different symbol or comment) are written to the log, then the software offers to take the program's names. The file path is stored on the PLC: running the command again repeats the comparison. A single undo step.

## Accessories, cable construction and voltages

- **Terminal strip accessories** (`terminal.accessories`): end stops, end plates or markers added once per non-empty strip in the bill of materials (e.g. `2*ENDSTOP; 1*ENDPLATE`). With no strip selected in the explorer, the value becomes the project default; "-" on a strip: no accessories.
- **Cable construction**: in the cable properties, standard, shielded, twisted pairs or shielded twisted pairs. It appears in the cable lists.
- **Potential voltage** (`wire.class.voltage`): gives a named voltage (e.g. +24VDC) to the potential of the selected wires; the potential must have a name. The voltage follows the potential name and appears in the wire and signal lists. The project check reports two different voltages joined on one potential.
