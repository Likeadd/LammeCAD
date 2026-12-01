# Klemmen, Kabel und SPS

## Klemmleisten

- **Klemmleiste erzeugen** (`terminal.strip.generate`, teilweise).
- **Klemme hinzufügen** (`terminal.add`, teilweise) und **Automatische Klemmennummerierung** (`terminal.number.auto`, teilweise).
- Die Klemmen werden ebenenweise nummeriert; die Verknüpfung Klemme zu Symbol ist auf Ebene 1 beschränkt.
- Nicht verfügbar: Brücken zwischen Klemmen (`terminal.bridge.add`), Steckbrücken (`terminal.jumper.add`), Neuordnung (`terminal.reorder`), Schemaansicht der Klemmen (`terminal.diagram.view`), Steckverbinder (`connector.create`, `connector.pin.assign`).

## Kabel

- **Kabel anlegen** (Befehl `cable.new`, teilweise).
- **Ader einem Kabel zuordnen** (Befehl `cable.assign-cores`, teilweise). Die Aderenden werden per Befehl noch nicht an Klemmen angeschlossen.
- Die Prüfung der Kabel (Adern, IEC-Farben) ist **À VALIDER** (zu validieren).
- **Kabeleigenschaften** (`cable.properties`): eindeutige Kennzeichnung, Referenz, Typ, Aderanzahl (mindestens die zugeordneten Adern), Querschnitt, Schutzleiterader, Länge, Herkunft und Ziel (Kennzeichen einer Klemmleiste, eines Bauteils oder einer SPS); Auffälligkeiten des Kabels werden nach der Bestätigung angezeigt.
- Nicht verfügbar: eigene Kabelliste (`cable.list.report`, siehe [Berichte](rapports-catalogue.md)).

## SPS

- **E/A-Assistent** (`plc.io.wizard`, teilweise).
- **Automatische Adressierung** (`plc.address.auto`, teilweise). Die Adressformate sind konfigurierbar.
- **E/A importieren** (`plc.io.import`, teilweise): Spalten Adresse, Signal (Mnemonik), Kommentar, Typ (DI, DO, AI, AO) und SPS (optional). Die Kanäle sind die der bereits angelegten Baugruppen: Eine unbekannte Adresse wird abgelehnt. Konflikte (abweichender Typ, doppelte Adresse, ersetzter Wert, Signal bereits von einem anderen Kanal belegt) werden im Protokoll vermerkt; nur ein einziger Rückgängig-Schritt.
- Die Bibliothek enthält 40 generische SPS-Modelle (`assets/plc`). Es sind keine Herstellerdaten enthalten.
- Nicht verfügbar: Zuweisung eines Ein-/Ausgangs (`plc.io.assign`), Baugruppe hinzufügen (`plc.module.add`), E/A-Liste (`plc.io.list.report`), Prüfung (`plc.io.check`), Querverweise (`plc.io.cross.reference`), Symbolverknüpfung (`plc.symbol.link`), Programmverknüpfung (`plc.program.link`).
