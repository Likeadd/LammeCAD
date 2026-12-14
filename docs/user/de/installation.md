# LammeCAD installieren

LammeCAD läuft unter 64-Bit-Windows. Eine .NET-Laufzeit muss nicht installiert werden: Sie ist enthalten.

## Installationsprogramm (empfohlen)

1. Starten Sie `LammeCAD-<version>-setup.exe`. Die Installation erfolgt **für den aktuellen Benutzer**, ohne Administratorrechte (Ordner `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Wählen Sie die Sprache (Französisch oder Englisch) und bestätigen Sie.
3. LammeCAD erscheint im Startmenü; eine Desktopverknüpfung wird angeboten.

Dateien vom Typ `.vcad` (Projekte), `.vlib` (Bibliotheken) und `.vtb` (Schriftfelder) werden mit LammeCAD und seinem Symbol verknüpft. Ein Doppelklick auf eine `.vcad`-Datei öffnet sie; eine `.vlib`-Datei öffnet diese Artikeldatenbank anstelle der aktuellen (wie „Artikeldatenbank öffnen“); eine `.vtb`-Datei importiert das Schriftfeld in das neue Projekt (wie „Schriftfeld importieren“). Eine ungültige oder fehlende Datei zeigt eine Meldung mit dem Grund an, und nichts wird geändert. Jeder Doppelklick startet ein neues LammeCAD-Fenster.

## Portable Version

Entpacken Sie `LammeCAD-<version>-win-x64-portable.zip` an einen beliebigen Ort und starten Sie `LammeCAD.exe`. Der Unterordner `cli` enthält das Befehlszeilenprogramm lammecad.exe (siehe [Befehlszeile](cli.md)).

## Aktualisierung

Hilfe › **Nach Updates suchen…** (`help.update.check`, auch unter Einstellungen › Allgemein) fragt die auf GitHub veröffentlichten Versionen ab (github.com/Likeadd/LammeCAD/releases). Gibt es eine neuere Version, zeigt LammeCAD ihre Hinweise an und bietet die Installation an:

**Beim Start** sucht LammeCAD selbst nach einer neuen Version (höchstens einmal täglich, ohne Meldung, wenn aktuell oder offline). Ist eine neuere Version veröffentlicht, bietet es an: **Jetzt herunterladen und installieren** (die Anwendung schließt sich, aktualisiert sich und startet neu; ein ungespeichertes Projekt wird vorher zum Speichern angeboten), **Später** (beim nächsten Start erneut angeboten) oder **Diese Version überspringen** (beim Start nicht mehr angeboten; der Befehl im Hilfe-Menü bietet sie weiterhin an). Der Download-Fortschritt erscheint im Protokoll. Suche beim Start abschalten: Hilfe › Beim Start nach Updates suchen (`help.update.auto`) oder Einstellungen › Allgemein.

1. die passende Datei wird heruntergeladen: das Installationsprogramm für eine installierte Kopie, das portable Zip für eine portable Kopie;
2. Größe und SHA-256-Prüfsumme werden mit den von GitHub veröffentlichten Werten verglichen; bei jeder Abweichung wird die Aktualisierung abgebrochen;
3. LammeCAD bietet an, das Projekt zu speichern, schließt sich, wendet die Aktualisierung an und startet neu.

Eine Deinstallation ist nicht nötig: Das Installationsprogramm ersetzt die vorhandene Installation im selben Ordner, die portable Version kopiert die neuen Dateien über den alten Ordner (eigene Dateien bleiben erhalten). Die portable Version muss in einem beschreibbaren Ordner liegen. Bei einem Fehler erscheint eine Meldung, und das Protokoll « update.log » wird im temporären Ordner `LammeCAD-update` geschrieben.

Die Suche setzt voraus, dass die Versionen in einem öffentlichen GitHub-Repository veröffentlicht sind: Ein privates Repository antwortet „keine Version gefunden“.

## Windows-SmartScreen-Warnung

Die aktuellen Pakete sind **nicht signiert**: Windows kann „Der Computer wurde durch Windows geschützt“ anzeigen. Wählen Sie „Weitere Informationen“ und dann „Trotzdem ausführen“, wenn Sie das Paket aus einer vertrauenswürdigen Quelle erhalten haben.

## Deinstallation

Windows-Einstellungen, Apps, LammeCAD, Deinstallieren. Die Dateizuordnungen werden entfernt; Ihre Projekte und Einstellungen (`%LOCALAPPDATA%\LammeCAD`) werden nie gelöscht.
