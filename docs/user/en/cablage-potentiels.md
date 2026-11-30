# Wiring and potentials

## Wires

- **Draw a wire** (`draw.wire`, partial): orthogonal wire.
- **Automatic wire numbering** (`wire.number.auto`): see [Device tags and cross-references](reperage.md).
- **Wiring retention**: a wire follows a moved symbol. Limit: T-junction wires on a retained wire do not follow.
- **Wire classes (voltages)**: Alt+1 Power (Puissance), Alt+2 AC control (Commande AC), Alt+3 DC + control (Commande DC +), Alt+4 0 V DC, Alt+5 Neutral (Neutre), Alt+6 PE, Alt+7 High voltage (Haute tension), Alt+8 Signal/bus, Alt+0 automatic. Without a selection, the key chooses the class of the Wire tool and activates it; with wires selected, it gives the class to **their whole potential** (one undo step). In automatic mode, a wire pulled from a classified wire takes its class. Each class has its colour, thickness and line style on screen, on print and in PDF (PE dashed, signal dotted); the current class is displayed at the bottom of the sheet. **Check wire classes** (`wire.class.check`) reports potentials that mix classes (24 V connected to 230 V…). Colours editable per project (`wire.class.<id>.color` in #RRGGBB, `.width`, `.dash`); usual default colours, to be validated by your design office. The XML exchange export does not yet carry the class.
- **Manual wire tagging** (`wire.number.manual`, F2 on a wire): the number is carried by the **potential**; it is written and locked on all its wires. A number already locked on another potential is refused; an empty value returns the potential to automatic numbering, which never modifies a locked number.
- **Cut a wire in two** (`wire.break`, tool): click on the wire = cut at the snapped point, both parts remain on the same potential; Shift+click = cut with a gap of one grid step (two potentials, the 2nd part loses its number). Refused on an end or a bend. A cable core assigned to the wire remains on the 1st part (flagged).
- **Trace a wire** (`wire.trace`): highlights all members of the wire's potential, on all sheets, and lists them in the log; Esc clears the trace. Nothing is written to the project.
- **Assign a wire colour** (`wire.color.assign`): IEC 60757 code (BK BN RD OG YE GN BU VT GY WH PK TQ GNYE), on the selected wires or their whole potential. Green-yellow outside the PE potential: warning (verification rule "cable.wire-protective-color"). Table **À VALIDER** by an electrician/design office.
- **Calculate wire length** (`wire.length.calc`): **indicative, non-compliant** estimate, never saved: Manhattan distance between the centres of the panel layout elements at both ends (same cabinet, same face) + a reserve per end (150 mm by default, project setting "wire.length.reserve"). Cable ducts and routing paths are not taken into account. **À VALIDER** by an electrician/design office before real use.

## Potentials

- Potentials are **calculated** from junctions and pins; they are never entered or saved as project data.
- Potential-related anomalies appear in the Results panel.
- Potentials cover multi-pin devices.

## Limits

- **Draw a bus** (`draw.bus`) is not yet available.
- The colour of a wire is not yet rendered in the line.
