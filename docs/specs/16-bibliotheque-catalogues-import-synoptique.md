# Spec P15 — Bibliothèque de symboles élargie, catalogues fabricants, import DXF, synoptique multi-tableaux (BLOC 5)

Statut : spec architecte, 2026-11-22. Références : `docs/PARITY.md` (Insertion, Composants, Outils, Tableaux), ADR-0003 (undo par `ChangeSet`), ADR-0007 (catalogue hors projet, clé pliée, fichiers non fiables), ADR-0009 (tableaux, `SupplyCircuit`, folios générés), ADR-0012 (formats ouverts seulement, import = plan pur, DXF R12 en sortie, `TabularReader`), ADR-0017 § 1 et ADR-0018 § 1 (plans purs, `Revision`, `StalePlanException`), spec 15 (I13-I17, calques L4-e).
Décisions transverses à consigner en **ADR-0019 « Catalogues versionnés, import DXF, format de dessin binaire propriétaire, synoptique »**, rédigé par Opus dans un **commit préalable** à tout lot (avant tout code), contenu § 8.

## 0. Existant réutilisé (vérifié, ne pas recréer)

| Domaine | Existant | Ce que P15 ajoute |
|---|---|---|
| Symboles | 581 symboles `lammecad-symbols/1` dans `assets/symbols/{iec,ansi,jic,nfc15100,fluid}` ; IEC : protections, unifilaire, commande, contacts, bornes/connecteurs, électronique, capteurs, automate, bobines/relais, moteurs, alimentations, actionneurs, transformateurs, signalisation, terre, renvois ; ANSI : protection, commande, transformateurs/sources, contacts, moteurs, signalisation, automate, bobines (≈ 80) ; JIC ≈ 50 ; `docs/symbols-guide.md` ; `tools/SymbolCheck` ; `LibraryBuilder.Build` reconstruit `library.vlib` si un asset est plus récent | familles manquantes § 3.2 ; aucune modification d'un symbole existant |
| Articles | `Article` (références, `SymbolKeys`, `Channels`, `LayoutKey`, `Obsolete`, `Replacement`), `CatalogText.Key` (clé pliée), `ArticleValidator`, `ArticleFile` `lammecad-articles/1`, `SqliteArticleCatalog` (`.vlib` : `meta`, `articles`, `Upsert`, `Remove`, `UpsertMany` avec état attendu + `StaleCatalogException`, `Import(ArticleFile)`, copie `.bak`), `ArticleLibrary.BuildFromFolder` | versionnage, doublons probables, profils de correspondance, contrôle des clés de symboles, filtre article ↔ symbole |
| Import tabulaire | `TabularReader` (CSV/xlsx, 20 Mio, 100 000 lignes, 256 colonnes, 1 000 000 cellules, 200 Mio décompressés, 1 000 entrées ZIP, formules refusées, DTD jamais résolue, encodage/séparateur détectés et forçables), `ImportPlanner.PlanArticles` (`ExchangeKind.Articles`, `ImportOptions.ColumnOverrides` = correspondance de colonnes), `ImportService` (aperçu, rejeu, application), `ImportWindow` (combos de correspondance), `SpreadsheetText.Neutralize/Restore` | profils de correspondance enregistrés, option « obsolètes absents », version de catalogue |
| Commandes catalogue | `window.catalog`, `catalog.open/create/demo/new/edit/delete/import/export/check/channels`, `library.update`, `component.article.assign`, `file.import.data` | `catalog.import.table`, `catalog.versions`, `catalog.rollback`, `catalog.duplicates` |
| Données d'exemple | `assets/articles/*.json` : fabricant « DEMO », références `DEMO-…`, caractéristique `Note` = « Donnée de démonstration fictive » | un CSV d'exemple fictif à colonnes « étrangères » + son profil de correspondance |
| DXF | **export seul** : `DxfExport` (ASCII R12, ACI 1-9, `AciOf`), `IDxfWriter` ; **aucun import DXF** (aucun lecteur, aucune commande) | lecteur DXF ASCII borné, planificateur, commande `file.import.dxf` |
| Calques | `LayerDefinition`, `LayerTable` (`Build`, `CheckName`, `MaxLayers = 1000`, `VC_` et `gen.` réservés), `LayerPlans` (L4-e) | utilisés en lecture par l'import DXF ; **non modifiés** |
| Tableaux | `Board` (`Tag`, `Location`, `Voltage`, `PhaseCount`, `Earthing`, `RatedCurrent`, `Source`, `SupplyCircuit`), `Circuit` (`Load`, `Protection`, `Cable`), `PowerModel`/`PowerBalance` (hiérarchie, `SupplyCycle`, `MissingSupplyCircuit`), `Enclosure.BoardId`/`Location`, `FolioKind.Synoptic` (déjà déclaré, clé `enum.FolioKind.Synoptic` fr/en présente), `PageBuilder`/`GeneratedFolioPlan` (internes au Domain), `PowerService.GenerateSingleLine`/`ApplyPlan` | générateur de folio synoptique |

**Aucune entité nouvelle** dans la hiérarchie `Entity` (pas de `JsonDerivedType` ajouté) ; `Entities.cs`, `ProjectDocument.cs`, `user_version` inchangés.

## 1. Lots

| Lot | Objet | Modèle | Dépend de | [CRITIQUE] |
|---|---|---|---|---|
| L5-a | Bibliothèque de symboles élargie (IEC 60617, ANSI/NEMA) | Haiku (`worker`, JSON en masse) sous contrôle Sonnet ; tests Sonnet | — | non (revue standard ; aucun symbole existant modifié) |
| L5-b | Catalogues fabricants : versionnage, doublons, profils de correspondance, liaison article ↔ symbole, exemple fictif | Opus (versionnage `.vlib`) ; Sonnet (UI, profils) | — | **oui** : versionnage et retour arrière du catalogue, profils (entrée non fiable) |
| L5-c | Import DXF ASCII (calques → calques L4-e) ; refus documenté du format binaire propriétaire | Opus (lecteur, planificateur) ; Sonnet (fenêtre) | — | **oui** : fichier non fiable, écriture dans le document |
| L5-d | Synoptique multi-tableaux (folio généré) | Sonnet sous spec ; revue Opus | — | non (affichage de résultats existants ; test doré exigé) |

**Parallélisme** : L5-a ∥ L5-b ∥ L5-c ∥ L5-d (aucun fichier de code commun).
**Fichiers d'intégration** (blocs ajoutés dans le **dernier commit** de chaque lot, un lot à la fois, après rebase) : `src/LammeCAD.Application/Localization/Strings.resx`, `Strings.en.resx`, `src/LammeCAD.UI/ViewModels/MainViewModel.cs` (une ligne `RegisterXxxCommands();` pour L5-c ; L5-b et L5-d étendent des méthodes `Register…` existantes de leurs fichiers), `docs/PARITY.md`, `docs/PROGRESS.md` (ligne P15 / lot).
Tout autre fichier appartient à un seul lot (tables § 3-6). `docs/symbols-guide.md` appartient à L5-a.

Règles communes (identiques aux specs 13-15) : un lot = un commit + commit de revue `docs/reviews/review-p15-l5x.md` par un `reviewer` qui n'a pas écrit le lot ; `dotnet build LammeCAD.slnx -warnaserror` = 0 avertissement ; tous les tests verts (hors `MainLayoutTests.U4` environnemental connu) ; **images de référence existantes inchangées octet pour octet** ; titres `cmd.<id>` fr + en (test de parité P11) ; chaque ligne PARITY touchée passe à « fait »/« partiel » avec le test ; écarts dans `docs/PROGRESS.md` ; aucun raccourci par défaut ajouté ; pas de `TODO`, pas de `NotImplementedException` ; messages Domain/Application en français (ADR-0013), libellés UI par clés `Text.Get`.

## 2. Invariants communs (testés dans chaque lot concerné)

- **I1-I17** des specs 13-15 s'appliquent (transaction nommée unique, refus = aucun `ChangeSet`, potentiels jamais écrits, plans purs avec `Revision`/`StalePlanException`, déterminisme, bornes d'entrée, écritures atomiques I13, entrées hostiles I14, compatibilité I16, données normatives I17).
- **I18 Aucune donnée de tiers** : aucune donnée de fabricant réel (référence, prix, désignation, caractéristique, fiche) n'est embarquée ; tout jeu d'exemple porte un fabricant `EXEMPLE FICTIF` ou `DEMO`, des références préfixées `FICTIF-`/`DEMO-` et la mention « Donnée de démonstration fictive ». Aucun symbole, bloc, texte ou fichier n'est copié d'une bibliothèque commerciale : symboles **redessinés** d'après les normes publiques. Test : les fichiers ajoutés ne contiennent aucun des noms interdits de `AuditTests.G1_parity_matrix_names_no_proprietary_product_or_format`.
- **I19 Catalogue réversible** : toute écriture du catalogue (`Create` excepté) crée une **version** dans la même transaction SQLite ; un retour à une version antérieure est lui-même une version (journal en ajout seul) ; l'état des articles reste la seule vérité (l'historique corrompu n'empêche jamais d'ouvrir le catalogue).
- **I20 Import graphique inerte** : un import DXF ne crée que des `GraphicShape`, des `TextItem`, au plus un `Folio` et des `LayerDefinition` ; jamais de `Wire`, `SymbolInstance`, `Component` ni lien logique. Potentiels, repérage, rapports et vérification sont identiques avant et après import (hors anomalies « hors feuille » propres au dessin, aucune n'est créée).
- **I21 Contenu généré** : le synoptique ne contient que des primitives sur le calque `gen.syn` (exclu des rapports par `GeneratedContent`), régénération idempotente (0 changement = aucune étape d'annulation), folio ou contenu utilisateur jamais modifié ni supprimé.

## 3. L5-a Bibliothèque de symboles élargie

### 3.1 Fichiers
| Fichier | Action |
|---|---|
| `assets/symbols/iec/meas_a.json`, `iec/safe_a.json`, `iec/conn_a.json` (nouveaux) | familles IEC § 3.2 |
| `assets/symbols/ansi/meas_a.json`, `ansi/sens_a.json`, `ansi/term_a.json`, `ansi/elec_a.json` (nouveaux) | familles ANSI/NEMA § 3.2 |
| `docs/symbols-guide.md` | section « Familles et sources » (§ 3.3) ; catégories ajoutées |
| tests : `tests/LammeCAD.Infrastructure.Tests/SymbolAssetsTests.cs`, `tests/LammeCAD.Rendering.Tests/SymbolSheetRenderTests.cs`, `tests/LammeCAD.Domain.Tests/Symbols/NewSymbolFamiliesTests.cs` (nouveaux) | |

Aucun fichier `src/` modifié. Aucun symbole existant modifié ni renommé (clés stables : des projets les référencent).

### 3.2 Familles ajoutées (≈ 64 symboles)
Vérification préalable obligatoire par le lot : `Grep` de chaque clé et de chaque fonction dans `assets/symbols/<norme>` ; une fonction déjà couverte n'est **pas** dupliquée (règle « pas de doublon fonctionnel » du guide) et l'écart est noté dans le compte rendu du lot.

| Fichier (catégorie, lettre) | Clés `key` (rôle, broches) |
|---|---|
| `iec/meas_a.json` (« Mesure », `P`) | `iec.meas.ammeter`, `voltmeter`, `frequency_meter`, `ohmmeter`, `thermometer` (`indicator`, 2) ; `wattmeter`, `varmeter`, `power_factor_meter` (`generic`, 4 : I1, I2, U1, U2) ; `energy_meter_1ph` (`generic`, 4 : L, L', N, N') ; `energy_meter_3ph` (`generic`, 8) ; `phase_sequence` (`indicator`, 3 : L1, L2, L3) ; `recorder` (`generic`, 2). Instrument indicateur = cercle + lettre/unité ; intégrateur = rectangle + « Wh » |
| `iec/safe_a.json` (« Sécurité machine ») | `iec.safe.light_curtain_emitter` (`sensor`, `B`, 3 : +, −, TEST) ; `light_curtain_receiver` (`sensor`, `B`, 4 : +, −, OSSD1, OSSD2) ; `safety_mat` (`sensor`, `B`, 4) ; `interlock_2nc` (`generic`, `B`, 4 : 11-12, 21-22, marque d'ouverture positive) ; `positive_opening_limit_nc` (`contactNc`, `B`, 2 : 11-12) ; `guard_lock_coil` (`coil`, `Y`, 2 : E1, E2) ; `two_hand_control` (`generic`, `S`, 8 : 13-14, 21-22, 33-34, 41-42) ; `estop_2nc` (`generic`, `S`, 4 : 11-12, 21-22) ; `safety_relay_module` (`generic`, `K`, 10 : A1, A2, S11, S12, S21, S22, 13, 14, 23, 24) |
| `iec/conn_a.json` (« Conducteurs et liaisons », `W`) | `iec.conn.shielded_conductor` (`generic`, 2, `internalLinks` [1, 2]) ; `twisted_pair` (`generic`, 4 : 1a, 1b, 2a, 2b ; liens [1a, 2a], [1b, 2b]) ; `coax` (`generic`, 4 : âme 1/2, écran S1/S2 ; liens [1, 2], [S1, S2]) ; `fiber_optic` (`generic`, 2, **sans** lien : pas de continuité électrique) ; annotations **sans broche** : `conductors_n` (traits obliques + « n »), `neutral_mark`, `pe_mark`, `pen_mark` |
| `ansi/meas_a.json` (« Mesure », `P`) | `ansi.meas.ammeter`, `voltmeter`, `frequency_meter`, `elapsed_time_meter` (`indicator`, 2) ; `wattmeter`, `power_factor_meter`, `watthour_meter` (`generic`, 4) |
| `ansi/sens_a.json` (« Capteurs et contacts de procédé », `B`) | variantes **absentes** seulement parmi : `ansi.sens.flow_no`, `flow_nc`, `level_nc`, `pressure_nc`, `temp_no`, `temp_nc`, `prox_nc`, `foot_no`, `foot_nc`, `limit_held_closed_no`, `limit_held_open_nc` (`contactNo`/`contactNc`, 2) ; l'existant `ansi.ctl.float_switch`, `pressostat`, `thermostat`, `prox_2w/3w` est relu pour déterminer la variante déjà couverte |
| `ansi/term_a.json` (« Bornes et connecteurs », `X`) | `ansi.term.terminal` (`terminal`, 2, lien [1, 2]) ; `plug_2p`, `receptacle_2p`, `plug_3p`, `receptacle_3p`, `plug_4p`, `receptacle_4p` (`connector`, n) ; `splice` (`generic`, 2, lien) ; `chassis_ground` (`earth`, 1, lettre vide) |
| `ansi/elec_a.json` (« Électronique et composants ») | `ansi.elec.resistor` (`R`), `resistor_variable` (`R`, 3), `capacitor`, `capacitor_polar` (`C`), `inductor` (même lettre que `iec.elec.inductor`), `diode`, `zener`, `led`, `rectifier_bridge` (`V`, 4), `heater_element` (`E`) — tous 2 broches sauf mention |

**JIC** : aucun ajout (JIC est retiré ; NFPA 79 renvoie aux symboles IEEE 315 / ANSI couverts par la famille `ansi`). **NF C 15-100**, **fluides** : aucun ajout (hors périmètre du bloc).

### 3.3 Règles
- Format et contraintes inchangés (`docs/symbols-guide.md` : broches sur la grille de 2,5 mm, ≤ 60 × 60 mm, `coil`/`contactNo`/`contactNc` = 2 broches, `contactCo` = 3, `id` uniques, trait aboutissant à chaque broche). Chaque fichier passe `tools\SymbolCheck` avec code 0.
- **Annotations sans broche** (`conn_a`) : autorisées par le format (`connectionPoints` vide) ; elles n'interviennent dans aucun moteur.
- **Liens internes** : un symbole posé **en série** sur un conducteur (blindé, paire, coaxial, borne, épissure) porte des `internalLinks` pour que le potentiel traverse ; la fibre optique n'en porte pas.
- **Sources** (section ajoutée au guide) : par famille, la référence publique consultée — « IEC 60617 (base de données publique), instruments de mesure / sécurité / conducteurs » ; « IEEE 315 / ANSI Y32.2, NEMA ICS 19 » pour `ansi` — avec la mention « Forme recréée par LammeCAD ; conformité graphique **À VALIDER par un électricien/BE avant usage réel** ». Aucun numéro d'identifiant normatif n'est cité s'il n'a pas été vérifié dans la source.
- Bibliothèque : reconstruite automatiquement (`LibraryBuilder`, date des assets) ; aucun changement de code.

### 3.4 Critères d'acceptation L5-a
SA1 tous les `assets/symbols/**/*.json` se chargent par `LibraryBuilder.Build` dans un `.vlib` temporaire sans erreur ; clés uniques sur toute la bibliothèque. SA2 chaque clé du § 3.2 effectivement ajoutée existe avec son rôle, son nombre de broches et sa catégorie (table de test explicite ; les variantes ANSI écartées pour doublon sont listées dans le test avec leur clé existante équivalente). SA3 broches sur la grille de 2,5 mm, encombrement ≤ 60 mm, `internalLinks` ne citant que des broches existantes. SA4 rendu Skia raster → PNG (`artifacts/render-tests/symbols-<fichier>.png`) : chaque nouveau symbole dessine au moins un pixel non blanc, entièrement dans sa boîte déclarée + 1 mm. SA5 potentiels : deux fils reliés par `iec.conn.shielded_conductor` (resp. `ansi.term.terminal`) forment **un** potentiel ; par `iec.conn.fiber_optic`, **deux**. SA6 aucun mot interdit (liste d'`AuditTests`) dans les fichiers ajoutés. SA7 images de référence existantes inchangées ; si un test existant compte les symboles, il est mis à jour et l'écart est signalé dans le commit.

## 4. L5-b Catalogues fabricants **[CRITIQUE]** (versionnage, entrées non fiables)

### 4.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Catalog/CatalogVersions.cs` (nouveau) | `CatalogVersion`, `CatalogChange`, `CatalogRollback.Plan` (pur) |
| `src/LammeCAD.Domain/Catalog/ArticleDuplicates.cs` (nouveau) | doublons probables (pur) |
| `src/LammeCAD.Domain/Catalog/CatalogDiff.cs` (nouveau) | aperçu d'un import JSON : ajoutés / modifiés / inchangés / rendus obsolètes |
| `src/LammeCAD.Domain/Catalog/ArticleCatalog.cs` | `ArticleQuery.SymbolKey` (paramètre optionnel ajouté **en fin**, défaut « ») et filtre dans `ArticleSearch.Run` |
| `src/LammeCAD.Domain/Exchange/ImportPlan.cs` | `ImportOptions.ObsoleteMissingOfManufacturer` (optionnel en fin, défaut `false`) |
| `src/LammeCAD.Domain/Exchange/ImportPlanner.cs` | `ArticlePlanner` : avertissements `article.probable-duplicate`, `article.symbol-unknown` ; option « obsolètes absents » |
| `src/LammeCAD.Domain/Exchange/ImportMapping.cs` (nouveau) | profil de correspondance `lammecad.import-mapping/1` : `TryDecode`, `Encode`, `Apply(TabularTable) → ColumnOverrides` |
| `src/LammeCAD.Application/Exchange/ExchangePorts.cs` | `IArticleCatalogEditor` : `UpsertMany(…, CatalogVersionInfo info)`, `Versions`, `History(id)`, `Rollback(plan)` |
| `src/LammeCAD.Application/Exchange/ImportService.cs` | passe `CatalogVersionInfo` (nom de fichier sans chemin, nombre de lignes, profil) à `UpsertMany` |
| `src/LammeCAD.Application/Articles/CatalogVersionService.cs` (nouveau) | liste, aperçu et application d'un retour arrière ; aperçu et import JSON versionné |
| `src/LammeCAD.Infrastructure/Articles/SqliteArticleCatalog.cs` | tables d'historique, version dans chaque écriture, rétention, `Rollback` |
| `src/LammeCAD.Infrastructure/Import/ImportMappingStore.cs` (nouveau) | profils dans `%APPDATA%\LammeCAD\import-mappings` |
| `src/LammeCAD.UI/ImportWindow.cs` | profils : charger / enregistrer / supprimer ; case « marquer obsolètes les articles absents du même fabricant » (articles seulement) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Reports.cs` | commandes § 4.4 dans `RegisterReportCommands` ; `ImportArticles` (JSON) passe par l'aperçu versionné ; `AssignArticle` : filtre « compatibles avec le symbole » |
| `src/LammeCAD.UI/CatalogVersionWindows.cs` (nouveau) | fenêtres Versions et Doublons |
| `assets/articles/exemple-catalogue-fictif.csv`, `assets/articles/exemple-catalogue-fictif.mapping.json` (nouveaux) ; `assets/articles/README.md` | jeu d'exemple fictif (§ 4.3) |
| tests : `tests/LammeCAD.Domain.Tests/Catalog/CatalogRollbackTests.cs`, `ArticleDuplicatesTests.cs`, `CatalogDiffTests.cs`, `ImportMappingTests.cs` ; `tests/LammeCAD.Infrastructure.Tests/CatalogVersioningTests.cs`, `ImportMappingStoreTests.cs`, `ExampleCatalogTests.cs` ; `tests/LammeCAD.Application.Tests/CatalogVersionServiceTests.cs` ; `tests/LammeCAD.UI.Tests/CatalogCommandsUiTests.cs` (nouveaux) ; tests `SqliteArticleCatalog`/`ImportPlanner` existants verts | |

### 4.2 API
```csharp
// Domain/Catalog/CatalogVersions.cs
public enum CatalogChangeKind { Create, Edit, Delete, ImportJson, ImportTable, Rollback }
public sealed record CatalogVersionInfo(CatalogChangeKind Kind, string Label, string Source = "", string Profile = "");  // Source = nom de fichier sans chemin
public sealed record CatalogVersion(long Id, DateTimeOffset CreatedUtc, CatalogChangeKind Kind, string Label, string Source, string Profile,
                                    int Added, int Changed, int Obsoleted, int Removed);
public sealed record CatalogChange(long Version, string Key, Article? Before, Article? After);
public sealed record CatalogRollbackPlan(long Target, ValueList<Article> Upserts, ValueList<string> Deletes,
                                         ValueList<Article?> Expected, ValueList<string> Refusals) { public bool IsRefused => Refusals.Count > 0; }
public static class CatalogRollback {
    public const int MaxVersions = 200;
    public static CatalogRollbackPlan Plan(IArticleCatalog current, IReadOnlyList<CatalogVersion> versions, IReadOnlyList<CatalogChange> changesAfterTarget, long target); }
// Domain/Catalog/ArticleDuplicates.cs
public enum DuplicateReason { CompactReference, SupplierReference }
public sealed record DuplicateGroup(DuplicateReason Reason, string Signature, ValueList<string> Keys);
public static class ArticleDuplicates {
    public static string Compact(string reference);                       // CatalogText.Key sans aucun caractère non lettre/chiffre
    public static IReadOnlyList<DuplicateGroup> Find(IEnumerable<Article> articles);
    public static IReadOnlyList<DuplicateGroup> FindAgainst(IArticleCatalog catalog, IEnumerable<Article> incoming); }
// Domain/Catalog/CatalogDiff.cs
public sealed record CatalogDiffResult(ValueList<Article> Added, ValueList<Article> Changed, int Unchanged, ValueList<Article> Obsoleted,
                                       ValueList<DuplicateGroup> Duplicates, ValueList<string> Errors);
public static class CatalogDiff { public static CatalogDiffResult Compute(IArticleCatalog current, ArticleFile incoming, bool obsoleteMissingOfManufacturer); }
// Domain/Exchange/ImportMapping.cs
public sealed record ImportMapping(string Name, ExchangeKind Kind, ValueMap Columns);   // en-tête du fichier → champ du schéma
public static class ImportMappingCodec {
    public const int MaxBytes = 64 * 1024, MaxDepth = 8, MaxColumns = 256;
    public static Result<ImportMapping, string> TryDecode(ReadOnlySpan<byte> json); public static byte[] Encode(ImportMapping m); }
// Application/Exchange/ExchangePorts.cs (IArticleCatalogEditor, ajouts)
void UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before, CatalogVersionInfo info);   // l'ancienne surcharge délègue avec Kind = ImportTable
IReadOnlyList<CatalogVersion> Versions { get; }   bool HistoryUsable { get; }
IReadOnlyList<CatalogChange> ChangesAfter(long target);
void Rollback(CatalogRollbackPlan plan);           // état attendu contrôlé dans la transaction → StaleCatalogException
```

### 4.3 Règles
- **Le catalogue reste hors projet** (ADR-0007 § 1) et **hors annulation du document** (ADR-0012 § 7) ; le versionnage est son mécanisme de retour arrière. Le projet ne mémorise aucune version de catalogue (une base changée change la nomenclature : comportement voulu).
- **Schéma** : tables ajoutées à la volée (`CREATE TABLE IF NOT EXISTS`) à la **première écriture** dans la même transaction SQLite : `catalog_versions(id INTEGER PRIMARY KEY, created_utc TEXT, kind TEXT, label TEXT, source TEXT, profile TEXT, added INT, changed INT, obsoleted INT, removed INT)` et `catalog_history(version INTEGER, key TEXT, before_json TEXT NULL, after_json TEXT NULL, PRIMARY KEY(version, key))` ; `meta.format` inchangé (`lammecad-articles-library`), `meta.history = 1`. Une version antérieure de LammeCAD ignore ces tables ; un `.vlib` P14 s'ouvre à l'identique (aucune version listée).
- **Chaque écriture** (`Upsert`, `Remove`, `UpsertMany`, `Import`, `Rollback`) écrit sa version et ses lignes d'historique (avant/après, JSON ≤ `MaxRowBytes`) **dans la même transaction** que les articles : échec = rien d'écrit. `Create` écrit la version 1 (`Create`) sans lignes d'historique. Une écriture sans changement effectif n'écrit **aucune** version.
- **Rétention** : au plus `MaxVersions` = 200 ; au-delà, les plus anciennes et leurs lignes sont supprimées dans la même transaction. La copie `.bak` (existante) reste faite avant chaque import.
- **Retour arrière** vers la version `t` (état **après** `t`) : pour chaque clé touchée par une version > `t`, état cible = `before` de la **première** version > `t` qui la touche ; état attendu = `after` de la **dernière**. Cibles sélectionnables : toute version conservée, plus `min − 1` si la plus ancienne conservée n'est pas `Create`. Application : écart entre attendu et fichier → `StaleCatalogException`, rien d'écrit ; sinon écrit une **nouvelle** version `Rollback` (« Retour à la version n ») ; idempotent (retour vers l'état courant = aucune version). Le retour arrière est donc lui-même réversible.
- **Historique illisible** (ligne JSON invalide, ids non croissants, clé non pliée) : le catalogue s'ouvre (articles revalidés comme aujourd'hui), `HistoryUsable = false`, retour arrière refusé avec message ; les nouvelles écritures continuent d'ajouter des versions.
- **Doublons probables** (jamais fusionnés, jamais bloquants) : même `Compact(référence)` pour des clés différentes (« LC1-D09 » / « LC1D09 ») ; même couple (`Fold(Supplier)`, `Fold(SupplierReference)`) non vide pour des clés différentes. Les doublons **exacts** (même clé pliée) restent une **erreur** dans un fichier (ADR-0007 § 2, inchangé). Ordre déterministe (signature puis clés ordinales).
- **Obsolètes absents** (option, défaut désactivée) : articles du catalogue dont le fabricant plié figure dans le fichier mais dont la clé en est absente → `Obsolete = true` (jamais supprimés ; `Replacement` inchangé) ; comptés « rendus obsolètes » dans l'aperçu et la version.
- **Import JSON** (`catalog.import`) : `ArticleJson` existant (bornes ADR-0007 § 11) → `CatalogDiff.Compute` → aperçu (compteurs, doublons, erreurs) → confirmation → `Import` versionné (`ImportJson`). Devise différente : refus (inchangé).
- **Import tableur** (`catalog.import.table` = `file.import.data` pré-réglé sur `ExchangeKind.Articles`) : bornes `TabularReader` inchangées (zip bombs, cellules, formules refusées, encodage affiché et forçable) ; `SpreadsheetText.Restore` appliqué comme aujourd'hui ; application = `UpsertMany(…, ImportTable)`.
- **Profils de correspondance** : `{ "format": "lammecad.import-mapping", "version": 1, "name": "...", "kind": "articles", "columns": { "<en-tête>": "<champ>" } }` ; taille ≤ 64 Kio **avant** lecture, profondeur ≤ 8, ≤ 256 entrées, propriétés uniques (pré-passage `Utf8JsonReader`), en-tête ≤ `TabularReader.MaxCellLength` sans contrôle, champ ∈ `ExchangeSchema.Columns(kind)` sinon refus intégral ; version > 1 → « version plus récente ». Un en-tête du profil absent du fichier est ignoré et signalé ; un profil n'écrase jamais une correspondance saisie après son chargement. Nom 1-64 car., sans `<>:"/\|?*` ni contrôle ni nom réservé Windows ; fichier `<id-ascii>.mapping.json`, écriture atomique (I13).
- **Liaison article ↔ symbole / équipement** : réutilise `Article.SymbolKeys`, `Channels`, `LayoutKey`, `component.article.assign`, `catalog.channels`. Ajouts : avertissement d'import `article.symbol-unknown` pour toute clé de symbole (ou de canal, ou `LayoutKey`) absente de la bibliothèque chargée ; `ArticleQuery.SymbolKey` filtre les articles dont `SymbolKeys` ou un canal citent la clé ; `component.article.assign` propose par défaut les articles compatibles avec le symbole sélectionné (case décochable).
- **Exemple fictif** : `exemple-catalogue-fictif.csv` (UTF-8, `;`, 20 lignes) aux en-têtes volontairement non LammeCAD (« Code article », « Libellé », « Marque », « Prix HT », « Famille », « Réf. fournisseur »), fabricant `EXEMPLE FICTIF`, références `FICTIF-…`, désignations suffixées « (donnée fictive) », dont **deux doublons probables** et **une cellule commençant par `=`** (neutralisée à l'export, jamais évaluée) ; son profil `.mapping.json`. README mis à jour (I18).

### 4.4 Commandes (menu « Catalogue d'articles », F-09)
| Id | Titre fr / en | Règle |
|---|---|---|
| `catalog.import` (existant) | Importer des articles (JSON)… / Import items (JSON)… | désormais aperçu `CatalogDiff` puis version `ImportJson` |
| `catalog.import.table` | Importer un catalogue (CSV, Excel)… / Import catalogue (CSV, Excel)… | fenêtre d'import sur `Articles`, profils ; actif si un catalogue est ouvert |
| `catalog.versions` | Versions du catalogue… / Catalogue versions… | liste (n°, date locale, nature, libellé, source, compteurs), détail des changements d'une version |
| `catalog.rollback` | Revenir à une version du catalogue… / Roll back catalogue… | aperçu (articles rétablis / supprimés), confirmation « non annulable par Ctrl+Z, réversible par une nouvelle version » |
| `catalog.duplicates` | Doublons probables du catalogue / Probable catalogue duplicates | groupes au journal et dans une fenêtre ; aucune écriture |

### 4.5 Critères d'acceptation L5-b
B1 import tableur de l'exemple fictif avec son profil → 20 articles, 1 version `ImportTable` (source = nom de fichier **sans** chemin), 2 avertissements `article.probable-duplicate`, la cellule `=` stockée telle quelle et ré-exportée neutralisée (`Restore(Neutralize(x)) = x`). B2 trois imports successifs puis retour à la version 1 → articles égaux (records, `Updated` exclu) à l'état après version 1 ; une version `Rollback` ajoutée ; retour vers l'état courant → aucune version. B3 FsCheck : suite aléatoire de `Upsert`/`Remove`/`UpsertMany`/`Rollback` ; pour toute version conservée `t`, `Rollback(t)` restitue exactement l'état mémorisé après `t`. B4 modification concurrente (deuxième instance sur le même fichier) entre aperçu et application → `StaleCatalogException`, fichier inchangé. B5 échec injecté pendant l'écriture → ni article ni version écrits. B6 205 versions → 200 conservées, lignes d'historique des 5 plus anciennes supprimées ; cible hors rétention refusée. B7 `.vlib` P14 (sans tables) : ouvert, aucune version ; première écriture crée les tables ; relu par le code P14 (test sur le schéma : tables `meta`/`articles` inchangées). B8 ligne d'historique corrompue → catalogue ouvert, `HistoryUsable = false`, retour arrière refusé avec message. B9 profils hostiles : 65 Kio, profondeur 9, propriété en double, champ inconnu, version 2, en-tête avec contrôle → refus ; 10 000 mutations d'octets → jamais d'exception non gérée. B10 « obsolètes absents » : fabricant A présent dans le fichier sans l'article A-2 → A-2 `Obsolete = true` ; articles du fabricant B intacts ; option désactivée → aucun changement. B11 clé de symbole inconnue → avertissement, import non bloqué ; `ArticleQuery(SymbolKey: "iec.coil.contactor")` ne rend que les articles qui la citent. B12 aucune donnée de fabricant réel dans les fichiers ajoutés (I18).

## 5. L5-c Import DXF **[CRITIQUE]** (fichier non fiable, écriture dans le document)

### 5.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Exchange/Dxf/DxfModel.cs` (nouveau) | modèle neutre lu (en-tête, calques, blocs, entités en unités DXF) |
| `src/LammeCAD.Domain/Exchange/Dxf/DxfReader.cs` (nouveau) | analyse bornée d'un DXF ASCII (`ReadOnlySpan<byte>` → `Result<DxfModel, string>`) |
| `src/LammeCAD.Domain/Exchange/Dxf/DxfColors.cs` (nouveau) | ACI 1-9 (mêmes valeurs que `DxfExport`), couleur vraie (code 420) |
| `src/LammeCAD.Domain/Exchange/Dxf/DxfImportPlanner.cs` (nouveau) | `DxfImportOptions`, `DxfImportPlan`, `Plan` (pur) |
| `src/LammeCAD.Application/Exchange/DxfImportService.cs` (nouveau) | `Preview`, `Replan`, `Apply` (1 transaction) |
| `src/LammeCAD.Application/Exchange/DxfImportPorts.cs` (nouveau) | `IDxfFileSource` (lecture bornée) |
| `src/LammeCAD.Infrastructure/Import/DxfFileSource.cs` (nouveau) | taille vérifiée avant lecture, détection des signatures binaires |
| `src/LammeCAD.UI/ViewModels/MainViewModel.DxfImport.cs` (nouveau), `src/LammeCAD.UI/DxfImportWindow.cs` (nouveau) | `RegisterDxfImportCommands()`, fenêtre d'aperçu |
| tests : `tests/LammeCAD.Domain.Tests/Exchange/DxfReaderTests.cs`, `DxfReaderHostileTests.cs`, `DxfImportPlannerTests.cs` ; `tests/LammeCAD.Application.Tests/DxfImportServiceTests.cs` ; `tests/LammeCAD.Infrastructure.Tests/DxfRoundTripTests.cs` (export `DxfExport` puis import), `DxfFileSourceTests.cs` ; `tests/LammeCAD.Rendering.Tests/DxfImportRenderTests.cs` ; `tests/LammeCAD.UI.Tests/DxfImportUiTests.cs` (nouveaux) ; fichiers d'essai **écrits par les tests** (aucun DXF de tiers versionné) | |

`DxfExport.cs`, `LayerTable.cs`, `LayerPlans.cs`, `Entities.cs` ne sont **pas** modifiés.

### 5.2 API
```csharp
public enum DxfPlacement { Fit, Scale }
public enum DxfLayerMode { Keep, Prefix, Single }
public sealed record DxfImportOptions(EntityId? TargetFolio,                  // nul = nouveau folio (ProjectDefaults.NewFolio, Kind = Other, nom = fichier assaini)
    DxfPlacement Placement = DxfPlacement.Fit, double Scale = 1, Point2 Origin = default,   // Scale : mm par unité DXF après $INSUNITS ; Origin : point du folio où tombe (0,0) DXF
    double UnitlessMillimeters = 1, DxfLayerMode Layers = DxfLayerMode.Keep, string SingleLayer = "DXF", string Prefix = "DXF-");
public sealed record DxfImportPlan(ValueList<Entity> Added, ValueList<string> Refusals, ValueList<string> Warnings,
    ValueMap IgnoredCounts, int ShapeCount, int TextCount, int NewLayerCount, Rect2 BoundsMm) { public long Revision { get; init; } public bool IsRefused => Refusals.Count > 0; }
public static class DxfLimits { public const long MaxFileBytes = 32L * 1024 * 1024; public const int MaxPairs = 4_000_000, MaxLine = 2049,
    MaxEntities = 20_000, MaxVertices = 10_000, MaxBlockDepth = 8, MaxArrayCells = 1_000, MaxText = 4096, MaxLayers = 1_000; public const double MaxCoordinate = 1e9; }
public static class DxfReader { public static Result<DxfModel, string> Read(ReadOnlySpan<byte> data); }
public static class DxfImportPlanner { public static DxfImportPlan Plan(DxfModel model, IReadOnlyList<Entity> document, DxfImportOptions o, Guid seed); }
// Application
public sealed record DxfImportPreview(string FileName, DxfModel Model, DxfImportOptions Options, DxfImportPlan Plan, long DocumentRevision);
public sealed class DxfImportService { DxfImportPreview Preview(string path, DxfImportOptions o); DxfImportPreview Replan(DxfImportPreview p, DxfImportOptions o); int Apply(DxfImportPreview p); }
```

### 5.3 Règles
- **Formats** : DXF **ASCII** seulement (référence DXF publiée), toutes versions `$ACADVER` ; le fichier est lu **une fois** (aperçu rejoué en mémoire, ADR-0012 § 2). Refusés avec message, avant analyse : DXF binaire (sentinelle de 22 octets définie par la référence DXF) ; **format de dessin binaire propriétaire** (signature `AC10` en tête, format DWG) : message « Format de dessin binaire propriétaire non pris en charge : convertissez-le en DXF ASCII avec un outil tiers disposant de la licence adéquate, puis utilisez Importer un dessin DXF. » (§ 7).
- **Bornes** (I14, vérifiées **avant** de matérialiser) : taille ≤ 32 Mio (`FileInfo` puis flux borné) ; ≤ 4 000 000 paires code/valeur ; ligne ≤ 2 049 car. ; code de groupe entier ∈ [0, 1071] ; nombres invariants finis, |v| ≤ 1e9 ; ≤ 10 000 sommets par polyligne ; MTEXT ≤ 4 096 car. ; imbrication de blocs ≤ 8, référence circulaire refusée ; **expansion des `INSERT` comptée en saturation avant développement** (anti-« milliard de rires ») ; tableau `MINSERT` ≤ 1 000 cellules ; total d'entités produites ≤ 20 000, sinon **refus intégral** (jamais de troncature silencieuse). Toute erreur de syntaxe = refus intégral avec n° de ligne.
- **Encodage** : UTF-8 si `$ACADVER` ≥ AC1021 ou BOM UTF-8 ; sinon `$DWGCODEPAGE` `ANSI_1252` (défaut) ; autre page de code → décodage Windows-1252 **signalé** ; `\U+XXXX` décodé ; substituts invalides → U+FFFD ; textes en NFC, contrôles C0/C1, bidi et largeur nulle retirés (règles ADR-0012 § 8).
- **Entités supportées** (espace objet seulement ; espace papier `67 = 1` ignoré) : `LINE` → `GraphicShape.Line` ; `LWPOLYLINE`, `POLYLINE` 2D (+`VERTEX`/`SEQEND`) → `Polyline` (fermée : 1er point répété ; renflement approché par segments, écart ≤ 0,05 mm, ≤ 64 segments par renflement) ; `CIRCLE` → `Circle` ; `ARC` → `Arc` (angles convertis au repère Y vers le bas) ; `ELLIPSE` → `Polyline` (72 segments par tour) ; `TEXT`, `ATTRIB` visible → `TextItem` (hauteur, rotation, justification 72/73 → `TextAnchor`) ; `MTEXT` → un `TextItem` par paragraphe (`\P`), codes de mise en forme retirés, interligne 1,5 × hauteur ; `%%c`/`%%d`/`%%p` → Ø/°/± ; `INSERT` → développement du bloc (échelle, rotation, `BYBLOCK`). **Ignorées et comptées par type** (`IgnoredCounts`) : `SPLINE`, `HATCH`, `SOLID`, `POINT`, `DIMENSION` sans bloc anonyme, `ATTDEF`, `VIEWPORT`, `IMAGE`, `OLE*`, `ACAD_PROXY_ENTITY`, entités 3D, références externes, toute entité inconnue. Extrusion ≠ (0, 0, ±1) → ignorée et comptée ; (0, 0, −1) → miroir en X (OCS). Z ignoré.
- **Unités et placement** : `$INSUNITS` 1 = 25,4 ; 2 = 304,8 ; 4 = 1 ; 5 = 10 ; 6 = 1 000 mm par unité ; 0, absent ou autre → `UnitlessMillimeters` (signalé). `Fit` (défaut) : boîte englobante mise à l'échelle uniforme dans la zone utile du folio (`FolioFrame.InnerMargin`), centrée ; `Scale` : `y_folio = Origin.Y − y·s`, `x_folio = Origin.X + x·s`. Hauteur de texte bornée à [0,5 ; 100] mm (signalé). Entités hors feuille acceptées, comptées et signalées. `ZOrder` au-dessus de l'existant, ordre du fichier conservé.
- **Calques → calques LammeCAD (L4-e)** : `Keep` (défaut) : nom DXF assaini (contrôles retirés, rogné, ≤ 64 car.) ; `"0"` → `"0"` ; préfixe réservé `VC_` ou `gen.` → préfixé `DXF-` ; nom encore refusé par `LayerTable.CheckName` → `DXF-<n>` ; correspondance insensible à la casse (deux calques DXF « A »/« a » fusionnent, signalé). `Prefix` : `Prefix + nom`. `Single` : tout sur `SingleLayer`. Un calque **existant** n'est jamais modifié ; un calque **nouveau** reçoit une `LayerDefinition` seulement s'il porte au moins une entité importée : `Visible = false` si le calque DXF est éteint (couleur négative) ou gelé (bit 1 de 70) ; `Color` = ACI 1-6, 8, 9 (ACI 7 et ACI 10-255 → `null`, comptés « couleur ignorée ») ou couleur vraie ; jamais verrouillé. Dépassement de `LayerTable.MaxLayers` → refus intégral.
- **Couleurs et traits d'entité** : `BYLAYER` → noir par défaut `0xFF000000` (la couleur du calque L4-e s'applique au dessin) ; `BYBLOCK` → couleur de l'`INSERT` ; ACI explicite 1-6, 8, 9 → ARGB ; 7 → noir ; 10-255 → noir, compté ; 420 → ARGB exact. Épaisseur (370) en 1/100 mm bornée [0,05 ; 2] ; `BYLAYER`/défaut → 0,25. Type de ligne (nom, motif ignoré) : contient `DASH`/`HIDDEN` → `Dash`, `CENTER`/`DASHDOT` → `DashDot`, `DOT` → `Dot`, sinon `Solid`.
- **Application** : identifiants dérivés de `seed` (aperçu indépendant de l'ordre de rejeu) ; **une** transaction « Importer le DXF « nom » » qui ajoute le folio éventuel, les `LayerDefinition` et les entités ; plan refusé → aucun `ChangeSet` ; document modifié depuis l'aperçu → `StalePlanException`. Toute entité produite est validée par `ProjectDocument` (comme un collage). Undo = état initial exact.
- **I20** : aucun objet électrique créé ; un `LINE` qui coïncide avec une broche n'est **pas** un fil.

### 5.4 Commande (menu Fichier, F-14)
`file.import.dxf` — Importer un dessin DXF… / Import DXF drawing… : sélecteur de fichier, aperçu Skia, compteurs (formes, textes, calques nouveaux, ignorés par type), unités détectées, options (folio cible / nouveau folio, placement, échelle, mode de calques) ; « Importer » = 1 étape d'annulation.

### 5.5 Critères d'acceptation L5-c
X1 aller-retour : folio de formes et textes → `DxfExport` → import (`Scale`, s = 1, `Origin` = (0, hauteur du folio)) → formes égales à 1e-3 mm près (type, points, rayon, angles), textes égaux (contenu, position, hauteur) ; calques conservés. X2 fichier écrit par le test avec `LINE`, `LWPOLYLINE` à renflement, `CIRCLE`, `ARC`, `ELLIPSE`, `TEXT`, `MTEXT` 2 paragraphes, `INSERT` imbriqué (2 niveaux, rotation 90°, échelle 2) → entités attendues (table explicite) ; `SPLINE` et `HATCH` → `IgnoredCounts` = { SPLINE: 1, HATCH: 1 }. X3 `$INSUNITS` = 1 (pouces) → 1 unité = 25,4 mm ; absent → signalé, 1 mm. X4 calques : « Murs » (ACI 1, éteint) → `LayerDefinition` « Murs » rouge masquée ; « VC_X » → « DXF-VC_X » ; calque existant « Puissance » non modifié ; calque sans entité non créé. X5 1 transaction, undo ≡ état initial, redo ≡ après ; plan refusé → aucun `ChangeSet` ; document modifié après l'aperçu → `StalePlanException`. X6 I20 : potentiels, repères, rapport des fils et vérification identiques avant/après import d'un DXF qui recouvre des broches. X7 hostiles : 33 Mio, ligne de 3 000 car., code 9999, `NaN`, 1e300, bloc auto-référent, 10 niveaux d'`INSERT`, `INSERT` 100 × 100 × 100 (expansion > 20 000) → refus avec message, aucun `ChangeSet` ; DXF binaire et signature `AC10` → message de conversion. X8 10 000 mutations d'octets d'un DXF valide → jamais d'exception non gérée. X9 texte avec `\U+00E9`, `%%c`, contrôle U+0007, U+202E → « é », « Ø », contrôles retirés ; page de code `ANSI_1251` → signalée. X10 rendu raster PNG de l'import X2 non vide et dans la feuille ; images de référence existantes inchangées.

## 6. L5-d Synoptique multi-tableaux

### 6.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/SingleLine/SynopticGenerator.cs` (nouveau) | `SynopticOptions`, `Plan` (pur, `PageBuilder` existant) |
| `src/LammeCAD.Application/Power/PowerService.cs` | `GenerateSynoptic(SynopticOptions?)` (réutilise `ApplyPlan`) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Power.cs` | `sld.synoptic.generate` dans `RegisterPowerCommands` |
| `src/LammeCAD.UI/PowerWindow.cs` | bouton « Synoptique » à côté de `sld.generate` |
| tests : `tests/LammeCAD.Domain.Tests/Power/SynopticGeneratorTests.cs` ; `tests/LammeCAD.Application.Tests/SynopticServiceTests.cs` ; `tests/LammeCAD.Rendering.Tests/SynopticRenderTests.cs` (nouveaux) | |

### 6.2 API
```csharp
public sealed record SynopticOptions(double Width = 420, double Height = 297) { public const double MinWidth = 297, MinHeight = 210; }
public static class SynopticGenerator {
    public const string Layer = "gen.syn";
    public static readonly EntityId Owner;          // GUID constant (Id dérivés des pages : DerivedId.Of(Owner, "page/k"))
    public const double BoxWidth = 60, BoxHeight = 30, HGap = 15, LevelGap = 35;
    public static GeneratedFolioPlan Plan(IEnumerable<Entity> entities, SynopticOptions? options = null); }
// PowerService
public SingleLineOutcome GenerateSynoptic(SynopticOptions? options = null);   // 1 transaction « Générer le synoptique » ; déjà à jour → aucun ChangeSet
```

### 6.3 Règles
- **Minimum utile** : arbre d'alimentation des `Board` par `SupplyCircuit` (modèle et bilan existants, ADR-0009 § 6) ; **primitives seulement** (`GraphicShape`, `TextItem`), aucun symbole, aucune broche → aucune anomalie de potentiel, aucun effet électrique (I21).
- **Contenu** : un cadre par tableau (repère, description, `Location` préfixée « + », armoire liée par `Enclosure.BoardId` : « armoire +loc », U / phases / SLT par `SingleLineGenerator.EarthingText`, `RatedCurrent` si > 0, Ib du tableau et anomalies `PowerReport` du tableau en libellé court) ; une liaison orthogonale parent → enfant étiquetée par le départ (`Circuit.Tag`, protection : nature + calibre + courbe, câble : référence, section, longueur) ; textes au format français existant de `CircuitTable`. Bandeau permanent sur chaque page : « Calculs d'aide à la conception, à valider par une personne compétente » (règle PARITY Tableaux).
- **Racines** : tableaux sans `SupplyCircuit`, à lien pendant (`MissingSupplyCircuit`, mention « alimentation introuvable ») ou membres d'une boucle (`SupplyCycle`, lien ignoré, mention « boucle d'alimentation »). Aucune exception.
- **Disposition** (déterministe, invariante par permutation de l'entrée) : enfants triés par (`Circuit.Order`, repère naturel, Id) ; arbre « rangé » (feuilles à pas `BoxWidth + HGap`, parent centré sur ses enfants, niveaux à pas `BoxHeight + LevelGap`) ; capacité d'une page = ⌊zone utile / pas⌋ feuilles et ⌊hauteur utile / pas de niveau⌋ niveaux ; pagination par sous-arbres racines dans l'ordre (repère naturel) ; un sous-arbre trop large ou trop profond est coupé : la suite part sur une page suivante sous un cadre de rappel en tirets « suite de <repère> », et la liaison coupée porte « → page n ».
- **Folios** : `FolioKind.Synoptic`, titres « Synoptique — page n », calque `gen.syn`, Id dérivés d'`Owner` ; régénération = diff (`PageBuilder.Diff`), idempotente ; pages en trop supprimées sauf si elles portent du contenu utilisateur (règle `ApplyPlan` existante) ; aucun tableau → aucune page (pages existantes retirées). Format ≥ 297 × 210 mm sinon refus avec message.

### 6.4 Commande (menu « Tableaux et circuits », F-10)
`sld.synoptic.generate` — Générer le synoptique multi-tableaux / Generate multi-board overview (actif s'il existe au moins un tableau).

### 6.5 Critères d'acceptation L5-d
S1 doré : TGBT → TD1, TD2 ; TD1 → TD11 → 1 page, 4 cadres aux positions attendues (table de coordonnées), 3 liaisons étiquetées par les départs (textes exacts). S2 régénération immédiate → 0 changement, aucune étape d'annulation ; modification d'un départ → seuls les textes concernés changent ; undo exact. S3 boucle TD1 ↔ TD2 et lien pendant → racines mentionnées, aucune exception. S4 permutation aléatoire des entités (FsCheck) → plan identique. S5 8 tableaux en peigne sous le TGBT (A3, 5 feuilles par page) → 2 pages : page 1 = TGBT + TD1…TD5 et « → page 2 » ; page 2 = cadre de rappel en tirets « suite de TGBT » + TD6…TD8 ; 18 tableaux → 4 pages, 3 cadres de rappel, renvois « → page 2 », « → page 3 », « → page 4 ». S6 contenu utilisateur posé sur une page générée conservé à la régénération. S7 I21 : nomenclature, rapports et vérification identiques avant/après génération ; aucun `UnconnectedPin`. S8 rendu raster PNG non vide avec bandeau ; images de référence existantes inchangées.

## 7. Format de dessin binaire propriétaire (DWG) — report documenté
- **Non implémenté** : format non publiquement documenté et soumis à licence ; ADR-0012 § 1 interdit tout format non publiquement documenté. Aucune bibliothèque tierce de lecture n'est intégrée (licence, surface d'attaque).
- **Contournement** : convertir le fichier en **DXF ASCII** avec un outil tiers dont l'utilisateur détient la licence, puis `file.import.dxf`. La détection de signature (§ 5.3) affiche ce contournement.
- **PARITY** : `AuditTests.G1_parity_matrix_names_no_proprietary_product_or_format` interdit le nom de ce format dans `docs/PARITY.md` : la ligne est rédigée de façon générique (« Importer un format de dessin binaire propriétaire », id `file.import.binary-drawing`, statut `à faire`, Test : « report (PROGRESS.md P15) : format sous licence non publiquement documenté ; contournement : conversion externe en DXF ASCII puis `file.import.dxf` »). Ligne ajoutée par L5-c. L'aide utilisateur (`docs/user/fr`) reprend la même formulation générique.

## 8. ADR-0019 (commit préalable, Opus) — contenu
1. Catalogue versionné **dans le `.vlib`** (journal en ajout seul, même transaction que les articles, rétention 200, retour arrière = nouvelle version, historique corrompu non bloquant) ; le projet n'épingle aucune version.
2. Doublons : exacts = erreur (inchangé) ; probables (référence compacte, référence fournisseur) = avertissement, jamais fusionnés.
3. Aucune donnée de fabricant embarquée ; seuls des jeux fictifs marqués (I18) ; l'utilisateur fournit ses catalogues.
4. Import DXF : ASCII seulement, lecteur pur dans le Domain sans bibliothèque tierce, bornes § 5.3, refus intégral plutôt que troncature, géométrie seulement (I20), calques DXF → `LayerDefinition` nouvelles uniquement.
5. Format de dessin binaire propriétaire refusé par signature, contournement documenté (§ 7).
6. Synoptique en primitives sur `gen.syn` (et non en symboles, contrairement à l'unifilaire ADR-0009 § 10) : aucune broche, donc aucune anomalie de potentiel ni effet électrique.
7. Symboles : JIC gelé (couvert par `ansi`) ; aucun symbole existant modifié ; sources publiques citées par famille, conformité graphique À VALIDER.

## 9. Revue [CRITIQUE] — points à vérifier par le `reviewer`
L5-b : version écrite dans **la même** transaction SQLite que les articles ; aucune écriture sans version (hors `Create`) ; `Rollback` contrôle l'état attendu dans la transaction ; FsCheck B3 ; historique corrompu non bloquant ; profils validés champ par champ ; aucun chemin complet stocké ; anti-formule à l'export conservée. L5-c : toutes les bornes vérifiées **avant** allocation (expansion d'`INSERT` en saturation) ; aucun `catch` générique masquant une erreur de programmation ; aucune entité électrique ; refus = aucun `ChangeSet` ; décodage sans exception ; aucun DXF tiers versionné. L5-d (revue normale) : idempotence, permutation, bandeau. L5-a (revue normale) : liens internes corrects, pas de doublon fonctionnel, aucune copie.

## 10. Reports décidés (hors P15)
Lecture du format de dessin binaire propriétaire (§ 7) ; `SPLINE`, `HATCH`, `SOLID`, cotes et espace papier DXF ; export DXF par blocs ; reconnaissance de symboles dans un DXF importé (lignes → fils/symboles) ; épinglage d'une version de catalogue par projet ; fusion assistée des doublons ; téléchargement de catalogues en ligne ; synoptique géographique (plan de masse) et liaisons par câbles P5 ; nouveaux symboles JIC, NF C 15-100 et fluides.

## 11. Décisions ouvertes — valeurs retenues par défaut (révisables par l'utilisateur)
1. Versionnage du catalogue dans le `.vlib` lui-même (tables ajoutées sans migration), 200 versions, retour arrière par nouvelle version ; pas de version épinglée dans le projet.
2. Doublons probables = avertissements non bloquants (référence compacte, référence fournisseur) ; doublons exacts = erreur.
3. « Marquer obsolètes les absents du même fabricant » : option, **désactivée** par défaut ; jamais de suppression.
4. Profils de correspondance utilisateur en JSON dans `%APPDATA%\LammeCAD\import-mappings`, hors projet.
5. Exemple fictif : un CSV « étranger » + profil, fabricant `EXEMPLE FICTIF` ; la base `DEMO` existante est conservée.
6. DXF : ASCII seul ; placement « ajuster à la feuille » par défaut ; calques DXF conservés (`Keep`) ; entités non supportées ignorées et comptées ; dépassement de borne = refus intégral.
7. Couleurs DXF : ACI 1-9 et couleur vraie seulement, le reste au noir par défaut (pas de palette 256 embarquée).
8. Format binaire propriétaire : refusé, contournement par conversion externe documenté ; aucun lecteur tiers.
9. Synoptique : primitives, arbre par `SupplyCircuit`, pagination par sous-arbres avec renvois « → page n », bandeau d'avertissement.
10. Symboles : 7 fichiers (IEC mesure, sécurité machine, conducteurs ; ANSI mesure, capteurs, bornes, électronique), ≈ 64 symboles ; JIC, NF C 15-100 et fluides inchangés.
