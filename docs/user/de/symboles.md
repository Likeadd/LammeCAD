# Symbole

## Symbol einfügen

- **Symbol einfügen** (`symbol.insert`, teilweise): setzt ein Symbol aus der Bibliothek auf das Blatt.
- **Symbolbibliothek durchsuchen** (teilweise).
- Die Bibliothek enthält 581 Symbole im JSON-Format, davon 421 IEC, 80 ANSI, 50 JIC und 30 ISO.

## Ersetzen

- **Symbol ersetzen** (`symbol.replace`, teilweise): ändert das Symbol eines Elements und behält dabei Kennzeichen, Bauteil, Position und Leitungen. Die Anschlüsse werden über ihren Namen zugeordnet; existiert ein angeschlossener Anschluss nicht mehr, wird das Ersetzen abgelehnt, sofern nicht bestätigt wird (die Verknüpfungen werden dann gelöst).
- **Bauteil ersetzen** (`component.replace`): dieselbe Operation für alle Vorkommen eines Symbols in der Auswahl, auf dem Blatt oder im Projekt, in einem Rückgängig-Schritt.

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

## Einschränkungen

- Attributtexte lassen sich im Editor nicht positionieren: Das Kennzeichen und die Klemmennummern werden von der Darstellung automatisch platziert; die Bezeichnung wird nicht auf dem Symbol angezeigt.
- Zugehörige Symbole und Gerätefamilie werden gespeichert, aber von der Kontakttabelle noch nicht ausgewertet.
- Verwendete Benutzersymbole werden bei jedem Speichern **im Projekt gespeichert**: Das Projekt öffnet sich auf einem anderen Rechner identisch. Seine Version ist für dieses Projekt maßgeblich; hat Ihre lokale Bibliothek eine andere, wird sie nicht verwendet, und der Unterschied wird beim Öffnen im Protokoll gemeldet. Ein Projekt mit eingebetteten Symbolen lässt sich mit einer LammeCAD-Version vor dieser Funktion nicht öffnen. „Kopie speichern“ und die Wiederherstellungskopie betten nur die bereits im Projekt vorhandenen Symbole ein.
- Die Symbole wurden nicht normativ von einer Elektrofachkraft geprüft. Jedes Symbol vor realer Verwendung prüfen.
