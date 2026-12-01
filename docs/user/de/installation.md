# LammeCAD installieren

LammeCAD läuft unter 64-Bit-Windows. Eine .NET-Laufzeit muss nicht installiert werden: Sie ist enthalten.

## Installationsprogramm (empfohlen)

1. Starten Sie `LammeCAD-<version>-setup.exe`. Die Installation erfolgt **für den aktuellen Benutzer**, ohne Administratorrechte (Ordner `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Wählen Sie die Sprache (Französisch oder Englisch) und bestätigen Sie.
3. LammeCAD erscheint im Startmenü; eine Desktopverknüpfung wird angeboten.

Dateien vom Typ `.vcad` (Projekte), `.vlib` (Bibliotheken) und `.vtb` (Schriftfelder) werden mit LammeCAD und seinem Symbol verknüpft. Ein Doppelklick auf eine `.vcad`-Datei öffnet sie; eine `.vlib`-Datei öffnet diese Artikeldatenbank anstelle der aktuellen (wie „Artikeldatenbank öffnen“); eine `.vtb`-Datei importiert das Schriftfeld in das neue Projekt (wie „Schriftfeld importieren“). Eine ungültige oder fehlende Datei zeigt eine Meldung mit dem Grund an, und nichts wird geändert. Jeder Doppelklick startet ein neues LammeCAD-Fenster.

## Portable Version

Entpacken Sie `LammeCAD-<version>-win-x64-portable.zip` an einen beliebigen Ort und starten Sie `LammeCAD.exe`. Der Unterordner `cli` enthält das Befehlszeilenprogramm lammecad.exe (siehe [Befehlszeile](cli.md)).

## Windows-SmartScreen-Warnung

Die aktuellen Pakete sind **nicht signiert**: Windows kann „Der Computer wurde durch Windows geschützt“ anzeigen. Wählen Sie „Weitere Informationen“ und dann „Trotzdem ausführen“, wenn Sie das Paket aus einer vertrauenswürdigen Quelle erhalten haben.

## Deinstallation

Windows-Einstellungen, Apps, LammeCAD, Deinstallieren. Die Dateizuordnungen werden entfernt; Ihre Projekte und Einstellungen (`%LOCALAPPDATA%\LammeCAD`) werden nie gelöscht.
