# Known limitations

## Standards and calculations

- **No calculation complies with a standard.** The tables are entered from memory and marked "À VALIDER par un électricien ou un bureau d'études" (to be validated by an electrician or a design office). The test cases are manual calculations not checked against a publication.
- Diversity factor cmax 1.10 by default (to be validated).
- Network data (short-circuit power) are not saved in the project.
- The symbols and the ANSI tagging table have not been reviewed by an electrician.
- The panel layout check is geometric, on entered thresholds, with no normative value.

## Functions not available

- Clearance distances; electrical bus (the bus is a graphical line).
- Several people working in the same project at once, 3D cabinet, ERP or PDM link.
- PDF import and proprietary binary drawing formats.

## Partial and not checked on screen

- The WPF windows (tables, I/O wizard, reports, panel layout) have been tested by logic, but not checked on screen.
- Themes: the rendering of the WPF chrome and the screen reader (Narrator) have not been verified.
- Printing has not been verified on a real printer.
- Drawing is computed by the processor (Skia). The graphics card can take over, on trial: Settings › Drawing › Draw with the graphics card. The setting turns itself off on a remote desktop, a virtual machine or an unsuitable card.

## Languages

- Interface in French and English. Calculation, exception and export messages remain in French.
- The English translation has not been reviewed by a native reader.
- The documentation exists in French, English, German and Spanish (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- The German and Spanish interface is not available.
- The language change takes effect on restart.
- Message boxes and panel menus follow the chosen language. Windows-provided dialogs (open, save, print, folder picker) stay in the Windows language.

## Extensions

- Declarative extensions load no code. Code extensions are not planned before a stable version (see decision ADR-0014).
