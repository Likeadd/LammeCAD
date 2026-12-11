"""Convertit l'export « bdsee » (bibliotheque_electrique.jsonl) en fichiers lammecad-articles/1 (assets/articles-catalogue).

Usage : python -I tools/import_bdsee.py <bibliotheque_electrique.jsonl> <dossier de sortie>

Règles : le type commercial et la désignation priment sur les champs relevés (pôles sans neutre, « courbe » mélangée au type
différentiel…) ; une valeur illisible est absente, jamais devinée ; les textes descriptifs longs des fabricants ne sont pas repris.
"""
import collections
import json
import os
import re
import sys

DOEPKE_FR = {  # préfixe allemand de la désignation -> français ; le type commercial qui suit est conservé tel quel
    "Fehlerstromschutzschalter": "Interrupteur différentiel", "FI-/LS-Kombinationen": "Disjoncteur différentiel", "MCB": "Disjoncteur modulaire",
    "Sicherungslasttrennschalter": "Interrupteur-sectionneur à fusibles", "Lasttrennschalter": "Interrupteur-sectionneur", "Verteiler": "Coffret de distribution mobile",
    "Differenzstrommonitore": "Contrôleur de courant différentiel", "Differenzstromanalysesysteme": "Système d'analyse de courant différentiel", "Messwandler": "Transformateur de mesure",
    "Installationsschütze": "Contacteur modulaire", "Installationsrelais": "Relais modulaire", "Gruppenschalter (Umschalter)": "Commutateur inverseur modulaire",
    "Steuerschalter": "Interrupteur de commande modulaire", "Steuertaster": "Bouton-poussoir modulaire", "Stromstoßschalter (Fernschalter)": "Télérupteur",
    "Stromstoßschalter mit Zentralsteuerung": "Télérupteur à commande centralisée", "Schwimmerschalter": "Interrupteur à flotteur", "Dämmerungsschalter": "Interrupteur crépusculaire",
    "Treppenlichtzeitschalter": "Minuterie d'escalier", "Lastabwurfrelais": "Relais de délestage", "Unterspannungsmessrelais": "Relais de mesure à minimum de tension",
    "Zeitschaltuhren": "Horloge programmable", "Zeitrelais": "Relais temporisé", "Klingeltransformatoren": "Transformateur de sonnerie", "Sensoren": "Capteur",
    "automatisch wiedereinschaltende Einrichtungen": "Dispositif de réenclenchement automatique", "Berührschutzkappen": "Capuchon de protection", "Endkappen": "Embout",
    "Klemmenabdeckungen": "Cache-bornes", "Arbeitsstromauslöser": "Déclencheur à émission de courant", "Unterspannungsauslöser": "Déclencheur à minimum de tension",
    "Hinweisaufkleber": "Étiquette d'avertissement", "Software": "Logiciel", "Dokumentationen": "Documentation", "Einbausteckdosen": "Prise de courant modulaire",
    "Einspeiseklemmen": "Borne d'alimentation", "Einspeiseblöcke": "Bloc d'alimentation de peigne", "Klemmen": "Borne", "Gehäuse": "Boîtier", "Hilfsschalter": "Contact auxiliaire", "Kabel": "Câble",
    "Kondensatorblöcke": "Bloc condensateur", "Leuchtmelder": "Voyant modulaire", "Meldegeräte/Bedienpanel": "Pupitre de signalisation", "Haltefedern": "Ressort de maintien",
    "Tragschienenadapter": "Adaptateur pour rail", "Distanzstücke": "Entretoise", "Schnittstellenadapter": "Adaptateur d'interface", "Schnittstellen": "Interface",
    "Sicherungssteckersätze": "Jeu de fusibles enfichables", "Verdrahtungsmaterial": "Peigne de raccordement", "Wiedereinschaltsperren": "Dispositif de condamnation",
    "Lichtsteuergeräte": "Variateur de lumière", "Relais- und Jalousiesteuergeräte": "Commande de volets roulants", "Lastmonitore": "Contrôleur de charge",
    "Magnetfeldzentrierhülsen": "Manchon de centrage", "Inbetriebnahmekomponenten": "Composant de mise en service", "Schulungsmaterial": "Matériel de formation", "Screenadapter": "Adaptateur d'écran",
    "Druckschalter": "Interrupteur à pression", "Verbindungsstecker": "Fiche de liaison",
}

FIBOX_FR = {"Accessories": "accessoire", "Polyamide Cable Glands": "presse-étoupe polyamide", "Membrane Cable Glands": "presse-étoupe à membrane", "Cable Entries And Boxes": "entrée de câble"}
MATERIALS = {"Aluminum": "Aluminium"}


def num(x):
    return f"{float(x):g}".replace(".", ",")


def first(rx, text, flags=re.I):
    m = re.search(rx, text, flags)
    return m.group(1) if m else None


def wago_family(cat, head, sub):
    h = head.lower()
    if h.startswith(("disjoncteur électronique",)): return "Disjoncteur électronique"
    if "contact de pontage" in h or "ponts intercalables" in h or "pontage de court-circuit" in h or "matrice de répartition" in h: return "Accessoire de borne"
    if re.match(r"(câble|ligne m)", h): return "Câble"
    if "module de protection contre les surtensions" in h or cat == "Parafoudre": return "Parafoudre"
    if cat == "Relais temporisé": return "Relais temporisé"
    if cat == "Relais":
        if re.match(r"(embase|accessoire|éjecteur|plaque|module de filtrage)", h): return "Accessoire de relais"
        if "sécurité" in h or "guidage forcé" in h: return "Relais de sécurité"
        if "optocoupleur" in h or "statique" in h: return "Relais statique et optocoupleur"
        return "Relais"
    if cat == "Alimentation":
        if "dc-dc" in h: return "Convertisseur DC/DC"
        if re.match(r"alimentation", h): return "Alimentation"
        if re.search(r"accum|asc|secours|secourue|redondance|contrôle d", h): return "Alimentation secourue"
        if re.match(r"connecteur", h): return "Connecteur"
        return "Accessoire d'alimentation"
    if cat == "Fusible": return "Fusible" if h.startswith("fiche") else "Accessoire de borne"
    if cat == "Porte-fusible": return "Porte-fusible"
    if cat == "Connecteur":
        return "Répartiteur capteurs/actionneurs" if h.startswith("répartiteur") else "Accessoire de borne"
    if cat in ("Accessoire de borne",): return "Accessoire de borne"
    # « Borne » et « Bornier »
    if h.startswith("connecteur"): return "Connecteur"
    if h.startswith(("adaptateur", "obturateur", "plaque", "support", "séparateur", "tige", "cache", "bande", "carte", "levier", "outil", "décharge")): return "Accessoire de borne"
    if "fusible" in h: return "Borne à fusible"
    if "borne" in h or "bornier" in h or "terminal" in h or "barrette à bornes" in h: return "Borne"
    return "Borne" if re.search(r"borne|serre", sub.lower()) else "Accessoire de borne"


def wago_chars(fam, d):
    c = {}
    if fam in ("Borne", "Borne à fusible", "Porte-fusible", "Connecteur"):
        n = first(r"(\d+) (?:raccords|conducteurs?)\b", d)
        if n: c["Conducteurs"] = n
        n = first(r";\s*(\d+) pôles?\b", d)
        if n: c["Nombre de pôles"] = n
        lv = "3" if "trois étages" in d else "2" if "deux étages" in d else first(r"(\d) étages?\b", d)
        if lv: c["Étages"] = lv
        pas = first(r"Pas (\d+(?:,\d+)?) mm", d)
        if pas: c["Pas"] = pas + " mm"
        if fam == "Borne":
            h = d.split(";")[0].lower()
            t = ("Terre (PE)" if "protection" in h else "Sectionnable" if "sectionnable" in h else "Luminaire" if "luminaire" in h else "Capteur/actionneur" if re.search("capteur|actionneur", h)
                 else "Composant" if "composant" in h else "Équipotentielle" if "équipotentielle" in h else "Répartition" if re.search("répartition|distribution", h)
                 else "Barrette" if "barrette" in h else "Passage" if "passage" in h else None)
            if t: c["Type"] = t
    if fam == "Borne à fusible": c["Type"] = "À fusible"
    if fam in ("Borne", "Borne à fusible", "Connecteur", "Accessoire de borne", "Fusible"):
        col = next((s.strip() for s in reversed(d.split(";")) if s.strip() in COLORS), None)
        if col: c["Couleur"] = col
    if fam in ("Relais", "Relais temporisé", "Relais de sécurité", "Relais statique et optocoupleur"):
        m = re.search(r"Tension nominale d'entrée (AC/DC|DC|AC) (\d+(?:,\d+)?)(?: V)?(?: … (\d+(?:,\d+)?))? V", d)
        if m: c["Tension bobine"] = f"{m[2]}{'…' + m[3] if m[3] else ''} V {m[1]}"
        n = re.search(r";\s*(\d+) ?RT\b", d)
        if n: c["Contacts"] = f"{n[1]} CO"
        else:
            m = re.search(r";\s*(?:(\d+) ?T)?(?: et )?(?:(\d+) ?R)?\s*(?:;|$)", d) if re.search(r";\s*\d+ ?[TR]\b", d) else None
            for m in re.finditer(r";\s*(?:(\d+) ?T)?(?: et )?(?:(\d+) ?R)?\s*(?=;|$)", d):
                if m[1] or m[2]: c["Contacts"] = " + ".join(x for x in (f"{m[1]} NO" if m[1] else "", f"{m[2]} NC" if m[2] else "") if x); break
            n = first(r"(\d+) contacts travail", d)
            if n and "Contacts" not in c: c["Contacts"] = f"{n} NO"
        a = first(r"(?:Limitation courant constant|Courant permanent max\.) (\d+(?:,\d+)?) A", d)
        if a: c["Calibre"] = a + " A"
    if fam in ("Alimentation", "Convertisseur DC/DC", "Alimentation secourue", "Disjoncteur électronique"):
        v = first(r"Tension d'entrée (\d+(?:,\d+)? ?V (?:DC|AC))", d)
        if v: c["Tension d'entrée"] = v
        v = first(r"Tension de sortie (\d+(?:,\d+)? V DC)", d)
        if v: c["Tension de sortie"] = v
        a = first(r"Courant de sortie (\d+(?:,\d+)?) ?A", d)
        if a: c["Courant de sortie"] = a + " A"
        if re.search(r"triphasé", d, re.I): c["Phases"] = "Triphasé"
        elif re.search(r"monophasé", d, re.I): c["Phases"] = "Monophasé"
        g = first(r";\s*(Pro 2|Pro|Classic|Compact|ECO|Eco 2|Base)\s*(?=;)", d, 0)
        if g: c["Gamme"] = g
    if fam == "Disjoncteur électronique":
        n = first(r"(\d+) can(?:aux|al)", d)
        if n: c["Canaux"] = n
        m = re.search(r"réglable (\d+(?:,\d+)?) … (\d+(?:,\d+)?) A", d)
        if m: c["Plage de réglage"] = f"{m[1]}…{m[2]} A"
        else:
            a = first(r";\s*(\d+(?:,\d+)?) ?A\s*(?=;|$)", d)
            if a: c["Calibre"] = a + " A"
    if fam == "Câble":
        ln = first(r"(?:Longueur|;)\s*(\d+(?:,\d+)?) m\b", d)
        if ln: c["Longueur"] = ln + " m"
        n = first(r"(\d+) pôles", d)
        if n: c["Nombre de pôles"] = n
    if fam == "Parafoudre":
        v = first(r"Tension nominale (DC \d+ V)", d)
        if v: c["Ue"] = v
    return c


COLORS = {"gris", "bleu", "gris clair", "blanc", "orange", "vert-jaune", "noir", "rouge", "jaune", "gris foncé", "vert", "brun", "violet", "transparent"}


def contacts(at):
    no, nc, co = (at.get(k, "0") for k in ("Anzahl Schließer", "Anzahl Öffner", "Anzahl Wechsler"))
    out = [f"{int(n)} {u}" for n, u in ((no, "NO"), (nc, "NC"), (co, "CO")) if str(n).isdigit() and int(n) > 0]
    return " + ".join(out)


def poles(p, n):
    s = f"{int(p)}P" + ("+N" if n else "")
    return s if s in ("1P", "1P+N", "2P", "3P", "3P+N", "4P") else None


RCD = {"A", "AC", "B", "B+", "F"}


def doepke(r, d, at):
    sub, cat = r.get("sous_famille") or "", r["categorie_cao"]
    c = {}
    typ = d
    fr = d
    for de in sorted(DOEPKE_FR, key=len, reverse=True):
        if d.startswith(de + " "):
            typ = d[len(de) + 1:]
            fr = DOEPKE_FR[de] + " " + typ
            break
    aux = re.match(r"(Hilfsschalter|Abdeckung|Klemmenabdeckung|Endkappen|Berühr|Haltefedern|Tragschienen|Distanz|Magnetfeld|Wiedereinschaltsperren|Arbeitsstrom|Unterspannungsausl|Kondensator|Verdrahtung|Einspeise|Schnittstell|Screen|Inbetrieb)", d)
    m = re.match(r"(?:FI([BCD])|DRCBO \d ([BCD])) ?(\d+)/0,(\d+)/(\d)(\+?N?)-([A-Z]+\+?)", typ)
    if m:
        fam = "Disjoncteur différentiel"
        c["Courbe"] = m[1] or m[2]
        c["Calibre"] = f"{int(m[3])} A"
        c["Sensibilité"] = f"{int(round(float('0.' + m[4]) * 1000))} mA"
        c["Pôles"] = poles(m[5], "N" in m[6])
        if m[7] in RCD: c["Type"] = m[7]
        elif (r.get("courbe") or "") in ("A", "B+", "F", "AC"): c["Type"] = r["courbe"]
    elif (m := re.match(r"DFS \d (\d{3})-(\d)/0,(\d+)-?(\S*)", typ)):
        fam = "Interrupteur différentiel"
        c["Calibre"] = f"{int(m[1])} A"
        c["Pôles"] = poles(m[2], False)
        c["Sensibilité"] = f"{int(round(float('0.' + m[3]) * 1000))} mA"
        t = m[4] if m[4] in RCD else (r.get("courbe") or "")
        if t in RCD: c["Type"] = t
    elif (m := re.match(r"([BCD])(\d{3})A (\d)-pol(\+N)?", typ)) and sub == "Leitungsschutzschalter":
        fam = "Disjoncteur modulaire"
        c["Courbe"], c["Calibre"], c["Pôles"] = m[1], f"{int(m[2])} A", poles(m[3], bool(m[4]))
        fr = f"Disjoncteur modulaire MCB {m[1]}{m[2]}A"
    elif (m := re.match(r"(?:Coron 2|Tytan II) D0-(\d+)-(\d)\b", typ)):
        fam = "Interrupteur-sectionneur à fusibles"
        c["Calibre"], c["Pôles"] = f"{int(m[1])} A", poles(m[2], False)
    elif (m := re.match(r"DHS (\d)-(\d{3})", typ)):
        fam = "Interrupteur-sectionneur"
        c["Pôles"], c["Calibre"] = poles(m[1], False), f"{int(m[2])} A"
    elif not aux and (m := re.match(r"HS \d-(\d{3})(AC/DC|AC|DC|UC)?/(\d+)-(\d)(\d)", typ)):
        fam = "Contacteur modulaire"
        c["Tension bobine"] = f"{int(m[1])} V {m[2] or ''}".strip()
        c["Calibre"] = f"{int(m[3])} A"
    elif aux: fam = {"Hilfsschalter": "Contact auxiliaire", "Verdrahtung": "Peigne de raccordement", "Einspeise": "Peigne de raccordement"}.get(aux[1], "Accessoire modulaire")
    elif d.startswith("Kabel "): fam = "Câble"
    elif sub == "Sicherungssteckersaetze" or d.startswith("Sicherungssteckersätze"):
        fam = "Fusible"
        a = first(r"D0\d?-(\d+)", typ)
        if a: c["Calibre"] = f"{int(a)} A"
    else:
        by_sub = {"Lasttrennschalter": "Interrupteur-sectionneur", "Installationsrelais": "Relais", "Stromstossschalter fernschalter": "Télérupteur", "Zeitrelais": "Relais temporisé",
                  "Treppenlichtzeitschalter": "Relais temporisé", "Lastabwurfrelais": "Relais de mesure et de contrôle", "Unterspannungsmessrelais": "Relais de mesure et de contrôle",
                  "E guard": "Contrôleur différentiel", "Differenzstrommonitore": "Contrôleur différentiel", "Differenzstromanalysesysteme": "Contrôleur différentiel",
                  "Modulare fehlerstromschutzgeraete": "Contrôleur différentiel", "Klingeltransformatoren": "Transformateur", "Einbausteckdosen": "Prise de courant",
                  "Zeitschaltuhren": "Horloge et crépusculaire", "Daemmerungsschalter": "Horloge et crépusculaire", "Physikalische steuergeraete": "Horloge et crépusculaire",
                  "Automatisch wiedereinschaltende einrichtungen": "Accessoire modulaire", "Schwimmerschalter": "Capteur", "Sensoren": "Capteur", "Leuchtmelder": "Voyant",
                  "Steuerschalter": "Commutateur modulaire", "Gruppenschalter umschalter": "Commutateur modulaire", "Abdeckungen und kappen": "Accessoire modulaire",
                  "Montagehilfsmittel": "Accessoire modulaire", "Gebaeudesystemtechnik": "Domotique", "Lichtsteuergeraete": "Domotique", "Rollo und jalousiesteuergeraete": "Domotique",
                  "Mobile vollgummiverteiler": "Coffret", "Software und dokumentationen": "Logiciel et documentation"}
        fam = by_sub.get(sub)
        if d.startswith("Leuchtmelder"): fam = "Voyant"
        elif d.startswith("Meldegeräte"): fam = "Domotique"
        elif d.startswith("Stromstoß") or re.match(r"SIR \d", d): fam = "Télérupteur"
        elif d.startswith("Zeitschaltuhren"): fam = "Horloge et crépusculaire"
        elif re.match(r"RSS ", d): fam = "Commutateur modulaire"
        elif re.match(r"(Software|Schulung|.*-CD$)", d): fam = "Logiciel et documentation"
        elif d.startswith("SIZ"): fam = "Relais temporisé"
        fam = fam or "Accessoire modulaire"
    k = contacts(at)
    if k and fam in ("Contacteur modulaire", "Relais", "Télérupteur", "Contact auxiliaire", "Relais temporisé", "Commutateur modulaire", "Relais de mesure et de contrôle"): c["Contacts"] = k
    sv = at.get("Steuerspannung") or at.get("Bemessungssteuerspannung") or ""
    if fam in ("Relais", "Télérupteur") and "Tension bobine" not in c:
        v = re.match(r"^\D*(\d+(?:,\d+)?) ?V(?: (AC|DC|AC/DC))?\b", sv)
        m = re.match(r"(?:RI|RSZ?|DS) (\d{3})-\d{3}( DC)?$", typ)
        if m: c["Tension bobine"] = f"{int(m[1])} V" + (m[2] or (" " + v[2] if v and v[2] else ""))
        elif v: c["Tension bobine"] = f"{v[1]} V" + (" " + v[2] if v[2] else "")
    if fam == "Interrupteur-sectionneur" and "Calibre" not in c and (m := re.match(r"RH (\d{3})-(\d)(\d)(\d)", typ)):
        c["Calibre"] = f"{int(m[1])} A"
        if m[3] == m[4] == "0": c["Pôles"] = poles(m[2], False)
    if fam in ("Disjoncteur différentiel", "Interrupteur différentiel", "Disjoncteur modulaire") and r.get("pouvoir_coupure_ka"): c["Pouvoir de coupure"] = num(r["pouvoir_coupure_ka"]) + " kA"
    if fam in ("Contacteur modulaire", "Relais", "Télérupteur") and "Calibre" not in c and r.get("courant_nominale_a"): c["Calibre"] = num(r["courant_nominale_a"]) + " A"
    c = {k: v for k, v in c.items() if v}
    if fam in ("Disjoncteur différentiel", "Interrupteur différentiel", "Disjoncteur modulaire", "Interrupteur-sectionneur", "Interrupteur-sectionneur à fusibles", "Contacteur modulaire", "Relais", "Télérupteur"):
        tail = [f"courbe {v}" if k == "Courbe" else f"type {v}" if k == "Type" else f"bobine {v}" if k == "Tension bobine" else v
                for k, v in ((k, c.get(k)) for k in ("Pôles", "Calibre", "Courbe", "Sensibilité", "Type", "Tension bobine", "Contacts")) if v]
        if tail: fr += " - " + " - ".join(tail)
    fr = fr.replace(" mit ", " avec ").replace(" ohne ", " sans ")
    return fam, fr, c


def fibox(r, d, at):
    sub = r.get("sous_famille") or ""
    cat = r["categorie_cao"]
    acc = "accessor" in sub.lower() or "cable" in sub.lower() or (r.get("famille") or "") == "Cable Management" or cat.startswith("Accessoire")         or (r.get("famille") or "") in ("Ventilation Devices", "Windows Hmi Protection") or d.lower().endswith(" cover")
    if not acc and not (r.get("largeur_mm") and r.get("hauteur_mm") and r.get("profondeur_mm")): acc = not r.get("indice_ip")
    fam = "Accessoire de coffret" if acc else cat if cat in ("Coffret", "Armoire") else "Accessoire de coffret"
    series = " ".join(x for x in [r.get("famille") or ""] if x)
    if acc:
        word = FIBOX_FR.get(next((k for k in FIBOX_FR if sub.endswith(k)), ""), "accessoire")
        fr = f"{word[0].upper()}{word[1:]} {series} {d}".replace("  ", " ")
    else: fr = f"{cat} {series} {d}".replace("  ", " ")
    c = {}
    mat = at.get("Matériau")
    if mat: c["Matériau"] = MATERIALS.get(mat, mat)
    if series: c["Gamme"] = series
    ips = re.findall(r"IP\d\d", at.get("Ingress protection (EN 60529)", "")) or re.findall(r"IP\d\d", r.get("indice_ip") or "")
    if ips: c["IP"] = max(ips)
    ik = re.search(r"IK\d\d", " ".join(f"{k} {v}" for k, v in at.items() if "62262" in k))
    if ik: c["IK"] = ik[0]
    lid = at.get("Couleur du couvercle")
    if lid and not acc: c["Couvercle"] = "Transparent" if "transparent" in lid.lower() else "Fumé" if "fum" in lid.lower() else "Opaque"
    if not acc and r.get("largeur_mm") and r.get("hauteur_mm") and r.get("profondeur_mm"):
        for k, f in (("Largeur", "largeur_mm"), ("Hauteur", "hauteur_mm"), ("Profondeur", "profondeur_mm")): c[k] = num(r[f]) + " mm"
    return fam, fr, c


def convert(r):
    d = " ".join((r.get("designation") or "").split())
    at = json.loads(r["attributs_json"]) if r.get("attributs_json") else {}
    at = {" ".join(k.split()): " ".join(str(v).split()) for k, v in at.items()}
    brand = r["brand"]
    if brand == "WAGO":
        fam = wago_family(r["categorie_cao"], d.split(";")[0].strip(), r.get("sous_famille") or "")
        fr, c = d, wago_chars(fam, d)
    elif brand == "Doepke": fam, fr, c = doepke(r, d, at)
    else: fam, fr, c = fibox(r, d, at)
    if r.get("section_max_mm2") and fam in ("Borne", "Borne à fusible", "Porte-fusible", "Connecteur"):
        c["Section max"] = num(r["section_max_mm2"]) + " mm²"
        if r.get("section_min_mm2"): c["Section min"] = num(r["section_min_mm2"]) + " mm²"
    elif fam in ("Borne", "Borne à fusible", "Porte-fusible", "Connecteur"):
        s = re.findall(r"(\d+(?:,\d+)?) mm²", d)
        if s: c["Section nominale"] = num(float(s[-1].replace(",", "."))) + " mm²"
    if r.get("mode_raccordement") and fam in ("Borne", "Borne à fusible", "Connecteur"): c["Raccordement"] = r["mode_raccordement"]
    if brand == "Doepke" and r.get("indice_ip"): c["IP"] = r["indice_ip"]
    if r.get("ean"): c["EAN"] = r["ean"]
    c["Source"] = f"relevé web {r.get('date_releve') or ''}".strip()
    c["Statut"] = "À VALIDER"
    a = {"reference": re.sub(r"[​-‏﻿]", "", r["ref"]).strip(), "manufacturer": {"WAGO": "WAGO", "Doepke": "DOEPKE", "Fibox": "FIBOX"}[brand], "family": fam, "designation": fr[:500]}
    if r.get("poids_g"): a["weight"] = round(r["poids_g"] / 1000, 4)
    if r.get("largeur_mm") and r.get("hauteur_mm") and r.get("profondeur_mm"):
        a["size"] = {"width": r["largeur_mm"], "height": r["hauteur_mm"], "depth": r["profondeur_mm"]}
    if (r.get("url_fiche") or "").startswith("http"): a["datasheetUrl"] = re.sub(r"[\s​-‏﻿]|%E2%80%8B", "", r["url_fiche"])
    a["characteristics"] = c
    return a


def main(src, out):
    rows = [json.loads(line) for line in open(src, encoding="utf-8")]
    files = collections.defaultdict(list)
    skipped = []
    for r in rows:
        if not (r.get("designation") or "").strip(): skipped.append(r["ref"]); continue
        files[r["brand"].lower()].append(convert(r))
    for name, arts in files.items():
        arts.sort(key=lambda a: a["reference"])
        with open(os.path.join(out, name + ".json"), "w", encoding="utf-8", newline="\n") as f:
            f.write('{"format":"lammecad-articles/1","currency":"","articles":[\n')
            f.write(",\n".join(json.dumps(a, ensure_ascii=False, separators=(",", ":")) for a in arts))
            f.write("\n]}\n")
    print({k: len(v) for k, v in files.items()}, "sans désignation, ignorés :", skipped)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
