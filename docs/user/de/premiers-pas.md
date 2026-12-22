# Ihr erster Schaltplan

Diese Seite richtet sich an Personen, die LammeCAD noch nie benutzt haben. Am Ende haben Sie einen Taster, der eine Leuchte schaltet, mit ihren Kennzeichen. Die Oberfläche gibt es auf Französisch und Englisch; hier stehen die englischen Namen.

## Der Bereich „Getting started“

Beim Start erscheint rechts vom Blatt der Bereich **Getting started** (`help.gettingstarted.toggle`). Er hat vier Registerkarten:

- **Draw**: die Schritte des ersten Schaltplans. Sie werden von selbst abgehakt.
- **Screen**: Klicken Sie auf eine Zeile, der Bereich wird im Fenster eingerahmt.
- **Automatic**: was LammeCAD für Sie erledigt.
- **Settings**: die Einstellungen, die am Anfang nützlich sind.

Haken Sie **Do not show at launch** an, wenn Sie ihn nicht mehr brauchen. Zum Wiederanzeigen: Menü **Help**, **Getting started**. Die Einstellung steht auch unter **Settings**, Abschnitt **General**.

## Einfache Ansicht und Beispielprojekt

Beim ersten Start zeigt LammeCAD nur die Befehle, die für den Anfang nützlich sind. **Show everything**, unten im Menü, bringt alle zurück; **Simple view** im Menü **View** macht das Gegenteil (`view.simple.toggle`). Auch in der einfachen Ansicht findet `Strg+K` jeden Befehl.

Um ein fertiges Projekt zu sehen, öffnen Sie **Sample project** auf dem Startbildschirm oder im Menü **File** (`file.sample`): Versorgung und Sicherheit, Pumpe, Förderband, Beleuchtung. Sie können alles ändern; nichts wird ohne Ihre Zustimmung gespeichert.

## Wichtige Begriffe

| Begriff | Bedeutung |
|---|---|
| Blatt | Eine Seite des Projekts |
| Symbol | Die Zeichnung eines Geräts: Taster, Relais, Motor |
| Anschluss | Das Ende eines Symbols, an dem ein Draht ankommt |
| Kennzeichen | Der Name des Geräts: S1, K1, M1 |
| Klemmleiste | Die Reihe von Klemmen, die den Schrank mit außen verbindet |
| Schriftfeld | Der Rahmen unten auf dem Blatt: Titel, Kunde, Datum |

## Zeichnen

1. Drücken Sie `S`, geben Sie „button“ ein, wählen Sie ein Symbol und klicken Sie auf das Blatt (`symbol.insert`).
2. Setzen Sie darunter auf dieselbe Weise eine Leuchte. `Esc` beendet das Setzen.
3. Klicken Sie auf den unteren Anschluss des Tasters, dann auf den oberen Anschluss der Leuchte: Der Draht endet von selbst (`draw.wire`, Taste `W`, um die Ecken selbst zu wählen).
4. Drücken Sie `N`: Jedes Gerät erhält sein Kennzeichen (`tag.auto`). Zum Ändern klicken Sie auf das Gerät und bearbeiten **Tag** in den Eigenschaften.
5. Speichern Sie mit `Strg+S` (`file.save`).

Ein Fehler? `Strg+Z` macht beliebig oft rückgängig (`edit.undo`).

## Wie kann ich…

- **Ein Symbol drehen**: `R`. Spiegeln: `M`.
- **Ein Blatt hinzufügen**: Menü **Insert**, neues Blatt (`folio.add`). Mit gezeichneten Phasen: Leistungsblatt (`folio.add.power`). Mit 24 V und 0 V: Steuerungsblatt (`folio.add.control`).
- **Drei Phasen auf einmal zeichnen**: `Umschalt+W` (`draw.wire.multi`).
- **Einen Relaiskontakt hinzufügen**: Spule auswählen, dann `Umschalt+C` (`contact.from.coil`).
- **Das ganze Blatt sehen**: `Strg+0`. Zoomen: Mausrad.
- **Einen Befehl finden**: `Strg+K`, dann eingeben, was Sie suchen.
- **Den Schaltplan weitergeben**: Menü **File**, als PDF exportieren (`file.export.pdf`).

## Was LammeCAD für Sie erledigt

- **Drähte nummerieren**: `Umschalt+N` (`wire.number.auto`). Verbundene Drähte haben dieselbe Nummer.
- **Fehler suchen**: `F6` (`check.conformity`). Ein Doppelklick führt zum Fehler.
- **Den Schaltplan ausprobieren**: `Strg+F6` (`sim.toggle`). Klicken Sie auf den Taster: Die Leuchte geht an.
- **Den Schrank vorbereiten**: Aufbau erzeugen (`layout.generate`).
- **Die Dokumentation erstellen**: Menü **Reports**, Dossier erzeugen (`report.dossier.generate`).

Prüfungen und Berechnungen sind Richtwerte. Lassen Sie einen echten Schaltplan von einer Elektrofachkraft oder einem Planungsbüro prüfen.

## Weiterlesen

- [Schnelles Zeichnen](dessin-rapide.md)
- [Symbole](symboles.md)
- [Klemmen, Kabel und SPS](bornes-cables-automates.md)
- [Tastenkürzel](raccourcis.md)
