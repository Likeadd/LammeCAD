# Guide de création des symboles LammeCAD

Symboles **originaux**, dessinés d'après les normes publiques (IEC 60617 / NF EN 60617, ANSI/NEMA, JIC/NFPA 79, NF C 15-100 pour l'unifilaire). Ne reprendre aucun fichier ni dessin d'une bibliothèque commerciale.

## Fichier
`{ "format": "lammecad-symbols/1", "symbols": [ ... ] }` — un fichier JSON par catégorie dans `assets/symbols/<norme>/`. Référence de style : `assets/symbols/iec/_reference.json` (12 symboles validés) ; l'imiter.

## Un symbole
| Champ | Règle |
|---|---|
| `key` | `norme.famille.nom`, minuscules/chiffres/`_`, ex. `iec.contact.no`, `ansi.motor.3ph`. **Unique** dans tout le projet. |
| `name` | Nom français clair. |
| `standard` | `iec` · `ansi` · `jic` · `iso` (schémas fluides ISO 1219) ; NF C 15-100 → `iec`. |
| `category` | Libellé français de catégorie (ex. « Contacts »). |
| `functionLetter` | Lettre de repérage : K relais/contacteurs, Q appareils de coupure/protection de puissance, F fusibles/relais thermiques, S commande, M moteurs, T transformateurs, X bornes, A automates/modules, B capteurs, H signalisation, Y actionneurs/électrovannes, R résistances, C condensateurs, G sources/alimentations, V semi-conducteurs, W câbles, E éclairage, P compteurs/mesure. Vide si sans objet. |
| `role` | Voir ci-dessous. |
| `keywords` | 2 à 5 mots-clés (fr, éventuellement en). |
| `primitives` | Dessin (voir ci-dessous). |
| `connectionPoints` | Broches (voir ci-dessous). |
| `source` | Facultatif, informatif (ignoré à la lecture) : référence publique consultée, ex. « IEC 60617 (base de données publique) ». Obligatoire pour les symboles ajoutés en L5-a. |
| `internalLinks` | Facultatif : broches **électriquement équivalentes** (borne traversante, pont) : `[{ "pins": ["1","2"] }]`. |

### Rôles (`role`)
`generic` · `coil` · `contactNo` · `contactNc` · `contactCo` · `powerContact` · `terminal` · `connector` · `cable` · `plcInput` · `plcOutput` · `plcModule` · `earth` · `offPageIn` · `offPageOut` · `jumper` · `source` · `load` · `sensor` · `protection` · `indicator` · `motor` · `transformer`.
Contraintes vérifiées : `coil` = exactement 2 broches ; `contactNo`/`contactNc` = exactement 2 ; `contactCo` = exactement 3. Un bouton/interrupteur NO ou NF utilise `contactNo`/`contactNc`. Un contact auxiliaire retardé reste `contactNo`/`contactNc`.

### Système de coordonnées
Millimètres, origine = point de référence du symbole (centre), **Y vers le bas**, angle 0° = +X, angles positifs = sens horaire à l'écran.
- Dipôle vertical standard : broches en `[0,-10]` et `[0,10]`.
- Dispositifs tripolaires : colonnes à `x = -10, 0, 10`, broches hautes `y = -10`, basses `y = 10`.
- **Toute broche doit être sur la grille de 2,5 mm** (les primitives n'y sont pas obligées).
- Taille maximale : 60 × 60 mm (120 mm pour `plcModule`). Épaisseur de trait par défaut : on ne renseigne `w` que pour un trait volontairement épais (ex. 0,7 pour un jeu de barres).

### Primitives
| `kind` | Champs |
|---|---|
| `line` | `pts`: 2 points |
| `polyline` | `pts`: ≥ 2 points (polygone fermé : répéter le 1er point) |
| `rect` | `pts`: 2 coins opposés ; `filled` facultatif |
| `circle` | `pts`: [centre] ; `r` > 0 ; `filled` facultatif |
| `arc` | `pts`: [centre] ; `r` > 0 ; `start` et `sweep` en degrés (sweep ≠ 0) |
| `text` | `pts`: [point bas-gauche] ; `text` ; `h` hauteur en mm (2 à 4,5) |

Un point s'écrit `[x, y]`.

### Broches (`connectionPoints`)
`{ "id": "13", "position": [0,-10], "type": "control", "label": "13" }` — `type` : `power` (puissance), `control` (commande), `signal` (E/S, capteurs), `earth`, `bus`, `any`. `id` unique dans le symbole ; `label` = repère normalisé affiché (A1/A2 bobines, 13-14 contact NO, 21-22 contact NF, 11-12 NF, 1-2/3-4/5-6 pôles, 95-96/97-98 thermique, U/V/W moteur, L1/L2/L3, N, PE, X1/X2 voyants, + et − pour le continu…). Les fils se connectent **exactement** au point de la broche : le trait du symbole doit y aboutir.

### Qualité attendue
Dessin reconnaissable d'un électricien, proportions sobres, pas de décor. Chaque variante (NO/NF, 1P/2P/3P/4P) est un symbole distinct. Pas de doublon fonctionnel dans une même norme. Un symbole inconnu ou incertain : ne pas l'inventer, le lister dans le compte rendu.

### Conventions de dessin IEC (P19/a)
Appliquées aux appareils de coupure et à la commande ; formes recréées par LammeCAD, conformité graphique **À VALIDER par un électricien/BE avant usage réel**.
- Pôle : conducteur fixe de la broche haute à `y = -5`, pivot en `(x, 5)`, lame inclinée vers la gauche ; liaison mécanique entre pôles et vers un actionneur = trait mixte formé de segments `line` (1,5 mm, intervalle 1 mm), les primitives n'ayant pas de style de trait.
- Qualificatifs au contact fixe `(x, -5)` : croix = disjoncteur ; barre perpendiculaire = sectionneur ; petit cercle = interrupteur (coupure en charge) ; barre + cercle = interrupteur-sectionneur ; demi-cercle = contacteur ; rectangle porté par la lame + barre = sectionneur-fusible ; fusible = rectangle traversé par le conducteur ; disjoncteur moteur = croix + déclencheurs thermique (créneau) et magnétique (`I>`) à gauche.
- Commande : poussoir = crochet ouvert vers le contact ; coup de poing = dôme (arc de 180°) ; bobine temporisée = case latérale à croix (retard à l'appel) ou pleine (retard à la chute) ; contact temporisé = « parachute » relié à la lame par deux traits, ouverture tournée vers le sens du mouvement retardé.
- Textes posés par le rendu (`DrawPlacement`, écran et papier) : repère 3,5 mm à gauche, centré sur le symbole ; numéros de bornes 2,5 mm à droite du conducteur ; tableau des contacts sous les bobines (borne, pictogramme NO/NF, borne, `/folio.colonne`).
- Les broches (id, position, libellé) d'un symbole existant ne changent jamais : les projets `.vcad` restent raccordés (test `SymbolFolioRenderTests.Retouched_symbols_keep_their_keys_pin_ids_and_pin_positions`).

## Familles et sources
Référence publique consultée par famille. Forme recréée par LammeCAD ; conformité graphique **À VALIDER par un électricien/BE avant usage réel**. Aucun numéro normatif n'est cité sans vérification.

| Norme | Familles (fichiers) | Source |
|---|---|---|
| `iec` | `meas_a` (mesure), `safe_a` (sécurité machine), `conn_a` (conducteurs et liaisons) | IEC 60617 (base de données publique) |
| `ansi` | `meas_a` (mesure), `sens_a` (capteurs et contacts de procédé), `term_a` (bornes et connecteurs), `elec_a` (électronique et composants) | IEEE 315 / ANSI Y32.2, NEMA ICS 19 |

Catégories ajoutées par L5-a : « Mesure », « Sécurité machine », « Conducteurs et liaisons » (`iec`) ; « Mesure », « Capteurs et contacts de procédé », « Bornes et connecteurs », « Électronique et composants » (`ansi`).

Doublons écartés (une fonction déjà couverte n'est pas recréée) : `ansi.sens` NF thermostat (`ansi.ctl.thermostat`), NO flotteur (`ansi.ctl.float_switch`), NO pressostat (`ansi.ctl.pressostat`), fins de course NO/NF (`ansi.ctl.limit_no`, `limit_nc`).

## Validation
```
tools\SymbolCheck\bin\SymbolCheck.exe assets\symbols\<norme>\<fichier>.json
```
Code de sortie 0 = valide. Ne rendre la main qu'à 0 erreur. Contrôle visuel facultatif : `python tools\symsheet.py <fichier.json> <sortie.png>`.
