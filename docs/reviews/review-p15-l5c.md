# Revue [CRITIQUE] P15 / L5-c — import DXF ASCII (commit 0af5695)

Relecteur indépendant (n'a pas écrit le lot). Référentiel : spec 16 § 2 (I14, I20), § 5 (L5-c), § 9, § 11 ; ADR-0003, ADR-0018, ADR-0019 ; CLAUDE.md.
Tests exécutés (`--no-build`, filtre `Dxf`) : Domain 81/81, Application 13/13, Infrastructure 30/30, Rendering 3/3 — tous verts.
Sonde : `C:\Users\ADMINI~1\AppData\Local\Temp\claude\d2b8e1b882f12eac\f9bd36ac-0089-4a83-b95e-372ba3516060\scratchpad\l5c-review\Program.cs`
(console liée à `LammeCAD.Domain.dll` des tests ; `dotnet bin/Release/net8.0/l5cprobe.dll bomb|ignored|big|misc`).

**Bilan : 1 bloquant, 2 majeurs, 10 mineurs.**

## Bloquant

### B1 — Bombe d'expansion non bornée : blocs qui ne produisent rien, développés cellule par cellule (gel infini de l'application)
- `src/LammeCAD.Domain/Exchange/Dxf/DxfModel.cs:127-138` (`DxfExpansion.Walker`) ne borne que les **entités et points produits** : un bloc vide (ou ne contenant que des entités ignorées : `SPLINE`, `HATCH`, espace papier, `ATTRIB` invisibles, `INSERT` d'un bloc absent) vaut `(0, 0)` ; `cells × 0 = 0` passe toutes les bornes.
- `src/LammeCAD.Domain/Exchange/Dxf/DxfImportPlanner.cs:530-543` développe ensuite **chaque cellule** de chaque `MINSERT` récursivement (`for j … for i … Walk2`) : coût = produit des cellules, jusqu'à 1000^9 itérations (8 niveaux + `ENTITIES`), chacune avec 5 produits de matrices et un appel récursif.
- Scénario mesuré (fichier < 1 Kio : bloc `B0` vide ; `Bi` = `INSERT Bi-1` avec `70 = 1000` ; `ENTITIES` = 1 `LINE` + `INSERT Bk` 1000 cellules) : `DxfReader.Read` accepte en 0-9 ms ; `DxfImportPlanner.Plan` **toujours en cours après 20 s** dès 3 niveaux (10^9 cellules) ; à 9 niveaux, 10^27 : ne termine jamais.
- Effet : `DxfImportWindow` appelle `Preview` sur le fil de l'interface (`DxfImportWindow.cs:96,122`, `MainViewModel.DxfImport.cs:38`), sans annulation : LammeCAD est gelé, le travail non enregistré est perdu. Viole I14 et § 9 « toutes les bornes vérifiées avant allocation (expansion d'`INSERT` en saturation) » : la saturation existe mais ne compte pas le **travail**, seulement la production.
- Tests : X7/X8 ne couvrent que des blocs qui produisent (`L` contient une `LINE`) ; aucun test de temps borné.
- Correction proposée : dans `Walker`, compter aussi les **visites** : `visits += 1` par entité et `visits = Sat(visits + cells × (1 + b.Visits))` par `INSERT` (y compris bloc absent), refus au-delà d'une borne `MaxVisits` (p. ex. 1 000 000) ; ou, côté planificateur, ne pas développer un bloc dont `Ents == 0` (compter ses ignorés par multiplication, sans itérer). Ajouter un test X7 « 9 niveaux de `MINSERT` 1000 d'un bloc vide → refus en < 1 s » (et une variante bloc ne contenant que `SPLINE`). En défense en profondeur, exécuter `Preview`/`Replan` hors du fil d'interface ou avec un `CancellationToken`.

## Majeurs

### M1 — `IgnoredCounts` faux (multiplicatif) dans les blocs imbriqués et pour les blocs absents
- `DxfImportPlanner.cs:533,536,542` : `AddIgnored(block.Ignored, cells × mult)` est exécuté **à chaque passage**, et `Walk2` est rappelé pour **chaque cellule** avec `mult = cells × mult` : le multiplicateur est appliqué deux fois (une par itération réelle, une par `mult`). Même défaut pour `AddIgnored(ctx, "INSERT", mult)` (bloc absent).
- Mesuré : bloc `C` = 1 `SPLINE` + 1 `LINE` ; bloc `B` = `INSERT C` + `INSERT MISSING` ; `ENTITIES` = `INSERT B` 10 cellules → attendu `SPLINE = 10, INSERT = 10`, obtenu **`SPLINE = 100, INSERT = 100`** (formes = 10, correct). Avec n niveaux de 10 cellules, le facteur d'erreur est 10^(n−1).
- Effet : compteurs d'aperçu et journal (`ApplyDxfImport` → `p15.l5c.log.ignored`) faux, présentés comme exacts ; spec § 5.3 « Ignorées et comptées par type ». X2 ne teste que des ignorés au niveau `ENTITIES`.
- Correction : le développement visite déjà chaque instance ; compter 1 par instance visitée (supprimer `mult`, `AddIgnored(block.Ignored, 1)` dans la boucle par cellule, `"INSERT"` += 1), ou ne jamais itérer et tout multiplier (cohérent avec B1). Test : le scénario ci-dessus, et `INSERT` 2 niveaux × 3 cellules d'un bloc à 1 `HATCH` → `HATCH = 9`.

### M2 — Tests d'acceptation hostiles incomplets sur le planificateur (X7/X8)
- `tests/LammeCAD.Domain.Tests/Exchange/DxfReaderHostileTests.cs:84-142,229-269` : les fichiers adverses ne visent que `DxfReader` ; le planificateur n'est exercé que sur des mutations d'un petit fichier valide (`Sample`) sans blocs profonds. Aucun test ne borne le **temps** de `Plan` ni ne combine imbrication × tableaux × contenu vide/ignoré : c'est ce trou qui laisse passer B1 et M1.
- Correction : tests `Plan` sur modèles adverses (B1, M1) avec `Stopwatch` (< 2 s) ; étendre X8 à des mutations de la section `BLOCKS` (noms, `70/71`, `41/42` extrêmes).

## Mineurs

1. **Extrusion non vérifiée pour `ELLIPSE` et `MTEXT`** — `DxfReader.cs:401-417,507-530` : extrusion (1, 0, 0) acceptée et produite (sonde : 1 forme, 1 texte) ; spec § 5.3 : « Extrusion ≠ (0, 0, ±1) → ignorée et comptée ». Pour `ELLIPSE` à (0, 0, −1), le sens de parcours est aussi inversé (arc partiel du mauvais côté). Correction : `c.Extrusion()` comme pour `ARC` ; ignorer si 2, inverser le sens si 1.
2. **Fichier qui grossit pendant la lecture : troncature silencieuse** — `DxfFileSource.cs:25-34` : tampon `Length + 1` ; si le fichier grossit (< 32 Mio), `total == buffer.Length` et les `Length + 1` premiers octets sont rendus, alors que le commentaire (l. 10) annonce un refus. Le lecteur accepte une coupure entre `ENDSEC` et `EOF` (`EOF` facultatif, `DxfReader.cs:192`). Correction : si `total != info.Length` → refus « fichier modifié pendant la lecture ».
3. **Placement « échelle » : origine par défaut (0, 0) dans la fenêtre** — `DxfImportWindow.cs:34` : avec `y_folio = Origin.Y − y·s`, tout dessin à y > 0 tombe au-dessus de la feuille. Correction : origine par défaut (0, hauteur du folio cible), comme X1.
4. **Mode `Single`** — `DxfImportWindow.cs:35,112` : la même zone de texte sert au préfixe et au calque unique, défaut `DXF-` (calque nommé « DXF- ») ; `DxfImportPlanner.cs:344` : le calque unique n'a jamais de `LayerDefinition` et `NewLayerCount = 0` alors qu'un calque nouveau (implicite) apparaît. Correction : champ distinct (défaut « DXF ») ; compter les calques implicites nouveaux dans le résumé.
5. **Rechargement par nom de fichier seulement** — `DxfImportWindow.cs:80` : changer de dossier avec le même nom ne relit pas le fichier ; l'aperçu et « Importer » portent sur l'ancien. Correction : comparer le chemin complet normalisé.
6. **`%%nnn` non décodé** — `DxfStrings.cs:74` : `%%176` reste « %%176 » (sonde). Hors liste de la spec mais courant ; décoder ou noter le report dans PROGRESS.
7. **Identifiant de calque dérivé de `ToLowerInvariant` alors que l'unicité est `OrdinalIgnoreCase`** — `DxfImportPlanner.cs:349` vs `188-189` : deux noms distincts pour `OrdinalIgnoreCase` mais égaux en minuscules (cas Unicode, p. ex. « İ »/« i ») donneraient le même `DerivedId` → refus « collision d'identifiant : relancez l'aperçu » reproduit à chaque aperçu (non sondé). Correction : dériver de `ToUpperInvariant` ou d'un index.
8. **`ZOrder` : débordement** — `DxfImportPlanner.cs:254` : `Max(ZOrder) + 1 + k` déborde si un projet porte un `ZOrder` proche de `int.MaxValue` ; l'import passe sous l'existant. Correction : `checked` → refus, ou saturation.
9. **Copies mémoire** — `DxfFileSource.cs:25,34` puis `DxfReader.cs:32` (`data.ToArray()`) : jusqu'à 3 × 32 Mio pour un fichier maximal ; fichier lu en entier en mémoire (admis par « lu une fois », à documenter). Correction : pas de copie dans `Read` (surcharge `byte[]`), tampon exact.
10. **Nom de test trompeur** — `DxfReaderHostileTests.cs:93` `X7_deep_chain_of_100000_blocks…` construit 3 000 blocs. Renommer.

## Points vérifiés conformes
- Bornes du lecteur avant matérialisation : taille (source et `Read`), ligne ≤ 2049 sans allocation (sonde : 30 Mo sans saut de ligne refusés en 9 ms), code ∈ [0 ; 1071], nombres finis |v| ≤ 1e9, paires ≤ 4 M (sonde : 3,9 M paires lues en 286 ms), sommets vérifiés avant ajout, MTEXT ≤ 4096, calques ≤ 1000, entités brutes ≤ 200 000, `MINSERT` ≤ 1000 calculé en `long`, circularité et profondeur (mémo correct : `depth + height − 1`), comptes saturés à 2^40 ; 199 000 `LINE` refusées en 306 ms, sans troncature.
- Aucun `catch` générique : seul `DxfRefusal` (privé) est intercepté ; l'UI filtre par types.
- Signatures : DXF binaire et `AC10` détectés dans `DxfFileSource` et `DxfReader`, message conforme au § 7 ; PARITY et aide rédigées de façon générique.
- Décodage sans exception : UTF-8 → U+FFFD, Windows-1252 écrit à la main, `\U+` substitut → U+FFFD, C0/C1/bidi/largeur nulle retirés, NFC, `ANSI_1251` signalé.
- Planificateur pur, `Revision`, `StalePlanException`, une transaction nommée, refus = aucun `ChangeSet` (X5), rollback si une entité est refusée par `ProjectDocument`.
- I20 : seuls `Folio`, `LayerDefinition`, `GraphicShape`, `TextItem` (test `Only_graphics…`, X6) ; calque existant jamais modifié ; « 0 » et calques implicites existants réutilisés ; `VC_`/`gen.` (toute casse) préfixés `DXF-` ; `CheckName` → `DXF-<n>` ; fusion de casse signalée (sonde).
- Placement « ajuster » : bbox vide → refus ; bbox dégénérée sans division par zéro ; échelle/position non finies refusées ; coordonnées > 1e9 mm après placement refusées (sonde : `INSERT` 1e9 × 1e9 imbriqués ramenés à la feuille en Fit).
- Aucun DXF tiers versionné (fichiers d'essai générés par `tests/_shared/DxfKit.cs`).

## Traité / non traité (correctif « fix(p14): corrige les défauts de la revue L5-c »)

Traité :
- B1 : `DxfExpansion` compte aussi les visites (1 par entité, `cells × (1 + visites du bloc)` par INSERT, blocs absents et vides compris) ; refus au-delà de `DxfLimits.MaxVisits` = 1 000 000, sans troncature. Tests sur `DxfImportPlanner.Plan` (`DxfImportPlannerTests`) : 3 et 7 niveaux de MINSERT 1000 d'un bloc vide, bloc à `SPLINE` seul, bloc absent, tous < 2 s. Le fil d'interface n'est pas déchargé (défense en profondeur non faite : la borne de travail suffit désormais, Plan < 1 s).
- M1 : `mult` supprimé ; ignorés comptés une fois par instance réellement parcourue (tests : SPLINE = 10 / INSERT = 10, HATCH = 9).
- M2 : tests X7 sur `Plan` avec chronomètre ; X8 étendu à des modèles à blocs imbriqués mutés (comptes `int.MinValue`…`int.MaxValue`, espacements extrêmes, noms vides/longs).
- Mineur 1 : extrusion des `ELLIPSE` et `MTEXT` (≠ (0, 0, ±1) → ignorée et comptée ; −Z → `FlipX`, le planificateur applique le miroir objet).
- Mineur 2 : `DxfFileSource` : tampon exact `Length`, refus « fichier modifié pendant la lecture » si la taille lue diffère ou si des octets restent (pas de test : la croissance concurrente n'est pas injectable).
- Mineur 10 : test renommé (`…3000_blocks…`).

Non traité (reportés) : mineurs 3 (origine par défaut de la fenêtre), 4 (champ distinct du calque unique, calques implicites comptés), 5 (rechargement par chemin complet), 6 (`%%nnn`), 7 (`ToLowerInvariant` du calque dérivé), 8 (`ZOrder` saturé), 9 (copies mémoire).
