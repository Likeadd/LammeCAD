# Klemmen, Kabel und SPS

## Klemmleisten

- **Klemmleiste erzeugen** (`terminal.strip.generate`, teilweise).
- **Schemaansicht der Klemmen** (`terminal.diagram.view`, Rechtsklick auf eine Klemmleiste im Explorer): zeigt das gezeichnete Blatt der Klemmleiste (Klemmen, Brücken, Drähte und Kabel auf jeder Seite). Fehlt es oder ist es veraltet, wird es zuerst erstellt oder aktualisiert (ein Rückgängig-Schritt); sonst wird nichts geschrieben.
- **Klemme hinzufügen** (`terminal.add`, teilweise) und **Automatische Klemmennummerierung** (`terminal.number.auto`, teilweise).
- Die Klemmen werden ebenenweise nummeriert; die Verknüpfung Klemme zu Symbol ist auf Ebene 1 beschränkt.
- **Brücken auf mehreren Reihen** (`terminal.bridge.add`): bis zu 4 Reihen links und 4 rechts je Klemme (`terminal.capacity`, das auch die Höchstzahl der Leiter je Seite festlegt, gemeldet von `terminal.check`). Zwei Brücken dürfen sich auf verschiedenen Plätzen überlappen.
- **Steckbrücken in feste Brücken umwandeln** (`terminal.jumper.convert`): jede Steckbrücke erhält den ersten freien Platz; nicht umwandelbare werden im Protokoll begründet.
- **Etagennummerierung** (`terminal.levels.naming`): erster Etagenname (1, A, a…) und Reihenfolge. **Ab hier neu nummerieren** (`terminal.renumber.from`): Nummern ab der gewählten Klemme gesperrt; doppelte Nummern werden abgelehnt.
- **Klemmleisten-Methoden** (`terminal.method.edit`): Einstellungen je Kennzeichen-Stamm (X, XP…) beim Anlegen der Leiste und für neue Klemmen; **Nach Methode aktualisieren** (`terminal.method.update`) wendet sie erneut an.
- **Generierungskonfigurationen** (`terminal.genconfig`): benannte Blattformate, eines davon als Standard.
- **Klemme aus der Leiste platzieren** (`terminal.place`): wählt eine noch nicht gezeichnete Klemme und platziert sie mit einem Klick, bereits verknüpft.
- Nicht verfügbar: Steckverbinder (`connector.create`, `connector.pin.assign`).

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
- **Erweiterungsbaugruppenträger**: Im Konfigurator legt die Spalte „Baugruppenträger“ eine Karte auf den Hauptträger (0) oder einen Erweiterungsträger (1, 2…); der Steckplatz lautet dann „1.3“. Zwei Karten können nicht denselben Steckplatz desselben Trägers belegen.
- **Gemeinsame Klemmen**: Jedes Kartenblatt zeichnet nach den Kanälen die gemeinsamen Klemmen: „M“ für digitale Eingänge, „L+“ und „M“ für die Versorgung der digitalen Ausgänge, „M ana“ für Analogkanäle. Diese Kennzeichnung ist allgemein (IEC 61131-2): Prüfen Sie die tatsächliche Belegung im Handbuch der Karte.
- **Stückliste**: Die im Konfigurator eingegebene Bestellnummer jeder Karte wird in der Stückliste gezählt (Kennzeichen „SPS:Karte“).
- **Symbol mit einem E/A verknüpfen** (`plc.symbol.link`): Schaltplansymbol auswählen, dann den Kanal aus der Liste wählen; gleiche Prüfungen wie `plc.io.assign`.
- **E/A-Querverweise** (`plc.io.cross.reference`): Für jeden Kanal Adresse, Symbolname, Ort des Kanalsymbols und alle Verwendungen des angeschlossenen Geräts (Spule, Kontakte) mit Blatt.Spalte; im Protokoll und als Excel/CSV-Export, wenn eine Datei angegeben ist.
- **SPS-Programm verknüpfen** (`plc.program.link`): Wählen Sie die von Ihrer Programmiersoftware exportierte Symboltabelle (CSV oder Excel, Spalten Name, Adresse, Kommentar). „%IX0.0“, „%I0.0“, „I0.0“ und „E0.0“ gelten als derselbe Kanal; Merker, Zeiten und Bausteine werden ignoriert. Abweichungen (Adresse fehlt im Projekt oder im Programm, anderer Name oder Kommentar) stehen im Protokoll, danach bietet die Software an, die Namen des Programms zu übernehmen. Der Dateipfad wird an der SPS gespeichert: Ein erneuter Aufruf wiederholt den Vergleich. Ein einziger Rückgängig-Schritt.

## Zubehör, Kabelaufbau und Spannungen

- **Klemmleistenzubehör** (`terminal.accessories`): Endhalter, Abschlussplatten oder Beschriftungen, einmal je bestückter Leiste in die Stückliste übernommen (z. B. `2*ENDHALTER; 1*PLATTE`). Ohne gewählte Leiste im Explorer gilt der Wert als Projektvorgabe; „-“ an einer Leiste: kein Zubehör.
- **Kabelaufbau**: in den Kabeleigenschaften Standard, geschirmt, verdrillte Paare oder geschirmt verdrillte Paare. Er erscheint in den Kabellisten.
- **Spannung des Potentials** (`wire.class.voltage`): gibt dem Potential der gewählten Drähte eine benannte Spannung (z. B. +24VDC); das Potential muss einen Namen tragen. Die Spannung folgt dem Potentialnamen und erscheint in der Draht- und Signalliste. Die Projektprüfung meldet zwei verschiedene Spannungen auf einem Potential.
