# Verification and revisions

## Verification

- **Verify the project** (`check.project`, done): aggregates the project checks in a panel.
- **Verification settings** (`check.settings`, done): severity and activation of each rule. Each change forms an undo step.
- **Detect duplicate device tags** (`check.duplicate.tags`, done).
- **Export the verification report** (`check.export`, done): Excel, CSV, PDF and JSON (`lammecad-check/1`). A stale report is recalculated before export.

## Verification and compliance

`check.conformity` (`F6`) runs the checks before building the cabinet or the installation, on the power and control diagrams, even half drawn. Findings are sorted by severity in the Verification tab; a double click goes to the fault.

- **Shorted coil** (error): both terminals on the same potential. **Coil without return**: one terminal wired, the other free.
- **Unprotected load**: a motor or load shares a potential with a source terminal, with no breaker, fuse or contactor in between. A cross-reference or wire named like a source (L1, +24 V…) also counts, unless a drawn protection feeds that potential.
- **Wire section too small**: wire section (wire type, e.g. "1.5 mm²") below the usual section for the protection rating (`rating` or `calibre` attribute, e.g. "16A"). Indicative table, to be validated.
- **Earth terminal without PE** (error): an equipment earth terminal is not wired. **Wire class mismatch**: a wire of the PE potential in another class, or a PE-class wire on another named potential.
- Also included: short circuits between named potentials (phases, neutral, PE), free pins, contacts without coil or in excess, voltage conflicts, green-yellow wire outside PE.

This is a logical check of the diagram: it replaces neither a qualified electrician nor NF C 15-100 / IEC 60204-1.

## Control simulation

`sim.toggle` (`Ctrl+F6`) switches to Simulation mode to test the diagram before wiring the cabinet. Clicking a push button operates it while the mouse button is held; a switch, latching selector, emergency stop or sensor toggles on each click.

- Live wires are red, powered loads (coils, lamps, motors) are framed in green, operated devices and energised coils in orange.
- An energised coil switches every contact with the same tag, on every folio: self-hold, interlocks and power contacts follow.
- Timers: on-delay or off-delay coil, delay read from the `delay` attribute (3 s by default), timed contacts numbered 55-56 / 57-58 or 65-66 / 67-68…
- An impulse or latching relay changes state at each pulse and keeps it. A coil with both on-delay and off-delay delays both.
- On the power side, protections are assumed to be armed: a motor runs when its contactor is closed. A three-phase motor needs all three phases. The 95-96 / 97-98 contact of an overload relay trips with a click. A source changeover switch is assumed to be in position I; a surge arrester or a release does not conduct.
- A short circuit (phase linked to neutral or another phase with no load) is reported and shown dashed in purple; so is a diagram that does not settle (chattering relays).
- `sim.reset` puts everything back at rest. The simulation does not change the project and is not saved; any change to the diagram stops it.

## Revisions

A revision is a named snapshot of the project.

- **Create a revision** (`project.revision.create`, done).
- **Revision list** (`project.revision.list`, done).
- **Compare revisions** (`project.revision.compare`, done): format `lammecad-diff/1`.
- **Restore a revision** (`project.revision.restore`, done): restoration in one undo step.
- **Delete a revision** (`project.revision.delete`, done).

## Extensions

- **Manage extensions** (`env.plugins.manage`, partial): declarative extensions (`lammecad-plugin/1`, `lammecad-rules/1`). An extension is approved by fingerprint; a modified extension is disabled.
- **No extension code is loaded.** See [Known limitations](limites.md).

## Limits

- **Repair the project** (`project.repair`, Check menu): looks for links pointing to a symbol or wire that no longer exists (terminal level, PLC channel, end or wire of a cable core), for example after the file was changed outside LammeCAD. Each fix is listed in the log; after confirmation the links are cleared in one undo step. Nothing else is changed (tags, addresses, numbers): other issues stay reported by the check.
- **Event log** (`help.log.open`, Help menu): everything shown in the Log panel, plus unexpected errors, is also written to « events.log » (settings folder, `%APPDATA%\LammeCAD`), from one session to the next; past 2 MB the file becomes « events.1.log ». Useful for support.
- Merging revisions, ignoring a finding and overlaid graphical comparison are not available.
- The undo history is not persistent: after reopening, only the revision allows going back.
