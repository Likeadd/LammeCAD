# Berichte und Artikelkatalog

## Berichte

- **Stückliste** (`report.bom`, teilweise): Gruppierung, Summen, Vorher-/Nachher-Vergleich (`report.bom.compare`). Ein unbekannter Preis bleibt leer.
- **Berichtsvorlagen** (`report.run`, teilweise): 16 Vorlagen, darunter Kabel, Klemmen, E/A, Leitungen und Blätter.
- **Verdrahtungs- und Einkaufslisten** (`report.run`): Einkaufsliste mit Preisen je Lieferant, Kabel je Ort, Kabeltypen mit Gesamtlänge, Verdrahtungsliste (ein Draht je Zeile, beide Enden, nach Drahtnummer sortiert) und Aderbeschriftungen (ein Schild an jedem Ende).
- **Berichtsdefinitionen** (`report.definition.load`, teilweise): Format `lammecad-report/1`. Ohne JSON zu schreiben: **Benutzerdefinierten Bericht erstellen** (`report.custom.create`). Wählen Sie Titel und Daten (Betriebsmittel, Drähte, Kabel, Klemmen, E/A, Stückliste…), dann die Spalten (kommagetrennte Kennungen, mit allen Feldern vorbelegt; « attr.nom » für ein Attribut), Sortierung, Gruppierung und Summen (Summe der numerischen Spalten). Der Bericht öffnet sich sofort im Fenster Berichte und kann in einer Datei gespeichert werden, um ihn in einem anderen Projekt zu laden.
- **Bericht als Blätter einfügen** (`report.insert`, teilweise): Eine Warnung weist darauf hin, dass von Hand auf einem erzeugten Blatt hinzugefügter Text bei der Neuerzeugung gelöscht wird.
- **Exportieren** (`report.export`): Excel (`.xlsx`, erledigt) und CSV (erledigt). Die Zellen sind gegen Formelinjektion geschützt.

## Abschlussblätter der Dokumentation

Für eine vollständige Dokumentation (Deckblatt, Inhaltsverzeichnis, Gliederung nach Abschnitten, Nummerierung 1 bis n, hierarchische PDF-Lesezeichen) siehe [Vollständige Elektrodokumentation](dossier.md): `report.dossier.generate`.

Bereich „Berichte“ der Leiste (Kacheln „Dokumentationsabschluss“ und „Aktualisieren“) und Menü Berichte.

- **Abschlussblätter der Dokumentation erzeugen** (`report.endfolios.generate`): Auswahl der Typen, der Position (am Projektende oder nach dem Blatt, dessen Nummer angegeben wird) und des Formats (standardmäßig A3 quer, A4, A2). Die Blätter tragen den Rahmen und das Schriftfeld des Projekts.
  - **Blattliste**: Nummer, Bezeichnung, Typ, Revision aller Blätter, einschließlich der erzeugten Blätter.
  - **Klemmleistenplan**: einer je Klemmleiste, im Raster von 6 mm (60 Klemmen je A3-Blatt). Klemmleiste (ein Kasten je Ebene, Nummern, „RES.“ für Reserven, Brücken durch Punkte verbunden mit Seitenverweis). Oberhalb (vorgelagert) und unterhalb (nachgelagert) vier Bänder ab der Klemmleiste: Leitungsnr., Ader (Nr. und Farbe), Kabel (Klammer: Kennzeichen, Typ, Querschnitt) und Querverweis (Ziel mit seiner Position „/Blatt.Spalte“, vertikaler Text von 2,5 mm; ein unbekanntes Kennzeichen wird „—“ geschrieben).
  - **Stückliste**: eine Zeile je Artikel (vollständige Kennzeichen über mehrere Zeilen, Blatt, Bezeichnung, Referenz, Hersteller, Menge), nach der Artikeldatenbank.
  - **Kabelliste**: Kennzeichen, Typ/Querschnitt, Aderanzahl, Länge falls bekannt, Herkunft, Ziel.
  - **Leitungskennzeichen**: Leitungsnummer, Herkunft (am weitesten vorgelagertes Ende im Schaltplan: Blatt, Spalte, Zeile), Ziel, Querschnitt/Farbe, Kabel/Ader, Blatt; „—“, wenn die Leitung nicht angeschlossen ist.
- Die Tabellen werden auf so viele Blätter verteilt wie nötig; die Kopfzeile wird auf jedem Blatt wiederholt.
- **Erzeugte Blätter aktualisieren** (`report.endfolios.update`): erzeugt die bereits erzeugten Blätter neu, ohne sie zu duplizieren (hinzugefügte oder entfernte Seiten, neue Klemmleisten, neu nummerierte Blattnummern). Eine Erzeugung oder Aktualisierung ist **ein einziger Rückgängig-Schritt**; es wird nichts geschrieben, wenn alles bereits aktuell ist.
- Die erzeugten Blätter sind im Explorer durch das Zahnradsymbol gekennzeichnet. Sie werden wie die anderen Blätter als PDF exportiert und gedruckt; ihr Inhalt wird in den Berichten nicht mitgezählt.
- **Ein erzeugtes Blatt wird nie überschrieben, wenn es von Hand geändert wurde** (Inhalt hinzugefügt, verschoben oder gelöscht): Der Vorgang wird abgelehnt, und die betroffenen Blätter werden aufgelistet. Die Gruppe kann dann **gelöst** werden: Ihre Blätter werden zu gewöhnlichen gezeichneten Blättern (unverändert beibehalten), und neue Blätter werden erzeugt.
- Nummerierung: **Gezeichnete Blätter werden nie neu nummeriert** (die Kennzeichen und Leitungsnummern `{F}` sowie die Querverweise bleiben korrekt). Die erzeugten Blätter erhalten freie Nummern: in der Lücke nach dem gewählten Blatt, wenn sie groß genug ist, andernfalls am Projektende (eine Meldung weist darauf hin). Bei der Aktualisierung behält jede Seite ihre Nummer; hinzugefügte Seiten erhalten die nächsten freien Nummern. Das bei der Erzeugung gewählte Format (A3, A4, A2) bleibt bei der Aktualisierung erhalten.
- Einschränkungen: Die Ebenen derselben Klemme teilen ihre Anschlüsse (höchstens zwei Ziele je Klemme, dann „+n“); die Blattliste ist eine einfache Tabelle ohne Revisionsspalten A/B/C; eine Brücke, die die Seite wechselt, hat nur einen Seitenverweis; kein Fortschrittsbalken (etwa 1,5 s für 2 000 Leitungen). Eine geänderte Gruppe lösen: Das Blatt und sein Inhalt behalten ihre Kennungen, der erzeugte Inhalt wechselt auf die Ebene „0“, eine neue Gruppe wird erzeugt. Der Inhalt der erzeugten Blätter wird von „Suchen und Ersetzen“ nicht berührt. Keine normative Prüfung; Layout durch Raster-Rendering geprüft, nicht am Bildschirm.

## Datenexplorer

- **Datenexplorer** (`window.data.explorer`, erledigt): Listen, Suche, Sortierung, Doppelklick zum Öffnen, Massenänderung mit Vorschau.
- **Gehe zu einem Element** (`window.goto`, Ctrl+G, erledigt): über Blattnummer oder über Element.
- **Zum verknüpften Element springen** (`window.goto.related`, Ctrl+Shift+G): öffnet von einem Symbol, einer Klemme, einer Klemmleiste, einem Kabel oder einem Aufbauelement aus die andere Ansicht desselben Objekts (Schaltplan, Klemmleiste, Aufbau); Auswahl aus einer Liste, wenn es mehrere gibt.

## Artikelkatalog

- Der Katalog ist eine `.vlib`-Datei. Er enthält 342 **fiktive** Artikel (Präfix `DEMO-`), die als Beispiel mitgeliefert werden. Es sind keine realen Herstellerreferenzen.
- **Bibliothek aktualisieren** (`library.update`, teilweise): aktualisiert die Referenzen des Projekts aus dem Katalog nach einer Vorschau; ein veralteter Plan wird abgelehnt. Die Symbolbibliothek ist davon nicht betroffen.
- **Herstellerkatalog importieren (BMEcat)** (`catalog.import.bmecat`): liest eine BMEcat-Datei 1.2 oder 2005 (einschließlich ETIM) als Datenstrom, ohne DTD und externe Entität, mit begrenzter Größe. Die Zusammenführungsregel wählen: *nur hinzufügen*, *aktualisieren* (fügt hinzu und führt zusammen, wobei lokale Symbole, Kanäle, Preise und der Aufbau erhalten bleiben) oder *ersetzen* (überschreibt vollständig). „Analysieren“ zeigt den Bericht (hinzugefügt, aktualisiert, unverändert, mit Begründung ignoriert, Warnungen). Die importierten Artikel tragen `Statut = À VALIDER` und die ETIM-Klasse, die Merkmale (Name, Wert, Einheit) und das http(s)-Datenblatt. Der **Preis** (`ARTICLE_PRICE` / `PRODUCT_PRICE`, Typ `net_customer`, sonst `net_list`, `gros_list`, `nrp`; Staffel ohne Untergrenze oder ≤ 1) wird durch die Basismenge `PRICE_QUANTITY` geteilt; ein Preis in einer anderen Währung als der des Katalogs wird **ignoriert** (nie umgerechnet), und ohne Katalogwährung wird die gelesene Währung im Bericht gemeldet. Das **Gewicht** und die **Abmessungen** (`ARTICLE_LOGISTIC_DETAILS`: `WEIGHT`, `WIDTH`, `HEIGHT`, `DEPTH`; Meter und Kilogramm nach BMEcat, optionales Attribut `unit`: mm, cm, m, in; g, kg, t, lb) werden in mm und kg umgerechnet; die Abmessungen werden nur übernommen, wenn alle drei Maße gültig sind (`LENGTH` wird nie einem anderen Maß zugewiesen). Jeder unlesbare oder außerhalb der Grenzen liegende Wert wird mit einer Warnung ignoriert: Es wird nichts erfunden. Die Familie stammt aus der Tabelle `assets/etim/etim-classes-familles.json` (**leer ausgeliefert, zu ergänzen und zu validieren**; eine in der Tabelle fehlende Klasse lässt die Familie leer).
- Der Import ist eine **Version des Katalogs**: Die Datei wird vor dem Schreiben gesichert und lässt sich über „Zu einer Katalogversion zurückkehren“ rückgängig machen (nicht über Ctrl+Z).
- **CSV-/Excel-Import**: Jede Spalte kann zu einem freien Merkmal werden (Auswahl „Attribut:…“ im Assistenten); Spalte „Zugehörige Artikel“ im Format `[n*]REF; …`.
- **Zugehörige Artikel**: *vorgeschlagene* Artikel (z. B. Schütz → Hilfsschalterblock), getrennt vom automatisch gezählten Zubehör. Sie erscheinen im Datenblatt des Artikels (Katalogfenster) und in der Eigenschaftenkarte; bei der Zuweisung eines Artikels bietet LammeCAD an, sie der Referenz des Bauteils (und damit der Stückliste) hinzuzufügen, im selben Rückgängig-Schritt.
- Schreibvorgänge des Katalogs laufen nicht über den Rückgängig-Verlauf des Projekts.

### Betriebsmittel auswählen

- **Doppelklick auf ein Symbol** (Werkzeug Auswahl) oder Alt+Enter: Das Fenster „Bauteileigenschaften“ öffnet sich. Dort lassen sich Name (Kennzeichen), Artikelnummern mit Mengen, Funktionscode, Funktion und Aufstellungsort ändern. „Speichern“ schreibt alles in einem einzigen Rückgängig-Schritt. Ein Doppelklick auf ein anderes Objekt öffnet den Inspektor.
- **Hinzufügen…** (neben den Artikelnummern) oder **Betriebsmittel auswählen** (`component.article.choose`, Eigenschaftenkarte, Rechtsklick, Modul Bauteile): Auswahlfenster.
  - Oben: Artikelnummer oder Stichwörter eingeben. Eine Nummer, die nicht im Katalog steht, kann unverändert übernommen werden.
  - Links: Kategorien (Leitungsschutzschalter, Motorschutzschalter, Relais, Schütze, Frequenzumrichter, Klemmen, Kabel, Verdrahtungskanäle, Gehäuse…) mit Anzahl. Kategorie und Polzahl stammen vom ausgewählten Symbol, sofern bekannt.
  - Mitte: Kriterien der Kategorie (Pole, Nennstrom, Charakteristik, Spulenspannung, Querschnitt, Abmessungen…). Es werden nur Werte angeboten, die zu den übrigen Angaben passen.
  - Ein Betriebsmittel mit unbekanntem Merkmal entfällt, sobald dieses Kriterium gewählt wird.
- **Mitgelieferter Katalog**: etwa 10 300 im Web erfasste Artikel von WAGO, Doepke und Fibox, vor dem realen Einsatz **ZU PRÜFEN**, dazu die Startdatenbank (Schneider, Siemens, ABB, Legrand…). Sie werden nur einmal in die Datenbank articles.vlib übernommen; vorhandene Artikel werden nie geändert, gelöschte kommen nicht zurück. `catalog.starter` ergänzt fehlende Artikel erneut.
- Verdrahtungskanäle sind nicht enthalten, und die einzigen Kabel sind vorkonfektionierte Leitungen: den offiziellen Herstellerkatalog importieren (`catalog.import.bmecat`, Excel oder CSV).

### Konnektivität des Artikels

- Jeder Kanal eines Artikels kann die Anschlussbezeichnungen des Geräts tragen (A1, A2; 13, 14, 23, 24 für zwei Kontakte); ein Kanal kann als Master markiert werden.
- **Nach Artikel einfügen** (`article.insert`): setzt mit einem Klick das Master-Symbol des gewählten Artikels, gekennzeichnet, mit Artikel und Anschlussbezeichnungen.
- **Anschlussbezeichnungen prüfen** (`article.pins.check`, auch in der Projektprüfung) und **Bezeichnungen des Artikels übernehmen** (`article.pins.apply`, ein Rückgängig-Schritt).

## Einschränkungen

- Das Anlegen eines benutzerdefinierten Berichts (`report.custom.create`) ist nicht verfügbar.
- Die visuelle Bearbeitung der Stücklistenspalten ist nicht verfügbar.
- Eine E/A-Baugruppe kann keinen Artikel tragen.
- Die Berichtsfenster wurden nicht am Bildschirm geprüft.
