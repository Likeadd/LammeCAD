# Relecture phase 3 : moteur de potentiels [CRITIQUE]

Relecteur indépendant (n'a écrit aucun fichier du module). Date : 2026-11-11.
Périmètre : `src/LammeCAD.Domain/Potentials/{PotentialModel.cs, PotentialEngine.cs}`, `tests/LammeCAD.Domain.Tests/Potentials/**`, comparés à ADR-0002, ADR-0004 et `docs/specs/phase-3.md`.
Sondes jetables : `artifacts/review-p3/probe/Program.cs` (scénarios ciblés) et `artifacts/review-p3/fuzz/Program.cs` (fuzz différentiel contre une référence indépendante). Elles utilisent une copie de `LammeCAD.Domain.dll` (build Debug de 14:43).

État des tests : `dotnet test tests/LammeCAD.Domain.Tests --filter Potentials` donne 23/23 verts (perf : test complet 375 ms, échauffement compris).

Bilan : **1 bloquant, 2 majeurs, 9 mineurs.**

---

## Bloquant

### B1. La grille est dimensionnée sur l'étendue des coordonnées : une seule entité éloignée rend tout le folio quadratique
- **Fichier** : `src/LammeCAD.Domain/Potentials/PotentialEngine.cs:405-417` (taille de cellule ligne 410 : `Math.Max(r.Width, r.Height) / 1024`).
- **Scénario reproductible** (sonde `P2`) : on prend le scénario du test de performance (5 000 symboles, 5 001 fils, 20 001 segments, étendue d'environ 2 000 mm), puis on ajoute **un seul** fil court très loin.

  | fil isolé en | `Compute` (Debug, sur .NET 10) |
  |---|---|
  | aucun | 100 ms |
  | (1e5, 1e5) | 151 ms |
  | (1e6, 1e6) | **7 593 ms** |
  | (1e7, 1e7) | **32 721 ms** |

  Avec une étendue de 1e7 mm, la cellule mesure environ 9 800 mm : tout le dessin réel tombe dans **une seule cellule**. Chaque requête `grid.At(p)` (lignes 166 et 196) parcourt alors les quelque 30 000 entrées, d'où un coût en O(n²). `Update` du folio paie le même coût, et il est appelé de façon synchrone sur chaque `ProjectDocument.Changed`, donc l'interface gèle 30 s à chaque frappe. Une coordonnée de 1e6 mm s'obtient facilement : import DXF en µm ou en mètres mal converti (entrée non fiable selon CLAUDE.md), ou symbole glissé ou saisi par erreur. La spec liste justement « coordonnées énormes (taille de cellule adaptée, ≤ ~1024 cellules par axe) » comme cas limite, et le critère de 300 ms y est violé d'un facteur 100.
- **Correction proposée** : découpler la taille de cellule de l'étendue. Taille fixe `max(10, 4·tol)` et **hachage spatial clairsemé** : clé `(long cx, long cy)` vers la tête de liste dans un `Dictionary<long, int>` (clé combinée), avec les entrées dans la même liste chaînée plate qu'aujourd'hui. Il n'y a pas d'allocation par cellule et le coût ne dépend que du nombre d'entrées. Pour borner aussi les segments très longs, plafonner le nombre de cellules inscrites par segment, ou indexer les segments longs dans une structure 1D triée par coordonnée constante (les fils sont orthogonaux). En complément, voir M1 : rejeter `|coord| > 1e9 mm` en `InvalidGeometry`. Ajouter un test de régression : le scénario de perf plus un fil en (1e7, 1e7) doit rester sous 300 ms.

## Majeurs

### M1. Coordonnées finies extrêmes : `OverflowException` sur .NET 8, comportement différent selon le runtime, cache à moitié vidé
- **Fichiers** : `PotentialEngine.cs:410-415` (`_size = ∞`, puis `(int)(NaN)`) et `PotentialEngine.cs:36-41` (`_folios.Clear()` avant un calcul qui peut lever une exception). Même défaut d'atomicité dans `Update`, lignes 49-55.
- **Scénario** (sondes `P1`, `P1b`, `P1d`, `P14`) :
  1. Deux fils valides aux abscisses -1e308 et +1e308. `r.Width = +∞` donne `_size = ∞`, puis `(int)(∞/∞)`. Sur **.NET 8.0.11** (`dotnet exec --roll-forward LatestPatch`), on obtient `OverflowException` à l'allocation de `_head`. Sur .NET 10, la conversion sature à 0 et le calcul « passe » (tout tient dans une cellule). Le même projet plante ou non selon la machine, puisque l'UI cible net8 avec `RollForward=LatestMajor`.
  2. Symbole en X = 1e308 avec une broche locale en X = 1e308 : `Transform.Apply` donne une broche en +∞, alors que `Finite(s.Position)` et `Finite(cp.Position)` sont vrais. Même `OverflowException` sur .NET 8. Sur .NET 10, la broche est seulement signalée `UnconnectedPin`, sans `InvalidGeometry`.
  3. Après l'exception de `Compute`, `_folios` ne contient que les folios déjà traités. Un `Update` ultérieur sur un autre folio produit alors un résultat où les fils du folio fautif ont **disparu sans aucune anomalie**. C'est une violation de l'invariant 6 (« aucun Wire/SymbolInstance silencieusement ignoré »). Sonde `P1d` sur .NET 8 : 1 potentiel au lieu de 3.
  4. `Update([F1, F2], ...)` quand F2 contient une entité étrangère : F1 est déjà réécrit dans le cache au moment où `ArgumentException` est levée. `Result` reste l'ancien et l'appel `Update` suivant fait « réapparaître » le changement (sonde `P14` : 2 puis 1 potentiels).
- **Correction** :
  - Dans `ComputeFolio`, classer en `InvalidGeometry` tout fil ou symbole dont une coordonnée (y compris la position monde de chaque broche après `Transform.Apply`) vérifie `!double.IsFinite(v) || Math.Abs(v) > 1e9`. Un mètre de dessin vaut 1e3 mm, donc 1e9 laisse une marge énorme tout en gardant une précision très inférieure à la tolérance.
  - Rendre `Compute` et `Update` transactionnels : calculer les nouveaux `FolioState` dans un dictionnaire local, puis remplacer `_folios` et `Result` seulement en cas de succès.

### M2. Faux positif de court-circuit entre le nom d'une broche de source et le label d'un renvoi
- **Fichier** : `PotentialEngine.cs:239-247` (labels de renvoi ajoutés à `Names`) et `:315`. La règle vient de la spec (§ Noms et § Détection, ShortCircuit).
- **Scénario** (sonde `P9`) : la broche `L` (libellé « L1 ») d'une source est câblée à un renvoi `OffPageOut` de label « A », qui correspond à un `OffPageIn` « A » sur le folio 2. C'est le cas courant d'un renvoi de folio à folio repéré par une adresse ou un nom libre. Résultat : `ShortCircuit "A / L1"`. Même chose pour une source 24 V dont les broches s'appellent « + » et « - » et dont le renvoi porte « 24V ». Toute la feuille d'anomalies se remplit de courts-circuits fictifs, et les vrais (L1/N) s'y noient.
- **Correction (décision architecte)** : distinguer les **noms forts** (broches de source, `PE`) des **alias** (labels de renvoi). `ShortCircuit` ne se déclenche que pour au moins 2 noms forts distincts. Deux labels de renvoi distincts sur un même potentiel donnent une anomalie séparée et moins grave (par exemple `OffPageLabelConflict`). Mettre à jour la spec, ADR-0004 et le test `Short_circuit_when_a_potential_carries_two_names`. Si l'on garde la règle actuelle, documenter que le label d'un renvoi **doit** être le nom du potentiel.

## Mineurs

### m1. Fils « presque orthogonaux » : test d'appartenance à un segment faux, tolérance incohérente
- `src/LammeCAD.Domain/Entities/Entities.cs:126-131` (`IsOrthogonal` utilise la constante `Point2.Tolerance`), `PotentialEngine.cs:89` et `:365-367` (`OnSegment` par boîte englobante).
- Scénario `P3` : le fil (0,0)→(0.009,100) est accepté comme vertical. L'extrémité (0.019, 0) d'un autre fil est connectée (T) alors que sa distance réelle au segment en y = 0 vaut 0,019 mm, soit plus que la tolérance de 0,01. Scénario `P3b` : avec `Tolerance = 1`, un fil décalé de 0,5 mm est rejeté en `InvalidGeometry` alors qu'il est dans la tolérance. Le moteur dépend donc d'une constante globale au lieu de `Options.Tolerance`, contrairement à ADR-0004 § 7 (« exact pour des segments orthogonaux »).
- Correction : tester `OnSegment` sur la droite du segment (pour un segment « vertical », comparer l'écart de X au X moyen du segment à `tol`), ou exiger l'orthogonalité exacte (écart ≤ 1e-9) et laisser l'Application aimanter les points.

### m2. Coïncidences massives : coût quadratique dans une cellule
- `PotentialEngine.cs:194-202` (paires broche/broche) et `:166-184` (extrémités).
- Scénario `P2b` : 3 000 symboles empilés au même point donnent 1 534 ms. C'est rare (copier-coller multiple sans déplacement), mais sans borne.
- Correction : trier les broches par position arrondie à la cellule fine et unir chaque broche à la première coïncidente d'un autre symbole (union transitive), au lieu de tester toutes les paires.

### m3. Un fil de longueur nulle compte pour 2 extrémités et crée un point de jonction fictif
- `PotentialEngine.cs:174-175` (les extrémités du fil interrogé sont comptées, y compris pour un fil réduit à un point).
- Scénario `P5b` : deux fils formant un coin en (0,0) plus un fil (0,0)→(0,0) dessinent un point de jonction en (0,0). C'est conforme à la lettre de la spec (« au moins 3 extrémités »), mais c'est électriquement faux. Le fil fermé plus un fil (`P5`) donne un point, ce qui est correct (3 départs).
- Correction : signaler un fil de longueur totale nulle en `InvalidGeometry` (ou l'ignorer pour le comptage), et ajouter le cas aux tests (la spec liste « segment de longueur nulle »).

### m4. Identifiants d'entité en double : invariant 1 cassé sans diagnostic
- `PotentialEngine.cs:104-108` et `:313`.
- Scénario `P8` : le même `Wire` passé deux fois (ou le même Id sur deux folios, `P8b`) donne `ByNode.Count = 1` mais une somme des membres égale à 2. Le tri des anomalies (`List.Sort` instable, égalité sur Kind/Subject/Detail) devient alors dépendant de l'ordre. Le document l'empêche aujourd'hui (dictionnaire), mais `Compute` est une API publique.
- Correction : détecter les Id dupliqués et lever `ArgumentException`, ou ne garder que le premier et émettre une anomalie.

### m5. `NodeRef` : `Equals` et `CompareTo` divergent pour un `Pin` nul
- `src/LammeCAD.Domain/Potentials/PotentialModel.cs:10-18`.
- Scénario : `new NodeRef(id, null!)` contre `new NodeRef(id)` donne `Equals = false` mais `CompareTo = 0`. Une recherche `ByNode` échoue alors que l'égalité avec `min(Members)` paraît vraie. Ce cas vient en pratique d'une désérialisation ou d'un appelant sans annotations nullables.
- Correction : normaliser dans le record (propriété `Pin` initialisée à `Pin ?? ""`).

### m6. `PotentialResult` annoncé immuable mais exposant des collections mutables
- `PotentialModel.cs:64-75`, `PotentialEngine.cs:296` et `:346`.
- Scénario : un transtypage de `result.ByNode` en `Dictionary<NodeRef, Potential>` réussit (sonde : `True`), puis `Clear()` fonctionne. Un consommateur (rendu, rapports) peut corrompre le `engine.Result` partagé. `PotentialResult.Empty` est même statique, donc partagé par tous les moteurs.
- Correction : `FrozenDictionary` / `ReadOnlyDictionary` et `ImmutableArray` (ou `ValueList`) à la construction.

### m7. Allocation d'une seconde grille pleine par folio pour les jonctions
- `PotentialEngine.cs:155` (`new Grid(grid)`).
- Un tableau `_head` de même taille (jusqu'à environ 4 Mo, sur le tas des gros objets) est alloué à chaque `ComputeFolio`, même sans aucune jonction. Si B1 est corrigé par hachage, utiliser le même hachage. Sinon, dédoublonner les jonctions (peu nombreuses) par un parcours linéaire ou un petit dictionnaire de cellules.

### m8. Écarts mineurs à la spec
- `Detail` d'`InvalidGeometry` : la spec indique « — » (vide), le code produit un texte (`PotentialEngine.cs:93` et `:99`). Aligner l'un sur l'autre, de préférence la spec (le texte est utile).
- Une broche de définition à position non finie est ignorée en silence (`:124`). C'est acceptable (spec : ressort de `SymbolValidator`), mais une broche dont la position **monde** déborde n'est pas couverte (voir M1).

### m9. Les tests ne couvrent pas ce que la spec annonce
- `tests/LammeCAD.Domain.Tests/Potentials/PotentialPropertyTests.cs:19` : le mélange par `Guid.NewGuid()` et, ligne 45, `EntityId.New()` rendent un échec **non rejouable** par la graine, contrairement à ce qu'affirme le commentaire de classe. Utiliser `Random(seed)` pour le mélange et pour les Id.
- `PotentialTestKit.cs:71-128` : la « référence naïve » recopie les règles du moteur (même `OnSeg` par boîte, même `Near`, tolérance par défaut seulement). Elle valide l'index et l'union-find, pas les règles. Elle ne compare **ni les jonctions, ni les anomalies, ni les noms, ni les numéros**.
- `PotentialTestKit.cs:132-168` : le générateur reste sur une grille de 5 mm avec une étendue d'environ 60 mm au plus (taille de cellule toujours 10). Il n'y a jamais de miroir, de décalage proche de la tolérance, d'origine négative ou grande, de tolérance différente de 0,01, de broches en double, de symbole inconnu, de géométrie invalide, ni de point éloigné. B1 et M1 étaient donc invisibles.
- La propriété Update ≡ Compute ne touche qu'un folio à la fois, n'ajoute que des fils, ne modifie jamais un label ni un symbole et ne déplace jamais une entité d'un folio à un autre.
- Cas de la spec sans test unitaire : symbole **miroir**, sommets intérieurs coïncidents sans extrémité, fil fermé, segment de longueur nulle, extrémité d'un fil sur lui-même, broches coïncidentes d'un même symbole, renvois de même sens uniquement (seulement indirectement), coordonnées énormes, tolérance NaN/infinie (seul 0 est testé), dernier renvoi correspondant supprimé par `Update`.
- Correction : intégrer le fuzz différentiel `artifacts/review-p3/fuzz/Program.cs` comme propriété FsCheck (référence écrite depuis la spec, avec décalages ±0,005, ±0,01, ±0,0100001, ±0,015, origines de -1e5 à 123456,789, tolérances 0,003, 0,01, 0,5 et 2,5, miroir, broches en double, deux folios), en ajoutant les tests unitaires manquants et le test de régression de B1.

---

## Vérifié et trouvé correct
- **Partition, jonctions, `UnconnectedPin`, `FloatingWire`** contre une référence indépendante écrite depuis la spec (fuzz différentiel) : **150 000 scénarios, 0 écart**. Le fuzz couvre la tolérance aux frontières (à 0,0099999, 0,01 et 0,0100001 près), les frontières de cellule (origines décalées, valeurs négatives et grandes jusqu'à 1e5), les tolérances 0,003, 0,5 et 2,5, les symboles tournés et miroirs, les broches en double (le premier gagne), les liens internes, les renvois et PE avec ou sans fusion, ainsi que 1 à 2 folios. Le dédoublonnage des jonctions suit bien l'ordre canonique.
- Tolérance de Tchebychev inclusive : une extrémité à exactement (0,01 ; 0,01) d'une broche est connectée, et à 0,02 elle ne l'est pas (test existant).
- Pour une requête ponctuelle, l'inscription des boîtes gonflées de `tol` est un sur-ensemble correct (monotonie de `Floor`). La marge d'une cellule couvre le gonflement puisque `_size` vaut au moins 4·tol, et le `Clamp` garde des indices valides.
- Union-find : union vers le plus petit indice et compression par division, corrects. `Potential.Id = min(Members)` est garanti par le tri, et le folio du potentiel est bien celui de la composante qui porte le minimum (`:310`).
- Déterminisme : fils et symboles triés par GUID, folios triés dans `Assemble`, `Dictionary` sans suppression (ordre d'insertion stable), potentiels et anomalies triés. Le test de permutation passe, et le fuzz reproduit l'ordre.
- Update contre Compute : suppression de folio (contenu vide), folio réduit à des `TextItem`, changement de label propagé globalement. Le dernier renvoi correspondant supprimé via `Update` fait bien apparaître `OffPageUnmatched` sur le renvoi restant (sonde `P21`).
- Règles : croisement sans extrémité, broche au milieu d'un fil, extrémité sur soi-même et broches coïncidentes d'un même symbole ne connectent pas. Un T sur un sommet intérieur crée bien un point. Les renvois sont comparés en ordinal après `Trim`. `PE` est nommé même si `MergeEarth` est faux. Une source sans libellé prend l'Id de la broche.
- Numéros : seuls les numéros verrouillés non blancs comptent, avec `Trim`. Conflit et doublon (une anomalie par potentiel) sont conformes.
- Validation des options : tolérance 0, NaN et infinie donnent `ArgumentOutOfRangeException`. Une entité étrangère dans `Update` donne `ArgumentException`.
- Performance nominale : environ 100 ms en Debug pour 5 000 symboles et 20 001 segments (sonde, après échauffement), conforme au budget **hors** cas B1.
- Domain sans dépendance externe, pas de `TODO` ni de `NotImplementedException` dans le module.

---

## Suites données

Par l'architecte, 2026-11-11. Chaque correction a un test de non-régression ; tous ont été exécutés contre l'ancien code (fichiers d'origine remis temporairement en place) et y **échouent** (9 tests rouges sur l'ancien moteur, dont la propriété de référence), puis passent sur le nouveau. Sondes rejouées sur le nouveau `LammeCAD.Domain.dll` (copie de la sonde hors `artifacts/`) sous .NET 10.0.14 et 8.0.11.

| Point | Suite | Test(s) |
|---|---|---|
| **B1** | **Corrigé.** Hachage spatial clairsemé à cellule fixe `max(10, 4·tol)` ; segments longs dans des couches orientées à pas grossier (≤ 32 cellules par segment, quelle que soit sa longueur). Sonde P2 (Debug, `Compute` après échauffement) : avant 104 / 158 / 7 530 / 31 573 ms (aucun / 1e5 / 1e6 / 1e7) ; après 125 / 98 / 128 / 70 ms (.NET 10) et 117 / 131 / 112 / 122 ms (.NET 8). | `Far_away_and_very_long_wires_do_not_change_the_cost` (fil en (1e7, 1e7) + segment de 2e9 mm, < 300 ms ; ancien code : 31 572 ms) |
| **M1** | **Corrigé.** Coordonnée non finie ou > 1e9 mm (fil, symbole, broche monde) → `InvalidGeometry`, sans exception sur .NET 8 ni 10 (sondes P1, P1b). `Compute`/`Update` atomiques (nouvel état calculé à part, `Commit` en fin) ; sondes P1d, P14 conformes. | `Huge_or_non_finite_coordinates_are_invalid_geometry_without_exception`, `Compute_and_Update_are_atomic_when_a_failure_is_injected` (catalogue qui lève sur le 2ᵉ folio, `folioContent` qui lève, entité étrangère) |
| **M2** | **Tranché** (ADR-0004 § 8, spec § Noms) : noms forts (source, PE) contre labels de renvoi. Court-circuit ⇔ ≥ 2 noms forts distincts ou ≥ 2 labels distincts ; label + nom fort : jamais. Pas de nouvel `IssueKind`. Sonde P9 : plus de faux court-circuit. | `Off_page_label_next_to_a_source_or_earth_is_not_a_short_circuit` (dont le vrai court-circuit propagé par renvoi), `Short_circuit_when_a_potential_carries_two_strong_names`, `…_two_off_page_labels` |
| m1 | **Corrigé.** Point sur segment testé sur la droite interpolée (identique à la boîte pour un segment orthogonal) ; orthogonalité à max(tol, `Point2.Tolerance`). Sondes P3 (non connecté) et P3b (accepté). | `Nearly_orthogonal_wire_uses_the_engine_tolerance_consistently` |
| m2 | **Écarté.** O(k²) pour k broches empilées : réduire exige de renoncer au test exhaustif des paires (« unir au premier voisin » n'est pas équivalent, la coïncidence à tolérance n'étant pas transitive). Cas rare, borné à la cellule ; limite documentée (ADR-0004, Conséquences ; commentaire `ponytail:` dans le code). | — |
| m3 | **Corrigé.** Fil entier de longueur nulle → `InvalidGeometry` (plus de point de jonction fictif) ; fil fermé + 1 départ garde son point. | `Zero_length_wire_is_invalid_and_draws_no_junction` |
| m4 | **Corrigé** à peu de frais : `NodeRef` en double → `ArgumentException` (contrat d'API), cache intact grâce à l'atomicité. | `Duplicate_entity_ids_are_rejected` |
| m5 | **Corrigé.** `NodeRef.Pin` nul normalisé en vide ; égalité, hachage et ordre cohérents. | `NodeRef_with_null_pin_equals_the_wire_node` |
| m6 | **Corrigé.** `PotentialResult` encapsule ses collections (`AsReadOnly`), y compris `Empty`. | `Result_collections_cannot_be_mutated_through_a_cast` |
| m7 | **Corrigé par B1** : l'index des jonctions est un hachage clairsemé vide, plus de second tableau plein. | couvert par les tests de jonctions |
| m8 | **Corrigé** côté spec : `Detail` d'`InvalidGeometry` = cause en clair ; la broche monde qui déborde est couverte (M1). Broche de définition non finie : reste du ressort de `SymbolValidator` (inchangé). | — |
| m9 | **Corrigé.** Graine `DoNotSize<int>` (toute la plage int ; l'ancienne `int` dimensionnée ne couvrait qu'environ ±100 graines) pilotant schéma, options, mélange, Id et mutations, affichée en libellé. Référence naïve réécrite depuis la spec (intégration du fuzz de la relecture) : compare aussi jonctions, broches en l'air, fils flottants, courts-circuits, géométries invalides, symboles inconnus. Générateur : origines -1e5 à 123456,789, décalages ±0,005 à ±0,015, tolérances 0,003 à 2,5, miroirs, broches en double, symboles inconnus, NaN, hors bornes, fil éloigné, segment de 2e9 mm. `Update` ≡ `Compute` : suppression, label modifié, déplacement inter-folio, folio supprimé. Tests unitaires ajoutés pour les cas de la spec listés. Passe ponctuelle à 30 000 + 10 000 + 300 cas : 0 écart. | `PotentialPropertyTests.*`, `Mirrored_symbol_pins_are_transformed`, `Non_connections_listed_by_the_spec`, `Removing_the_last_matching_off_page_reports_the_orphan`, `Non_finite_or_negative_tolerance_is_rejected` |

Écart restant connu : la tolérance de connexion très grande devant le dessin (sonde « tol 1e6 ») rend tous les fils « de longueur nulle » ; c'est cohérent avec la définition et sans intérêt pratique.
