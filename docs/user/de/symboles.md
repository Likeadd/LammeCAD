# Symbole

## Symbol einfügen

- **Symbol einfügen** (`symbol.insert`, teilweise): setzt ein Symbol aus der Bibliothek auf das Blatt.
- **Symbolbibliothek durchsuchen** (teilweise).
- Die Bibliothek enthält 581 Symbole im JSON-Format, davon 421 IEC, 80 ANSI, 50 JIC und 30 ISO.

## Ersetzen

- **Symbol ersetzen** (`symbol.replace`): ändert das Symbol eines Elements und behält dabei Kennzeichen, Bauteil, Position und Leitungen. Die Anschlüsse werden über ihren Namen zugeordnet; existiert ein angeschlossener Anschluss nicht mehr, wird das Ersetzen abgelehnt, sofern nicht bestätigt wird (die Verknüpfungen werden dann gelöst). Ein Fenster zeigt die Symbole als Zeichnung; zuerst kommen diejenigen, die die angeschlossenen Leitungen behalten.
- **Bauteil ersetzen** (`component.replace`): dieselbe Operation für alle Vorkommen eines Symbols in der Auswahl, auf dem Blatt oder im Projekt, in einem Rückgängig-Schritt.

## Symbolbibliotheken

Eine **Bibliothek** ist eine Sammlung von Symbolen, Blöcken und Makros. Jedes Projekt wählt seine eigenen: nur deren Inhalt wird in den Listen und in der Suche angeboten.

- **Öffnen**: `symbol.bases` (Bereich Symbole der Leiste, Menü ≡ Einfügen); zum schnellen Wechsel die Schaltfläche oben im Bibliotheksbereich.
- **Mitgelieferte Bibliotheken**: IEC, ANSI, JIC und ISO, schreibgeschützt. **Eigene Bibliothek**: Ihre Symbole, Blöcke und Makros auf diesem Rechner (nichts wurde verschoben). **Neue Bibliothek**: je Kunde, Gewerk oder Maschine. **Gemeinsame Bibliothek**: ein Netzwerk- oder synchronisierter Ordner, den das ganze Team liest und erweitert.
- **Kontrollkästchen**: aktiviert die Bibliothek im geöffneten Projekt (ein Rückgängig-Schritt). Die Pfeile legen die Priorität fest: bei gleicher Kennung gewinnt die obere Bibliothek. Die Auswahl kann für neue Projekte übernommen werden.
- **Inhalt**: Symbole, Blöcke oder Makros wählen, dann einfügen, bearbeiten oder umbenennen, in eine andere Bibliothek kopieren oder verschieben, löschen; Strg oder Umschalt + Klick für mehrere. Der Vergleich zeigt die Unterschiede zwischen zwei Bibliotheken.
- **Entfernen**: die Dateien einer lokalen Bibliothek werden im Ordner `_retirees` abgelegt; eine gemeinsame wird nur vergessen. Bereits verwendete Symbole bleiben im Projekt gespeichert.
- **Projektsymbole aktualisieren** (`symbol.project.update`): übernimmt nach Bestätigung die Version der Bibliotheken. Ein Symbol, dessen verdrahteter Anschluss sich geändert hat, bleibt unverändert und wird gemeldet.
- **Blöcke und Makros**: `block.create` und `macro.create` speichern in der Standardbibliothek; sind mehrere Ihrer Bibliotheken aktiv, lässt sich im Formular eine andere wählen. Bei gleichem Namen gewinnt die obere Bibliothek.
- Ein Block oder Makro **nimmt die eigenen Symbole mit**, die der Zielbibliothek fehlen; ein vorhandenes Symbol wird nie ersetzt.
- Die Start-Makros folgen der IEC-Bibliothek, deren Symbole sie verwenden. Zum Ändern in eine eigene Bibliothek kopieren.
- Im Ordner einer Bibliothek: Symbole im Hauptordner, Unterordner `blocs` und `macros`.

## Zeichnung eines platzierten Symbols ändern

`symbol.edit.drawing` (Rechtsklick auf das Symbol) öffnet den Editor. Als Ziel wählen Sie **nur dieses Projekt** oder eine Bibliothek; ein Kontrollkästchen ersetzt alle gleichen Vorkommen im Projekt. Ein mitgeliefertes Symbol wird nie geändert: eine Kopie ersetzt es.

## Verknüpfung und Datenblatt

- **Verknüpfung** (`component.link.set`): http(s)-Adresse oder Dokument (PDF, Bild, Word, Excel, DXF…). Ein Dokument im Projektordner wird als relativer Pfad gespeichert. `component.link.open` öffnet es; bei einem Dokument wird nachgefragt, ein Programm wird immer abgelehnt.
- **Datenblatt** (`component.datasheet.open`): öffnet die im zugewiesenen Artikel gespeicherte Adresse.

## Symbol erstellen oder ändern (Symboleditor)

- **Neues Symbol** (`symbol.editor.new`): Kachel „Neues Symbol“ im Bereich Symbole der Leiste, Rechtsklick in der Bibliothek oder Menü ≡ Einfügen. Öffnet den Editor mit einem leeren Symbol.
- **Kopie des Symbols bearbeiten** (`symbol.editor.copy`, Rechtsklick „Kopie bearbeiten…“): kopiert jedes Symbol (mitgeliefert oder benutzerdefiniert) unter einer freien Kennung `user.…`. Ein mitgeliefertes Symbol wird nie geändert oder ersetzt.
- **Benutzersymbol bearbeiten** (`symbol.editor.edit`, Rechtsklick „Bearbeiten…“): nur für ein Symbol `user.…`.
- **Werkzeuge**: Auswahl, Linie, Polylinie (Doppelklick, Rechtsklick oder Enter zum Beenden), Rechteck, Kreis, Bogen (Mittelpunkt, Start, Ende im Uhrzeigersinn), Text, Anschluss, Einfügepunkt. Raster in 1-mm-Schritten angezeigt (5 mm hervorgehoben), Fangraster wählbar 0,5 / 1 / 2,5 / 5 mm, Mausrad = Zoom, mittlere Taste oder Leertaste + Ziehen = Schwenken, „Einpassen“ = alles anzeigen. Der Ursprung (Einfügepunkt) ist das blaue Kreuz.
- **Anschlüsse**: immer auf dem Anschlussraster von 5 mm gesetzt (eine Auswahl mit einem Anschluss wird in 5-mm-Schritten verschoben). Kennung, Klemmenbezeichnung (A1, 13…), Position und Typ werden im Reiter **Eigenschaften** eingestellt.
- **Eigenschaften**: Koordinaten, Radius, Winkel, Text, Höhe, Füllung und Stärke des ausgewählten Primitivs; eine ungültige Eingabe wird abgelehnt.
- **Metadaten**: Kennung (`user.…`, eindeutig), französischer und englischer Name, Kategorie, Norm, Typ (Spule, Schließer, Öffner, Wechsler, Leistungskontakt… : steuert die Kontakttabelle unter der Spule), Kennbuchstabe, Gerätefamilie, zugehörige Symbole (informativ), Schlüsselwörter, Einfügepunkt.
- **Kürzel des Editors** (nur in seinem Fenster, gleiche Bedeutung wie im Blatt): Ctrl+Z / Ctrl+Y Rückgängig / Wiederherstellen, Ctrl+C / Ctrl+X / Ctrl+V, Ctrl+A alles auswählen, Delete, R Drehung um 90°, M Spiegeln, Esc (Abbruch des Zeichnens, dann Auswahlwerkzeug), Ctrl+S Speichern, Ctrl+0 Einpassen.
- **Auffälligkeiten**: Liste, die bei jeder Änderung aktualisiert wird (Anschluss außerhalb des 5-mm-Rasters, doppelter Anschluss, leeres Primitiv, zu großes Symbol, ungültige oder bereits vergebene Kennung, Anschlussanzahl der Rolle…). Ein Klick wählt das fehlerhafte Element aus. **Speichern** wird abgelehnt, solange ein Fehler besteht; ein von einem mitgelieferten Symbol geerbter Anschluss auf dem 2,5-mm-Raster ist nur eine Warnung, solange er nicht verschoben wird.
- **Vorschau**: Das Kennzeichen („-K1“) und die Klemmennummern werden von LammeCAD automatisch platziert, wie auf dem Blatt; das Kontrollkästchen „Vorschau Kennzeichen und Klemmen“ zeigt sie an.
- **Im geöffneten Projekt bereits verwendetes Symbol**: Beim Speichern muss jeder angeschlossene Anschluss (Leitung, Klemme, Kabelader, SPS-Kanal) erhalten bleiben; verschwindet er oder bewegt er sich, obwohl eine Leitung dort endet, wird das Speichern **abgelehnt** und die betroffenen Leitungen werden aufgelistet. Andernfalls fragt LammeCAD, ob die Vorkommen aktualisiert werden sollen (alle folgen der Symbolkennung).
- **Benutzerbibliothek**: `%APPDATA%\LammeCAD\symbols` (eine Datei `.vsym` je Symbol, atomares Schreiben). Das Symbol erscheint sofort in der Bibliothek (Vorschaubild) und in der Schnellsuche (S).
- **Symbole importieren** (`symbol.user.import`): eine `.vsym` oder ein `.json`-Stapel (`lammecad-symbols/1`, höchstens 1 000 Symbole). Die Dateien werden vollständig geprüft; eine bereits vorhandene Kennung lehnt den gesamten Stapel ab.
- **Symbole exportieren** (`symbol.user.export`): das ausgewählte Benutzersymbol (`.vsym`) oder alle (`.json`). **Benutzersymbol löschen** (`symbol.user.delete`): abgelehnt, wenn es im geöffneten Projekt verwendet wird.
- **Position des Kennzeichens und der Klemmennummern**: In den Metadaten legt „Position des Kennzeichens“ (x;y, in mm im Koordinatensystem des Symbols) den Punkt unten rechts des Kennzeichens fest; in den Eigenschaften eines Anschlusses legt „Position der Nummer“ den Punkt unten links seiner Nummer fest. Leer: automatische Platzierung. Editorvorschau, Bildschirm, Druck, PDF und DXF verwenden dieselbe Position, die mit dem Symbol verschoben, gedreht und gespiegelt wird. Beim Umbenennen eines Anschlusses bleibt die Position seiner Nummer erhalten.

## Einschränkungen

- Die Bezeichnung wird nicht auf dem Symbol angezeigt.
- Zugehörige Symbole und Gerätefamilie werden gespeichert, aber von der Kontakttabelle noch nicht ausgewertet.
- Verwendete Benutzersymbole werden bei jedem Speichern **im Projekt gespeichert**: Das Projekt öffnet sich auf einem anderen Rechner identisch. Seine Version ist für dieses Projekt maßgeblich; hat Ihre lokale Bibliothek eine andere, wird sie nicht verwendet, und der Unterschied wird beim Öffnen im Protokoll gemeldet. Ein Projekt mit eingebetteten Symbolen lässt sich mit einer LammeCAD-Version vor dieser Funktion nicht öffnen. „Kopie speichern“ und die Wiederherstellungskopie betten nur die bereits im Projekt vorhandenen Symbole ein.
- Die Symbole wurden nicht normativ von einer Elektrofachkraft geprüft. Jedes Symbol vor realer Verwendung prüfen.
