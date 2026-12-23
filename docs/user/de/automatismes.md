# Zeichenautomatik

LammeCAD liest die Artikelnummern Ihrer Artikeldatenbank und nutzt sie zum Zeichnen, Auslegen und Prüfen. Die Vorschläge sind eine **Hilfe**: Sie müssen vor jedem realen Einsatz von einer Elektrofachkraft oder einem Planungsbüro bestätigt werden.

## Ein Motorabgang mit drei Eingaben

Menü **Einfügen**, `auto.motor.feeder`:

1. Geben Sie Name, Leistung und Anlaufart des Motors ein: direkt, Wendebetrieb, Stern-Dreieck, Sanftanlauf oder Frequenzumrichter.
2. LammeCAD zeigt Strom, Motorschutzschalter, Schütz oder Umrichter und den Kabelquerschnitt.
3. Bestätigen Sie und klicken Sie auf das Blatt: Haupt- und Steuerstromkreis werden mit ihren Artikelnummern gezeichnet.

Kennen Sie den Strom auf dem Typenschild, geben Sie ihn ein: Er ersetzt den Richtwert der Tabelle. Ohne bevorzugten Hersteller zieht LammeCAD einen vollständigen Abgang einer einzigen Marke vor.

## Der ganze Schaltplan aus einer Liste

Menü **Einfügen**, `auto.installation`. Fügen Sie Ihre Motoren einzeln hinzu oder lesen Sie eine Excel- oder CSV-Tabelle mit den Spalten Name, Leistung, Anlaufart, Strom (in dieser Reihenfolge). Die Geräte werden während der Eingabe gewählt. Es entsteht ein Blatt je Abgang, dazu die 24-V-Versorgung und der Not-Halt, sofern angehakt. Ein einziges Rückgängig entfernt alles.

Der gezeichnete Not-Halt trennt die Versorgung der Steuerstromkreise. Er ersetzt keine Sicherheitsbetrachtung der Maschine. Die Versorgung der Frequenzumrichter wird dadurch nicht getrennt.

## Vorschläge

Menü **Prüfung**, `auto.proposals`. Das Fenster bleibt beim Zeichnen offen und meldet:

- einen Motorschutzschalter, dessen Bereich den Motorstrom nicht enthält;
- ein zu kleines Schütz oder eine Spule an einer falschen Spannung;
- ein Kabel unter dem berechneten Querschnitt;
- ein Gerät ohne Artikelnummer, eine Spule ohne Kontakt, einen Motor ohne Leistung.

Eine Schaltfläche zeigt das Gerät auf seinem Blatt, eine zweite korrigiert oder öffnet das passende Fenster. Alle direkten Korrekturen lassen sich in einem Schritt anwenden und rückgängig machen.

## Was jede Artikelnummer mitbringt

Sobald Sie eine Artikelnummer wählen, werden Bemessungsstrom, Einstellbereich, Spulenspannung und Kontakte auf das Gerät übertragen. Ein von Hand eingegebener Wert wird nie ersetzt. Für ältere Projekte: Menü **Bauteile**, `auto.reference.sync`.

Um ein Schütz oder Relais fertigzustellen, wählen Sie seine Spule und dann `auto.device.complete`: Jeder Klick setzt den nächsten Kontakt; das Werkzeug endet, wenn die Artikelnummer keinen mehr hat.

`article.insert` funktioniert auch mit einem Artikel ohne Zeichnung: Das Symbol ergibt sich aus Kategorie und Polzahl.

## Grenzen

- Die Ströme stammen aus einer Richtwerttabelle (IEC 60947-4-1 Anhang G, 4-polig, 50 Hz): Das Typenschild hat Vorrang.
- Koordination, Ausschaltvermögen, Spannungsfall und Kabellänge werden nicht geprüft.
- Die Steuerstromkreise der gezeichneten Abgänge arbeiten mit 24 V DC.
- Fehlende Artikeldaten bleiben leer: Sie werden nie geraten.
