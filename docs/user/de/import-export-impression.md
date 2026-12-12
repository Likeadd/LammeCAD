# Import, Export und Druck

## Import

- **Daten importieren** (`file.import.data`, erledigt): Betriebsmittel, Klemmen, Kabel und Artikel aus CSV oder Excel. Die Dateien werden als nicht vertrauenswürdig behandelt.
- Der Import erfolgt in zwei Schritten: genaue Vorschau der Meldungen und Aktionen, dann Anwendung.
- Richtlinie „alles oder nichts“: Der Import wird vollständig oder gar nicht angewendet.
- Die Anwendung bildet einen einzigen Rückgängig-Schritt.
- **DXF-Zeichnung importieren** (`file.import.dxf`, teilweise): nur ASCII-DXF (alle Versionen). Die Zeichnung wird zu inerter Geometrie (Linien, Polylinien, Kreise, Bögen, Ellipsen, Texte, aufgelöste Blöcke) auf LammeCAD-Ebenen, in einem neuen oder bestehenden Blatt, angepasst an das Blatt oder an den gewählten Maßstab; nie eine Leitung, ein Symbol oder ein Bauteil. Die Vorschau gibt die Zähler, die erkannten Einheiten und die nach Typ ignorierten Elemente an (SPLINE, HATCH, SOLID, Bemaßungen, Papierbereich). Eine Datei außerhalb der Sicherheitsgrenzen (Größe, Anzahl der Entitäten, Blockschachtelung) wird vollständig abgelehnt. Ein einziger Rückgängig-Schritt.
- **SEE Electrical Expert-Projekt importieren** (`file.import.assistant`, teilweise): Wählen Sie Ihre Datei `.seexpprj`. Es entsteht ein neues Projekt mit Blättern, Kennzeichen, Adernummern, Querverweisen, Klemmen, Kabeln, SPS-Kanälen, Artikelnummern (alle eines Geräts) und Revisionen. Die Schriftfeldangaben (Bezeichnung, Kunde, Auftrag, Anlagenadresse, Firma) füllen die Projektinformationen; Netzwerk- und Lichtwellenleiterverbindungen erhalten ihre Leitungsklasse. Ebenfalls übernommen: Unterzeichner und Daten jedes Blatts (der SEE-Ersteller wird zum Freigebenden, zu prüfen), benannte Spannungen der Potentiale, Endhalter der Klemmleisten mit bekannter Artikelnummer, geschirmte oder verdrillte Kabel und in andere Sprachen übersetzte Texte (Übersetzungsglossar). Die Pläne werden mit LammeCAD-Symbolen neu gezeichnet; ein Gerät ohne Entsprechung erhält eine vereinfachte Zeichnung mit exakten Anschlüssen. Der Bericht nennt alle Abweichungen: Lesen Sie ihn vor dem Anlegen des Projekts. Nicht übernommen: Symbole und Schriftfelder von SEE, Bilder, Schrankaufbau, erzeugte Listen (neu erzeugen). Schließen Sie das Projekt vor dem Import in SEE. Die Zuordnung ist von einer Elektrofachkraft zu prüfen.
- **Proprietäres binäres Zeichnungsformat importieren** (`file.import.binary-drawing`, zu tun): nicht unterstützt, lizenziertes Format ohne öffentliche Dokumentation. Umgehung: die Datei mit einem Drittwerkzeug, dessen Lizenz Sie besitzen, in ASCII-DXF umwandeln und dann „DXF-Zeichnung importieren“ verwenden.
- Nicht verfügbar: PDF- oder Bildimport; binäres DXF; Löschen per Import; Leeren eines Feldes per Import.

## Export

- **Daten exportieren** (`file.export.data`, erledigt): Listen als Excel oder CSV. Die Zellen sind gegen Formelinjektion geschützt.
- **Als PDF exportieren** (`file.export.pdf`, erledigt): Vektorformat, exakte Seitenabmessungen.
- **Aufbauplan exportieren** (DXF, `layout.export.dxf`, erledigt): DXF R12.
- PDF-Optionen: Lesezeichen, Querverweis-Links und **PDF/A-2b** (SkiaSharp). **PDF/A-3b wird nicht angeboten**: SkiaSharp erzeugt nur PDF/A-2b, und die Kennzeichnung der Datei wird nicht neu geschrieben. Eine minimale interne Kontrolle wird durch die Tests abgedeckt (XMP-Metadaten, eingebettete Schriften, keine Verschlüsselung, Links `/F 4`); sie **ersetzt keine** Validierung mit veraPDF.
- Nicht verfügbar: binäres DXF oder Version R2000 und höher, SVG und PNG im Stapel.

## Druck

- **Druckeinrichtung** (`file.page.setup`, erledigt): Format, Ausrichtung, Skalierung und Zentrierung. Jede Einstellung bildet einen Rückgängig-Schritt.
- **Druckvorschau** (`file.print.preview`, erledigt).
- **Drucken** (`file.print`, teilweise): Der Vektordruck wurde nicht auf einem realen Drucker geprüft. Seiten unterschiedlicher Größe sind im physischen Druck nicht geprüft.
- **Schriftfeld-Einstellungen** (`titleblock.settings`, erledigt): 2 integrierte Vorlagen.
- Logo und Revisionen: siehe „Logo und Revisionen des Schriftfelds“ weiter unten. Grafischer Schriftfeld-Editor und mehrere Bilder: siehe „Schriftfeld-Editor und Projektbilder“ weiter unten. Nicht verfügbar: XPS-Druck.

## Logo und Revisionen des Schriftfelds

- **Logo**: `titleblock.logo.set` (Menü Einfügen) speichert ein PNG- oder JPEG-Bild (höchstens 2 MiB und 8192 px) **im Projekt**; `titleblock.logo.remove` entfernt es. Das Logo wird im integrierten Schriftfeld `full` (gewählt über `titleblock.settings` oder `titleblock.insert`) und in jedem importierten Schriftfeld mit einer Bildzelle (Feld „image.logo“) angezeigt. Es erscheint am Bildschirm, im PDF und im Druck; das DXF erhält einen leeren Rahmen und den Text „logo“.
- **Neue Revision**: `titleblock.revision.new` fügt eine Zeile hinzu (Index A, B, C…, Datum `JJJJ-MM-TT`, Autor, Beschreibung). Option „Index auf geänderte Blätter übertragen“: Nur die Blätter, deren Inhalt sich seit der vorherigen Revision geändert hat, erhalten den neuen Index (beim ersten Mal alle). Das Schriftfeld `full` zeigt den Index des Blatts und die 3 letzten Revisionen; die Felder `revision.N.index|date|author|description` (N = 1 bis 6) stehen für ein importiertes Schriftfeld zur Verfügung.
- Alles ist in einem Schritt rückgängig zu machen (Ctrl+Z).

## Schriftfeld-Editor und Projektbilder

- **Öffnen**: `titleblock.design` (Menü Einfügen, „Schriftfeld-Editor…“). Man wählt ein Schriftfeld des Projekts (wird an Ort und Stelle geändert, seine Kennung bleibt gleich), ein integriertes Schriftfeld (wird unter einer neuen Kennung **kopiert**, zum Beispiel `extended-perso`: das integrierte wird nie geändert) oder ein leeres Schriftfeld.
- **Zeichnen**: Werkzeuge Auswahl, Beschriftung, Feld, Bild, Linie und Rahmen. Alles rastet am 1-mm-Raster ein und bleibt im Rahmen des Schriftfelds. Auswahl: Klick; Verschieben: Ziehen; Größe ändern: Griffe an den Enden einer Linie und an den Ecken eines Bildes; Pfeiltasten: 1 mm (Shift: 5 mm); Delete: löschen; Esc: ein Ziehen abbrechen; Mausrad: Zoom; mittlere Taste (oder Leertaste + Ziehen): Schwenken. Ein Ziehen zählt als ein einziger Rückgängig-Schritt.
- **Eigenschaften** einer Zelle: Beschriftung, Feld (Liste der Felder mit dem **tatsächlichen Wert** des Projekts: Projekt, Blatt, Eingaben des Schriftfelds, Revisionen, Variablen, Bilder), Texthöhe, Fett, Ausrichtung, maximale Länge, Position oder Rahmen des Bildes. Das Schriftfeld hat außerdem seine Breite, seine Höhe, seine Abstände zu den Blatträndern, seine Kennung (Kleinbuchstaben, Ziffern und „-“; nach dem Speichern festgelegt) und seinen Namen. Ungültige Werte werden unter den Eigenschaften aufgelistet und blockieren das Speichern.
- **Rückgängig / Wiederherstellen** (Schaltflächen, Ctrl+Z / Ctrl+Y in der Vorschau): eigener Verlauf des Editors, unabhängig von dem des Projekts, solange nichts gespeichert ist.
- **Speichern**: Das Schriftfeld wird zu einer im Projekt eingebetteten Definition (ein Rückgängig-Schritt des Projekts); es wird anschließend mit `titleblock.insert` oder `titleblock.settings` zugewiesen. **Exportieren (.vtb)** erzeugt die Austauschdatei, nach derselben Validierung wie beim Import. Das Schließen mit nicht gespeicherten Änderungen verlangt eine Bestätigung.
- **Mehrere Bilder**: `titleblock.images` („Projektbilder…“) verwaltet bis zu 8 Bilder (Kundenlogo, Firmenlogo, Zertifizierung…): hinzufügen, umbenennen, ersetzen, löschen (abgelehnt, solange eine Zelle oder das Projektlogo es verwendet; die betroffenen Schriftfelder werden aufgelistet). Eine Bildzelle bezeichnet ihr Bild über das Feld „image.<Name>“; der Name besteht aus 1 bis 32 Buchstaben, Ziffern oder „_“ und ist eindeutig; „image.logo“ bleibt das Projektlogo (`titleblock.logo.set`). Das Umbenennen eines Bildes aktualisiert die Zellen der Schriftfelder des Projekts; beim Ersetzen bleibt der Name erhalten, die Zellen folgen also. Eine Zelle, deren Bild nicht existiert, bleibt leer (gestrichelter Rahmen im Editor). Befehle: `titleblock.image.add`, `titleblock.image.rename`, `titleblock.image.replace`, `titleblock.image.remove`.
- Einschränkungen: immer nur ein ausgewähltes Element, kein Kopieren/Einfügen von Zellen, keine Textrotation; eine Textzelle wird über die Höhe ihres Textes in der Größe angepasst. Das Fenster wurde nicht am Bildschirm in einer interaktiven Sitzung geprüft.

## Unterzeichner, angehängte Dokumente und Übersetzung

- **Unterzeichner** (`folio.signatures`, `titleblock.signatures`): gezeichnet, geprüft und freigegeben von, mit Datum. Die Projektwerte gelten für alle Blätter; ein Blatt kann sie ersetzen. Schriftfeldfelder: titleblock.drawnBy, titleblock.drawnDate, titleblock.checkedBy, titleblock.checkedDate, titleblock.approvedBy, titleblock.approvedDate.
- **Angehängte Dokumente** (`file.attachment.add`, `file.attachment.export`, `file.attachment.remove`): Anleitungen, Prüfprotokolle oder Lieferantenpläne in der Projektdatei (12 MB je Datei, insgesamt 96 MB und 32 Dateien). LammeCAD öffnet sie nicht; es bewahrt sie auf und speichert sie wieder. Sie werden nicht in das Dokumentations-PDF übernommen.
- **Übersetzung** (`file.translation.export`, `file.translation.import`, `file.translation.language`): Projekttexte (freie Texte, Blatttitel, Beschreibung) als CSV-Tabelle exportieren, Spalten fr, en, de, es ausfüllen, als „CSV UTF-8“ speichern und wieder importieren. Texte, die im Projekt fehlen, werden gemeldet. Eine fehlerhafte Tabelle wird vollständig abgelehnt. Die Ausgabesprache übersetzt Druck, PDF und DXF; die Bearbeitung behält immer den Originaltext.
