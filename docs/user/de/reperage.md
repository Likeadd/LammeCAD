# Kennzeichnung und Querverweise

## Automatische Kennzeichnung

- **Automatische Kennzeichnung** (`tag.auto`, erledigt): fortlaufende Nummerierung, je Blatt, Blatt-Spalte, IEC 81346, ANSI und JIC.
- Einstellungen der Kennzeichnung (`tag.settings`): Kennzeichnungsvorlagen, mit Hinweis auf nicht definierte Felder. Eine ungültige Vorlage wird abgelehnt.
- **Neues Projekt** (fortlaufendes Schema): Die Vorlage „-{L}{N}“ wird im Projekt gespeichert (Produktbezeichnungskonvention nach IEC 81346: -Q1, -KM1, -X1). Ein bestehendes Projekt ohne gespeicherte Vorlage behält „{L}{N}“ (Q1, K1); die Vorlage bleibt in `tag.settings` änderbar und gilt nur für das fortlaufende Schema (ein danach gewähltes anderes Schema übernimmt seine eigene Vorlage).
- Kennzeichnung einer Auswahl (`tag.auto.selection`), Löschen (`tag.clear`), Sperren und Entsperren (`tag.lock`, `tag.unlock`).
- **Kennzeichen des Blatts neu nummerieren** (`tag.renumber.sheet`): berechnet die Kennzeichen des aktiven Blatts neu; ein gesperrtes Kennzeichen bleibt gleich.
- Die Umbenennung eines Kennzeichens wird an die Querverweise weitergegeben.
- **Kennzeichen zuweisen** (`component.tag.assign`): ordnet die ausgewählten Symbole dem Betriebsmittel eines bestehenden oder neuen Kennzeichens zu (bearbeitbare Liste); Bauteile ohne Symbol werden im selben Rückgängig-Schritt gelöscht.
- **Bauteileigenschaften** (`component.edit.properties`, Alt+Enter): Kennzeichen (Produkt „−“), Funktionscode, Artikel, Funktion „=“ und Aufstellungsort „+“ (IEC 81346). Bei Mehrfachauswahl werden unterschiedliche Werte als „(verschiedene)“ angezeigt, und nur geänderte Felder werden geschrieben.
- **Attribute bearbeiten** (`component.attribute.edit`): Schlüssel/Wert-Tabelle des Bauteils und des Symbols; nicht leerer Schlüssel (höchstens 64 Zeichen, eindeutig), Wert mit höchstens 4 096 Zeichen, leerer Wert = Attribut entfernt. Funktion, Aufstellungsort, Sperre und Artikel bleiben ihren eigenen Befehlen vorbehalten.
- Die ANSI-Kennzeichnungstabelle ist durch eine Elektrofachkraft **À VALIDER** (zu validieren).

## Aspekte nach IEC 81346

- **Reihenfolge der Aspekte** (`tag.aspects.settings`): Funktion dann Ort (=F+L-) oder umgekehrt. Die Präfixe bleiben die der Norm („=", „+", „-"). Kennzeichnung erneut ausführen, um sie anzuwenden.
- **Funktion oder Ort wählen** (`tag.aspect.pick`): bietet die bereits verwendeten Werte als Baum (Ebenen durch „." getrennt) oder einen neuen Wert an, für alle gewählten Betriebsmittel in einem Schritt.
- **Ansicht nach Aspekt** (`tag.aspect.view`): Betriebsmittel nach Funktion oder Ort geordnet, Ebene für Ebene, im Protokoll.

## Querverweise

- Spulen-/Kontakt-Querverweise und Potenzial-Querverweise, bei jeder Änderung neu berechnet.

## Einschränkungen

- **Blattweise neu nummerieren** (`tag.renumber.sheet`) ist noch nicht verfügbar. Die manuelle Leitungskennzeichnung (`wire.number.manual`) ist unter [Verdrahtung und Potenziale](cablage-potentiels.md) beschrieben.
- Die Querverweise werden bei jeder Änderung vollständig neu berechnet (keine inkrementelle Aktualisierung).

- **Kennzeichennummerierung zurücksetzen** (`component.number.reset`, Menü Betriebsmittel) nummeriert alle nicht gesperrten Kennzeichen des Projekts ab dem Anfang jeder Familie neu; die Anzahl der Änderungen wird vorher angezeigt, ein Rückgängig-Schritt.
