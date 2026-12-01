# ETIM-Modell (Klassen)

LammeCAD **liefert keine ETIM-Daten**: Die Klassen und ihre Bezeichnungen werden von ETIM International nach Registrierung bereitgestellt. Um die Bezeichnung der ETIM-Klasse der Artikel anzuzeigen und nach Klasse zu filtern, importieren Sie die Datei, die Sie selbst heruntergeladen haben.

## Modell importieren

Artikelkatalog → **ETIM-Modell importieren…** (`catalog.import.etim`), dann den **CSV**-Export des Modells wählen.

- Unterstütztes Format: CSV (Trennzeichen `;`, Tabulator oder `,`, anhand der Kopfzeile erkannt, UTF-8, Anführungszeichen erlaubt). Das XML-Format des Modells wird nicht gelesen.
- Spalten: Die Kopfzeile wird gelesen; die Spalte mit dem **Klassencode** (`EC` + 6 Ziffern) und die Spalte mit der **Bezeichnung** werden am Namen erkannt. Ohne Kopfzeile wird eine erste Zeile, die mit einem Klassencode beginnt, als „Code ; Bezeichnung“ gelesen. Werden die Spalten nicht erkannt, wird der Import abgelehnt und die gelesene Kopfzeile in der Meldung angezeigt.
- Die Datei gilt als nicht vertrauenswürdig: Größe und Zeilenlänge sind begrenzt, keine externen Entitäten. Eine ungültige Zeile (fehlerhafter Code, leere Bezeichnung, Duplikat mit abweichender Bezeichnung) wird **übersprungen und** mit ihrer Nummer im Protokoll **aufgeführt**; die übrigen Zeilen werden importiert.
- Ein neuer Import **ersetzt** das vorherige Modell (mit Bestätigung). Das Modell wird in der Artikeldatenbank (`.vlib`) gespeichert; es wird nie in `.vcad`-Projekte geschrieben.

## Verwendung

- Die Spalte **ETIM-Klasse** des Katalogs zeigt „Code — Bezeichnung“; kennt das Modell die Klasse nicht, nur den Code.
- Der Filter **ETIM-Klasse** listet die in den Artikeln vorhandenen Klassen.
- Ohne importiertes Modell weist eine Meldung oben im Katalog darauf hin: Aus BMEcat-Katalogen gelesene Klassen (siehe [Berichte und Artikelkatalog](rapports-catalogue.md)) bleiben ohne Bezeichnung sichtbar.

Das Modell bestimmt nicht die Artikelfamilie: Diese stammt aus der Tabelle `etim-classes-familles.json` (zu prüfen).
