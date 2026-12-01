# Known limitations

## Standards and calculations

- **No calculation complies with a standard.** The tables are entered from memory and marked "À VALIDER par un électricien ou un bureau d'études" (to be validated by an electrician or a design office). The test cases are manual calculations not checked against a publication.
- Diversity factor cmax 1.10 by default (to be validated).
- Network data (short-circuit power) are not saved in the project.
- The symbols and the ANSI tagging table have not been reviewed by an electrician.
- The panel layout check is geometric, on entered thresholds, with no normative value.

## Functions not available

- Closing a project, automatic saving, backup and emergency restoration, project properties.
- Cut, copy, paste, duplicate, find and replace, rename, invert selection.
- Grid and snap toggle, layers panel, tile and cascade of windows, command palette.
- Bus, wire cut, wire tracing, wire colours, wire length.
- Symbol editor, symbol replacement, blocks.
- Macros: no macro over several sheets (power and control must be on the same sheet), no macro stored in the project, no update of occurrences already placed, no command recording (`macro.record`); PLCs and I/O channels are not carried (see [Macros](macros.md)).
- Connectors, bridges, jumpers, schematic view of the terminals.
- Creating a custom report, multi-table synoptic.
- Zones, automatic arrangement, clearance distances.
- Units, drawing standard, paths and general settings (preferences).
- Update, search help, tutorial, what's new.
- Project repair.
- DXF, PDF or image import; proprietary formats.

## Partial and not checked on screen

- The WPF windows (tables, I/O wizard, reports, panel layout) have been tested by logic, but not checked on screen.
- Themes: the rendering of the WPF chrome and the screen reader (Narrator) have not been verified.
- Printing has not been verified on a real printer.
- Rendering is software-based; GPU rendering is not available.

## Languages

- Interface in French and English. Calculation, exception and export messages remain in French.
- The English translation has not been reviewed by a native reader.
- The documentation exists in French, English, German and Spanish (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- The German and Spanish interface is not available.
- The language change takes effect on restart.

## Extensions

- Declarative extensions load no code. Code extensions are not planned before a stable version (see decision ADR-0014).
