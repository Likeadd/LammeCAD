# Erste Schritte

## Projekt

- **Beim Start** öffnet sich das Fenster maximiert, und der Startbildschirm verlangt, ein Projekt zu erstellen oder zu öffnen. Ein neues Projekt muss vor Arbeitsbeginn auf dem Computer gespeichert werden; das Schließen des Startbildschirms beendet LammeCAD. Ein per Doppelklick geöffnetes Projekt überspringt diesen Bildschirm; eine Wiederherstellungskopie eines nie gespeicherten Projekts muss zuerst gespeichert werden (Ablehnen führt zum Startbildschirm zurück).
- **Bildschirmgröße**: Jedes Fenster passt auf den Bildschirm, der es zeigt (nie größer, nie teilweise außerhalb); ein zu hohes Fenster scrollt seinen Inhalt. Auf einem niedrigen Bildschirm (unter 700 Punkten nach Anwendung der Oberflächenskalierung, zum Beispiel 1366 × 768 bei 125 % oder 1024 × 600) werden gestapelte Bereiche zu Registerkarten eines Bereichs: Eigenschaften, Bibliothek und Vorschau rechts, Explorer, Verlauf und Ebenen links. Ein gespeichertes Layout hat Vorrang.
- **Neues Projekt** (`file.new`, teilweise) und **Projekt öffnen** (`file.open`, teilweise): Ein Projekt ist eine `.vcad`-Datei (SQLite-Datenbank).
- **Speichern** (`file.save`) und **Speichern unter** (`file.save.as`): atomares Schreiben (temporäre Datei, dann Ersetzen), Integritätsprüfung beim Öffnen.
- **Schreibgeschützt öffnen** (`file.open.readonly`): keine Änderung möglich (Banner oben, „(schreibgeschützt)“ im Titel); Navigation, Suche, Export und Druck bleiben möglich. Ein bereits an anderer Stelle geöffnetes Projekt wird schreibgeschützt angeboten; eine auf dem Datenträger schreibgeschützte Datei wird automatisch so geöffnet. **Speichern** führt dann über **Speichern unter**: Die gespeicherte Kopie ist änderbar, das Original wird nie überschrieben.
- **Liste der zuletzt verwendeten Projekte** (teilweise).
- Das Projekt kann noch nicht über einen eigenen Befehl geschlossen, automatisch gespeichert oder als Notfallsicherung gesichert werden (siehe [Bekannte Einschränkungen](limites.md)).

## Rückgängig und Wiederherstellen

- **Rückgängig** (`edit.undo`, Ctrl+Z) und **Wiederherstellen** (`edit.redo`, Ctrl+Y, teilweise).
- Jede Änderungsaktion bildet einen Rückgängig-Schritt. Das Rückgängigmachen stellt genau den vorherigen Zustand wieder her.
- Der Rückgängig-Verlauf wird nicht zwischen zwei Sitzungen aufbewahrt.

## Anzeige

- Vergrößern und Verkleinern mit dem Mausrad (`view.zoom.in`, `view.zoom.out`, teilweise).
- An das Blatt anpassen (`view.zoom.fit`, teilweise).
- Ansicht verschieben: Mausrad gedrückt halten (teilweise).

## Sprache und Design

- **Sprache wählen** (`env.language.set`): Französisch oder Englisch. Die Sprache wird beim **nächsten Start** angewendet. Englisch betrifft nur die Oberfläche; die Meldungen von Berechnungen, Ausnahmen und Exporten bleiben auf Französisch.
- **Design wählen** (`view.theme.toggle`): Die Schaltfläche schaltet nacheinander hell, dunkel, hoher Kontrast und System durch. Eine direkte Auswahl gibt es noch nicht.

## Wo sich die Befehle befinden

Die Befehle sind in Menüs gruppiert, darunter „Berichte“, „Artikelkatalog“, „Verteiler und Stromkreise“ und „Aufbau“. Jeder Befehl hat eine Registerkennung (z. B. `power.balance`), die in dieser Dokumentation in Klammern angegeben ist.

## Arbeitslayouts und Bereiche

- **Arbeitslayout** (`window.workspace.preset`, Menü Fenster): „Schaltplanbearbeitung“, „Schaltschrankaufbau“ (öffnet das Aufbaufenster), „Prüfung“ und „Verdrahtung“. Die geöffneten Blätter und das Projekt ändern sich nicht.
- **Eigene Layouts**: `window.workspace.save`, `window.workspace.load`, `window.workspace.delete`; `window.workspace.reset` stellt das Standardlayout wieder her. Die Namen `schematic`, `layout`, `verification` und `wiring` sind reserviert.
- **Bereich ein- oder ausblenden**: `window.panel.explorer`, `window.panel.history`, `window.panel.layers`, `window.panel.results`, `window.panel.properties`, `window.panel.library`, `window.panel.preview` (Menü Fenster).

## Reduzierte Oberfläche (Leiste und Dock)

Beim ersten Start öffnet sich LammeCAD in der **reduzierten** Oberfläche; Ihre gespeicherten Layouts bleiben unverändert. Die Auswahl erfolgt unter Ansicht › Oberfläche (`view.interface.set`): „Reduziert“ oder „Klassisch“ (angedockte Bereiche, zwei Reihen von Bereichen, Statusleiste). Die Layouts „Schaltplanbearbeitung“, „Schaltschrankaufbau“, „Prüfung“ und „Verdrahtung“ beruhen auf angedockten Bereichen und wechseln zur klassischen Darstellung.

- **Obere Leiste**: aktives Projekt und Blatt (ein Klick benennt das Blatt um, `folio.rename`), Speicheranzeige (grün: gespeichert; orange: geändert), Suche `tools.search` (Ctrl+K), Rückgängig / Wiederherstellen, Darstellung, Menü „≡“, das alle Menüs enthält.
- **Leiste** (`window.space.toggle`): Projekt, Symbole, Klemmen, Kabel, SPS, Aufbau, Berichte, Kontrolle. Ein Klick öffnet das schwebende Bedienfeld des Bereichs, ein zweiter Klick oder Esc schließt es. Die Kacheln starten vorhandene Befehle des Registers.
- **Werkzeug-Dock**: Auswahl, Symbol, Leitung, Kabel, Text, Kennzeichnung; das aktive Werkzeug ist hervorgehoben. Die Schaltfläche „+“ fügt jeden Befehl des Registers mit einem Symbol hinzu oder entfernt ihn; ein Rechtsklick auf eine Schaltfläche verschiebt oder entfernt sie; `view.dock.reset` stellt die Standardwerkzeuge wieder her.
- **Kontextuelle Minileiste** neben der Auswahl, **Eigenschaftenkarte** oben rechts („Alle Eigenschaften“ öffnet den vollständigen Inspektor), **Position, Zoom und Raster** unten links.
- **Optionen** (Menü Ansicht › Oberfläche): `view.dock.toggle`, `view.card.toggle`, `view.minibar.toggle`, `view.statusbar.toggle`, `view.rail.labels.toggle`. Alles bleibt über Ctrl+K und das Menü „≡“ erreichbar.
