import json, os, sys
OUT = sys.argv[1]
NOTE = "Donnée de démonstration fictive"
files = {}
def art(file, ref, fam, des, price, weight=None, size=None, chars=None, ch=None, unit="Piece", acc=None, obsolete=False, repl=""):
    a = {"reference": ref, "manufacturer": "DEMO", "family": fam, "designation": des,
         "supplier": "DEMO Distribution", "unit": unit, "price": price}
    if weight is not None: a["weight"] = weight
    if size: a["size"] = {"width": size[0], "height": size[1], "depth": size[2]}
    c = dict(chars or {}); c["Note"] = NOTE; a["characteristics"] = c
    if ch:
        chans = []
        for x in ch:
            d = {"id": x[0]}
            if x[1].startswith("iec."): d["symbolKey"] = x[1]
            else: d["role"] = x[1]
            d["count"] = x[2] if len(x) > 2 else 1
            chans.append(d)
        a["symbolKeys"] = list(dict.fromkeys(d["symbolKey"] for d in chans if "symbolKey" in d))
        a["channels"] = chans
    if acc: a["accessories"] = [{"reference": r, "quantity": q} for r, q in acc]
    if obsolete: a["obsolete"] = True; a["replacement"] = repl
    files.setdefault(file, []).append(a)

R = "iec.relay."; P = "iec.prot."; C = "iec.ctrl."; T = "iec.term."; S = "iec.sens."; E = "iec.elec."
COILS = [("24DC", "24 V DC", R + "coil_dc"), ("230AC", "230 V AC 50 Hz", R + "coil_ac")]
fr = lambda x: str(x).replace(".", ",")

# --- Contacteurs
f, fam = "contacteurs", "Contacteurs"
for a_, kw in [(9, 4), (12, 5.5), (18, 7.5), (25, 11), (32, 15), (40, 18.5), (50, 22), (65, 30)]:
    size = (45, 75, 85) if a_ <= 18 else (45, 85, 95) if a_ <= 32 else (75, 125, 120)
    for code, u, coil in COILS:
        dc = code == "24DC"
        acc = [("DEMO-AX-AP-D24" if dc else "DEMO-AX-AP-RC230", 1)] if a_ >= 40 else None
        art(f, f"DEMO-CT-3P-{a_:02d}-{code}", fam, f"Contacteur tripolaire {a_} A AC-3, bobine {u}, 1 F intégré",
            round(20 + a_ * 1.5) + (5 if dc else 0), round(0.3 + a_ * 0.015, 2), size,
            {"Ie AC-3": f"{a_} A", "Puissance moteur 400 V": f"{fr(kw)} kW", "Ue": "400 V AC", "Pôles": "3", "Tension bobine": u},
            [("bobine", coil), ("poles", R + "contact_power_3p"), ("13-14", R + "contact_no")], acc=acc)
for a_ in (20, 25, 40, 63):
    for code, u, coil in COILS:
        art(f, f"DEMO-CT-4P-{a_}-{code}", fam, f"Contacteur tétrapolaire {a_} A AC-1, bobine {u}",
            round(25 + a_ * 1.2) + (5 if code == "24DC" else 0), round(0.35 + a_ * 0.012, 2), (45, 85, 95) if a_ <= 25 else (75, 125, 120),
            {"Ie AC-1": f"{a_} A", "Ue": "400 V AC", "Pôles": "4", "Tension bobine": u},
            [("bobine", coil), ("poles", R + "contact_power_4p")])
for no, nc in ((4, 0), (3, 1), (2, 2)):
    for code, u, coil in COILS:
        ch = [("bobine", coil), ("F", R + "contact_no", no)] + ([("O", R + "contact_nc", nc)] if nc else [])
        art(f, f"DEMO-CA-{no}{nc}-{code}", fam, f"Contacteur auxiliaire {no} F + {nc} O, bobine {u}",
            25 if code == "230AC" else 30, 0.3, (45, 75, 85),
            {"Ith": "10 A", "Contacts": f"{no} F + {nc} O", "Tension bobine": u}, ch)
for a_, code, u, coil in ((9, "24DC", "24 V DC", R + "coil_dc"), (12, "230AC", "230 V AC 50 Hz", R + "coil_ac")):
    art(f, f"DEMO-CT0-{a_:02d}-{code}", fam, f"Contacteur tripolaire {a_} A AC-3, bobine {u} (ancienne série)",
        30, 0.4, (45, 80, 90), {"Ie AC-3": f"{a_} A", "Ue": "400 V AC", "Pôles": "3", "Tension bobine": u},
        [("bobine", coil), ("poles", R + "contact_power_3p")], obsolete=True, repl=f"DEMO-CT-3P-{a_:02d}-{code}")

# --- Disjoncteurs
f, fam = "disjoncteurs", "Disjoncteurs"
CAL = (6, 10, 16, 20, 25, 32, 40, 63)
for n, key in ((1, "breaker1p"), (2, "breaker2p"), (3, "breaker3p"), (4, "breaker4p")):
    for a_ in CAL:
        art(f, f"DEMO-DJ-{n}P-C{a_:02d}", fam, f"Disjoncteur modulaire {n}P {a_} A courbe C, 6 kA",
            round(6 * n + a_ * 0.1 * n) + 2, round(0.12 * n, 2), (18 * n, 85, 72),
            {"In": f"{a_} A", "Courbe": "C", "Pôles": f"{n}P", "Pouvoir de coupure": "6 kA", "Ue": "230 V AC" if n == 1 else "400 V AC"},
            [("principal", P + key)])
for n, key in ((2, "rcd2p"), (4, "rcd4p")):
    for a_ in (25, 40, 63):
        art(f, f"DEMO-ID-{n}P-{a_}-30", fam, f"Interrupteur différentiel {n}P {a_} A 30 mA type A",
            30 * n // 2 + a_ // 2 + 10, round(0.11 * n, 2), (18 * n, 85, 72),
            {"In": f"{a_} A", "Sensibilité": "30 mA", "Type": "A", "Pôles": f"{n}P"}, [("principal", P + key)])
for a_ in (10, 16, 20, 32):
    art(f, f"DEMO-DD-1PN-C{a_}-30", fam, f"Disjoncteur différentiel 1P+N {a_} A courbe C 30 mA type A",
        50 + a_ // 2, 0.22, (36, 85, 72),
        {"In": f"{a_} A", "Courbe": "C", "Sensibilité": "30 mA", "Type": "A", "Pôles": "1P+N", "Pouvoir de coupure": "6 kA"},
        [("principal", P + "rcbo1pn")])

# --- Disjoncteurs-moteurs / relais thermiques
RANGES = [(0.4, 0.63), (0.63, 1), (1, 1.6), (1.6, 2.5), (2.5, 4), (4, 6.3), (6, 10), (9, 14), (13, 18), (17, 23), (20, 25), (24, 32)]
f, fam = "disjoncteurs-moteurs", "Disjoncteurs-moteurs"
for i, (lo, hi) in enumerate(RANGES):
    art(f, f"DEMO-DM-{hi}A", fam, f"Disjoncteur-moteur magnétothermique tripolaire, réglage {fr(lo)} à {fr(hi)} A",
        45 + 3 * i, 0.35, (45, 90, 75),
        {"Plage de réglage": f"{fr(lo)}-{fr(hi)} A", "Pôles": "3", "Ue": "400 V AC", "Pouvoir de coupure": "50 kA" if hi <= 10 else "15 kA", "Classe de déclenchement": "10"},
        [("principal", P + "breaker_motor3p")])
for hi in (4, 10):
    art(f, f"DEMO-DM0-{hi}A", fam, f"Disjoncteur-moteur tripolaire jusqu'à {hi} A (ancienne série)", 50, 0.4, (45, 95, 80),
        {"Pôles": "3", "Ue": "400 V AC"}, [("principal", P + "breaker_motor3p")], obsolete=True, repl=f"DEMO-DM-{hi}A")
f, fam = "relais-thermiques", "Relais thermiques"
for i, (lo, hi) in enumerate(RANGES + [(30, 40)]):
    art(f, f"DEMO-TH-{hi}A", fam, f"Relais thermique tripolaire, réglage {fr(lo)} à {fr(hi)} A, 1 F + 1 O",
        30 + 2 * i, 0.15 if hi <= 32 else 0.3, (45, 70, 75) if hi <= 32 else (55, 80, 100),
        {"Plage de réglage": f"{fr(lo)}-{fr(hi)} A", "Classe de déclenchement": "10", "Réarmement": "manuel ou automatique", "Contacts": "1 F + 1 O"},
        [("principal", P + "thermal_relay3p"), ("95-96", R + "contact_thermal_nc"), ("97-98", R + "contact_thermal_no")])
art(f, "DEMO-TH0-10A", fam, "Relais thermique tripolaire 6 à 10 A (ancienne série)", 35, 0.2, (45, 75, 80),
    {"Plage de réglage": "6-10 A"}, [("principal", P + "thermal_relay3p"), ("95-96", R + "contact_thermal_nc")], obsolete=True, repl="DEMO-TH-10A")

# --- Relais
f, fam = "relais", "Relais"
RCOILS = [("12DC", "12 V DC", "coil_dc"), ("24DC", "24 V DC", "coil_dc"), ("24AC", "24 V AC", "coil_ac"), ("230AC", "230 V AC", "coil_ac")]
for n, ith in ((1, 16), (2, 8), (4, 6)):
    for code, u, coil in RCOILS:
        ch = [("bobine", R + coil), ("11-12-14", R + "contact_co_11_12_14")]
        if n >= 2: ch.append(("21-22-24", R + "contact_co_21_22_24"))
        if n == 4: ch.append(("31-41", "ContactCo", 2))
        art(f, f"DEMO-RL-{n}RT-{code}", fam, f"Relais miniature embrochable {n} RT {ith} A, bobine {u}",
            6 + 2 * n, round(0.03 + 0.01 * n, 2), (13 if n == 1 else 21, 29, 28 if n < 4 else 35),
            {"Contacts": f"{n} RT", "Ith": f"{ith} A", "Tension bobine": u, "Tension de commutation max.": "250 V AC"},
            ch, acc=[(f"DEMO-AX-SOC-{n}RT", 1)])
for code, lab, coil, cont in (("ON", "retard à la mise sous tension", "coil_delay_on", "contact_co_timed_on"),
                              ("OFF", "retard à la mise hors tension", "coil_delay_off", "contact_co_timed_off"),
                              ("MULTI", "multifonction", "coil_delay_both", "contact_co_timed_both")):
    for uc, u in (("24DC", "24 V DC"), ("230AC", "230 V AC")):
        art(f, f"DEMO-TP-{code}-{uc}", fam, f"Relais temporisé {lab}, 0,1 s à 100 h, 1 RT 8 A, alimentation {u}",
            40 if code != "MULTI" else 50, 0.08, (17.5, 90, 65),
            {"Fonction": lab, "Plage": "0,1 s - 100 h", "Contacts": "1 RT", "Ith": "8 A", "Alimentation": u},
            [("bobine", R + coil), ("15-16-18", R + cont)])
art(f, "DEMO-RS-2F-24DC", fam, "Relais de sécurité arrêt d'urgence, 2 F guidés, 24 V DC", 150, 0.2, (22.5, 100, 115),
    {"Contacts": "2 F à guidage forcé", "Alimentation": "24 V DC", "Niveau de sécurité": "non qualifié (article fictif)"},
    [("bobine", R + "coil_safety"), ("securite", R + "safety_2no_guided")])
art(f, "DEMO-RS-FO-24DC", fam, "Relais de sécurité, 1 F + 1 O guidés, 24 V DC", 130, 0.2, (22.5, 100, 115),
    {"Contacts": "1 F + 1 O à guidage forcé", "Alimentation": "24 V DC", "Niveau de sécurité": "non qualifié (article fictif)"},
    [("bobine", R + "coil_safety"), ("securite", R + "safety_no_nc_guided")])
for a_ in (10, 25, 40):
    art(f, f"DEMO-SS-{a_}A", fam, f"Relais statique monophasé {a_} A, commande 4-32 V DC", 20 + a_, 0.1, (45, 60, 30),
        {"Ie": f"{a_} A", "Commande": "4-32 V DC", "Tension commutée": "24-480 V AC", "Commutation": "au zéro de tension"},
        [("commande", R + "coil_static_input"), ("sortie", R + "static_output_no")])
for uc, u in (("24AC", "24 V AC"), ("230AC", "230 V AC")):
    art(f, f"DEMO-TL-16A-{uc}", fam, f"Télérupteur modulaire 1 F 16 A, bobine {u}", 20, 0.1, (18, 85, 65),
        {"Contacts": "1 F", "Ith": "16 A", "Tension bobine": u}, [("bobine", R + "coil_impulse"), ("1-2", R + "contact_no_impulse")])
art(f, "DEMO-RL0-2RT-24DC", fam, "Relais miniature 2 RT 5 A, bobine 24 V DC (ancienne série)", 9, 0.05, (21, 29, 30),
    {"Contacts": "2 RT", "Ith": "5 A", "Tension bobine": "24 V DC"},
    [("bobine", R + "coil_dc"), ("11-12-14", R + "contact_co_11_12_14"), ("21-22-24", R + "contact_co_21_22_24")],
    obsolete=True, repl="DEMO-RL-2RT-24DC")

# --- Boutons et voyants (Ø 22 mm)
f, fam = "boutons-voyants", "Boutons et voyants"
B = (30, 30, 60)
for col in ("vert", "noir", "blanc", "bleu", "jaune"):
    art(f, f"DEMO-BP-F-{col.upper()}", fam, f"Bouton-poussoir affleurant {col} Ø 22 mm, 1 F", 8, 0.04, B,
        {"Couleur": col, "Contacts": "1 F", "Perçage": "22 mm", "IP": "IP65"}, [("13-14", C + "pb_no")])
for col in ("rouge", "noir"):
    art(f, f"DEMO-BP-O-{col.upper()}", fam, f"Bouton-poussoir affleurant {col} Ø 22 mm, 1 O", 8, 0.04, B,
        {"Couleur": col, "Contacts": "1 O", "Perçage": "22 mm", "IP": "IP65"}, [("11-12", C + "pb_nc")])
for col, us in (("vert", (24, 230)), ("rouge", (24, 230)), ("blanc", (24,)), ("bleu", (24,)), ("jaune", (24,))):
    for u in us:
        art(f, f"DEMO-BL-{col.upper()}-{u}", fam, f"Bouton-poussoir lumineux {col} Ø 22 mm, 1 F, LED {u} V", 18 if u == 24 else 20, 0.06, (30, 30, 70),
            {"Couleur": col, "Contacts": "1 F", "Tension LED": f"{u} V " + ("AC/DC" if u == 24 else "AC"), "Perçage": "22 mm"}, [("bouton", C + "pb_lit")])
art(f, "DEMO-AU-ROT", fam, "Arrêt d'urgence coup-de-poing Ø 40 mm, déverrouillage par rotation, 1 O", 25, 0.08, (40, 40, 75),
    {"Contacts": "1 O à ouverture positive", "Déverrouillage": "rotation", "Perçage": "22 mm"}, [("11-12", C + "estop")])
art(f, "DEMO-AU-CLE", fam, "Arrêt d'urgence coup-de-poing Ø 40 mm, déverrouillage à clé, 1 O", 40, 0.1, (40, 40, 85),
    {"Contacts": "1 O à ouverture positive", "Déverrouillage": "clé", "Perçage": "22 mm"}, [("11-12", C + "estop")])
for code, lab, key, pr in (("2F", "2 positions fixes", "sel2_hold", 12), ("2R", "2 positions à rappel", "sel2_return", 13),
                           ("3F", "3 positions fixes", "sel3_hold", 15), ("3R", "3 positions à rappel au centre", "sel3_return", 16)):
    art(f, f"DEMO-SE-{code}", fam, f"Sélecteur à manette noire Ø 22 mm, {lab}", pr, 0.05, (30, 30, 65),
        {"Positions": lab, "Perçage": "22 mm", "IP": "IP65"}, [("selecteur", C + key)])
art(f, "DEMO-SE-CLE", fam, "Sélecteur à clé Ø 22 mm, 2 positions fixes, retrait de clé à gauche", 28, 0.08, (30, 30, 75),
    {"Positions": "2 positions fixes", "Perçage": "22 mm"}, [("selecteur", C + "key_switch")])
for u, cols in ((24, ("rouge", "vert", "jaune", "bleu", "blanc")), (230, ("rouge", "vert", "blanc"))):
    for col in cols:
        art(f, f"DEMO-VY-{col.upper()}-{u}", fam, f"Voyant LED {col} Ø 22 mm, {u} V", 7 if u == 24 else 8, 0.03, (30, 30, 50),
            {"Couleur": col, "Tension": f"{u} V " + ("AC/DC" if u == 24 else "AC"), "Perçage": "22 mm", "IP": "IP65"}, [("X1-X2", C + "led")])
for col in ("rouge", "orange", "verte"):
    art(f, f"DEMO-BZ-{col.upper()}-24", fam, f"Balise lumineuse fixe {col} Ø 70 mm, 24 V AC/DC", 35, 0.2, (70, 110, 70),
        {"Couleur": col, "Tension": "24 V AC/DC", "IP": "IP65"}, [("balise", C + "beacon")])
art(f, "DEMO-FLASH-24", fam, "Feu à éclats orange Ø 70 mm, 24 V DC", 45, 0.2, (70, 110, 70), {"Tension": "24 V DC", "Fréquence": "1 Hz"}, [("feu", C + "lamp_flash")])
for u in (24, 230):
    art(f, f"DEMO-BUZ-{u}", fam, f"Ronfleur Ø 22 mm, {u} V, 80 dB", 15, 0.05, (30, 30, 55), {"Tension": f"{u} V", "Niveau sonore": "80 dB à 10 cm"}, [("ronfleur", C + "buzzer")])
art(f, "DEMO-SIR-24", fam, "Sirène électronique 24 V DC, 105 dB", 60, 0.4, (90, 90, 110), {"Tension": "24 V DC", "Niveau sonore": "105 dB à 1 m"}, [("sirene", C + "siren")])
art(f, "DEMO-AVT-230", fam, "Avertisseur sonore 230 V AC, 95 dB", 50, 0.5, (100, 100, 80), {"Tension": "230 V AC", "Niveau sonore": "95 dB à 1 m"}, [("avertisseur", C + "horn")])
art(f, "DEMO-PED-1F", fam, "Pédale de commande métallique, 1 F + 1 O", 70, 1.2, (160, 60, 280), {"Contacts": "1 F + 1 O", "IP": "IP65"}, [("pedale", C + "foot_pedal")])

# --- Bornes
f, fam = "bornes", "Bornes"
SEC = [(2.5, 5, 24), (4, 6, 32), (6, 8, 41), (10, 10, 57), (16, 12, 76), (35, 16, 125)]
for s, w, i in SEC:
    for code, col, key in (("G", "grise", "single"), ("B", "bleue (neutre)", "neutral")):
        art(f, f"DEMO-BN-{s}-{code}", fam, f"Borne de passage à vis {fr(s)} mm² {col}", round(1 + s * 0.2), round(0.006 + s * 0.002, 3), (w, 45, 45),
            {"Section nominale": f"{fr(s)} mm²", "In": f"{i} A", "Ue": "800 V", "Raccordement": "vis", "Pas": f"{w} mm"}, [("borne", T + key)])
    art(f, f"DEMO-BN-{s}-PE", fam, f"Borne de terre à vis {fr(s)} mm² vert-jaune, liaison au rail", round(3 + s * 0.3), round(0.012 + s * 0.003, 3), (w, 45, 45),
        {"Section nominale": f"{fr(s)} mm²", "Raccordement": "vis", "Pas": f"{w} mm"}, [("borne", T + "pe")])
for s, w, i in ((1.5, 4, 17), (2.5, 5, 24), (4, 6, 32)):
    art(f, f"DEMO-BR-{s}-G", fam, f"Borne de passage à ressort {fr(s)} mm² grise", round(1 + s * 0.3), 0.007, (w, 50, 35),
        {"Section nominale": f"{fr(s)} mm²", "In": f"{i} A", "Ue": "800 V", "Raccordement": "ressort", "Pas": f"{w} mm"}, [("borne", T + "single")])
for s in (2.5, 4):
    art(f, f"DEMO-BN2-{s}", fam, f"Borne à deux étages à vis {fr(s)} mm² grise", 3, 0.015, (5 if s == 2.5 else 6, 70, 60),
        {"Section nominale": f"{fr(s)} mm²", "Étages": "2", "Raccordement": "vis"}, [("borne", T + "double_level")])
    art(f, f"DEMO-BS-{s}", fam, f"Borne sectionnable à couteau {fr(s)} mm² grise", 4, 0.012, (5 if s == 2.5 else 6, 55, 50),
        {"Section nominale": f"{fr(s)} mm²", "In": "16 A", "Raccordement": "vis"}, [("borne", T + "disconnect")])
art(f, "DEMO-BN3-2.5", fam, "Borne à trois étages à vis 2,5 mm² grise", 5, 0.02, (5, 90, 65),
    {"Section nominale": "2,5 mm²", "Étages": "3", "Raccordement": "vis"}, [("borne", T + "triple_level")])
art(f, "DEMO-BF-4", fam, "Borne porte-fusible 5 × 20 mm, 4 mm², avec cartouche 2 A", 6, 0.02, (8, 60, 60),
    {"Section nominale": "4 mm²", "Fusible": "5 × 20 mm", "In max.": "6,3 A"}, [("borne", T + "fuse")], acc=[("DEMO-AX-FUS-5X20-2A", 1)])
art(f, "DEMO-BD-2.5", fam, "Borne à diode 2,5 mm², 1 A 1000 V", 5, 0.012, (5, 55, 50),
    {"Section nominale": "2,5 mm²", "Diode": "1 A / 1000 V"}, [("borne", T + "diode")])

# --- Câbles (au mètre)
f, fam = "cables", "Câbles"
CU = {1.5: 20, 2.5: 26, 4: 34, 6: 44, 10: 61, 16: 82}
for s in CU:
    for col in ("noir", "bleu", "vert-jaune"):
        art(f, f"DEMO-FL-{s}-{col.upper()}", fam, f"Fil souple de câblage {fr(s)} mm² {col}, 450/750 V, au mètre",
            round(0.2 * s, 2), round(0.012 * s, 3), None,
            {"Section": f"{fr(s)} mm²", "Conducteurs": "1", "Couleur": col, "Tension assignée": "450/750 V", "Âme": "cuivre souple classe 5", "Intensité indicative": f"{CU[s]} A"}, unit="Meter")
def cable(n, s, shield=False):
    pe = "G" if n >= 3 else "X"
    art(f, f"DEMO-CB-{n}{pe}{s}" + ("-BL" if shield else ""), fam,
        f"Câble souple {'blindé ' if shield else ''}{n}{pe}{fr(s)} mm², 300/500 V, au mètre",
        round(n * s * 0.25 * (1.6 if shield else 1) + 0.5, 1), round(n * s * 0.014 * (1.3 if shield else 1) + 0.03, 3), None,
        {"Section": f"{fr(s)} mm²", "Conducteurs": str(n), "Conducteur de protection": "oui" if n >= 3 else "non",
         "Blindage": "tresse cuivre étamé" if shield else "sans", "Tension assignée": "300/500 V",
         "Diamètre extérieur": f"{fr(round(4 + (n * s) ** 0.5 * 2.2 + (1.5 if shield else 0), 1))} mm"}, unit="Meter")
for n in (2, 3, 4, 5, 7, 12): cable(n, 1.5)
for n in (3, 4, 5, 7): cable(n, 2.5)
for s in (4, 6, 10, 16): cable(4, s); cable(5, s)
for n, s in ((3, 1.5), (4, 1.5), (4, 2.5), (4, 4)): cable(n, s, True)

# --- Alimentations
f, fam = "alimentations", "Alimentations"
for a_, w in ((1.3, 22.5), (2.5, 32), (5, 40), (10, 60), (20, 85)):
    art(f, f"DEMO-AL-24-{a_}", fam, f"Alimentation à découpage monophasée 24 V DC {fr(a_)} A", round(30 + a_ * 8), round(0.15 + a_ * 0.06, 2), (w, 125, 115),
        {"Entrée": "100-240 V AC", "Sortie": "24 V DC", "Courant de sortie": f"{fr(a_)} A", "Puissance": f"{round(a_ * 24)} W", "Montage": "rail 35 mm"})
for a_, w in ((10, 60), (20, 70), (40, 110)):
    art(f, f"DEMO-AL3-24-{a_}", fam, f"Alimentation à découpage triphasée 24 V DC {a_} A", round(80 + a_ * 9), round(0.5 + a_ * 0.05, 2), (w, 130, 130),
        {"Entrée": "3 × 400-500 V AC", "Sortie": "24 V DC", "Courant de sortie": f"{a_} A", "Puissance": f"{a_ * 24} W", "Montage": "rail 35 mm"})
for a_ in (2, 5, 10):
    art(f, f"DEMO-AL-12-{a_}", fam, f"Alimentation à découpage monophasée 12 V DC {a_} A", 25 + a_ * 6, round(0.15 + a_ * 0.05, 2), (22.5 + a_ * 3, 125, 115),
        {"Entrée": "100-240 V AC", "Sortie": "12 V DC", "Courant de sortie": f"{a_} A", "Puissance": f"{a_ * 12} W", "Montage": "rail 35 mm"})
art(f, "DEMO-AL-RED-20", fam, "Module de redondance pour alimentations 24 V DC, 2 × 10 A", 60, 0.2, (32, 125, 115), {"Entrées": "2 × 10 A", "Sortie": "20 A"})
art(f, "DEMO-AL-TAMP-20", fam, "Module tampon 24 V DC 20 A, maintien 200 ms", 120, 0.6, (60, 125, 115), {"Courant": "20 A", "Maintien": "200 ms à 20 A"})
for va in (63, 100, 160, 250, 400, 630):
    art(f, f"DEMO-TR-{va}", fam, f"Transformateur de commande monophasé 230-400 V / 24 V AC, {va} VA", round(30 + va * 0.15), round(1 + va * 0.012, 1),
        (75 + va // 10, 90 + va // 12, 80 + va // 10), {"Primaire": "230-400 V AC", "Secondaire": "24 V AC", "Puissance": f"{va} VA"},
        [("transformateur", "iec.mach.transformer_1ph")])
art(f, "DEMO-AL0-24-5", fam, "Alimentation monophasée 24 V DC 5 A (ancienne série)", 80, 0.8, (65, 125, 120),
    {"Entrée": "230 V AC", "Sortie": "24 V DC", "Courant de sortie": "5 A"}, obsolete=True, repl="DEMO-AL-24-5")

# --- Variateurs, automates, capteurs
f = "variateurs-automates-capteurs"
for kw, a_ in ((0.37, 1.5), (0.75, 2.3), (1.5, 4.1), (2.2, 5.5), (4, 9.5), (5.5, 13), (7.5, 17), (11, 25), (15, 32)):
    art(f, f"DEMO-VF-T400-{kw}", "Variateurs", f"Variateur de fréquence triphasé 400 V, {fr(kw)} kW, {fr(a_)} A", int(round(200 + kw * 80, -1)), round(1 + kw * 0.4, 1),
        (75 if kw <= 2.2 else 140 if kw <= 7.5 else 180, 150 if kw <= 2.2 else 230 if kw <= 7.5 else 330, 150 if kw <= 2.2 else 190),
        {"Alimentation": "3 × 380-480 V AC", "Puissance moteur": f"{fr(kw)} kW", "Courant de sortie": f"{fr(a_)} A", "Fréquence de sortie": "0-400 Hz", "IP": "IP20"})
for kw, a_ in ((0.37, 2.4), (0.75, 4.2), (1.5, 7.5), (2.2, 10)):
    art(f, f"DEMO-VF-M230-{kw}", "Variateurs", f"Variateur de fréquence monophasé 230 V, {fr(kw)} kW, {fr(a_)} A", int(round(150 + kw * 90, -1)), round(0.8 + kw * 0.4, 1), (75, 150, 150),
        {"Alimentation": "1 × 200-240 V AC", "Puissance moteur": f"{fr(kw)} kW", "Courant de sortie": f"{fr(a_)} A", "Fréquence de sortie": "0-400 Hz", "IP": "IP20"})
PLC = [("CPU-C14", "Automate compact 8 entrées / 6 sorties relais, Ethernet", 250, (90, 100, 75), "plc_cpu"),
       ("CPU-C24", "Automate compact 14 entrées / 10 sorties relais, Ethernet", 380, (110, 100, 75), "plc_cpu"),
       ("PSU-24-2", "Alimentation d'automate 24 V DC 2 A", 90, (45, 100, 75), "plc_psu"),
       ("DI8", "Module 8 entrées TOR 24 V DC", 90, (25, 100, 75), "plc_di8"),
       ("DI16", "Module 16 entrées TOR 24 V DC", 150, (25, 100, 75), "plc_di16"),
       ("DO8R", "Module 8 sorties relais 2 A", 110, (25, 100, 75), "plc_do8_relay"),
       ("DO16R", "Module 16 sorties relais 2 A", 190, (45, 100, 75), "plc_do16_relay"),
       ("DO8T", "Module 8 sorties transistor 24 V DC 0,5 A", 100, (25, 100, 75), "plc_do8_transistor"),
       ("DO16T", "Module 16 sorties transistor 24 V DC 0,5 A", 170, (25, 100, 75), "plc_do16_transistor"),
       ("AI4", "Module 4 entrées analogiques 0-10 V / 4-20 mA", 200, (25, 100, 75), "plc_ai4"),
       ("AO4", "Module 4 sorties analogiques 0-10 V / 4-20 mA", 260, (25, 100, 75), "plc_ao4"),
       ("COM-ETH", "Module de communication Ethernet", 180, (25, 100, 75), "plc_comm_ethernet"),
       ("COM-485", "Module de communication RS-485", 120, (25, 100, 75), "plc_comm_rs485"),
       ("IHM-4", "Terminal opérateur tactile 4,3 pouces", 300, (140, 100, 40), "plc_hmi"),
       ("IHM-7", "Terminal opérateur tactile 7 pouces", 500, (200, 145, 45), "plc_hmi"),
       ("SW-5", "Commutateur Ethernet non administré 5 ports", 80, (30, 115, 70), "plc_switch_ethernet")]
for code, des, pr, sz, key in PLC:
    art(f, f"DEMO-AP-{code}", "Automates", des, pr, round(sz[0] * sz[1] * sz[2] / 1.5e6, 2), sz, {"Alimentation": "24 V DC", "Montage": "rail 35 mm" if "IHM" not in code else "encastré"},
        [("module", E + key)])
CF = "Capteurs"
for d, sn in ((8, 2), (12, 4), (18, 8), (30, 15)):
    for t in ("PNP", "NPN") if d in (12, 18) else ("PNP",):
        art(f, f"DEMO-CP-IND-M{d}-{t}", CF, f"Détecteur inductif M{d} noyable, portée {sn} mm, {t} F, 3 fils", 25 + d, round(0.02 + d * 0.004, 3), (d, d, 50 + d),
            {"Portée": f"{sn} mm", "Sortie": f"{t} F", "Alimentation": "10-30 V DC", "Raccordement": "câble 2 m", "IP": "IP67"}, [("capteur", S + f"prox_inductive_3w_{t.lower()}")])
for d, sn in ((18, 8), (30, 15)):
    art(f, f"DEMO-CP-CAP-M{d}-PNP", CF, f"Détecteur capacitif M{d}, portée {sn} mm réglable, PNP F, 3 fils", 50 + d, 0.1, (d, d, 80),
        {"Portée": f"{sn} mm", "Sortie": "PNP F", "Alimentation": "10-30 V DC", "IP": "IP67"}, [("capteur", S + "prox_capacitive_3w_pnp")])
for m in (4, 8):
    art(f, f"DEMO-CP-PH-REF-{m}M", CF, f"Cellule photoélectrique reflex, portée {m} m, PNP, 3 fils", 50 + m * 5, 0.05, (15, 50, 35),
        {"Portée": f"{m} m", "Sortie": "PNP clair/sombre", "Alimentation": "10-30 V DC", "IP": "IP67"}, [("capteur", S + "photo_reflex_3w_pnp")])
art(f, "DEMO-CP-US-M18", CF, "Détecteur à ultrasons M18, portée 50 à 500 mm, PNP, 3 fils", 150, 0.08, (18, 18, 90),
    {"Portée": "50-500 mm", "Sortie": "PNP F", "Alimentation": "10-30 V DC"}, [("capteur", S + "ultrasonic_3w")])
art(f, "DEMO-CP-ILS", CF, "Interrupteur magnétique à lame souple, 1 F, avec aimant", 15, 0.03, (15, 30, 10), {"Contact": "1 F", "Tension max.": "48 V"}, [("capteur", S + "magnetic_ils_no")])
ONE = [("PRES-10", "Pressostat réglable 1 à 10 bar, 1 F", 60, (45, 90, 60), "pressure_switch_no", {"Plage": "1-10 bar", "Raccord": "G 1/4"}),
       ("TEMP-60", "Thermostat d'armoire réglable 0 à 60 °C, 1 F", 20, (35, 60, 45), "thermostat_no", {"Plage": "0-60 °C", "Contact": "1 F 10 A"}),
       ("NIV-F", "Interrupteur de niveau à flotteur, 1 F", 35, (80, 110, 80), "level_switch_no", {"Contact": "1 F", "Câble": "5 m"}),
       ("DEB-1", "Contrôleur de débit à palette, 1 F, G 1", 90, (60, 120, 80), "flow_switch_no", {"Raccord": "G 1", "Contact": "1 F"}),
       ("PT100-50", "Sonde Pt100 classe B, plongeur 50 mm, 3 fils", 30, (6, 6, 50), "pt100", {"Élément": "Pt100 classe B", "Plage": "-50 à 250 °C"}),
       ("PT100-100", "Sonde Pt100 classe B, plongeur 100 mm, 3 fils", 35, (6, 6, 100), "pt100", {"Élément": "Pt100 classe B", "Plage": "-50 à 250 °C"}),
       ("TC-K", "Thermocouple type K chemisé Ø 3 mm, longueur 150 mm", 25, (3, 3, 150), "thermocouple", {"Type": "K", "Plage": "0 à 800 °C"}),
       ("TRP-10", "Transmetteur de pression 0-10 bar, 4-20 mA, 2 fils", 120, (30, 30, 90), "pressure_transmitter_2w", {"Plage": "0-10 bar", "Sortie": "4-20 mA 2 fils"}),
       ("TRP-16", "Transmetteur de pression 0-16 bar, 4-20 mA, 2 fils", 120, (30, 30, 90), "pressure_transmitter_2w", {"Plage": "0-16 bar", "Sortie": "4-20 mA 2 fils"}),
       ("COD-1024", "Codeur incrémental Ø 58 mm, 1024 impulsions/tour, 24 V DC", 180, (58, 58, 60), "encoder_incremental", {"Résolution": "1024 imp/tr", "Sortie": "push-pull A, B, Z"})]
for code, des, pr, sz, key, ch_ in ONE:
    art(f, f"DEMO-CP-{code}", CF, des, pr, 0.15, sz, ch_, [("capteur", S + key)])
for code, lab, key in (("POUS", "à poussoir", "limit_no"), ("GAL", "à galet", "limit_roller"), ("LEV", "à levier à galet", "limit_lever")):
    art(f, f"DEMO-FC-{code}", CF, f"Interrupteur de position {lab}, corps métallique, action brusque", 30, 0.2, (30, 75, 35),
        {"Tête": lab, "IP": "IP66"}, [("contact", C + key)])
art(f, "DEMO-CP0-IND-M12-PNP", CF, "Détecteur inductif M12, portée 2 mm, PNP F, 3 fils (ancienne série)", 40, 0.07, (12, 12, 70),
    {"Portée": "2 mm", "Sortie": "PNP F"}, [("capteur", S + "prox_inductive_3w_pnp")], obsolete=True, repl="DEMO-CP-IND-M12-PNP")

# --- Auxiliaires et accessoires (jamais d'accessoires propres : un seul niveau)
f, fam = "accessoires", "Accessoires"
for code, lab, key, pr in (("11", "1 F + 1 O", "1no_1nc", 8), ("20", "2 F", "2no", 8), ("02", "2 O", "2nc", 8),
                           ("22", "2 F + 2 O", "2no_2nc", 12), ("40", "4 F", "4no", 12), ("31", "3 F + 1 O", "3no_1nc", 12)):
    art(f, f"DEMO-AX-CT-{code}", fam, f"Bloc de contacts auxiliaires frontal {lab} pour contacteur", pr, 0.04, (40, 40, 35),
        {"Contacts": lab, "Ith": "10 A", "Montage": "frontal"}, [("bloc", R + "aux_block_" + key)])
art(f, "DEMO-AX-AP-D24", fam, "Module antiparasite à diode pour bobine 24 V DC", 5, 0.01, (12, 25, 20), {"Tension": "12-24 V DC", "Type": "diode"})
art(f, "DEMO-AX-AP-RC230", fam, "Module antiparasite RC pour bobine 110-240 V AC", 8, 0.015, (12, 25, 20), {"Tension": "110-240 V AC", "Type": "RC"})
art(f, "DEMO-AX-VM", fam, "Verrouillage mécanique pour deux contacteurs 9 à 32 A", 10, 0.03, (10, 60, 40), {"Compatibilité": "contacteurs 9 à 32 A"})
for n, w in ((1, 16), (2, 27), (4, 27)):
    art(f, f"DEMO-AX-SOC-{n}RT", fam, f"Socle à vis pour relais miniature {n} RT, montage sur rail 35 mm", 4 + n, 0.04, (w, 75, 60), {"Contacts": f"{n} RT", "Raccordement": "vis"})
art(f, "DEMO-AX-ETR", fam, "Étrier de maintien pour relais miniature", 1, 0.002, (20, 35, 5))
art(f, "DEMO-AX-DM-11", fam, "Bloc de contacts auxiliaires 1 F + 1 O pour disjoncteur-moteur", 10, 0.03, (9, 45, 70), {"Contacts": "1 F + 1 O", "Montage": "latéral"}, [("bloc", R + "aux_block_1no_1nc")])
art(f, "DEMO-AX-DM-MN230", fam, "Déclencheur à minimum de tension 230 V AC pour disjoncteur-moteur", 30, 0.1, (18, 90, 75), {"Tension": "230 V AC"}, [("declencheur", P + "undervoltage_release")])
art(f, "DEMO-AX-DM-MX230", fam, "Déclencheur à émission de tension 230 V AC pour disjoncteur-moteur", 30, 0.1, (18, 90, 75), {"Tension": "230 V AC"}, [("declencheur", P + "shunt_release")])
art(f, "DEMO-AX-BC-F", fam, "Bloc de contact 1 F pour bouton Ø 22 mm", 3, 0.01, (10, 30, 35), {"Contact": "1 F", "Ith": "10 A"})
art(f, "DEMO-AX-BC-O", fam, "Bloc de contact 1 O pour bouton Ø 22 mm", 3, 0.01, (10, 30, 35), {"Contact": "1 O", "Ith": "10 A"})
art(f, "DEMO-AX-ET-AU", fam, "Étiquette circulaire jaune « ARRÊT D'URGENCE » Ø 60 mm", 2, 0.005, (60, 60, 1), {"Diamètre": "60 mm"})
art(f, "DEMO-AX-FL-1E", fam, "Flasque d'extrémité pour bornes de passage 2,5 à 10 mm²", 1, 0.002, (2, 45, 45), {"Épaisseur": "2 mm"})
art(f, "DEMO-AX-FL-2E", fam, "Flasque d'extrémité pour bornes à deux étages", 1, 0.003, (2, 70, 60), {"Épaisseur": "2 mm"})
art(f, "DEMO-AX-BUT", fam, "Butée d'arrêt à vis pour rail 35 mm", 1, 0.01, (8, 45, 35), {"Largeur": "8 mm"})
for n in (2, 3, 10):
    art(f, f"DEMO-AX-PT-{n}", fam, f"Pont de liaison enfichable {n} pôles pour bornes 2,5 mm²", n, round(0.002 * n, 3), (5 * n, 5, 20), {"Pôles": str(n), "In": "24 A"})
art(f, "DEMO-AX-REP-100", fam, "Bande de repères pour bornes, numérotée 1 à 100, pas 5 mm", 6, 0.01, (500, 10, 2), {"Marquage": "1-100"})
for a_ in (2, 4):
    art(f, f"DEMO-AX-FUS-5X20-{a_}A", fam, f"Cartouche fusible 5 × 20 mm, {a_} A temporisée", 1, 0.001, (5, 5, 20), {"In": f"{a_} A", "Caractéristique": "T", "Un": "250 V"})
art(f, "DEMO-AX-RAIL-35-7", fam, "Rail symétrique 35 × 7,5 mm perforé, acier zingué, au mètre", 4, 0.3, None, {"Profil": "35 × 7,5 mm", "Matière": "acier zingué"}, unit="Meter")
art(f, "DEMO-AX-RAIL-35-15", fam, "Rail symétrique 35 × 15 mm perforé, acier zingué, au mètre", 7, 0.6, None, {"Profil": "35 × 15 mm", "Matière": "acier zingué"}, unit="Meter")
for w, h in ((25, 40), (40, 60), (60, 80)):
    art(f, f"DEMO-AX-GOU-{w}X{h}", fam, f"Goulotte de câblage à lamelles {w} × {h} mm grise, avec couvercle, au mètre", round(2 + w * h / 600), round(0.1 + w * h / 12000, 2), None,
        {"Largeur": f"{w} mm", "Hauteur": f"{h} mm", "Matière": "PVC gris"}, unit="Meter")

os.makedirs(OUT, exist_ok=True)
total = 0
for name, arts in files.items():
    with open(os.path.join(OUT, name + ".json"), "w", encoding="utf-8", newline="\n") as fh:
        fh.write('{\n  "format": "lammecad-articles/1",\n  "currency": "EUR",\n  "articles": [\n')
        fh.write(",\n".join("    " + json.dumps(a, ensure_ascii=False) for a in arts))
        fh.write("\n  ]\n}\n")
    print(name, len(arts)); total += len(arts)
print("total", total)
