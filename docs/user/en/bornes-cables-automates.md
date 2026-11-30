# Terminals, cables and PLCs

## Terminal strips

- **Generate a terminal rail** (`terminal.strip.generate`, partial).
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
- **Automatic addressing** (`plc.address.auto`, partial). Addressing formats are configurable.
- **Import inputs/outputs** (`plc.io.import`, partial): columns Address (Adresse), Signal (mnemonic), Comment (Commentaire), Type (DI, DO, AI, AO) and PLC (Automate, optional). Channels are those of the cards already created; an unknown address is refused. Conflicts (different type, duplicate address, replaced value, signal already carried by another channel) are written to the log; a single undo step.
- The library contains 40 generic PLC models (`assets/plc`). No manufacturer data is included.
- Not available: assignment of an input/output (`plc.io.assign`), adding a module (`plc.module.add`), I/O list (`plc.io.list.report`), checking (`plc.io.check`), cross-references (`plc.io.cross.reference`), symbol link (`plc.symbol.link`), program link (`plc.program.link`).
