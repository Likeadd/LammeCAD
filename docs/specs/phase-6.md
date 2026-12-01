# Spécification phase 6 : nomenclature, rapports, base d'articles, navigation (F-08, F-09, F-20, F-21 catalogue)

Décision : ADR-0007. Code : `src/LammeCAD.Domain/{Catalog,Reports,Navigation}/` (espaces de noms `LammeCAD.Domain.Articles`, `.Reports`, `.Navigation`). Tests : `tests/LammeCAD.Domain.Tests/{Catalog,Reports,Navigation}/`.

Tout est **Domain pur**, sans état persistant, sans écriture dans le document. Entrée commune : `entities` = tout le document (Id en double → `ArgumentException`) ; `potentials` calculé sur le même instantané. Sortie déterministe, indépendante de l'ordre d'entrée, culture invariante.

**Contenu généré** (revue P6, M2) : prédicat unique `GeneratedContent.IsGenerated(e)` = entité dessinée sur un calque `gen.*` (unifilaire `gen.sld.*`, borniers `gen.terminal.*`, automates `gen.plc.*`, rapports insérés `gen.report.*`). Ce contenu est une vue d'objets déjà comptés : il est exclu de **toutes** les sources de rapports, de la nomenclature, des compteurs, des « non repérés », de l'explorateur, de « Aller à », du détecteur, du planificateur d'articles, de la liaison aux canaux et de l'édition en masse (`NotEditable`). Folio généré = folio portant au moins une entité `gen.*` (`GeneratedContent.Folios`) : non listé par le rapport Folios (un rapport Folios inséré ne se cite donc pas), atteignable par son numéro dans « Aller à » ; le contenu utilisateur qu'il porterait reste compté.

## 1. Base d'articles (`LammeCAD.Domain.Articles`)

```csharp
enum ArticleUnit { Piece, Meter }
sealed record Dimensions(double Width, double Height, double Depth);                 // mm
sealed record ArticleChannel(string Id, string SymbolKey = "", SymbolRole? Role = null, int Count = 1);
sealed record ArticleAccessory(string Reference, decimal Quantity = 1);
sealed record Article { required string Reference; string Manufacturer, Family, Designation, Supplier, SupplierReference;
    ArticleUnit Unit; decimal? Price; double? Weight /* kg */; Dimensions? Size; string DatasheetUrl; ValueMap Characteristics;
    ValueList<string> SymbolKeys; string LayoutKey; ValueList<ArticleChannel> Channels; ValueList<ArticleAccessory> Accessories;
    bool Obsolete; string Replacement; DateTimeOffset? Updated; string Key /* calculée */; }
static class CatalogText { string Fold(string?); string Key(string?); }
interface IArticleCatalog { Article? Find(string? reference); IEnumerable<Article> All; IReadOnlyList<Article> Search(ArticleQuery q); string Currency => ""; }
sealed record ArticleQuery(string Text = "", string Family = "", string Manufacturer = "", string Supplier = "", bool IncludeObsolete = true, int Limit = 200);
sealed class InMemoryArticleCatalog : IArticleCatalog { ctor(IEnumerable<Article>? = null, TimeProvider? = null, string currency = ""); Article Upsert(Article); bool Remove(string); int Count; }   // non thread-safe : All est une vue vivante
static class ArticleSearch { IReadOnlyList<Article> Run(IEnumerable<Article>, ArticleQuery); }
static class ArticleValidator { string? Error(Article); }
```

- **Clé** = `Fold(Reference)` : substituts UTF-16 isolés → U+FFFD (jamais d'exception), FormD, marques diacritiques et caractères de format (U+200B, U+FEFF…) retirés, tirets Unicode (catégorie Pd, U+2010…) → « - », `ToUpperInvariant`, espaces réduits à un et rognés. Clé unique par catalogue. **Collisions assumées** : « RELAIS-É » et « RELAIS-E », « µ » (U+00B5) et « μ » (U+03BC) ont la même clé, donc sont refusés ensemble à l'import (clé en double, message nommant la clé pliée) ; « ı » (i sans point) reste distinct de « I ».
- **Recherche** : mots pliés de `Text` tous contenus dans (référence, fabricant, famille, désignation, fournisseur, réf. fournisseur, clés et valeurs de caractéristiques) ; `Family`/`Manufacturer`/`Supplier` : égalité pliée ; rang 0 = clé égale au texte, 1 = clé commençant par le texte, 2 = autres ; puis clé ordinale ; `Limit` borné à [1, 10 000].
- **Date** : `Upsert` laisse l'article stocké inchangé si le contenu (date ignorée) est identique, sinon `Updated = horloge.GetUtcNow()`. Le constructeur conserve les dates fournies.
- **Validité** (`ArticleValidator`, aussi à la lecture de fichier) : référence non blanche ≤ 128, sans « * » ni « ; » (syntaxe des références du projet), sans substitut isolé, de clé non vide (aussi pour accessoire et remplacement) ; textes ≤ 200 (désignation ≤ 500, URL ≤ 2 000), sans caractère de contrôle ; prix ∈ [0, 1e9] ; poids fini ∈ [0, 1e6] ; dimensions finies ∈ [0, 1e5] ; URL vide ou http(s) absolue, sans identifiants (`user:pass@`) ni espace ; ≤ 200 caractéristiques (clé non blanche ≤ 64, unique casse ignorée ; valeur ≤ 500) ; ≤ 64 symboles ; ≤ 256 canaux (Id non blanc unique, symbole ou rôle requis, rôle défini, `Count` ∈ [1, 1 024]) ; ≤ 64 accessoires (référence non blanche ≠ soi, quantité ∈ ]0, 1e6]) ; remplacement ≠ soi.

### Références dans le projet
```csharp
static class ProjectArticleRefs { const string Attribute = "article"; string? Read(Entity); Entity? Write(Entity, string); bool CanHold(Entity); }
sealed record ArticleRefEntry(string Reference, decimal Quantity);
static class ArticleRefText { (IReadOnlyList<ArticleRefEntry>, IReadOnlyList<string> Errors) Parse(string?); string Format(IEnumerable<ArticleRefEntry>); }
```
Porteurs : `Component.ArticleRef`, `Terminal.ArticleRef`, `Cable.Reference`, attribut `article` de `SymbolInstance`, `TerminalStrip`, `PlcDevice`. Texte ≤ 2 000 caractères (au-delà : refusé en bloc) ; entrées séparées par `;` (blanches ignorées), chacune `[n*]RÉF`, n décimal invariant ∈ ]0, 1e6] (ni exposant, ni signe, ni séparateur de milliers) ; RÉF sans « * » (donc « 1*3*A » est refusé, jamais relu « 3 × A »), sans contrôle ni substitut isolé, de clé non vide. Entrée invalide : ignorée + erreur, **jamais réinterprétée**. `Format` : `"; "`, préfixe `n*` si n ≠ 1, n écrit **sans perte** (jusqu'à 28 décimales) ; entrée non représentable → `ArgumentException` ; `Parse(Format(x)) = x` (propriété FsCheck sur des décimaux arbitraires de ]0, 1e6]). Quantité non entière d'un article à la pièce : comptée telle quelle et signalée (`QuantityOutOfRange`).

### Contrôles et mises à jour
```csharp
enum ArticleIssueKind { InvalidArticleRef, UnknownArticle, ObsoleteArticle, UnknownAccessory, ReplacementUnknown, ReplacementCycle, ReplacementMissing, SymbolWithoutChannel, ArticleConflict, QuantityOutOfRange }
sealed record ArticleIssue(ArticleIssueKind Kind, EntityId Subject, string Detail);
static class ObsoleteArticleDetector { IReadOnlyList<ArticleIssue> Detect(IEnumerable<Entity>, IArticleCatalog); }
sealed record ArticleRefChange(EntityId Entity, string Old, string New);
sealed record ArticleUpdatePlan(ValueList<ArticleRefChange> Changes, ValueList<ArticleIssue> Issues) { bool IsEmpty; IReadOnlyList<ArticleRefChange> Stale(entities); bool IsStale(entities);
    static Entity Apply(Entity, ArticleRefChange); IReadOnlyList<Entity> ApplyTo(IEnumerable<Entity>); }   // périmé → InvalidOperationException
static class ArticleUpdatePlanner { ArticleUpdatePlan Plan(IEnumerable<Entity>, IArticleCatalog, IReadOnlyDictionary<string,string>? replacements = null, bool replaceObsolete = true, bool canonicalize = true); }
sealed record ChannelLink(EntityId Symbol, string Article, string Channel);
sealed record ChannelSlot(EntityId Device, string Article, string Channel, long Count = 1);   // agrégé par (article, canal)
sealed record ChannelReport(ValueList<ChannelLink> Links, ValueList<ChannelSlot> Free, ValueList<ArticleIssue> Issues);
static class ChannelLinker { const long MaxSlotsPerDevice = 4096; ChannelReport Link(IEnumerable<Entity>, ISymbolCatalog, IArticleCatalog);
    IReadOnlyList<ArticleRefEntry> DeviceArticles(Device); IReadOnlyList<ArticleRefEntry> DeviceArticles(Device, out IReadOnlyList<string> conflicts); }
```
- **Detect** : pour chaque entité porteuse et chaque entrée : mal formée, inconnue, obsolète (détail « A → B »), accessoires inconnus. Triées (type, sujet, détail).
- **Plan de mise à jour** : texte mal formé laissé intact (+ `InvalidArticleRef`). Par entrée, résolution jusqu'au **point fixe** d'une seule fonction de transition : référence courante remplacée explicitement (clé pliée) par une cible connue → cette cible ; cible explicite inconnue → `ReplacementUnknown`, puis règle d'obsolescence ; article courant obsolète → son `Replacement` (manquant : `ReplacementMissing` ; inconnu : `ReplacementUnknown` ; dans ces cas inchangé) ; sinon arrêt. Une cible explicite obsolète voit donc sa chaîne suivie. Référence déjà vue ou > 16 pas : `ReplacementCycle`, inchangé (`{A → C, C → A}` n'oscille pas). `canonicalize` réécrit avec l'orthographe du catalogue (rognée) et le format canonique. Changement si au moins une clé remplacée (ou `canonicalize`) et texte différent. **Idempotent, y compris avec `replacements`** (propriété FsCheck). Contenu généré ignoré.
- **Plans périmés** (`ArticleUpdatePlan`, `BulkEditPlan`) : chaque changement porte l'état attendu `Old`. `Stale(entities)` = changements dont l'entité a disparu ou dont la valeur courante ≠ `Old` ; `Apply` et `ApplyTo` lèvent `InvalidOperationException` sur un plan périmé (rien n'est appliqué) ; l'Application replanifie. Le plan de folios générés (`GeneratedFolioPlan`, hors périmètre de ce module) se recalcule par diff et ne porte pas d'état attendu.
- **Canaux** : par équipement, articles = `DeviceArticles` (`Component.ArticleRef` non blanc prioritaire, sinon attributs `article` des membres **dédoublonnés par clé pliée** : dans un membre les entrées de même clé s'additionnent, entre membres une clé compte une fois avec la plus grande quantité, quantités différentes → `ArticleConflict`) ; emplacements = **compteur** par (entrée, canal) = ⌈quantité⌉ × `Count` (aucun emplacement matérialisé : mémoire en O(entrées × canaux)). Membres dans l'ordre de l'équipement : premier canal (ordre des entrées puis des canaux) ayant un emplacement libre de même `SymbolKey`, sinon sans clé et de même rôle, sinon `SymbolWithoutChannel` (seulement si l'équipement a ≥ 1 emplacement). Plus de 4 096 emplacements : `QuantityOutOfRange` (liaison faite). `Free` : un élément par (article, canal) avec le nombre restant.

### Format `lammecad-articles/1`
```json
{ "format": "lammecad-articles/1", "currency": "EUR",
  "articles": [ { "reference": "CT-09", "manufacturer": "Fabricant A", "family": "Contacteurs", "designation": "Contacteur 9 A",
                  "unit": "Piece", "price": 25.40, "weight": 0.3, "size": { "width": 45, "height": 80, "depth": 90 },
                  "datasheetUrl": "https://example.org/ct09.pdf", "characteristics": { "Ue": "400 V" },
                  "symbolKeys": [ "iec.coil" ], "layoutKey": "", "channels": [ { "id": "coil", "role": "Coil", "count": 1 } ],
                  "accessories": [ { "reference": "SUP-1", "quantity": 1 } ], "obsolete": false, "replacement": "",
                  "updated": "2026-11-12T00:00:00+00:00" } ] }
```
camelCase, casse des noms indifférente, commentaires et virgules finales admis, propriétés inconnues ignorées. Seule exception levée : `JsonException` (texte UTF-16 invalide compris, p. ex. `"x\ud800"` en nom de propriété). Refus : texte > 32 Mi caractères (vérifié avant lecture) ; propriété en double dans un objet (casse ignorée) ; profondeur > 16 ; `format` absent ou ≠ ; `currency` hors 0-8 lettres majuscules ; > 200 000 articles (compté pendant le pré-passage, avant désérialisation) ; énumération qui n'est pas un nom exact (`"Piece, Meter"` refusé) ; article nul ; `reference` absente ; énumération en entier ou inconnue ; nombre en texte, NaN, hors bornes ; article invalide ; clé en double. Écriture : articles triés par clé, champs nuls omis ; `Parse(Write(f))` = f trié. Aucune métadonnée de type n'est interprétée.

## 2. Nomenclature (`LammeCAD.Domain.Reports`)
```csharp
sealed record BomOccurrence(EntityId Source, string Tag, string Reference, decimal Quantity, bool Accessory, string Folio, string Location, string Section);
enum BomStatus { Ok, Unknown, Obsolete }
sealed record BomLine(string Key, string Reference, Article? Article, decimal Quantity, ArticleUnit Unit, ValueList<string> Tags, ValueList<EntityId> Sources,
    BomStatus Status, decimal? UnitPrice, decimal? TotalPrice, ValueList<string> Folios, ValueList<string> Locations, ValueList<string> Sections) { string Error; }
sealed record Bom(ValueList<BomLine> Lines) { string Currency; decimal Total; int UnpricedLines; }   // BomOccurrence { string Error; }
// BomBuilder.MaxLineQuantity = 1e9 ; BomBuilder.MaxCableLength = 1e9 m
static class BomBuilder { Bom Build(entities, ISymbolCatalog, IArticleCatalog, Func<BomOccurrence,bool>? filter = null);
    IReadOnlyList<BomOccurrence> Occurrences(entities, ISymbolCatalog, IArticleCatalog); Bom Aggregate(IEnumerable<BomOccurrence>, IArticleCatalog); }
enum BomChangeKind { Added, Removed, Changed }
sealed record BomDiffLine(Key, Reference, Kind, OldQuantity, NewQuantity, OldUnitPrice?, NewUnitPrice?, OldTotal?, NewTotal?, TagsAdded, TagsRemoved) { DeltaQuantity; DeltaTotal; }
sealed record BomDiff(ValueList<BomDiffLine> Lines, decimal OldTotal, decimal NewTotal) { DeltaTotal; IsEmpty; }
static class BomComparer { BomDiff Compare(Bom old, Bom @new); }
```
**Occurrences** (contenu généré exclu) : (1) chaque équipement de `DeviceModel` : `DeviceArticles`, repère de l'équipement, folio de l'ancre ; (2) composants sans symbole : `ArticleRef` ; (3) symboles non-équipements de définition connue portant `article`, sauf s'ils sont liés à un niveau de `Terminal` ; (4) bornier (attribut) et chaque borne (`ArticleRef`, à défaut l'attribut `article` du premier symbole lié qui en porte un ; repère `X1:5`, folio du premier niveau dessiné, localisation du bornier) ; borne dont le bornier est absent : comptée, repère `?:5` ; (5) câbles (`Reference`) ; (6) automates (attribut). Article connu au mètre sur un câble : quantité = n × longueur (arrondie au mm, longueur non finie ou négative → 0, > 1e9 m → occurrence en erreur). Chaque entrée d'article connu ajoute ses accessoires (n × quantité d'accessoire, un niveau). Section/localisation : attribut `function`/`location` > segment `=`/`+` du repère > réglages de folio/projet.
**Lignes** : regroupement par clé, triées par clé ordinale ; `Reference` = orthographe du catalogue, sinon plus petite saisie ; repères, folios, localisations, sections distincts en ordre naturel ; **prix total = arrondi au centime (2 décimales, demi loin de zéro) de prix unitaire × quantité** (nul si inconnu) : c'est la valeur imprimée, et `Total` = Σ prix totaux connus (exact) = somme des montants imprimés. Quantité de ligne saturée à `MaxLineQuantity` (1e9) : au-delà, ou si une occurrence est en erreur, `Error` renseigné, prix total nul (ligne non chiffrée, drapeau `Error` dans le rapport). Aucune `OverflowException` possible. `Currency` = devise du catalogue.
**Comparaison** : devises renseignées et différentes → `ArgumentException` ; par clé ; ligne modifiée si quantité, unité, prix unitaire, état, erreur ou repères diffèrent ; lignes identiques omises ; `DeltaTotal` d'une ligne compte 0 pour un côté sans prix ; `BomDiff.DeltaTotal = NewTotal − OldTotal = Σ DeltaTotal`.

## 3. Rapports
```csharp
enum ReportSource { Bom, Components, Symbols, Wires, Cables, Terminals, Io, CrossReferences, Folios, Signals, Issues }
enum FieldKind { Text, Integer, Decimal, Currency, Quantity }   enum ReportAggregate { None, Sum, Count }
enum FilterOperator { Equals, NotEquals, Contains, StartsWith, In, Blank, NotBlank }
[Flags] enum ReportRowFlags { None, Warning, Error, Unknown, Obsolete }
sealed record ReportColumn(string Field, string Header = "", ReportAggregate Aggregate = None);
sealed record ReportSort(string Field, bool Descending = false);   sealed record ReportFilter(string Field, FilterOperator Operator, string Value = "");
sealed record ReportDefinition { [JsonRequired] Format = "lammecad-report/1"; required Key; Title; Source; Columns; Sort; GroupBy = ""; Filters; Totals; string? Error(); }
readonly record struct ReportValue(string Text, decimal? Number);
sealed record ReportTable(Key, Title, Source, Columns, ValueList<ReportRow> Rows, ValueList<ReportGroup> Groups, ValueList<ReportValue?> Totals) { RowsOf(EntityId); }
sealed record ReportRow(ValueList<ReportValue> Cells, ValueList<EntityId> Entities, ReportRowFlags Flags, EntityId? Folio);
sealed record ReportGroup(string Key, int First, int Count, ValueList<ReportValue?> Subtotals);
static class ReportEngine { ReportTable Run(entities, ISymbolCatalog, IArticleCatalog?, PotentialResult?, CrossReferences?, ReportDefinition); int CompareValues(ReportValue, ReportValue); }
static class ReportFields { IReadOnlyList<ReportField> For(ReportSource); bool IsValid(source, field); }
static class ReportTemplates { Bom, Components, Wires, Cables, Terminals, Io, CrossReferences, Folios, Untagged, Errors, Signals; All; Find(key); }
static class ReportJson { ReportDefinition Parse(string); string Write(ReportDefinition); }
static class ReportFolioGenerator { EntityId OwnerOf(string key); string LayerOf(EntityId); GeneratedFolioPlan Plan(entities, owner, ReportTable, GeneratedFolioOptions? = null); }
static class NaturalOrder { IComparer<string> Comparer; int Compare(string?, string?); }
```
- **Champs** : liste par source dans `ReportFields` (ex. Bom : reference, designation, manufacturer, family, supplier, supplierReference, quantity, unit, tags, unitPrice, totalPrice, weight, totalWeight, status, replacement, datasheet, folio, location, section, tag), plus `attr.<nom>` (attribut de l'entité principale, texte ; nom non blanc, même règle que l'édition en masse).
- **Pipeline** : collecte (ordre déterministe propre à chaque source) → filtres (ET ; comparaison pliée ; `In` = valeurs séparées par `|`) → recherche (explorateur) → tri **stable** (groupe d'abord, puis clés ; deux nombres : numérique ; blanc en premier ; colonne `attr.*` : textes décimaux invariants comparés numériquement et placés avant les autres textes ; sinon ordre naturel : chiffres numériques, texte plié, égalité départagée en ordinal) → groupes consécutifs de même texte → agrégats.
- **Nomenclature** : filtres sur folio, location, section, tag, reference, designation, manufacturer, family, supplier appliqués **aux occurrences** avant regroupement ; autres filtres sur les lignes.
- **Agrégats** : `Sum` = somme décimale exacte des nombres (blanc = 0), champs numériques seulement ; `Count` = cellules non blanches. Invariant : total = Σ lignes = Σ sous-totaux.
- **Texte et arrondi (règle unique)** : `ReportValue.Of(n, kind)` arrondit `n` à la précision affichée de sa nature (Integer 0, Currency 2, autres 3 décimales ; demi loin de zéro) et formate ce nombre (« 0 », « 0.00 », « 0.### », culture invariante) : `Number` est exactement la valeur lue dans `Text`, donc tout total ou sous-total (somme exacte des `Number`) est égal à la somme des cellules imprimées. Drapeaux : inconnu/obsolète (Warning), anomalie (Error), non repéré/non numéroté/non adressé (Warning).
- **Définition valide** (`Error()`, sinon `ArgumentException` au `Run`, `JsonException` au `Parse`) : format exact ; clé 1-64 `[a-z0-9._-]` ; titre et en-têtes ≤ 200 ; source définie ; 1-64 colonnes ; champs connus ; `Sum` interdit sur un champ texte ; ≤ 8 tris ; ≤ 32 filtres (opérateur défini, valeur ≤ 500) ; regroupement vide ou champ connu. Fichier : ≤ 1 Mi caractères, propriétés uniques, profondeur ≤ 8, énumérations en texte.
- **Prédéfinis** : nomenclature (tri fabricant puis référence, total des prix ; pas de total des quantités, qui additionnerait pièces et mètres), composants, fils, câbles (total des longueurs), borniers (regroupés par bornier), E/S, renvois croisés (une ligne par contact, bobine sans contact, renvoi de potentiel), folios, symboles non repérés (Symbols, `isDevice = oui`, `tag` vide), erreurs (potentiels, repérage, bornes, câbles, automates, articles ; compte), signaux.
- **Folio de rapport** : `Folio.Kind = Bom`, en-tête ; par groupe, une ligne de titre (jamais en dernière ligne de page), ses lignes, une ligne « Sous-total » ; ligne « Total » ; libellé « Total »/« Sous-total » dans la première colonne sans agrégat. Largeurs proportionnelles à la plus longue cellule, en-têtes, sous-totaux et totaux compris : colonnes texte bornées à [4, 40] et tronquées par « … », **nombres jamais tronqués** ; titre et clés de groupe ajustés à la largeur. Titre de folio réécrit seulement s'il est blanc ou de la forme exacte « Rapport … — page n/m ». Le texte ajouté par l'utilisateur sur le calque `gen.report.*` est supprimé à la régénération (ADR-0006 § 11, à signaler dans l'UI). Diff, identifiants dérivés, idempotence : ADR-0006 § 11.
- **Export tableur/CSV** : `SpreadsheetText.Neutralize(string|ReportValue)` (Domain, pur) ; tout exporteur l'applique à chaque cellule texte, en-tête, titre, repère et attribut : préfixe « ' » si le premier caractère non blanc est `= + - @` (ou leur forme pleine chasse) ou si le texte commence par une tabulation ou un retour chariot ; un nombre est écrit comme nombre, inchangé.

## 4. Navigation (`LammeCAD.Domain.Navigation`)
```csharp
enum ExplorerList { Components, Terminals, Cables, Wires, Signals, Io }
sealed class DataExplorerModel { static Build(entities, ISymbolCatalog, IArticleCatalog? = null, PotentialResult? = null, long version = 0); long Version;
    static ReportSource SourceOf(ExplorerList); static ReportDefinition DefaultView(ExplorerList);
    ReportTable View(ExplorerList, ReportDefinition? view = null, string search = ""); IReadOnlyDictionary<ExplorerList, IReadOnlyList<int>> Locate(EntityId); }
enum NavigationKind { Folio, Device, Terminal, TerminalStrip, Wire, Cable, IoPoint, OffPage, Signal }
sealed record NavigationTarget(EntityId FolioId, EntityId? Entity, Rect2? Bounds, NavigationKind Kind, string Label);
sealed class GoToResolver { ctor(entities, ISymbolCatalog, PotentialResult? = null, long version = 0); long Version; IReadOnlyList<NavigationTarget> Resolve(string?); }
enum BulkEditRejection { Missing, NotEditable, Locked, InvalidValue, AmbiguousTag }
sealed record BulkEditChange(EntityId Entity, string Field, string Old, string New);
sealed record BulkEditRejected(EntityId Entity, BulkEditRejection Reason, string Detail);
sealed record BulkEditPlan(string Field, Changes, Rejected, Warnings) { IsEmpty; Stale(entities); IsStale(entities); static Entity Apply(Entity, BulkEditChange); IReadOnlyList<Entity> ApplyTo(entities); }
static class BulkEdit { Fields; ReservedAttributes; bool IsField(string); string? Read(Entity, string field);
    BulkEditPlan Plan(entities, IEnumerable<EntityId> rows, string field, string value, IArticleCatalog? articles = null, ISymbolCatalog? symbols = null); }
```
- **Explorateur** : sources collectées une fois par modèle (cache paresseux, non thread-safe : un modèle par instantané ; `Version` = jeton fourni par l'appelant pour vérifier qu'il est à jour ; vues par défaut de `Locate` mises en cache) ; vue = `ReportDefinition` de même source. Lignes : entité principale en premier, puis objets liés (composant → symboles ; borne → bornier, symboles ; fil → âme, câble ; câble → âmes, fils ; E/S → voie, carte, automate, symbole ; signal → fils, symboles). `Locate(id)` = lignes de chaque vue par défaut citant `id`.
- **Aller à** : texte rogné ; vide ou > 200 caractères → aucune cible. `/N` ou `/N.C` : folios numéro N, colonne C cadrée (pleine hauteur de la zone de repérage ; C hors cadre → folio entier). Sinon clé pliée exacte parmi : n° de folio, repère d'équipement (ancre), désignation de borne `X1:5`/`X1:5.2` (et `X1:5` pour le niveau 1 d'une borne multi-niveaux), repère de bornier (première borne dessinée), n° de fil (chaque fil), câble (fil de la première âme affectée), adresse d'E/S (symbole lié), label de renvoi (chaque symbole), nom de signal (premier membre dessiné). Sans correspondance exacte : clés commençant par le texte (toutes collectées, triées, puis coupées : ce sont les 50 premières de l'ordre annoncé). Seules les cibles posées sur un folio existant (équipement : ancre, sinon premier membre dessiné sur un folio existant) ; ≤ 50, triées (nature, n° de folio, Id de folio, Y, X, Id). `Version` : jeton de l'instantané. `Bounds` = boîte de l'entité (`EntityGeometry.Bounds`).
- **Édition en masse** : champs `tag`, `description`, `article`, `signal`, `comment`, `location`, `attr.<nom>` (nom non blanc de 1-64 caractères ; `attr.tagLocked` et `attr.article`, casse ignorée, sont réservés → `ArgumentException` : le verrou ne s'efface jamais en masse, l'article passe par le champ `article`). Valeur rognée ; > 1 000 caractères, caractère de contrôle ou référence d'article mal formée → toutes les lignes `InvalidValue`. Lignes dédupliquées ; entité absente → `Missing` ; contenu généré ou champ inexistant pour le type → `NotEditable`. Chaque ligne est résolue en **objet** via `DeviceModel` (catalogue de symboles recommandé) : `tag`, `article`, `description`, `location` d'un symbole d'un équipement à composant → écrits sur le composant ; `tag` d'un symbole d'un équipement sans composant regroupé par repère → **tous les membres** (un changement par membre, un seul objet). `tag` : verrou de l'équipement (`Device.Locked` : composant ou l'un des symboles) → `Locked` ; même repère non blanc pour ≥ 2 objets → tous `AmbiguousTag` ; repère déjà porté par un autre équipement ou composant (ou, hors équipements, une autre entité de même type) → avertissement. Les rejets portent l'Id de la **ligne** demandée. `article` : inconnu/obsolète → avertissement (si catalogue fourni). Valeur blanche : attribut/référence retiré. Changements (ancienne ≠ nouvelle) triés par Id. Champ inconnu → `ArgumentException`.

## Invariants
1. Tous les rapports, nomenclatures, comparaisons, plans et index sont identiques pour toute permutation de l'entrée.
2. Total = Σ lignes = Σ sous-totaux (décimal exact) ; `Bom.Total` = Σ prix totaux connus ; `BomDiff.DeltaTotal` = Σ écarts = différence des totaux.
3. Prix inconnu jamais compté comme 0 dans une cellule (cellule vide, ligne signalée).
4. `ArticleUpdatePlan` et `BulkEditPlan` : replanifier sur l'état obtenu (mêmes arguments, `replacements` compris) → aucun changement ; aucun plan n'écrit dans le document ; un plan périmé n'est jamais appliqué.
5. Aller-retour JSON sans perte : `lammecad-articles/1` (trié par clé) et `lammecad-report/1`.
6. Somme des montants **imprimés** = total imprimé (règle d'arrondi unique de `ReportValue.Of`).
7. Aucune entrée (texte UTF-16 invalide, quantités extrêmes, catalogue hostile) ne fait lever autre chose que `JsonException` aux lectures de fichiers, ni quoi que ce soit aux moteurs de rapports et de navigation ; mémoire de `ChannelLinker` en O(entrées × canaux).

## Cas limites
Référence en casse/espaces variés ; quantités `2*` et décimales ; référence mal formée ; article inconnu, obsolète, obsolète sans remplacement, chaîne de remplacements, boucle ; accessoire inconnu ; câble au mètre sans longueur ; composant sans symbole ; symbole de borne lié et libre ; équipement à attributs identiques sur plusieurs membres ; composant et attribut de symbole en conflit (composant prioritaire) ; projet vide ; potentiels absents ; fichiers hostiles (format absent, propriétés en double, NaN, 1e400, 1e40 en décimal, énumération entière, URL `file:`/`javascript:`, profondeur 100, tronqué, > taille maximale).

## Critères d'acceptation (tests)
- Doré : K1-K3 « CT-09 » (casse variée) regroupés (quantité 3, repères K1, K2, K3) avec accessoire SUP-1 × 3 ; Q1 obsolète ; M1 inconnu (prix vide, drapeau) ; X1:1/X1:2 ; câble 12,5 m ; total 167,15 ; une ligne sans prix. Filtre « folio = 1 » appliqué avant regroupement. Comparaison avant/après (ajout, retrait, modifiées, Δ total 20,60).
- FsCheck : déterminisme et permutation de tous les rapports, totaux = Σ lignes et Σ sous-totaux, comparaison cohérente, aller-retour JSON aléatoire des articles.
- Navigation : chaque nature de cible, préfixe, emplacement `/N.C`, explorateur filtré/trié/synchronisé, édition en masse (redirection composant, rejets, avertissements, idempotence).
- Revue P6 : chaque point de `docs/reviews/review-p6-reports-catalog.md` a un test de non-régression (`CatalogReviewTests`, `ReportReviewTests`, `NavigationReviewTests`) ; `Every_template_runs_on_the_golden_project` exige des lignes pour chaque modèle (projet enrichi d'un automate, d'un symbole non repéré et d'un renvoi).
- Performance (5 000 symboles, 2 500 composants, **20 000 articles**, médiane de 5, Debug, collection non parallèle `P5PerformanceCollection`) < 300 ms chacun, `DataExplorer.Locate` compris ; mesuré : `BomBuilder.Build` 44 ms, nomenclature 118 ms, composants 73 ms, fils 41 ms, explorateur 50 ms, index « Aller à » 29 ms (1 000 résolutions < 1 ms), détecteur 4 ms, recherche 4 ms, édition en masse 3 ms ; rapport d'erreurs (tous les contrôles) 98 ms (seuil 1 s).

## Hors périmètre (à intégrer)
Infrastructure : `IArticleCatalog` sur `.vlib`, import/export `lammecad-articles/1`, export tableur/PDF/CSV de `ReportTable` (anti-injection de formules existante). Application : commandes `report.*`, `component.catalog.link`, `library.update`, `window.goto`, `window.data.explorer` ; application des plans en une transaction. UI : panneaux. Article d'une carte d'E/S (`IoModule` sans attributs).
