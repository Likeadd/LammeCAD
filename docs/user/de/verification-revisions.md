# Prüfung und Revisionen

## Prüfung

- **Projekt prüfen** (`check.project`, erledigt): fasst die Projektprüfungen in einem Bereich zusammen.
- **Prüfeinstellungen** (`check.settings`, erledigt): Schweregrad und Aktivierung jeder Regel. Jede Änderung bildet einen Rückgängig-Schritt.
- **Doppelte Kennzeichen erkennen** (`check.duplicate.tags`, erledigt).
- **Prüfbericht exportieren** (`check.export`, erledigt): Excel, CSV, PDF und JSON (`lammecad-check/1`). Ein veralteter Bericht wird vor dem Export neu berechnet.

## Revisionen

Eine Revision ist ein benannter Schnappschuss des Projekts.

- **Revision anlegen** (`project.revision.create`, erledigt).
- **Revisionsliste** (`project.revision.list`, erledigt).
- **Revisionen vergleichen** (`project.revision.compare`, erledigt): Format `lammecad-diff/1`.
- **Revision wiederherstellen** (`project.revision.restore`, erledigt): Wiederherstellung in einem Rückgängig-Schritt.
- **Revision löschen** (`project.revision.delete`, erledigt).

## Erweiterungen

- **Erweiterungen verwalten** (`env.plugins.manage`, teilweise): deklarative Erweiterungen (`lammecad-plugin/1`, `lammecad-rules/1`). Eine Erweiterung wird anhand ihres Fingerabdrucks genehmigt; eine geänderte Erweiterung wird deaktiviert.
- **Es wird kein Erweiterungscode geladen.** Siehe [Bekannte Einschränkungen](limites.md).

## Einschränkungen

- **Projekt reparieren** (`project.repair`, Menü Prüfung): sucht Verknüpfungen auf ein nicht mehr vorhandenes Symbol oder einen Draht (Klemmenebene, SPS-Kanal, Ende oder Draht einer Kabelader), etwa nachdem die Datei außerhalb von LammeCAD geändert wurde. Jede Korrektur wird im Protokoll aufgeführt; nach Bestätigung werden die Verknüpfungen in einem Rückgängig-Schritt aufgehoben. Sonst wird nichts geändert (Kennzeichen, Adressen, Nummern): andere Mängel meldet weiterhin die Prüfung.
- **Ereignisprotokoll** (`help.log.open`, Menü Hilfe): alles, was im Protokollbereich erscheint, sowie unerwartete Fehler, wird auch in « events.log » geschrieben (Einstellungsordner, `%APPDATA%\LammeCAD`), sitzungsübergreifend; ab 2 MB wird die Datei zu « events.1.log ». Nützlich für den Support.
- Zusammenführen von Revisionen, Ignorieren eines Befunds und überlagerter grafischer Vergleich sind nicht verfügbar.
- Der Rückgängig-Verlauf wird nicht gespeichert: Nach dem erneuten Öffnen ermöglicht nur die Revision die Rückkehr zu einem früheren Stand.
