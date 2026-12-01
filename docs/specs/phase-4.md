# Spécification phase 4 — repérage, numérotation des fils, renvois croisés **[CRITIQUE]** (F-05)

Décision d'architecture : ADR-0005. Code : `src/LammeCAD.Domain/Tagging/`, `src/LammeCAD.Domain/CrossRef/` · Tests : `tests/LammeCAD.Domain.Tests/Tagging/`, `tests/LammeCAD.Domain.Tests/CrossRef/`.

Tout est **Domain pur** (aucune dépendance hors Domain), sans état, sans écriture : chaque moteur prend un instantané d'entités et rend un **plan** (changements proposés) ou un résultat immuable. L'Application applique un plan dans **une** transaction (undo exact, ADR-0003).

## Interfaces

```csharp
namespace LammeCAD.Domain.Tagging;

// --- emplacement ---
readonly record struct GridLocation(EntityId FolioId, int FolioNumber, int Column, int Row) : IComparable<GridLocation>
{   string RowLetter { get; } }                                   // FolioFrame.RowLabel : A..Z, AA, AB…
static class FolioGrid { GridLocation Locate(Folio? folio, EntityId folioId, Point2 p); }  // délègue à FolioFrame

namespace LammeCAD.Domain.Geometry;                              // source unique du cadre (rendu + repérage)
readonly record struct FolioFrame(double width, double height, int columns, int rows) {
    const double OuterMargin = 10, InnerMargin = 15; static FolioFrame Of(Folio);
    double Width, Height; int Columns, Rows;                     // Columns, Rows ≥ 1
    Rect2 Outer, Inner; double ColumnWidth, RowHeight; double ColumnX(int col); double RowY(int row);
    int ColumnAt(double x); int RowAt(double y); (int Column, int Row) Locate(Point2 p); Rect2 Cell(int col, int row);
    static string ColumnLabel(int col); static string RowLabel(int row); }

// --- composants multi-symboles ---
sealed record DeviceMember(SymbolInstance Symbol, SymbolDefinition? Definition, GridLocation Location) { SymbolRole Role; }
sealed class Device {
    EntityId Id;                    // Component.Id, sinon plus petit Id de symbole membre
    Component? Component; string Tag; // repère courant (Trim)
    IReadOnlyList<DeviceMember> Members;  // triés (emplacement, Y, X, Id)
    DeviceMember Anchor;            // bobine (première) sinon premier membre
    IReadOnlyList<DeviceMember> Coils, Contacts;
    string FunctionCode;            // Component.FunctionCode (Trim) : utilisé tel quel
    string DefinitionLetter;        // lettre de la bobine, sinon du premier membre qui en a une
    bool Locked;
}
enum TagIssueKind { DuplicateTag, MultipleCoils, OrphanContact, MissingComponent, ContactOverCapacity, InvalidContactCapacity,
                    WireNumberConflict, WireNumberDuplicate }
sealed record TagIssue(TagIssueKind Kind, EntityId Subject, string Detail);
sealed class DeviceModel {
    static DeviceModel Build(IEnumerable<Entity> entities, ISymbolCatalog catalog);
    ProjectInfo? Info; IReadOnlyDictionary<EntityId, Folio> Folios;
    IReadOnlyList<Device> Devices;                 // triés par (Anchor.Location, Y, X, Id)
    Device? DeviceOf(EntityId symbol); IReadOnlyList<TagIssue> Issues;
    IReadOnlyList<Component> UnusedComponents;     // composants sans symbole, repères réservés
}

// --- réglages (ProjectInfo.Settings) ---
enum TagScheme { Sequential, PerFolio, FolioColumn, Iec81346, Ansi }
sealed record TagSettings { TagScheme Scheme; string? Template; ValueMap Raw;
    string EffectiveTemplate; string MapLetter(string); (string Function, string Location) FolioAspects(EntityId folio);
    static TagSettings FromSettings(ValueMap settings); }          // FormatException si invalide
enum WireNumberScheme { Sequential, FolioColumn, Origin, VoltageType }
sealed record WireNumberSettings { WireNumberScheme Scheme; string? Template; ValueMap Raw;
    string EffectiveTemplate; string TypePrefix(string wireType); static WireNumberSettings FromSettings(ValueMap); }
static class TagTemplate { /* Parse / Render, voir § Gabarits */ }

// --- plans ---
sealed record TagChange(EntityId Entity, string OldTag, string NewTag);
sealed record TagPlan(ValueList<TagChange> Changes, ValueList<TagIssue> Issues) {
    bool IsEmpty; static Entity Apply(Entity e, TagChange c); IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities); }
static class TagEngine {
    const string LockedAttribute = "tagLocked", FunctionAttribute = "function", LocationAttribute = "location";
    TagPlan Plan(IEnumerable<Entity> entities, ISymbolCatalog catalog, TagSettings? settings = null, bool renumberExisting = true); }

sealed record WireNumberChange(EntityId Wire, string? OldNumber, string NewNumber);
sealed record WireNumberPlan(ValueList<WireNumberChange> Changes, ValueList<TagIssue> Issues) {
    bool IsEmpty; static Wire Apply(Wire w, WireNumberChange c); IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities); }
static class WireNumbering {
    WireNumberPlan Plan(IEnumerable<Entity> entities, PotentialResult potentials, WireNumberSettings? settings = null, bool renumberExisting = true); }

namespace LammeCAD.Domain.CrossRef;
enum ContactKind { Power, NormallyOpen, NormallyClosed, Changeover }
sealed record ContactCapacity(int Power, int NormallyOpen, int NormallyClosed, int Changeover) {
    int Of(ContactKind k); static bool TryParse(string? text, out ContactCapacity? capacity); }
sealed record ContactEntry(EntityId Symbol, ContactKind Kind, ValueList<string> Pins, GridLocation Location);
sealed record CoilEntry(EntityId DeviceId, string Tag, EntityId Coil, GridLocation Location, ValueList<ContactEntry> Contacts, ContactCapacity? Capacity) {
    int Used(ContactKind k); int? Free(ContactKind k); }
sealed record OffPageEnd(EntityId Symbol, GridLocation Location);
sealed record OffPageLink(string Label, NodeRef? Potential, ValueList<OffPageEnd> Sources, ValueList<OffPageEnd> Destinations);
sealed class CrossReferences {
    IReadOnlyList<CoilEntry> Coils; IReadOnlyList<OffPageLink> OffPages; IReadOnlyList<TagIssue> Issues;
    CoilEntry? ForTag(string tag); CoilEntry? ForSymbol(EntityId symbol);        // bobine ou contact
    OffPageLink? ForLabel(string label); ValueList<OffPageEnd> OppositeEnds(EntityId offPageSymbol); }
static class CrossReferenceEngine { const string CapacityAttribute = "contacts";
    CrossReferences Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult? potentials = null); }
static class CrossRefText { string Location(GridLocation); string Contact(ContactEntry); string Ends(IEnumerable<OffPageEnd>); }
```

Entrées : `entities` = tout le document (`doc.Entities`) ; seuls `ProjectInfo`, `Folio`, `Component`, `SymbolInstance`, `Wire` sont lus. Un identifiant d'entité en double → `ArgumentException` (violation de contrat, comme ADR-0004). `potentials` doit avoir été calculé sur le **même** instantané (fils absents de l'instantané ignorés).

## Emplacement (grille de repérage)
**Source unique : `FolioFrame`** (Domain/Geometry), utilisée par le repérage **et** par le cadre imprimé (`SceneRenderer.DrawFrame`) : cadre extérieur à 10 mm, cadre intérieur (zone de repérage) à 15 mm ; Columns, Rows < 1 → 1 ; largeur de colonne cw = (Width − 30) / Columns, hauteur de rangée rh = (Height − 30) / Rows ; colonne i = [15 + (i−1)·cw, 15 + i·cw[ (un point sur un trait appartient à la case suivante, calcul identique à celui des traits).
`FolioGrid.Locate` : point de référence du symbole (`Position`) → `FolioFrame.Locate`. Point hors cadre intérieur (bande des libellés, marge, hors feuille) : **colonne/rangée la plus proche** (bornage à [1, n]). Coordonnée non finie, zone de repérage de taille ≤ 0 ou non finie → 1. Folio absent de l'instantané : cadre par défaut de `Folio` et `FolioNumber` = 0 (signalé `MissingFolio`). Ordre total : (FolioNumber, FolioId, Column, Row). Libellés : colonnes « 1 »…« N », rangées A…Z puis AA, AB… (`FolioFrame.RowLabel`, mêmes libellés au cadre imprimé).
Invariant (test `FolioFrameTests`) : tout point intérieur à une case imprimée est localisé dans cette case (A4, A3, A0, colonnes/rangées personnalisées).

## Composants multi-symboles (règles de rattachement)
Symboles **non équipements**, exclus du modèle : rôles `Terminal`, `Jumper`, `OffPageIn`, `OffPageOut`, `Earth` (les borniers ont leur propre repérage, phase ultérieure). Symbole de clé inconnue : membre possible, rôle `Generic`, sans lettre.

Pour chaque symbole (ordre des Id) :
1. **Affectation explicite** : `ComponentId` désignant un `Component` présent → membre de ce composant. `ComponentId` inconnu → `MissingComponent` (sujet : symbole) puis règle 2.
2. **Même repère** : `Tag.Trim()` non vide égal (ordinal, sensible à la casse) au repère d'un `Component` → membre de ce composant (s'il y en a plusieurs : le plus petit Id). Sinon membre du **groupe implicite** de ce repère.
3. Sans composant ni repère : équipement à lui seul.

Repère courant d'un équipement : `Component.Tag.Trim()` ; sinon le repère du groupe ; vide pour un symbole seul. Un `Component` sans symbole n'est pas un équipement (aucun emplacement : ni repéré ni renvoyé).
Verrouillage : attribut `tagLocked` (`true`/`1`, insensible à la casse) sur le `Component` **ou sur l'un des symboles** → équipement entier verrouillé.

Anomalies (`DeviceModel.Issues`, triées Kind, Subject, Detail) :
| Kind | Règle | Subject | Detail |
|---|---|---|---|
| DuplicateTag | ≥ 2 équipements de même repère non vide (seul cas possible : ≥ 2 `Component` de même repère) | Id de chaque équipement | repère |
| MultipleCoils | ≥ 2 bobines dans un équipement (la première dans l'ordre sert aux renvois) | équipement | repère |
| OrphanContact | contact (NO/NF/inverseur/puissance) dont la lettre de définition est celle d'une bobine du catalogue (K, Y…) dans un équipement sans bobine. Les contacts S, B, F (boutons, capteurs, auxiliaires de disjoncteur) ne sont pas orphelins | symbole | repère |
| MissingComponent | `ComponentId` inconnu | symbole | Id du composant |
| MissingFolio | symbole (tout rôle) dont le folio est absent de l'instantané (emplacement « /0.x », trié avant le folio 1) | symbole | Id du folio |
| DuplicateFolioNumber | ≥ 2 folios de même numéro (renvois ambigus) | chaque folio | numéro |

## Repérage automatique (`TagEngine.Plan`)
Réglages (`ProjectInfo.Settings`, sinon défaut ; `settings` explicite prioritaire) :
| Clé | Valeur |
|---|---|
| `tag.scheme` | `sequential` (défaut), `perFolio`, `folioColumn`, `iec81346`, `ansi` (insensible à la casse) |
| `tag.template` | gabarit remplaçant celui du schéma (en IEC 81346 : partie produit) ; valeur blanche = non défini (gabarit du schéma) |
| `tag.letter.<X>` | préfixe affiché pour la lettre de définition X (ANSI : table par défaut, voir ADR) |
| `tag.function`, `tag.location` | aspects IEC 81346 par défaut du projet |
| `tag.folio.<GUID>.function` / `.location` | aspects IEC 81346 d'un folio (le `Folio` n'a pas d'attributs : stockés au projet). Clé écrite au format « N » ; tout format de GUID est lu (la clé « N » l'emporte) |
Valeur invalide (schéma inconnu, gabarit mal formé) → `FormatException` nommant la clé.

Gabarits (§ Gabarits) par schéma : Sequential `{L}{N}` (K1) · PerFolio `{L}{F}{N:2}` (K301 ; **limite** : au-delà de 99 équipements d'une lettre sur un folio, K3101 se lit comme « folio 31 » — unicité garantie, lisibilité non ; utiliser `{L}{F}.{N:2}` pour les gros folios) · FolioColumn `{L}{F}{C:2}` (K305, puis K305.2) · Iec81346 `{L}{N}` précédé de `=fonction+localisation-` (segments vides omis : `=A1+L2-K1`, `+L2-K1`, `-K1`) · Ansi `{N}{L}` (1CR, 2M).
Valeurs : `L` = `Component.FunctionCode` **tel quel** s'il est non vide, sinon `MapLetter(lettre de définition)` ; `F`, `C`, `R` = emplacement de l'**ancre** ; aspects IEC 81346 : attributs `function`/`location` du composant, sinon de l'ancre, sinon du folio de l'ancre, sinon du projet.

Algorithme (déterministe, ne dépend que des emplacements, lettres, verrous — jamais des repères non verrouillés en mode complet) :
1. Équipements **repérables** : lettre `L` non vide. Les autres sont ignorés (aucun changement).
2. Pris = repères des équipements verrouillés et des équipements non repérables (repère de l'équipement **et** repères non vides de leurs symboles, affichés quand le composant n'en a pas), et des `Component` sans symbole (`DeviceModel.UnusedComponents`) : sans cette réserve, un symbole recevant le repère d'un composant vide y serait rattaché au passage suivant (idempotence, contre-exemple FsCheck).
3. Si `renumberExisting` = faux : dans l'ordre des équipements, un équipement repérable non verrouillé de repère non vide le garde s'il n'est pas déjà pris (le premier gagne), sinon il est renuméroté.
4. Dans l'ordre des équipements, chaque équipement restant reçoit le premier candidat libre de sa **clé** (rendu du gabarit sans `N`) : compteur par clé à partir de 1 ; avec `{N}` : rendu avec n ; sans `{N}` : clé pour n = 1, clé + « . » + n ensuite.
5. Changements (équipement non verrouillé, repère final T) : `Component.Tag` ≠ T → changement du composant ; symbole membre de repère ≠ T, sauf repère vide dans un composant (il affiche celui du composant) → changement du symbole. **Un renommage est propagé à toutes les représentations.**
`TagPlan.Changes` triés par Id d'entité ; `Issues` = celles du modèle (état avant plan).

## Numérotation des fils (`WireNumbering.Plan`)
Réglages : `wire.scheme` = `sequential` (défaut, `{N}`), `folioColumn` (`{F}{C:2}` → 305, 305.2), `origin` (`{S}` pour un potentiel nommé, sinon `{N}`), `voltageType` (`{T}{N}`) ; `wire.template` ; `wire.typePrefix.<type>` (préfixe de `{T}`, défaut : le type lui-même).
Groupes = potentiels de `potentials` contenant ≥ 1 fil de l'instantané. Ancre d'un groupe : minimum sur ses fils de (emplacement du plus petit point (X puis Y), Y, X, Id). `S` = premier `Potential.Names` ; `T` = plus petit `WireType` non vide des fils, préfixé.
1. Numéros verrouillés (`NumberLocked` **et** `Number.Trim()` non vide ; un verrou sur un numéro blanc ne verrouille rien et le fil est numéroté, comme dans `PotentialEngine`) : un seul distinct → numéro du groupe ; plusieurs → `WireNumberConflict` (sujet : plus petit fil, détail : numéros triés « / »), groupe **inchangé**. Un même numéro verrouillé sur ≥ 2 groupes (groupes en conflit compris) → `WireNumberDuplicate` (une par groupe), numéros conservés.
2. Pris = numéros verrouillés + **tous** les numéros non blancs (Trim) des fils d'un groupe en conflit (laissés affichés). Mode `renumberExisting` = faux : un groupe dont tous les fils portent le même numéro non vide le garde s'il est libre.
3. Les autres groupes, dans l'ordre des ancres, reçoivent le premier candidat libre (même règle de compteur que les repères).
4. Changement pour chaque fil sans verrou effectif dont `Number` ≠ numéro du groupe. **Tous les fils d'un potentiel portent le même numéro.**

## Renvois croisés (`CrossReferenceEngine.Build`)
- Une entrée par équipement **à bobine** (première bobine). Contacts = membres de rôle `PowerContact` / `ContactNo` / `ContactNc` / `ContactCo`, triés (Kind, emplacement, Y, X, Id). Broches = `Label` (sinon `Id`) des broches de la définition, dans l'ordre de définition.
- Capacité : attribut `contacts` du composant, sinon de l'instance de bobine, sinon de la définition de bobine. Format : termes `<n><genre>` séparés par `+`, `,`, `;` ou espaces ; genre `P`, `NO`, `NC`/`NF`, `CO`/`OF` (insensible à la casse), n ∈ [0, 999], genres répétés additionnés. Texte sans aucun terme (« + », « ,; ») = invalide. Invalide → `InvalidContactCapacity` (sujet : bobine), capacité nulle. **« nP » compte des pôles** : un contact de puissance occupe `ContactEntry.Poles` pôles = attribut `poles` de sa définition (entier ≥ 1), à défaut nombre de broches / 2 (au moins 1) ; les autres contacts comptent 1. `Used(k)` = somme des pôles. Utilisés > capacité pour un genre → `ContactOverCapacity` (sujet : bobine, détail `NO 3/2`, `P 6/3`). `Free` = max(0, capacité − utilisés), nul sans capacité.
- `ForSymbol(contact)` donne l'entrée de sa bobine (emplacement de la bobine) ; `ForSymbol(2e bobine)` d'un équipement à bobines multiples → l'entrée de l'équipement ; contact orphelin → nul. `ForTag(null)`, `ForLabel(null)` → nul.
- Renvois de potentiel : symboles `OffPageOut` = sources, `OffPageIn` = destinations, regroupés par label (`label`, `Trim`, ordinal, non vide). `Potential` = potentiel de la première broche du premier renvoi qui en a un. `OppositeEnds(sortie)` = destinations, `OppositeEnds(entrée)` = sources.
- Tri : `Coils` par (repère ordinal, emplacement de bobine, Id) ; `OffPages` par label ordinal ; extrémités par (emplacement, Y, X, Id).
- **Recalcul complet** à chaque appel (pas d'incrémental) : O(n log n), mesuré bien sous la cible (ADR-0005).

Texte (`CrossRefText`) : emplacement `/{folio}.{colonne}` (ex. `/3.5`) ; contact `13-14 /3.5` (broches jointes par `-`, puis espace, puis emplacement ; sans broche : emplacement seul) ; extrémités de renvoi : couples (folio, colonne) distincts triés, joints par une espace (`/4.2 /5.1`).

## Invariants
1. Après application d'un `TagPlan` complet : les repères des équipements repérables non verrouillés sont distincts entre eux et des repères verrouillés.
2. Aucun changement ne touche un équipement verrouillé ; aucun changement ne touche un fil verrouillé.
3. Plans et renvois identiques pour toute permutation de l'entrée.
4. **Idempotence** : replanifier sur l'état obtenu après application → plan vide (repères et numéros de fils, les deux modes).
5. Après application d'un `WireNumberPlan`, hors groupes en conflit : tous les fils d'un potentiel portent le même numéro ; numéros distincts entre potentiels sauf doublons verrouillés préexistants.
6. Chaque contact non orphelin apparaît dans exactement une `CoilEntry`.

## Cas limites
Projet vide ; symbole sur folio absent (`MissingFolio`) ; deux folios de même numéro (`DuplicateFolioNumber`) ; point dans la marge du cadre (case la plus proche) ; plus de 26 rangées (AA) ; position NaN/∞ (case 1) ; folio Columns = 0 ; composant sans symbole ; deux composants de même repère + symbole libre du même repère (rattaché au plus petit Id, `DuplicateTag`) ; équipement verrouillé à repère vide (reste vide) ; verrou sur un seul contact ; repère verrouillé égal au candidat suivant (sauté) ; gabarit sans `{N}` ; gabarit invalide (`{X}`, `{N:0}`, accolade non fermée ; vide passé à `TagTemplate.Parse`), réglage `tag.template` blanc (= non défini) ; numéros verrouillés en conflit ; potentiel sans fil ; capacité « 3P+1NO » dépassée (2 contacts tripolaires → `P 6/3`), « abc » et « + » invalides ; renvoi sans correspondant (liste vide en face).

## Critères d'acceptation
- Cas dorés : K1 (bobine folio 3 colonne 5) avec contacts 13-14 et 21-22 sur les folios 3 et 7 → `13-14 /3.5`, contact → `/3.5` ; relais multi-folios ; IEC 81346 `=A1+L2-K1` (aspects hérités du folio, surchargés par l'entité) ; ANSI `1CR`, `2CR`, `1M` ; PerFolio K301/K401 ; FolioColumn K305/K305.2 ; numérotation des fils par schéma.
- FsCheck (graine `DoNotSize<int>`) : unicité, verrous respectés, permutation, idempotence (repères et fils).
- Performance : 5 000 symboles (2 000 équipements) : `TagEngine.Plan` et `CrossReferenceEngine.Build` < 300 ms chacun en Debug ; `WireNumbering.Plan` sur 5 000 fils < 300 ms et sur un potentiel de 20 000 fils < 300 ms ; `TagEngine.Plan` avec 5 000 repères verrouillés + 5 000 nouveaux (séquentiel et folioColumn) < 300 ms. Mesuré : 42-49 ms, 40-47 ms, 75-77 ms.
- `dotnet build LammeCAD.slnx -warnaserror` vert ; relecture par un `reviewer`.
