# Spec P14 — Modèles de projet, cartouche, blocs, sauvegardes, calques, espaces de travail (BLOC 4)

Statut : spec architecte, 2026-11-21. Références : `docs/PARITY.md` (sections Fichier, Affichage, Insertion, Environnement, Fenêtre : lignes « à faire »/« partiel »), ADR-0003 (undo par `ChangeSet`), ADR-0016 (fragment `LammeCAD.Fragment.v1`, repérage au collage), ADR-0017 § 1 (plans purs, `Revision`, `StalePlanException`), spec 13 (invariants I1-I6), spec 14 (I7-I12, règles de lots).
Décisions transverses à consigner en **ADR-0018 « Modèles de projet, cartouches de projet, blocs, calques et sauvegardes »** (rédigé par Opus dans un commit préalable, avant tout code ; il amende ADR-0016 § 5 sur les calques sans le contredire).

## 0. Existant réutilisé (vérifié, ne pas recréer)

| Domaine | Existant | Ce que P14 ajoute |
|---|---|---|
| Projet | `ProjectInfo` (`Name`, `Client`, `Job`, `Standard` = « IEC », `Language`, `Settings : ValueMap`), un seul par document (`ProjectDocument.ValidateWhole`) ; `ProjectDocument.CreateNew` | clés `Settings` listées § 3, aucun champ nouveau sur `ProjectInfo` |
| Folio | `Folio` (`Name`, `Number`, `Title`, `Kind`, `Width`, `Height`, `Revision`, `GridSpacing`, `Columns`, `Rows`) ; `AddFolio` (`MainViewModel.Commands.cs`) | `Folio.Properties : ValueMap` (défaut vide) |
| Cartouche | `Domain/Drawing/TitleBlock.cs` : `TitleBlockTemplate`, `TitleBlockCell`, `TitleBlocks.Standard`/`Extended`, `Resolve(ProjectInfo?)`, `Fields(info, folio, count)`, `Draw`, calque `VC_TITLEBLOCK` ; `PrintService.SetTitleBlock` ; commande `titleblock.settings` (dialogue `OutputWindows.cs`) ; appels de `Resolve` : `SceneRenderer.cs:361`, `PrintService.cs:105`, `OutputWindows.cs:120` | cartouches de projet, cartouche par folio, variables |
| Fragment | `ClipboardFragment` (`Create`, `Instantiate`), `ClipboardCodec` (`Encode`, `TryDecode`, limites), `ClipboardService` (`CreateFragment`, `Paste`, repérage ADR-0016 § 6 par `TaggingService.PlanTags`) | enveloppe de bloc autour du fragment, bibliothèque de blocs |
| Fichier | `ProjectStore` (`Save`, `OpenProject`, `OpenReadOnly`, `ReadMeta`, `WriteAtomic` interne : `SqliteFile.AtomicWrite`, temporaire validé puis remplacement, `PRAGMA integrity_check` à l'ouverture, `user_version` = 2) ; `ProjectFileLock` | `ProjectStore.SaveCopy` |
| Récupération | `AutosaveManager` (`Write`, `Discard`, `FindRecoverable`, propriété `.owner`) ; minuterie 60 s (`MainViewModel.cs:117`) ; `AutosaveNow`, `Startup` (ne propose que la **première** copie) ; `RecoveryTests` | bascule, intervalle, liste de récupération, sauvegardes de secours |
| Calques | `FolioEntity.Layer` (chaîne libre, défaut « 0 », non nulle) ; `DrawPlacement.UserLayer` (DXF) ; calques système `VC_*` des `DrawItem` ; **aucune table de calques**, aucun filtrage au rendu ni au pointage | table de calques (§ 7) |
| Disposition | AvalonDock (`MainWindow.xaml`, `DockTemplateSelector`) ; `XmlLayoutSerializer` utilisé par `MainLayoutTests.U3` ; aucune persistance de disposition ; `UiSettings` (`ui.json`, écriture atomique), `AppSettings` (`settings.json`) | espaces de travail nommés |

## 1. Lots

| Lot | Objet | Modèle | Dépend de | [CRITIQUE] |
|---|---|---|---|---|
| L4-a | Modèles de projet (créer depuis / enregistrer comme), propriétés et réglages par défaut du projet | Opus (fichier modèle) ; Sonnet (UI) | — | oui : lecture/écriture de fichier modèle |
| L4-b | Cartouche : cartouches de projet (import/export), cartouche par folio, variables projet/folio | Sonnet sous spec ; revue Opus | — | oui : validation du gabarit importé (entrée non fiable) et persistance |
| L4-c | Blocs réutilisables : créer depuis la sélection, bibliothèque, insertion avec repérage I3 | Opus (codec) ; Sonnet (UI) | — | oui : codec (entrée non fiable), repérage |
| L4-d | Sauvegarde automatique (bascule, intervalle, liste de récupération), enregistrer une copie, sauvegardes de secours, espaces de travail (UI) | Opus (fichier) ; Sonnet (espaces de travail) | — | oui : autosave, copie, restauration |
| L4-e | Calques : table, visibilité, verrouillage, couleur, affectation, calque courant | Opus (plans, filtrage) ; Sonnet (panneau) | **commit de L4-b** (fichiers partagés ci-dessous) | oui : plans sur entités immuables, filtrage |

**Parallélisme** : L4-a ∥ L4-b ∥ L4-c ∥ L4-d ; L4-e démarre après le commit de L4-b (partage `Entities.cs`, `ProjectDocument.cs`, `SceneRenderer.cs`).

**Fichiers d'intégration** (blocs ajoutés dans le **dernier commit** de chaque lot, un lot à la fois, après rebase) : `src/LammeCAD.Application/Localization/Strings.resx`, `Strings.en.resx`, `src/LammeCAD.UI/ViewModels/MainViewModel.cs` (une ligne `RegisterXxxCommands();` par lot), `docs/PARITY.md`, `docs/PROGRESS.md`.
**Exception nommée** : `src/LammeCAD.UI/ViewModels/MainViewModel.Commands.cs` appartient à L4-d ; L4-a n'y modifie que le corps de `AddFolio` (création du folio par `ProjectDefaults.NewFolio`), dans son dernier commit, après rebase.
Tout autre fichier appartient à un seul lot (tables § 3-8).

Règles communes (identiques aux specs 13-14) : un lot = un commit + commit de revue `docs/reviews/review-p14-l4x.md` par un `reviewer` qui n'a pas écrit le lot ; `dotnet build LammeCAD.slnx -warnaserror` = 0 avertissement ; tous les tests verts (hors `MainLayoutTests.U4` environnemental connu) ; **images de référence existantes inchangées octet pour octet** (un projet sans les nouveaux champs se dessine à l'identique) ; titres `cmd.<id>` fr + en (test de parité P11) ; chaque ligne PARITY touchée passe à « fait »/« partiel » avec le test ; écarts dans `docs/PROGRESS.md` (ligne P14) ; aucun raccourci par défaut ajouté ; pas de `TODO`, pas de `NotImplementedException`.

## 2. Invariants communs (testés dans chaque lot)

- **I1-I12** des specs 13 et 14 s'appliquent (une opération = une transaction nommée ; refus = aucun `ChangeSet` ; potentiels jamais écrits ; repères uniques ; couches ; contenu généré intouché ; plans purs avec `Revision` et `StalePlanException` ; associations tolérées ; déterminisme ; bornes d'entrée).
- **I13 Fichiers** : toute écriture de fichier (modèle, copie, sauvegarde, bloc, espace de travail, export de cartouche) = temporaire unique dans le **même dossier** puis remplacement ; échec = fichier de destination inchangé, temporaire supprimé, message (jamais d'exception brute vers l'UI). Tout fichier `.vcad`/`.vcadt` lu passe par `ProjectStore.OpenProject`/`OpenReadOnly` (`integrity_check`, migrations, `ProjectDocument.Load` validé) ; aucune lecture SQLite parallèle.
- **I14 Entrées non fiables** : fichiers de modèle, de bloc, de cartouche et d'espace de travail sont hostiles par hypothèse : taille bornée **avant** lecture, profondeur JSON bornée, DTD XML interdite, nombres finis, refus intégral avec message ; test de mutation (10 000 octets mutés) : jamais d'exception non gérée.
- **I15 Calques sans effet électrique** : visibilité, verrouillage et couleur d'un calque ne changent **jamais** potentiels, repérage, numérotation, rapports, vérification ni références croisées (test : mêmes résultats avec tous les calques masqués).
- **I16 Compatibilité** (= I10) : champs nouveaux optionnels à valeur par défaut, nouvelles entités ajoutées par `JsonDerivedType` ; `user_version` inchangé ; un fichier P13 se relit à l'identique ; empreintes canoniques régénérées seulement si elles changent, et signalées.
- **I17 Données normatives** : formats de papier et conventions des modèles intégrés portent `Source` + `// À VALIDER par un électricien/BE avant usage réel` ; aucun modèle, cartouche, bloc ou texte de logiciel tiers ; tout contenu intégré est écrit en code par nous.

## 3. L4-a Modèles et propriétés du projet **[CRITIQUE]** (fichier modèle)

### 3.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Projects/ProjectProperties.cs` (nouveau) | clés, validation, `ProjectPropertiesPlan`, `ProjectDefaults` |
| `src/LammeCAD.Domain/Projects/ProjectTemplate.cs` (nouveau) | `Instantiate`, `Strip`, modèles intégrés |
| `src/LammeCAD.Application/Projects/ProjectPropertiesService.cs` (nouveau) | `Plan`, `Apply` |
| `src/LammeCAD.Infrastructure/Projects/ProjectTemplateStore.cs` (nouveau) | liste, lecture, écriture des `.vcadt` (utilise `ProjectStore.WriteAtomic`/`OpenReadOnly` existants, **sans modifier** `ProjectStore.cs`) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Project.cs` (nouveau), `src/LammeCAD.UI/ProjectWindows.cs` (nouveau) | `RegisterProjectCommands()`, dialogues |
| `MainViewModel.Commands.cs` (exception § 1) | `AddFolio` → `ProjectDefaults.NewFolio` |
| tests : `tests/LammeCAD.Domain.Tests/Projects/ProjectPropertiesTests.cs`, `ProjectTemplateTests.cs` ; `tests/LammeCAD.Infrastructure.Tests/ProjectTemplateStoreTests.cs` ; `tests/LammeCAD.Application.Tests/ProjectPropertiesServiceTests.cs` ; `tests/LammeCAD.UI.Tests/ProjectCommandsUiTests.cs` (nouveaux) | |

### 3.2 API
```csharp
// Domain/Projects/ProjectProperties.cs
public static class ProjectKeys {   // clés de ProjectInfo.Settings (aucun champ nouveau)
    public const string Description = "project.description", Address = "project.address", Author = "project.author";
    public const string FolioWidth = "defaults.folio.width", FolioHeight = "defaults.folio.height", FolioGrid = "defaults.folio.grid",
                        FolioColumns = "defaults.folio.columns", FolioRows = "defaults.folio.rows";
    public static readonly ValueList<string> Standards;   // "IEC", "ANSI", "JIC" — étiquette du référentiel, aucune conformité déduite
    public static readonly ValueList<string> Languages; } // "fr", "en", "de", "es"
public sealed record ProjectProperties(string Name, string Client, string Job, string Standard, string Language, ValueMap Settings);
public sealed record ProjectPropertiesPlan(ProjectInfo Before, ProjectInfo After, ValueList<string> Refusals) { public bool IsRefused => Refusals.Count > 0; public long Revision { get; init; } }
public static class ProjectPropertiesRules { public static ProjectPropertiesPlan Plan(ProjectInfo current, ProjectProperties wanted); }
public static class ProjectDefaults { public static Folio NewFolio(ProjectInfo? info, EntityId id, string name, int number); } // valeurs absentes/illisibles → défauts de Folio
// Domain/Projects/ProjectTemplate.cs
public sealed record TemplateInfo(string Id, string Name, string Description, bool BuiltIn, string Source);
public static class ProjectTemplates {
    public static IReadOnlyList<(TemplateInfo Info, IReadOnlyList<Entity> Entities)> BuiltIn { get; }   // "iec-a3", "ansi-b"
    public static IReadOnlyList<Entity> Instantiate(IReadOnlyList<Entity> template, string projectName, EntityId newProjectId);
    public static IReadOnlyList<Entity> Strip(IReadOnlyList<Entity> doc, bool keepFolioContent); }
// Infrastructure/Projects/ProjectTemplateStore.cs
public sealed class ProjectTemplateStore { public ProjectTemplateStore(string? directory = null);   // défaut %APPDATA%\LammeCAD\templates
    public IReadOnlyList<TemplateInfo> List();  public IReadOnlyList<Entity> Load(string id);
    public string Save(ProjectDocument doc, string name, string description, bool keepFolioContent); public void Delete(string id); }
```

### 3.3 Règles
- **Format de modèle** : fichier `.vcadt` = **même schéma** que `.vcad` (aucun nouveau format), méta `kind = template`, `template_name`, `template_description` ; écrit par `ProjectStore.WriteAtomic` (extraMeta), table `revisions` vide. Lu par `OpenReadOnly(path, withRevisions: false)` ; taille ≤ `SqliteFile.MaxFileBytes` vérifiée avant ouverture ; un fichier sans `kind = template` est refusé ; un fichier illisible est omis de `List()` (journalisé), jamais d'exception.
- **Enregistrer comme modèle** : refus si une transaction est ouverte ; `Strip` retire toujours l'historique (révisions, copie de récupération : jamais copiés) et, si `keepFolioContent = false`, toutes les entités autres que `ProjectInfo`, `Folio`, `TitleBlockDefinition`, `LayerDefinition` (tolérées si L4-b/L4-e sont livrés, filtrage par type sans dépendance de compilation : liste « à conserver » = ces types s'ils existent). Le document courant n'est ni modifié ni marqué « enregistré ». Nom 1-64 car. sans contrôle, unique (ordinal, insensible à la casse) parmi les modèles utilisateur ; nom de fichier = identifiant ASCII dérivé (`[a-z0-9-]`, ≤ 48) + suffixe numérique si collision. Écrasement d'un modèle de même nom : confirmation.
- **Créer depuis un modèle** (`Instantiate`) : entités copiées telles quelles **sauf** `ProjectInfo.Id` = nouvel identifiant et `ProjectInfo.Name` = nom saisi ; le résultat passe `ProjectDocument.Load` (validation). Document résultant : sans chemin, non modifié, pile d'annulation vide (comme `file.new`) ; la copie de récupération et le verrou suivent le cycle existant.
- **Modèles intégrés** (écrits en code) : `iec-a3` (IEC, A3 paysage 420 × 297 mm, grille 5, 20 × 8, cartouche `standard`, 1 folio) et `ansi-b` (ANSI, 431,8 × 279,4 mm, cartouche `standard`, 1 folio) ; `Source` = « ISO 216 (A3) », « ASME Y14.1 (taille B) » — À VALIDER. Aucun symbole, aucun texte de tiers.
- **Propriétés** : `Name` 1-256 car. ; `Client`, `Job`, valeurs `project.*` ≤ 256 ; aucun caractère de contrôle ; `Standard` ∈ `Standards` et `Language` ∈ `Languages` **pour une saisie** (une valeur hors liste lue d'un fichier est conservée et affichée telle quelle, I16) ; `defaults.folio.width/height` ∈ [50, 5 000] mm, `grid` ∈ [0,5 ; 50], `columns`/`rows` ∈ [1, 100] ; seules les clés de `ProjectKeys` sont écrites par ce dialogue, les autres clés de `Settings` sont **préservées** (repérage, impression, cartouche). Plan identique à l'état courant → aucun `ChangeSet`. Application : 1 transaction « Propriétés du projet » ; plan périmé (`Revision`) → `StalePlanException`.
- **Réglages par défaut** : `ProjectDefaults.NewFolio` applique les `defaults.folio.*` aux folios créés par `folio.add` ; les folios existants ne changent pas ; aucun générateur de folio n'est modifié (images inchangées).

### 3.4 Commandes (menu Fichier, F-01)
| Id | Titre fr / en | Règle |
|---|---|---|
| `file.new.template` | Nouveau projet depuis un modèle / New project from template | liste intégrés + utilisateur, nom du projet ; `ConfirmDiscard` existant |
| `file.template.save` | Enregistrer comme modèle / Save as template | nom, description, case « conserver le contenu des folios » (cochée) |
| `file.template.delete` | Supprimer un modèle / Delete template | modèles utilisateur seulement, confirmation |
| `file.project.properties` | Propriétés du projet / Project properties | onglets « Général » et « Réglages par défaut » ; 1 transaction |

`file.new` reste inchangé (projet vierge).

### 3.5 Critères d'acceptation L4-a
A1 enregistrer comme modèle puis créer depuis ce modèle → mêmes entités hormis `ProjectInfo.Id`/`Name` (comparaison par égalité de records) ; document non modifié, sans chemin. A2 `keepFolioContent = false` → seuls `ProjectInfo` et `Folio` (+ types conservés) restent. A3 modèle sans `kind = template`, fichier tronqué, fichier de 0 octet, base corrompue → omis de `List()`, `Load` refuse avec message ; fichier sur disque intact. A4 écriture interrompue (exception injectée via `onTempWritten`) → ancien modèle intact, aucun temporaire restant. A5 propriétés : nom vide / 257 car. / caractère de contrôle → refus sans `ChangeSet` ; modification valide → 1 étape d'undo, undo ≡ état initial ; clés `Settings` hors `ProjectKeys` préservées. A6 `Standard = "XYZ"` lu d'un fichier → rechargé tel quel. A7 `folio.add` avec `defaults.folio.width = 594` → folio de 594 mm ; valeur « abc » → 420. A8 modèles intégrés : chacun passe `ProjectDocument.Load` et se dessine sans exception.

## 4. L4-b Cartouche **[CRITIQUE]** (validation, persistance)

### 4.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Entities/Entities.cs` | `Folio.Properties : ValueMap` (défaut vide) ; `[JsonDerivedType(typeof(TitleBlockDefinition), "titleBlockDefinition")]` |
| `src/LammeCAD.Domain/Entities/TitleBlockDefinition.cs` (nouveau) | `sealed record TitleBlockDefinition : Entity { TitleBlockTemplate Template; string Name; }` |
| `src/LammeCAD.Domain/Drawing/TitleBlock.cs` | `Resolve(info, folio, definitions)`, champs et variables, `Validate`, codec `lammecad-titleblock/1` |
| `src/LammeCAD.Application/Documents/ProjectDocument.cs` | validation `TitleBlockDefinition` (§ 4.3) et `Folio.Properties` (clés ≤ 64, valeurs ≤ 256, sans contrôle) |
| `src/LammeCAD.Application/Printing/PrintService.cs` | résolution par folio ; `SetFolioTitleBlock`, `SetVariables`, `ImportTitleBlock`, `DeleteTitleBlock` |
| `src/LammeCAD.Rendering/SceneRenderer.cs` | ligne du cartouche : `Resolve(info, folio, definitions)` |
| `src/LammeCAD.UI/OutputWindows.cs` | liste des cartouches = intégrés + projet ; dialogue des variables |
| `src/LammeCAD.UI/ViewModels/MainViewModel.TitleBlock.cs` (nouveau) | `RegisterTitleBlockCommands()` |
| tests : `tests/LammeCAD.Domain.Tests/Drawing/TitleBlockResolveTests.cs`, `TitleBlockCodecTests.cs` ; `tests/LammeCAD.Application.Tests/TitleBlockServiceTests.cs` ; `tests/LammeCAD.UI.Tests/TitleBlockCommandsUiTests.cs` ; `tests/LammeCAD.Rendering.Tests/TitleBlockRenderTests.cs` (nouveaux) | |

### 4.2 API
```csharp
public static class TitleBlocks {   // ajouts ; Standard, Extended, Draw, Fit inchangés
    public const string FolioSettingTemplate = "titleblock.template";   // clé de Folio.Properties
    public const string VariablePrefix = "var.";
    public static TitleBlockTemplate Resolve(ProjectInfo? info, Folio folio, IReadOnlyList<TitleBlockDefinition> definitions);
    public static ValueMap Fields(ProjectInfo? info, Folio folio, int folioCount);    // signature inchangée, champs ajoutés
    public static ValueList<string> Validate(TitleBlockTemplate t);                    // refus, vide = valide
    public static Result<TitleBlockTemplate, string> TryDecode(ReadOnlySpan<byte> json);
    public static byte[] Encode(TitleBlockTemplate t); }
```

### 4.3 Règles
- **Résolution** (pure, déterministe) : `Folio.Properties["titleblock.template"]` sinon `ProjectInfo.Settings["titleblock.template"]` sinon `standard` ; identifiant cherché dans {`standard`, `extended`} puis parmi `TitleBlockDefinition.Template.Id` (ordinal, insensible à la casse) ; identifiant inconnu → `Standard` (association tolérée, I8) et signalé dans le dialogue d'affectation. `Resolve(info)` existant est conservé et ≡ `Resolve(info, folio sans propriété, [])`.
- **Champs ajoutés** : `project.job`, `project.standard`, `project.description`, `project.author`, `folio.name`, `folio.kind` ; **variables** : une cellule de champ `var.X` affiche `Folio.Properties["var.X"]` sinon `ProjectInfo.Settings["var.X"]` sinon « » (le folio prime). Nom de variable `[A-Za-z0-9_]{1,32}` ; valeur ≤ 256 car. sans contrôle. Jamais l'horloge (inchangé).
- **Validation d'un gabarit** (import et `ProjectDocument`) : `Id` `[a-z0-9-]{1,32}`, ni `standard` ni `extended`, unique parmi les définitions ; `Width`, `Height` ∈ ]0, 1 000] mm, décalages ∈ [0, 1 000], tous finis ; ≤ 200 lignes, ≤ 200 cellules ; segments et ancres dans l'enveloppe du gabarit (tolérance 0,01 mm) ; `TextHeight` ∈ ]0, 50] ; `MaxChars` ∈ [0, 256] ; `Label` ≤ 128 car. sans contrôle ; `Field` vide, champ connu (liste de `Fields`) ou `var.X` valide. Un gabarit plus grand que le folio est accepté (avertissement au dialogue).
- **Codec** `lammecad-titleblock/1` : enveloppe `{ "format": "lammecad.titleblock", "version": 1, "template": {...} }`, ≤ 256 Kio, profondeur ≤ 16, version ≠ 1 refusée (« version plus récente »), puis `Validate`. Aucun gabarit intégré n'est modifiable (export puis import sous un autre `Id` pour dériver).
- **Opérations** (1 transaction chacune, plan avec `Revision`) : importer (ajoute une `TitleBlockDefinition`), affecter aux folios (écrit `Folio.Properties`, « » = suivre le projet), variables projet/folio, supprimer une définition (refus si référencée par le projet ou un folio, liste des folios).
- **Rendu** : `SceneRenderer`, `PrintService` (PDF, DXF, impression) utilisent la même résolution ; projet sans propriété ni définition → images de référence inchangées octet pour octet.

### 4.4 Commandes (menus Fichier et Insertion, F-13/F-14)
`titleblock.settings` (existant : liste étendue aux cartouches du projet), `titleblock.insert` (Affecter un cartouche aux folios / Assign title block to sheets), `titleblock.import` (Importer un cartouche / Import title block), `titleblock.export` (Exporter le cartouche / Export title block), `titleblock.delete` (Supprimer un cartouche du projet / Delete project title block), `titleblock.variables` (Variables du cartouche / Title block variables).

### 4.5 Critères d'acceptation L4-b
B1 folio 2 affecté à `extended`, projet en `standard` → folio 1 standard, folio 2 étendu (rendu raster comparé à `Extended`). B2 `var.Lieu` projet « Lyon », folio 3 « Paris » → cellule `var.Lieu` : « Lyon » partout sauf folio 3 ; 1 étape d'undo par saisie. B3 import d'un gabarit valide → 1 définition, utilisable ; `Id = "standard"`, cellule hors enveloppe, `NaN`, 201 cellules, version 2, 300 Kio → refus avec message, aucun `ChangeSet`. B4 10 000 mutations d'octets du JSON → jamais d'exception non gérée. B5 suppression d'une définition référencée → refus listant les folios. B6 identifiant inconnu dans `Folio.Properties` → `Standard` dessiné, pas d'exception. B7 fichier P13 rechargé à l'identique ; images de référence inchangées. B8 export puis import → gabarit égal (record).

## 5. L4-c Blocs réutilisables **[CRITIQUE]** (codec, repérage)

### 5.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Blocks/BlockCodec.cs` (nouveau) | enveloppe de bloc, `Encode`, `TryDecode` |
| `src/LammeCAD.Application/Blocks/BlockService.cs` (nouveau) | création depuis la sélection, insertion (délègue à `ClipboardService`) |
| `src/LammeCAD.Infrastructure/Blocks/BlockLibraryStore.cs` (nouveau) | fichiers `.vblock` |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Blocks.cs` (nouveau), `src/LammeCAD.UI/BlockWindows.cs` (nouveau) | `RegisterBlockCommands()`, bibliothèque, aperçu |
| tests : `tests/LammeCAD.Domain.Tests/Blocks/BlockCodecTests.cs` ; `tests/LammeCAD.Application.Tests/BlockServiceTests.cs` ; `tests/LammeCAD.Infrastructure.Tests/BlockLibraryStoreTests.cs` ; `tests/LammeCAD.UI.Tests/BlockCommandsUiTests.cs` (nouveaux) | |

`ClipboardFragment`, `ClipboardCodec` et `ClipboardService` ne sont **pas** modifiés.

### 5.2 API
```csharp
public sealed record BlockHeader(string Name, string Description, string Category, DateTimeOffset CreatedUtc);
public sealed record Block(BlockHeader Header, ClipboardFragment Fragment);
public static class BlockCodec {
    public const string EnvelopeFormat = "lammecad.block"; public const int Version = 1, MaxBytes = ClipboardCodec.MaxBytes + 64 * 1024;
    public static byte[] Encode(Block block); public static Result<Block, string> TryDecode(ReadOnlySpan<byte> data); }
// BlockService
Result<Block, string> Create(EntityId folio, IEnumerable<EntityId> selection, BlockHeader header);   // via ClipboardService.CreateFragment
PasteResult Insert(Block block, EntityId folio, Vector2 offset, int quarterTurns, bool mirror);      // via ClipboardService.Paste(name: "Insérer le bloc « nom »")
// BlockLibraryStore (défaut %APPDATA%\LammeCAD\blocks) : List(), Load(name), Save(Block, bool overwrite), Rename(old, new), Delete(name), Import(path), Export(name, path)
```

### 5.3 Règles
- **Format** : `{ "format": "lammecad.block", "version": 1, "header": {...}, "fragment": <enveloppe LammeCAD.Fragment.v1 complète> }`. `TryDecode` : taille ≤ `MaxBytes` **avant** analyse, profondeur ≤ 32, format/version (version supérieure = message dédié), en-tête (`Name` 1-64, `Category` ≤ 64, `Description` ≤ 1 024, sans contrôle), puis le sous-objet `fragment` est re-sérialisé et confié à `ClipboardCodec.TryDecode` (**une seule** validation du contenu, aucune duplication des limites ADR-0016 § 3).
- **Contenu** = fragment ADR-0016 : entités de folio hors `gen.*` + composants référencés ; objets logiques jamais enregistrés ; à la création, les liens logiques perdus sont **comptés et affichés** (même routine que la copie).
- **Insertion** = collage ADR-0016 § 5-6 : nouveaux `EntityId`, folio cible, `ZOrder` au-dessus, rotation/miroir autour de l'ancre ; **repérage I3** : les symboles insérés forment toujours de nouveaux équipements, repère conservé s'il est libre, sinon recalculé par `TaggingService.PlanTags(renumberExisting: true, symboles insérés)` dans la **même** transaction ; conflits listés `ancien → nouveau` ; fils `Number = null`. Outil de collage existant (fantôme, R, Maj+R, M) réutilisé ; 1 clic = 1 transaction ; insertion refusée = aucun `ChangeSet`.
- **Bibliothèque** : bibliothèque **utilisateur** (fichiers), les blocs ne sont pas stockés dans le projet ; nom unique (ordinal, insensible à la casse) ; nom de fichier = identifiant ASCII dérivé + suffixe si collision, le nom faisant foi est celui de l'en-tête ; fichier illisible ou en double → omis de `List()` et journalisé ; ≤ 1 000 blocs listés ; import d'un fichier externe = `TryDecode` puis `Save` (jamais une copie brute).
- `macro.record` / `macro.run` (enregistrement de commandes) restent hors périmètre (report § 9).

### 5.4 Commandes (menu Insertion, F-13)
`block.create` (Créer un bloc / Create block : sélection du folio actif, nom, catégorie, description), `block.insert` (Insérer un bloc / Insert block : choix dans la bibliothèque avec aperçu Skia, outil de collage), `block.library` (Bibliothèque de blocs / Block library : renommer, supprimer, importer, exporter).

### 5.5 Critères d'acceptation L4-c
C1 bloc bobine K1 + 2 contacts + 3 fils → `Encode`/`TryDecode` sans perte (record égal). C2 insertion dans un projet où K1 existe → nouvel équipement K2, 1 étape d'undo, undo ≡ état initial. C3 insertion deux fois → K2 puis K3, aucun repère en double (I3). C4 bloc avec bornier lié → création réussie, « n liens logiques non enregistrés » affiché ; insertion sans niveau de borne. C5 enveloppe hostile : version 2, en-tête de 65 car., fragment > 5 000 entités, `NaN`, 5 Mio → refus avec message ; 10 000 mutations → jamais d'exception. C6 deux fichiers de même nom → un seul listé, l'autre journalisé. C7 écriture interrompue → ancien fichier intact.

## 6. L4-d Sauvegardes, récupération, copie, espaces de travail **[CRITIQUE]** (fichier)

### 6.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Infrastructure/Persistence/ProjectStore.cs` | `SaveCopy(doc, revisions, path)` |
| `src/LammeCAD.Infrastructure/Persistence/BackupStore.cs` (nouveau) | sauvegardes de secours |
| `src/LammeCAD.Infrastructure/Recovery/AutosaveManager.cs` | `RecoveryEntry.EntityCount` (méta `entity_count`) ; aucun changement de format |
| `src/LammeCAD.Infrastructure/Settings/AppSettings.cs` | `AutosaveEnabled` (vrai), `AutosaveIntervalSeconds` (60), `BackupKeep` (10) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Commands.cs` | `AutosaveNow` (respecte la bascule), `Startup` (liste de récupération), sauf `AddFolio` (L4-a) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Files.cs` (nouveau) | `RegisterFileCommands()`, `ApplyAutosaveSettings()` (reconfigure `_autosaveTimer`) |
| `src/LammeCAD.UI/Workspaces/WorkspaceStore.cs` (nouveau) | espaces de travail |
| `src/LammeCAD.UI/MainWindow.xaml.cs` | sérialisation/restauration AvalonDock, dernier espace au démarrage et à la fermeture |
| `src/LammeCAD.UI/UiSettings.cs` | `Workspace` (nom du dernier espace, nul = défaut) |
| `src/LammeCAD.UI/FileWindows.cs` (nouveau) | dialogues récupération, sauvegardes, réglage autosave, espaces |
| tests : `tests/LammeCAD.Infrastructure.Tests/SaveCopyTests.cs`, `BackupStoreTests.cs` ; `tests/LammeCAD.UI.Tests/RecoveryListUiTests.cs`, `WorkspaceStoreTests.cs`, `FileCommandsUiTests.cs` (nouveaux) ; `RecoveryTests` existants verts | |

### 6.2 API
```csharp
// ProjectStore : écrit l'état courant et le journal SANS MarkSaved, sans Rebind des révisions ; refus pendant une transaction.
public static void SaveCopy(ProjectDocument doc, RevisionLog revisions, string path, Action<string>? onTempWritten = null);
public sealed record BackupEntry(string Path, DateTime CreatedUtc, long Bytes);
public sealed class BackupStore { public static string FolderFor(string projectPath);   // <dossier>\<nom>.backups
    public BackupEntry Create(ProjectDocument doc, RevisionLog revisions, string projectPath, int keep);
    public IReadOnlyList<BackupEntry> List(string projectPath); public ProjectFile Open(BackupEntry e); }
public sealed class WorkspaceStore { public WorkspaceStore(string? directory = null);   // %APPDATA%\LammeCAD\workspaces
    public IReadOnlyList<string> List(); public void Save(string name, string layoutXml); public Result<string, string> Load(string name); public void Delete(string name); }
```

### 6.3 Règles
- **Bascule et intervalle** : `AutosaveEnabled = false` → minuterie arrêtée et copie de la session supprimée (`Discard`) ; intervalle ∈ [30, 1 800] s (hors plage → valeur bornée), défaut **60 s inchangé** ; réglage persistant dans `AppSettings`, hors document et hors annulation.
- **Récupération** : `Startup` liste **toutes** les copies de `FindRecoverable` (projet, chemin d'origine, date locale, nombre d'entités) ; actions : ouvrir (la copie choisie, document « modifié », verrou d'origine pris si possible — comportement existant), supprimer la copie, « plus tard » (rien supprimé). Une copie illisible n'est jamais proposée (existant). Copies d'une autre instance vivante jamais touchées (existant).
- **Enregistrer une copie** : chemin ≠ chemin courant (sinon refus, utiliser `file.save`) ; destination verrouillée par une autre instance → refus ; le document garde son chemin, son état « modifié » et son verrou ; révisions recopiées depuis le journal en mémoire.
- **Sauvegarde de secours** : projet déjà enregistré (sinon refus « enregistrez d'abord ») ; écrit l'**état courant** par `SaveCopy` dans `<nom>.backups\<nom>.<yyyyMMdd-HHmmss>Z.vcad` (UTC, suffixe `-n` si collision) ; rotation : ne garde que les `BackupKeep` ∈ [1, 100] plus récentes **de ce dossier et de ce motif**, suppression par chemin explicite. **Restaurer** : choix dans `List` (ou fichier choisi, ouvert par `OpenProject` = `integrity_check`) ; confirmation ; l'état courant est d'abord sauvegardé (sauvegarde de secours automatique, la restauration est réversible) ; le contenu restauré remplace le document, lié au chemin et au verrou d'origine, état « modifié », pile d'annulation vide ; `file.save` l'écrit.
- **Espaces de travail** (UI seulement, aucune transaction) : `XmlLayoutSerializer` d'AvalonDock ; nom 1-64 car., sans `<>:"/\|?*`, sans contrôle, ni nom réservé Windows ; fichier `<nom>.layout.xml`, écriture atomique ; lecture : taille ≤ 1 Mio vérifiée avant, `XmlReaderSettings { DtdProcessing = Prohibit, XmlResolver = null }` ; rappel de sérialisation : seuls les `ContentId` de panneaux connus sont restaurés, les documents (folios) ne sont **jamais** créés ni fermés par un espace ; échec → disposition courante inchangée + message. Disposition par défaut capturée au démarrage **avant** restauration (`window.workspace.reset`) ; dernier espace enregistré à la fermeture (`last.layout.xml`) et restauré au démarrage.

### 6.4 Commandes
| Id | Titre fr / en | Module |
|---|---|---|
| `file.save.copy` | Enregistrer une copie / Save a copy | F-01 |
| `file.autosave.toggle` | Enregistrement automatique / Autosave | F-01 (case à cocher) |
| `env.autosave.config` | Configurer l'enregistrement automatique / Autosave settings | F-21 |
| `file.recovery.list` | Copies de récupération / Recovery copies | F-01 |
| `file.backup.create` | Créer une sauvegarde de secours / Create backup | F-14 |
| `file.backup.restore` | Restaurer une sauvegarde / Restore backup | F-14 |
| `window.workspace.save` | Enregistrer l'espace de travail / Save workspace | F-20 |
| `window.workspace.load` | Charger un espace de travail / Load workspace | F-20 |
| `window.workspace.delete` | Supprimer un espace de travail / Delete workspace | F-20 |
| `window.workspace.reset` | Disposition par défaut / Reset layout | F-20 |

### 6.5 Critères d'acceptation L4-d
D1 `SaveCopy` : copie relue ≡ document ; `IsDirty`, chemin, verrou et journal (« à enregistrer ») inchangés ; chemin courant → refus. D2 échec injecté (`onTempWritten`) pendant copie et sauvegarde → destination intacte, aucun temporaire. D3 12 sauvegardes avec `keep = 10` → 10 fichiers, les 2 plus anciennes supprimées, aucun autre fichier du dossier touché. D4 restaurer : une sauvegarde de l'état courant est créée, document = contenu restauré, « modifié », chemin d'origine ; sauvegarde corrompue → refus, document inchangé. D5 bascule désactivée → `AutosaveNow` n'écrit rien et la copie de session est supprimée ; intervalle 10 → 30. D6 deux copies récupérables → les deux listées ; « plus tard » → aucune supprimée ; ouvrir la seconde → document « modifié ». D7 espace enregistré puis rechargé → mêmes panneaux et emplacements (comparaison du XML sérialisé) ; XML avec DTD, 2 Mio, `ContentId` inconnu, XML tronqué → refusé ou ignoré sans exception, disposition inchangée. D8 `RecoveryTests` existants verts.

## 7. L4-e Calques **[CRITIQUE]** (plans, filtrage)

### 7.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Entities/Entities.cs` | `[JsonDerivedType(typeof(LayerDefinition), "layerDefinition")]` |
| `src/LammeCAD.Domain/Entities/LayerDefinition.cs` (nouveau) | `sealed record LayerDefinition : Entity { string Name; bool Visible = true; bool Locked; uint? Color; string Description = ""; }` |
| `src/LammeCAD.Domain/Layers/LayerTable.cs` (nouveau) | état effectif, règles de nom |
| `src/LammeCAD.Domain/Layers/LayerPlans.cs` (nouveau) | `Define`, `Update`, `Rename`, `Delete`, `Assign`, `SetCurrent` |
| `src/LammeCAD.Application/Documents/ProjectDocument.cs` | validation `LayerDefinition` (nom valide, unique insensible à la casse) |
| `src/LammeCAD.Application/Layers/LayerService.cs` (nouveau) | plans + `Apply` |
| `src/LammeCAD.Application/Scene/SceneIndex.cs` | `HitTest`/`Query` excluent calques masqués ou verrouillés (filtre fourni par `LayerTable`, rafraîchi sur `Changed`) |
| `src/LammeCAD.Application/Tools/*.cs` créant des `FolioEntity` (outils fil, symbole, formes, texte) | `Layer = calque courant` |
| `src/LammeCAD.Rendering/SceneRenderer.cs` | masqués non dessinés ; couleur de calque |
| `src/LammeCAD.Domain/Drawing/FolioDrawingBuilder.cs` | idem pour PDF, DXF, impression |
| `src/LammeCAD.UI/MainWindow.xaml` | panneau « Calques » (`ContentId = layers`) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Layers.cs`, `LayerViewModels.cs` (nouveaux) | `RegisterLayerCommands()`, panneau |
| tests : `tests/LammeCAD.Domain.Tests/Layers/LayerTableTests.cs`, `LayerPlanTests.cs` ; `tests/LammeCAD.Application.Tests/LayerServiceTests.cs` ; `tests/LammeCAD.Rendering.Tests/LayerRenderTests.cs` ; `tests/LammeCAD.UI.Tests/LayerCommandsUiTests.cs` (nouveaux) | |

### 7.2 API
```csharp
public sealed record LayerState(string Name, bool Visible, bool Locked, uint? Color, EntityId? Definition, int Count);
public sealed class LayerTable {
    public const string Default = "0"; public const string ReservedPrefix = "VC_"; public const int MaxName = 64, MaxLayers = 1000;
    public static LayerTable Build(IEnumerable<Entity> all);          // calques définis ∪ noms utilisés ; non défini = visible, déverrouillé, sans couleur
    public LayerState Get(string name); public IReadOnlyList<LayerState> All { get; }   // tri ordinal insensible à la casse
    public bool IsVisible(FolioEntity e); public bool IsPickable(FolioEntity e);
    public string Current { get; }                                     // ProjectInfo.Settings["layers.current"], défaut "0"
    public static string? CheckName(string name); }                    // motif de refus ou null
public sealed record LayerPlan(ValueList<EntityChange> Changes, ValueList<string> Refusals, ValueList<string> Notes) { public long Revision { get; init; } public bool IsRefused => Refusals.Count > 0; }
public static class LayerPlans {
    public static LayerPlan Define(IReadOnlyList<Entity> all, string name, bool visible, bool locked, uint? color, string description);
    public static LayerPlan Update(IReadOnlyList<Entity> all, string name, bool? visible, bool? locked, uint? color, bool clearColor);
    public static LayerPlan Rename(IReadOnlyList<Entity> all, string from, string to);
    public static LayerPlan Delete(IReadOnlyList<Entity> all, string name, string moveTo = LayerTable.Default);
    public static LayerPlan Assign(IReadOnlyList<Entity> all, IReadOnlyList<EntityId> ids, string name);
    public static LayerPlan SetCurrent(IReadOnlyList<Entity> all, string name); }
```

### 7.3 Règles
- **Table** : une `LayerDefinition` par calque défini ; correspondance nom ↔ `FolioEntity.Layer` **ordinale insensible à la casse** ; un nom utilisé sans définition est un calque implicite (visible, déverrouillé, sans couleur) : un fichier P13 se comporte exactement comme avant (I16). « 0 » existe toujours, ne se renomme ni ne se supprime (peut être masqué ou verrouillé).
- **Noms** : 1-64 car., sans contrôle, sans espace en tête/fin, préfixe `VC_` réservé aux calques système des `DrawItem` (refusé en définition, renommage et affectation) ; ≤ 1 000 définitions. Un nom existant non conforme lu d'un fichier est toléré (pas de refus au chargement).
- **Visibilité** : calque masqué → entités non dessinées à l'écran **et** dans les sorties (PDF, DXF, impression, aperçu), non pointables, non sélectionnables (pointage, fenêtre, tout sélectionner, inverser) ; une entité sélectionnée dont le calque devient masqué ou verrouillé quitte la sélection. Cadre et cartouche (calques système) jamais masqués.
- **Verrouillage** : calque verrouillé → entités dessinées mais non pointables ni sélectionnables, donc hors des commandes graphiques (déplacer, supprimer, propriétés, rotation, copier). Les commandes de lot (numérotation de repères et de fils, rechercher-remplacer, import de données) **ignorent** le verrou : documenté dans l'aide, pas d'exception.
- **Couleur** : `Color` non nul remplace, pour les `GraphicShape` et `TextItem` du calque, la couleur **noire par défaut** (`0xFF000000`) uniquement ; fils et symboles gardent leurs couleurs de thème ; aucune entité n'est réécrite (couleur appliquée au dessin).
- **I15** : `PotentialEngine`, repérage, rapports et vérification lisent toutes les entités sans filtre de calque (test dédié).
- **Plans** (purs, `Revision`, 1 transaction chacun) : `Rename` met à jour la définition et **toutes** les `FolioEntity` du calque (insensible à la casse) dans le **même** plan ; nom cible déjà existant → refus (pas de fusion silencieuse) ; `Delete` réaffecte les entités à `moveTo` (existant ou « 0 ») puis retire la définition ; calque courant supprimé ou renommé → `layers.current` suit ; `Assign` refuse le contenu généré (`GeneratedContent.IsGenerated`) et ≤ `ClipboardCodec.MaxItems` identifiants ; entités déjà sur le calque ignorées (idempotence). Visibilité et verrouillage sont des états du **document** : persistés et annulables. Plan identique à l'état → aucun `ChangeSet`.
- **Calque courant** : `ProjectInfo.Settings["layers.current"]` ; les outils de dessin (fil, symbole, formes, texte) créent leurs entités sur ce calque ; calque courant masqué ou verrouillé → avertissement en barre d'état, création autorisée. Collage et insertion de bloc conservent les noms d'origine (ADR-0016 § 5) ; calque cible masqué ou verrouillé → avertissement après collage.

### 7.4 Commandes (menu Affichage, F-17)
`view.layers.panel` (Panneau des calques / Layers panel : grille nom, visible, verrouillé, couleur, nombre d'entités ; bascules = 1 transaction), `layer.new` (Nouveau calque / New layer), `layer.rename` (Renommer le calque / Rename layer), `layer.delete` (Supprimer le calque / Delete layer : choix du calque de réaffectation), `layer.assign` (Affecter au calque / Move to layer), `layer.current` (Définir le calque courant / Set current layer).

### 7.5 Critères d'acceptation L4-e
E1 masquer « Annotations » → textes absents du raster écran et du `FolioDrawing` ; `HitTest` sur un texte masqué → nul ; 1 étape d'undo ; undo → rendu initial octet pour octet. E2 verrouiller → dessiné, non sélectionnable par fenêtre ni par tout sélectionner. E3 renommer « Annot » → « Notes » : 1 transaction, toutes les entités « annot »/« Annot » suivent ; vers un nom existant → refus sans `ChangeSet`. E4 supprimer avec réaffectation → entités sur « 0 », définition retirée, undo ≡ état initial. E5 « 0 », « VC_X », nom vide, 65 car. → refus. E6 I15 : potentiels, repères, rapport des fils et vérification identiques avec tous les calques masqués. E7 couleur rouge → forme noire dessinée en rouge, forme bleue inchangée, entités non modifiées. E8 FsCheck : suite aléatoire de `Define`/`Rename`/`Delete`/`Assign` puis N undo → état initial ; noms uniques après chaque étape. E9 fichier P13 rechargé et dessiné à l'identique (images de référence inchangées). E10 outil fil avec calque courant « Puissance » → fil créé sur « Puissance ».

## 8. Revue [CRITIQUE] — points à vérifier par le `reviewer`
L4-a : modèle jamais lu hors `OpenReadOnly` ; document courant intact à l'enregistrement d'un modèle ; clés `Settings` étrangères préservées. L4-b : `Validate` appliqué à l'import **et** au chargement ; résolution identique écran/PDF/DXF/impression ; images inchangées. L4-c : aucune validation de fragment dupliquée hors `ClipboardCodec` ; repérage identique au collage ; refus = aucun `ChangeSet`. L4-d : `SaveCopy` ne marque rien « enregistré » et ne relie pas les révisions ; rotation limitée au motif ; restauration réversible ; aucune DTD XML. L4-e : I15 ; `Rename`/`Delete` atomiques ; sélection purgée ; aucun filtre de calque dans le Domain électrique.

## 9. Reports décidés (hors P14)
Éditeur graphique de cartouche (import JSON en tient lieu) ; enregistrement et exécution de macros de commandes (`macro.record`, `macro.run` : relève des extensions hors processus ADR-0014) ; blocs stockés dans le projet et mise à jour des occurrences insérées ; blocs emportant bornes, câbles ou automates ; calques par folio, calque « imprimable » distinct de « visible », gel de calque ; sauvegarde de secours automatique à chaque enregistrement ; espaces de travail incluant barres d'outils et raccourcis.

## 10. Décisions ouvertes — valeurs retenues par défaut (révisables par l'utilisateur)
1. Modèle de projet = `.vcadt`, même schéma SQLite que `.vcad` ; seuls `ProjectInfo.Id`/`Name` changent à l'instanciation ; révisions jamais copiées ; `file.new` reste vierge, `file.new.template` séparé.
2. Métadonnées et réglages par défaut dans `ProjectInfo.Settings` (clés `project.*`, `defaults.folio.*`), aucun champ ni entité nouveaux pour le projet.
3. Cartouches personnalisés = entité `TitleBlockDefinition` **embarquée dans le projet** (fichier autonome), import/export JSON ; cartouche par folio et variables dans `Folio.Properties` ; la variable de folio prime sur celle du projet.
4. Blocs = bibliothèque **utilisateur** (fichiers `.vblock`), insertion = nouveaux équipements (ADR-0016 § 6) ; `macro.*` reporté.
5. Autosave activé, 60 s (inchangé), plage 30 s-30 min ; désactiver supprime la copie de session.
6. Sauvegarde de secours = état courant dans `<nom>.backups\`, 10 conservées ; restauration précédée d'une sauvegarde automatique de l'état courant.
7. Calques : une `LayerDefinition` par calque, noms insensibles à la casse, « 0 » indestructible, `VC_` réservé ; masqué = écran **et** sorties ; verrou = sélection graphique seulement ; couleur = remplace le noir par défaut des formes et textes ; visibilité/verrou annulables ; aucun effet électrique.
8. Espaces de travail : XML AvalonDock dans `%APPDATA%\LammeCAD\workspaces`, folios jamais restaurés, dernier espace rouvert au démarrage.
