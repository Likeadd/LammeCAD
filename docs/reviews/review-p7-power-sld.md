# Revue P7 — tableaux, bilan de puissance, unifilaire [CRITIQUE]

Relecteur indépendant (aucun fichier relu n'a été écrit par lui). Date : 2026-11-13.
Périmètre : `src/LammeCAD.Domain/Entities/PowerEntities.cs`, `src/LammeCAD.Domain/Power/`, `src/LammeCAD.Domain/SingleLine/`, règles Board/Circuit de `src/LammeCAD.Application/Documents/ProjectDocument.cs`, tests associés. Références : ADR-0006, ADR-0009, `docs/specs/phase-7-power-sld.md`.

Tests exécutés : Domain `Power` + `SingleLine` 54/54 verts, Application `PowerIntegrity` 14/14 verts. Sondes jetables : `artifacts/review-p7-power/probe/Program.cs` (deux versions successives ; les sorties citées ci-dessous en proviennent, la première version — sondes P1 à P10 — a été remplacée par la seconde — sondes J, N, Q, T). Aucun fichier de `src/` ni de `tests/` modifié.

Bilan : **1 bloquant, 2 majeurs, 12 mineurs.**

---

## Bloquant

### B1 — Le courant des circuits non affectés disparaît de l'Ib du tableau et de l'Ib du départ amont
`src/LammeCAD.Domain/Power/PowerBalance.cs:267` (courant rangé dans `un`), `:281` (`DesignCurrent = currents.Max`), `:285` (`BoardOverload` sur ce seul max), `:341` (départ tri : `Ib = max(cur)`, `un` transmis mais jamais compté).

`Phases = None` est l'état **par défaut** de tout circuit créé. Tant que l'équilibrage n'a pas été lancé, la charge mono/bi n'entre dans aucun courant de phase ; l'Ib du tableau, celui du départ qui l'alimente et les alertes de surcharge l'ignorent.

Reproduction (sonde P2) : TGBT → Q1 (tri, In 10 A) → TD (assigné 63 A) portant 3 circuits mono de 9,2 kW (40 A chacun), sans phase.
```
TD Ib = 0 A, non affecté = 120 A ; Q1 Ib = 0 A (In 10 A) ; anomalies : PhaseUnassigned ×3
```
Attendu : au minimum 40 A par phase (120 A si tout est sur une phase) → `BoardOverload` sur TD (63 A) dans le pire cas et `CircuitOverload` sur Q1 (10 A) dans tous les cas. Obtenu : aucune surcharge, « Ib 0 A » imprimé dans l'en-tête de l'unifilaire et dans la colonne Ib de Q1. `PhaseUnassigned` est bien émis sur les circuits du TD, mais rien sur Q1 ni sur le TGBT, dont les valeurs sont fausses en silence. Incohérence supplémentaire : un départ **mono/bi** calcule Ib à partir de S (`:342`) et compte donc cette charge, un départ **tri** non.
Effet de bord (lu dans le code, non sondé) : le déséquilibre est calculé sur les seules phases affectées (`:280`) → fausse alerte `PhaseImbalance` dès qu'un seul circuit est affecté (une phase chargée, deux à zéro = 200 %).

Correction proposée (au choix, à trancher dans l'ADR) :
1. Majorant : `Ib tableau = max(phases) + non affecté` (pire cas, tout sur la phase la plus chargée) pour `DesignCurrent`, `BoardOverload` et l'Ib d'un départ tri ; ou
2. Répartition provisoire : non affecté / 3 par phase pour l'Ib, avec une anomalie dédiée sur le tableau **et** sur chaque départ amont (« Ib provisoire : n circuits sans phase en aval »).

Dans les deux cas : ne pas émettre `PhaseImbalance` tant que `UnassignedCurrent > 0`, et ajouter un test (le scénario ci-dessus) : aujourd'hui aucun test ne croise « non affecté » et « surcharge ».

---

## Majeur

### M1 — Hiérarchie : courants de phase additionnés en ampères entre niveaux de tension différents, sans anomalie
`src/LammeCAD.Domain/Power/PowerBalance.cs:333-341` (somme `r.Currents[p]` du tableau aval reprise telle quelle par le départ tri amont).

Reproduction (sonde P1) : TGBT 400/230 V → Q1 (tri, In 20 A) → TD-IT 230/133 V portant 10 kW tri.
```
TD Ib = 25,102 A ; Q1 Ib = 25,102 A (attendu sur 400 V : 10 000 / (√3·400) = 14,434 A) ; anomalie : CircuitOverload (fausse)
```
Le départ est annoncé surchargé à tort (+74 %). Dans l'autre sens (aval 690 V, amont 400 V ; déduit de la même ligne de code, non sondé) l'Ib amont est **sous-estimé** et une surcharge réelle est manquée. Rien ne signale la différence de tension ; le départ mono/bi (calcul par S, `:342`) n'a pas ce défaut, d'où deux résultats différents selon le nombre de phases du départ.

Cas voisins non signalés :
- départ **mono** vers un tableau **tri** (sonde P4 : 30 kW tri en aval → Q1 mono Ib = 130,4 A, aucune anomalie de cohérence) ;
- tableau mono alimenté par un départ tri : toute la charge aval est reportée sur **L1** de l'amont, quelle que soit la phase réelle (lu dans le code, `:337`).

Correction proposée : anomalie `SupplyVoltageMismatch` (tension ou nombre de phases du tableau aval ≠ ceux du tableau amont / du départ) ; pour le départ tri, courants ramenés à la tension amont (× U aval / U amont) ou, à défaut, Ib = S / (√3·U amont) réparti sur les trois phases. Test doré à ajouter (le cas 230 → 400 V ci-dessus).

### M2 — Équilibreur : le glouton LPT laisse un déséquilibre très supérieur à l'optimum et déclenche `PhaseImbalance` sur un tableau équilibrable
`src/LammeCAD.Domain/Power/PowerBalance.cs:391-408`.

Sonde P3, 7 circuits mono de 23 / 23 / 18,4 / 18,4 / 13,8 / 13,8 / 13,8 A (rapport 5-5-4-4-3-3-3) : LPT → 50,6 / 36,8 / 36,8 A, déséquilibre **22,2 %**, anomalie `PhaseImbalance` ; optimum {5,4} {5,4} {3,3,3} = 41,4 A partout, **0 %**.
Recherche aléatoire (sonde Q, 2 000 tableaux de 3 à 9 circuits mono de 2 à 32 A, optimum par énumération exhaustive) : pire écart `[30,26,26,17,19,16,19]` → glouton 47 / 61 / 45 A = **19,6 %**, optimum 52 / 49 / 52 = **2,0 %** (revérifié à la main) ; le seuil de 10 % est dépassé dans 879 cas avec le glouton contre 809 à l'optimum, soit 70 alertes de plus (3,5 % des tableaux).
L'ADR-0009 § 7 documente la borne 4/3 (`ponytail`), mais la conséquence utilisateur n'est pas acceptable telle quelle : la commande « équilibrer » se termine sur une alerte de déséquilibre que rien ne permet de résorber.

Correction proposée (déterministe, idempotente, coût négligeable) : après le LPT, passe d'amélioration locale sur les affectables — déplacement d'un circuit ou échange de deux circuits entre la phase la plus chargée et une autre tant que le max diminue (parcours en ordre canonique) ; ou recherche exhaustive quand le nombre d'affectables ≤ 12 (3¹² = 531 441). Ajouter le cas 5-5-4-4-3-3-3 en test (attendu 0 %).

---

## Mineur

- **m1 — Réserve sans protection : le câble n'est pas chaîné à la barre.** `src/LammeCAD.Domain/SingleLine/SingleLineGenerator.cs:128` : le « trait » est un `GraphicShape`, qui ne porte aucun potentiel. Sonde P10 (vrais `sld_*.json`) : `câble.1 == barre ? False`. La spec annonce un chaînage par broches coïncidentes. Le test `Generated_symbols_exist_in_the_library_and_chain_by_coincident_pins` filtre ce cas (`tests/LammeCAD.Domain.Tests/SingleLine/SingleLineGeneratorTests.cs:86`, `Where(c => c.Protection.Kind != ProtectionKind.None)`) : il ne vérifie donc pas, pour la réserve, ce que son nom affirme. Correction : remonter câble et charge de 20 mm pour ce départ (broche du câble sur la barre), ou documenter l'exception dans la spec et l'asserter explicitement.
- **m2 — `Voltage` et `PhaseVoltage` indépendants.** `src/LammeCAD.Domain/Entities/PowerEntities.cs:60-61` : un tableau 400/400 V est valide (sonde P9) ; Ib mono et Ib tri deviennent incohérents sans alerte. Correction : anomalie (pas un refus) si tableau tri et |U − √3·V| / U > 2 %.
- **m3 — `PowerReport.Board(id)` / `Circuit(id)` linéaires.** `src/LammeCAD.Domain/Power/PowerBalance.cs:50-51` : 5 000 appels sur 5 000 circuits = 202 ms (sonde T) contre 31 ms pour plan + bilan complets. Un panneau qui interroge ligne par ligne sera quadratique. Correction : index paresseux.
- **m4 — Le test « doré » recalcule les attendus avec les formules du code.** `tests/LammeCAD.Domain.Tests/Power/PowerBalanceTests.cs:25-46` et `:70-73` : la spec demande des valeurs « calculées à la main ». Valeurs littérales recalculées à la main pour cette revue (à figer dans le test) : M1 Pinst 8,3333 kW, Pu 6,25 kW, S 7,3529 kVA, Q 3,8734 kvar, Ib 10,613 A ; M2 Pu 4,7059 kW, S 5,8824 kVA, Q 3,5294 kvar, Ib 8,490 A ; C12 Ib 12,990 A ; ΣPu 36,1719 kW ; P 28,9375 kW ; Q 5,9222 kvar ; S 29,537 kVA ; cos φ 0,9797 ; après équilibrage L1 44,01 A, L2 44,81 A, L3 44,61 A, déséquilibre 0,74 %.
- **m5 — Arrondi d'affichage.** `src/LammeCAD.Domain/Power/PowerBalance.cs:93-94` : `Math.Round` arrondit au pair par défaut (0,125 → « 0,12 ») et Ks est affiché à 2 décimales (lu dans le code, non sondé). Correction : `MidpointRounding.AwayFromZero`, Ks à 3 décimales.
- **m6 — Colonne Phases « ? » sur tableau monophasé.** `src/LammeCAD.Domain/Power/CircuitTable.cs:113` : un circuit mono sans phase y est compté sur L1 sans anomalie (`PowerBalance.cs:308-309`) mais la table et l'unifilaire affichent « ? » (lu dans le code). Correction : afficher « L1 ».
- **m7 — « Alimenté par … » affiché pour un lien ignoré.** `src/LammeCAD.Domain/SingleLine/SingleLineGenerator.cs:92-94` lit `SupplyCircuit` brut : le texte apparaît aussi quand le bilan écarte le lien (boucle `SupplyCycle`, circuit ou tableau amont invalide) (lu dans le code). Correction : s'appuyer sur les liens validés du modèle.
- **m8 — Mise en page non bornée en hauteur.** `SingleLineGenerator.cs:17` accepte `Height` ≥ 200 alors que le cartouche occupe y = 155 → 205 puis la désignation verticale à partir de y = 210 (`:146-151`, longueur libre) : débordement hors folio pour les petites hauteurs et pour une désignation longue (calculé, non rendu en PNG). Correction : relever le minimum de `Height`, tronquer la désignation à la hauteur disponible.
- **m9 — Copie d'une entité générée laissée sur le folio généré.** Une copie qui garde le calque `gen.sld.<tableau>` est supprimée à la régénération suivante (`src/LammeCAD.Domain/Terminals/GeneratedFolios.cs:98`, `:114` ; lu dans le code). Limite admise par ADR-0006 § 11 révisé ; à traiter côté Application (changer de calque au collage) et à rappeler dans la spec P7.
- **m10 — Folios générés orphelins après `RemoveCascade(tableau)`.** `src/LammeCAD.Application/Documents/ProjectDocument.cs:527-528` supprime les circuits mais pas les pages d'unifilaire ; elles ne disparaissent que si l'Application rappelle `SingleLineGenerator.Plan` avec l'Id du tableau supprimé (vérifié, sonde P6). À inscrire dans la spec de la commande Application (même transaction).
- **m11 — « Puissance installée » = Pn / η.** `PowerBalance.cs:344`, colonne « Puissance (kW) » (`CircuitTable.cs:77`) : c'est une puissance absorbée, pas la somme des puissances nominales ; pour un départ de tableau c'est la somme de l'aval. Conforme à la spec, mais libellé à faire valider (`// À VALIDER par un électricien/BE avant usage réel`).
- **m12 — Couverture de performance.** `tests/LammeCAD.Domain.Tests/Power/PowerPerformanceTests.cs:16-32` : hiérarchie de profondeur 1 seulement ; le cas « 50 tableaux en cascade » n'est pas mesuré (sonde P5 : 34 ms JIT compris, plan idempotent — rien à corriger, test à ajouter). `SingleLineGenerator.Plan` recalcule le bilan de tout le projet à chaque appel : régénérer n tableaux coûte n bilans.

---

## Vérifié et trouvé correct

- **Formules** : Pu = Ku·Pn/η, S = Pu/cos φ, Q = S·sin φ, Ib mono S/V, biphasé S/U, tri S/(√3·U) ; courant imposé (S, Pu, Q déduits, Pinst inchangée) ; Ks appliqué à P, Q et aux courants ; S du tableau vectorielle, courants de phase en somme arithmétique (documentée ADR-0009 § 5 et « Alternatives écartées »). Cas doré de 12 circuits recalculé à la main : valeurs concordantes avec les tests verts (voir m4), répartition LPT attendue confirmée pas à pas.
- **Bornes** : cos φ et η ∈ [0,05 ; 1], Ku ∈ [0 ; 1] ; valeurs négatives, NaN, ±∞ refusées par `Error()` (tests) ; 1e400 dans le JSON → ∞ → refusé (sonde J).
- **Hiérarchie** : pas de double comptage (le départ prend la demande aval après Ks) ; boucles et auto-alimentation signalées sans exception (test) ; lien pendant → `MissingSupplyCircuit` (sonde P7) ; circuit alimentant deux tableaux → courants sommés (sonde P8, 40 A).
- **Équilibreur** : déterministe, invariant par permutation, idempotent (propriétés FsCheck ; 50 tableaux en cascade, sonde P5) ; verrous et circuits tri jamais déplacés (tests).
- **`CompareNatural`** : ordre total (sonde N : 300 000 triplets aléatoires, 0 violation d'antisymétrie ou de transitivité).
- **Unifilaire** : positions des broches lues dans les vrais `assets/symbols/iec/sld_*.json` et confrontées à la géométrie du générateur (tuiles de 40 mm jointives, source.2 sur la barre, protection.1 sur la barre, protection.2 = câble.1, câble.2 = charge.1, cadre de sous-tableau ±20 mm placé en BusY + 60) ; potentiels cohérents hors m1 (test sur le vrai catalogue) ; pagination, idempotence, folio et contenu utilisateur conservés, titre saisi et révision conservés (tests) ; renommage du tableau répercuté sur nom et titre, retouche d'une entité générée écrasée comme documenté (sonde P6).
- **Document** : ordre `Removed` / `Added` / `Updated` appliqué à `ProjectDocument` sans violation ; `Remove(tableau)` refusé, `RemoveCascade` supprime les circuits ; undo exact (tests) ; undo ×2 puis redo ×2 sans exception (sonde P6, contrôle par le nombre d'entités seulement).
- **Sérialisation** : aller-retour sans perte, `PhaseSet` en texte (test) ; sonde J : tableau JSON minimal (`$kind` + `Id`) valide par défauts, enum numérique hors plage et `Load` nul chargés puis refusés par `Error()`, `Attributes` nul toléré, `BoardId` absent → `JsonException`. Rétrocompatibilité P5 : jugée sur le code (deux discriminants ajoutés dans `Entities.cs:46-47`, aucun champ existant modifié) ; **aucun fichier `.vcad` P5 réel n'a été rouvert**.
- **Complexité** : 5 000 circuits, plan + bilan 31 ms (sonde T) ; 50 tableaux en cascade et 490 circuits, bilan + plan + unifilaire 34 ms (sonde P5).

## Non vérifié

- Ouverture d'un vrai fichier projet P5 par la couche Infrastructure (voir ci-dessus).
- Rendu raster de l'unifilaire (m8 repose sur le calcul des ordonnées, pas sur un PNG).
- Suite de tests complète de la solution : seuls les filtres `Power`, `SingleLine` et `PowerIntegrity` ont été lancés.

---

## Suites données (2026-11-13, architecte)

Spec `docs/specs/phase-7-power-sld.md` et ADR-0009 (§ 5, 6, 7, conséquences, alternatives) mis à jour.

| Point | Suite | Test |
|---|---|---|
| **B1** | Corrigé. Règle retenue : **majorant** — un circuit sans phase compte son Ib sur L1, L2 et L3 (pire cas), dans l'Ib du tableau, des départs amont et des surcharges ; nouvelle anomalie `ProvisionalCurrent` sur le tableau, sur chaque départ amont et sur chaque tableau amont ; `PhaseImbalance` suspendu tant qu'un courant est provisoire. Répartition « / 3 » rejetée (sous-estime). En-tête d'unifilaire : « Ib … (provisoire : circuits sans phase) ». | `PowerBalanceTests.Unassigned_circuits_count_as_a_majorant_on_every_phase_up_to_the_supply_feeder` (sonde P2 : TD 120 A, Q1 120 A, `BoardOverload`, `CircuitOverload`, plus de fausse alerte de déséquilibre) |
| **M1** | Corrigé. P et Q reportés ; courants d'un départ tri ramenés à la tension amont (× U aval / U amont ; tableau aval mono : Ib × V aval / V amont sur les trois phases, phase inconnue) ; `SupplyMismatch` (phases ou tension à > 2 %) ; départ mono/bi inchangé (S / tension amont) mais signalé. | `Feeder_current_is_brought_back_to_the_upstream_voltage_and_mismatches_are_flagged` (TD 230 V 10 kW sous TGBT 400 V → 14,434 A ; mono sous tri ; mono → tri) |
| **M2** | Corrigé. Optimum exact (séparation-évaluation) jusqu'à 12 affectables ; au-delà LPT + recherche locale (déplacements / échanges). Objectif : max, puis Σ carrés. Déterministe, idempotent, verrous respectés. Conséquence : la répartition dorée du TD de 12 circuits change (même max, répartition plus resserrée). | `Balancer_reaches_the_optimum_where_greedy_lpt_does_not` (5-5-4-4-3-3-3 → 0 % ; sonde Q → 52 A), `Local_search_beyond_the_exact_limit_improves_on_lpt` (14 circuits → optimum), propriétés `Balancer_matches_the_exhaustive_optimum_up_to_10_circuits`, `Local_search_beyond_12_circuits_is_never_worse_than_lpt` |
| m1 | Corrigé : sans protection, câble et charge remontés de 20 mm, câble.1 sur la barre ; plus de trait. Le test ne filtre plus la réserve. | `Generated_symbols_exist_in_the_library_and_chain_by_coincident_pins` |
| m2 | Corrigé : anomalie `VoltageMismatch` (tableau tri, \|U − √3·V\| > 2 % U), pas de refus. | `Feeder_current_…` (fin) |
| m3 | Corrigé : index paresseux O(1), exclu de l'égalité, remis à zéro par `with` ; `CircuitTable` l'utilise. | `Report_lookups_are_indexed_and_reset_by_with` |
| m4 | Corrigé : littéraux de la revue revérifiés à la main et figés (M1, M2, C12, ΣPu, P, Q, S, cos φ). Après équilibrage, les littéraux de la revue (répartition LPT) ne s'appliquent plus : nouveaux littéraux 44,806 / 44,249 / 44,374 A recalculés à la main ; déséquilibre 0,740 % inchangé (même max). | `Golden_td_circuit_values_follow_the_formulas`, `Golden_td_balancing_…` |
| m5 | Corrigé : `MidpointRounding.AwayFromZero` ; Ks à 3 décimales dans l'en-tête. | `Protection_and_breaking_texts` (0,125 → « 0,13 ») |
| m6 | Corrigé : « L1 » pour un mono sans phase sur tableau monophasé (table et unifilaire). | `Single_phase_board_shows_L1_for_a_circuit_without_phase` |
| m7 | Corrigé : « Alimenté par » lu sur le lien retenu par le bilan (`PowerModel.SupplyOf`). | `Upstream_text_uses_validated_links_and_long_designations_are_truncated` |
| m8 | Corrigé : `SingleLineOptions.MinHeight` = 265 mm (A4 paysage refusé) ; désignation tronquée « … » à la hauteur disponible. | idem + `Board_without_circuits_gets_one_page_and_options_are_validated` |
| m9 | Refusé ici (hors Domain : collage côté Application) ; consigne ajoutée à la spec (§ Reports, commandes Application). | — |
| m10 | Refusé dans `ProjectDocument` (le document n'exécute pas de générateur) ; la spec impose `RemoveCascade` + `SingleLineGenerator.Plan(…, id supprimé)` dans la même transaction. | comportement du plan déjà testé (`Regeneration_…`, fin) |
| m11 | Conservé (conforme à la spec) ; commentaire `À VALIDER par un électricien/BE` dans `CircuitTable` et note dans la spec. | — |
| m12 | Test ajouté (50 tableaux en cascade : bilan, équilibrage, unifilaire < 300 ms). Recalcul du bilan par `SingleLineGenerator.Plan` conservé (34 ms mesurés pour 50 tableaux) ; une surcharge acceptant un `PowerReport` sera ajoutée si la régénération groupée le justifie. | `Fifty_cascaded_boards_balance_and_regenerate_under_300_ms` |
