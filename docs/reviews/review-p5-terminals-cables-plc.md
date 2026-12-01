# Revue P5 : borniers, câbles, automates [CRITIQUE]

Relecteur indépendant (je n’ai écrit aucun des fichiers relus). Date : 2026-11-12.
Périmètre : `src/LammeCAD.Domain/Entities/ElectricalEntities.cs`, `src/LammeCAD.Domain/{Terminals,Cables,Plc}/**`, règles de composition de `src/LammeCAD.Application/Documents/ProjectDocument.cs`, tests `tests/LammeCAD.Domain.Tests/{Terminals,Cables,Plc}/**` et `tests/LammeCAD.Application.Tests/ElectricalIntegrityTests.cs`. Références : ADR-0002, 0004, 0006, `docs/specs/phase-5.md`.

Tests exécutés : Domain (filtre Terminals|Cables|Plc) 96/96 verts ; Application `ElectricalIntegrity` 27/27 verts.
Sondes jetables : `artifacts/review-p5/probe/` (console sur des copies des DLL Domain/Application ; `dotnet artifacts/review-p5/probe/bin/Debug/net8.0/probe.dll <inc|cores|quad|folio|plc|json|cascade|rt>`). Toutes les sorties citées ci-dessous en proviennent.

Bilan : **1 bloquant, 4 majeurs, 12 mineurs**.

---

## Bloquant

### B1. Listes de raccordement : câble/âme et extrémités faux dès qu’un potentiel a plus de deux broches
- **Fichiers** : `src/LammeCAD.Domain/Terminals/ConnectionLists.cs:236-249` (`Ctx.Row`) et `:136-140` (extrémités des âmes).
- **Scénario reproductible** (sonde `cores`) : borne X1:1, côté B (broche 2) en étoile : le fil w1 va vers Q1:1, le fil w2 vers Q2:1. Âme W1.1 sur w1, âme W2.2 sur w2. Résultat :
  ```
  [strip-row] B X1:1 -> Q1:1 cable=W1.1 BN
  [strip-row] B X1:1 -> Q2:1 cable=W1.1 BN     <- devrait être W2.2 BU
  [cable-row] W2 2 Q1:1 -> X1:1                 <- W2 va de X1:1 à Q2:1, pas à Q1:1
  ```
  `Row` prend la « première âme du potentiel coupé » pour **toutes** les cibles du côté, quel que soit le fil qui mène à la cible. Les extrémités d’une âme sont les première/dernière broches *par ordre alphabétique* de tout le potentiel coupé du fil, pas les extrémités du fil. Toute répartition (0 V/24 V distribué depuis une borne vers plusieurs appareils, jonctions) produit une liste de câblage fausse sans aucune anomalie. Le monteur raccorde le mauvais conducteur. La spec (§ Listes, « première et dernière par désignation ») porte le même défaut : c’est un défaut de spec, pas seulement d’implémentation.
- **Correction proposée** : calculer les cibles par **adjacence de fils** et non par appartenance au potentiel. Pour une broche p, parcourir le graphe fil/jonction du potentiel coupé depuis p jusqu’aux broches atteintes (en s’arrêtant aux broches) et mémoriser le(s) fil(s) traversé(s). L’âme d’une ligne (p, cible) est alors celle dont `Wire` est sur ce chemin. Les extrémités d’une âme sont les broches touchées par les deux bouts de **son** fil (`Wire.Points[0]`/`[^1]` résolus par le moteur de potentiels), sinon « » avec une anomalie. Ajouter le cas en étoile ci-dessus comme test doré (aujourd’hui, `GoldenX1` n’a que des potentiels à deux broches).

---

## Majeurs

### M1. Complexité cubique de `ConnectionLists.Build` sur un potentiel partagé (bornier de distribution, PE, 0 V)
- **Fichiers** : `ConnectionLists.cs:229-234` (`Targets` : toutes les broches du potentiel), `:236-243` (`Row` refait pour chaque ligne la liste des fils du potentiel et la concaténation des âmes : O(n) par ligne), `:103`.
- **Scénario** (sonde `quad`) : n bornes dont le côté A est relié par des fils en chaîne (barrette de distribution) :
  ```
  n=250  rows=62 250   build=1 982 ms    textes du folio = 0,47 M caractères
  n=500  rows=249 500  build=13 517 ms
  n=1000 rows=999 000  build=111 248 ms  textes du folio = 7,9 M caractères
  ```
  Le temps est multiplié par environ 8 quand n double, soit O(n³) : n² lignes × O(n) par ligne. Dès 250 bornes sur un même potentiel, l’interface gèle 2 s. Le folio généré contient des textes de plusieurs milliers de caractères (« to.a » = jointure des 999 désignations). Le test de performance `TerminalPerformanceTests.Big()` ne couvre pas ce cas : chaque potentiel n’y a que deux broches, ce qui rend la mesure « listes 72 ms » trompeuse.
- **Correction** : la correction de B1 (cibles par adjacence de fils) ramène le nombre de lignes à O(fils). En plus, mettre en cache par broche (`Dictionary<NodeRef, (number, wires, core)>`) ce que `Row` recalcule. Ajouter au test de performance un bornier de 1 000 bornes sur un potentiel commun.

### M2. Le générateur de folios peut supprimer un folio **utilisateur** et son contenu
- **Fichier** : `src/LammeCAD.Domain/Terminals/GeneratedFolios.cs:93-96` (`PageBuilder.Diff`). Le comportement est partagé avec `PlcIoFolioGenerator`.
- **Scénario** (sonde `folio`) : l’utilisateur crée un folio « Notes » (numéro 50) et y place une entité dont le calque est `gen.terminal.<strip>` (copie d’un texte généré : le calque est conservé, ou choix du calque dans la liste). Régénération : `copyRemoved=True userFolioRemoved=True`. Le texte **et le folio utilisateur** sont supprimés. Le critère « folio ne contenant que des entités du calque » ne vérifie pas que le folio a été généré.
- **Correction** : ne retirer que les folios dont l’Id est un Id dérivé du propriétaire (`DerivedId.Of(owner, $"folio/{k}")`, k = 1 … nombre de pages existantes, ou test de l’appartenance à l’ensemble des Id dérivés possibles via un balayage borné), et ne retirer les entités du calque que si leur `FolioId` est un folio généré. Une entité du calque posée sur un folio utilisateur doit être ignorée (ou signalée).

### M3. Régénérer écrase les propriétés du folio généré saisies par l’utilisateur (indice de révision, grille, titre)
- **Fichiers** : `GeneratedFolios.cs:60` (`new Folio { … }` avec valeurs par défaut) et `:82` (seul `Number` est repris de l’existant).
- **Scénario** (sonde `folio`) : l’utilisateur met `Revision = "B"`, `Columns = 12` et un titre client sur le folio de bornier, puis régénère. `Updated` contient `rev=[] cols=20 title=Bornier X1 - page 1/1`. L’indice de révision du cartouche est perdu à chaque régénération. L’ADR § 30 n’annonce de perte que pour les *entités générées*, pas pour le folio.
- **Correction** : pour un folio existant, partir de l’existant et ne fixer que les champs possédés par le générateur : `ex with { Name, Kind, Width, Height }` (et `Title` seulement s’il est encore égal à l’ancien titre généré). Ajouter un test « révision conservée après régénération ».

### M4. Les tests de performance et dorés ne testent pas les topologies qui cassent
- **Fichiers** : `tests/LammeCAD.Domain.Tests/Terminals/TerminalPerformanceTests.cs:29-44`, `ElecKit.GoldenX1` (`tests/LammeCAD.Domain.Tests/Terminals/ElecKit.cs:53-87`), `TerminalPropertyTests.Scenario`.
- **Constat** : tous les potentiels ont au plus deux broches utiles. Aucun test n’a deux âmes sur un même côté de borne, ni un potentiel partagé par plusieurs bornes ou appareils. B1 et M1 passent donc inaperçus alors que la spec revendique « listes 72 ms » et des listes A/B dorées.
- **Correction** : ajouter (a) le cas doré en étoile de B1, (b) un bornier de distribution de 1 000 bornes sur un même potentiel au test de performance, (c) dans le générateur FsCheck, des fils entre bornes voisines (potentiels à plus de deux broches) et des âmes affectées aléatoirement.

---

## Mineurs

1. **Débordement de la pagination pour une hauteur de folio extrême** : `GeneratedFolios.cs:10` et `TerminalStripFolioGenerator.cs:135` (même calcul dans `IoTable.cs:94`). Avec `GeneratedFolioOptions(Height: 1e12)` ou `1e300`, on obtient `IndexOutOfRangeException` (sonde `folio`) : `RowsPerPage` sature à `int.MaxValue` et `lines.Count + perPage - 1` déborde. Correction : borner `Height`/`Width` (≤ 10 000 mm) dans `Validate`, ou calculer `pages` en `long`.
2. **`PlcAddressFormat.Error()` admet des gabarits ambigus** : `ElectricalEntities.cs:116-132`. `("{N}", " {N}", "W{B}", " W{B}")` est accepté. Les adresses DI et DO ne diffèrent que par un espace, puis sont comparées après `Trim` : 16 `DuplicateAddress` sur une carte 8DI/8DO (sonde `plc`). De même, `I{B}{b}` avec `BitsPerByte = 16` est accepté et produit des collisions entre cartes (12 doublons). L’invariant 2 de la spec (« adresses distinctes sans verrou ») est violé par un format jugé valide. Correction : refuser les espaces en tête/fin et les caractères de contrôle ; exiger un séparateur non numérique entre `{B}` et `{b}` ; exiger des préfixes littéraux distincts pour les quatre gabarits.
3. **`PlcAddressing.Format` public non gardé** : `PlcAddressing.cs:73-81`. `AnalogBytes = 0` lève `DivideByZeroException` ; un octet ou un bit négatif donne `%IX-3.-1`. Correction : `ArgumentException` si `f.Error() != null`, `byteAddress < 0` ou `bit` hors [0, bpb).
4. **`lammecad-plc/1` : `format` absent accepté** : `PlcTemplates.cs:166` (valeur par défaut = `FormatName`) et `:211`. `{"modules":[…]}` sans `format` est accepté (sonde `json`), contre la règle « `format` exact ». Correction : défaut `Format = ""` (ou `required`).
5. **`lammecad-plc/1` : type combiné accepté** : `PlcTemplates.cs:191`. `"type": "AI, DO"` est lu comme `AO` (OU binaire de `JsonStringEnumConverter`, sans erreur). Même effet dans `DomainJson` : `"Kind":"Fuse, Diode"` donne `Other` (sonde `rt`). Correction : convertisseur strict (`Enum.TryParse` sans virgule, ou liste blanche des noms).
6. **`lammecad-plc/1` : aucune borne globale** : un fichier de 7,2 Mo décrivant 4 096 cartes × 262 144 voies (1,07 milliard de voies) est accepté en 447 ms. `Instantiate` crée 262 144 `IoPoint` pour une seule carte (sonde `json`). Correction : borner le total de voies par carte (par ex. ≤ 4 096) et la taille du texte en entrée (`Parse` : refuser > 1-2 Mo avant désérialisation).
7. **Canal sans borne supérieure dans une carte sans bloc** : `ProjectDocument.cs:390` et `PlcAddressing.cs:121-123`. Une voie AI au canal `int.MaxValue` sur une carte sans bloc pousse le curseur au-delà de `int` : la voie **et toutes les cartes suivantes** deviennent `Unaddressed` sans cause explicite (sonde `plc`, `bigchannel`). Correction : `Channel ≤ 262 143` (64 × 4 096) dans le document, et anomalie dédiée quand l’octet dépasse `int`.
8. **`CableCheck.WireSection` lit des nombres tronqués** : `CableCheck.cs:157`. « 1.5555 mm² » donne 5555, « 12345mm² » donne 2345 (sonde `cores`), d’où un faux `SectionMismatch`. Correction : `(?<![\d.,])` en tête du motif et `(?![\d])` après la partie décimale.
9. **Âme affectée deux fois par extrémité non détectée ; âmes manquantes non signalées** : `CableCheck.cs:96, 122` (uniquement par `Wire`), `:98-110`. Deux âmes (W1.2, W2.1) avec `From = Q1:1` : aucune anomalie. Un câble `CoreCount = 7` sans aucune âme : aucune anomalie (sonde `cores`). Correction : `CoreAssignedTwice` aussi sur (Symbol, Pin) de `From`/`To` ; nouvelle anomalie `CoresMissing` (nombre d’âmes < `CoreCount`), au moins en information.
10. **Extrémité d’âme `Pin = ""` vers une borne désignée « ? »** : `ConnectionLists.cs:133-134, 214-219`. Une âme `From = SymbolLink(symbole de X1:1, "")` est listée `?` au lieu de `X1:1`, et n’est jamais rattachée à la ligne de borne (`_coresByPin` est indexé par broche exacte). Correction : résoudre `From`/`To` par `Links.Resolve` (groupe de broches) avant de désigner et d’indexer.
11. **Noms de niveaux en double non signalés** : `TerminalNumbering.cs:124-135` et `Check` (`:190-206`). Des niveaux nommés « 1 », « 1 » donnent deux désignations `X1:1.1` (sonde `inc` : `levels 1,1,9,10`, `Check` vide). Correction : anomalie `DuplicateLevelName` dans `Check`.
12. **`RemoveCascade` en O(cartes × entités)** : `ProjectDocument.cs:419-426, 518-519`. La suppression d’un automate de 800 cartes dans un projet de 33 600 entités prend 1,6 s (deux balayages complets par carte : `ChildrenOf` dans `RemoveCascade` puis dans `Remove`). C’est accepté par l’ADR (« opération rare ») ; à indexer par parent si la suppression d’automates ou de borniers volumineux devient courante. Undo/redo après cascade : exacts (sonde `cascade`).

---

## Vérifié et trouvé correct
- **Numérotation** : déterministe et indépendante de l’ordre d’insertion (tri total terminé par `Id`, aucun usage de l’ordre du dictionnaire), idempotente. Les numéros verrouillés sont sautés (`locked-skip` → 1, 3) ; les verrous en double sont signalés et non modifiés. `Increment` donne « 09 » → « 10 », « Z » → « AA », « zz » → « aaa », « X- » → « X-2 », « 99 » → « 100 », en `BigInteger` (pas de débordement). L’injectivité de la suite est vérifiée par les cas. Les bornes réservées sont numérotées.
- **Ponts** : une seule borne, niveaux différents, PE/non-PE, chevauchement et imbrication sont signalés ; un pont entaillé est admis ; `BridgeJoinsPotentials` ignore les niveaux non câblés.
- **Côtés A/B** par potentiels coupés : le catalogue préfixé ne touche que les symboles de bornes rattachés ; les bornes multi-niveaux (symbole double) donnent des côtés corrects ; `SymbolLinkedTwice` fonctionne sur un recouvrement partiel de groupes.
- **Couleurs** : `gn/ye`, `YE-GN` et `bk bn` sont normalisés ; `vert`, `GNGN` et `///` sont invalides. Séquences HD 308 conformes à la spec, avec `Source` et la mention « À VALIDER ».
- **Folios générés** : Id SHA-256 → GUID v8 stables (version et variante correctes). Diff idempotent. Le plan s’applique **dans `ProjectDocument`** dans l’ordre Removed → Added → Updated sans violer aucune règle, pour la croissance (1 → 3 pages), la réduction (3 → 1 page) et la suppression du bornier ; le replanning est vide à chaque étape ; l’undo restaure l’état exact (sonde `folio`). Le contenu utilisateur posé sur un folio généré (autre calque) est conservé, et ce folio n’est pas supprimé.
- **Adressage** : TOR puis ANA contigus par zone ; débuts imposés ; `ModuleOverlap` sur la seconde carte ; une adresse verrouillée en collision est signalée (15 `DuplicateAddress` attendus) ; idempotent ; arithmétique en `long` avec repli « » au-delà de `int` ; pas d’injection de format possible (`Replace` ordinal, aucun `string.Format`).
- **`lammecad-plc/1`** : JSON tronqué, racine tableau ou nulle, profondeur > 64, `count` flottant ou en chaîne, type entier (`"1"`), clé absente, carte ou bloc nul, `bitsPerByte` négatif, gabarit nul, propriété `Format` en double : tous donnent une `JsonException` lisible.
- **Intégrité du document** : existence du parent à l’ajout, à la mise à jour et au chargement (chargement indépendant de l’ordre : tout est indexé avant validation) ; `Remove` d’un parent avec enfants refusé ; cascade récursive à profondeur 3 sans cycle possible (types de parent et d’enfant disjoints) ; undo/redo de la cascade exacts.
- **Sérialisation** : aller-retour `DomainJson` exact pour les 7 entités (y compris `IoModule` sans bloc, débuts nuls, liens `Pin` vide). Rétrocompatibilité P4 : stockage générique par `$kind`, aucun schéma SQLite à migrer ; un `Terminal` sans `Levels` prend un niveau par défaut.
- **Performance** des scénarios de la spec (potentiels à deux broches) : conforme aux mesures annoncées (tests verts).

---

## Suites données

Corrections par l’architecte, 2026-11-12. Chaque point corrigé a un test de non-régression **vérifié rouge sur l’ancien code** (28 tests rouges avant correction, verts après). Spec `docs/specs/phase-5.md` et ADR-0006 (§ 7 et § 11, révisions datées) mis à jour.

| Point | Suite | Test(s) |
|---|---|---|
| **B1** listes multi-appareils | **Corrigé.** Nouveau `Terminals/WireGraph.cs` (interne) : graphe fil–broche, fil–fil, broche–broche *dans* les potentiels coupés, mêmes règles géométriques et tolérance que le moteur ; deux fils qui s’arrêtent sur une même broche se rejoignent par la broche. Cibles = broches atteintes depuis la broche, arrêt à chaque broche (renvois traversés). Âme d’une ligne = celle du premier fil du chemin (depuis la broche) qui en porte une, ou d’extrémités explicites (broche, cible). Extrémités d’une âme = broches atteintes depuis chacun des deux bouts de **son** fil ; bout ouvert → « » + `CoreEndOpen`. La règle erronée de la spec (« toutes les broches du potentiel coupé », « première et dernière par désignation ») est remplacée. | `MultiDeviceConnectionTests.Star_*` (cas doré de la sonde `cores`), `Daisy_chained_*`, `Core_on_a_dangling_wire_end_is_reported` |
| **M1** complexité | **Corrigé.** O(entités + Σ cibles) ; index spatial par cellules le long des fils (fils longs en liste de rangée). Barrette en chaîne de 1 000 bornes : 1 998 lignes au lieu de 999 000 ; `Build` **111 s → 51 ms** (médiane de 5, isolé), folio 13 ms. Cas standard 1 000 bornes : 72 → 79 ms. Folio : 4 cibles par côté puis « … (+k) ». Limite documentée : un bus unique dérivé vers n broches reste n(n − 1) lignes (sémantique from-to). | `Shared_potential_of_1000_terminals_is_linear_and_under_300_ms`, `TerminalFolioTests.Many_targets_*` |
| **M2** folio utilisateur supprimé | **Corrigé.** Folio généré ⇔ Id = `DerivedId(propriétaire, folio/k)`, k ≤ nombre de folios (marque explicite, sans changer le schéma de `Folio`) ; seules les entités du calque posées sur un folio généré sont gérées. Limite : page générée isolée de rang > nombre de folios → conservée. | `TerminalFolioTests.User_folio_holding_an_entity_of_the_generated_layer_is_never_removed` |
| **M3** propriétés de folio écrasées | **Corrigé.** Folio existant : `ex with { Name, Kind, Width, Height }` ; `Title` réécrit seulement s’il est blanc ou de forme générée. Révision, grille, numéro, titre saisi conservés. | `Regeneration_keeps_revision_grid_and_custom_title_of_generated_folios` |
| **M4** tests aveugles | **Corrigé.** Cas dorés étoile / chaîne / extrémité `Pin` vide / bout ouvert / folio mixte ; perf « barrette partagée » 1 000 bornes ; FsCheck : fils en L entre bornes voisines et âmes aléatoires, nouvelle propriété « l’âme d’une ligne de bornier court entre ses extrémités » (fils sans dérivation en milieu). Classes de perf P5 en collection xUnit non parallèle. | `TerminalPropertyTests.Strip_row_core_runs_between_the_row_ends` (+ propriétés existantes sur le scénario enrichi) |
| m1 hauteur extrême | **Corrigé** (pas d’exception) : `RowsPerPage` borné, `PagesFor` sans débordement (bornier et E/S). | `Extreme_folio_height_paginates_without_exception` |
| m2 formats ambigus | **Corrigé** dans `PlcAddressFormat.Error()` : espaces en bord / caractères de contrôle, champs sans séparateur non numérique, préfixes littéraux égaux ou préfixe + chiffre. Préréglages et 9 modèles `assets/plc` toujours valides. | `PlcHardeningTests.Ambiguous_*`, `Shipped_presets_remain_valid` |
| m3 `Format` non gardé | **Corrigé** : `ArgumentException` (format invalide, octet < 0, bit ∉ [0, bpb)). | `Format_rejects_invalid_arguments_*` |
| m4 `format` absent | **Corrigé** : `[JsonRequired]` (le défaut reste pour les modèles construits en code). | `Hostile_template_files_are_rejected` |
| m5 type combiné | **Corrigé pour `lammecad-plc/1`** (convertisseur strict de `IoType`). **Écarté pour `DomainJson`** (`"Kind":"Fuse, Diode"`) : `Entities.cs` hors de mon périmètre ; à traiter avec un convertisseur d’énumération strict global (le `JsonStringEnumConverter` des options l’emporte sur un attribut de type). | idem |
| m6 bornes globales | **Corrigé** : texte ≤ 2 Mi caractères avant désérialisation, ≤ 4 096 voies au total par carte. | `Oversized_template_text_*`, `Hostile_*` |
| m7 canal géant | **Corrigé côté moteur** : canal > 262 143 (`PlcAddressing.MaxChannel`) → `ChannelOutOfRange`, exclu de la capacité (les cartes suivantes restent adressées). La borne côté `ProjectDocument` (Application) est **reportée** : hors périmètre, builder en cours sur Application. | `Huge_channel_on_a_module_without_blocks_*` |
| m8 regex de section | **Corrigé** : `(?<![\d.,])…(?![\d.,]?\d)`. | `Wire_section_is_read_from_the_wire_type` (« 1.5555 mm² », « 12345mm² ») |
| m9 âmes | **Âmes manquantes corrigé** : `CableIssueKind.CoresMissing` (indices absents listés). **Écarté** : `CoreAssignedTwice` sur une même extrémité `From`/`To` — deux conducteurs sous une même borne d’appareil est un câblage légitime (repiquage), contrairement à deux âmes sur un même fil. | `Missing_cores_are_reported_with_their_indices`, `Core_anomalies_are_reported` |
| m10 extrémité `Pin` vide | **Corrigé** : extrémités explicites résolues par groupe de broches (désignation et rattachement à la ligne de borne). | `Core_end_with_empty_pin_designates_the_terminal_and_reaches_its_row` |
| m11 noms de niveaux en double | **Corrigé** : `TerminalIssueKind.DuplicateLevelName`. | `Duplicate_level_names_are_reported` |
| m12 `RemoveCascade` O(cartes × entités) | **Écarté** : Application hors périmètre ; accepté par l’ADR (opération rare). | — |

API publique : aucune signature changée. Ajouts : `TerminalIssueKind.DuplicateLevelName`, `TerminalIssueKind.CoreEndOpen`, `CableIssueKind.CoresMissing`, `PlcAddressing.MaxChannel`, `PlcTemplateJson.MaxInputLength`. Changements de comportement : contenu des listes de raccordement (B1), `PlcAddressFormat.Error()` plus strict, `PlcAddressing.Format` lève sur entrée invalide, `PlcTemplateJson.Parse` exige `format`.

Note d’environnement : `PotentialPerformanceTests` (hors périmètre, seuil 300 ms) échoue par intermittence en suite Domain complète (325-340 ms sous charge parallèle), vert isolé ; à placer aussi dans une collection non parallèle.
