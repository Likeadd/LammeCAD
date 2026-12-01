# VoltCAD installieren

VoltCAD läuft unter 64-Bit-Windows. Eine .NET-Laufzeit muss nicht installiert werden: Sie ist enthalten.

## Installationsprogramm (empfohlen)

1. Starten Sie `VoltCAD-<version>-setup.exe`. Die Installation erfolgt **für den aktuellen Benutzer**, ohne Administratorrechte (Ordner `%LOCALAPPDATA%\Programs\VoltCAD`).
2. Wählen Sie die Sprache (Französisch oder Englisch) und bestätigen Sie.
3. VoltCAD erscheint im Startmenü; eine Desktopverknüpfung wird angeboten.

Dateien vom Typ `.vcad` (Projekte), `.vlib` (Bibliotheken) und `.vtb` (Schriftfelder) werden mit VoltCAD und seinem Symbol verknüpft. Ein Doppelklick auf eine `.vcad`-Datei öffnet sie.

## Portable Version

Entpacken Sie `VoltCAD-<version>-win-x64-portable.zip` an einen beliebigen Ort und starten Sie `VoltCAD.exe`. Der Unterordner `cli` enthält das Befehlszeilenprogramm voltcad.exe (siehe [Befehlszeile](cli.md)).

## Windows-SmartScreen-Warnung

Die aktuellen Pakete sind **nicht signiert**: Windows kann „Der Computer wurde durch Windows geschützt“ anzeigen. Wählen Sie „Weitere Informationen“ und dann „Trotzdem ausführen“, wenn Sie das Paket aus einer vertrauenswürdigen Quelle erhalten haben.

## Deinstallation

Windows-Einstellungen, Apps, VoltCAD, Deinstallieren. Die Dateizuordnungen werden entfernt; Ihre Projekte und Einstellungen (`%LOCALAPPDATA%\VoltCAD`) werden nie gelöscht.
