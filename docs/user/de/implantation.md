# Schaltschrankaufbau

## Schaltschrank

- **Schaltschrank platzieren** (`layout.panel.place`, erledigt), **Schaltschrank bearbeiten** (`layout.panel.edit`, erledigt): keine Standardabmessungen; das Formular übernimmt die Abmessungen des letzten Schaltschranks.
- **Schaltschrank löschen** (`layout.panel.delete`, erledigt): löscht die Aufbauelemente kaskadierend, in einem Rückgängig-Schritt.

## Elemente

- **Bauteil im Aufbau platzieren** (`layout.component.place`, erledigt): Der Platzbedarf stammt vom zugewiesenen Artikel (Breite × Höhe × Tiefe in mm, im Artikeldatenblatt der Datenbank eingegeben); ohne Artikelabmessung bleibt der Platzbedarf unbekannt, solange er nicht am Element eingegeben wird.
- **Hutschiene hinzufügen** (`layout.rail.add`), **Kabelkanal** (`layout.duct.add`), **Zubehör** (`layout.accessory.add`): erledigt.
- **Maß hinzufügen** (`layout.dimension.add`, erledigt).
- **Element drehen** (`layout.item.rotate`, Vierteldrehung) und **Element auf eine Schiene setzen** (`layout.item.mount`): erledigt. Eine Schiene nimmt ihre Geräte beim Verschieben mit.
- **Element löschen** (`layout.item.delete`, erledigt).
- Das Fangen erfolgt zuerst an der Schiene, dann an den Rändern, dann am 5-mm-Raster.

## Prüfung und Export

- **Aufbau prüfen** (`layout.check`, erledigt): **richtwertige** geometrische Prüfung (19 Auffälligkeitstypen). Es werden keine normativen Isolationsabstände geprüft.
- **Aufbauliste exportieren** (`layout.export`, erledigt): Excel, CSV, PDF und PNG mit Plan.
- **Aufbauplan exportieren** (`layout.export.dxf`, erledigt): DXF.
- **Aufbauraster ein- oder ausblenden** (`layout.grid.toggle`, erledigt).
- **Liste „Zu platzieren“**: listet alle nicht platzierten Objekte des Schaltplans auf (Geräte, Klemmleisten, SPS, mit oder ohne Artikel; der Vermerk „ohne Artikel“ weist darauf hin).

## Synchronisierung mit dem Schaltplan

- **Mit dem Schaltplan synchronisieren** (`layout.bom.sync`, erledigt): Der Aufbau liest den Schaltplan immer live (Kennzeichen, Artikel, Platzbedarf); der Befehl schreibt nichts. Er schreibt den Zustand ins Protokoll: zu platzierende Objekte (mit und ohne Artikel), unbekannte Platzbedarfe, verwaiste Elemente, und öffnet dann das Fenster „Aufbau“.
- **Verwaistes Element**: Wird ein Bauteil, eine Klemmleiste oder eine SPS aus dem Schaltplan gelöscht, wird sein Aufbauelement **nie stillschweigend gelöscht**: Es bleibt gezeichnet (Markierung „?“, Auffälligkeitsfarbe) und als „Ziel fehlt“ gemeldet. **Verwaiste Elemente löschen** (`layout.orphans.remove`, erledigt) entfernt sie nach Bestätigung in einem Rückgängig-Schritt.

## Automatische Anordnung

- **Automatische Anordnung der Montageplatte** (`layout.auto.arrange`, erledigt): ordnet die Geräte „Zu platzieren“ auf Schienen der Montageplatte an. Das Formular fragt den Abstand, den Schienenquerschnitt (Höhe, Tiefe: **kein Standardwert**, übernommen von der letzten Anordnung oder einer bereits gesetzten Schiene), einen optionalen Kanalquerschnitt (leer = ohne Kanal), die Reihenfolge (Kennzeichen oder Funktionsbuchstabe, dann Kennzeichen) und einen optionalen Bereich ab, der die Anordnung begrenzt.
- Methode: Die vorhandenen horizontalen Schienen werden zuerst aufgefüllt; der Rest wird in Reihen unter dem Vorhandenen angeordnet, jede Reihe mit einer neuen, auf der Geräteachse zentrierten Schiene, einem Kanal vor der ersten Reihe und nach jeder weiteren; eine volle Reihe eröffnet die nächste.
- Eine **Vorschau** (Bericht) listet auf, was gesetzt wird und was nicht Platz fand, mit Begründung: unbekannter Platzbedarf (Artikel fehlt im Katalog oder ohne Abmessung), zu breit oder zu hoch für die Platte, nutzbare Tiefe überschritten, kein Platz mehr. Nach Bestätigung wird alles in **einem einzigen Rückgängig-Schritt** geschrieben; kann nichts platziert werden, wird nichts geschrieben.
- **Ausgewähltes Gerät auf der Platte platzieren (ein Klick)** (`layout.component.autoplace`, erledigt): wendet die letzte Anordnung der Sitzung auf das in „Zu platzieren“ gewählte Objekt an (ohne letzte Anordnung öffnet sich das Formular).

## Aufbau mit einem Klick erzeugen

- **Aufbau erzeugen** (`layout.generate`, gleichnamige Schaltfläche im Aufbaufenster, Gruppe Ausrüstung im Menü Aufbau, erledigt): ohne Schrank wird zuerst das Platzieren eines Schranks abgefragt. Danach erhält jede Montageplatte die Geräte der Liste „Zu platzieren“ auf **Hutschienen TH35-7,5**, die nach Bedarf angelegt werden, mit **einem Kabelkanal vor der ersten Reihe und nach jeder Reihe** und **einem senkrechten Kanal an jeder Seite**, wenn die Platte leer ist. Der **Kanalquerschnitt** hängt von der Geräteanzahl ab (bis 8: 40 × 40; 20: 60 × 60; 40: 80 × 80; darüber: 100 × 80 mm, Richtwerte, zu prüfen); füllen die Drähte des Schaltplans einen Kanal zu stark (Schwelle der Kanalbelegung), wird die Platte mit dem nächsten Querschnitt neu berechnet; passt nicht alles, werden kleinere Kanäle und dann keine Seitenkanäle versucht, der Rest kommt auf die nächste Platte. Taster, Leuchtmelder und Bediengeräte kommen auf die Tür. Vor dem Schreiben wird eine Vorschau gezeigt; alles, Bemaßung eingeschlossen, ist **ein einziger Rückgängig-Schritt**.
- **Ausrüstung bemaßen** (`layout.dimension.auto`, erledigt): pro Reihe eine Maßkette über den Geräten (linker Rand der Fläche, linker Rand jedes Geräts, rechter Rand des letzten, rechter Rand der Fläche) und rechts der Ansicht die Schienenachsen von oben. Zu kleine Abstände (unter 4 mm auf dem Papier, z. B. aneinandergereihte Klemmen) werden zusammen bemaßt. Erneutes Ausführen ersetzt die vorherigen automatischen Maße; von Hand gesetzte Maße bleiben erhalten.
- Die Gesamtmaße des Schranks liegen innerhalb des Blattrahmens.

## Bereiche

- **Bereich anlegen** (`layout.zone.create`, erledigt): benanntes Rechteck (zum Beispiel „Leistung“) auf einer Seite. Ein Bereich erzeugt weder eine Stücklistenzeile noch eine Überlappung; nur ein Überschreiten der Seite wird gemeldet. Man wählt ihn über seine Titelleiste aus. Ein Bereich kann die automatische Anordnung begrenzen.

## Platzbedarf und Grafik

- Jedes Gerät wird in der **Größe des Artikeldatenblatts** (Breite, Höhe, Tiefe) gezeichnet, mit seinem Kennzeichen darin. Ohne Artikelabmessung ist der Platzbedarf **unbekannt**: gepunktete Markierung „?“ mit dem Kennzeichen darunter, als „Unbekannte Abmessung“ gemeldet; es wird kein Wert erfunden.
- Eine generische Grafik je Familie (Leistungsschalter, Schütz, Relais, Klemmleiste, Netzteil, SPS) wird aus einfachen Primitiven gezeichnet; die Familie stammt aus dem Ansichtsschlüssel des Artikels, sonst aus den Wörtern seiner Familie oder seiner Bezeichnung. Sie ist richtungsweisend und entfällt, wenn die Grundfläche im Maßstab zu klein ist.

## Druck und PDF des Aufbaublatts

- Eine auf einem Blatt platzierte Aufbauansicht wird mit ihren Maßen (Gesamtmaße und eingegebene Maße) und einer **Aufbau-Stückliste** (Kennzeichen, Typ, Artikel, Platzbedarf) gedruckt und als PDF exportiert, rechts von den Ansichten im freien Bereich des Rahmens. Eine Tabelle, die nicht passt, wird durch eine entsprechende Zeile abgeschnitten; der Export der Aufbauliste liefert die vollständige Liste.

## Mehrere Platten und mehrere Türen

- Ein Schaltschrank hat **1 bis 16 Montageplatten** und **1 bis 16 Türen** (Felder „Anzahl der Montageplatten“ und „Anzahl der Türen“ des Schaltschrank-Formulars). Alle Platten haben die Plattenabmessungen des Schaltschranks, alle Türen seine Außenabmessungen.
- Jedes Element, jede Ansicht und jedes Maß trägt den **Index** seiner Platte oder Tür. Eine Aufbauansicht zeigt nur eine Platte oder Tür; der Titel der Ansicht nennt sie („Platte 2“), sobald der Schaltschrank mehrere hat. **Schaltschrank auf dem Blatt anzeigen** (`layout.view.place`) legt eine Ansicht für jede Platte und jede Tür an, die keine hat.
- Die Prüfungen (Überlappung, Abstand, Rand, nutzbare Tiefe, Schiene) gelten **plattenweise**: Zwei Elemente an derselben Position auf zwei Platten überlappen nicht, und eine Schiene einer anderen Platte trägt das Gerät nicht. Ein Element, das eine fehlende Platte oder Tür bezeichnet, wird als „Ungültiges Element“ gemeldet. Die Aufbauliste gibt „Platte 2“ oder „Tür 2“ an, wenn der Schaltschrank mehrere hat.
- Die Anzahl der Platten oder Türen kann nicht verringert werden, solange die zu entfernende ein Element, eine Ansicht oder ein Maß trägt: Nichts wird stillschweigend gelöscht.
- **Bestehende Dateien**: Ein vor dieser Version angelegtes Projekt wird als Schaltschrank mit einer Platte und einer Tür gelesen; beim Öffnen wird kein Element verändert. Die Datei schreibt die neuen Felder erst beim nächsten Speichern.

## Automatische Anordnung: senkrechte Schienen und Frontseite

- Das Formular der **automatischen Anordnung** wählt die **Seite** (Montageplatte oder Frontseite), den **Index** der Platte oder Tür, die **Schienenrichtung** (horizontal oder vertikal) und, mit einem Bereich, nur die **dem Bereich zugewiesenen Geräte** anzuordnen.
- **Senkrechte Schienen**: Die Geräte werden entlang senkrecht gesetzter Schienen gestapelt und in Spalten im Anschluss an das Vorhandene angeordnet; bereits gesetzte senkrechte Schienen werden aufgefüllt, bevor neue angelegt werden. Derselbe Algorithmus wie bei horizontalen Schienen (Abstände, Ränder, nutzbare Tiefe, senkrechte Kanäle).
- **Frontseite**: Die Taster, Meldeleuchten und HMI (Familie aus dem Ansichtsschlüssel des Artikels gelesen, sonst aus seiner Familie oder Bezeichnung) werden in einem Raster auf der gewählten Tür angeordnet, ohne Schiene, Kanal oder Tiefenprüfung; die, die nicht Platz finden, werden mit Begründung aufgelistet. Ohne ausdrückliche Auswahl der Objekte übernimmt die Plattenanordnung diese Frontgeräte nicht mehr (sie warten auf ihre Türanordnung).

## Mit den Geräten verknüpfte Bereiche

- Die Zugehörigkeit zu einem Bereich ist **zugewiesen** (Befehl `layout.zone.assign`: den Bereich und gesetzte Geräte oder ein Objekt der Liste „Zu platzieren“ auswählen, dann den Befehl starten; erneutes Starten entfernt die bereits zugewiesenen Geräte) oder **berechnet** (der Mittelpunkt der Grundfläche eines gesetzten Geräts liegt im Bereich). Die Zugehörigkeit ist die Vereinigung beider; die Zuweisung, die ein noch nicht gesetztes Gerät betreffen kann, wird im Attribut „zone.members“ des Bereichs gespeichert (keine Migration).
- Als **Filter** verwendet: „Nur dem Bereich zugewiesene Geräte“ in der automatischen Anordnung platziert diese Geräte im Bereich und lässt die anderen.

## Füllgrad der Kabelkanäle

- Der **Füllgrad** jedes Kabelkanals wird unter ihm in der Ansicht angezeigt (rot oberhalb des Schwellenwerts), von **Aufbau prüfen** (`layout.check`) im Protokoll angegeben und oberhalb des Schwellenwerts als „Kabelkanal zu voll“ gemeldet.
- **Zuordnung der Leitungen**: Für jede Verbindung zwischen zwei auf derselben Platte gesetzten Geräten (oder Klemmleisten) verbindet ein orthogonaler L-förmiger Weg die Mittelpunkte der Grundflächen (zwei Varianten, die mit den meisten durchquerten Kanälen wird gewählt); die Leitung wird in **allen Kanälen gezählt, die dieser Weg durchquert**. Zwei ausgerichtete Geräte ohne Kanal dazwischen: Leitung nicht zugeordnet (in der Zusammenfassung mitgezählt). **Manuelle Zuordnung**: einen Kanal auswählen, dann **Leitung → Kanal…** (`layout.duct.attach`), die Leitungsnummer so eingeben, wie sie im Schaltplan angezeigt wird (erneutes Starten mit derselben Nummer löst die Leitung). Eine mindestens einem Kanal ihrer Platte oder Tür zugeordnete Leitung nutzt **ausschließlich** diese (der L-förmige Weg gilt für sie nicht mehr); eine **Leitung ohne Nummer** wird über ihre Verbindungskennung „@…“ zugeordnet (im Protokoll von **Leitungslänge berechnen** in Klammern angezeigt, anstelle der Nummer einzugeben). Die Zuordnung wird im Attribut „duct.wires“ des Kanals gespeichert (keine Migration).
- Der Füllgrad wird auch **gedruckt und als PDF exportiert** unter jedem Kanal, mit demselben Wert wie am Bildschirm.
- **Leitungsquerschnitt**: der der Anschlusszeile, wenn bekannt (Kabelader); andernfalls der **angenommene Querschnitt** der Einstellungen (standardmäßig 1,5 mm²), im Protokoll gemeldet („davon N mit angenommenem Querschnitt“). Der **Außendurchmesser** stammt aus der Tabelle `assets/wires/conductor-outer-diameters.json` (Feld `source`, Vermerk „À VALIDER par un électricien/BE avant usage réel“). Für einen Zwischenquerschnitt wird der unmittelbar höhere tabellierte Querschnitt genommen; jenseits der Tabelle wird die Leitung ignoriert und als „Durchmesser unbekannt“ gezählt.
- Füllgrad = Σ π·d²/4 der Leitungen / (Höhe × Tiefe des Kanals, Wandungen ignoriert). **Einstellungen der Kanalfüllung** (`layout.ductfill.settings`): Schwellenwert (standardmäßig 70 %, üblicher Wert, zu validieren) und angenommener Querschnitt, in den Projekteinstellungen gespeichert. **Kein Füllgrad wird als normkonform dargestellt**: Richtwertberechnung, von einer Elektrofachkraft oder einem Planungsbüro zu validieren.
- Die geschätzten Leitungslängen gibt es außerdem (`wire.length.calc`): Sie lehnen zwei Enden auf zwei verschiedenen Platten oder Türen ab. Nutzt die Leitung einen Kanal (manuelle Zuordnung oder L-förmiger Weg), folgt die Länge dem Weg Ende → Kanal → Ende (Manhattan-Abstände, + die Reserve je Ende), und die Protokollzeile ist mit „geschätzt über N Kanal/Kanäle“ markiert: Richtwert, nie kürzer als der direkte Weg.

## Ein Element von Platte oder Tür wechseln

- **Platte/Tür wechseln…** (`layout.item.sheet`): ein oder mehrere Elemente der Ansicht auswählen, die Zielplatte oder -tür wählen (desselben Schaltschranks, muss existieren). Die Position in mm der Seite bleibt erhalten; eine Schiene nimmt die darauf gesetzten Geräte mit, ein Gerät ohne seine Schiene wird gelöst. Ein einziger Rückgängig-Schritt; die Prüfungen und Füllgrade werden neu berechnet (Überstände und Überlappungen auf der Zielseite prüfen). Die Maße werden nicht verschoben.

## Schaltschrank: Platten, Seiten, Bohrungen, Thermik

- **Platten unterschiedlicher Abmessungen** (`layout.plate.size`, **Plattengröße**): Platte 1 hat die Abmessungen des Schaltschranks; jede Platte 2 bis 16 kann ihre Breite × Höhe erhalten (höchstens die des Schaltschranks). Prüfungen, Ansicht, automatische Anordnung und Platzierungswerkzeug verwenden die Größe der betreffenden Platte; ein Element, das über eine kleinere Platte hinausragt, wird als „Außerhalb der Seite“ gemeldet. Speicherung: Attribute „plate.size.N“ des Schaltschranks. Die Türen behalten die Abmessungen des Schaltschranks.
- **Leitungslänge zwischen zwei Platten/Türen**: je Platte/Tür einen **Verbindungspunkt** einstellen (`layout.sheet.link`, **Verbindungspunkt**): Position in mm der Seite eines Scharniers oder einer Kabeldurchführung, plus eine hinzugefügte Durchführungslänge (Standard 0). Eine Leitung zwischen zwei Platten/Türen desselben Schaltschranks verläuft über den Verbindungspunkt jeder davon: Länge = Manhattan-Abstand Gerät → Punkt + Durchführung + Punkt → Gerät + Reserve je Ende, als **geschätzt** markiert („geschätzt über den Verbindungspunkt“). Ohne eingestellten Punkt an einer der beiden bleibt die Zeile „nicht berechenbar“: Es wird kein Wert erfunden. Speicherung: Attribute „link.F.N“ / „link.P.N“ und „link.gap“ des Schaltschranks. Eingegebene Werte ohne normative Quelle: vor realer Verwendung durch eine Elektrofachkraft/ein Planungsbüro zu validieren.
- **Seitenansichten** (`layout.view.side`, **Seitenansichten**): setzt auf das Aufbaublatt die Ansichten von links, rechts und oben (gleicher Maßstab, nebeneinander). Die Tiefen stammen aus den Artikeln (oder den eingegebenen Abmessungen): Platte hinten, Tür vorn; Ansicht von links: Rückseite links; Ansicht von rechts: Vorderseite links; Ansicht von oben: Rückseite oben. Ein Element mit unbekannter Tiefe wird **nicht gezeichnet**: Es wird durch „?“ markiert und in der Legende mitgezählt. Die Position der Platte im Schaltschrank ist nicht bekannt: Standardmäßig ist sie oben links ausgerichtet (in der Legende angegeben); das Attribut „plate.offset“ des Schaltschranks („x;y“ in mm) versetzt sie. Die Ansichten werden wie die anderen gedruckt und als PDF exportiert.
- **Türbohrungen**: Der Ausschnitt jedes auf einer Tür gesetzten Geräts, jeder Klemmleiste oder SPS wird **vom Artikel gelesen** (Merkmal „Bohrung“ oder „Ausschnitt“: „22,5“ oder „Ø22,5 mm“ = rund; „30 x 40“ oder „92 × 138 mm“ = rechteckig), zentriert auf der Grundfläche des Geräts (zu validierende Annahme). Merkmal fehlt, unlesbar oder Platzbedarf unbekannt: Zeile **gemeldet**, kein Standardwert. **Bohrplan** (`layout.view.drilling`): eine Ansicht je Tür mit den Ausschnitten an ihrer Position und mit ihren Abmessungen, „?“ für Geräte ohne bekannten Ausschnitt. **Bohrungen exportieren** (`layout.drilling.export`): Excel, CSV oder PDF (Plan auf Seite 1), mit Quelle und Warnhinweis als Banner.
- **Vereinfachte thermische Schätzung** (`layout.thermal`, `layout.thermal.settings`, `layout.thermal.export`): **nicht normkonforme Schätzung, vor realer Verwendung durch eine Elektrofachkraft/ein Planungsbüro zu validieren** (weder IEC/TR 60890 noch IEC 61439-1 § 10.10). Die **Verlustleistung** jedes Geräts wird vom Artikel gelesen (Merkmal „Verlustleistung“, „Verluste“ oder „Dissipation“, in W, mit der Menge multipliziert) und je Schaltschrank summiert; ein Artikel ohne Wert wird gemeldet, und die Summe wird zu einer unteren Schranke („≥“). Die **Erwärmung** wird nur geschätzt, wenn der Benutzer den Wärmeübergangskoeffizienten **k** (W/(m²·K), der Dokumentation des Schaltschrankherstellers zu entnehmen, kein Standardwert) und die Montageart (bodenstehend oder Wandmontage) angibt: ΔT = P / (k × A), A = Außenfläche 2·(L·H + L·T + H·T) abzüglich der nicht austauschenden Flächen (Unterseite; Unterseite und Rückseite bei Wandmontage), im stationären Zustand und bei natürlicher Konvektion, ohne Lüftung oder Klimatisierung. Von Hand berechnetes Beispiel: Schaltschrank 800 × 2 000 × 400 mm bodenstehend, k = 5,5, P = 300 W: A = 5,12 m², ΔT = 300 / 28,16 = 10,65 K. Nur Größenordnung.
- **Lüftung und Klimatisierung** (in `layout.thermal.settings`): Geben Sie zusätzlich die Umgebungstemperatur und die maximale Innentemperatur (°C) an. Die thermische Schätzung zeigt dann, ob die natürliche Konvektion ausreicht, sonst den Mindestvolumenstrom eines Filterlüfters (m³/h) und die Mindestleistung eines Kühlgeräts (W). Verwendete Bilanz: über das Gehäuse abgeführte Wärme Qe = k × A × (Tmax − Tamb); Kühlgerät ≥ P − Qe; Lüfter ≥ 2,985 × (P − Qe) / (Tmax − Tamb), mit 2,985 = 3 600 / (1,2 × 1 005) für Luft um 20 °C auf Meereshöhe. Ist die Umgebungsluft wärmer als das Innenmaximum, wird nur ein Kühlgerät vorgeschlagen. Von Hand berechnetes Beispiel: P = 1 000 W, k × A = 11 W/K, 25 °C Umgebung, 35 °C Maximum: Qe = 110 W, Kühlgerät ≥ 890 W oder Lüfter ≥ 266 m³/h. Höhe, Feuchte und Filterverschmutzung werden nicht berücksichtigt: durch eine Elektrofachkraft/ein Planungsbüro zu validieren.
- Die Seitenansichten und der Bohrplan werden als Aufbauansichten mit dem Mitglied „projection“ gespeichert: **Dateiformat v4** (eine v3-Datei öffnet sich unverändert; eine v4-Datei wird von einer früheren Version der Software abgelehnt).

## Aufbau-Bereich

- Die Befehle **Dem Bereich zuweisen**, **Kanalfüllung…**, **Platte/Tür wechseln…** und **Leitung → Kanal…** haben ihre Schaltfläche im Aufbaufenster, zusätzlich zum Menü.
- Die Befehle des Abschnitts „Schaltschrank: Platten, Seiten, Bohrungen, Thermik“ haben ebenfalls ihre Schaltfläche.

## Einschränkungen

- Die Prüfung der Isolationsabstände (`layout.clearance.check`) ist nicht verfügbar; die Prüfungen bleiben geometrisch auf eingegebenen Schwellenwerten, **weder IEC 61439 noch Isolationsabstand**.
- Die automatische Anordnung führt keine thermische Berechnung durch und optimiert nicht die Zugänglichkeit.
- Zurückgestellt aus P26: eigene Abmessungen der Türen (nur die Platten haben sie), Seitenansichten mehrerer Platten in der Tiefe, Maße in den Seitenansichten, Drehung eines Türausschnitts, thermische Schätzung nach IEC/TR 60890 (tabellierte Konstanten nicht wiedergegeben), Lüftung und Klimatisierung.

## Türen, Seitenansichten und Ausschnitte

- **Türgröße**: Eine Tür kann kleiner als der Schrank sein (Breite × Höhe in mm). Ohne Angabe behält sie die Schrankgröße. Die Überstandsprüfung, der Bohrplan und die Exporte verwenden diese Größe.
- **Seiten- und Draufsicht**: Jedes Gerät erhält ein Tiefenmaß und ein Positionsmaß (höchstens 12 je Reihe; darüber weist eine Legende darauf hin).
- **Drehung der Ausschnitte**: Der Ausschnitt folgt der Drehung des Geräts (bei 90° und 270° werden Breite und Höhe vertauscht). Ein Ausschnitt, der über seine Tür hinausragt, wird gemeldet. Der exportierte Bohrplan enthält zusätzlich die Spalten „Drehung (°)“, „Gesetzter Ausschnitt (mm)“ und „Türmaße (mm)“.
- **Türposition**: Eine Tür, die kleiner als der Schrank ist, wird auf der Frontseite platziert (X vom linken Rand, Y vom oberen Rand des Schranks, in mm, linke obere Ecke der Tür). Ohne Angabe bleibt sie oben links (0; 0), wie bisher. Eine Tür, die über den Schrank hinausragen würde, wird abgelehnt, auch wenn sie später vergrößert wird. Draufsicht und Seitenansichten zeichnen die Geräte jeder Tür an ihrem Platz (zwei Türen nebeneinander überlagern sich nicht mehr); Frontansicht und Bohrplan einer platzierten Tür tragen die Legende „Porte n en (x ; y) mm“. Der exportierte Bohrplan enthält zusätzlich „Türposition (mm)“ und „Mitte im Schrank (mm)“. Die Position ist eine Einstellung des Schranks und wird mit der Tür entfernt, wenn die Anzahl der Türen verringert wird.
- **Überlappung von Türen**: Zwei platzierte Türen (eigene Position oder Größe), deren Rechtecke sich überdecken, werden von der Aufbauprüfung gemeldet („Portes qui se chevauchent“), ohne das Öffnen der Datei zu verhindern; **Türgröße** und **Türposition** lehnen eine neue Überlappung ab, und die Seiten- und Draufsicht zeichnen den Umriss jeder platzierten Tür an ihrer Position.
- **Versatz des Ausschnitts**: Hat der Artikel das Merkmal „Décalage découpe“ (oder „Décalage perçage“) im Format „dx;dy“ in mm (X nach rechts, Y nach unten, Gerät nicht gedreht), wird die Mitte des Ausschnitts entsprechend gegenüber der Gerätemitte verschoben; der Versatz dreht sich mit dem Gerät. Ohne dieses Merkmal bleibt der Ausschnitt mittig. Ein unlesbarer Wert wird gemeldet (Ausschnitt nicht platziert), nie ignoriert. Wert aus dem Datenblatt des Herstellers übernehmen und prüfen lassen.
