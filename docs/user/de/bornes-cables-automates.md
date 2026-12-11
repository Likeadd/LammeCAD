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
- **Automatische Adressierung** (`plc.address.auto`, teilweise). Die Adressformate sind konfigurierbar. Das Format „Position“ schreibt Adressen als Station : Rack : Karte : Kanal (Felder `{R}`, `{M}` und `{C}`). Auf einer gemischten Karte werden die Kanäle fortlaufend nummeriert (8 Eingänge, dann 8 Ausgänge: der erste Ausgang ist Kanal 8), damit zwei Kanäle nie dieselbe Adresse haben.
- **Kabel nach Herkunft/Ziel kennzeichnen** (`cable.tag.ends`): Das gewählte Kabel oder alle Kabel erhalten das Kennzeichen „Herkunft/Ziel“ aus den Kennzeichen ihrer Enden (z. B. SCHRANK/PUMPE); ein vergebenes Kennzeichen erhält „-2“. In einem Schritt rückgängig zu machen.
- **Prüfungen vor der Auslieferung** (`check.project`): Die Projektprüfung meldet als Information Kabel ohne Länge und belegte SPS-Kanäle ohne Kommentar.
- **E/A importieren** (`plc.io.import`, teilweise): Spalten Adresse, Signal (Mnemonik), Kommentar, Typ (DI, DO, AI, AO) und SPS (optional). Die Kanäle sind die der bereits angelegten Baugruppen: Eine unbekannte Adresse wird abgelehnt. Konflikte (abweichender Typ, doppelte Adresse, ersetzter Wert, Signal bereits von einem anderen Kanal belegt) werden im Protokoll vermerkt; nur ein einziger Rückgängig-Schritt.
- **SPS-Konfigurator** (`plc.configure`, `plc.configure.new`): Kennzeichen, CPU-Bestellnummer, Baugruppen über ihre Bestellnummer (Bezeichnung und Kanäle aus der Artikeldatenbank oder bereits verwendeten Baugruppen ergänzt, sonst Kanäle eingeben: `DI16`, `DO8`, `DI8 DO8`, `AI4`), dann Symbolname und Kommentar jedes Kanals (Einfügen einer Excel-Spalte möglich). „Anwenden“ legt die SPS, ihre Baugruppen, die Adressen, ein Konfigurationsblatt (Baugruppenträger und Tabelle) und ein Blatt pro Baugruppe (16 Kanäle pro Blatt) in einem einzigen Rückgängig-Schritt an oder aktualisiert sie. Jeder benannte Kanal erhält ein Kanalsymbol zum Anschluss von Sensoren und Aktoren; Kanäle ohne Namen werden als „Reserve“ gezeichnet. Auf diesen Blättern hinzugefügte Verdrahtung bleibt bei jeder Aktualisierung erhalten (`plc.folios.cards`). Kanalsymbole sind normale Projektsymbole: geprüft, auffindbar und verschiebbar (ihre Position bleibt erhalten). Ein Kanal ohne Namen gilt nicht als Fehler. Beim Löschen der SPS werden auch ihre gezeichneten Blätter und Kanalsymbole entfernt; eine bereits als Blätter erzeugte E/A-Liste (`plc.io.generate`) wird mit aktualisiert.
- Die Bibliothek enthält 40 generische SPS-Modelle (`assets/plc`). Es sind keine Herstellerdaten enthalten.
- Nicht verfügbar: Zuweisung eines Ein-/Ausgangs (`plc.io.assign`), Baugruppe hinzufügen (`plc.module.add`), E/A-Liste (`plc.io.list.report`), Prüfung (`plc.io.check`), Querverweise (`plc.io.cross.reference`), Symbolverknüpfung (`plc.symbol.link`), Programmverknüpfung (`plc.program.link`).

## Zubehör, Kabelaufbau und Spannungen

- **Klemmleistenzubehör** (`terminal.accessories`): Endhalter, Abschlussplatten oder Beschriftungen, einmal je bestückter Leiste in die Stückliste übernommen (z. B. `2*ENDHALTER; 1*PLATTE`). Ohne gewählte Leiste im Explorer gilt der Wert als Projektvorgabe; „-“ an einer Leiste: kein Zubehör.
- **Kabelaufbau**: in den Kabeleigenschaften Standard, geschirmt, verdrillte Paare oder geschirmt verdrillte Paare. Er erscheint in den Kabellisten.
- **Spannung des Potentials** (`wire.class.voltage`): gibt dem Potential der gewählten Drähte eine benannte Spannung (z. B. +24VDC); das Potential muss einen Namen tragen. Die Spannung folgt dem Potentialnamen und erscheint in der Draht- und Signalliste. Die Projektprüfung meldet zwei verschiedene Spannungen auf einem Potential.
