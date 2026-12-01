# Revue phase 4 — repérage, numérotation des fils, renvois croisés [CRITIQUE]

Relecteur indépendant (n'a écrit aucun fichier du module). Date : 2026-11-12.
Périmètre : `src/LammeCAD.Domain/Tagging/**`, `src/LammeCAD.Domain/CrossRef/**`, `tests/LammeCAD.Domain.Tests/Tagging/**`, `tests/LammeCAD.Domain.Tests/CrossRef/**`, confrontés à ADR-0002, ADR-0004, ADR-0005 et `docs/specs/phase-4.md`.
Tests : `dotnet test tests/LammeCAD.Domain.Tests --filter Tagging|CrossRef` → 60/60 verts.
Sondes jetables : `artifacts/review-p4/probe/` (console liée à une copie de `LammeCAD.Domain.dll`) ; `dotnet run` sans argument rejoue tout.

Bilan : **1 bloquant, 2 majeurs, 10 mineurs.**

---

## Bloquant

### B1 — La grille de repérage du Domain ne correspond pas au cadre imprimé : les renvois « /3.5 » désignent la mauvaise colonne/rangée
- `src/LammeCAD.Domain/Tagging/Devices.cs:26-37` (`FolioGrid.Locate` / `Cell`) : colonne = ⌊x / (Width/Columns)⌋ + 1 sur **toute** la largeur de la feuille.
- `src/LammeCAD.Rendering/SceneRenderer.cs:159-177` (`DrawFrame`) : les colonnes 1…N et rangées A… sont dessinées **dans le cadre intérieur** (marge 15 mm) : largeur de colonne (Width − 30)/Columns, origine x = 15.
- Scénario (sonde P1, folio A3 par défaut 420×297, 20×8) : symbole en (25, 40) → `FolioGrid` donne colonne 2 / rangée B, le cadre dessiné le place en colonne 1 / rangée A. Sur un balayage de x de 15 à 405 mm (pas 0,5), **270 abscisses sur 780 (35 %)** tombent dans une autre colonne que celle imprimée. Même décalage sur les rangées (37,125 mm contre 33,375 mm, origine 0 contre 15).
- Conséquence : texte de renvoi bobine ↔ contacts (`CrossRefText.Location`), repères `FolioColumn` (K305) et numéros de fil `folioColumn` (305) pointent vers une case que l'électricien ne trouve pas sur le plan papier. C'est le livrable principal de F-05 ; la spec (§ Emplacement) et le rendu ont chacun leur formule, aucun test ne les confronte.
- Les rangées au-delà de 26 divergent aussi : `GridLocation.RowLetter` passe en chiffres (« 27 ») alors que `DrawFrame` boucle `'A' + (j % 26)`.
- Correction : une seule source de vérité dans le Domain, par ex. `FolioGrid.Frame(Folio)` → (origine, largeur de colonne, hauteur de rangée) avec la marge intérieure (15 mm) en constante du Domain ; `Locate` et `DrawFrame` l'utilisent tous deux, ainsi que `RowLetter` pour les étiquettes de rangée. Corriger la spec § Emplacement. Test : pour chaque colonne/rangée, le centre de la case dessinée est localisé dans cette même case (et un point dans la marge reste borné à 1 / n).

---

## Majeurs

### M1 — Capacité « 3P » comptée en symboles, pas en pôles : contacts de puissance libres fantômes, dépassement non détecté
- `src/LammeCAD.Domain/CrossRef/CrossReferences.cs:60` (`CoilEntry.Used` = nombre de symboles du genre) et `:148-151` (contrôle `ContactOverCapacity`).
- Scénario (sonde P3) : composant `contacts = "3P+1NO"`, bobine + **un** symbole de contact de puissance tripolaire (6 broches 1-2-3-4-5-6) → `Used(Power) = 1`, `Free(Power) = 2`. Deux contacts tripolaires sur un contacteur « 3P » → **aucune** anomalie (`issues = 0`) alors que 6 pôles sont utilisés pour 3 disponibles.
- Le test doré l'entérine : `tests/LammeCAD.Domain.Tests/CrossRef/CrossReferenceTests.cs:365-380` attend `Free(ContactKind.Power) == 2` pour un symbole 6 broches et « 3P ».
- Correction : compter les pôles pour `PowerContact` (attribut `poles` de la définition, à défaut `ConnectionPoints.Count / 2`), `Used(Power)` = somme des pôles ; préciser dans la spec que « nP » compte des pôles ; corriger le test doré (`Free(Power) = 0`) et ajouter « 2 × tripolaire sur 3P → `ContactOverCapacity` P 6/3 ».

### M2 — Numéros non verrouillés d'un potentiel en conflit non réservés : même numéro sur deux potentiels, sans anomalie
- `src/LammeCAD.Domain/Tagging/WireNumbering.cs:72-77` : pour un groupe en conflit, seuls les numéros **verrouillés** sont pris ; les fils non verrouillés du groupe gardent leur numéro (groupe « inchangé ») mais ce numéro reste attribuable.
- Scénario (sonde P6) : potentiel A = fils verrouillés « 7 » et « 8 » + fil libre numéroté « 1 » ; potentiel B sans numéro → B reçoit « 1 ». Le plan appliqué affiche « 1 » sur deux potentiels distincts, aucune `TagIssue`. Viole l'invariant 5 (« numéros distincts entre potentiels sauf doublons verrouillés préexistants ») du côté du groupe **non** en conflit.
- Variante (sonde P6b) : « 7 » verrouillé dans un potentiel en conflit (7/8) et « 7 » verrouillé seul sur un autre potentiel → pas de `WireNumberDuplicate` (les groupes en conflit ne sont pas inscrits dans `lockedOwners`, l. 82-87).
- Correction : dans la branche conflit, `alloc.TryTake` de tous les numéros non blancs (trimés) des fils du groupe ; inscrire aussi ses numéros verrouillés dans `lockedOwners`. Tests : les deux scénarios ci-dessus.

---

## Mineurs

### m1 — PerFolio : au-delà de 99 équipements d'une lettre sur un folio, les repères empiètent sur l'espace d'un autre folio
- `src/LammeCAD.Domain/Tagging/TagSettings.cs:44` (`{L}{F}{N:2}`), `TagTemplate.cs:80-90`.
- Sonde P2 : 101 bobines sur le folio 3 et une sur le folio 31 → le 101e du folio 3 reçoit **K3101**, le premier du folio 31 reçoit **K3102**. Unicité préservée (l'allocateur saute), mais K3101 se lit « folio 31 » et le folio 31 ne commence pas à 01.
- Correction : anomalie quand le compteur dépasse la largeur déclarée, ou séparateur par défaut (`{L}{F}.{N:2}`) ; au minimum documenter la limite.

### m2 — `ContactCapacity.TryParse` accepte un texte sans aucun terme
- `src/LammeCAD.Domain/CrossRef/CrossReferences.cs:30-50` : « + », « ,; » → `true`, capacité (0,0,0,0) (sonde P4). Une faute de frappe produit des `ContactOverCapacity` au lieu d'un `InvalidContactCapacity`.
- Correction : retourner `false` si aucun terme n'a été lu. (« 1 NO » et « 0001NO » sont refusés : conforme à la lettre de la spec, peu tolérant ; à documenter dans l'aide de saisie.)

### m3 — `tag.template` / `wire.template` blancs acceptés silencieusement
- `TagSettings.cs:68` et `:132` : une valeur blanche est traitée comme absente (sonde P11), alors que la spec (§ Cas limites) classe le gabarit vide parmi les invalides.
- Correction : lever `FormatException` (clé nommée) sur une valeur présente mais blanche, ou amender la spec (« blanc = non défini »). Trancher et tester.

### m4 — `ForTag(null)` / `ForLabel(null)` lèvent `NullReferenceException`
- `CrossReferences.cs:109` et `:112` (`tag.Trim()` sur nul ; sonde P13). API publique appelée par l'UI.
- Correction : `ArgumentNullException.ThrowIfNull` ou renvoyer `null`.

### m5 — Deuxième bobine d'un équipement à bobines multiples sans entrée de renvoi
- `CrossReferences.cs:86-89` : seule `Coils[0]` est indexée. Sonde P5 : deux bobines « K1 » (folios 3 et 7) + un contact folio 7 → `ForSymbol(2e bobine) == null`, le contact renvoie vers `/3.1`. `MultipleCoils` est signalé, mais l'UI ne peut afficher aucun miroir sous la 2e bobine (doc-commentaire de `ForSymbol` : « entrée de la bobine »).
- Correction : indexer toutes les bobines de l'équipement vers l'entrée, ou documenter le `null`.

### m6 — Folio supprimé : emplacement « /0.x » et repères consommés en tête
- `Devices.cs:28-29` (numéro 0) ; `CrossRefText.Location` produit « /0.5 » (sonde P13). Les symboles d'un folio absent sont triés avant le folio 1 et prennent K1, décalant tout le projet au repérage complet. Conforme à la spec, mais silencieux.
- Correction : anomalie `MissingFolio` (sujet : symbole) dans `DeviceModel.Issues`, et texte « /?.5 » pour un folio absent.

### m7 — Numéros de folio en double : renvois ambigus, aucun signalement
- Sonde P14 : deux folios n° 3 → K305 et K305.2, renvois « /3.5 » identiques pour deux pages ; `CrossRefText.Ends` (`CrossReferences.cs:221-222`) trie par `GridLocation` (Id de folio) puis dédoublonne le texte, d'où un ordre non textuel possible (« /3.5 /3.2 »).
- Correction : vérification de projet (numéros de folio uniques) ; trier `Ends` sur (numéro, colonne) après dédoublonnage.

### m8 — Équipement verrouillé à composant sans repère : les repères affichés par ses symboles ne sont pas réservés
- `TagEngine.cs:55` ne réserve que `d.Tag` (= repère du composant, vide ici), or `SceneRenderer.cs:380` affiche le repère du symbole quand celui du composant est vide. Scénario : composant verrouillé `Tag = ""`, bobine membre `Tag = "K1"` ; une autre bobine reçoit K1 → deux « K1 » à l'écran, aucune anomalie.
- Correction : réserver aussi les repères non vides des membres d'un équipement verrouillé ou non repérable.

### m9 — Clés `tag.folio.<GUID>` sensibles au format
- `TagSettings.cs:57-58` : la clé doit contenir le GUID au format « N » minuscule (`EntityId.ToString`). Une clé au format « D » ou en majuscules est ignorée sans message.
- Correction : normaliser à la lecture ou signaler les clés inconnues (temporaire selon ADR-0005 § 5).

### m10 — Tests qui testent moins que ce qu'ils annoncent
- `tests/LammeCAD.Domain.Tests/Tagging/TagPropertyTests.cs:183` : la propriété de permutation des fils compare `Issues.Count`, pas le contenu des anomalies.
- `TagPropertyTests.cs:84` : la réserve de repères ne contient ni blancs (« K1 », « K1 » avec espaces), ni casse (« k1 »), ni suffixes (« K305.2 ») ; folios absents et positions NaN jamais générés. (La sonde P9 les ajoute : 0 échec sur 20 000 graines — le code tient, les tests ne le prouvent pas.)
- `TagPerformanceTests.cs:236` : 5 000 fils isolés (5 000 potentiels d'un fil), schéma séquentiel uniquement ; aucun grand potentiel, aucun verrou, aucun schéma à clé.
- `CrossReferenceTests.cs:380` entérine M1 ; `CrossReferenceTests.cs:414` ne couvre pas « + » (m2) ; aucun test ne confronte `FolioGrid` au cadre dessiné (B1).
- Correction : étendre les générateurs FsCheck, comparer les anomalies complètes, ajouter les cas de performance « un potentiel de 20 000 fils » et « 5 000 repères verrouillés + 5 000 nouveaux ».

---

## Vérifié et trouvé correct
- **Conformité spec/ADR** : rôles exclus (borne, pont, renvois, terre) ; rattachement (ComponentId explicite > composant de même repère au plus petit Id > groupe implicite > symbole seul) ; `MissingComponent` puis règle 2 ; `Device.Id`, `Anchor`, `DefinitionLetter`, `FunctionCode` tel quel ; verrou `true`/`1` insensible à la casse sur composant **ou** symbole ; anomalies, sujets, détails et tri.
- **Verrous** : aucun chemin de `TagEngine.Plan` ne modifie un membre ou le composant d'un équipement verrouillé ; verrou sur un seul contact → équipement entier ; `WireNumbering` ne touche jamais un fil à verrou effectif ; verrou sur numéro blanc = pas de verrou (aligné sur `PotentialEngine.cs:255`).
- **Idempotence et permutation** : sonde P9, 20 000 graines (5 schémas, gabarits sans `{N}`, `{N}` seul, `{F}{L}{C}`, repères avec blancs/casse/suffixes, composants en double, composants vides, folios absents, positions NaN et négatives, verrous, aspects IEC) : 0 échec en idempotence, permutation, unicité des repères repérables non verrouillés, « complet puis nouveaux seulement » vide, regroupement inchangé. Sonde P10, 5 000 graines de fils (4 schémas dont `origin` avec sources nommées, verrous en double/conflit, numéros blancs) : 0 échec. Les doublons d'une première version de la sonde ne concernaient que des équipements verrouillés/non repérables préexistants (hors invariant 1).
- **Réserve des repères** : verrouillés, non repérables et `UnusedComponents` ; candidat verrouillé égal au suivant sauté.
- **Propagation du renommage** : composant + tous les membres (sauf membre vide d'un composant, cohérent avec `SceneRenderer.cs:380`) ; seules deux entités portent un repère (`Component.Tag`, `SymbolInstance.Tag`).
- **Rattachement bobine ↔ contacts** : comparaisons ordinales partout ; « k1 » ≠ « K1 » (ADR-0005 § 10, signalé en `OrphanContact`) ; IEC 81346 `=A1-K1` et `=A2-K1` distincts.
- **Gabarits** : `{X}`, `{N:0}`, `{N:10}`, `{L:}`, `{N:2 }`, `{n}`, accolades isolées/non fermées → `FormatException` nommant la clé ; pas d'injection (valeurs rendues jamais réanalysées, préfixe IEC hors gabarit) ; remplissage à zéro réservé aux valeurs numériques ; compteur > 99 et gabarit sans `{N}` (« X », « X.2 ») corrects.
- **`FromSettings`** : schéma numérique (« 3 », « 0x1 ») et drapeaux (« Sequential,PerFolio ») refusés ; casse indifférente.
- **Grille au sens de la spec** : NaN/∞, négatif, taille ≤ 0, `Columns = 0`, folio absent → bornage correct ; ordre total `GridLocation`.
- **Renvois** : contacts triés (genre, emplacement, Y, X, Id) ; broches Label sinon Id ; capacité composant > instance > définition ; `InvalidContactCapacity` ; `Free` borné à 0 / nul sans capacité ; renvois multi-destinations, sans correspondant (liste vide), sans label ignorés ; textes « 13-14 /3.5 », « /12.20 », « /4.2 /5.1 ».
- **Numérotation des fils** : un numéro par potentiel, verrou unique propagé, conflit laissé intact et signalé, doublon verrouillé signalé et conservé, mode « nouveaux seulement », schémas `folioColumn`/`origin`/`voltageType`, fils hors instantané ignorés.
- **Complexité** (sonde P8, Debug, après échauffement) : 20 000 fils en un potentiel 25 ms ; 20 000 potentiels 136 ms (séquentiel) / 118 ms (`folioColumn`, même folio, suffixes .n) ; 5 000 repères verrouillés K1…K5000 + 5 000 nouveaux 59 ms (53 ms en `folioColumn`) ; 1 bobine + 4 999 contacts 16 ms. Pas de quadratique caché (l'allocateur reprend au compteur mémorisé par clé).
- **Contrat** : Id en double → `ArgumentException` ; `Apply` sur une autre entité → `ArgumentException` ; Domain sans dépendance.

---

## Suites données (architecte, 2026-11-12)

Tests : `dotnet test tests/LammeCAD.Domain.Tests` vert (dont 37 nouveaux cas), Application, Rendering et UI verts ; `dotnet build LammeCAD.slnx -warnaserror` vert. Chaque correction a un test qui échoue sur l'ancien code (sauf m3 : décision de spec).

| Point | Suite | Test |
|---|---|---|
| B1 | **Corrigé.** `src/LammeCAD.Domain/Geometry/FolioFrame.cs` = source unique du cadre (marges 10/15 mm, cw = (W−30)/N, libellés 1…N et A…Z, AA…, `Locate`, `Cell`) ; `FolioGrid.Locate` et `GridLocation.RowLetter` délèguent. Hors cadre intérieur : case la plus proche. Reste à faire côté Rendering (builder) : `DrawFrame` doit lire `FolioFrame` (valeurs numériques déjà identiques) et `FolioFrame.RowLabel` (aujourd'hui `'A' + j % 26` au-delà de 26 rangées). Spec § Emplacement et ADR-0005 § 12 mises à jour. | `Tagging/FolioFrameTests.cs` (formule de `DrawFrame` recopiée, A4/A3/A0/A1, colonnes/rangées personnalisées, marges, P1) ; `TagKit.ColX` dérive de `FolioFrame` |
| M1 | **Corrigé.** `ContactEntry.Poles` (attribut `poles` de la définition, sinon broches / 2) ; `Used(Power)` = somme des pôles. Test doré corrigé (`Free(Power)` = 0). | `CrossReferenceTests.M1_*` (« P 6/3 », attribut `poles`) |
| M2 | **Corrigé.** Groupe en conflit : tous ses numéros non blancs réservés ; ses numéros verrouillés inscrits pour `WireNumberDuplicate`. | `ReviewP4RegressionTests.M2_*` (P6, P6b) |
| m1 | **Écarté (documenté).** Changer le gabarit par défaut casserait K301 (critère d'acceptation) ; l'unicité est garantie. Limite et contournement `{L}{F}.{N:2}` notés dans la spec. | — |
| m2 | **Corrigé.** Aucun terme lu → faux. | `Capacity_parse_rejects("+", ",;")` |
| m3 | **Spec amendée** : réglage blanc = non défini (une UI qui vide le champ revient au gabarit du schéma). | `ReviewP4RegressionTests.M3_*` |
| m4 | **Corrigé.** `ForTag(string?)`, `ForLabel(string?)` → nul. | `CrossReferenceTests.M4_*` |
| m5 | **Corrigé.** Les bobines suivantes sont indexées vers l'entrée de l'équipement. | `CrossReferenceTests.M5_*` |
| m6 | **Corrigé en partie.** Anomalie `MissingFolio` (sujet : symbole). Texte « /?.x » écarté : `GridLocation` ne distingue pas un folio absent d'un folio numéroté 0 ; l'anomalie suffit à alerter. | `ReviewP4RegressionTests.M6_*` |
| m7 | **Corrigé.** Anomalie `DuplicateFolioNumber` (sujet : chaque folio) ; `CrossRefText.Ends` dédoublonne puis trie sur (folio, colonne). | `ReviewP4RegressionTests.M7_*`, `CrossReferenceTests.M7_*` |
| m8 | **Corrigé.** Repères non vides des symboles d'un équipement verrouillé ou non repérable réservés. | `ReviewP4RegressionTests.M8_*` |
| m9 | **Corrigé.** Clé « N » prioritaire, sinon tout format de GUID lu. | `ReviewP4RegressionTests.M9_*` |
| m10 | **Corrigé.** Permutation des fils : anomalies comparées en entier ; générateur de repères avec blancs, casse, suffixes, folios absents, positions NaN/∞ ; performance « un potentiel de 20 000 fils » et « 5 000 verrouillés + 5 000 nouveaux » (séquentiel, folioColumn). | `TagPropertyTests`, `TagPerformanceTests` |

Nouveaux `TagIssueKind` (ajoutés en fin d'énumération) : `MissingFolio`, `DuplicateFolioNumber` — l'UI (`TagIssueRow.KindLabel`) les affiche par leur nom tant qu'aucun libellé n'est ajouté.
