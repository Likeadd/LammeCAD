# Spécification phase 5 — borniers, câbles, automates **[CRITIQUE]** (F-06, F-07)

Décision d'architecture : ADR-0006. Code : `src/LammeCAD.Domain/Entities/ElectricalEntities.cs`, `src/LammeCAD.Domain/Terminals/`, `src/LammeCAD.Domain/Cables/`, `src/LammeCAD.Domain/Plc/` · Tests : `tests/LammeCAD.Domain.Tests/{Terminals,Cables,Plc}/`, `tests/LammeCAD.Application.Tests/ElectricalIntegrityTests.cs`.

Tout est **Domain pur**, sans état, sans écriture. Entrée commune : `entities` = tout le document ; identifiant en double → `ArgumentException`. `potentials` doit être calculé sur le même instantané (`PotentialEngine.Compute`).

## Modèle (persisté)

```csharp
namespace LammeCAD.Domain.Entities;
sealed record SymbolLink(EntityId Symbol, string Pin = "");          // Pin vide = toutes les broches
enum TerminalStripKind { TerminalBlock, Connector }
enum TerminalKind { Feedthrough, Protective, Neutral, Fuse, Disconnect, Diode, Sensor, Other }
sealed record TerminalStrip : Entity { string Tag = ""; TerminalStripKind Kind; string Location = ""; string Description = "";
    string FirstNumber = "1"; ValueMap Attributes; }
sealed record TerminalLevel { string Name = ""; string Bridge = ""; SymbolLink? Symbol; }
sealed record Terminal : Entity { required EntityId StripId; string Number = ""; bool NumberLocked; int Order;
    TerminalKind Kind; ValueList<TerminalLevel> Levels = [new()]; bool Reserved; string? ArticleRef; ValueMap Attributes; }
sealed record Cable : Entity { string Tag = ""; string Reference = ""; string Type = ""; int CoreCount = 1;
    double CrossSection = 1.5 /* mm² */; bool HasProtectiveCore; double Length /* m */; EntityId? From; EntityId? To; ValueMap Attributes; }
sealed record CableCore : Entity { required EntityId CableId; int Index = 1; string Color = ""; string Marking = "";
    double CrossSection /* 0 = celle du câble */; EntityId? Wire; SymbolLink? From; SymbolLink? To; }
enum IoType { DI, DO, AI, AO }
sealed record IoBlock(IoType Type, int Count);
sealed record PlcAddressFormat(string DigitalInput = "%IX{B}.{b}", string DigitalOutput = "%QX{B}.{b}",
    string AnalogInput = "%IW{B}", string AnalogOutput = "%QW{B}", int BitsPerByte = 8, int AnalogBytes = 2) {
    static PlcAddressFormat Iec61131, Simple /* I0.0 Q0.0 IW0 QW0 */, German /* E0.0 A0.0 EW0 AW0 */;
    string Pattern(IoType t); string? Error(); }
sealed record PlcDevice : Entity { string Tag = ""; string Family = ""; string Manufacturer = "";
    PlcAddressFormat Addressing = Iec61131; int InputStart; int OutputStart; ValueMap Attributes; }
sealed record IoModule : Entity { required EntityId PlcId; int Rack; int Slot; string Tag = ""; string TemplateKey = "";
    string Designation = ""; ValueList<IoBlock> Blocks; int? InputStart; int? OutputStart; }
sealed record IoPoint : Entity { required EntityId ModuleId; IoType Type; int Channel; string Address = "";
    bool AddressLocked; string Signal = ""; string Comment = ""; SymbolLink? Symbol; }
```

### Intégrité vérifiée par `ProjectDocument` (ajout, mise à jour, chargement)
| Entité | Règle |
|---|---|
| `Terminal` | `StripId` désigne un `TerminalStrip` ; 1 ≤ `Levels.Count` ≤ 16 ; aucun niveau nul ; `Name`, `Bridge`, `Number` non nuls ; `SymbolLink.Pin` non nul ; `Kind` défini |
| `TerminalStrip` | `Tag`, `Location`, `Description`, `FirstNumber` non nuls ; `Kind` défini |
| `Cable` | 1 ≤ `CoreCount` ≤ 1 000 ; `CrossSection`, `Length` finis ≥ 0 ; textes non nuls |
| `CableCore` | `CableId` désigne un `Cable` ; `Index` ≥ 1 ; `CrossSection` fini ≥ 0 ; textes non nuls |
| `PlcDevice` | `Addressing` non nul et `Addressing.Error()` nul ; `InputStart`, `OutputStart` ∈ [0, 1 000 000] |
| `IoModule` | `PlcId` désigne un `PlcDevice` ; `Rack`, `Slot` ≥ 0 ; blocs : type défini, 1 ≤ `Count` ≤ 4 096, ≤ 64 blocs ; débuts ∈ [0, 1 000 000] |
| `IoPoint` | `ModuleId` désigne un `IoModule` ; `Channel` ≥ 0 ; `Type` défini ; textes non nuls |

`Remove(parent)` refusé si un enfant existe (bornier → bornes, câble → âmes, automate → cartes, carte → voies) ; `RemoveCascade(parent)` supprime les enfants (récursif). Les liens d'association (symboles, fils, extrémités, `Cable.From/To`) ne sont **pas** vérifiés par le document : ils sont contrôlés par les moteurs.

## Liens vers le dessin
`SymbolLink` → **groupe de broches** : symbole absent → `MissingSymbol` ; clé inconnue du catalogue → `MissingSymbol` ; `Pin` vide → toutes les broches (ordre de définition, doublons ignorés) ; broche inconnue → `MissingSymbol` ; broche d'un `InternalLink` → broches de ce lien (ordre de définition) ; sinon la broche seule. Rôle attendu : `Terminal` ou `Connector` (bornes), `PlcInput`/`PlcOutput`/`PlcModule` (voies) ; sinon `WrongSymbolRole`. Deux objets désignant une même broche → `SymbolLinkedTwice` sur le second (bornes : ordre (Id du bornier, ordre des bornes, niveau) ; voies : Id de la voie) ; le second n'est pas rattaché. Bornes : côté A = première broche du groupe, côté B = les autres.

## Numérotation des bornes (`TerminalNumbering`)

```csharp
namespace LammeCAD.Domain.Terminals;
enum TerminalIssueKind { MissingStrip, DuplicateStripTag, DuplicateNumber, Unnumbered, InvalidBridge, MissingSymbol,
    WrongSymbolRole, SymbolLinkedTwice, ReservedTerminalWired, BridgeJoinsPotentials, DuplicateLevelName, CoreEndOpen }
sealed record TerminalIssue(TerminalIssueKind Kind, EntityId Subject, string Detail);
sealed record TerminalNumberChange(EntityId Terminal, string OldNumber, string NewNumber);
sealed record TerminalNumberPlan(ValueList<TerminalNumberChange> Changes, ValueList<TerminalIssue> Issues) {
    bool IsEmpty; static Terminal Apply(Terminal t, TerminalNumberChange c); IEnumerable<Entity> ApplyTo(IEnumerable<Entity>); }
static class TerminalNumbering {
    TerminalNumberPlan Plan(IEnumerable<Entity> entities, bool renumberExisting = true);
    IReadOnlyList<TerminalIssue> Check(IEnumerable<Entity> entities);
    IReadOnlyList<Terminal> Ordered(IEnumerable<Entity> entities, EntityId stripId);
    string Increment(string name, int by);
    string LevelName(Terminal t, int level);                       // level 1-based
    string Designation(TerminalStrip? strip, Terminal t, int level = 1); }
```
- **Ordre** (par bornier) : `Order` croissant, puis emplacement du premier niveau dessiné (`FolioGrid.Locate` du symbole, puis Y, X, Id du symbole ; symbole absent = non dessiné), bornes non dessinées après, puis `Id`.
- **Increment(name, by)** : nom blanc → « 1 » ; suffixe de chiffres → valeur + by, largeur conservée (`09`+1 = `10`, `007`+1 = `008`) ; sinon suffixe de lettres ASCII → base 26 bijective, casse du dernier caractère (`A`+1 = `B`, `Z`+1 = `AA`, `PE`+1 = `PF`) ; sinon `name` + (by + 1) (`X-`+1 = `X-2`). `Increment(n, 0)` = n (Trim) ; la suite k ↦ `Increment(n, k)` est injective. by < 0 → `ArgumentOutOfRangeException`.
- **Niveaux** : nom du niveau 1 = `Name` s'il est non blanc, sinon « 1 » ; niveau k > 1 = `Name` sinon `Increment(nom du niveau k−1, 1)`. Désignation : `Tag:Number` (bornier sans repère : « ? »), suivi de `.niveau` si la borne a ≥ 2 niveaux ; numéro blanc : « ? ».
- **Plan** : numéros pris = numéros verrouillés (`NumberLocked` et `Number.Trim()` non vide). Mode `renumberExisting = false` : dans l'ordre, une borne non verrouillée de numéro non blanc libre le garde (Trim). Les autres bornes, dans l'ordre, reçoivent le premier candidat libre `Increment(FirstNumber, n)`, n = 0, 1, 2… (`FirstNumber` blanc → « 1 »). Les bornes **réservées sont numérotées** comme les autres. Changement si `Number` ≠ numéro final. `Changes` triés par Id ; `Issues` = `Check` de l'état **après** application.
- **Check** : `MissingStrip` (bornier absent ; borne ignorée) · `DuplicateStripTag` (≥ 2 borniers de même repère non blanc, sujet chaque bornier) · `DuplicateNumber` (même numéro non blanc dans un bornier, sujet chaque borne, détail = désignation) · `Unnumbered` · `InvalidBridge` pour un pont (label `Bridge.Trim()` non vide, par bornier) : une seule borne ; niveaux différents ; mélange `Protective` / autre ; deux ponts d'un même niveau dont les plages de positions (dans l'ordre) se chevauchent (sujet : plus petite borne de chaque pont). Un pont qui saute une borne non pontée est admis (peigne entaillé). `DuplicateLevelName` : deux niveaux d'une borne de même nom (désignations confondues ; sujet la borne, détail = désignation du premier niveau).
- Anomalies triées (Kind, Subject, Detail ordinal).

## Listes de raccordement (`ConnectionLists`)

```csharp
sealed record ConnectionRow(EntityId Item, int Level, string Side, string From, string To, string WireNumber,
    string Potential, string Cable, string Core, string Color, double Section);
sealed record ConnectionList(EntityId Owner, string Title, ValueList<ConnectionRow> Rows);
sealed class ConnectionReport { IReadOnlyList<ConnectionList> Strips, Cables, Components; IReadOnlyList<TerminalIssue> Issues;
    ConnectionList? ForStrip(EntityId); ConnectionList? ForCable(EntityId); }
static class ConnectionLists { ConnectionReport Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials,
    PotentialOptions? options = null); }      // options du moteur qui a produit potentials
```
- Désignation d'une broche : représentation d'un niveau de borne → désignation de la borne ; sinon repère de l'équipement (`DeviceModel`) ou du symbole, puis « : » et libellé de broche (sinon Id) ; sans repère : « ? ».
- **Potentiels coupés** : recalcul des potentiels avec les liaisons internes retirées pour les symboles représentant un niveau de borne. Ils délimitent **qui** peut être relié ; le **graphe des fils** dit **par où** (révision après revue P5, B1 : l'ancienne règle « cibles = toutes les broches du potentiel coupé » était fausse dès trois broches).
- **Graphe des fils** (dans chaque potentiel coupé, même tolérance que le moteur) : arête fil–broche (extrémité du fil sur la broche), fil–fil (extrémité d'un fil sur un autre fil, sauf au point d'une broche où les deux fils s'arrêtent : ils se rejoignent alors *par* la broche), broche–broche (broches coïncidentes de symboles différents). **Cibles d'une broche** = broches atteintes par un parcours en largeur depuis elle, arrêté à chaque broche (renvois `OffPageIn`/`OffPageOut` traversés, vers les renvois de même label du même potentiel) ; voisins triés (NodeRef) ; cibles triées (désignation, NodeRef). **Chemin** d'une cible = fils de l'arbre de parcours entre la broche et la cible.
- **Bornier** (ordre `Ordered`, puis niveaux) : une ligne par (côté, cible) ; un niveau sans aucune cible → une ligne `Side` « », `To` « ». `WireNumber` = numéro du potentiel normal de la broche, sinon premier numéro non blanc des fils du chemin. `Potential` = noms du potentiel normal joints par « / ». Âme : première (repère de câble, Id, indice, Id) parmi les âmes du **premier fil du chemin, depuis la broche, qui en porte** (le conducteur qui arrive sur la broche) et celles dont une extrémité explicite (groupe de broches résolu) contient la broche et l'autre (si définie) la cible.
- **Câble** (ordre repère, Id ; âmes par indice, Id) : une ligne par âme ; `From`/`To` = extrémités explicites (résolues par groupe de broches : une borne désignée avec `Pin` vide donne sa désignation), sinon extrémités **du fil affecté** : pour chaque bout du fil, broches atteintes depuis ce bout sans repasser par le fil (désignations distinctes triées, jointes « , » si le bout se ramifie) ; les deux bouts triés (non vides d'abord, puis ordinal) ; une extrémité explicite unique prend l'autre bout. Bout sans broche → « » et `CoreEndOpen` (sujet l'âme).
- **Composant** : par équipement (`DeviceModel.Devices`), chaque broche de chaque membre, une ligne par cible (aucune ligne si sans cible).
- **Complexité** : O(entités + Σ cibles) ; une barrette en chaîne de n bornes donne 2(n − 1) lignes (et non n²). Un bus unique dérivé vers n broches reste n(n − 1) lignes (sémantique from-to) : le folio n'affiche alors que 4 cibles par côté puis « … (+k) ».
- Anomalies : `MissingSymbol`, `WrongSymbolRole`, `SymbolLinkedTwice`, `ReservedTerminalWired` (borne réservée avec ≥ 1 cible), `BridgeJoinsPotentials` (niveaux pontés **raccordés** — potentiel normal contenant autre chose que le symbole de la borne — dont les potentiels normaux diffèrent : le schéma ne montre pas le pont ; une borne pontée non câblée ne compte pas).

## Contrôle des câbles (`CableCheck`)

```csharp
namespace LammeCAD.Domain.Cables;
enum CableIssueKind { MissingCable, CoreUnassigned, CoreAssignedTwice, CoreIndexDuplicate, CoreIndexOutOfRange, MissingWire,
    SectionMismatch, CableWithoutEnds, InvalidColor, ProtectiveColorMisuse, ProtectiveCoreMissing, DuplicateCableTag, CoresMissing }
sealed record CableIssue(CableIssueKind Kind, EntityId Subject, string Detail);
static class CoreColors { string Source; IReadOnlyDictionary<string,string> Names; string? Normalize(string?); bool IsProtective(string?);
    IReadOnlyList<string> DefaultSequence(int cores, bool protective); }
static class CableCheck { IReadOnlyList<CableIssue> Run(IEnumerable<Entity> entities, PotentialResult potentials);
    string Designation(Cable c);                                   // « 4G2,5 », « 3x1,5 »
    double? WireSection(string? wireType);                         // « 1,5 mm² » → 1.5
    double EffectiveSection(Cable c, CableCore core); }
```
- `CoreUnassigned` : ni `Wire` ni `From`/`To`. `CoreAssignedTwice` : ≥ 2 âmes sur le même fil (sujet chaque âme). `MissingWire` : fil absent. `CoreIndexDuplicate`, `CoreIndexOutOfRange` (Index > CoreCount). `CableWithoutEnds` : `From` ou `To` nul ou ne désignant ni `TerminalStrip`, ni `Component`, ni `PlcDevice`. `DuplicateCableTag`. `CoresMissing` (information) : indices 1…`CoreCount` sans âme (sujet le câble, ≤ 20 indices listés).
- `SectionMismatch` : section d'âme explicite ≠ section du câble (câble à section unique) ; section du fil (`WireSection(WireType)`, motif nombre + `mm²`/`mm2`, virgule ou point, nombre entier : ni chiffre ni séparateur décimal juste avant, ni chiffre juste après — « 1.5555 mm² », « 12345mm² » ne donnent rien) ≠ section effective de l'âme (écart > 1e-9).
- Couleurs : `Normalize` = majuscules, séparateurs (` /-_+`) retirés, un ou deux codes IEC 60757 (`GNYE`, `WHBN`) ; blanc = pas de couleur (accepté) ; sinon `InvalidColor`. `ProtectiveColorMisuse` : âme vert-jaune dont le fil n'est pas sur un potentiel nommé `PE` (fil non affecté : pas de contrôle). `ProtectiveCoreMissing` : `HasProtectiveCore` sans âme vert-jaune, ou âme non vert-jaune sur un potentiel `PE`.
- Séquences par défaut (HD 308 S2) : G3 = GNYE BU BN ; G4 = GNYE BN BK GY ; G5 = GNYE BU BN BK GY ; X2 = BU BN ; X3 = BN BK GY ; X4 = BU BN BK GY ; X5 = BU BN BK GY BK ; au-delà : BK (âmes numérotées), GNYE en tête si protection.

## Folio de bornier (`TerminalStripFolioGenerator`) et folios générés

```csharp
sealed record GeneratedFolioPlan(ValueList<Entity> Added, ValueList<Entity> Updated, ValueList<EntityId> Removed) {
    bool IsEmpty; IEnumerable<Entity> ApplyTo(IEnumerable<Entity> entities); }
sealed record GeneratedFolioOptions(double Width = 420, double Height = 297, double RowHeight = 6) { int RowsPerPage; }
// Width, Height ≥ 100 et RowHeight ≥ 2, finis ; sinon ArgumentException. RowsPerPage borné à [1, int.MaxValue], pagination sans débordement
static class TerminalStripFolioGenerator { string LayerOf(EntityId strip);              // « gen.terminal.<N> »
    GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId stripId, ConnectionReport connections, GeneratedFolioOptions? o = null); }
```
- Contenu : en-tête (repère, localisation, description), ligne de titres, puis une ligne par niveau de borne (ordre `Ordered`) : rectangle de borne + numéro (+ niveau), cible(s) côté A et côté B, numéros de fil, câble/âme/couleur, mention « réserve », pont = point plein + trait vertical vers le membre suivant du même pont sur la même page. Pagination : ⌊(Height − 15 − 45) / RowHeight⌋ lignes par page (≥ 1) ; bornier sans borne → aucune page (les folios générés existants sont retirés).
- Identifiants dérivés `GUID v8 = SHA-256(propriétaire, clé)` ; clés `folio/<page>`, `p<page>/<case>/<partie>`. Folio : `Kind = Terminal`, nom `<repère> <page>/<pages>`, numéro conservé s'il existe, sinon plus grand numéro de folio du projet + rang (page 1 nouvelle = max + 1…).
- **Folio généré** = folio dont l'Id est `DerivedId(propriétaire, folio/k)`, k = 1 … nombre de folios du projet (marque explicite ; le calque seul ne suffit pas). Un folio utilisateur n'est **jamais** retiré ni modifié, même s'il porte des entités du calque (elles sont ignorées).
- Folio généré existant : seuls `Name`, `Kind`, `Width`, `Height` sont réécrits, et `Title` s'il est blanc ou de forme générée (« Bornier … — page … », « Automate … — E/S … ») ; `Number`, `Revision`, `Columns`, `Rows`, `GridSpacing` et un titre saisi sont conservés.
- Diff : `Added` (folios d'abord), `Updated` (≠ structurel), `Removed` (contenu d'abord) = entités du calque **posées sur un folio généré** absentes de l'état voulu, puis folios générés inutiles **ne contenant que** des entités du calque. Ordre d'application : `Removed`, `Added`, `Updated`. Limite : une page générée isolée de rang k > nombre de folios (pages précédentes supprimées à la main) n'est plus reconnue, donc conservée.
- **Idempotence** : appliquer le plan puis replanifier sur le résultat → plan vide.

## Automates (`PlcAddressing`, `PlcIoFolioGenerator`, `IoTable`, modèles)

```csharp
namespace LammeCAD.Domain.Plc;
enum PlcIssueKind { MissingPlc, MissingModule, DuplicatePlcTag, InvalidAddressFormat, DuplicateChannel, ChannelOutOfRange,
    ModuleOverlap, DuplicateAddress, Unaddressed, Unassigned, MissingSymbol, WrongSymbolRole, TypeMismatch, SymbolLinkedTwice, UnlinkedPlcSymbol }
sealed record PlcIssue(PlcIssueKind Kind, EntityId Subject, string Detail);
sealed record IoAddressChange(EntityId Point, string OldAddress, string NewAddress);
sealed record IoAddressPlan(ValueList<IoAddressChange> Changes, ValueList<PlcIssue> Issues) { bool IsEmpty; ApplyTo; static IoPoint Apply(IoPoint, IoAddressChange); }
static class PlcAddressing {
    IoAddressPlan Plan(IEnumerable<Entity> entities, ISymbolCatalog? catalog = null);
    IReadOnlyList<PlcIssue> Check(IEnumerable<Entity> entities, ISymbolCatalog? catalog = null);
    const int MaxChannel = 262_143;
    string Format(PlcAddressFormat f, IoType t, int byteAddress, int bit); }  // format invalide, octet < 0, bit ∉ [0, bpb) : ArgumentException
sealed record IoRow(EntityId Point, EntityId Plc, EntityId Module, string PlcTag, string ModuleTag, IoType Type, int Channel,
    string Address, string Signal, string Comment, string Device, string Location, string DeviceLocation) { ValueList<string> Cells(); }
sealed class IoTable { static ValueList<string> Columns; IReadOnlyList<IoRow> Rows;
    static IoTable Build(IEnumerable<Entity> entities, ISymbolCatalog catalog, PotentialResult potentials); }
static class PlcIoFolioGenerator { string LayerOf(EntityId plc);                         // « gen.plc.<N> »
    GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId plcId, IoTable table, GeneratedFolioOptions? o = null); }
sealed record PlcModuleTemplate { string Key; string Name = ""; string Description = ""; ValueList<IoBlock> Blocks;
    (IoModule Module, IReadOnlyList<IoPoint> Points) Instantiate(EntityId plcId, int rack, int slot, Func<EntityId>? newId = null); }
sealed record PlcTemplateFile { string Format = "lammecad-plc/1"; string Family; string Manufacturer; PlcAddressFormat? Addressing;
    ValueList<PlcModuleTemplate> Modules; PlcModuleTemplate? Find(string key); PlcDevice CreateDevice(EntityId id, string tag); }
static class PlcTemplateJson { PlcTemplateFile Parse(string json); string Write(PlcTemplateFile f); }
```

### Adressage
Par automate (Id), cartes triées (`Rack`, `Slot`, `Id`). Capacité d'une carte par type = somme des blocs de ce type ; carte sans bloc → (plus grand canal + 1) des voies de ce type. Zone d'entrée (DI puis AI) et zone de sortie (DO puis AO) : taille = ⌈nTOR / BitsPerByte⌉ + nANA × AnalogBytes octets. Début = `InputStart`/`OutputStart` de la carte s'il est défini, sinon curseur (initialisé au début de l'automate) ; curseur = max(curseur, début + taille).
Adresse d'une voie TOR de canal c : octet = début + ⌊c / bpb⌋, bit = c mod bpb ; analogique : octet = début + ⌈nTOR / bpb⌉ + c × AnalogBytes, bit 0. `{N}` = octet × bpb + bit (TOR), octet / AnalogBytes (ANA, division entière). Voie verrouillée à adresse non blanche : inchangée. Canal hors capacité ou > `PlcAddressing.MaxChannel` (262 143 ; exclu du calcul de capacité d'une carte sans bloc, pour ne pas décaler les cartes suivantes), format invalide, automate ou carte absents : adresse « » (`ChannelOutOfRange`, `InvalidAddressFormat`, `MissingModule`, `MissingPlc`).
Anomalies (état **après** plan) : `DuplicateAddress` (même adresse non blanche, Trim, ordinal, dans un automate ; sujet chaque voie) ; `Unaddressed` (adresse blanche) ; `DuplicateChannel` (même carte, type, canal) ; `ModuleOverlap` (plages d'une zone qui se recouvrent, sujet : la seconde carte) ; `DuplicatePlcTag`. Avec catalogue : `Unassigned` (voie sans symbole), `MissingSymbol`, `WrongSymbolRole`, `TypeMismatch` (DI/AI sur `PlcOutput`, DO/AO sur `PlcInput`), `SymbolLinkedTwice`, `UnlinkedPlcSymbol` (symbole `PlcInput`/`PlcOutput` désigné par aucune voie).
Limite : une adresse verrouillée qui **chevauche** en mémoire une adresse calculée sans lui être égale en texte (`%IW0` contre `%IX0.1`) n'est pas détectée.

### Table d'E/S
Lignes triées (repère d'automate, Id automate, Rack, Slot, Id carte, Type, Canal, Id voie). `Device` = repères distincts triés (joints « , ») des équipements (`DeviceModel`, hors symboles désignés par une voie) dont une broche partage le potentiel **normal** d'une broche du groupe de la voie (les bornes traversées sont transparentes) ; `DeviceLocation` = `CrossRefText.Location` du premier symbole trouvé ; `Location` = emplacement du symbole de la voie (« » si non dessinée). Colonnes : Automate, Carte, Adresse, Type, Canal, Signal, Commentaire, Appareil, Emplacement, Emplacement appareil.

### Folios d'E/S
Une ligne par voie (ordre de la table), une ligne de titre de carte à chaque changement de carte ; voie = rectangle (case de voie) avec adresse, puis type, signal, commentaire et renvoi « appareil emplacement ». Mêmes règles de diff, d'identifiants, de pagination et d'idempotence que les borniers ; `Folio.Kind = Plc`.

### Format de fichier `lammecad-plc/1`
```json
{
  "format": "lammecad-plc/1",
  "family": "Automate modulaire générique",
  "manufacturer": "Générique",
  "addressing": { "digitalInput": "%IX{B}.{b}", "digitalOutput": "%QX{B}.{b}", "analogInput": "%IW{B}",
                  "analogOutput": "%QW{B}", "bitsPerByte": 8, "analogBytes": 2 },
  "modules": [
    { "key": "gen.di16", "name": "16 entrées TOR 24 V CC", "blocks": [ { "type": "DI", "count": 16 } ] },
    { "key": "gen.mix", "name": "8 DI / 8 DO", "blocks": [ { "type": "DI", "count": 8 }, { "type": "DO", "count": 8 } ] }
  ]
}
```
camelCase, insensible à la casse, commentaires et virgules finales admis, propriétés inconnues ignorées. `addressing` absent → `Iec61131`. Règles (sinon `JsonException`) : texte ≤ 2 Mi caractères (`MaxInputLength`, vérifié avant lecture) ; `format` **présent** et exact ; `family`, `manufacturer` ≤ 200 caractères ; 1 à 4 096 cartes ; clé non blanche ≤ 128, unique (ordinal) ; 1 à 64 blocs ; `type` = **un** nom DI/DO/AI/AO en texte, casse indifférente (entier et liste « AI, DO » refusés) ; 1 ≤ `count` ≤ 4 096 et ≤ 4 096 voies au total par carte ; `addressing.Error()` nul. Gabarits : seules accolades admises `{B}`, `{b}`, `{N}` ; TOR : `{N}` ou (`{B}` et `{b}`) ; analogique : `{B}` ou `{N}` ; 1 à 64 caractères, sans espace en tête/fin ni caractère de contrôle ; deux champs consécutifs séparés par au moins un caractère non numérique (`{B}{b}`, `{B}1{b}` refusés) ; quatre gabarits distincts ; préfixes littéraux (texte avant le premier champ) distincts, et aucun n'est le début d'un autre suivi d'un chiffre (`I{N}` / `I1{N}` refusés) ; 1 ≤ `bitsPerByte` ≤ 64 ; 1 ≤ `analogBytes` ≤ 64. **Aucune donnée de constructeur** : les familles et cartes livrées sont génériques.

## Invariants
1. Numérotation : après application d'un plan complet, numéros non blancs et distincts dans chaque bornier, sauf doublons verrouillés préexistants ; aucune borne verrouillée (numéro non blanc) modifiée.
2. Adressage : sans verrou ni début imposé, adresses distinctes dans un automate ; voies verrouillées intouchées.
3. Tous les plans, listes, contrôles et tables sont identiques pour toute permutation de l'entrée.
4. Idempotence : replanifier sur l'état obtenu → plan vide (numérotation, adressage, folios générés).
5. Sérialisation aller-retour sans perte de chaque nouvelle entité.

## Cas limites
Bornier vide ; borne sans dessin ; numéro verrouillé égal au prochain candidat (sauté) ; verrou sur numéro blanc ; `FirstNumber` « 09 », « A », « X9 », blanc ; borne à 3 niveaux nommés « A » puis vides (A, B, C) ; pont sur une seule borne, entre niveaux, PE/non-PE, chevauchant ; symbole supprimé (lien pendant) ; deux bornes sur le même symbole ; câble sans âme, âme sans fil, deux âmes sur un fil ; couleur « gn/ye », « vert » (invalide) ; carte sans bloc ; canal hors capacité ; deux cartes au même début imposé ; adresse verrouillée en collision ; format invalide ; fichier de modèle hostile (type entier, compte 0, clé en double, format inconnu, JSON tronqué).

## Critères d'acceptation
- Cas dorés multi-appareils : « étoile » X1:1 → Q1:1 (âme W1.1) et Q2:1 (âme W2.2) — chaque cible porte l'âme de son fil, W2 va de X1:1 à Q2:1 ; barrette en chaîne (voisins seulement) ; âme à extrémité `Pin` vide ; bout de fil ouvert (`CoreEndOpen`) ; folio mixte (folio utilisateur portant une entité du calque, révision et titre conservés).
- Cas dorés : bornier X1 de 12 bornes (ponts 1-2-3 et 7-8, borne 5 à deux niveaux, 12 réservée) → numéros 1…12, désignations `X1:5.1`/`X1:5.2`, listes de raccordement côté A/B ; câble W1 4G2,5 (4 âmes GNYE BN BK GY, X1 → X2) ; carte 16 DI de `%IX0.0` à `%IX1.7` avec 4 entrées affectées (12 `Unassigned`) et table d'E/S.
- FsCheck : déterminisme, invariance par permutation, idempotence, unicité des numéros et adresses ; scénario avec fils entre bornes voisines (potentiels > 2 broches) et âmes aléatoires : l'âme d'une ligne de bornier court entre ses deux extrémités (cohérence bornier / câble).
- Performance (médiane de 5, Debug) : 1 000 bornes (numérotation, listes, folios) et 2 000 E/S (adressage, table, folios) < 300 ms chacun. Mesuré : numérotation 8 ms, listes 72 ms, folio 3 ms ; adressage 11 ms, table 4 ms, folios d'E/S 24 ms. **Barrette partagée** (1 000 bornes d'un même bornier sur un même potentiel, en chaîne) : listes et folio < 300 ms (avant correction : 111 s, O(n³) ; mesure dans `MultiDeviceConnectionTests`).
- Aller-retour JSON des 7 entités ; règles d'intégrité du document testées (`ElectricalIntegrityTests`).

## Reports (hors périmètre de cette tâche)
- Intégration : commandes Application appliquant chaque plan dans **une** transaction (ordre `Removed`, `Added`, `Updated` pour les folios générés), panneaux UI (borniers, câbles, E/S, anomalies), export tableur/CSV de `IoTable` et des `ConnectionList` (builder Infrastructure), lecture des modèles `lammecad-plc/1` depuis un dossier de bibliothèque.
- Folios générés avec de vrais symboles de voie : quand la bibliothèque aura des symboles `PlcInput`/`PlcOutput`.
- Chevauchement mémoire entre adresse verrouillée et adresse calculée de textes différents (voir § Adressage, limite).
