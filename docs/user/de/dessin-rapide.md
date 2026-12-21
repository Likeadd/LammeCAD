# Schnelles Zeichnen

Funktionen, um einen Schaltplan schnell und sauber zu zeichnen. Jede davon ist **ein einziger Rückgängig-Schritt** (`edit.undo`). Die Kürzel sind die Standardkürzel; sie lassen sich in `env.shortcuts.config` ändern, die vollständige Liste steht unter [Tastenkürzel](raccourcis.md).

## Symbol auf eine Leitung setzen

Mit dem Werkzeug **Symbol einfügen** (`symbol.insert`) übernimmt das Vorschau-Symbol, das über einer Leitung schwebt, deren Ausrichtung (Kontakt, Spule, Klemme, Sicherung…); beim Klick wird die Leitung **unter dem Symbol aufgetrennt** und ihre beiden Hälften werden an die Durchgangsanschlüsse angeschlossen. Ein dreipoliger Kontakt trennt je Pol eine Leitung auf. Eine eingegebene Leitungsnummer bleibt an der ersten Hälfte; ist die automatische Leitungsnummerierung aktiv, werden die Leitungen sofort neu nummeriert, **im selben Rückgängig-Schritt** wie das Setzen.

- **Alt** beim Klicken gedrückt gehalten setzt das Symbol, ohne die Leitung aufzutrennen.
- **Einstellungen › Zeichnen › „Leitung auftrennen, wenn ein Symbol daraufgesetzt wird“** (Einstellungsschlüssel draw.insert.onwire) deaktiviert das Auftrennen für alle Platzierungen; der Befehl `draw.insert.onwire.toggle` schaltet die Einstellung um (kein Standardkürzel). Die Einstellung wird in den Oberflächeneinstellungen gespeichert (nie im Projekt).
- Ein Symbol, dessen Anschluss auf einen vorhandenen Anschluss fällt, rastet zuerst dort ein (Anschlüsse haben Vorrang vor jedem anderen Fangpunkt).
- Nur eine orthogonale Leitung wird aufgetrennt, und nur wenn beide Durchgangsanschlüsse auf dasselbe Segment fallen.

## Getrenntes Rasterfangen

- `view.snap.toggle` (`F9`): Raster für Leitungen und Formen (bisheriges Verhalten).
- `view.snap.symbols.toggle` (`Shift+F9`): Raster für **Betriebsmittel** (Setzen und Verschieben von Symbolen). Ist es deaktiviert, wird das Symbol frei gesetzt, aber seine Anschlüsse rasten weiterhin an benachbarten Anschlüssen, Leitungsenden und Mittelpunkten ein.
- `view.snap.text.toggle` (`Ctrl+F9`): Raster für Texte.

Schnelltaste **`G`** (`view.snap.quick`): schaltet das Rasterfangen um, wie `F9`, und zeigt eine kurze Meldung in der Statusleiste („Raster: ein, Schritt 5 mm"). Länger als 0,4 s gehalten, wirkt sie nur während des Drückens: beim Loslassen kehrt der vorherige Zustand zurück.

**`Umschalt+G`** (`view.grid.step.next`): nächster Rasterschritt des aktiven Blatts (1 / 2,5 / 5 / 10 mm), mit dem Blatt gespeichert und rückgängig zu machen. Das angezeigte Raster lichtet sich beim Herauszoomen von selbst.

**Fangen in der Mitte der Rahmenspalten** (`view.snap.frame.toggle`, ohne Standardkürzel): beim Platzieren oder Verschieben eines Symbols rastet der Einfügepunkt in der Mitte der nächsten Rahmenspalte (und -zeile) ein, innerhalb eines Rasterschritts. Standardmäßig aus.

Die drei Einstellungen werden in den Oberflächeneinstellungen gespeichert (nie im Projekt). Ist das allgemeine Raster (`F9`) ausgeschaltet, wird kein Raster angewendet.

## Mehrfachleitungen

**Mehrfachleitungen** (`draw.wire.multi`, `Shift+W`) zeichnet in einem Zug einen Satz paralleler Leiter: **L1 L2 L3**, **L1 L2 L3 N**, **L1 L2 L3 N PE** oder **L+ M**. Das Formular fragt nach dem Satz und dem **Abstand** (1 bis 100 mm, standardmäßig 5 mm; 10 mm, um auf die Pole eines dreipoligen Schützes zu treffen).

Die Bedienung entspricht dem Leitungswerkzeug (L-förmige Knicke, `Ctrl` = zuerst vertikal, Klick auf einen Anschluss oder `Enter` zum Beenden, `Esc` zum Abbrechen). Der erste Leiter folgt dem Cursor, die anderen sind **links von der Zeichenrichtung** versetzt, die Knicke bleiben parallel. Jeder Leiter erhält die Leitungsklasse seiner Rolle (Leistung, Neutralleiter, PE, Steuerung DC +, 0 V) und die IEC-60757-Farbe dieser Klasse; die erzeugten Leiter sind ausgewählt. Klassen und Farben sind Zeichenkonventionen: **À VALIDER** (zu validieren) durch das Planungsbüro.

## In konstantem Abstand wiederholen

**In konstantem Abstand wiederholen…** (`edit.repeat.array`, `Ctrl+Shift+D`) kopiert die Auswahl N-mal (1 bis 200) mit einem horizontalen und vertikalen Abstand in mm (Vorschlag: Breite der Auswahl plus ein Rasterschritt). Kennzeichen mit Konflikt erhalten die nächsten freien Nummern nach den Projektregeln (`-K1` → `-K2`, `-K3`…), wie beim Einfügen. Die **Klemmen**, von denen eine Ebene auf ein wiederholtes Symbol verweist, werden für jede Kopie in derselben Klemmleiste mit **hochgezählter Nummer** nachgebildet (`5` → `6`, `7`…: die Endzahl, auf die erste freie Nummer der Klemmleiste; `X-9` → `X-10`). Eine Nummer ohne Endziffer (`PE`, `N`) ergibt eine Kopie ohne Nummer, die gemeldet wird. Die Kopien sind ausgewählt. Für eine einfache versetzte Kopie `edit.duplicate` (`Ctrl+D`); um das letzte Symbol erneut einzufügen `symbol.last` (`Shift+S`).

## Kontakt von einer Spule

Wählen Sie die Spule (oder einen der Kontakte) eines gekennzeichneten Betriebsmittels aus, dann **Kontakt des Betriebsmittels setzen…** (`contact.from.coil`, `Shift+C`). Die Liste bietet je Art einen Kontakt (Schließer, Öffner, Wechsler, Leistung) aus der Bibliothek der Norm der Spule an, mit der Anzahl bereits gesetzter Kontakte und der angegebenen Kapazität (Attribut `contacts`, z. B. `2NO+1NF`); eine Art, deren Kapazität erreicht ist, wird nicht mehr angeboten, eine Art ohne angegebene Kapazität wird weiterhin angeboten. Der Kontakt wird wie ein gewöhnliches Symbol gesetzt (Drehen `R`, Spiegeln `M`, Auftrennen einer überfahrenen Leitung), aber er **schließt sich dem Betriebsmittel an**: Kennzeichen übernommen, Spulen-/Kontakt-Querverweis aktualisiert.

**Anschlussbezeichnungen aufeinanderfolgender Kontakte** (IEC 60445 / EN 50005): Die Ordnungsziffer (Reihenfolge des Kontakts unter den Hilfskontakten des Betriebsmittels) steht vor der Funktionsziffer der Definition: erster Schließer `13-14`, zweiter Schließer `23-24`, dann Öffner `31-32`, Wechsler `41-42-44`…; Leistungskontakte: Die Pole folgen aufeinander (`1-2`, `3-4`, `5-6`…). Die Bezeichnungen gehören zum **gesetzten Symbol** (Attribute `pin.label.<broche>`), die Definition der Bibliothek wird nie verändert; sie werden am Bildschirm, auf Papier, in der Kontakttabelle unter der Spule und in den Verbindungslisten übernommen. Der erste Kontakt behält die Bezeichnungen seiner Definition. Nummerierungskonvention: **À VALIDER** (zu validieren) durch das Planungsbüro.

## Ausrichten und verteilen

Auf eine Auswahl aus Symbolen, Texten und Formen (die mit den Anschlüssen verbundenen Leitungen folgen):

| Befehl | Kürzel |
|---|---|
| Links ausrichten (`edit.align.left`) | `Alt+Shift+Left` |
| Rechts ausrichten (`edit.align.right`) | `Alt+Shift+Right` |
| Oben ausrichten (`edit.align.top`) | `Alt+Shift+Up` |
| Unten ausrichten (`edit.align.bottom`) | `Alt+Shift+Down` |
| Horizontal zentrieren (`edit.align.center.h`) | `Alt+Shift+H` |
| Vertikal zentrieren (`edit.align.center.v`) | `Alt+Shift+V` |
| Horizontal verteilen (`edit.distribute.h`) | `Alt+Shift+J` |
| Vertikal verteilen (`edit.distribute.v`) | `Alt+Shift+K` |

Die Ausrichtung erfolgt an der Hüllfläche der Auswahl; das Verteilen gleicht die Abstände zwischen den Hüllflächen an (mindestens drei Elemente, die äußeren bewegen sich nicht). Erzeugter Inhalt wird abgelehnt.

## Nummerierung und Kennzeichnung in Echtzeit

Bereits verfügbar: `wire.number.auto` und die Option „Leitungen beim Zeichnen nummerieren“ nummerieren die Potenziale (ein zusammengeführtes Potenzial erhält nur eine Nummer); die automatische Kennzeichnung beim Setzen und Einfügen folgt den Projektregeln (`tag.settings`). Leitungen, die durch ein Makro, ein Einfügen oder ein Auftrennen am Symbol gesetzt werden, folgen denselben Regeln.

## Projektmakros

Siehe [Makros](macros.md): `macro.create.project` und `macro.project.save` binden ein Makro in die Projektdatei ein; blattübergreifende Makros, Aktualisierung von Vorkommen, Ersetzen und Umbenennen sind dort beschrieben.

## Schneller zeichnen

- **Draht ab einem Anschluss**: mit dem Auswahlwerkzeug startet ein Klick auf einen freien Anschluss einen Draht; der nächste Klick (anderer Anschluss, Draht oder Punkt) beendet ihn mit einer orthogonalen Führung um die Symbole. Esc bricht ab. Ein bereits verdrahteter Anschluss wird wie bisher ausgewählt.
- **Ausrichtungshilfen**: beim Platzieren oder Verschieben eines Symbols verbinden gestrichelte Linien seine Anschlüsse mit ausgerichteten Anschlüssen anderer Symbole.
- **Favoriten auf den Ziffern**: `1` bis `9` platzieren das n-te Favoritensymbol der Bibliothek (Rechtsklick auf ein Symbol, Zu Favoriten hinzufügen); `Ctrl+1` bis `Ctrl+9` bleiben die zuletzt verwendeten Symbole, `Enter` wiederholt das zuletzt platzierte Symbol (nächstes Kennzeichen automatisch), `S` öffnet die Schnellsuche.
- **Vorlagenblätter**: `folio.add.power` erstellt ein Blatt mit den Schienen L1, L2, L3, N und PE; `folio.add.control` ein Blatt mit 24 V oben und 0 V über dem Schriftfeld. Die Schienen sind nummerierte Drähte (gesperrte Nummer) der passenden Drahtklasse.
- Bereits vorhanden: Kontakt von der Spule aus (`contact.from.coil`, `Shift+C`), Mehrfachdrähte (`Shift+W`), Platzieren auf einem Draht, der ihn auftrennt, Verbindungspunkt beim Beenden auf einem Draht, Kopieren mit Neunummerierung der Kennzeichen.
