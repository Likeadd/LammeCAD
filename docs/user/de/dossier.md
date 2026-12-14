# Vollständige Elektrodokumentation

Eine Dokumentation umfasst in dieser Reihenfolge: **Deckblatt, Inhaltsverzeichnis, Schaltpläne, Klemmleisten, Kabel und Leitungen, Aufbau, Stückliste**. LammeCAD verwaltet die Blätter (anlegen, nummerieren, nach Abschnitten ordnen) und erzeugt Deckblatt, Inhaltsverzeichnis und Abschlussblätter automatisch; der PDF-Export übernimmt die Gliederung.

## Blätter verwalten

Befehle aus dem Menü Einfügen und Bearbeiten sowie aus dem Kontextmenü eines Blatts im Projekt-Explorer. Jeder davon ist **ein einziger Rückgängig-Schritt**.

- **Neues Blatt** (`folio.add`): ein Fenster bietet den Typ an — Zeichnungsblätter (Stromlaufplan, Einlinienplan, Übersicht, Aufbau, SPS, Fluid, Sonstiges) oder generierte Blätter (Deckblatt, Blattliste, Stückliste, Klemmenplan, Kabelliste, Drahtliste) — dann Name und Position (am Ende oder nach dem aktiven Blatt).
- **Blatt davor / danach einfügen** (`folio.insert.before`, `folio.insert.after`): fügt neben dem aktuellen Blatt ein. Die Nachbarnummer wird verwendet, wenn sie frei ist; andernfalls werden die folgenden Blätter um 1 verschoben. Das neue Blatt bleibt im ausdrücklich festgelegten Abschnitt seines Nachbarn.
- **Blatt duplizieren** (`folio.duplicate`): kopiert Format, Schriftfeld, Abschnitt und Inhalt direkt hinter das Blatt. Die kopierten Betriebsmittel sind neue Betriebsmittel (Kennzeichen werden bei Konflikt neu berechnet, wie beim Einfügen). Ein **erzeugtes** Blatt (Dokumentation, Verteiler) wird nicht dupliziert: Es wird neu erzeugt.
- **Blatt nach oben / unten verschieben** (`folio.move.up`, `folio.move.down`): tauscht das Blatt mit seinem Nachbarn; freie Nummern (Lücken) bleiben erhalten.
- **Drag-and-drop im Explorer**: Ein Blatt auf ein anderes Blatt ziehen platziert es an dieser Stelle (beim Nach-unten-Ziehen hinter dem Ziel, beim Nach-oben-Ziehen davor) **und ordnet es dem Abschnitt des Ziels zu**; das Ziehen auf den Namen eines Abschnitts setzt es **ans Ende dieses Abschnitts**. Dieselbe Nummernlogik wie beim Verschieben nach oben / unten (die Nummern bleiben die der Positionen; im Automatikmodus sofortige Neunummerierung), **ein einziger Rückgängig-Schritt**. Ein Ablegen, das weder Position noch Abschnitt ändert, schreibt nichts.
- **Blatt löschen** (`folio.delete`): löscht das Blatt und seinen Inhalt (nie das letzte Blatt des Projekts).
- **Blätter neu nummerieren** (`folio.renumber`): Nummern von 1 bis n in der aktuellen Reihenfolge.

## Nummerierung

Die **Nummer** eines Blatts ist eine ganze Zahl (sie dient der Reihenfolge, den Querverweisen und dem Druck). Die **angezeigte Nummer** (Schriftfeld, Explorer, Inhaltsverzeichnis, PDF-Lesezeichen) wird daraus abgeleitet:

- **Präfix und Stellen**: in den Projekteinstellungen (`file.project.properties`) „Präfix der Blattnummerierung“ (z. B. `E-`) und „Stellen der Blattnummer“ (0 bis 4: 2 ergibt 01, 02…). Die Nummer 2 wird als „E-02“ angezeigt.
- **Ab einem Blatt** (`folio.renumber.from`): gibt dem gewählten Blatt seine Nummer und nummeriert die folgenden mit dem gewünschten Schritt (100, 110, 120…). Die vorherigen Blätter ändern sich nicht; die automatische Nummerierung wird dann ausgeschaltet.
- **Index**: `folio.number.set` fügt der berechneten Nummer einen Index hinzu (Blatt 2, Index „a“: „2a“).
- **Freie Nummer**: Derselbe Dialog akzeptiert eine frei gewählte angezeigte Nummer („Anhang 1“), die die berechnete Nummer ersetzt.
- **Modus**: „frei“ (Standard, bisheriges Verhalten: Lücken bleiben erhalten, `folio.renumber` nummeriert auf Anforderung neu) oder „automatisch“ (Einfügen, Duplizieren, Verschieben und Löschen nummerieren sofort von 1 bis n im selben Rückgängig-Schritt neu).

Die angezeigte Nummer wird **überall** übernommen: Schriftfeld, Explorer, Inhaltsverzeichnis, PDF-Lesezeichen, Bericht „Blattliste“ (Spalte „Nr.“; die laufende Nummer bleibt verfügbar, Spalte „Lfd. Nr.“), **Fußzeile des Ausdrucks**, **Texte der Querverweise** (unter der Spule, unter den Kontakten, Kontakttabellen, Potenzial-Querverweise, Berichte, E/A-Listen, Klemmleistenpläne) und PDF-Links der Querverweise. „Gehe zu“ akzeptiert die angezeigte Nummer (`E-02`, `2a`) und die Position `/E-02.3` sowie die laufende Nummer (`2`, `/2.3`). Die **Berechnung** der Querverweise (Blatt und Spalte des Feldes) ändert sich nicht: Nur der Text ändert sich. Mit der Standardnummerierung sind die Texte identisch mit denen von früher.

Leitungsnummern und Kennzeichen hängen nicht von der angezeigten Nummer ab.

## Abschnitte

Der **Abschnitt** eines Blatts ist: der, den Sie ihm zuweisen (`folio.section.set`), sonst der seines Typs (Deckblatt, Schaltpläne, Klemmleisten, Aufbau, Stückliste), sonst der seiner Gruppe bei einem erzeugten Blatt (Kabel und Leitungen, Inhaltsverzeichnis…). Ein freier Abschnitt („Leistung“, „Steuerung“) wird unter den Schaltplänen eingeordnet. Man gibt den Namen eines integrierten Abschnitts („Klemmleisten“) oder seinen freien Namen ein; leer stellt den automatischen Abschnitt wieder her.

Der Projekt-Explorer gruppiert die Blätter nach Abschnitt in der Reihenfolge der Dokumentation; das Inhaltsverzeichnis hat eine Spalte „Abschnitt“.

## Dokumentation erzeugen

Bereich „Berichte“ der Leiste (Kacheln „Vollständige Dokumentation“ und „Dokumentation aktualisieren“) und Menü Berichte.

- **Dokumentation erzeugen** (`report.dossier.generate`): die gewünschten Abschlussblätter (Klemmleistenpläne, Stückliste, Kabelliste, Leitungskennzeichen) und das Format wählen. Das **Deckblatt** und das **Inhaltsverzeichnis** werden immer erzeugt. Eine Bestätigung weist darauf hin, dass **alle** Blätter nach Abschnitt geordnet und von 1 bis n neu nummeriert werden. Die Aufbaublätter und die vorhandenen Schaltpläne werden ins Inhaltsverzeichnis übernommen. Das Ganze ist **ein einziger Rückgängig-Schritt**.
- **Blätter jedes Abschnitts nach angezeigter Nummer sortieren** (Option des Formulars, standardmäßig „Nein“): Vor der Nummerierung 1 bis n werden die gezeichneten Blätter desselben Abschnitts nach angezeigter Nummer in **natürlicher Reihenfolge** geordnet (2 vor 10, `E-2` vor `E-10`); die erzeugten Blätter folgen danach. Die Sortierung liest die angezeigte Nummer **vor** der Neunummerierung: Eine aus der Reihenfolge abgeleitete Nummer (ohne freie Nummer) ändert sich bei jeder Neunummerierung, sodass ein erneutes Sortieren eine Mischung aus freien und berechneten Nummern umordnen kann; mit freien Nummern ist das Ergebnis stabil.
- **Klemmleistenplan mit Etagen**: Eine Klemme mit mehreren Ebenen belegt **eine 6-mm-Spalte je Etage**; Leitungen, Adern, Kabel und Ziele jeder Etage sind in ihrer Spalte unter einer Zeile „Etage“ zu lesen, die den Namen der Etage angibt. Eine **Brücke, die die Seite wechselt**, wird bis zum Seitenrand gezeichnet (Linie und Verweis `P1 → 2`), am Rand der nächsten Seite fortgesetzt (`← 1 P1`) und durchquert die dazwischenliegenden Seiten.
- **Dokumentation aktualisieren** (`report.dossier.update`): erzeugt die bereits erzeugten Blätter neu (hinzugefügte oder entfernte Seiten, neue gezeichnete Blätter, neuer Kunde, neues Datum), ordnet neu und nummeriert neu. Es wird nichts geschrieben, wenn die Dokumentation aktuell ist.
- **Deckblatt**: Projektname, Kunde, Auftrag, Adresse, Autor, Datum des Erzeugungstages, aktueller Revisionsindex (wenn die Revisionstabelle nicht leer ist) und Projektbeschreibung, nach den Projekteigenschaften. Das **Logo** ist das des Schriftfelds (das „vollständige“ Schriftfeld zeigt eines an); das Deckblatt zeichnet kein Logo neu.
- **Stückliste**: eine Zeile je Artikel, gruppiert nach Hersteller und dann Referenz, mit vollständigen Kennzeichen, Blättern, Bezeichnung aus der Artikeldatenbank, Menge (mit „m“ für Meterware). Ein in der Datenbank fehlender Artikel wird mit „(unbekannter Artikel)“ aufgelistet; nichts wird ausgelassen (Betriebsmittel, Klemmen, Kabel, SPS, Aufbauelemente, Zubehör). Ein Symbol ohne Artikel ist kein Material und erscheint dort nicht.
- Wie alle erzeugten Blätter werden das Deckblatt und die Tabellen **nie überschrieben, wenn sie von Hand geändert wurden**: Der Vorgang wird abgelehnt, und die Blätter werden aufgelistet; man kann sie **lösen** (sie werden zu gewöhnlichen Blättern). Ein gelöstes Deckblatt wird nicht mehr aktualisiert; existiert ein gelöstes (oder von Hand geändertes) Deckblatt, **fragt** „Dokumentation erzeugen“: *Ja* ersetzt es durch ein neu erzeugtes Deckblatt (das alte wird mit seinem Inhalt gelöscht), *Nein* behält es und erzeugt kein neues Deckblatt, *Abbrechen* schreibt nichts. Nie ein stilles Duplikat.
- Die Auswahl **„Blätter jedes Abschnitts nach angezeigter Nummer sortieren“** des Formulars ist eine **Projekteinstellung** (mit der Erzeugung gespeichert, im selben Rückgängig-Schritt): „Dokumentation aktualisieren“ wendet sie anschließend ohne erneute Nachfrage an.
- Um nur Abschlussblätter **ohne** Neunummerierung der gezeichneten Blätter zu erzeugen, verwenden Sie die Befehle des [Dokumentationsabschlusses](rapports-catalogue.md#abschlussblätter-der-dokumentation).

## Varianten

Eine **Variante** ist eine Ausführung desselben Schaltschranks: 4 kW oder 7,5 kW, mit oder ohne Option. Alle bleiben in einem einzigen Projekt.

- **Anlegen**: `variant.manage` (Menü Revisionen), dann Neue Variante. Duplizieren übernimmt die Abwesenheiten und das Material einer vorhandenen Variante.
- **Vorhandensein**: Rechtsklick auf ein Symbol, eine Leitung oder ein Blatt, dann `variant.assign`. Ohne Einstellung ist ein Element überall vorhanden; ein fehlendes Blatt nimmt seinen Inhalt mit.
- **Material**: `variant.article` gibt dem ausgewählten Betriebsmittel anderes Material, nur in der aktiven Variante. Dasselbe Kennzeichen behält sonst sein gemeinsames Material.
- **Auswählen**: Schaltfläche „Variante: …“ in der Statusleiste oder das Fenster. Fehlende Elemente sind auf den Blättern abgeblendet und bleiben auswählbar.
- **Der aktiven Variante folgen**: Druck, PDF, DXF, XML, Listen, Stückliste, erzeugte Blätter, Schrankprüfungen und Projektprüfung. Dasselbe Kennzeichen in zwei verschiedenen Varianten gilt nicht als doppelt.
- **Vergleichen**: Das Fenster zeigt die Stücklistenunterschiede zweier Varianten und exportiert sie.
- **Trennen**: `variant.extract` schreibt eine Variante in ein eigenes Projekt.
- **Schriftfeld**: Die Variable `VARIANTE` zeigt den Namen der aktiven Variante.

Gut zu wissen:

- Ein gezeichnetes, kopiertes oder dupliziertes Element ist überall vorhanden, bis sein Vorhandensein eingestellt wird.
- Blattnummern ändern sich nicht: In einer Variante können Nummern fehlen. Die allgemeine Neunummerierung durch erzeugte Blätter ist dann ausgesetzt.
- Nach einem Variantenwechsel die erzeugten Listenblätter aktualisieren (Menü Berichte).
- Explorer, Suche und der Inhalt der Schrankansichten am Bildschirm zeigen immer das ganze Projekt.

## PDF-Export

Der PDF-Export (`file.export.pdf`) mit der Option „Lesezeichen“ erzeugt eine Gliederung **Abschnitt › Blatt**: ein Lesezeichen je Abschnitt (Deckblatt, Inhaltsverzeichnis, Schaltpläne, freie Abschnitte, Klemmleisten, Kabel und Leitungen, Aufbau, Stückliste) in der Reihenfolge der Dokumentation und darunter die Blätter „3 – Motorsteuerung“ (angezeigte Nummer und Titel). Die Querverweis-Links und die Option PDF/A bleiben verfügbar.

PDF-Metadaten: **Titel** = Projektname, **Autor** = Autor des Projekts, **Betreff** = Kunde – Auftrag.

## Einschränkungen

- Die Spalten „Blatt“ der anderen Berichte (Leitungen, Auffälligkeiten, Querverweise) bleiben die ganzzahlige laufende Nummer (numerische Sortierung und Filter).
- Ein PDF-Querverweis-Link wird nur erkannt, wenn die zitierte angezeigte Nummer die eines exportierten Blatts ist; zwei Blätter mit derselben angezeigten Nummer führen zum ersten.
- Die Sortierung nach angezeigter Nummer betrifft die erzeugten Blätter nicht, die den gezeichneten Blättern ihres Abschnitts folgen.
- Ein Klemmleistenplan mit Etagen fasst weniger Klemmen je Seite (6 mm × Anzahl der Etagen je Klemme); ab mehr als 4 Etagen werden die folgenden Ebenen in der 4. Spalte gelesen.
