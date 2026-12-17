# Einstellungen und Zeichenkürzel

## Fenster „Einstellungen“

Öffnen: **Einstellungen…** (`settings.open`, Ctrl+Comma) oder Menü ⚙ der oberen Leiste. Das Fenster bleibt während der Arbeit geöffnet: **Jede Einstellung wird sofort angewendet und gespeichert** (keine Schaltfläche „Übernehmen“). Das Suchfeld filtert die Einstellungen aller Abschnitte (Groß-/Kleinschreibung und Akzente werden ignoriert). Die Schaltfläche ↺ einer Zeile stellt den Standardwert der Einstellung wieder her; **Abschnitt zurücksetzen** stellt den gesamten sichtbaren Abschnitt wieder her. **Importieren…** und **Exportieren…** tauschen eine JSON-Datei mit Einstellungen (Einstellungen und Kürzel) zwischen zwei Installationen aus; eine unlesbare Datei ändert nichts, abgelehnte Werte werden einzeln ignoriert.

| Abschnitt | Einstellungen |
|---|---|
| Zeichnen | Raster anzeigen, Rasterfang, Objektfang, Lineale, Rasterweite neuer Projekte (mm), Orthogonalmodus, Farbe der gezeichneten Leitungen (IEC-60757-Code), automatische Nummerierung gezeichneter Leitungen, Höhe des eingegebenen Textes (mm), Anzeige der Kennzeichen, Leitungsnummern, Anschlussnamen, Querverweise, Verbindungspunkte und Markierungen nicht angeschlossener Klemmen |
| Projekt (neue Projekte) | Blattformat (A4 bis A0), Ausrichtung, Schriftfeld (Standard oder erweitert), Kennzeichnungsregel, Leitungsnummerierung, Blattrahmen (Band nummerierter Spalten oben, Standard, oder Spalten und Zeilen auf allen vier Seiten; danach änderbar über `view.frame.style`, ohne Auswirkung auf Spalten oder Querverweise), Format der Querverweise (`/6.9`, `6-9` oder `6.9`; danach pro Projekt in den Kennzeichnungseinstellungen änderbar, bestehende Projekte behalten `/6.9`); Höhen der Kennzeichen, der Leitungsnummern und der Klemmennummern (mm, von 1 bis 10) **des geöffneten Projekts**, angewendet am Bildschirm, im Druck und in den Exporten, mit Ctrl+Z rückgängig zu machen |
| Oberfläche | Darstellung Reduziert / Klassisch, Werkzeug-Dock, Eigenschaftenkarte, Minileiste, Statusleiste, Beschriftungen der Leiste, Sprache (beim nächsten Start), Link zum Fenster **Darstellung** (`appearance.open`), Zurücksetzen des Docks |
| Dateien | automatisches Speichern (aktiviert, Intervall von 30 bis 1 800 s), Anzahl der je Projekt aufbewahrten Sicherungen, Standardordner zum Öffnen und Speichern, aktuelle Artikeldatenbank (Datenbank öffnen, Startdatenbank laden), Ordner der Symbolbibliotheken (Information) |
| Kürzel | Kürzel-Editor (siehe unten) |

Die Einstellungen des Abschnitts **Projekt**, die Rasterweite und die Leitungsfarbe verändern bestehende Projekte nicht: Format, Rasterweite, Schriftfeld und Kennzeichnungsregeln werden in jedes **neue** Projekt geschrieben (Projekteigenschaften, danach änderbar); ein neues Projekt bleibt „unverändert“. Die automatische Nummerierung einer gezeichneten Leitung ist ein eigener Rückgängig-Vorgang.

## Tasten für schnelles Zeichnen

Diese Tasten sind aktiv, wenn der Fokus weder in einem Textfeld noch in einer Liste oder einem Baum liegt (dort dienen sie der Eingabe und der Navigation). Die Kürzel mit Ctrl bleiben überall aktiv, außer Ctrl+A, C, V, X, Y, Z und Ctrl+1 bis 9 in einem Textfeld.

| Taste | Befehl |
|---|---|
| W | Leitung (`draw.wire`) |
| S | Symbol: Suche am Cursor (`symbol.insert`), Enter setzt das gewählte Symbol |
| Shift+S | Zuletzt verwendetes Symbol einfügen (`symbol.last`) |
| Ctrl+1 bis Ctrl+9 | Zuletzt verwendetes Symbol Nr. 1 bis 9 einfügen (`symbol.recent.1` bis `symbol.recent.9`) |
| C | Neues Kabel (`cable.new`) |
| T | Text (`draw.text`) |
| N | Gesamtes Projekt kennzeichnen (`tag.auto`) |
| B | Klemmen hinzufügen (`terminal.add`, erfordert eine Klemmleiste) |
| Esc | Auswahlwerkzeug (`draw.select`): bricht das aktuelle Werkzeug ab, dann leert es die Auswahl |
| Enter | Letzten Befehl wiederholen (`edit.repeat`): nur auf einer leeren Zeichenfläche (Auswahlwerkzeug, nichts ausgewählt); andernfalls bestätigt Enter das aktuelle Werkzeug |
| R, Shift+R, M | Drehen, in Gegenrichtung drehen, Spiegeln: auf der Auswahl oder auf dem Symbol, das gerade gesetzt wird |
| F8 | Orthogonalmodus (`view.ortho.toggle`) für Linie und Polylinie; Leitungen sind immer orthogonal |
| F7, F9 | Raster, Rasterfang |
| Z | Auf Auswahl zoomen (`view.zoom.selection`); ohne Auswahl: Gesamtansicht |
| Ctrl+0 | Gesamtansicht (`view.zoom.fit`) |
| Ctrl+D | Duplizieren, um zwei Rasterschritte versetzte Kopie (`edit.duplicate`) |
| Shift+F1 | Druckbare Kurzübersicht (`help.shortcuts.sheet`) |

Die gedrückt gehaltene Leertaste dient weiterhin zum Verschieben der Ansicht (mit der linken Maustaste); sie ist daher kein Befehl. „Querverweis“ hat keine Taste: Die Querverweise werden berechnet, es gibt kein Werkzeug zum Setzen.

## Kürzel-Editor

Abschnitt **Kürzel** der Einstellungen oder **Tastenkürzel konfigurieren** (`env.shortcuts.config`): durchsuchbare Liste aller Befehle (Titel, Menü, Kennung oder Kürzel). Klicken Sie in das Feld eines Befehls und drücken Sie dann die Kombination; Backspace entfernt das Kürzel, Esc bricht ab. Gehört die Taste bereits einem anderen Befehl, teilt der Editor dies mit und bietet **Ersetzen** (der andere Befehl verliert seine Taste) oder **Abbrechen** an. Die Tasten Esc (dem Auswahlwerkzeug vorbehalten) und Alt+F4 sind nicht zuweisbar. ✕ entfernt das Kürzel, ↺ stellt das ursprüngliche wieder her, **Alles zurücksetzen** stellt alle Kürzel wieder her. **Importieren…** und **Exportieren…** tauschen ein JSON-Profil aus; unbekannte Befehle, fehlerhafte Kürzel und Konflikte werden ignoriert und gezählt. Das Dock, die Kurzinfos, die Menüs und die Kurzübersicht zeigen immer das tatsächliche Kürzel an.

Standardkürzel: siehe [Tastenkürzel](raccourcis.md).

## Anzeige, Einheiten, Norm und Hilfe

- In der klassischen Oberfläche lässt sich die **Symbolleiste** über Ansicht › Symbolleiste (`view.toolbar.toggle`) aus- und wieder einblenden; Menüs und Suche bleiben, die Wahl wird gespeichert.
- **Anzeige aktualisieren** (`view.refresh`, `F5`) berechnet Potenziale und Querverweise neu und zeichnet die offenen Blätter neu, ohne etwas ins Projekt zu schreiben.
- **Allgemeine Einstellungen** (`env.settings.general`) und **Pfade konfigurieren** (`env.paths.config`) öffnen die Einstellungen im Abschnitt Allgemein bzw. Dateien.
- **Anzeigeeinheiten wählen** (`env.units.set`): Millimeter oder Zoll für die Cursorkoordinaten und die Längen im Eigenschaftenbereich. Projekt, Bemaßungen, Listen und Exporte bleiben in Millimetern.
- **Zeichnungsnorm wählen** (`env.standards.set`): IEC, ANSI, JIC oder ISO. Die mitgelieferte Symbolbibliothek dieser Norm wird die einzige aktive mitgelieferte Bibliothek des Projekts; Ihre eigenen Bibliotheken bleiben aktiv und bereits platzierte Symbole bleiben erhalten (ins Projekt kopiert). Ein Rückgängig-Schritt.
- **Hilfe**: **In der Hilfe suchen** (`help.search`, alle Wörter im selben Abschnitt, Akzente ignoriert; die gewählte Seite wird geöffnet), **Neuigkeiten der Version** (`help.whats.new`), **Tutorial: nächster Schritt** (`help.tutorial.start`, fünf am Projekt geprüfte Schritte: Blatt, Symbole, Draht, Kennzeichen, Klemmleiste; nichts wird geändert), **Problem melden** (`help.report.issue`, öffnet die Ticketseite des Repositorys mit Version, System und Sprache vorausgefüllt; nichts wird ohne Sie gesendet), **Third-party licences** (Lizenzen der Drittkomponenten, `help.license.thirdparty`, auch über die Schaltfläche im Fenster „Über“: öffnet THIRD-PARTY-NOTICES.txt).
- **Blätter nebeneinander** (`window.tile`) legt jedes geöffnete Blatt in einen eigenen Bereich, nebeneinander; **Blätter als Registerkarten gruppieren** (`window.cascade`) fasst sie wieder in einem Bereich zusammen. **Zu einem Blatt wechseln** (`window.switch.sheet`) öffnet das aus der Projektliste gewählte Blatt.
