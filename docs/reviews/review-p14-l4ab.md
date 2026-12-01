# Revue indépendante [CRITIQUE] — P14 L4-a (modèles de projet, propriétés) et L4-b (cartouche)

Relecteur : `reviewer` (n'a écrit aucun des deux lots). Date : 2026-11-21. HEAD relu : `2ac16a6`.
Commits relus : `98eb63b` (L4-a), `feab915`, `137c7dd`, `8109312` (L4-b).
Références : `docs/specs/15-projet-cartouche-blocs-calques.md` § 2-4 et § 8, ADR-0003, ADR-0018 § 2-4, `CLAUDE.md`.

## Vérifications exécutées

- Tests ciblés (`--no-build`, binaires à jour sur HEAD) : Domain 73/73, Application 25/25, Infrastructure 23/23, Rendering 4/4, UI 16/16 (filtres `TitleBlock|ProjectTemplate|ProjectProperties`, `TitleBlockCommandsUiTests|ProjectCommandsUiTests`). Tout est vert.
- Sonde hors dépôt (console liée aux DLL compilées, dossier scratch) :
  - `ProjectDocument.ValidateWhole` / `Load` avec une seconde `TitleBlockDefinition` dont `Template` ou `Template.Id` est nul : **`NullReferenceException`** (voir B-1). Reproduit aussi par JSON (`"Template": null`, puis `DomainJson.Deserialize`, puis `Load`).
  - `TitleBlocks.TryDecode` : 1 342 mutations structurelles (null, [], {}, 1e309, -1, "", [null], true, 99999999999, "NaN", tableau de profondeur 18, injectés à chaque valeur) et 20 000 mutations de 1 à 3 octets : 0 exception non gérée. Le codec tient.
  - `ValidateWhole` avec N définitions de cartouche : 5 000 en 0,8 s ; 20 000 (environ 3,7 Mo de JSON) en 11,4 s. Le coût est quadratique (voir M-1).
  - Un `Folio` sans propriété ne contient pas `Properties` en JSON : les octets d'un projet P13 restent inchangés. `8109312` est correct, car `ValueMap` est une `struct` dont `default` est égal à `Empty`.
  - `Resolve(info, folio, defs)` : la résolution écran (`SceneRenderer.cs:363`) et papier/PDF/DXF/impression (`PrintService.cs:239`, puis `DrawingInputs`, puis `FolioDrawingBuilder.cs:65`) passent par la même fonction. Aucun autre appelant ne construit de `DrawingInputs`. Conforme.

Points conformes, contrôlés et non repris plus bas :
- écriture atomique des `.vcadt` (`SqliteFile.AtomicWrite`, temporaire dans le même dossier, test A4) ;
- lecture des modèles uniquement par `OpenReadOnly`, avec taille bornée avant ouverture ;
- identifiant de fichier `^[a-z0-9-]{1,48}$` : pas de traversée de chemin dans `Load`/`Delete` ;
- document courant intact pendant `Save`, et refus pendant une transaction ;
- clés `Settings` étrangères préservées ; `Standard`/`Language` hors liste conservés (I16) ;
- plans avec `Revision` et `StalePlanException` (propriétés et cartouches) ; une transaction nommée par opération ; refus = aucun `ChangeSet` ;
- variables résolues par simple lecture de table : pas d'expansion récursive ni d'interpolation, donc pas d'injection ;
- texte DXF échappé (`DxfExport.Escape`) ;
- export `.vtb` atomique (`AtomicFileWriter`), taille de l'import contrôlée avant lecture ;
- « À VALIDER » et `Source` sur les modèles intégrés (`ProjectTemplate.cs:16`, ADR-0018) ;
- aucune mutation hors `Transaction`.

## Bilan : 1 bloquant, 2 majeurs, 12 mineurs

---

## Bloquant

### B-1 — Fichier projet hostile : `NullReferenceException` à la validation d'une `TitleBlockDefinition` (I14 violé, plantage du CLI)
- **Fichier** : `src/LammeCAD.Application/Documents/ProjectDocument.cs:364`
  ```csharp
  if (_store.Values.Any(v => v is TitleBlockDefinition o && o.Id != tb.Id && o.Template.Id.Equals(tb.Template.Id, StringComparison.OrdinalIgnoreCase)))
  ```
- **Scénario** : un `.vcad` (ou un `.vcadt`, ou une révision restaurée) contient deux `TitleBlockDefinition` : A est valide ; B a `"Template": null` (accepté par `DomainJson` malgré `required`) ou un `Template.Id` nul. `ValidateWhole` charge d'abord tout dans `staged`, puis valide A. Le prédicat `Any` lit alors `o.Template.Id` sur B, qui n'est pas encore validée : `NullReferenceException`. Or le filtre de `ValidateWhole` (l. 132) n'intercepte que `InvalidOperationException`/`ArgumentException`, et `ProjectStore.OpenProject` (l. 274) ne convertit que `InvalidDataException`. La NRE sort donc brute de `OpenProject`/`OpenReadOnly`, au lieu d'une `ProjectCorruptedException`.
  - CLI : `CliCommon.cs:34` filtre une liste fermée de types. La NRE n'y figure pas : `lammecad` plante avec une trace de pile au lieu de sortir avec le code « entrée ».
  - `AutosaveManager.cs:125` (liste de récupération) et la restauration de sauvegarde (`MainViewModel.Files.cs:224`, filtre `Io(ex)`) : même chose, l'exception remonte jusqu'au gestionnaire global.
  - Reproduit par la sonde : les deux variantes, et par JSON puis `Load`.
- **Pourquoi bloquant** : I14 (« jamais d'exception non gérée ») est un critère d'acceptation explicite de ce lot [CRITIQUE], et le défaut est introduit par L4-b. Le test de mutation `.vcadt` (200 × 50 octets aléatoires) ne peut pas le détecter : ces mutations cassent `integrity_check` ou le JSON, jamais sa sémantique.
- **Correction** :
  1. Comparer sans déréférencer d'entité non validée : `o.Template?.Id is { } oid && tb.Template.Id is { } id && oid.Equals(id, …)`. Mieux : sortir le contrôle d'unicité de `ValidateCore` et le faire une seule fois dans `ValidateWhole`, après la validation entité par entité (voir M-1).
  2. Défense en profondeur : `ValidateWhole` convertit toute exception de validation en `InvalidDataException` (sauf OOM).
  3. Tests : `Load` avec `Template = null`, puis avec `Template.Id = null` sur la seconde définition, doit lever `InvalidDataException` ; `OpenProject` sur un fichier forgé doit lever `ProjectCorruptedException`.

## Majeurs

### M-1 — Unicité des définitions de cartouche en O(n²), sans plafond : déni de service à l'ouverture
- **Fichier** : `src/LammeCAD.Application/Documents/ProjectDocument.cs:364` (même ligne que B-1). Aucune borne sur le nombre de `TitleBlockDefinition`.
- **Scénario** : un `.vcad`/`.vcadt` forgé avec 20 000 définitions (environ 3,7 Mo, bien sous `MaxFileBytes` et `MaxReadOnlyEntities`) demande 11,4 s rien que pour `ValidateWhole` (mesuré). La croissance est quadratique : 100 000 définitions (environ 18 Mo) prendraient environ 5 min. Chemins touchés :
  - `file.open` ;
  - `ProjectTemplateStore.List()`, qui ouvre **chaque** modèle, donc à chaque ouverture des dialogues « Nouveau projet depuis un modèle », « Enregistrer comme modèle » (via `FindByName`) et « Supprimer un modèle » ;
  - le CLI et la récupération.

  Le thread de l'interface est bloqué : l'application est figée.
- **Correction** : contrôle d'unicité par `HashSet<string>(StringComparer.OrdinalIgnoreCase)` dans `ValidateWhole` ; à l'édition (`Validate`), un seul parcours. Plafonner le nombre de définitions, par exemple `MaxDefinitions = 1 000` (cohérent avec `LayerTable.MaxLayers`), vérifié au chargement et à l'import. Ajouter un test de performance borné, par exemple 5 000 définitions validées en moins de 200 ms.

### M-2 — Tests « images inchangées » et B4 tautologiques : la compatibilité visuelle n'est pas démontrée
- **Fichiers** : `tests/LammeCAD.Rendering.Tests/TitleBlockRenderTests.cs:89-99` (B7) ; `tests/LammeCAD.Domain.Tests/Drawing/TitleBlockCodecTests.cs:125` (`accepted.Should().BeGreaterThanOrEqualTo(0)`) ; `tests/LammeCAD.Application.Tests/TitleBlockServiceTests.cs:202` (B7 sans fichier).
- **Scénario** :
  - B7 (Rendering) compare deux rendus produits par le **nouveau** code : projet à un folio contre projet à deux folios. Si ce lot dégradait le cartouche standard (par exemple un nouveau champ qui écraserait une valeur existante dans `Fields`), les deux images seraient fausses mais identiques, et le test resterait vert.
  - Aucune image de référence versionnée ne couvre la zone du cartouche : `references/` ne contient que `multiline-text.png` et `layout-g2-plate-1-5.png`.
  - B7 (Application) ne relit pas un fichier P13 : il construit des entités en mémoire.
  - L'assertion finale de B4 est toujours vraie ; le test ne vaut que par l'absence d'exception.

  Exigence de la spec (§ 1 et § 4.5 B7) : « images de référence existantes inchangées octet pour octet » et « fichier P13 rechargé à l'identique ».
- **Correction** :
  - Versionner une image de référence des cartouches `standard` et `extended`, produite sur le commit qui précède L4-b (`feab915^`) avec `LAMMECAD_UPDATE_REFERENCES=1`, puis la comparer octet pour octet.
  - Ajouter une fixture : un fichier `.vcad` P13 versionné, rouvert par `ProjectStore.OpenProject`. Comparer les entités (records) et les octets réécrits.
  - Pour B4, compter les refus et vérifier explicitement qu'aucune exception n'est levée.

## Mineurs

1. **`ProjectTemplateStore.List()` ouvre entièrement chaque modèle** — `src/LammeCAD.Infrastructure/Projects/ProjectTemplateStore.cs:54-62, 85`. `List()` traite jusqu'à 500 fichiers d'au plus 2 Go chacun. Pour chacun, `OpenReadOnly(snapshot)` copie le fichier dans `%TEMP%`, puis charge et valide toutes les entités, uniquement pour afficher un nom. `FindByName` relance `List()` dans `Save`. Même après la correction de M-1, cela reste lent. Proposition : une borne propre aux modèles (par exemple 64 Mio) via `MaxFileBytes`, et la lecture de `meta` (kind, nom) **avant** la lecture complète. Un fichier qui n'est pas un modèle serait alors refusé sans être lu en entier.
2. **Méta et entités lues sur deux états du fichier** — `ProjectTemplateStore.cs:85-86`. `OpenReadOnly` lit une copie instantanée, puis `ReadMeta` relit le fichier réel, sans `integrity_check`. Une écriture concurrente entre les deux mélange deux versions. Proposition : lire la méta dans la même copie (API interne de `ProjectStore`), ou relire `kind` avant et après la lecture.
3. **Modèle utilisateur portant l'identifiant d'un modèle intégré** — `MainViewModel.Project.cs:52-56` et `ProjectTemplateStore.List()`. Un fichier `iec-a3.vcadt` déposé à la main apparaît dans la liste, mais `TemplateEntities("iec-a3")` renvoie le modèle intégré ; et « Supprimer » efface le fichier utilisateur. Proposition : omettre de `List()`, avec un avertissement, tout identifiant réservé.
4. **Exceptions non filtrées dans `RunProject`** — `MainViewModel.Project.cs:38`. `SqliteException` (disque plein pendant `WriteAtomic`) et `ProjectCorruptedException` (`CheckIntegrity` du temporaire) ne sont pas interceptées : elles finissent dans le gestionnaire global (`App.xaml.cs:13`). Or I13 demande « jamais d'exception brute vers l'UI ». Proposition : ajouter ces deux types au filtre.
5. **Plan des propriétés : `ChangeSet` parasite** — `src/LammeCAD.Domain/Projects/ProjectProperties.cs:44, 57, 68`. `Name`, `Client`, `Job` et les valeurs `ProjectKeys` sont rognés. Prenons un projet lu avec `Name = " X "` ou `defaults.folio.width = " 594"`, puis validé dans le dialogue sans aucun changement : on obtient une étape d'annulation, alors que la spec (§ 3.3) exige « plan identique → aucun ChangeSet ». De même, une valeur illisible lue d'un fichier (cas A7, `"abc"`) bloque **tout** enregistrement du dialogue tant que l'utilisateur ne l'a pas vidée. Proposition : ne rogner et ne contrôler que les champs modifiés par rapport à `current`, comme pour `Standard`/`Language`.
6. **Variables projet non bornées au chargement** — `src/LammeCAD.Domain/Drawing/TitleBlock.cs:126`. `Fields` expose toutes les clés `var.*` de `ProjectInfo.Settings`. Or `ProjectDocument` ne valide que celles de `Folio.Properties` (l. 356), pas celles du projet. Une valeur de 5 Mo, ou contenant des caractères de contrôle, lue d'un fichier, est dessinée telle quelle dans une cellule `MaxChars = 0` (sonde : acceptée). La règle « valeur ≤ 256, sans contrôle » (§ 4.3) n'est donc garantie qu'à la saisie. Proposition : dans `Fields`, ignorer toute variable non conforme à `IsVariableName`/`IsVariableValue`, ou la tronquer à 256 avec `Fit`.
7. **Identifiant inconnu non signalé, puis écrasé par la mise en page** — `src/LammeCAD.UI/OutputWindows.cs:121, 163`.
   - Un `titleblock.template` de projet inconnu (définition supprimée puis annulée, fichier d'une autre version) s'affiche comme « standard ». Valider la mise en page, même pour changer une marge, réécrit alors `standard` sans aucun message (la transaction reste annulable).
   - Le dialogue d'affectation (`MainViewModel.TitleBlock.cs:52-61`) pré-sélectionne cette valeur hors liste, ce qui donne une erreur générique « choix invalide » au lieu du signalement demandé (§ 4.3 « signalé dans le dialogue d'affectation »).
   - `choices.Contains` est sensible à la casse : « EXTENDED » écrit à la main est refusé.

   Proposition : afficher « inconnu : X », et ne pas écrire `SettingTemplate` s'il n'a pas changé.
8. **Import : nom dérivé du nom de fichier** — `MainViewModel.TitleBlock.cs:103`. Un fichier valide dont le nom dépasse 128 caractères est refusé (« nom de cartouche : 128 caractères au plus »), alors que le gabarit est correct. Par ailleurs, entre `FileInfo.Length` et `File.ReadAllBytes`, rien n'empêche que le fichier soit remplacé par un plus gros : la lecture n'est pas bornée. Proposition : tronquer le nom proposé ; lire par flux au plus `MaxBytes + 1` octets.
9. **Caractères de format Unicode acceptés** — `IsVariableValue`, libellés, noms. `char.IsControl` ne couvre pas la catégorie Cf (U+202E, U+200B…). Une variable contenant un caractère d'inversion de sens peut maquiller un repère ou un numéro de plan à l'impression. Proposition : refuser aussi `UnicodeCategory.Format` (règle à aligner sur tout le projet).
10. **Écarts d'API non consignés** — la spec (§ 4.1) nomme `PrintService.SetFolioTitleBlock`, `SetVariables`, `ImportTitleBlock` et `DeleteTitleBlock`. Le code livre `Plan*` + `ApplyTitleBlock`, avec `TitleBlockPlan.DocumentRevision` (`int`) au lieu de `Revision`. Cette conception plan/application est meilleure, mais la ligne P14 de `docs/PROGRESS.md` ne la mentionne pas comme écart. Proposition : l'ajouter aux « Écarts L4-b ».
11. **Couverture A8 incomplète et tests mal nommés** — `ProjectTemplateStoreTests.cs:275` : le test « A8 … save_as_user_templates » n'enregistre rien et ne dessine pas, alors que la spec demande « se dessine sans exception ». `TitleBlockCodecTests.cs:105` « exactly_256_KiB » ne teste que `MaxBytes + 1` octets nuls : ni l'acceptation à exactement 256 Kio, ni la limite de profondeur (16 contre 17). Proposition : compléter ou renommer.
12. **Identifiants figés des modèles intégrés** — `ProjectTemplate.cs:20-22`. Tous les projets créés depuis `iec-a3` partagent le même `Folio.Id`, et ceux créés depuis un même modèle utilisateur partagent tous ses identifiants. C'est conforme à la spec (« entités copiées telles quelles »), mais fragile pour toute future fonction inter-projets (fusion, import de folio, caches indexés par `EntityId`). Proposition : consigner ce choix dans ADR-0018, ou remapper les identifiants à l'instanciation (sauf références internes).

## Verdict

L4-a est sain du point de vue de l'intégrité des fichiers : écriture atomique, lecture uniquement par `OpenReadOnly`, document courant intact. Pour L4-b, le codec de cartouche résiste aux mutations et la résolution est la même à l'écran et sur papier. En revanche, la validation des définitions au chargement ne tient pas face à un fichier hostile (B-1, M-1). **Non mergeable en l'état [CRITIQUE]** tant que B-1 n'est pas corrigé. M-1 et M-2 sont à traiter dans le même commit de correction, avec les tests indiqués.

## Traité / non traité (commit « fix(p13): corrige les défauts des revues L4-a/b et L4-e »)

- **Traités** : B-1 (`ValidateWhole` convertit toute exception en `InvalidDataException`, unicité après validation, comparaison sans déréférencer d'entité non validée) ; M-1 (unicité par `HashSet` en O(n), plafond `ProjectDocument.MaxDefinitions = 1000` au chargement et à l'édition, test de durée borné) ; M-2 (image de référence `titleblock-standard-p13.png` produite sur `f46688b`, comparée octet pour octet ; B4 compte les refus) ; mineur 4 (`RunProject` filtre `ProjectCorruptedException` et `SqliteException`) ; mineur 10 (écart d'API consigné dans PROGRESS) ; mineur 11 (test B3 renommé, B4 renforcé ; pas de test A8 ni de limite de profondeur ajoutés).
- **Non traités** (hors périmètre « simple » ou décision de conception) : 1, 2, 3, 5, 6, 7, 8, 9, 12. Fixture `.vcad` P13 versionnée non ajoutée (l'image de référence couvre le rendu).
