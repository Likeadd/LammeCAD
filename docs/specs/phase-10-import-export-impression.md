# Spécification phase 10 — import, export, impression (F-14)

Décision d'architecture : ADR-0012. Modules **[CRITIQUE]** de la phase : import qui écrit dans le document (planification, application, entrées non fiables), écriture du catalogue d'articles, export DXF. Ils sont relus par un `reviewer` qui ne les a pas écrits (`docs/reviews/review-p10-import-export-print.md`).

Code Domain : `src/LammeCAD.Domain/Exchange/`, `src/LammeCAD.Domain/Drawing/`, `src/LammeCAD.Domain/Printing/`. Application : `src/LammeCAD.Application/Exchange/`, `src/LammeCAD.Application/Printing/`. Tests : `tests/LammeCAD.Domain.Tests/{Exchange,Drawing,Printing}/`, `tests/LammeCAD.Application.Tests/{Import,Export,Print}*Tests.cs`, `tests/LammeCAD.Infrastructure.Tests/{TabularReaderHostile,ListExport,DxfExport}Tests.cs`, `tests/LammeCAD.Rendering.Tests/{DrawingEquivalence,PdfExport}Tests.cs`, `tests/LammeCAD.UI.Tests/OutputUiTests.cs`.

Conventions : unités **mm** (double, fini) sur le papier et dans le modèle ; longueurs de câble en **m**, sections en **mm²** (inchangé). Repère papier : origine coin haut-gauche du folio, Y vers le bas. Les moteurs sont des fonctions pures. Entrée `entities` = tout le document ; entité nulle ou Id en double → `ArgumentException`. Un défaut de **contenu** d'un fichier importé est **signalé** (`ImportMessage`), jamais levé ; un défaut de **conteneur** (taille, archive, encodage illisible) lève `ImportException` (message français) et n'écrit rien.

## 1. Périmètre

**Dans P10**
- **Import de listes tabulaires** (`.csv`, `.txt`, `.tsv`, `.xlsx`, `.xlsm` lu sans macro) pour quatre natures : **équipements** (`Component`), **bornes** (`Terminal`), **câbles** (`Cable` + `CableCore`), **articles** (catalogue `.vlib`). Lecture → correspondance des colonnes → **aperçu** ligne par ligne (action, changements, messages) → **rapport d'erreurs** → application en **une** transaction (une étape d'annulation) ; articles : une transaction SQLite du catalogue.
- **Export de listes** (Excel multi-feuilles, CSV par nature) au **même schéma** que l'import (aller-retour sans perte).
- **Export PDF des folios par lot** (vectoriel), **export DXF** d'échange (un fichier par folio, ASCII R12), **export DXF d'une face d'armoire** à l'échelle 1:1 (`layout.export.dxf`, report P8).
- **Mise en page d'impression** : format de papier, orientation, marges, échelle (ajuster, réduire seulement, facteur fixe), découpage en tuiles avec recouvrement, pagination, choix des folios, monochrome, pied de page ; **cartouche** déclaratif (2 modèles intégrés) partagé par l'écran, le PDF, le DXF et l'impression ; aperçu et impression Windows.
- Services Application pour tout ce qui précède ; interface minimale (4 fenêtres, 9 commandes).

**Hors P10** (à noter dans `docs/PROGRESS.md` comme reports)
- **Interdit, sans limite de temps** : import ou export de projets, bibliothèques, macros, cartouches ou bases d'un autre logiciel de CAO électrique ; lecture ou écriture de tout format propriétaire ou non publiquement documenté ; reprise de gabarits d'en-têtes, de listes ou de cartouches d'un éditeur. Les colonnes, libellés et modèles de P10 sont **propres à LammeCAD**. Seuls des formats ouverts ou publiquement documentés sont produits : CSV (RFC 4180), Office Open XML (ECMA-376 / ISO/IEC 29500), PDF (ISO 32000), DXF (référence DXF publiée, sous-ensemble ASCII R12).
- Import DXF, PDF, image ; import de schémas ou de folios ; formats d'échange d'ingénierie (AutomationML, IFC, STEP…) ; export SVG/PNG par lot ; export en blocs DXF (`BLOCK`/`INSERT`) ; DXF binaire ou ≥ R2000 (épaisseurs, couleurs vraies) ; liens cliquables et signets PDF (renvois croisés navigables) ; PDF/A ; impression vectorielle par XPS ; cartouches définis par l'utilisateur (fichier `lammecad-titleblock/1`, F-13 `titleblock.insert`), logo ; suppression d'objets par import ; effacement d'un champ par import (une cellule vide = inchangé) ; import des commentaires d'E/S (reste P5 `plc.io.import`, inchangé) ; CLI `lammecad export --pdf|--dxf` ; import des caractéristiques, voies, accessoires et symboles d'articles (le format `lammecad-articles/1` reste la voie complète).

## 2. Modèle Domain

### 2.1 Données tabulaires neutres (`namespace LammeCAD.Domain.Exchange`)
```csharp
sealed record TabularLine(int Line, ValueList<string> Cells);                 // Line = n° de ligne du fichier (1 = en-tête)
sealed record TabularSource(string FileName, string Format /* "csv"|"xlsx" */, string Encoding /* "utf-8"|"utf-16le"|"utf-16be"|"windows-1252"|"" */,
    char? Delimiter, string? Sheet, ValueList<ImportMessage> ReadMessages);
sealed record TabularTable(ValueList<string> Header, ValueList<TabularLine> Rows, TabularSource Source);
enum ImportSeverity { Error, Warning, Info }
sealed record ImportMessage(int Line, string Column, ImportSeverity Severity, string Code, string Text);   // Column "" = ligne entière ; Line 0 = fichier
```
`TabularTable` est produit par l'Infrastructure (`TabularReader`) et consommé par le Domain : aucune dépendance de fichier dans le Domain. Cellules **déjà** restaurées par `SpreadsheetText.Restore` (§ 2.4), jamais rognées par la lecture (le rognage est une règle de champ, § 2.3).

### 2.2 Schémas d'échange (`ExchangeSchema`)
```csharp
enum ExchangeKind { Components, Terminals, Cables, Articles }
enum ExchangeValueKind { Text, Identifier, ArticleRef, Integer, Length3 /* mm, 3 déc. */, Meters3, Section3, Kilograms3, Money6, Bool, Enum, Url, Id }
sealed record ExchangeColumn(string Field, string Header, ValueList<string> Aliases, ExchangeValueKind Kind, bool Required,
    bool OnCreate, bool OnUpdate, int MaxLength, double? Min, double? Max, string? EnumType);
static class ExchangeSchema { ValueList<ExchangeColumn> Columns(ExchangeKind k); string SheetName(ExchangeKind k);
    ColumnMapping Map(ExchangeKind k, ValueList<string> header, ValueMap overrides); }
sealed record ColumnMapping(ValueList<int?> FieldToColumn, ValueList<ImportMessage> Messages);
```
Correspondance d'en-tête : `ExchangeText.Fold` (décomposition Unicode, accents retirés, minuscules invariantes, espaces et `_ - . :` réduits ; règle de `TabularData.Fold` P5 déplacée dans le Domain) comparé à `Header` puis `Aliases`. `Attribut:<nom>` et `attr.<nom>` → champ `attr.<nom>` (nom 1–64 caractères, hors `BulkEdit.ReservedAttributes`). Les **en-têtes acceptés par `BulkCreateImporter` (P5) restent des alias**. Colonne inconnue → `header.unknown` (Warning, ignorée). Deux colonnes du fichier vers un même champ → `header.duplicate` (Error bloquante). Colonne requise absente → `header.missing-required` (Error bloquante). `overrides` (choix de l'utilisateur dans l'aperçu) : clé = en-tête du fichier plié, valeur = champ ou `""` (ignorer).

Colonnes (en-tête canonique ; `*` = requis ; C = écrit à la création, M = écrit à la mise à jour) :

| Nature | Colonnes |
|---|---|
| `Components` (feuille « Équipements ») | `Identifiant` (Id, M : clé prioritaire) · `Repère*` (Identifier ≤ 100, C ; M seulement par Id : renommage) · `Code fonction` (Text ≤ 100, C ; différent en M → `value.immutable` Warning, ignoré) · `Article` (ArticleRef `[n*]RÉF;…` P6, C M) · `Description` (Text ≤ 1 000, C M) · `Localisation` (Identifier ≤ 100, sans `+` de tête après normalisation, C M) · `Attribut:<nom>` (Text ≤ 1 000, C M) |
| `Terminals` (« Bornes ») | `Identifiant` · `Bornier*` (Identifier : `TerminalStrip.Tag` ; changement en M → `value.immutable` Error) · `Numéro*` (Identifier ≤ 100 ; M par Id : renumérotation) · `Type` (Enum `TerminalKind`, C M) · `Ordre` (Integer [−10⁶, 10⁶], C M) · `Réserve` (Bool, C M) · `Niveaux` et `Pont` (sens P5, C seulement ; M → `value.immutable` Warning) · `Article` (C M) · `Attribut:<nom>` |
| `Cables` (« Câbles ») | `Identifiant` · `Repère*` · `Référence` (ArticleRef, `Cable.Reference`, C M) · `Type` (Text ≤ 100) · `Âmes` (Integer [1, 1 000], borne du document) · `Section` (Section3 mm² ]0, 1 000]) · `Conducteur de protection` (Bool) · `Longueur` (Meters3 [0, 100 000]) · `Couleurs` (codes IEC 60757 P5, C seulement) · `Origine` / `Destination` (Identifier : repère d'un `TerminalStrip`, `Component` ou `PlcDevice`, C M) · `Attribut:<nom>` |
| `Articles` (« Articles ») | `Référence*` (clé `CatalogText.Key`) · `Fabricant` · `Famille` · `Désignation` · `Fournisseur` · `Réf. fournisseur` · `Unité` (Enum `ArticleUnit` : « pièce », « mètre ») · `Prix` (Money6 [0, `MaxPrice`]) · `Devise` (vide ou égale à celle du catalogue, sinon `value.currency` Error) · `Poids` (Kilograms3 ≥ 0) · `Largeur`, `Hauteur`, `Profondeur` (Length3 ]0, 10⁵] ; les trois ou aucune, sinon `value.size-partial` Error) · `Fiche technique` (Url http(s) absolue, règle P6) · `Obsolète` (Bool) · `Remplacement` (Identifier) |

Énumérations : libellé français plié, ou nom C# de la valeur (casse ignorée) ; jamais un entier. Booléens : `oui/non`, `vrai/faux`, `yes/no`, `true/false`, `1/0`, `x` (= oui) ; autre → `value.bool`.

### 2.3 Valeurs (`ExchangeValue`) — règle d'arrondi
```csharp
static class ExchangeValue {
    ParseResult<string> Text(string cell, ExchangeColumn c);       // NFC, Trim, longueur, contrôles
    ParseResult<decimal> Number(string cell, ExchangeColumn c);    // grammaire stricte ci-dessous
    ParseResult<bool> Bool(string cell); ParseResult<T> Enum<T>(string cell); }
readonly record struct ParseResult<T>(T? Value, bool Blank, ValueList<ImportMessage> Messages);
```
- **Cellule vide (après Trim) = champ inchangé** (mise à jour) ou valeur par défaut de l'entité (création). Il n'existe aucun jeton d'effacement.
- **Texte** : normalisation **NFC** (Info `value.normalized` si le texte change) ; refus (`value.control-char`, Error) des caractères de contrôle C0/C1 (dont tabulation, CR, LF), des contrôles bidirectionnels U+202A–U+202E, U+2066–U+2069, de U+200B–U+200F et U+FEFF ; longueur > `MaxLength` → `value.too-long`. Un texte dont le premier caractère non blanc est `= + - @` (ou pleine chasse) est **stocké tel quel** (Warning `value.formula-like` : « importé comme texte, jamais évalué ») ; l'export le neutralisera.
- **Nombre** (grammaire unique, culture indépendante) : `^-?[0-9]+([.,][0-9]+)?$` après Trim. Refusés (`value.number`) : séparateur de milliers (espace, espace insécable, apostrophe, second séparateur), exposant, `+`, `NaN`, `∞`, texte vide entre signes. Conversion en `decimal` **exacte**. Hors [Min, Max] → `value.range`.
- **Arrondi (même règle que P6, ADR-0007 § 13 f)** : une valeur importée vaut exactement ce qu'afficherait la cellule exportée. `Length3`, `Meters3`, `Section3`, `Kilograms3` sont arrondis à 3 décimales (`MidpointRounding.AwayFromZero`, comme `ReportValue.Of`) ; si l'arrondi change la valeur → Warning `value.rounded` (« 12,34567 → 12,346 »). `Integer` : partie décimale non nulle → `value.number` (Error, jamais tronqué). **Argent (`Money6`) jamais arrondi** : au plus 6 décimales, au-delà → `value.number` (Error). Conversion vers `double` après arrondi pour les champs `double` du modèle.

### 2.4 Neutralisation des cellules (amendement d'ADR-0007 § 13 h)
`SpreadsheetText` (Domain, existant) reçoit :
```csharp
static bool NeedsPrefix(string? text) => IsDangerous(text) || (text is { Length: > 0 } && text[0] == Prefix);
static string Neutralize(string? text) => NeedsPrefix(text) ? Prefix + text : text ?? "";        // modifié
static string Restore(string? text)   => text is { Length: > 1 } && text[0] == Prefix && NeedsPrefix(text[1..]) ? text[1..] : text ?? "";
```
Invariant (FsCheck, toutes chaînes) : `Restore(Neutralize(x)) == x`. `TabularReader.Unquote` (P5) est **remplacé** par `SpreadsheetText.Restore` (l'ancienne fonction ignorait les blancs de tête et la pleine chasse : aller-retour faux pour « ␠=x »). Seul changement visible des exports P6–P9 : un texte qui commence par `'` reçoit un second `'` ; les tests existants restent verts ou sont mis à jour avec justification dans le commit.

`FieldKind` reçoit `UnitPrice` : `ReportValue.Of(n, UnitPrice)` **n'arrondit pas** (`decimal` exact, ≤ 6 décimales garanties par le catalogue importé ; une valeur existante à > 6 décimales est affichée à 6 et la cellule vaut cette valeur affichée), format `0.00####`. La nomenclature continue d'utiliser `Currency` (centime) pour les totaux : total imprimé = Σ lignes imprimées (inchangé).

### 2.5 Plan d'import (`ImportPlanner`) [CRITIQUE]
```csharp
enum ImportMode { CreateAndUpdate, CreateOnly, UpdateOnly }
enum ImportPolicy { AllOrNothing, SkipInvalidRows }
sealed record ImportOptions(ExchangeKind Kind, ImportMode Mode = ImportMode.CreateAndUpdate, ImportPolicy Policy = ImportPolicy.AllOrNothing,
    bool CreateMissingStrips = false, ValueMap ColumnOverrides = default, Guid Seed = default);
enum RowAction { Create, Update, Unchanged, Skipped, Rejected }
sealed record FieldChange(string Field, string Old, string New);
sealed record ImportRow(int Line, RowAction Action, string Key, EntityId? Subject, ValueList<FieldChange> Changes);
sealed record ImportPlan(ExchangeKind Kind, ImportOptions Options, ValueList<ImportRow> Rows, ValueList<ImportMessage> Messages,
    ValueList<Entity> Added, ValueList<EntityChange> Updated, ValueList<Article> ArticleUpserts, ValueList<Article?> ArticleBefore) {
    bool CanApply { get; }                       // aucune Error bloquante ; AllOrNothing ⇒ aucune Error du tout ; au moins un changement
    ValueList<EntityId> Stale(IEnumerable<Entity> entities);          // Updated dont l'état courant ≠ Before, Added dont l'Id existe déjà
    ImportSummary Summary { get; } }           // nombres par action et par gravité
sealed record EntityChange(Entity Before, Entity After);
static class ImportPlanner {
    ImportPlan Plan(TabularTable table, ImportOptions o, IEnumerable<Entity> entities, IArticleCatalog? catalog, ISymbolCatalog? symbols);
    ImportPlan PlanArticles(TabularTable table, ImportOptions o, IArticleCatalog catalog); }
```
Règles :
1. **Une ligne de données ↔ exactement un `ImportRow`** (lignes vides ignorées et comptées dans `Summary.BlankLines`). Les `ReadMessages` de la source sont recopiés dans `Messages`. Une ligne refusée par la lecture (formule) est `Rejected` avec `file.formula`.
2. **Clé de correspondance** : `Identifiant` non vide → entité de cet Id et de la bonne nature, sinon `row.id-unknown` (Error) ; Id trouvé et clé naturelle de la ligne désignant **une autre** entité existante → `row.id-key-conflict` (Error). Sans Id : clé naturelle — équipement : repère d'**équipement** (`DeviceModel`, Trim, ordinal) ; borne : (repère de bornier, numéro) ; câble : repère ; article : `CatalogText.Key`. Clé naturelle portée par ≥ 2 entités du projet → `row.key-ambiguous` (Error). Même clé sur ≥ 2 lignes du fichier → **toutes** ces lignes `row.key-duplicate` (Error).
3. **Équipement sans composant** (symboles seuls, P4) : la ligne crée un `Component` de ce repère (action `Create`, Info `row.component-for-device`), qui rejoint l'équipement selon P4 ; ses champs prévalent comme pour l'édition en masse.
4. **Mise à jour** : seules les cellules non vides de colonnes `OnUpdate` produisent un `FieldChange` ; valeur égale à l'actuelle (comparaison ordinale après normalisation et arrondi) → pas de changement ; aucun changement → `Unchanged`. Champs `tag`, `description`, `article`, `location`, `attr.*` : lus et écrits par `BulkEdit.Read/Write` et soumis aux **mêmes règles** que l'édition en masse (verrou de repère → `row.locked` ; même repère demandé pour ≥ 2 objets → `row.tag-ambiguous` ; repère déjà porté par un autre équipement → Warning). Cette factorisation passe par une nouvelle entrée `BulkEdit.PlanCells(entities, IEnumerable<(EntityId Row, string Field, string Value)>, …)` dont `BulkEdit.Plan` devient un cas particulier (comportement P6 inchangé, tests P6 verts). Autres champs : `ExchangeFields.Read/Write` (Domain, même contrat `Old`/`New`).
5. **Création** : Id **dérivé** `DerivedId(Seed, Kind, clé naturelle pliée)` (même schéma SHA-256 → GUID v8 qu'ADR-0006 § 11) : le plan est indépendant de l'ordre des lignes. `Seed` est tiré une fois par aperçu (aléatoire en production, fixé dans les tests). Bornes : bornier résolu par repère ; absent → `row.parent-missing` (Error), sauf `CreateMissingStrips` (bornier créé, Kind par défaut, Info `row.parent-created`, un seul par repère). Câbles : âmes créées selon la règle P5 (`BulkCreateImporter.Cables` : nombre, couleurs IEC 60757, conducteur de protection).
6. **Câble, changement du nombre d'âmes** : augmentation → âmes ajoutées (règle P5) ; diminution → refusée (`row.cores-in-use`, Error) si une âme supprimée porte `Wire`, `From` ou `To`, sinon âmes de plus grand `Index` supprimées. `Origine`/`Destination` : repère résolu parmi `TerminalStrip`, `Component`, `PlcDevice` ; inconnu → `row.link-unknown`, ambigu → `row.link-ambiguous` (Error).
7. **Modes** : `CreateOnly` → ligne existante `Skipped` (Info `row.mode-skip`) ; `UpdateOnly` → ligne nouvelle `Skipped`. Jamais de suppression.
8. **Validation finale** : toute entité ajoutée ou modifiée passe `Error()` (si défini) et les règles d'intégrité de `ProjectDocument` (composition, numéros de borne uniques dans un bornier, etc.) évaluées sur l'**état résultant** ; échec → la ligne est `Rejected` (`row.invalid-entity`, texte = message de `Error()`). Articles : validateur du catalogue (P6) sur l'article fusionné (les champs absents du tableur — caractéristiques, voies, accessoires, symboles, `LayoutKey` — sont **conservés** en mise à jour, vides à la création).
9. **Politique** : `AllOrNothing` (défaut) → `CanApply` faux dès une Error ; `SkipInvalidRows` → les lignes `Rejected` sont exclues, les autres appliquées ; une Error **de fichier** (Line 0, en-tête) bloque toujours.
10. Tri : `Rows` par `Line` ; `Messages` par (Line, Column, Code, Text ordinal) ; `Added`/`Updated` par Id. **Pureté** : aucune lecture d'horloge, aucun aléa hors `Seed`.

Codes de message (gravité fixe, liste fermée, tests sur les codes) : `file.*` (§ 4.2), `header.missing-required|duplicate|unknown`, `row.id-unknown|id-key-conflict|key-missing|key-duplicate|key-ambiguous|locked|tag-ambiguous|parent-missing|parent-created|component-for-device|cores-in-use|link-unknown|link-ambiguous|mode-skip|invalid-entity`, `value.number|range|bool|enum|control-char|too-long|article-ref|url|currency|size-partial|immutable|rounded|normalized|formula-like`.

### 2.6 Tables d'export (`ExchangeTables`)
```csharp
static class ExchangeTables { ReportTable Build(ExchangeKind k, IEnumerable<Entity> entities, IArticleCatalog? catalog, ISymbolCatalog? symbols); }
```
Mêmes colonnes et en-têtes canoniques que § 2.2 (attributs : une colonne `Attribut:<nom>` par nom présent, triés ordinal). Valeurs par `ReportValue.Of` (mm/m/mm²/kg : `Decimal` 3 décimales ; prix : `UnitPrice`). Ordre : équipements par repère naturel (`PowerBalance.CompareNatural`) puis Id ; bornes par repère de bornier naturel puis ordre `TerminalNumbering` ; câbles par repère naturel puis Id ; articles par clé. Articles exportés = ceux référencés par le projet (`ProjectArticleRefs`) et trouvés dans le catalogue. Contenu généré exclu (`GeneratedContent`). Équipements : un équipement = une ligne (valeurs du composant, sinon de l'équipement P4).

### 2.7 Dessin papier (`namespace LammeCAD.Domain.Drawing`)
```csharp
abstract record DrawItem(string Layer, uint Color, double Width, DashStyle Dash);
sealed record DrawLine(..., Point2 A, Point2 B);
sealed record DrawPolyline(..., ValueList<Point2> Points, bool Closed, bool Filled);
sealed record DrawCircle(..., Point2 Center, double Radius, bool Filled);
sealed record DrawArc(..., Point2 Center, double Radius, double StartDeg, double SweepDeg);   // repère papier Y vers le bas, sens de Skia
sealed record DrawText(..., Point2 Position, string Text /* une ligne, sans contrôle */, double Height, double AngleDeg, TextAnchor Anchor, bool Bold);
sealed record FolioDrawing(EntityId FolioId, double Width, double Height, ValueList<DrawItem> Items);
sealed record DrawingInputs(PotentialResult? Potentials, CrossReferences? CrossRefs, LayoutContext? Layout, int FolioCount, TitleBlockTemplate TitleBlock);
static class FolioDrawingBuilder { FolioDrawing Build(Folio folio, IReadOnlyList<Entity> entities, ISymbolCatalog symbols, DrawingInputs inputs); }
```
- **Projection papier unique** pour PDF, DXF, impression et aperçu. Contenu : cadre `FolioFrame` (repères de colonnes/rangées), cartouche, entités du folio dans l'ordre (ZOrder, Id), corps de symboles transformés (position, rotation, miroir), repères, étiquettes de broches, fils, numéros de fils, renvois croisés, points de jonction (`Potentials`), vues d'implantation (`LayoutProjector`, sans couleur d'anomalie). **Exclus** : papier, ombre, grille, sélection, outil, croix de broches non connectées, toute aide d'écran ; aucun texte omis selon le zoom.
- **Placement unique** : les calculs de position aujourd'hui privés de `SceneRenderer` (numéro de fil au milieu du plus long segment, renvois sous la bobine / à côté du contact, étiquettes du cadre, transformation de symbole, découpage d'un texte multi-ligne) sont **extraits** dans `Domain/Drawing/DrawPlacement.cs` et appelés par `SceneRenderer` **et** `FolioDrawingBuilder`. Les images de référence existantes de `LammeCAD.Rendering.Tests` ne changent pas.
- Arcs sous miroir : centre et extrémités transformés, sens inversé si le déterminant est négatif. Calques : `VC_FRAME`, `VC_TITLEBLOCK`, `VC_WIRENUM`, `VC_XREF`, `VC_JUNCTION`, `VC_LAYOUT`, sinon calque de l'entité (`FolioEntity.Layer`).
- Entrées périmées : l'Application garantit que `Potentials`/`CrossRefs` correspondent à la révision courante (§ 5) ; nuls → pas de jonctions ni de renvois (jamais de recalcul dans le builder).

### 2.8 Cartouche (`TitleBlock`)
```csharp
sealed record TitleBlockCell(Rect2 Box /* relatif au coin haut-gauche du cartouche */, string Label, string Field, double TextHeight, bool Bold, TextAnchor Anchor, int MaxChars);
sealed record TitleBlockTemplate(string Id, double Width, double Height, double RightOffset, double BottomOffset, ValueList<Rect2> Lines, ValueList<TitleBlockCell> Cells);
static class TitleBlocks { TitleBlockTemplate Standard; TitleBlockTemplate Extended; TitleBlockTemplate Resolve(ProjectInfo? info);
    ValueMap Fields(ProjectInfo? info, Folio folio, int folioCount); ValueList<DrawItem> Draw(TitleBlockTemplate t, ValueMap fields, double folioW, double folioH); }
```
- `Standard` reproduit **exactement** le cartouche actuel (180 × 28 mm à 15 mm des bords bas et droit, mêmes traits, libellés, positions, hauteurs de texte, troncature « … » au nombre de caractères actuel) : `SceneRenderer.DrawTitleBlock` dessine désormais `TitleBlocks.Draw`. `Extended` (180 × 40) ajoute une rangée : « Dessiné », « Vérifié », « Date », « Folio n/N ».
- Champs : `project.name`, `project.client`, `folio.title` (Title, sinon Name), `folio.number`, `folio.count` (nombre de folios du projet), `folio.revision` (« - » si vide), et saisies utilisateur `ProjectInfo.Settings` `titleblock.company|drawnBy|checkedBy|date|projectNumber` (textes libres, jamais l'horloge système : sortie déterministe). Modèle choisi par `titleblock.template` ∈ {`standard`, `extended`} (valeur illisible → `standard`).
- Troncature au nombre de caractères (`MaxChars`, pas de métrique de police dans le Domain).

### 2.9 Mise en page (`namespace LammeCAD.Domain.Printing`)
```csharp
enum PaperKind { FolioSize, A4, A3, A2, A1, A0, Letter, Legal, Tabloid, Custom }
enum PaperOrientation { Auto, Portrait, Landscape }
enum ScaleMode { Fit, FitReduceOnly, Fixed }
sealed record Margins(double Top, double Right, double Bottom, double Left);          // chacun ∈ [0, 50]
sealed record PrintSettings(PaperKind Paper = PaperKind.A4, double CustomWidth = 0, double CustomHeight = 0, PaperOrientation Orientation = PaperOrientation.Auto,
    Margins Margins = default /* 10 partout */, ScaleMode Scale = ScaleMode.Fit, double Factor = 1, double Overlap = 10, bool Monochrome = false, bool Footer = true) {
    string? Error(); static (PrintSettings Settings, ValueList<string> Warnings) Read(ProjectInfo? info); ProjectInfo Write(ProjectInfo info); }
sealed record FolioSelection { static (FolioSelection Sel, ValueList<string> Warnings, string? Error) Parse(string text);
    static FolioSelection All; static FolioSelection Of(IEnumerable<EntityId> ids); ValueList<Folio> Resolve(IEnumerable<Folio> folios); }
sealed record PrintPage(int Index, int Count, EntityId FolioId, double PaperWidth, double PaperHeight, double Scale, Point2 Offset,
    Rect2 FolioClip, int TileRow, int TileColumn, int TileRows, int TileColumns, string Footer);
sealed record PrintJob(ValueList<PrintPage> Pages, ValueList<string> Warnings);
static class PrintLayout { PrintJob Plan(IReadOnlyList<Folio> folios, PrintSettings s, string projectName);
    Point2 ToPaper(PrintPage p, Point2 folio); Point2 ToFolio(PrintPage p, Point2 paper); }
```
- **Formats** (mm, portrait) : A4 210 × 297, A3 297 × 420, A2 420 × 594, A1 594 × 841, A0 841 × 1 189 (ISO 216) ; Letter 215,9 × 279,4, Legal 215,9 × 355,6, Tabloid 279,4 × 431,8 (ANSI/ASME Y14.1) ; `Custom` : [50, 5 080] mm chaque côté ; `FolioSize` : papier = folio, marges ignorées, échelle 1, jamais de tuile.
- **Orientation** `Auto` : paysage si folio `Width ≥ Height`, sinon portrait. Le folio n'est jamais pivoté.
- **Zone imprimable** = papier − marges ; < 20 × 20 mm → `Error()`.
- **Échelle** : `Fit` s = min(Lz/L, Hz/H) ; `FitReduceOnly` s = min(1, Fit) ; `Fixed` s = `Factor` ∈ [0,05 ; 4]. `Fit`/`FitReduceOnly` : une page, contenu **centré** dans la zone imprimable. `Fixed` : si L·s ≤ Lz et H·s ≤ Hz, une page centrée ; sinon **tuiles** : n_x = 1 si L·s ≤ Lz, sinon ⌈(L·s − r)/(Lz − r)⌉ (r = `Overlap` ∈ [0, min(Lz, Hz)/2[) ; idem n_y ; tuile (i, j) couvre en papier [i·(Lz − r), i·(Lz − r) + Lz] × [j·(Hz − r), …], ordre rangée puis colonne ; repères de coupe aux coins si r > 0.
- `FolioClip` = rectangle du folio visible sur la page (mm folio) ; `ToFolio(ToPaper(p)) = p` à 1e-9.
- **Pagination** : `Index`/`Count` sur tout le travail. **Pied de page** (si `Footer` et marge basse ≥ 6 mm, texte 2,5 mm, dans la marge, jamais sur le folio) : « {projet} — folio {numéro} — partie {k}/{n} — page {Index}/{Count} » (partie omise sans tuile).
- **Sélection de folios** : grammaire `tous` | listes de `n`, `n-m`, `n-` (jusqu'au dernier) séparées par `,` ou `;`, espaces tolérés ; n = `Folio.Number`. Texte > 1 000 caractères, plage inversée, nombre hors `int` → `Error` ; numéro absent du projet → avertissement ; résultat vide → `Error`. Ordre de sortie : (Number, Name ordinal, Id) ; folios de même numéro tous inclus.
- **Limites** : ≤ 2 000 pages par travail, sinon refus (« réduisez la sélection ou changez d'échelle »). PDF : page > 5 080 mm (limite de taille de page PDF, 14 400 unités) → refus explicite.
- **Persistance** : clés `ProjectInfo.Settings` `print.paper`, `print.paper.width`, `print.paper.height`, `print.orientation`, `print.margins` (« haut;droite;bas;gauche », culture invariante), `print.scale`, `print.scale.factor`, `print.overlap`, `print.monochrome`, `print.footer`. Valeur illisible → valeur par défaut + avertissement (règle de `VerificationSettings` P9). `Write` ne touche que `print.*`. La sélection de folios n'est pas persistée.

### 2.10 Noms de fichiers d'export (`ExportFileNames`)
`string ForFolio(Folio f, string extension, ISet<string> taken)` : `{Number:000}-{nom}` ; nom = `Name` (sinon `Title`) en NFC, caractères `< > : " / \ | ? *` et contrôles remplacés par `_`, points et espaces de fin retirés, noms réservés Windows (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`, avec ou sans extension, casse ignorée) préfixés par `_`, ≤ 80 caractères, vide → `folio` ; collision (casse ignorée) → suffixe `-2`, `-3`…. L'Application vérifie en plus que `Path.GetFullPath(chemin)` reste sous le dossier cible (aucune traversée).

## 3. Export DXF (Infrastructure, `Export/DxfExport.cs`) [CRITIQUE]
```csharp
sealed record DxfReport(ValueList<string> Notes);   // pertes signalées (remplissages non convexes, épaisseurs)
static class DxfExport { DxfReport Write(FolioDrawing d, TextWriter w, DxfOptions o); DxfReport WriteFile(FolioDrawing d, string path, DxfOptions o); }
sealed record DxfOptions(bool Monochrome = false);
```
- **Format** : DXF ASCII **R12** (`$ACADVER` = `AC1009`), sections `HEADER` (`$ACADVER`, `$DWGCODEPAGE` = `ANSI_1252`, `$INSBASE`, `$EXTMIN`, `$EXTMAX`), `TABLES` (`LTYPE` : `CONTINUOUS`, `VC_DASH`, `VC_DOT`, `VC_DASHDOT` — motifs de `DashStyle` ramenés en mm ; `LAYER` : tous les calques utilisés, déclarés avant usage ; `STYLE` : `VC_TEXT`, police `arial.ttf`), `ENTITIES`, `EOF`. Unités : **mm** (documenté dans le rapport d'export ; R12 n'a pas `$INSUNITS`). Aucune donnée, police ou gabarit d'un éditeur n'est recopié.
- **Repère** : X inchangé, Y_dxf = `Height` − Y. Arc (sens Skia, Y vers le bas) : sweep > 0 → `ARC` de −(s + w) à −s ; sweep < 0 → de −s à −(s + w) ; angles normalisés dans [0, 360[ ; |w| ≥ 360 → `CIRCLE`.
- **Entités** : `LINE`, `CIRCLE`, `ARC`, polyligne = `POLYLINE`/`VERTEX`/`SEQEND` (70 = 1 si fermée), cercle plein = `POLYLINE` fermée de 2 sommets de renflement 1, largeur constante = rayon, rayon de tracé r/2 ; polygone plein convexe → éventail de `SOLID` ; non convexe → contour seul + note. `TEXT` : hauteur DXF = `Height` × 0,716 (rapport hauteur de capitale / corps d'Arial, constante nommée `CapHeightRatio`), angle = −`AngleDeg`, alignement `TextAnchor` → (72 : 0/1/2, 73 : 1/2/3) avec point d'alignement 11/21 si non gauche-bas ; texte multi-ligne déjà découpé par le builder.
- **Couleur** : ACI 1–9 par plus proche voisin (distance RVB) sur la table publique des 9 couleurs de base (1 rouge, 2 jaune, 3 vert, 4 cyan, 5 bleu, 6 magenta, 7 noir/blanc, 8 gris foncé, 9 gris clair) ; noir et blanc → 7 ; `Monochrome` → 7. Épaisseur : non transmise (R12) → note unique.
- **Noms de calque** : pliage ASCII majuscule, caractères hors `A–Z 0–9 _ - $` → `_`, ≤ 31 caractères ; collision après pliage → suffixe `_2`, `_3` dans l'ordre ordinal des noms d'origine ; calques d'entité préfixés `U_`.
- **Sûreté de la structure (injection)** : chaque valeur écrite est **une seule ligne** : caractères de contrôle (dont CR, LF) supprimés ; caractères hors Windows-1252 → `\U+XXXX` ; `\` → `\\` ; `%` → `%%%` (aucune séquence `%%d/%%u…` produite par un texte utilisateur) ; texte vide → entité omise. Nombres : culture invariante, format `0.######`, jamais d'exposant, `-0` → `0` ; valeur non finie → `InvalidOperationException` **avant** toute écriture.
- **Déterminisme** : même `FolioDrawing` → mêmes octets (aucune date, aucun handle aléatoire). Fin de ligne `\r\n`. Écriture atomique (temporaire puis remplacement, comme `TableExport.AtomicWrite`).
- **Lot** : un fichier par folio (`ExportFileNames`), chacun atomique ; un échec n'efface pas les fichiers déjà écrits et figure dans le rapport (fichier, raison) ; fichier existant non remplacé sans `Overwrite`.
- **Armoire** (`layout.export.dxf`) : `FolioDrawing` d'une face projetée par `LayoutProjector` avec une vue virtuelle (origine 0, n = 1) → coordonnées **en mm réels de face**, calque `VC_LAYOUT`, même écrivain.

## 4. Infrastructure

### 4.1 Fichiers
| Fichier | Contenu |
|---|---|
| `Import/TabularReader.cs` [CRITIQUE] | Rend `TabularTable` (Domain) ; options `TabularReadOptions(string? Sheet, string? Encoding, char? Delimiter)` (forçage par l'utilisateur dans l'aperçu) ; `Restore` remplace `Unquote` ; nombre Excel → texte décimal **sans exposant** (`decimal` si représentable, forme aller-retour la plus courte, sinon `value.number`) ; nouvelles limites ci-dessous ; `TabularData` conservé comme adaptateur tant que des appelants P5 l'utilisent |
| `Import/BulkCreateImporter.cs` | Délègue la création aux règles du Domain (§ 2.5) ou reste à l'identique : les tests P5 restent verts dans les deux cas ; plus aucun appel direct depuis l'UI (§ 6) |
| `Articles/SqliteArticleCatalog.cs` [CRITIQUE] | `UpsertMany(IReadOnlyList<Article> articles, IReadOnlyList<Article?> before)` : **une** transaction SQLite ; contrôle de péremption (article courant ≠ `before` → rien écrit, `StaleCatalogException`) ; copie de sauvegarde `<fichier>.vlib.bak` écrite atomiquement **avant** la transaction ; catalogue en lecture seule → refus explicite |
| `Export/ListWorkbookExport.cs` | Classeur `.xlsx` : une feuille par nature demandée (`ExchangeSchema.SheetName`), en-têtes canoniques, nombres écrits comme nombres (format d'affichage = décimales de `ReportValue`), textes neutralisés (`SpreadsheetText.Neutralize`), aucune formule, aucun lien hypertexte, aucune macro ; CSV : un fichier par nature, conventions de `TableExport` (UTF-8 avec BOM, `;`) ; écriture atomique |
| `Export/DxfExport.cs` [CRITIQUE] | § 3 |
| `Exchange/FileSystemPorts.cs` | Implémentations des ports Application (§ 5) : lecture tabulaire, écriture atomique d'un flux, existence/remplacement de fichier |

### 4.2 Entrées non fiables (CSV/Excel)
| Menace | Règle | Code |
|---|---|---|
| Taille | fichier > 20 Mo (`MaxFileBytes`), lecture bornée même si la taille annoncée ment | `file.too-large` |
| Bombe de décompression | `.xlsx` : ≤ 1 000 entrées, Σ décompressé ≤ 200 Mo, vérifié en flux **avant** ClosedXML (existant) ; entrée ZIP chiffrée, chemin absolu ou `..` → refus | `file.zip-bomb`, `file.archive` |
| Volume | ≤ 100 000 lignes, ≤ 256 colonnes, **≤ 1 000 000 cellules non vides** (nouveau), cellule ≤ 4 096 caractères | `file.too-many-rows|columns|cells`, `file.cell-too-long` |
| XML hostile | DTD et entités externes jamais résolues (test : `sharedStrings.xml` avec DTD/entité → refus ou texte littéral, jamais de lecture réseau/fichier, jamais d'expansion) | `file.xml` |
| Formules | cellule Excel avec formule → ligne `Rejected` (jamais évaluée, valeur en cache ignorée) ; liaisons externes, connexions de données, macros VBA : ignorées, jamais exécutées (Info si présentes) | `file.formula`, `file.external-ignored` |
| Texte d'apparence formule (CSV/Excel) | stocké comme texte, neutralisé à l'export | `value.formula-like` |
| Encodage | BOM UTF-8/UTF-16 LE/BE ; sans BOM : UTF-8 strict, sinon Windows-1252 avec **Warning** ; caractère nul → binaire ; forçage possible | `file.binary`, `file.encoding-assumed` |
| Séparateur | détecté sur la ligne d'en-tête hors guillemets (tabulation > `,` > `;`, égalité → `;`) ; affiché dans l'aperçu, forçable | `file.delimiter` (Info) |
| Structure CSV | guillemet non refermé, ligne plus longue que l'en-tête (cellules en trop non vides → Warning, ignorées) | `file.unclosed-quote`, `file.extra-cells` |
| Feuilles | feuille masquée lisible si choisie ; lignes/colonnes masquées importées (Info) ; cellules fusionnées : valeur en haut à gauche seulement (Info) | `file.hidden`, `file.merged` |
| Caractères | contrôles, bidi, largeur nulle refusés dans les champs (§ 2.3) | `value.control-char` |

Toute exception de lecture est convertie en `ImportException` (message français, ligne si connue) ; aucune exception non prévue ne remonte à l'UI ; `OutOfMemoryException` n'est pas interceptée.

## 5. Application

| Élément | Contenu |
|---|---|
| `Application/Exchange/ExchangePorts.cs` | `ITabularFileReader` (Read(path, options) → `TabularTable`), `IArticleCatalogEditor` (Currency, Find, IsReadOnly, UpsertMany), `IListExporter`, `IDxfWriter`, `IFolioPdfWriter` (Write(Stream, IReadOnlyList<(FolioDrawing, PrintPage)>, PdfMetadata, CancellationToken)), `IAtomicFileWriter` (Write(path, Action<Stream>, bool overwrite)) |
| `Application/Exchange/ImportService.cs` [CRITIQUE] | `ImportPreview Preview(string path, ImportOptions o, TabularReadOptions r)` : lit **une fois**, garde la `TabularTable` en mémoire, appelle `ImportPlanner` ; **aucune écriture** (révision du document et catalogue inchangés). `Replan(preview, options)` : nouveau plan sur la **même** table (changement de colonnes, mode, politique) sans relire le fichier. `Apply(preview)` : refus si `!CanApply` ; refus `StalePlanException` (P6) si `Document.Revision` ≠ révision de l'aperçu ou `Stale` non vide ; sinon **une** `Transaction` nommée « Importer {n} {nature} ({fichier}) » : ajouts (parents avant enfants), puis mises à jour, puis suppressions d'âmes. Articles : `IArticleCatalogEditor.UpsertMany` (hors historique d'annulation, l'aperçu l'affiche). Ce qui est appliqué est **exactement** ce qui a été prévisualisé |
| `Application/Exchange/ExportService.cs` | `ExportLists(path, kinds, format)` ; `ExportPdf(path, FolioSelection, bool usePrintLayout, CancellationToken)` (défaut : `FolioSize`) ; `ExportDxf(folder, FolioSelection, DxfOptions, bool overwrite)` ; `ExportLayoutDxf(path, enclosure, face)`. Avant tout export graphique : `PotentialService.Result` et renvois **à jour** pour la révision courante (recalcul sinon) ; `FolioDrawing` construit une fois par folio. Rapport d'export (fichiers écrits, refus, notes DXF). Aucune transaction |
| `Application/Printing/PrintService.cs` | `PrintSettings` lus/écrits (`SetSettings` = **une** transaction, une étape d'annulation) ; `SetTitleBlock(template, fields)` = une transaction (`titleblock.*`) ; `Plan(FolioSelection)` → `PrintJob` + `FolioDrawing` par folio (cache par révision) ; aucune dépendance WPF |
| Registre de commandes (module F-14) | `file.import.data`, `file.export.data`, `file.export.pdf`, `file.export.dxf`, `file.page.setup`, `file.print.preview`, `file.print`, `titleblock.settings` ; `layout.export.dxf` (F-22). `terminal.import` et `cable.import` (P5) passent par `ImportService` (même id, même comportement de création) |

## 6. Rendering et UI

| Fichier | Contenu |
|---|---|
| `Rendering/SceneRenderer.cs` (modification) | Utilise `DrawPlacement` et `TitleBlocks.Draw` ; aucun changement de pixel des références existantes |
| `Rendering/DrawingPainter.cs` | Peint un `FolioDrawing` sur un `SKCanvas` avec la transformation d'une `PrintPage` et le découpage `FolioClip` ; monochrome = toute couleur non blanche → noir ; même police que `SceneRenderer` |
| `Rendering/PdfFolioExport.cs` | Implémente `IFolioPdfWriter` : `SKDocument.CreatePdf(stream, metadata)` (Title = nom du projet, Creator = « LammeCAD », dates fournies par l'appelant — `TimeProvider`), une page par `PrintPage` (taille en points = mm × 72 / 25,4), **vectoriel** (aucune image tramée), annulation entre pages, rien n'est écrit dans un fichier par Rendering |
| `UI/Printing/WpfDrawingPainter.cs`, `UI/Printing/FolioPaginator.cs` | Impression **vectorielle** : `DocumentPaginator` dont chaque page est un `DrawingVisual` peint depuis `FolioDrawing` ; taille de page par `PrintPage` ; `PrintDialog` Windows |
| `UI/ViewModels/MainViewModel.Output.cs` | Enregistrement des 9 commandes, redirection de `terminal.import`/`cable.import` |
| `UI/ImportWindow.cs` | Nature, fichier, feuille, encodage et séparateur détectés (forçables), correspondance des colonnes, mode, politique ; grille d'aperçu (ligne, action, clé, changements, messages ; filtre « erreurs seulement ») ; résumé ; « Appliquer » grisé si `!CanApply` ; mention « non annulable » pour les articles |
| `UI/OutputWindows.cs` | Export (formats, sélection de folios, dossier, remplacement), mise en page + cartouche (formulaire), aperçu (vignettes PNG par `DrawingPainter`, navigation de pages) |

Fenêtres sur le modèle de `PowerWindow`/`LayoutWindow`. Nombres saisis : virgule ou point, message français en cas de refus, rien écrit.

## 7. Invariants (testés)
1. **Aperçu sans écriture** : `Preview`/`Replan` ne changent ni `Document.Revision` ni le catalogue (FsCheck sur fichiers générés).
2. **Une étape** : `Apply` = un `ChangeSet` ; Annuler restaure l'égalité structurelle du document ; Rétablir redonne l'état après import (FsCheck : tables aléatoires valides et invalides).
3. **Aller-retour** : pour chaque nature, `Plan(Export(doc))` sur le document exporté donne **0 changement** et toutes les lignes `Unchanged` (via fichiers `.xlsx` **et** `.csv` réels) ; idem après une première importation (idempotence).
4. `SpreadsheetText.Restore(Neutralize(x)) == x` pour toute chaîne.
5. **Indépendance de l'ordre** : à `Seed` égal, permuter les lignes de données ne change ni `Added`, ni `Updated`, ni l'ensemble des (code, clé) des messages.
6. `AllOrNothing` avec ≥ 1 Error ⇒ `Apply` refusé et rien n'est écrit.
7. `FolioDrawingBuilder.Build` : identique pour toute permutation des entités ; aucune entité du document modifiée.
8. **Couverture des tuiles** : tout point du folio est sur ≥ 1 page ; tout contenu de page est dans la zone imprimable ; `ToFolio(ToPaper(p)) = p` à 1e-9.
9. **DXF** : le fichier se découpe en paires (code entier, valeur) ; toute valeur est mono-ligne sans contrôle ; tout calque utilisé est déclaré ; `$EXTMIN/$EXTMAX` englobent toutes les coordonnées ; mêmes entrées ⇒ mêmes octets.
10. **Fichiers** : aucun export ne laisse de fichier partiel (interruption simulée entre écriture temporaire et remplacement) ; un fichier existant n'est jamais remplacé sans `overwrite`.

## 8. Critères d'acceptation (mesurables)
- **Doré G1 — import d'équipements (CSV)** : fichier Windows-1252, séparateur `;`, en-têtes avec accents et alias, 8 lignes : création de K1 ; mise à jour de la description de Q1 ; ligne inchangée ; « =HYPERLINK(…) » en description (`value.formula-like`, importé comme texte) ; deux lignes K5 (`row.key-duplicate` × 2) ; renommage par Id d'un repère verrouillé (`row.locked`) ; `Localisation` « +CAB1 » ; équipement à symboles seuls (`row.component-for-device`). Liste **exacte** attendue de (Line, Column, Severity, Code) et de `FieldChange`. `AllOrNothing` → `CanApply` faux ; `SkipInvalidRows` → appliqué en **une** étape, annulation exacte. Littéraux dans le test.
- **Doré G2 — bornes et câbles (`.xlsx`)** : cellule à formule (`file.formula`, ligne rejetée) ; bornier inconnu (`row.parent-missing`) puis même fichier avec `CreateMissingStrips` (un bornier créé) ; câble passant de 5 à 3 âmes dont l'âme 4 est affectée (`row.cores-in-use`) et de 3 à 5 (2 âmes ajoutées, couleurs P5) ; `Section` « 1,23456 » (`value.rounded` → 1,235) ; `Longueur` « 1 200 » (`value.number`) ; `Origine` ambiguë (`row.link-ambiguous`).
- **Doré G3 — fichiers hostiles** (générés par le test, aucun fichier binaire versionné) : `.xlsx` de 1 Mo se décompressant en > 200 Mo ; 1 001 entrées ZIP ; entrée `../x` ; DTD avec entité externe ; CSV de 20 Mo + 1 octet ; cellule de 4 097 caractères ; 100 001 lignes ; 1 000 001 cellules ; UTF-16 sans BOM ; fichier PNG renommé `.csv` ; repère contenant U+202E ; guillemet non refermé. Pour chacun : code attendu, `ImportException` ou message, **révision du document inchangée**, aucun accès réseau, durée < 5 s.
- **Doré G4 — aller-retour** : projet d'acceptation P5/P6 → `file.export.data` (xlsx et csv) → réimport : 0 changement ; une cellule modifiée dans le fichier → exactement 1 `FieldChange` ; article à prix 0,0345 → réimporté identique (aucun arrondi d'argent) ; texte « 'abc » et « ␠=x » → identiques après aller-retour.
- **Doré G5 — DXF** : folio A3 de test (1 symbole avec miroir, 2 fils numérotés, renvoi croisé, jonction pleine, rectangle rouge, trait tireté, arc de 90° à sweep négatif, texte « é Ω %% \ » sur deux lignes, nom de calque « Câbles/Puissance ») comparé **octet pour octet** à `tests/LammeCAD.Infrastructure.Tests/references/g5.dxf` (régénérable par `LAMMECAD_UPDATE_REFERENCES=1`) ; contrôles ponctuels : point (10, 20) papier → (10, 277) DXF ; « Ω » écrit `\U+03A9` ; `%%` écrit `%%%%%%` ; calque `U_CABLES_PUISSANCE` ; texte contenant « \n0\nLINE » → une seule entité `TEXT` (aucune injection).
- **Doré G6 — PDF** : 3 folios (A3 paysage, A4 portrait, A3 paysage) en `FolioSize` → 3 pages, `MediaBox` 1 190,55 × 841,89 / 595,28 × 841,89 / 1 190,55 × 841,89 pt (± 0,01) ; aucun objet `/Subtype /Image` ; métadonnées Title et Creator ; même lot en A4 `Fit` → 3 pages A4 paysage/portrait selon `Auto`. **Équivalence** : pour 4 folios de référence (schéma, bornier généré, unifilaire, vue d'implantation), PNG de `DrawingPainter` vs `SceneRenderer` (profil papier : thème clair, sans grille ni aides) à 4 px/mm : ≤ 0,5 % de pixels dont un canal diffère de plus de 32.
- **Doré G7 — mise en page** : folio 420 × 297 sur A4 paysage, marges 10 : `Fit` → s = 0,639731 (6 déc.), décalage (14,156566 ; 10) ; `Fixed` 1 et recouvrement 10 → 2 × 2 = 4 pages, origines de tuiles x ∈ {0 ; 267}, y ∈ {0 ; 180} ; `FitReduceOnly` d'un A4 sur A3 → s = 1, centré. Sélection « 1-3;5;7- » sur les numéros {1,2,3,4,5,6,7,8,8} → [1,2,3,5,7,8,8] (Id croissant pour les 8) ; « 5-1 » → Error ; « 9 » → avertissement puis Error (vide).
- **Doré G8 — cartouche** : `Standard` → images de référence existantes **inchangées** ; `Extended` : textes « Dessiné », « Folio 3/12 » aux positions attendues dans `FolioDrawing` ; titre de 40 caractères tronqué à `MaxChars` avec « … » ; mêmes textes dans le DXF sur `VC_TITLEBLOCK`.
- **Intégrité** : chaque code de message de § 2.5 et § 4.2 a au moins un test ; `PrintSettings.Error()` et `FolioSelection.Parse` : un test de refus par règle ; `ExportFileNames` : `CON`, `a/b`, `..\x`, nom vide, 200 caractères, collision de casse.
- **FsCheck** : invariants 1 à 5, 7, 8 ; propriété DXF 9 sur `FolioDrawing` aléatoires (textes Unicode arbitraires).
- **Performance** (médiane de 5, Debug, collection non parallèle) : lecture d'un `.xlsx` de 100 000 lignes × 8 colonnes < 15 s et < 1,5 Go de mémoire de travail ; `ImportPlanner.Plan` de 10 000 lignes sur un projet de 10 000 composants < 2 s ; `Apply` < 1 s ; `FolioDrawingBuilder.Build` du pire cas P1 (5 000 symboles + 20 000 segments) < 1 s ; DXF de ce folio < 2 s ; PDF de 50 folios du projet d'acceptation < 30 s ; `PrintLayout.Plan` de 1 000 folios < 50 ms.
- **Application/UI** : scénario automatisé « exporter les listes → modifier le fichier → aperçu (1 changement, 1 erreur) → passer en `SkipInvalidRows` → appliquer → annuler (une étape) → mise en page A4 → exporter PDF de « 1-3 » → exporter DXF → aperçu d'impression (pages = `PrintJob.Count`) » ; `FolioPaginator` produit le bon nombre de pages et tailles sans imprimante (rendu `RenderTargetBitmap` d'une page). Les 9 commandes figurent dans le registre et passent `CommandRegistryTests`. `docs/PARITY.md` (lignes F-14 et `layout.export.dxf`) mis à jour avec le nom du test.
- `dotnet build LammeCAD.sln -warnaserror` sans avertissement ; tests existants verts (P5 import, P6 exports, références PNG) ; couverture Domain/{Exchange,Drawing,Printing} > 90 %, Application/{Exchange,Printing} > 80 % (si un collecteur est disponible, sinon écart noté).

## 9. Découpage pour le builder (un fichier = un agent à la fois)

| # | Couche | Fichiers attendus | Tests attendus | Dépend de |
|---|---|---|---|---|
| T1 [CRITIQUE] | Domain | `Domain/Exchange/TabularTable.cs`, `Domain/Exchange/ExchangeText.cs`, `Domain/Exchange/ExchangeValue.cs` ; `Domain/Reports/SpreadsheetText.cs` (`NeedsPrefix`, `Restore`) ; `Domain/Reports/ReportModel.cs` (`FieldKind.UnitPrice`) | `Domain.Tests/Exchange/ExchangeValueTests.cs`, `Domain.Tests/Exchange/SpreadsheetTextRoundTripTests.cs` (invariant 4) | — |
| T2 | Domain | `Domain/Exchange/ExchangeSchema.cs`, `Domain/Exchange/ExchangeTables.cs`, `Domain/Exchange/ExportFileNames.cs` | `Domain.Tests/Exchange/ExchangeSchemaTests.cs`, `ExchangeTablesTests.cs`, `ExportFileNamesTests.cs` | T1 |
| T3 [CRITIQUE] | Domain | `Domain/Exchange/ImportPlan.cs`, `Domain/Exchange/ImportPlanner.cs`, `Domain/Exchange/ExchangeFields.cs` ; `Domain/Navigation/BulkEdit.cs` (`PlanCells`) | `Domain.Tests/Exchange/ImportPlannerTests.cs` (G1, G2 partie Domain, invariants 3, 5, 6) ; tests P6 de `BulkEdit` verts | T1, T2 |
| T4 [CRITIQUE] | Infrastructure | `Infrastructure/Import/TabularReader.cs`, `Infrastructure/Import/BulkCreateImporter.cs` (adaptation), `Infrastructure/Exchange/FileSystemPorts.cs` | `Infrastructure.Tests/TabularReaderHostileTests.cs` (G3) ; tests P5 verts | T1 |
| T5 [CRITIQUE] | Application | `Application/Exchange/ExchangePorts.cs`, `Application/Exchange/ImportService.cs` | `Application.Tests/ImportServiceTests.cs` (invariants 1, 2, 6 ; péremption ; articles) | T3, T4 (ports seulement) |
| T6 [CRITIQUE] | Infrastructure | `Infrastructure/Articles/SqliteArticleCatalog.cs` (`UpsertMany`, sauvegarde), `Infrastructure/Export/ListWorkbookExport.cs` | `Infrastructure.Tests/ListExportTests.cs` (G4 avec fichiers réels), `ArticleUpsertTests.cs` (transaction, péremption, lecture seule) | T2, T5 |
| T7 | Domain | `Domain/Printing/PaperSize.cs`, `PrintSettings.cs`, `FolioSelection.cs`, `PrintLayout.cs` | `Domain.Tests/Printing/PrintLayoutTests.cs` (G7, invariant 8), `FolioSelectionTests.cs` | — |
| T8 | Domain | `Domain/Drawing/DrawItems.cs`, `TitleBlock.cs`, `DrawPlacement.cs`, `FolioDrawingBuilder.cs` | `Domain.Tests/Drawing/FolioDrawingTests.cs` (invariant 7, arcs sous miroir, G8 partie Domain) | — |
| T9 | Rendering | `Rendering/SceneRenderer.cs` (`DrawPlacement`, `TitleBlocks`), `Rendering/DrawingPainter.cs`, `Rendering/PdfFolioExport.cs` | `Rendering.Tests/DrawingEquivalenceTests.cs`, `PdfExportTests.cs` (G6), références existantes inchangées (G8) | T7, T8 |
| T10 [CRITIQUE] | Infrastructure | `Infrastructure/Export/DxfExport.cs` | `Infrastructure.Tests/DxfExportTests.cs` (G5, invariant 9, perf) | T8 |
| T11 | Application | `Application/Exchange/ExportService.cs`, `Application/Printing/PrintService.cs` | `Application.Tests/ExportServiceTests.cs`, `PrintServiceTests.cs` (une étape d'annulation par réglage, résultats périmés recalculés, invariant 10 avec ports simulés) | T5, T7, T8 |
| T12 | UI | `UI/ViewModels/MainViewModel.Output.cs`, `UI/ViewModels/MainViewModel.Exchange.cs` (redirection), `UI/ImportWindow.cs`, `UI/OutputWindows.cs`, `UI/Printing/WpfDrawingPainter.cs`, `UI/Printing/FolioPaginator.cs` | `UI.Tests/OutputUiTests.cs` (scénario d'acceptation, paginateur) | T6, T9 à T11 |
| T13 | Docs | `docs/PARITY.md` (F-14, `layout.export.dxf`), `docs/PROGRESS.md` (P10, écarts, reports du § 1) | — | T12 |

Relectures : T1+T3, T4, T5+T6, T10 par un `reviewer` qui n'a pas écrit le code (`docs/reviews/review-p10-import-export-print.md`). T9 est relu sur le seul point « références PNG inchangées » (refactor de `SceneRenderer`).

## 10. Cas limites à couvrir
- Fichier avec en-tête seul (0 ligne) : plan vide, `CanApply` faux, message Info.
- Cellule « 0 » dans `Âmes` (`value.range`) ; « 1.0 » dans `Ordre` (accepté = 1) ; « 1,5 » dans `Ordre` (`value.number`).
- Même borne désignée par Id et par clé naturelle cohérentes (accepté), incohérentes (`row.id-key-conflict`).
- Id d'une entité d'une **autre nature** (`row.id-unknown`).
- Renommage par Id de K1 en K2 alors que K2 existe : Warning (règle P6), pas de fusion.
- Renumérotation de deux bornes qui échangent leurs numéros dans le même fichier : accepté (validation sur l'état résultant, § 2.5 règle 8).
- Document modifié entre aperçu et application : `StalePlanException`, rien écrit, l'UI propose « Recalculer » (sur la même table).
- Annulation puis réapplication du même aperçu : refusé (périmé).
- Catalogue sans devise et colonne `Devise` remplie : `value.currency`.
- Article dont `Remplacement` désigne lui-même : refus par le validateur P6.
- Folio de 5 081 mm en PDF `FolioSize` : refus explicite ; en `Fit` A4 : accepté.
- Marges 50 sur A4 portrait avec recouvrement 60 : `Error()`.
- Folio sans entité : page avec cadre et cartouche seuls ; DXF valide.
- Texte vide, texte de 4 096 caractères, texte d'angle 90° et 180°, symbole en miroir et pivoté de 270° (DXF et équivalence).
- Deux folios « Schéma » n° 3 : noms `003-Schema.dxf` et `003-Schema-2.dxf`.
- Dossier d'export en lecture seule : rapport « refusé », aucune exception non gérée, aucun fichier temporaire laissé.
- Annulation (CancellationToken) d'un export PDF au milieu : aucun fichier écrit.
- Projet sans potentiels calculés : export après recalcul (jonctions présentes).

## Décisions du builder

Décisions de l'utilisateur appliquées : DXF R12 ; import tout ou rien par défaut (aperçu puis application de exactement ce qui a été vu) ; aucune suppression de champ par import ; articles non annulables avec une seule copie `.vlib.bak` ; création des borniers manquants désactivée par défaut ; police Arial incorporée au PDF ; CLI `export --pdf/--dxf` reportée ; symboles éclatés dans le DXF.

**Amendement d'ADR-0007 § 13 h (accepté par l'utilisateur)** : `SpreadsheetText.Neutralize` préfixe aussi un texte commençant par `'` ; les exports P6–P9 doublent donc l'apostrophe initiale. Aucun test P6–P9 existant n'a dû être modifié.

Décisions prudentes prises en plus (toutes testées) :
1. **Colonnes de bornes `Niveaux` / `Pont`** : listes séparées par « ; » (une entrée par niveau, parallèles), écrites à la création seulement ; différence à la mise à jour → `value.immutable` (Warning). La création P5 « plusieurs lignes de même numéro = une borne à plusieurs niveaux » n'existe plus : même clé → `row.key-duplicate`.
2. **`terminal.import` / `cable.import`** (même id, même comportement de création) passent par `ImportService` en mode création seule, politique « ignorer les lignes en erreur » ; l'interface complète P5 : sans colonne de bornier le bornier cible est celui choisi, un numéro vide est numéroté automatiquement avant l'aperçu.
3. **Colonne `Âmes` ≤ 200** (spec) alors que P5 admettait 1 000 ; `Cable.CoreCount` reste validé [1, 1 000] par le document.
4. **Code de message ajouté** : `row.bulk-warning` (Warning) porte les avertissements de l'édition en masse (repère déjà utilisé, article inconnu ou obsolète), la liste fermée n'en prévoyant pas ; `file.no-rows` (Info) pour un fichier sans ligne de données ; les erreurs de conteneur portent aussi un `Code` `file.*` (`file.binary`, `file.unclosed-quote`, `file.sheet`, `file.encoding`, `file.format`, `file.empty`, `file.error-value`).
5. **`row.id-key-conflict`** : levé pour une borne dont l'Id et la clé (bornier, numéro) désignent deux bornes différentes de bornier différent ; un renommage par Id vers une clé existante dans le même bornier est validé sur l'état résultant (échange de numéros accepté, doublon refusé par `row.invalid-entity`) ; pour les équipements et câbles, renommer vers un repère existant reste un avertissement (règle P6).
6. **Équipement à symboles seuls** : si toutes les cellules renseignées égalent les valeurs de l'équipement P4, la ligne est `Unchanged` (aucun composant créé : aller-retour sans changement) ; sinon un composant est créé (`row.component-for-device`).
7. **Localisation** : « + » de tête retiré à l'import (Info `value.normalized`) et à l'export ; comparaison faite sur les formes normalisées. Un texte commençant par `+` reste signalé `value.formula-like` (Warning).
8. **Attributs réservés** : en plus de `tagLocked` et `article`, `description` et `location` ne sont pas des colonnes `Attribut:` (ils ont leur colonne).
9. **Ligne refusée par la lecture** (formule Excel) : la ligne est absente de la table, le planificateur crée une ligne d'aperçu `Rejected` pour chaque `Error` de lecture portant un numéro de ligne.
10. **Ordre des bornes créées sans colonne `Ordre`** : numérotées à la suite de l'existant, triées par numéro naturel (plan indépendant de l'ordre des lignes).
11. **Identifiants dérivés** : `DerivedId.Of(Seed, "<nature>:<clé pliée>")` ; deux créations à clés ne différant que par la casse ou les accents → `row.key-duplicate`.
12. **Cartouche** : `Lines` = segments (X, Y, Width, Height = de (X, Y) à (X + W, Y + H)) ; `TitleBlockCell.Box` n'utilise que (X, Y) (ancrage sur la ligne de base) ; champ supplémentaire `folio.of` (« 3/12 ») ; libellés sans champ grisés.
13. **`DrawText`** : `Bottom*` = ligne de base ; le DXF écrit donc 73 = 0 pour ce cas (et 72 = 1/2 pour centre/droite), 2 pour milieu, 3 pour haut. Les éléments « pleins » (`Filled`) ne portent que le remplissage ; le contour est un autre élément ; un remplissage de forme est translucide (alpha 90) comme à l'écran.
14. **Équivalence raster** : lissage « subpixel » conservé pour les seuls textes du cadre (comme l'écran d'origine) ; les 35 images produites par la suite de rendu avant et après refactor sont identiques octet pour octet (vérifié par empreintes).
15. **PDF** : Skia écrit les tailles de page en points entiers ; `PdfMediaBoxFix` remplace chaque `/MediaBox` par la taille exacte (± 0,01 pt) et recalcule la table `xref` (testé : chaque entrée pointe son objet). Port `IFolioPdfWriter.Write` : paramètre `monochrome` ajouté ; `PdfMetadata`, `DxfOptions`, `DxfReport` sont déclarés dans l'Application / le Domaine (les ports ne peuvent pas dépendre de l'Infrastructure).
16. **Valeurs spéciales du DXF** : bornes de l'index ACI 8 (65, 65, 65) et 9 (128, 128, 128), motifs de ligne sur une unité de 0,5 mm (« À VALIDER » ; aucune donnée d'éditeur) ; une note « Unités : millimètres » est toujours rendue.
17. **`ExportService.ExportLayoutDxf`** : dimensions du dessin = étendue des primitives projetées (cotes hors-tout comprises).
18. **Potentiels et renvois du dessin papier** : recalculés une fois par révision dans `PrintService` (jamais relus du service de potentiels, jamais périmés).
19. **`ImportException`** déplacée dans le Domaine (`LammeCAD.Domain.Exchange`) pour que l'Application puisse la nommer ; `TabularReader.Read` (adaptateur P5) conservé.
20. **Fichier existant refusé sans remplacement** : `IOException` (liste, PDF) ou entrée « refusé » du rapport (lot DXF).
21. **Test P8 mis à jour** : `LayoutUiTests.All_layout_commands_are_registered_in_the_implantation_menu_with_module_F12` compte désormais `layout.export.dxf` (F-22) en plus des commandes F-12 (+ 1, commande exigée par la spec P10).
