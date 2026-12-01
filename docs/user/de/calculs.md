# Verteiler, Stromkreise und Berechnungen

**Dauerhafter Warnhinweis**: „Berechnungen als Entwurfshilfe, von einer fachkundigen Person zu validieren“. Keine Berechnung entspricht einer Norm. Die Tabellen werden ohne Abgleich mit einer Veröffentlichung eingegeben und sind **À VALIDER** (zu validieren). Jeder Bildschirm und jeder Export, der ein Ergebnis anzeigt, trägt diesen Hinweis.

## Verteiler und Stromkreise

- **Fenster Verteiler und Stromkreise** (`power.boards`, teilweise): Tabelle, Bilanz je Verteiler, Auffälligkeiten, Berechnung je Stromkreis.
- **Neuer Verteiler** (`power.board.new`), **Verteiler bearbeiten** (`power.board.edit`), **Verteiler löschen** (`power.board.delete`, löscht auch seine Stromkreise und seine Übersichtsschaltplan-Seiten): erledigt.
- **Neuer Stromkreis** (`power.circuit.new`), **Bearbeiten** (`power.circuit.edit`), **Löschen** (`power.circuit.delete`): erledigt.
- Jedes Anlegen, Ändern oder Löschen bildet einen Rückgängig-Schritt.

## Phasenausgleich

- **Phasen ausgleichen** (`power.balance`, erledigt): Vorschau, dann Anwenden in einem Rückgängig-Schritt.

## Berechnungen

- **Netzdaten** (`power.network.settings`, teilweise): Netzdaten, darunter die Kurzschlussleistung. Diese Daten werden **nicht im Projekt gespeichert** (nur Sitzung). Ohne Eingabe sind Ik, Auswahl der Schutzeinrichtung, thermische Belastung und Netzform TN/IT/TT „nicht auswertbar“.
- **Stromkreise berechnen** (`power.calc`, teilweise): Querschnitt, Spannungsfall, Ik, thermische Belastung, Schutz bei Fehlern, Auswahl des Leistungsschalters, Selektivität. Jedes Ergebnis gibt seinen Wert, sein Urteil, seine Gründe und seine Annahmen an, einschließlich der Standardwerte (Faktor cmax 1,10, zu validieren).
- Die thermische Belastung verwendet pauschal 0,1 s für einen Leistungsschalter; für eine Schmelzsicherung ist sie nicht auswertbar.

## Übersichtsschaltplan

- **Übersichtsschaltplan des Verteilers erzeugen** (`sld.generate`, erledigt): idempotente Erzeugung; vom Benutzer angelegte Blätter werden nie verändert.
- **Mehrverteiler-Übersicht** (`sld.synoptic.generate`): nicht verfügbar.

## Export

- **Bilanz und Berechnungsbericht exportieren** (`power.export`, erledigt): Excel und PDF, mit dem Hinweis.
