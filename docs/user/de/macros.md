# Makros (Standardschaltungen)

Ein Makro ist ein wiederverwendbarer, bereits verdrahteter und gekennzeichneter Schaltplanausschnitt, der mit einem Klick gesetzt wird: Motorabzweig, Steuerstromkreis, Meldeleuchte, Stromversorgung… Es übernimmt die Symbole, Leitungen, Texte, Formen, Bauteile (mit ihren Artikelreferenzen und Eigenschaften), die zugehörigen Klemmleisten und Klemmen, die Kabel und ihre Adern.

**Warnhinweis**: Die mitgelieferten Makros sind Prinzipschaltpläne mit fiktiven Artikeln `DEMO-…`; ihre Werte sind Richtwerte und mit „À VALIDER par un électricien/BE avant usage réel“ (vor realer Verwendung durch eine Elektrofachkraft/ein Planungsbüro zu validieren) gekennzeichnet.

## Makro-Bereich

- Reduzierte Oberfläche: Schaltfläche **Makros** der Leiste (unter Symbole). Der Bereich zeigt die Vorschaubilder, ein Suchfeld (Name, Kategorie, Beschreibung; Akzente und Groß-/Kleinschreibung werden ignoriert) und die Schaltfläche ★, die nur die Favoriten behält.
- Klassische Oberfläche: **Einfügen › Makro einfügen** (`macro.insert`, **Ctrl+Shift+M**) ohne gewähltes Makro öffnet den Bereich in einem Fenster.
- Doppelklick oder Enter: fügt das Makro ein; ein Vorschaubild auf das Blatt **ziehen** setzt es am Ablegepunkt (Standardwerte der Variablen).
- Rechtsklick: einfügen, zu Favoriten hinzufügen/entfernen, bearbeiten, umbenennen, löschen, exportieren. Die **Start-Makros** sind schreibgeschützt (man kann sie exportieren und die Kopie dann zum Ändern wieder importieren).

## Start-Makros

| Makro | Inhalt |
|---|---|
| Direkter Motorabzweig | Querverweise L1/L2/L3, Motorschutzschalter, Schütz, Klemmleiste -X1, Kabel 4G, Motor M 3~, und Ein-/Aus-Steuerung mit Selbsthaltung am selben Schütz (Querverweise 24V/0V) |
| Motorabzweig mit Frequenzumrichter | Querverweise L1/L2/L3, Motorschutzschalter, Frequenzumrichter, Klemmleiste -X1, Kabel 4G, Motor M 3~ |
| Ein-/Aus-Steuerung mit Selbsthaltung | Aus (Öffner), Ein (Schließer), Kontakt 13-14 des Schützes, Spule |
| Not-Halt | Pilzdrucktaster (Öffner) zwischen 24V und einem Ausgangs-Querverweis (Variable `SORTIE`, Standard 24V-AU) |
| Meldeleuchte | Meldeleuchte zwischen 24V und 0V, Beschriftung als Variable |
| Netzteil 24 V | Querverweise L1/N, 2-poliger Schutzschalter, Schaltnetzteil, Querverweise 24V/0V |
| Wendeschaltung (Départ moteur inverseur) | Motorschutzschalter, zwei Schütze (Phasen L1 und L3 getauscht), Klemmleiste, Kabel, Motor, Steuerung beider Drehrichtungen mit elektrischer Verriegelung |
| Stern-Dreieck-Anlauf (Départ moteur étoile-triangle) | Netz-, Stern- und Dreieckschütz, Zeitrelais, Motor mit sechs Klemmen, Steuerung |
| Motorabzweig mit Sanftanlasser (Départ moteur démarreur progressif) | Motorschutzschalter, Schütz, Sanftanlasser, Klemmleiste, Kabel, Motor, Steuerung |
| Hebepumpe (Pompe de relevage) | geschützter Motorabzweig, Steuerung über Schwimmerschalter, Meldeleuchten |
| Beleuchtung mit Stromstoßschalter (Éclairage par télérupteur) | Leitungsschutzschalter, Stromstoßschalter, parallele Taster, Lampen |
| Not-Halt mit Sicherheitsrelais (Arrêt d'urgence avec relais de sécurité) | zweikanaliger Not-Halt, Sicherheitsrelais, Rückstellung, überwachte Schütze |

Diese Schaltpläne sind Richtwerte: Lassen Sie sie vor jedem realen Einsatz von einer Elektrofachkraft oder einem Planungsbüro prüfen.

## Makro einfügen

1. Das Makro wählen; hat es Variablen (Leistung, Beschriftung, Artikel…), bietet ein Formular deren Standardwerte an.
2. Das Vorschau-Symbol folgt dem Cursor, am Raster gefangen: **R** / **Shift+R** dreht, **M** spiegelt, **Esc** bricht ab.
3. Ein Klick setzt das Makro in **einem einzigen Rückgängig-Schritt** (Ctrl+Z entfernt es vollständig).

Beim Setzen angewendete Regeln:

- **Kennzeichen**: Die Betriebsmittel erhalten die nächsten freien Kennzeichen nach den Kennzeichnungsregeln des Projekts (ein Kennzeichen „-Q?“ oder „-KM?“ ist immer zu vergeben). Die Spule, die Pole und die Kontakte desselben Schützes behalten **dasselbe** Kennzeichen. Im Makro geschriebene Buchstaben bleiben erhalten, wenn sie den des Symbols präzisieren („-KM?“ an einer Spule K ergibt KM1, das zum Funktionscode des Bauteils wird), außer im ANSI-Schaltplan oder wenn das Projekt den Buchstaben übersetzt. Ein ohne Neunummerierung erstelltes Makro behält seine Kennzeichen, wenn sie frei sind; ein Bauteil ohne Symbol behält sein Kennzeichen, wenn es frei ist (es wird nicht neu nummeriert).
- **Klemmleisten**: Ihr Kennzeichen folgt derselben Vorlage wie die Betriebsmittel („-X1“ im Makro = Klemmleiste X Nr. 1 des Projekts: X1 oder -X1 je nach Vorlage). Eine bestehende Klemmleiste dieses Kennzeichens und derselben Art (Klemmleiste oder Steckverbinder, Stift oder Buchse) erhält die Klemmen im Anschluss, nummeriert nach ihren eigenen; bei anderer Art wird eine neue Klemmleiste mit dem nächsten freien Kennzeichen angelegt, mit einer Warnung. Ein Kennzeichen „-X?“ legt immer eine neue Klemmleiste an. Auf dem Blatt zeigt die erste verknüpfte Klemme die vollständige Bezeichnung („-X1:1“), die folgenden ihre Nummer („:2“).
- **Kabel**: Kennzeichen nach derselben Vorlage; „-W?“ oder ein bereits vergebenes nimmt das nächste freie; die Adern folgen den neuen Leitungen. Der Querschnitt kann aus einer Variablen stammen (Attribut `macro.crossSection` des Kabels, z. B. `{{SECTION}}`: Zahl > 0 und ≤ 1000 mm², sonst Ablehnung); ein Text `{{@CABLE}}` (oder `{{@CABLE2}}`…) wird beim Setzen zur aus der Entität erzeugten Beschriftung des Kabels („-W1 H07RN-F 4G2,5 mm²“).
- **Leitungen**: ohne Nummer gesetzt; sofort nummeriert, wenn die Einstellung „Leitungen automatisch nummerieren“ aktiv ist – wie beim Leitungswerkzeug nummeriert diese Einstellung auch die anderen Leitungen des Projekts ohne Nummer, im selben Rückgängig-Schritt. Die Leitungsnummern werden von den Verbindungspunkten und Enden abgerückt (Bildschirm und Papier). Die Potenziale werden neu berechnet.
- **Querverweise**: Ihre Beschriftung bleibt erhalten, sie schließen sich daher den gleichnamigen Potenzialen des Projekts an (L1, 24V…).
- **Artikel**: Die Referenzen bleiben erhalten (oder werden durch den Wert der Variablen ersetzt).

## Makro erstellen

1. Den Schaltplanausschnitt auf dem Blatt auswählen (Symbole, Leitungen, Texte; die zugehörigen Klemmen und Kabel folgen automatisch).
2. **Einfügen › Makro erstellen…** (`macro.create`), auch in der Minileiste der Auswahl.
3. Name, Kategorie, Beschreibung, Einfügepunkt (links unten, links oben oder Mitte) und die Neunummerierung der Kennzeichen eintragen.
4. **Variablen**: Vor dem Erstellen des Makros `{{NOM}}` in einen Text, ein Kennzeichen, ein Attribut oder eine Artikelreferenz schreiben; jedes Token wird zu einer Variablen, für die man den Standardwert eingibt. `macro.edit` ändert anschließend Beschriftungen und Standardwerte.

Das Makro wird in `%APPDATA%\LammeCAD\macros` gespeichert (Datei `.vmacro`); das Projekt wird nicht verändert. `macro.import` und `macro.export` tauschen `.vmacro`-Dateien aus; eine importierte Datei wird vollständig geprüft (Größe, Struktur, Verweise) und bei Ungültigkeit mit einer Meldung abgelehnt.

## Blätter aus einer Tabelle erzeugen

**Einfügen › Blätter aus einer Tabelle erzeugen…** (`folio.generate.table`) legt Abzweige in Serie aus einer Excel-Datei (.xlsx) oder CSV an.

- Eine Zeile = ein gesetztes Makro. Die Spalte **macro** gibt den Namen des Makros an (Bibliothek oder Start-Makros); ohne diese Spalte wird der Name abgefragt und gilt für alle Zeilen.
- Die anderen Spalten, deren Kopfzeile der Name einer Variablen des Makros ist, füllen diese (`DEPART`, `PUISSANCE`, `SECTION`…; Klammern, Groß-/Kleinschreibung und Akzente werden ignoriert). Eine leere Zelle behält den Standardwert des Makros.
- Automatische, nicht konfigurierbare Platzierung: Die Makros werden nebeneinander in den freien Bereich des Blatts (außerhalb von Rahmen und Schriftfeld) gesetzt; ein neues Blatt wird angelegt, wenn das nächste nicht mehr passt. Die Kennzeichnung folgt den Projektregeln.
- Eine Vorschau listet die anzulegenden Blätter und Kennzeichen und die Fehler Zeile für Zeile auf (unbekanntes Makro, abgelehnter Wert, zu großes Makro, abgelehnte Excel-Formel). Fehlerhafte Zeilen werden ignoriert, die anderen erzeugt.
- Alles ist ein einziger Rückgängig-Schritt. Höchstens 500 Zeilen je Erzeugung.

## Projekt aus einer XML-Beschreibung erzeugen

**Einfügen › Projekt aus einer XML-Beschreibung erzeugen…** (`project.recipe.run`) erstellt Blätter und Makros aus einer bearbeitbaren XML-Datei (von Hand oder von einem anderen Werkzeug erzeugt). **XML-Beschreibungsvorlage speichern…** (`project.recipe.template`) schreibt ein Beispiel der Struktur.

- Wurzel `<lammecad-project version="1">`; `<property name="name|client|job" value="…"/>` füllt die Projektangaben.
- `<group name="…">` fasst `<folio name="…" title="…">` zusammen (die Gruppe wird zum Abschnitt der Dokumentation). Jedes `<macro name="…">` wird nebeneinander gesetzt; bei Bedarf entsteht ein Folgeblatt. `<var name="…" value="…"/>` setzt eine Variable.
- `<option-point name="…" macro="…"/>` in einem Makro setzt ein Untermakro auf diesen Optionspunkt (das Untermakro muss den Filter des Punkts tragen).
- Attribut `option="…"` an Gruppe, Blatt, Makro oder Optionspunkt: Das Element wird nur erzeugt, wenn die Option angehakt ist („Standard + Optionen").
- Vorschau mit Fehlern je Dateizeile, dann ein einziger Rückgängig-Schritt. DTD und Entitäten werden abgelehnt; höchstens 500 Blätter und 2 000 Makros.

## Projektmakros

Ein Makro kann **in die Projektdatei eingebettet** werden: Es reist mit ihr und bleibt auf einem anderen Rechner identisch. Im Makro-Bereich Quelle **Projekt** (am Listenanfang); ein Projektmakro verdeckt das gleichnamige Bibliotheks- oder Start-Makro.

- `macro.create.project` erstellt ein Projektmakro aus der Auswahl (gleiche Felder wie `macro.create`, es wird nichts in die Benutzerbibliothek geschrieben).
- `macro.project.save` kopiert das gewählte Makro (Bibliothek oder Start) ins Projekt.
- `macro.delete` entfernt ein Makro aus dem Projekt.
- `macro.rename` und `macro.edit` benennen ein Projektmakro **an Ort und Stelle** um und ändern es (Kategorie, Beschreibung, Variablen): derselbe Eintrag, kein Löschen und Neuanlegen; die gesetzten Vorkommen folgen dem neuen Namen und bleiben „aktuell“ (Name, Kategorie und Beschreibung gehen nicht in den Fingerabdruck des Makros ein).
- `macro.replace` (**Inhalt des Makros durch die Auswahl ersetzen**) ersetzt den Inhalt eines Projekt- oder Bibliotheksmakros durch die Auswahl des Blatts; Name, Kategorie, Beschreibung und Variablen bleiben erhalten.
- Anlegen, Hinzufügen, Ersetzen, Umbenennen und Entfernen sind Rückgängig-Schritte des Projekts. Höchstens 32 Makros, je 1 MiB; die Projektdatei prüft sie beim Öffnen wie eine importierte Makrodatei erneut und lehnt ungültigen Inhalt ab.

## Blattübergreifende Makros

**Einfügen › Makro aus ganzen Blättern erstellen…** (`macro.create.folios`) erstellt ein Makro aus dem gesamten kopierbaren Inhalt (ohne erzeugten Inhalt) mehrerer Blätter: Die Nummern (`3-5` oder `2,4`), den Namen und das Ziel (Projekt oder Bibliothek) eingeben. Ein Blatt ohne kopierbaren Inhalt wird ignoriert. Auf mehrere Blätter verteilte Betriebsmittel (Spule auf einem Blatt, Kontakte auf einem anderen) bleiben **ein einziges Betriebsmittel**. Der Einfügepunkt wird auf dem ersten Blatt festgelegt; die anderen Blätter behalten dieselben Koordinaten.

Beim Einfügen wird die erste Seite auf dem aktiven Blatt gesetzt; die folgenden werden **anschließend angelegt** (Nummern minimal verschoben, gleiches Format und gleiches Raster wie das Zielblatt, Name und Titel vom Makro übernommen). Blattverweise, Querverweise, Kennzeichen und Leitungsnummern werden neu berechnet; alles ist **ein einziger Rückgängig-Schritt**. **Makro aus einer Auswahl je Blatt.** Wenn nur ein Teil jedes Blatts in das Makro eingehen soll:

1. Auf dem ersten Blatt die Elemente auswählen, dann **Einfügen › Auswahl des Blatts zum laufenden Makro hinzufügen** (`macro.sources.add`); das erste hinzugefügte Blatt ist **Seite 1**;
2. Zum nächsten Blatt wechseln, auswählen, erneut hinzufügen (bis zu 32 Blätter). Ein nochmaliges Hinzufügen desselben Blatts **ersetzt** dessen Auswahl, ohne seine Position zu ändern; **Auswahlen des laufenden Makros leeren** (`macro.sources.clear`) beginnt bei null;
3. **Einfügen › Makro aus den gemerkten Auswahlen erstellen…** (`macro.create.sources`) fragt Name, Kategorie, Beschreibung, Einfügepunkt, Kennzeichnung und Ziel (Projekt oder Bibliothek) ab.

Die gemerkten Auswahlen werden nicht gespeichert: Sie verschwinden beim Schließen des Projekts und sobald das Makro erstellt ist. Eine Ablehnung (ungültiger Name, erzeugter Inhalt, gelöschtes Blatt) behält sie bei.

**Vorschau-Symbol beim Setzen.** Bei einem blattübergreifenden Makro zeigt das Vorschau-Symbol die **Seite 1** und eine Beschriftung „+N Blatt/Blätter“ neben dem Cursor (die folgenden Seiten werden beim Klick angelegt). Die Beschriftung hat keine Auswirkung auf das Setzen.

## Vorkommen aktualisieren

Ein über die Oberfläche gesetztes Makro (Setzwerkzeug, Drag-and-drop, `macro.insert`) speichert ein **verknüpftes Vorkommen**: Name des Makros, Fingerabdruck der gesetzten Version, Blätter, erzeugte Entitäten, Versatz / Drehung / Spiegelung des Setzens, Werte der Variablen, Kennzeichen der Betriebsmittel, Klemmleisten und Kabel. Die Erzeugung von Blättern aus einer Tabelle und die per Skript ohne Verknüpfung gesetzten Makros (`link` falsch) speichern keines.

**Vorkommen des Makros aktualisieren** (`macro.occurrences.update`, im Bereich gewähltes Makro) ersetzt den Inhalt jedes Vorkommens, dessen Version abweicht, durch die aktuelle Version des Makros, mit denselben Setzparametern erneut abgespielt, in **einem einzigen Rückgängig-Schritt**. Soweit möglich bleiben erhalten:

- die **Kennzeichen** der Betriebsmittel, Klemmleisten und Kabel (aus der Zeichnung gelesen: ein von Hand geändertes Kennzeichen bleibt erhalten, wenn es frei ist); der Artikel und die Attribute der Bauteile;
- die **Leitungsnummern** mit gleichem Verlauf;
- die **äußeren Anschlüsse**: Die äußeren Leitungen, die einen Anschluss oder ein Leitungsende des Vorkommens berührten, bleiben angeschlossen, wenn die neue Version am selben Punkt einen Anschluss oder ein Ende hat; andernfalls werden sie als verloren gemeldet;
- die Aufbauziele (`LayoutItem`) der wiedergefundenen Betriebsmittel.

Die **E/A-Kanäle, Klemmen und äußeren Adern**, die auf den Inhalt eines Vorkommens verweisen, werden auf die neuen Symbole **übertragen**: Zuordnung über den Makroschlüssel (Betriebsmittel des Makros, Symboltyp, Rang je Seite, Y, X), Anschluss bleibt erhalten, wenn er am neuen Symbol existiert, Aderleitung über ihren Verlauf wiedergefunden; die Anzahl der übertragenen Verknüpfungen steht im Bericht. Eine einzige Verknüpfung ohne Entsprechung genügt, um das Vorkommen abzulehnen (nichts wird verändert).

Der **Bericht** (Bereich Ergebnisse) gibt je Vorkommen die Aktualisierung oder den Ablehnungsgrund an. Ein Vorkommen bleibt unberührt und steht im Bericht, wenn: eines seiner Blätter gelöscht wurde; ein E/A-Kanal, eine Klemme oder eine äußere Ader, die mit seinem Inhalt verknüpft ist, **keine Entsprechung** in der neuen Version hat; ein Betriebsmittel mit äußerem Inhalt geteilt wird; die Validierung das Ergebnis ablehnt. Bei einem Vorkommen, dessen gesamter Inhalt gelöscht wurde, wird die Verknüpfung entfernt. Hat die neue Version weniger Seiten, bleiben die überzähligen Blätter leer bestehen, und dies wird gemeldet.

## Varianten, Filter und Optionspunkte

- **Varianten, Filter und Optionspunkte des Makros** (`macro.smart.edit`): Variantenfamilie, Filter (durch „," getrennt) und Optionspunkte im Format `name@x,y:filter` (Positionen in mm im Makro-Koordinatensystem, durch „;" getrennt).
- **Makros filtern** (`macro.filter`): Nur Makros mit dem gewählten Filter bleiben im Makro-Bereich.
- **Variante wechseln** (`macro.variant`): Ein von einem Makro gesetztes Objekt wählen, dann ein anderes Makro derselben Familie. Platzierung, Variablenwerte und Kennzeichen mit gleichem Schlüssel bleiben erhalten; ein Rückgängig-Schritt.
- **Makro-Option setzen** (`macro.option.fill`): Einen Optionspunkt des gewählten Vorkommens wählen, dann ein Makro mit dem Filter des Punkts; es wird mit gleicher Drehung und Spiegelung auf diesen Punkt gesetzt.

## Anschlussbezeichnungen je Instanz

Ein gesetztes Symbol kann eigene Anschlussbezeichnungen tragen (aufeinanderfolgende Kontakte 13-14, 23-24…). Im **Inspektor**, Abschnitt **Verbindungen**, hat jeder Anschluss eine änderbare Zeile „Bezeichnung Anschluss X“: Eine Bezeichnung mit höchstens 16 Zeichen ersetzt die der Definition nur für dieses Exemplar (ein Rückgängig-Schritt); sie zu leeren stellt die der Definition wieder her. Die Bezeichnung der Instanz erscheint auch in der Zeile „Anschluss …“ des Inspektors und in den Auffälligkeitszeilen des Bereichs Ergebnisse („Anschluss nicht angeschlossen“…). Die Definition des Symbols wird nie verändert.

## Einschränkungen

- Die Verknüpfung eines Vorkommens ist eine Entität des Projekts (`macroOccurrence`): Ein Projekt, das eine enthält, lässt sich in einer früheren Version der Software nicht mehr öffnen (unbekannter Entitätstyp). Höchstens 4 000 Vorkommen je Projekt.
- Ein von einer früheren Version der Software gesetztes blattübergreifendes Makro wird wie ein Ein-Blatt-Makro gelesen (alle Entitäten auf dem Zielblatt).
- Die Betriebsmittel eines Vorkommens werden über ihr Kennzeichen im Makro und ihre Position (geometrischer Rang) wiedergefunden: Eine Version, die das Betriebsmittel tiefgreifend umgestaltet, kann dessen Kennzeichen verlieren.
- SPS und E/A-Kanäle werden nicht mitgenommen (ihre Anzahl wird beim Erstellen gemeldet).
- Das Vorschaubild wird bei der Anzeige neu berechnet (in der Datei wird kein Bild gespeichert).
- Die Beschriftung `{{@CABLE}}` wird beim Setzen geschrieben: Sie folgt einer späteren Änderung des Kabels nicht.

## Befehle aufzeichnen und wiedergeben

Anders als die Schaltplanmakros oben: **Extras › Befehle aufzeichnen** (`macro.record`) notiert die Befehle, die Sie ausführen (Menüs, Tastenkürzel, Schaltflächen), mit ihrem einfachen Parameter (Text, Ja/Nein, Zahl); erneut ausführen, um anzuhalten und die Folge in einer `.json`-Datei zu speichern. Zeichenklicks werden nicht aufgezeichnet, und ein über ein Formular ausgeführter Befehl öffnet dieses Formular bei der Wiedergabe erneut.

**Extras › Aufgezeichnete Befehle wiedergeben** (`macro.run`) gibt die Folge der Sitzung oder eine Datei wieder. Eine Datei wird geprüft (Format, Größe, dieser Version bekannte Befehle) und die Befehlsliste wird vor jeder Ausführung angezeigt. Jeder Befehl behält seinen eigenen Rückgängig-Schritt; die Wiedergabe stoppt beim ersten Befehl, der im aktuellen Projektzustand nicht ausführbar ist. Aus Sicherheitsgründen wird ein Text (Dateipfad…) oder Ja/Nein aus einer Datei nie übergeben: der Befehl fragt erneut; nur Zahlen werden übernommen. Ein fehlschlagender Befehl stoppt die Wiedergabe ebenfalls.
