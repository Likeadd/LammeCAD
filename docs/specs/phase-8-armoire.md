# Spécification phase 8 — implantation d'armoire (F-12)

Décision d'architecture : ADR-0010. Modules **[CRITIQUE]** de la phase : intégrité `ProjectDocument` et persistance des nouvelles entités, undo/redo des outils d'implantation, liaison nomenclature. Ils sont relus par un `reviewer` qui ne les a pas écrits.

Code Domain : `src/LammeCAD.Domain/Entities/LayoutEntities.cs`, `src/LammeCAD.Domain/Layout/`. Tests : `tests/LammeCAD.Domain.Tests/Layout/`, `tests/LammeCAD.Application.Tests/Layout*Tests.cs`, `tests/LammeCAD.Infrastructure.Tests/LayoutExportTests.cs`, `tests/LammeCAD.Rendering.Tests/LayoutRenderTests.cs`, `tests/LammeCAD.UI.Tests/LayoutUiTests.cs`.

Conventions : unités **mm** (double, fini). Repère de face : origine au coin haut-gauche de la face, X vers la droite, Y vers le bas. Les moteurs sont des fonctions pures. Entrée : `entities` = tout le document. Entité nulle ou Id en double → `ArgumentException`. Une incohérence métier est **signalée** (`LayoutIssue`), jamais levée.

## 1. Périmètre

**Dans P8** : armoire (dimensions, plaque), vues de face (porte) et de fond (plaque) sur folio `Layout`, placement des appareils, borniers, automates/cartes, rails DIN, goulottes, accessoires ; accrochage (grille de face, axe de rail, bords) ; rotation par quart de tour ; cotes ; contrôles géométriques ; liste d'implantation ; contribution à la nomenclature ; exports Excel/CSV/PDF/PNG ; panneau « À placer ».

**Hors P8** (à noter dans `docs/PROGRESS.md` comme reports) :
- thermique réelle (dissipation, échauffement IEC 61439-1 § 10.10, IEC/TR 60890), ventilation, climatisation, filtres ;
- distances d'isolement et lignes de fuite (IEC 60664-1), degré IP/IK, tenue au court-circuit, vérifications de conception IEC 61439, et toute autre norme de sécurité ;
- taux de remplissage des goulottes, routage des fils, longueurs de fils en armoire ;
- disposition automatique (`layout.auto.arrange`, F-22), export DXF (`layout.export.dxf`, F-22), zones (`layout.zone.create`), synchronisation automatique avec la nomenclature (`layout.bom.sync` : P8 livre seulement la liste « À placer » et l'anomalie `Unplaced`), vues de côté, 3D, plusieurs plaques par armoire, perçage de porte ;
- graphisme d'implantation issu de `Article.LayoutKey` (rectangle générique seulement) ; placement borne par borne (le bornier est placé en entier) ; article d'une carte d'E/S (`IoModule` sans attribut, écart P6) ;
- poids admissible, charge des rails, structure.

**Règle « aucun calcul présenté conforme »** : les contrôles P8 sont **géométriques**, sur des seuils saisis par l'utilisateur (défaut 0) sans source normative. Le panneau et l'export PDF affichent en permanence : « Contrôle géométrique indicatif sur paramètres saisis — ne vaut ni vérification IEC 61439 ni distance d'isolement. » Toute vérification ajoutée plus tard (échauffement, remplissage…) devra rendre un `CalcResult` (ADR-0008 : valeur, verdict, raisons, hypothèses), porter le bandeau `CalcDisclaimer`, avoir ses tables marquées `source` + `// À VALIDER par un électricien/BE avant usage réel` et un test doré. Sans cela, elle n'est pas livrée.

## 2. Modèle (persisté)

```csharp
namespace LammeCAD.Domain.Entities;
enum LayoutFace { Front, MountingPlate }
enum LayoutItemKind { Device, TerminalStrip, Plc, Rail, Duct, Accessory }
sealed record LayoutRules(double MinGap = 0, double EdgeMargin = 0) { string? Error(); }   // chacun fini ∈ [0, 1 000]
sealed record Enclosure : Entity {
    string Location = "";        // aspect IEC 81346 sans « + » (ex. « CAB1 ») ; affiché « +CAB1 »
    string Description = "";
    required double Width; required double Height; required double Depth;      // extérieur, mm
    required double PlateWidth; required double PlateHeight;                   // plaque de montage, mm
    double UsableDepth;          // mm, 0 = profondeur non contrôlée
    string? ArticleRef; EntityId? BoardId /* lien faible vers un Board P7 */;
    LayoutRules Rules = new(); ValueMap Attributes; string? Error(); }
sealed record LayoutItem : Entity {
    required EntityId EnclosureId; LayoutFace Face; LayoutItemKind Kind;
    EntityId? Target;            // lien faible ; nul ⇔ Kind ∈ {Rail, Duct, Accessory}
    Point2 Position;             // coin haut-gauche de l'emprise APRÈS rotation, mm de face
    Rotation90 Rotation;
    Dimensions? Size;            // L × H × P ; obligatoire pour Rail/Duct/Accessory (L = longueur), surcharge sinon
    EntityId? MountedOn;         // rail porteur (même armoire, même face), seulement Kind ∈ {Device, TerminalStrip, Plc}
    string? ArticleRef;          // seulement Kind ∈ {Rail, Duct, Accessory}
    string Label = "";           // texte libre (rail, goulotte, accessoire) ; ignoré pour un élément ciblé
    ValueMap Attributes; string? Error(); }
sealed record LayoutView : FolioEntity {
    required EntityId EnclosureId; LayoutFace Face;
    Point2 Origin;               // position papier (mm folio) du coin haut-gauche de la face
    int ScaleDenominator = 10;   // échelle 1:n, n ∈ {1, 2, 5, 10, 20, 25, 50}
    string? Error(); }
sealed record LayoutDimension : Entity {
    required EntityId EnclosureId; LayoutFace Face; Point2 Start; Point2 End;   // mm de face
    double Offset = 10;          // mm de face, signé, perpendiculaire à Start→End
    string? Error(); }
```
`Dimensions` est celui de `LammeCAD.Domain.Articles`. Discriminants JSON : `enclosure`, `layoutItem`, `layoutView`, `layoutDimension` (ajoutés en fin de liste `JsonDerivedType`). Le constructeur d'armoire n'a aucune dimension par défaut (`required`) : l'interface pré-remplit avec la dernière armoire saisie, jamais avec une valeur inventée.

### Intégrité (`Error()`, vérifiée par `ProjectDocument` à l'ajout, à la mise à jour et au chargement)
| Entité | Règle |
|---|---|
| `LayoutRules` | `MinGap`, `EdgeMargin` finis ∈ [0, 1 000] |
| `Enclosure` | textes non nuls ; `Width`, `Height`, `Depth` ∈ ]0, 10⁵] ; `PlateWidth` ∈ ]0, `Width`], `PlateHeight` ∈ ]0, `Height`] ; `UsableDepth` ∈ [0, `Depth`] ; `Rules` non nul et valide |
| `LayoutItem` | `EnclosureId` désigne une `Enclosure` (document) ; enums définis ; `Position` finie, \|X\|, \|Y\| ≤ 10⁶ ; `Size` nul ou chaque dimension ∈ ]0, 10⁵] ; Kind ∈ {Rail, Duct, Accessory} ⇒ `Target` nul et `Size` non nul ; sinon `Target` non nul et `ArticleRef` nul ; `MountedOn` non nul ⇒ Kind ∈ {Device, TerminalStrip, Plc} et ≠ `Id` ; `Label` non nul |
| `LayoutView` | `EnclosureId` désigne une `Enclosure` ; `FolioId` désigne un `Folio` (règle `FolioEntity` existante) ; `Face` défini ; `Origin` finie ; `ScaleDenominator` dans l'ensemble |
| `LayoutDimension` | `EnclosureId` désigne une `Enclosure` ; points finis ; `Start` ≠ `End` (distance > 1e-6) ; `Offset` fini, \|Offset\| ≤ 10⁵ |

Non vérifiés par le document (signalés par `LayoutChecker`) : `Target`, `MountedOn`, `BoardId`.
Composition : `Remove(enclosure)` est refusé si un `LayoutItem`, une `LayoutView` ou une `LayoutDimension` y est rattaché ; `RemoveCascade(enclosure)` les supprime. `RemoveCascade(folio)` supprime ses `LayoutView` et **jamais** les `LayoutItem`. Supprimer un rail laisse les `MountedOn` pendants. La commande `layout.item.delete` les remet à nul dans la même transaction.

## 3. Moteurs Domain (`namespace LammeCAD.Domain.Layout`)

### 3.1 Résolution de cible et d'encombrement
```csharp
enum SizeSource { Override, Article, Computed, Unknown }
sealed record ResolvedSize(double Width, double Height, double Depth, SizeSource Source, string Detail);   // avant rotation
sealed record LayoutTargetInfo(EntityId? DeviceId, string Tag, string Location, string ArticleText, bool Valid);
static class LayoutSizes {
    ResolvedSize Resolve(LayoutItem item, LayoutContext ctx);
    Rect2 Footprint(LayoutItem item, ResolvedSize size);   // Rotation 90/270 : largeur et hauteur échangées
}
sealed class LayoutContext { static LayoutContext Create(IEnumerable<Entity>, ISymbolCatalog, IArticleCatalog);
    LayoutTargetInfo Target(LayoutItem item); }   // index et DeviceModel construits une seule fois
```
- **Cible** : Kind `Device` → `Component` ou `SymbolInstance`. Un symbole est ramené à son équipement (`DeviceModel`, spec P4). Un symbole qui porte un `ComponentId` est valide, mais l'identité retenue est celle de l'équipement. Kind `TerminalStrip` → `TerminalStrip`. Kind `Plc` → `PlcDevice` ou `IoModule`. Le type ne correspond pas : `InvalidTarget`. Cible absente : `MissingTarget`. `DeviceId` = `Device.Id` (P4), sinon l'Id de la cible. Il sert aux doublons et à « non placé ».
- **Repère et localisation** : lus sur la cible (`Device.Tag` / `TerminalStrip.Tag` / `PlcDevice.Tag` / `IoModule.Tag`). Localisation par `ReportContext.Aspects` (même règle que la nomenclature P6), ou `TerminalStrip.Location` sans `+`.
- **Encombrement**, dans l'ordre :
  1. `Size` non nul → `Override`.
  2. Device / Plc (`PlcDevice`) : entrées d'articles **de la nomenclature** (`ChannelLinker.DeviceArticles` pour un équipement, `ProjectArticleRefs.Read` pour un automate). Si **toutes** les entrées résolues ont un `Size` : L = Σ (Lᵢ × quantité arrondie à l'entier supérieur), H = max Hᵢ, P = max Pᵢ → `Article`. Les accessoires sont ignorés. Aucune entrée, article inconnu ou `Size` absent → `Unknown` (Detail : la référence en cause).
  3. TerminalStrip : bornes du bornier dans l'ordre de `TerminalNumbering` (P5). L = Σ des L des articles des bornes (`TerminalRef` comme la nomenclature) + L de l'article du bornier s'il existe. H et P = max → `Computed`. Une borne sans dimension → `Unknown`. Un bornier sans borne → `Unknown`.
  4. `IoModule` sans `Size` → `Unknown` (écart P6 connu).
- Dimension `Unknown` : élément **exclu** des contrôles géométriques (sauf `MissingTarget`/`InvalidTarget`/doublons). Le projecteur le dessine comme un carré de 20 mm de face, en tirets, avec « ? ». Ce marqueur n'est jamais une donnée du modèle.

### 3.2 Contrôles (`LayoutChecker`)
```csharp
enum LayoutIssueKind { MissingEnclosure, InvalidEnclosure, InvalidItem, MissingTarget, InvalidTarget, UnknownSize,
    OutsideFace, Overlap, GapViolation, EdgeMarginViolation, DepthExceeded, MissingRail, NotOnRail,
    DuplicatePlacement, LocationConflict, DuplicateEnclosureLocation, DuplicateTag, Unplaced, MissingBoard }
sealed record LayoutIssue(LayoutIssueKind Kind, EntityId Subject, EntityId? Other, string Detail);
sealed record LayoutReport(ValueList<LayoutIssue> Issues) {
    const string Disclaimer = "Contrôle géométrique indicatif sur paramètres saisis — ne vaut ni vérification IEC 61439 ni distance d'isolement."; }
static class LayoutChecker { LayoutReport Check(LayoutContext ctx, EntityId? enclosure = null); }
```
Constante `Eps = 1e-6` mm. Face : `Front` = [0, Width] × [0, Height], `MountingPlate` = [0, PlateWidth] × [0, PlateHeight]. Emprise = `Footprint`. Toutes les comparaisons de longueur utilisent `Eps`.

| Anomalie | Règle (sujet ; `Other`) |
|---|---|
| `InvalidEnclosure` / `InvalidItem` | `Error()` non nul (fichier non fiable) ; l'objet est ignoré ensuite |
| `MissingEnclosure` | Rattachement pendant (fichier non fiable) |
| `MissingTarget` / `InvalidTarget` / `UnknownSize` | § 3.1 |
| `OutsideFace` (« appareil hors armoire ») | L'emprise n'est pas incluse dans la face (tolérance `Eps`). Detail : dépassement max en mm |
| `Overlap` | Deux éléments de la même face, aire d'intersection avec chaque extension > `Eps` (bords jointifs permis). Exception unique : un élément et son rail `MountedOn`. Sujet = plus petit Id ; une anomalie par paire |
| `GapViolation` | `Rules.MinGap` > 0 ; deux éléments sans chevauchement, distance euclidienne entre rectangles < `MinGap` − `Eps`. Paires exclues : même `MountedOn` non nul (appareils jointifs sur un rail) ; élément ↔ son rail. Detail : distance mesurée (3 décimales) |
| `EdgeMarginViolation` | `Rules.EdgeMargin` > 0, élément dans la face, distance au bord < `EdgeMargin` − `Eps` |
| `DepthExceeded` | Face `MountingPlate`, `UsableDepth` > 0, P élément + P rail porteur (s'il existe et est connu) > `UsableDepth` + `Eps` |
| `MissingRail` | `MountedOn` absent, ou n'est pas un `Rail` de la même armoire et de la même face |
| `NotOnRail` | Rail horizontal (rotation 0/180) : l'axe Y du centre du rail n'est pas dans l'intervalle Y de l'élément, ou l'intervalle X de l'élément n'est pas inclus dans celui du rail. Rail vertical : idem en échangeant X et Y |
| `DuplicatePlacement` | Même `DeviceId` placé ≥ 2 fois (toutes armoires et faces confondues) ; sujet chaque élément, `Other` = le plus petit autre Id |
| `LocationConflict` | Localisation de la cible non vide et ≠ `Enclosure.Location`. Comparaison : `Trim`, `+` de tête retiré, ordinal |
| `DuplicateEnclosureLocation` | `Location` non blanc partagé par ≥ 2 armoires |
| `DuplicateTag` | Même armoire : deux `DeviceId` différents de même repère non blanc (Trim, ordinal) |
| `Unplaced` | Seulement si au moins une armoire existe : équipement, bornier ou automate dont la localisation vaut celle d'une armoire et qui n'est placé dans aucune armoire. Sujet : `DeviceId`, `Other` : l'armoire |
| `MissingBoard` | `Enclosure.BoardId` ne désigne pas un `Board` |

Tri : (Kind, Subject, Other, Detail ordinal). Recherche des paires par balayage trié sur X, ou par `QuadTree`. Complexité attendue O(n log n + k). Le résultat ne dépend pas de l'algorithme : le test de propriété le compare à la version O(n²).

### 3.3 Projection pour le rendu (`LayoutProjector`)
```csharp
sealed record LayoutScene(ValueList<FolioEntity> Primitives, ValueList<LayoutHit> Hits);
sealed record LayoutHit(EntityId Source, Rect2 PaperBounds);   // Source = LayoutItem, LayoutDimension ou LayoutView
static class LayoutProjector {
    Point2 ToPaper(LayoutView v, Point2 face);  Point2 ToFace(LayoutView v, Point2 paper);   // paper = Origin + face / n
    LayoutScene Project(LayoutView view, LayoutContext ctx, LayoutReport? report = null); }
```
- Primitives transitoires (`GraphicShape`, `TextItem`) : `FolioId` = celui de la vue, calque `layout.view`, Id dérivés de (vue, source, partie), même schéma que `PageBuilder`. Jamais ajoutées au document.
- Contenu : contour de la face (trait 0,5) ; cotes hors-tout L et H de la face ; rail = rectangle + hachure à 45° ; goulotte = rectangle + peigne (dents tous les 10 mm de face, trait 0,18) ; élément = rectangle + repère centré (hauteur de texte 3,5 mm papier, réduite jusqu'à 1,8 mm, sinon omise) ; inconnu = carré tireté « ? » ; `LayoutDimension` = ligne de cote décalée, flèches et valeur **recalculée** « 1 234 » ou « 12,5 » (mm, au plus 1 décimale, virgule) ; éléments en anomalie (si `report` est fourni) dessinés dans la couleur `Pin` du thème.
- Ordre de dessin : face, goulottes, rails, éléments, cotes. À égalité : Id.
- Invariant : `ToFace(ToPaper(p))` = p à 1e-9 près.

### 3.4 Liste d'implantation (`LayoutTable`)
```csharp
sealed record LayoutRow(EntityId Item, string Enclosure, string Face, string Kind, string Tag, string Article, string Designation,
    string Size, string X, string Y, string Rail, string Quantity, string Issues) { ValueList<string> Cells(); }
sealed record LayoutTable(ValueList<LayoutRow> Rows) { static ValueList<string> Columns;
    static LayoutTable Build(LayoutContext ctx, LayoutReport report, EntityId? enclosure = null); }
```
Colonnes : Armoire, Face, Type, Repère, Article, Désignation, L × H × P (mm), X (mm), Y (mm), Rail, Quantité, Anomalies. Ordre : armoire (`Location` naturel `PowerBalance.CompareNatural`, Id), face (Front puis MountingPlate), Y, X, Id. Nombres : virgule, au plus 1 décimale. Dimension inconnue : « ? ». Quantité : rail/goulotte au mètre = « 1,235 m » (3 décimales), sinon « 1 ». Cible : article lu sur la cible (texte de `ArticleRefText`). Les cellules passent par la neutralisation anti-formules existante à l'export.

### 3.5 Nomenclature (modification de `BomBuilder.Occurrences` et `ProjectArticleRefs`)
- `ProjectArticleRefs.Read/Write/CanHold` : `Enclosure.ArticleRef`, et `LayoutItem.ArticleRef` seulement si `Target` est nul.
- Occurrences ajoutées : `Enclosure` (tag « +Location », localisation = `Location`, quantité 1) ; `LayoutItem` sans cible (tag = `Label`, localisation = celle de l'armoire). Article au mètre : quantité = `Size.Width` / 1 000 arrondie à 3 décimales (règle et bornes de `MaxCableLength` reprises, hors bornes → occurrence en erreur). À la pièce : quantité 1. Accessoires d'article : un niveau, comme P6.
- Un `LayoutItem` **ciblé** ne produit **aucune** occurrence.

## 4. Application

| Élément | Contenu |
|---|---|
| `Application/Layout/LayoutService.cs` | Instantané → `LayoutContext`, `LayoutReport`, `LayoutTable` (mis en cache par révision du document et du catalogue) ; liste « À placer » = cibles `Unplaced`, puis tous les équipements, borniers et automates non placés, triés par repère naturel |
| `Application/Layout/LayoutCommands.cs` | Une méthode = une `Transaction` nommée : `PlaceEnclosure` (armoire + 2 vues côte à côte sur le folio `Layout` courant ; échelle = plus petit n de l'ensemble qui fait tenir les deux faces dans le cadre `FolioFrame` ; refus explicite si aucune échelle ne convient), `PlaceItem`, `AddRail`/`AddDuct`/`AddAccessory`, `Move` (un rail entraîne ses appareils posés), `Rotate` (quart de tour autour du centre de l'emprise), `Mount`/`Unmount`, `AddDimension`, `DeleteItems` (remet à nul les `MountedOn` qui pointent vers un rail supprimé), `DeleteEnclosure` (`RemoveCascade`), `EditEnclosure` |
| `Application/Tools/LayoutPlaceTool.cs` | Aperçu de l'emprise ; accrochage dans l'ordre : axe de rail (centre de l'emprise sur l'axe du rail survolé, `MountedOn` affecté), bords d'éléments voisins (tolérance 2 mm papier), grille de face de 5 mm ; clic = une transaction ; Échap annule sans transaction |
| `Application/Tools/SelectTool.cs` (extension) | Sélection et glissement d'un `LayoutItem` par `LayoutHit` ; delta papier × n → delta face ; après déplacement, `MountedOn` est conservé si l'élément est toujours sur son rail, sinon remplacé par le rail sous l'axe, sinon remis à nul (même transaction) |
| `Application/Scene/SceneIndex.cs` (extension) | Indexe les `LayoutHit` des vues du folio sous l'Id source ; reconstruit à tout changement d'une entité d'implantation, d'une cible ou du catalogue |
| Registre de commandes | `layout.panel.place`, `layout.panel.edit`, `layout.panel.delete`, `layout.component.place`, `layout.rail.add`, `layout.duct.add`, `layout.accessory.add`, `layout.item.rotate`, `layout.item.mount`, `layout.item.delete`, `layout.dimension.add`, `layout.grid.toggle`, `layout.check`, `layout.export` (module F-12) |

Le panneau d'anomalies de potentiel n'est pas concerné (aucun symbole créé). Le moteur de repérage ignore ces entités.

## 5. Infrastructure

| Fichier | Contenu |
|---|---|
| `Infrastructure/Persistence/ProjectStore.cs` | Aucun changement de schéma attendu (table `entities` générique) : à confirmer par le builder, sinon migration numérotée. `folio_id` renseigné pour `LayoutView` (FolioEntity), NULL pour les trois autres. Tests d'aller-retour et d'ouverture d'un `.vcad` P7 |
| `Infrastructure/Export/LayoutExport.cs` | `ExportTable From(LayoutTable t, LayoutReport r)` (titre, bandeau `LayoutReport.Disclaimer` en dernière ligne) ; `WriteExcel`/`WriteCsv`/`WritePdf` via `ReportExport` ; `WritePdf(ExportTable t, byte[]? planPng, string path)` : page 1 = image du plan (PNG, ajustée à la page, proportions conservées), pages suivantes = liste ; écriture atomique (temporaire puis remplacement), comme les exports existants. Le PNG est une entrée non fiable : taille ≤ 50 Mo, décodage en échec → exception explicite, aucun fichier partiel |

## 6. Rendering et UI

| Fichier | Contenu |
|---|---|
| `Rendering/SceneRenderer.cs` (extension) | Pour chaque `LayoutView` du folio : `LayoutProjector.Project`, dessin des primitives par le chemin existant `GraphicShape`/`TextItem` |
| `UI/ViewModels/MainViewModel.Layout.cs` | Enregistrement des commandes, menu « Implantation », panneau « À placer » (glisser vers la vue → `LayoutPlaceTool`), anomalies d'implantation dans le panneau Résultats avec le bandeau `Disclaimer` |
| `UI/ViewModels/LayoutViewModels.cs` | Formulaire d'armoire (dimensions mm, localisation, règles) et liste d'implantation |
| `UI/LayoutWindow.cs` | Fenêtre de liste d'implantation et d'exports (sur le modèle de `PowerWindow`) |

## 7. Invariants (testés)
1. `LayoutChecker`, `LayoutTable`, `LayoutProjector`, `LayoutSizes` : résultats identiques (égalité structurelle) pour toute permutation de l'entrée.
2. Les contrôles ne dépendent ni des vues ni de l'échelle : ajouter, supprimer ou changer l'échelle d'une `LayoutView` ne change pas `LayoutReport`.
3. Aucune duplication : modifier le repère ou l'article d'une cible change la projection, la table et la nomenclature **sans** modifier aucun `LayoutItem`.
4. Nomenclature : ajouter un `LayoutItem` ciblé ne change pas `BomBuilder.Build` ; ajouter un rail d'article au mètre de 1 000 mm ajoute exactement 1,000 m à la ligne de l'article.
5. Undo/redo : toute commande de § 4 forme une étape d'annulation unique. Annuler restaure l'égalité structurelle du document (FsCheck : séquences aléatoires de placer/déplacer/tourner/monter/supprimer).
6. `RemoveCascade(folio)` ne supprime aucun `LayoutItem` ; `RemoveCascade(enclosure)` ne laisse aucun enfant.
7. Aller-retour JSON et `.vcad` sans perte des 4 entités.
8. Rotation : 4 rotations successives rendent l'élément d'origine (position et emprise).

## 8. Critères d'acceptation (mesurables)
- **Doré G1 — emprise et résolution** : contacteur d'article fictif `DEMO-` (L 45, H 80, P 75) + bloc auxiliaire (L 9, H 80, P 75) → emprise 54 × 80 × 75 `Article` ; rotation 90 → 80 × 54. Bornier de 10 bornes de 5,2 mm + article d'extrémité de 1 mm → L = 53 mm `Computed`. Une borne sans dimension → `Unknown`. Littéraux dans le test. Articles construits en mémoire (aucune donnée de constructeur).
- **Doré G2 — contrôles** : armoire 600 × 800 × 250, plaque 550 × 750, `MinGap` 10, `EdgeMargin` 20, `UsableDepth` 200 ; rail horizontal 500 × 35 × 7,5 en (25, 100) ; 8 éléments placés à la main produisant **exactement** la liste attendue (Kind, Subject, Other, Detail) : 1 `OutsideFace` (dépassement 12,0 mm), 1 `Overlap`, 1 `GapViolation` (distance 6,000 mm), 1 `EdgeMarginViolation`, 1 `DepthExceeded` (appareil de 195 mm sur le rail : 195 + 7,5 = 202,5 > 200), 1 `NotOnRail`, aucune anomalie pour deux appareils jointifs sur le même rail, aucune pour un élément et son rail.
- **Doré G3 — cohérence** : K1 placé deux fois (`DuplicatePlacement` × 2) ; Q1 de localisation `+CAB2` placé dans `CAB1` (`LocationConflict`) ; K2 de localisation `+CAB1` non placé (`Unplaced`) ; cible supprimée (`MissingTarget`) ; deux armoires `CAB1` (`DuplicateEnclosureLocation`) ; symbole sans composant et composant de même repère dans la même armoire (`DuplicateTag`).
- **Doré G4 — nomenclature** : projet G2 + armoire d'article `DEMO-ENC-600` + rail `DEMO-RAIL-TS35` au mètre (500 mm) + goulotte `DEMO-DUCT-40` au mètre (2 × 750 mm) → lignes attendues 1 pièce, 0,500 m, 1,500 m. Nomenclature des appareils ciblés **inchangée** par rapport au même projet sans implantation (`BomComparer` sans différence sur ces lignes).
- **Doré G5 — rendu** : PNG de la vue plaque du projet G2 à l'échelle 1:5, comparé à une image de référence versionnée (≤ 0,5 % de pixels dont un canal diffère de plus de 32). Contrôles ponctuels : pixel du contour de face aux coordonnées calculées par `ToPaper` ; pixels d'encre dans l'emprise du repère K1.
- **Doré G6 — exports** : Excel de `LayoutTable` G2 (en-têtes, nombre de lignes, cellules « 54 × 80 × 75 », « 0,500 m », bandeau) ; PDF valide (en-tête `%PDF`, ≥ 2 pages avec plan) ; anti-injection : un `Label` « =CMD() » est exporté neutralisé.
- **Intégrité** : chaque règle du tableau § 2 a un test de refus (ajout, mise à jour, chargement d'un fichier forgé). `Remove(enclosure)` avec enfants refusé.
- **FsCheck** : invariants 1, 2, 5, 7, 8 ; propriété « balayage = O(n²) » sur 200 éléments aléatoires.
- **Performance** (médiane de 5, Debug, collection non parallèle) : 2 000 éléments sur une face → `LayoutChecker.Check` < 200 ms ; `LayoutProjector.Project` < 100 ms ; `LayoutTable.Build` < 100 ms.
- **Application/UI** : scénario automatisé « créer une armoire → placer K1 sur un rail → déplacer le rail (K1 suit) → annuler (une étape) → contrôler → exporter Excel ». Les 14 commandes figurent dans le registre et passent `CommandRegistryTests`. `docs/PARITY.md` (lignes F-12) mis à jour avec le nom du test.
- `dotnet build LammeCAD.sln -warnaserror` sans avertissement ; couverture Domain/Layout > 90 %, Application/Layout > 80 %.

## 9. Découpage pour le builder (un fichier = un agent à la fois)

| # | Couche | Fichiers attendus | Tests attendus | Dépend de |
|---|---|---|---|---|
| T1 [CRITIQUE] | Domain | `Domain/Entities/LayoutEntities.cs` (4 entités, `LayoutRules`, enums, `Error()`), discriminants dans `Domain/Entities/Entities.cs` | `Domain.Tests/Layout/LayoutEntityTests.cs` (Error, JSON aller-retour, JSON forgé) | — |
| T2 [CRITIQUE] | Application | `Application/Documents/ProjectDocument.cs` (intégrité, `ChildrenOf`, `Remove`, `RemoveCascade`) | `Application.Tests/LayoutIntegrityTests.cs` | T1 |
| T3 | Domain | `Domain/Layout/LayoutContext.cs`, `Domain/Layout/LayoutSizes.cs` | `Domain.Tests/Layout/LayoutSizesTests.cs` (G1) | T1 |
| T4 [CRITIQUE] | Domain | `Domain/Layout/LayoutChecker.cs` | `Domain.Tests/Layout/LayoutCheckerTests.cs` (G2, G3, FsCheck, perf) | T3 |
| T5 [CRITIQUE] | Domain | `Domain/Reports/Bom.cs`, `Domain/Catalog/ProjectArticles.cs` | `Domain.Tests/Reports/LayoutBomTests.cs` (G4, invariant 4) | T1 |
| T6 | Domain | `Domain/Layout/LayoutProjector.cs`, `Domain/Layout/LayoutTable.cs` | `Domain.Tests/Layout/LayoutProjectorTests.cs`, `Domain.Tests/Layout/LayoutTableTests.cs` | T3, T4 |
| T7 [CRITIQUE] | Application | `Application/Layout/LayoutService.cs`, `Application/Layout/LayoutCommands.cs` | `Application.Tests/LayoutCommandsTests.cs` (undo FsCheck, rail entraîne, cascade) | T2, T4, T6 |
| T8 | Application | `Application/Tools/LayoutPlaceTool.cs`, extensions `Application/Tools/SelectTool.cs`, `Application/Scene/SceneIndex.cs` | `Application.Tests/LayoutToolTests.cs` | T7 |
| T9 | Infrastructure | `Infrastructure/Export/LayoutExport.cs` ; tests `ProjectStore` | `Infrastructure.Tests/LayoutExportTests.cs` (G6, aller-retour `.vcad`, ouverture P7) | T6 |
| T10 | Rendering | `Rendering/SceneRenderer.cs` (extension) | `Rendering.Tests/LayoutRenderTests.cs` (G5) | T6 |
| T11 | UI | `UI/ViewModels/MainViewModel.Layout.cs`, `UI/ViewModels/LayoutViewModels.cs`, `UI/LayoutWindow.cs` | `UI.Tests/LayoutUiTests.cs` (scénario d'acceptation) | T7 à T10 |
| T12 | Docs | `docs/PARITY.md` (F-12), `docs/PROGRESS.md` (P8, écarts, reports du § 1) | — | T11 |

Relectures : T1+T2, T4, T5, T7 par un `reviewer` qui n'a pas écrit le code (`docs/reviews/review-p8-layout.md`).

## 10. Cas limites à couvrir
- Armoire de dimensions extrêmes (10⁵ mm) : pas de débordement ; échelle refusée proprement.
- Élément exactement jointif au bord de face : pas d'`OutsideFace`.
- Rail vertical.
- Appareil `MountedOn` sur un rail d'une autre face (`MissingRail`) ; rail supprimé hors commande, par un fichier forgé (`MissingRail`).
- Cible `SymbolInstance` dont l'équipement change de repère.
- Composant sans article (`Unknown`).
- Deux vues de la même face sur deux folios.
- Suppression du folio d'une vue, puis annulation.
- `Location` saisi avec `+` par l'utilisateur : normalisé à la comparaison, jamais réécrit.
- Catalogue d'articles changé : les emprises sont recalculées sans transaction (aucune donnée persistée ne change).

## Décisions du builder

Points ambigus ou non précisés tranchés par le builder (option la plus prudente), à confirmer à la relecture :

1. **`DuplicateTag` (G3)** : un symbole sans composant et un composant de même repère forment **un seul** équipement selon les règles P4 (`DeviceModel`) ; le cas ne peut donc pas produire deux `DeviceId`. `DuplicateTag` est testé avec deux composants de même repère dans la même armoire. Sujet = chaque élément concerné, `Other` = plus petit Id d'un élément d'un autre équipement, `Detail` = le repère.
2. **Détails des anomalies** (non fixés par la spec) : `OutsideFace` = dépassement maximal, 1 décimale fixe (« 12,0 ») ; `GapViolation` et `EdgeMarginViolation` = distance mesurée, 3 décimales (« 6,000 ») ; `Overlap` = dimensions de l'intersection (« 20 × 40 ») ; `DepthExceeded` = « total > profondeur utile » (« 202,5 > 200 ») ; `NotOnRail` = texte fixe. `DuplicateEnclosureLocation` : une anomalie par armoire, `Other` = plus petit Id des autres. `Unplaced` : `Other` = armoire de plus petit Id portant cette localisation. `LocationConflict` : `Other` = l'armoire. `MissingTarget`/`InvalidTarget` : `Other` = l'Id de la cible ; `UnknownSize` n'est pas émis pour une cible absente ou invalide.
3. **Dimensions d'article** : une dimension ≤ 0 ou non finie (le validateur de catalogue accepte 0) rend l'encombrement `Unknown`. Un bornier dont l'article déclaré (attribut `article`) est inconnu ou sans dimension est `Unknown`. Une quantité d'article est arrondie à l'entier supérieur pour la longueur (comme les canaux) ; accessoires d'article ignorés.
4. **Cibles** : un composant sans symbole (`UnusedComponents` de P4) est une cible valide et figure dans « À placer » ; une carte d'E/S (`IoModule`) peut être placée (`Plc`) mais ne figure ni dans « À placer » ni dans `Unplaced` (écart P6 : pas d'article).
5. **Cas dorés** : G2 nomme ses appareils `Q1…Q8` (les repères `K1…` de G3/G5 sont remplacés dans les tests de rendu par `Q1`/`Q7`) ; les Id fixes `0x0000000n` rendent l'ordre de tri lisible.
6. **`LayoutChecker`** : API publique supplémentaire `CheckExhaustive` (même résultat par paires O(n²), référence du test de propriété) et `IsOnRail` (partagée avec le déplacement par l'outil de sélection). Filtre `enclosure` : anomalies dont le sujet appartient à l'armoire, plus `Unplaced` dont `Other` est l'armoire.
7. **`PlaceEnclosure`** exige un folio de type `Layout` ; la commande de l'interface propose d'en créer un dans la **même** étape d'annulation. Échelle : plus petite de l'ensemble telle que 12 + (L + Lp)/n + 20 ≤ largeur du cadre intérieur et 12 + max(H, Hp)/n + 32 (cartouche) ≤ hauteur du cadre intérieur.
8. **`Mount`** ne déplace pas l'élément (seul le lien est posé ; un écart à l'axe est signalé par `NotOnRail`) ; le déplacement à la main (`reattach`) conserve, remplace ou retire le rail comme la spec le demande. Les éléments dont la dimension est inconnue gardent leur rail au déplacement.
9. **Zones de sélection** : une même source projetée deux fois sur un même folio n'est indexée qu'une fois (vue de plus petit Id) ; à distance égale, la plus petite zone gagne (un appareil l'emporte sur son rail) ; la face d'une vue ne capture que son contour. Glisser le contour d'une vue translate son `Origin` (`EntityEdit.Translate`).
10. **Rendu** : la couleur des éléments en anomalie est une couleur-témoin (`LayoutProjector.IssueColor`) remplacée par la couleur `Pin` du thème au dessin. `RenderOptions.Layout` fournit le contexte ; sans lui, les vues ne sont pas dessinées. Image de référence G5 régénérable par `LAMMECAD_UPDATE_REFERENCES=1`.
11. **Cotes** : valeur au plus 1 décimale, virgule, milliers séparés par une espace ASCII (« 1 234 »). Cotes hors-tout à 8 mm papier de la face.
12. **Fichier projet** : aucun changement de schéma confirmé (`user_version` reste 1 ; `folio_id` renseigné pour `LayoutView` seulement). Un lecteur P7 n'étant pas disponible, l'ouverture « propre » est testée par un discriminant inconnu (`ProjectCorruptedException`).
13. **PDF** : le bandeau figure en en-tête de **chaque** page ; le PNG est contrôlé (signature, IHDR, ≤ 50 Mo, ≤ 10⁸ pixels), tout échec de décodage lève `InvalidDataException` sans fichier partiel. L'export PDF/PNG de l'interface rend le folio actif (ou le premier folio d'implantation) à 4 px/mm.
14. **Interface** : fenêtre `LayoutWindow` (non modale, double-clic dans « À placer » = outil de placement) au lieu d'un panneau ancré ; le glisser-déposer vers la vue n'est pas implémenté (non vérifiable sans écran). Les anomalies sont écrites dans le journal du panneau Résultats avec le bandeau. Commande supplémentaire `window.layout` (15 au total) ; `edit.delete` passe par `layout.item.delete` pour les éléments d'implantation sélectionnés.
15. **Couverture** (cible Domain/Layout > 90 %, Application/Layout > 80 %) : non mesurée (aucun collecteur de couverture n'est installé dans la solution).
