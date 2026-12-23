# Neuigkeiten

## Nächste Version

- **Kabellänge und Spannungsfall**: Der Querschnitt der gezeichneten Kabel berücksichtigt ihre Länge, im Motorabgang und im Schaltplan aus einer Liste. Ein zu langes Motorkabel erscheint in den Vorschlägen.

## 0.5.0

- **Automatik anhand der Artikelnummer**: Motorabgang mit Assistent (`auto.motor.feeder`), vollständiger Schaltplan aus der Liste von Motoren, Beleuchtung, Steckdosen und Heizung (`auto.installation`), Vorschläge mit Korrektur per Klick (`auto.proposals`), restliche Kontakte eines Geräts (`auto.device.complete`), Artikeldaten im Schaltplan (`auto.reference.sync`). Siehe [Zeichenautomatik](automatismes.md).
- **Start**: Die Anwendung wird vorkompiliert und ohne ungenutzte Sprachen ausgeliefert.
- **Musterschaltpläne**: Der Abgang mit Frequenzumrichter hat sein Netzschütz und seine Start/Stopp-Steuerung; die Beschriftungen von Wende- und Stern-Dreieck-Abgang überlappen nicht mehr.

## 0.4.0

- **DWG-Dateien**: Zeichnung importieren (`file.import.dxf`) und Blätter exportieren (`file.export.dwg`), ohne weitere Software.
- **Online-Werkstatt**: ihre Datei lässt sich direkt öffnen (`file.open.web`), mit Schriftfeld, Kabeln und Leiterquerschnitten; kein Konto nötig.
- **Grafikkarte**: beschleunigte Darstellung zur Probe, einzuschalten unter Einstellungen › Zeichnen.
- **Einstieg**: Ein Bereich begleitet den ersten Schaltplan und zeigt die Bereiche des Fensters, die Automatikfunktionen und nützliche Einstellungen; er öffnet sich bei jedem Start, bis „Do not show at launch“ angehakt ist (`help.gettingstarted.toggle`). Die Hilfe (`F1`) erscheint in einem LammeCAD-Fenster, mit Suche und der Seite [Ihr erster Schaltplan](premiers-pas.md).
- **Einfacher Einstieg**: Die **einfache Ansicht** (Simple view) reduziert Menüs, Leiste und Seitenleiste auf das Wesentliche; sie ist beim allerersten Start aktiv, **Show everything** bringt alle Befehle zurück (`view.simple.toggle`). **Beispielprojekt** mit vier Blättern zum gefahrlosen Erkunden (`file.sample`).
- **Typische Schaltpläne**: sechs weitere Start-Makros (Wendeschaltung, Stern-Dreieck, Sanftanlasser, Hebepumpe, Stromstoßschalter, Sicherheitsrelais). Die Simulation beherrscht Stromstoßschalter, bistabile Relais und doppelte Verzögerung.
- **Wie in einer professionellen Schaltplan-Software**: Fehlermarken auf dem Blatt während der laufenden Prüfung (rot Fehler, orange Warnung); Sprung über Querverweise Kontakt ↔ Spule und zwischen Blattverweisen, Strg+Umschalt+X (`tag.xref.goto`, eine Spule durchläuft ihre Kontakte); Projekttabelle (Kennzeichen, Drähte, Klemmen, Kabel) mit Sortieren, Filtern und Massenänderung in einem Rückgängig-Schritt (`window.data.table`).
- **Klemmleisten**: Brücken auf mehreren Rängen (links/rechts), Steckbrücken in Brücken umwandeln (`terminal.jumper.convert`), Neunummerierung ab einer Klemme (`terminal.renumber.from`), Etagennummerierung (`terminal.levels.naming`), Drähte je Seite (`terminal.capacity`), Methoden je Stamm (`terminal.method.edit`, `terminal.method.update`), Klemmenblatt-Konfigurationen (`terminal.genconfig`), Klemme der Leiste setzen (`terminal.place`).
- **Artikel**: Anschlussbezeichnungen je Kanal, prüfen und anwenden (`article.pins.check`, `article.pins.apply`), Einfügen nach Artikel (`article.insert`).
- **Kennzeichnung**: Reihenfolge der Aspekte nach IEC 81346 (`tag.aspects.settings`), Baumauswahl für Funktion oder Ort (`tag.aspect.pick`), Ansicht nach Aspekt (`tag.aspect.view`).
- **Makros**: Variantenfamilien, Filter und Optionspunkte (`macro.smart.edit`, `macro.filter`, `macro.variant`, `macro.option.fill`); Projekterzeugung aus einer XML-Beschreibung mit Optionen (`project.recipe.run`).
- **Export**: Auswahl nach Excel (`file.export.selection`) und benannte Exportkonfigurationen (`file.export.config.save`, `file.export.config.run`).
- **Aufbau**: automatische Erzeugung (`layout.generate`), Bemaßung der Betriebsmittel (`layout.dimension.auto`), Kabelkanäle nach den Drähten bemessen, Lüftungs- oder Klimatisierungsbedarf in der Wärmebilanz.
- **SPS**: Erweiterungsbaugruppenträger, gemeinsame Klemmen auf den Kartenblättern, Karten in der Stückliste, Verknüpfung eines Symbols mit einem Kanal (`plc.symbol.link`), E/A-Querverweise (`plc.io.cross.reference`), Vergleich mit einer Symboltabelle des Programms (`plc.program.link`).
- **Symbole**: Position von Kennzeichen und Anschlussnummern im Editor einstellbar.
- **Berichte**: benutzerdefinierter Bericht per Formular (`report.custom.create`).
- **Klemmleisten**: Schemaansicht einer Klemmleiste (`terminal.diagram.view`).
- **Prüfung**: Reparatur von Verknüpfungen auf ein fehlendes Symbol oder einen fehlenden Draht (`project.repair`).
- **Hilfe**: Ereignisprotokoll (`help.log.open`), Suche in der Hilfe (`help.search`), geführtes Tutorial (`help.tutorial.start`), Problem melden (`help.report.issue`).
- **Anzeige und Einstellungen**: ausblendbare Symbolleiste (`view.toolbar.toggle`), Aktualisieren (`view.refresh`), Anzeigeeinheiten mm oder Zoll (`env.units.set`), Zeichnungsnorm des Projekts (`env.standards.set`).
- **Betriebsmittelkatalog**: es werden keine Herstellerartikel mehr mitgeliefert, die Startdatenbank ist leer; die offizielle Datei des Herstellers importieren (BMEcat, Excel, CSV). Vorhandene Datenbanken bleiben unverändert. **Hilfe**: vollständige Lizenzen der Drittkomponenten (`help.license.thirdparty`).

## 0.2.1

- Meldungsfenster und Fremdkomponenten in der Sprache der Oberfläche.

## 0.2.0

- Suche und Installation von Aktualisierungen aus den veröffentlichten Versionen (`help.update.check`).
