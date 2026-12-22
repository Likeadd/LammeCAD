# Zeichnen und Anzeige

## Zeichenwerkzeuge

- **Leitung zeichnen** (`draw.wire`, teilweise): orthogonale Leitung zwischen zwei Anschlusspunkten. Die Leitungen folgen einem verschobenen Symbol (siehe [Verdrahtung und Potenziale](cablage-potentiels.md)).
- **Polylinie zeichnen** (`draw.polyline`, teilweise).
- **Bus** (`draw.bus`): dicke orthogonale Linie (1 mm) für ein Leiterbündel, am Ende benannt (Name optional). Er ist rein grafisch: abgehende Leiter werden über Querverweise mit gleichem Label verbunden.
- **Alles auswählen** (`edit.select.all`, teilweise) und **Auswahl löschen** (`edit.delete`, teilweise, Delete-Taste).
- **Ansicht verschieben**: Mausrad gedrückt halten. Eine Ansichtsverschiebung verändert das Projekt nicht.
- **Schnell zeichnen**: Werkzeugtasten (W, S, C, T, N…), Wiederholung des letzten Befehls (Enter), zuletzt verwendete Symbole (Shift+S, Ctrl+1 bis 9), Orthogonalmodus (F8), Zoom auf Auswahl (Z): siehe [Einstellungen und Zeichenkürzel](parametres.md).

## Raster und Fangen

- **Raster anzeigen** (`view.grid.toggle`, F7) und **Am Raster fangen** (`view.snap.toggle`, F9): Ansichtseinstellungen, die von einer Sitzung zur nächsten erhalten bleiben und nie im Projekt gespeichert werden. Ohne Rasterfang bleiben Anschlüsse und Leitungsenden gefangen. Die Statusleiste zeigt „FANG: aktiv“ oder „inaktiv“.
- **Lineale** (`view.rulers.toggle`, Ctrl+R): Lineale in mm des Blatts oben und links.

## Bearbeiten

- **Ausschneiden**, **Kopieren**, **Einfügen** (Ctrl+X, Ctrl+C, Ctrl+V): Das Eingefügte folgt dem Cursor; R und Shift+R drehen, M spiegelt, ein Klick setzt ab, Esc bricht ab. **An gleicher Position einfügen** (Ctrl+Shift+V) behält die Koordinaten bei. **Duplizieren** (Ctrl+D) fügt eine um zwei Rasterschritte versetzte Kopie ein, ohne die Zwischenablage zu berühren.
- Eingefügte Symbole bilden immer ein **neues Betriebsmittel**: Ein allein kopierter Kontakt wird nicht der ursprünglichen Spule zugeordnet. Ein freies Kennzeichen bleibt erhalten (Ausschneiden und Einfügen), andernfalls wird es neu berechnet. Leitungsnummern werden nicht kopiert. Klemmen, Kabel und SPS werden nicht kopiert: Die Anzahl der verlorenen Verknüpfungen wird angezeigt.
- **Drehen** (R, Shift+R) und **Spiegeln** (M) transformieren die Auswahl; verbundene Leitungen folgen den Anschlüssen.
- **Umbenennen** (F2): Kennzeichen eines Betriebsmittels, Inhalt eines Textes oder Name des Blatts, wenn nichts ausgewählt ist.
- **Auswahl umkehren** (Ctrl+Shift+I), **Suchen** (Ctrl+F), **Suchen und Ersetzen** (Ctrl+H, Vorschau vor dem Anwenden, ein einziger Rückgängig-Schritt).

## Grafische Ausgaben

- PDF-Export und Druck: siehe [Import, Export und Druck](import-export-impression.md).

## Darstellung

- Die Darstellung wird vom Prozessor berechnet (Skia). Die Grafikkarte kann zur Probe übernehmen: Einstellungen › Zeichnen, «Draw with the graphics card». Die Einstellung schaltet sich auf einem Remotedesktop, einer virtuellen Maschine oder bei ungeeigneter Karte selbst ab.
- Das Design (hell, dunkel, hoher Kontrast) gilt für die Zeichenfläche und die Menüs.
