# Kommandozeile

Die Kommandozeile `voltcad` prüft, exportiert und vergleicht `.vcad`-Projekte **ausschließlich lesend**. Das Projekt wird nie verändert.

- `voltcad check`: führt die Prüfungen aus und liefert einen Exitcode je nach Schweregrad (`--fail-on`).
- `voltcad export`: exportiert einen Bericht oder die Prüfung (csv, xlsx, pdf oder json).
- `voltcad diff`: vergleicht zwei Revisionen oder zwei Dateien.

Die vollständige Syntax, die Optionen und die Exitcodes sind in [der CLI-Referenz](../../cli.md) beschrieben.

Die Prüfungen der Leistung und des Aufbaus sind Richtwerte. Text, JSON und Exporte weisen darauf hin.
