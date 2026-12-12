# Bekannte Einschränkungen

## Normen und Berechnungen

- **Keine Berechnung entspricht einer Norm.** Die Tabellen wurden aus dem Gedächtnis eingegeben und mit „À VALIDER par un électricien ou un bureau d'études“ (von einer Elektrofachkraft oder einem Planungsbüro zu validieren) gekennzeichnet. Die Testfälle sind manuelle Berechnungen, die nicht mit einer Veröffentlichung abgeglichen wurden.
- Gleichzeitigkeitsfaktor cmax standardmäßig 1,10 (zu validieren).
- Die Netzdaten (Kurzschlussleistung) werden nicht im Projekt gespeichert.
- Die Symbole und die ANSI-Kennzeichnungstabelle wurden nicht von einer Elektrofachkraft geprüft.
- Die Aufbauprüfung ist geometrisch, auf eingegebenen Schwellenwerten, ohne normativen Wert.

## Nicht verfügbare Funktionen

- Sammelschiene, Schemaansicht der Klemmen, Isolationsabstände.
- Gleichzeitiges Arbeiten mehrerer Personen im selben Projekt, 3D-Schaltschrank, ERP- oder PDM-Anbindung.
- Aufzeichnung von Befehlen (`macro.record`).
- Verknüpfung mit einem SPS-Programm.
- Grafische Erstellung eines Berichts.
- Wahl der Einheiten und der Zeichnungsnorm.
- Nebeneinander und überlappend angeordnete Fenster.
- Projektreparatur; Suche nach Aktualisierungen, Suche in der Hilfe, Tutorial.
- PDF-Import und proprietäre binäre Zeichnungsformate.

## Teilweise und nicht am Bildschirm geprüft

- Die WPF-Fenster (Verteiler, E/A-Assistent, Berichte, Aufbau) wurden logisch getestet, aber nicht am Bildschirm geprüft.
- Designs: Die Darstellung des WPF-Rahmens und der Screenreader (Sprachausgabe) wurden nicht geprüft.
- Der Druck wurde nicht auf einem realen Drucker geprüft.
- Die Darstellung erfolgt per Software; GPU-Rendering ist nicht verfügbar.

## Sprachen

- Oberfläche auf Französisch und Englisch. Die Meldungen von Berechnungen, Ausnahmen und Exporten bleiben auf Französisch.
- Die englische Übersetzung wurde nicht von einem Muttersprachler geprüft.
- Die Dokumentation liegt auf Französisch, Englisch, Deutsch und Spanisch vor (`docs/user/en`, `docs/user/de`, `docs/user/es`).
- Die Oberfläche auf Deutsch und Spanisch ist nicht verfügbar.
- Der Sprachwechsel wird erst nach einem Neustart wirksam.
- Meldungsfenster und Bereichsmenüs folgen der gewählten Sprache. Von Windows bereitgestellte Dialoge (Öffnen, Speichern, Drucken, Ordnerauswahl) bleiben in der Windows-Sprache.

## Erweiterungen

- Deklarative Erweiterungen laden keinen Code. Code-Erweiterungen sind vor einer stabilen Version nicht vorgesehen (siehe Entscheidung ADR-0014).
