# Verdrahtung und Potenziale

## Leitungen

- **Leitung zeichnen** (`draw.wire`, teilweise): orthogonale Leitung.
- **Automatische Leitungskennzeichnung** (`wire.number.auto`): siehe [Kennzeichnung und Querverweise](reperage.md).
- **Verdrahtungsbindung**: Eine Leitung folgt einem verschobenen Symbol. Einschränkung: T-förmig angeschlossene Leitungen an einer gebundenen Leitung folgen nicht.
- **Leitungsklassen (Spannungen)**: Alt+1 Leistung, Alt+2 Steuerung AC, Alt+3 Steuerung DC +, Alt+4 0 V DC, Alt+5 Neutralleiter, Alt+6 PE, Alt+7 Hochspannung, Alt+8 Signal/Bus, Alt+0 automatisch. Ohne Auswahl wählt die Taste die Klasse des Leitungswerkzeugs und aktiviert es; bei ausgewählten Leitungen weist sie die Klasse **dem gesamten Potenzial** zu (ein Rückgängig-Schritt). Im Automatikmodus übernimmt eine von einer klassifizierten Leitung abgezogene Leitung deren Klasse. Jede Klasse hat auf dem Bildschirm, im Ausdruck und im PDF ihre Farbe, Stärke und Linienart (PE gestrichelt, Signal gepunktet); die aktuelle Klasse wird unten am Blatt angezeigt. **Leitungsklassen prüfen** (`wire.class.check`) meldet Potenziale, die Klassen mischen (24 V an 230 V angeschlossen …). Farben pro Projekt änderbar (`wire.class.<id>.color` als #RRGGBB, `.width`, `.dash`); übliche Standardfarben, von Ihrem Planungsbüro zu validieren. Der XML-Austauschexport überträgt die Klasse noch nicht.
- **Manuelle Leitungskennzeichnung** (`wire.number.manual`, F2 auf einer Leitung): Die Nummer gehört zum **Potenzial**; sie wird auf alle seine Leitungen geschrieben und gesperrt. Eine bereits an einem anderen Potenzial gesperrte Nummer wird abgelehnt; ein leerer Wert gibt das Potenzial an die automatische Nummerierung zurück, die eine gesperrte Nummer niemals ändert.
- **Leitung auftrennen** (`wire.break`, Werkzeug): Klick auf die Leitung = Trennung am gefangenen Punkt, beide Teile bleiben auf demselben Potenzial; Shift+Klick = Trennung mit einem Abstand von einem Rasterschritt (zwei Potenziale, der 2. Teil verliert seine Nummer). Abgelehnt an einem Ende oder einer Ecke. Eine der Leitung zugeordnete Kabelader bleibt am 1. Teil (wird gemeldet).
- **Leitung verfolgen** (`wire.trace`): hebt alle Mitglieder des Potenzials der Leitung auf allen Blättern hervor und listet sie im Protokoll auf; Esc löscht die Verfolgung. Es wird nichts im Projekt gespeichert.
- **Leitungsfarbe zuweisen** (`wire.color.assign`): IEC-60757-Code (BK BN RD OG YE GN BU VT GY WH PK TQ GNYE), auf den ausgewählten Leitungen oder auf dem gesamten Potenzial. Grün-Gelb außerhalb eines PE-Potenzials: Warnung (Prüfregel „cable.wire-protective-color“). Tabelle **À VALIDER** (zu validieren) durch eine Elektrofachkraft/ein Planungsbüro.
- **Leitungslänge berechnen** (`wire.length.calc`): **Richtwert, nicht normkonform**, nie gespeichert: Manhattan-Abstand zwischen den Mittelpunkten der Aufbauelemente an beiden Enden (gleicher Schaltschrank, gleiche Seite) + eine Reserve je Ende (standardmäßig 150 mm, Projekteinstellung „wire.length.reserve“). Kabelkanäle und Verlegewege werden nicht berücksichtigt. Vor realer Verwendung **À VALIDER** (zu validieren) durch eine Elektrofachkraft/ein Planungsbüro.

## Potenziale

- Die Potenziale werden aus den Verbindungspunkten und den Anschlüssen **berechnet**; sie werden nie als Projektdaten eingegeben oder gespeichert.
- Auffälligkeiten zu den Potenzialen erscheinen im Ergebnisbereich.
- Die Potenziale umfassen auch Geräte mit mehreren Anschlüssen.

## Einschränkungen

- **Sammelschiene zeichnen** (`draw.bus`) ist noch nicht verfügbar.
- Die Farbe einer Leitung wird noch nicht in der Linie dargestellt.
