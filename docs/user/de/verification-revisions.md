# Prüfung und Revisionen

## Prüfung

- **Projekt prüfen** (`check.project`, erledigt): fasst die Projektprüfungen in einem Bereich zusammen.
- **Prüfeinstellungen** (`check.settings`, erledigt): Schweregrad und Aktivierung jeder Regel. Jede Änderung bildet einen Rückgängig-Schritt.
- **Doppelte Kennzeichen erkennen** (`check.duplicate.tags`, erledigt).
- **Prüfbericht exportieren** (`check.export`, erledigt): Excel, CSV, PDF und JSON (`lammecad-check/1`). Ein veralteter Bericht wird vor dem Export neu berechnet.

## Prüfung und Konformität

`check.conformity` (`F6`) startet die Prüfungen vor dem Bau des Schaltschranks oder der Anlage, für Leistungs- und Steuerstromlaufplan, auch halb gezeichnet. Die Befunde stehen nach Schweregrad sortiert im Reiter Prüfung; ein Doppelklick springt zum Fehler.

- **Kurzgeschlossene Spule** (Fehler): beide Anschlüsse auf demselben Potential. **Spule ohne Rückleitung**: ein Anschluss verdrahtet, der andere frei.
- **Ungeschützte Last**: ein Motor oder eine Last teilt ein Potential mit einem Quellenanschluss, ohne Leistungsschalter, Sicherung oder Schütz dazwischen. Ein Querverweis oder Draht mit dem Namen einer Quelle (L1, +24 V…) zählt ebenfalls, außer eine gezeichnete Schutzeinrichtung speist dieses Potential.
- **Zu kleiner Drahtquerschnitt**: Querschnitt des Drahts (Drahttyp, z. B. „1,5 mm²") unter dem üblichen Querschnitt für den Nennstrom der Schutzeinrichtung (Attribut `rating` oder `calibre`, z. B. „16A"). Richtwerttabelle, zu bestätigen.
- **Masse ohne PE** (Fehler): Erdungsanschluss eines Geräts nicht verdrahtet. **Unpassende Drahtklasse**: Draht des PE-Potentials in einer anderen Klasse oder Draht der PE-Klasse auf einem anderen benannten Potential.
- Ebenfalls enthalten: Kurzschlüsse zwischen benannten Potentialen (Phasen, Neutralleiter, PE), freie Anschlüsse, Kontakte ohne Spule oder zu viele Kontakte, Spannungskonflikte, grün-gelber Draht außerhalb PE.

Es handelt sich um eine logische Prüfung des Plans: sie ersetzt weder eine Elektrofachkraft noch NF C 15-100 / IEC 60204-1.

## Simulation der Steuerung

`sim.toggle` (`Ctrl+F6`) schaltet in den Simulationsmodus, um den Plan vor der Verdrahtung des Schaltschranks zu testen. Ein Klick auf einen Taster betätigt ihn, solange die Maustaste gedrückt bleibt; ein Schalter, ein rastender Wahlschalter, ein Not-Halt oder ein Sensor wechselt bei jedem Klick.

- Spannungsführende Drähte sind rot, versorgte Lasten (Spulen, Leuchtmelder, Motoren) grün umrahmt, betätigte Geräte und erregte Spulen orange.
- Eine erregte Spule schaltet alle Kontakte mit derselben Kennzeichnung auf allen Blättern: Selbsthaltung, Verriegelungen und Hauptkontakte folgen.
- Zeitrelais: anzugs- oder abfallverzögerte Spule, Verzögerung aus dem Attribut `delay` (Standard 3 s), Zeitkontakte 55-56 / 57-58 oder 65-66 / 67-68…
- Ein Stromstoßschalter oder bistabiles Relais wechselt bei jedem Impuls den Zustand und behält ihn. Eine anzugs- und abfallverzögerte Spule verzögert beides.
- Im Leistungsteil gelten Schutzeinrichtungen als eingeschaltet: ein Motor läuft, wenn sein Schütz geschlossen ist. Ein Drehstrommotor braucht alle drei Phasen. Der Kontakt 95-96 / 97-98 eines Überlastrelais löst per Klick aus. Ein Quellenumschalter gilt als in Stellung I; ein Überspannungsableiter oder Auslöser leitet nicht.
- Ein Kurzschluss (Phase ohne Last mit Neutralleiter oder anderer Phase verbunden) wird gemeldet und violett gestrichelt angezeigt; ebenso ein Plan, der sich nicht stabilisiert (flatternde Relais).
- `sim.reset` setzt alles in Ruhestellung zurück. Die Simulation ändert das Projekt nicht und wird nicht gespeichert; jede Änderung am Plan beendet sie.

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
