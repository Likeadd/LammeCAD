# Spec P13 — Bornes, connecteurs, câbles multiconducteurs, automates (BLOC 3)

Statut : spec architecte, 2026-11-21. Références : `docs/PARITY.md` (sections Fils/Câbles, Borniers/Connecteurs, Automates : lignes « à faire »/« partiel »), ADR-0003 (undo par `ChangeSet`), ADR-0004 (potentiels), ADR-0006 (bornes, câbles, automates : **socle réutilisé**), ADR-0016 (presse-papiers : objets logiques non copiés), spec 13 (invariants I1-I6, conventions de commandes).
Décisions transverses à consigner en **ADR-0017 « Cavaliers, connecteurs appariés, affectation de câble et plan d'adresses »** (rédigé par Opus en tête de L3-a, avant tout code ; il amende ADR-0006 sans le contredire).

## 0. Existant réutilisé (ne pas recréer)

| Domaine | Existant (vérifié) | Ce que P13 ajoute |
|---|---|---|
| Entités | `TerminalStrip` (`Kind` = `TerminalBlock`/`Connector`), `Terminal` (`Number`, `NumberLocked`, `Order`, `Kind`, `Levels`, `Reserved`), `TerminalLevel` (`Name`, `Bridge`, `Symbol`), `SymbolLink`, `Cable`, `CableCore` (`Wire`, `From`, `To`, `Color`), `PlcDevice`, `IoModule`, `IoPoint` (`Domain/Entities/ElectricalEntities.cs`) | `TerminalLevel.Jumper`, `TerminalStrip.Gender`, `TerminalStrip.MateId` (L3-a seulement) |
| Moteurs purs | `TerminalNumbering.Plan/Check/Increment`, `ConnectionLists.Build` (`ConnectionReport.Strips/Cables/Components`, `ConnectionRow.Source/Target`), `CableCheck.Run`, `CoreColors` (IEC 60757 / HD 308 S2, À VALIDER), `PlcAddressing.Plan/Check/Format`, `IoTable.Build`, générateurs de folios | plans de réordonnancement, ponts/cavaliers, appariement, affectation, carte d'adresses |
| Services | `TerminalService` (création, `AddTerminals`, `SetBridge`, `Link`, `LinkSymbols`, `BuildReport`, `GenerateFolios`), `CableService` (`Create`, `AssignWires`, `SetWire`, `SetCoreEnds`, `UpdateProperties`, `Check`), `PlcService` (`CreatePlc`, `AddModule`, `RemoveModule`, `PlanAddresses`, `AssignSymbols`, `BuildTable`), `ElectricalSnapshot.Take` | méthodes listées par lot |
| Commandes | `terminal.strip.new/delete`, `terminal.add`, `terminal.number.auto`, `terminal.bridge` (dialogue à label explicite, conservé), `terminal.assign-symbols`, `terminal.strip.generate`, `report.connections`, `cable.new/delete/assign-cores/check/properties`, `plc.new/delete/io.wizard/address.auto/assign-symbols/io.generate`, `report.run` (`cables`, `terminals`, `io`), exports `report.connections.export`, `plc.io.export` | ids PARITY « à faire » de ces sections |
| Vérification | `BuiltInAdapters` : règles `terminal.*`, `cable.*`, `plc.*` dérivées des énumérations (`RuleId = module.kebab(kind)`, gravité par listes `ErrorKinds`/`InfoKinds`) | nouvelles valeurs d'énumération → règles automatiques |
| Export | `ExportSheet(Name, Columns, Rows)` + `TableExport.WriteCsv/WriteExcel` (Infrastructure) | aucun changement d'Infrastructure : chaque rapport expose `Columns`/`Rows` et l'UI construit l'`ExportSheet` |

## 1. Lots

| Lot | Objet | Modèle | Dépend de | Vérifiable ici |
|---|---|---|---|---|
| L3-a | Modèle (champs nouveaux), borniers : ponts, cavaliers, réordonnancement, numérotation par bornier, plan de bornes, cohérence fil↔borne **[CRITIQUE]** | Opus (plans, modèle) ; Sonnet (UI) | — | oui (Domain/Application/UI.Tests) |
| L3-b | Connecteurs : création, broches, appariement mâle/femelle, liste de connexions **[CRITIQUE]** (appariement) | Opus (appariement) ; Sonnet (reste) | L3-a (champs `Gender`/`MateId`) | oui |
| L3-c | Câbles multiconducteurs : affectation de fils à un câble existant, liste de conducteurs, liste des câbles **[CRITIQUE]** (affectation) | Sonnet sous spec ; revue Opus | — | oui |
| L3-d | Automates : cartes (ajout, déplacement, retrait), voies (affectation, édition, adresse verrouillée), rapport d'adresses, contrôle **[CRITIQUE]** (carte d'adresses, adresse manuelle) | Opus (adressage) ; Sonnet (UI) | — | oui |

**Parallélisme** : L3-a ∥ L3-c ∥ L3-d ; L3-b démarre après le commit de L3-a.

**Fichiers d'intégration** (partagés, jamais édités par deux agents en même temps) : `src/LammeCAD.Application/Localization/Strings.resx`, `Strings.en.resx`, `src/LammeCAD.UI/ViewModels/MainViewModel.cs` (une ligne `RegisterXxxCommands();` par lot), `src/LammeCAD.Domain/Verification/BuiltInAdapters.cs` (titres + gravités des nouvelles règles), `docs/PARITY.md`, `docs/PROGRESS.md`. Chaque lot les modifie **dans son dernier commit uniquement**, en bloc ajouté (pas de réécriture de l'existant), un lot à la fois dans l'ordre d'achèvement, après rebase sur le dernier commit. Tout autre fichier appartient à un seul lot (tables § 3-6).

Règles communes (identiques à la spec 13) : un lot = un commit (+ commit de revue pour les lots [CRITIQUE], `docs/reviews/review-p13-l3x.md`, `reviewer` qui n'a pas écrit le lot) ; `dotnet build LammeCAD.slnx -warnaserror` = 0 avertissement, tous les tests verts (hors `MainLayoutTests.U4` environnemental connu) ; images de référence existantes inchangées octet pour octet (aucun générateur de folio n'est modifié) ; titres `cmd.<id>` fr + en (test de parité P11) ; chaque ligne PARITY touchée passe à « fait »/« partiel » avec le nom du test ; écarts dans `docs/PROGRESS.md` (ligne P13). Pas de `TODO`, pas de `NotImplementedException`.

## 2. Invariants communs (testés dans chaque lot)

- **I1-I6** de la spec 13 § 2 s'appliquent tels quels (une opération = une transaction nommée, refus = aucun `ChangeSet` ; potentiels jamais écrits ; repères uniques ; couches ; contenu généré intouché ; raccourcis sans doublon — P13 n'ajoute **aucun raccourci par défaut**).
- **I7 Plans purs** : toute écriture passe par un plan Domain (`…Plan`) calculé sur un instantané, avec `Issues` décrivant l'état **après** application (ADR-0006 § 14). L'Application applique le plan en une transaction ; un plan dont le document a changé depuis son calcul (`Revision` différente) est refusé (`StalePlanException` existante).
- **I8 Composition et association** (ADR-0006 § 2) : les nouveaux liens (`MateId`, membres de cavalier) sont des **associations** : jamais d'exception de document pour une cible absente, anomalie signalée par le contrôle. Les compositions existantes ne changent pas.
- **I9 Données normatives** : aucune table nouvelle n'est présentée comme conforme. Toute convention (genre de connecteur, couleur de conducteur, rôle PE) porte `Source` + `// À VALIDER par un électricien/BE avant usage réel`. Aucun nom de produit, gabarit ni texte de logiciel tiers.
- **I10 Compatibilité fichiers** : les champs nouveaux sont des propriétés JSON optionnelles à valeur par défaut ; aucune migration SQLite (`user_version` inchangé) ; test de rechargement d'un fichier sans ces champs. Si l'empreinte canonique (`RevisionPayload.Hash`) d'un jeu de référence change, régénérer seulement les références concernées et le signaler (précédent : spec 13 § 11).
- **I11 Déterminisme** : rapports et plans indépendants de l'ordre d'insertion (test FsCheck par permutation des entités) ; tri ordinal, puis `Id`.
- **I12 Bornes d'entrée** : listes de sélection ≤ `TerminalService.MaxTerminalsPerCall` (1 000) ; textes ≤ 256 caractères (`CableService.MaxText`), sans caractère de contrôle ; refus avec message, jamais d'exception brute vers l'UI.

## 3. L3-a Borniers **[CRITIQUE]** (plans, modèle, cohérence)

### 3.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Entities/ElectricalEntities.cs` | `TerminalLevel.Jumper` (string, défaut ""), `enum ConnectorGender { None, Male, Female }`, `TerminalStrip.Gender` (défaut `None`), `TerminalStrip.MateId` (`EntityId?`) |
| `src/LammeCAD.Application/Documents/ProjectDocument.cs` | validation : `Jumper` ≤ 64 car. sans contrôle ; `Gender ≠ None` seulement si `Kind = Connector` ; `MateId ≠ Id` (auto-appariement refusé) ; `MateId` cible absente **tolérée** (I8) |
| `src/LammeCAD.Domain/Terminals/TerminalNumbering.cs` | nouvelles valeurs `TerminalIssueKind` (§ 3.4) ; `Plan(entities, renumberExisting, IReadOnlySet<EntityId>? strips = null)` ; contrôle des cavaliers |
| `src/LammeCAD.Domain/Terminals/TerminalEditPlans.cs` (nouveau) | `BridgePlan`, `JumperPlan`, `TerminalOrderPlan` |
| `src/LammeCAD.Domain/Terminals/TerminalStripReport.cs` (nouveau) | plan de bornes |
| `src/LammeCAD.Domain/Terminals/TerminalCoherence.cs` (nouveau) | cohérence fil↔borne |
| `src/LammeCAD.Application/Terminals/TerminalService.cs` | méthodes § 3.2 |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Terminals.cs` (nouveau) | `RegisterTerminalCommands()` |
| tests : `tests/LammeCAD.Domain.Tests/Terminals/TerminalEditPlanTests.cs`, `TerminalStripReportTests.cs`, `TerminalCoherenceTests.cs`, `ConnectorModelTests.cs` ; `tests/LammeCAD.Application.Tests/TerminalCommandsTests.cs` ; `tests/LammeCAD.UI.Tests/TerminalCommandsUiTests.cs` (nouveaux) | |

### 3.2 API
```csharp
// Domain/Terminals/TerminalEditPlans.cs — fonctions pures
public sealed record TerminalEdit(EntityId Terminal, Terminal Before, Terminal After);
public sealed record TerminalEditPlan(ValueList<TerminalEdit> Edits, ValueList<TerminalIssue> Issues, ValueList<string> Refusals)
{ public bool IsRefused => Refusals.Count > 0; }
public static class BridgePlan  { public static TerminalEditPlan Add(IReadOnlyList<Entity> all, IReadOnlyList<EntityId> terminals, int level, string? label = null);
                                  public static TerminalEditPlan Remove(IReadOnlyList<Entity> all, EntityId stripId, string label); }
public static class JumperPlan  { public static TerminalEditPlan Add(IReadOnlyList<Entity> all, IReadOnlyList<(EntityId Terminal, int Level)> members, string? label = null);
                                  public static TerminalEditPlan Remove(IReadOnlyList<Entity> all, EntityId stripId, string label); }
public static class TerminalOrderPlan { public static TerminalEditPlan Move(IReadOnlyList<Entity> all, EntityId stripId, IReadOnlyList<EntityId> moved, int targetIndex, bool dropBrokenBridges); }
// Domain/Terminals/TerminalStripReport.cs
public sealed record StripReportRow(EntityId Terminal, string Designation, int Level, string LevelName, TerminalKind Kind, bool Reserved,
    string Bridge, string Jumper, string SideA, string SideB, string WireA, string WireB, string CableA, string CableB, string Article);
public sealed class TerminalStripReport { public static readonly ValueList<string> Columns; public IReadOnlyList<StripReportRow> Rows { get; }
    public static TerminalStripReport Build(IReadOnlyList<Entity> all, EntityId stripId, ConnectionReport connections); }
// Domain/Terminals/TerminalCoherence.cs
public static class TerminalCoherence { public static IReadOnlyList<TerminalIssue> Run(IReadOnlyList<Entity> all, ISymbolCatalog catalog, PotentialResult potentials); }
// Application/Terminals/TerminalService.cs (ajouts)
TerminalEditPlan PlanBridge(...); TerminalEditPlan PlanJumper(...); TerminalEditPlan PlanMove(...);
int Apply(TerminalEditPlan plan, string name);   // refus si IsRefused ou plan périmé ; 0 = rien à faire, aucun ChangeSet
int AutoNumber(bool renumberExisting, IReadOnlySet<EntityId>? strips);
TerminalStripReport BuildStripReport(EntityId strip);  IReadOnlyList<TerminalIssue> CheckCoherence();
```

### 3.3 Règles
- **Pont** (`Bridge`, existant) : membres d'un **même** bornier, **même** niveau, ≥ 2 bornes ; l'étendue [min, max] (rang dans l'ordre ADR-0006 § 5) ne chevauche aucun autre pont du même niveau ; mélange `Protective`/non `Protective` refusé ; borne `Reserved` dans un pont → refus. Label absent = prochain label libre du bornier par `TerminalNumbering.Increment` depuis « P1 ». Le plan est refusé si `TerminalNumbering.Check` sur l'état après contient un `InvalidBridge` portant ce label. `terminal.bridge` (existant) reste le dialogue à label explicite ; il passe par `BridgePlan`.
- **Cavalier** (`Jumper`, nouveau) : liaison filaire documentée entre ≥ 2 couples (borne, niveau) du **même** bornier, niveaux et rangs quelconques, chevauchement autorisé. Interdits : un seul membre ; PE/non PE ; membre déjà dans un autre cavalier au même niveau (un niveau porte un seul label). Label par défaut « C1 », « C2 »… Comme le pont (ADR-0006), le cavalier **ne joint pas** les potentiels : s'il relie des niveaux de potentiels différents → `JumperJoinsPotentials` (le schéma ne le montre pas).
- **Réordonnancement** : `Move` place les bornes `moved` (ordre relatif conservé) au rang `targetIndex` de la liste ordonnée ; toutes les bornes du bornier reçoivent `Order = 10 × (rang + 1)` (seules les bornes dont `Order` change sont dans `Edits`). Conséquence (ADR-0017) : l'ordre est alors figé et ne suit plus le schéma. Un pont dont les membres cessent d'être sans chevauchement → refus listant les ponts, sauf `dropBrokenBridges` qui retire ces labels dans le même plan (listés). Numéros inchangés ; renumérotation = `terminal.number.auto` séparé.
- **Numérotation par bornier** : `Plan(…, strips)` ≡ plan complet restreint aux bornes de `strips` (propriété FsCheck) ; bornes verrouillées jamais modifiées (existant).
- **Plan de bornes** : une ligne par (borne, niveau) dans l'ordre ADR-0006 § 5 ; côtés A/B et fils/câbles tirés de `ConnectionReport.ForStrip` (jamais recalculés à part) ; cibles multiples jointes par « ; » dans l'ordre du rapport ; borne de réserve marquée ; désignation `X1:5[.2]`. En-tête : bornier, emplacement, nombre de bornes, réserves, ponts, cavaliers.
- **Cohérence fil↔borne** (`TerminalCoherence.Run`, à la demande, potentiels du même instantané) :
  T1 `UnmanagedTerminalSymbol` — symbole de rôle `Terminal` (hors `gen.*`) désigné par aucun niveau ;
  T2 `ProtectiveTerminalMismatch` — borne `Protective` dont un niveau lié est sur un potentiel sans le nom `PotentialEngine.EarthName`, ou potentiel PE traversant une borne non `Protective` (même prédicat PE que `CableCheck`, pas de nouvelle définition ; À VALIDER) ;
  T3 `SymbolTagMismatch` — `SymbolInstance.Tag` non vide d'un symbole lié ≠ repère du bornier (affichage périmé) ;
  T4 `JumperJoinsPotentials`, T5 `InvalidJumper` (aussi produits par `Check`) ;
  existants réutilisés : `ReservedTerminalWired`, `terminal.unwired`, `CoreEndOpen`. Rapport seul : aucune correction automatique.

### 3.4 Commandes (menu « Borniers/Connecteurs », module F-06)
| Id | Titre fr / en | Règle |
|---|---|---|
| `terminal.bridge.add` | Ajouter un pont / Add bridge | bornes sélectionnées dans l'explorateur ou liées aux symboles sélectionnés ; niveau demandé si > 1 ; 1 transaction « Ajouter un pont » |
| `terminal.bridge.remove` | Retirer le pont / Remove bridge | label choisi ; 1 transaction |
| `terminal.jumper.add` | Ajouter un cavalier / Add jumper | membres (borne, niveau) ; 1 transaction |
| `terminal.jumper.remove` | Retirer le cavalier / Remove jumper | idem |
| `terminal.reorder` | Réordonner les bornes / Reorder terminals | formulaire (monter, descendre, rang) ; aperçu des ponts rompus ; 1 transaction |
| `terminal.number.auto` (existant) | — | paramètre de portée ajouté : bornier sélectionné ou projet |
| `terminal.strip.report` | Plan de bornes / Terminal strip plan | grille + export CSV/Excel (`ExportSheet`) ; aucune transaction |
| `terminal.check` | Contrôler la cohérence des bornes / Check terminal consistency | panneau d'anomalies (origine Bornes) ; aucune transaction |

### 3.5 Critères d'acceptation L3-a
A1 pont sur X1:1-3 niveau 1 → 3 bornes modifiées, label « P1 », 1 étape d'undo, undo ≡ état initial. A2 pont chevauchant P1 → refus, aucun `ChangeSet`. A3 cavalier X1:1.1 ↔ X1:4.2 sur deux potentiels → appliqué, `JumperJoinsPotentials` dans `Issues`. A4 `Move` de X1:5 au rang 0 → ordre attendu, `Order` 10, 20, … ; rompant P1 → refus ; avec `dropBrokenBridges` → P1 retiré, listé. A5 `Plan(…, {X1})` ≡ plan complet filtré (FsCheck, 100 cas). A6 plan de bornes doré écrit à la main (bornier de 4 bornes dont 1 double niveau, 1 réserve, 1 pont, 1 câble). A7 T1-T3 : un cas positif et un négatif chacun. A8 fichier sans `Jumper`/`Gender`/`MateId` rechargé à l'identique (I10) ; `Gender = Male` sur un bornier `TerminalBlock` refusé par `ValidateWhole`. A9 permutation des entités → rapport et plans identiques (I11).

## 4. L3-b Connecteurs **[CRITIQUE]** (appariement)

### 4.1 Modèle (décision)
Un connecteur est un `TerminalStrip` de `Kind = Connector` (ADR-0006, aucune nouvelle entité) ; une **broche** est un `Terminal` du connecteur, nom de broche = `Terminal.Number` ; le raccordement d'une broche au schéma reste `TerminalLevel.Symbol` (niveau 1). `Gender` (`Male` = contacts mâles, `Female` = contacts femelles, `None` = non précisé) et `MateId` (connecteur apparié) sont posés en L3-a. Convention de genre : désignation publique « mâle/femelle » des contacts, sans référence à un connecteur du commerce (À VALIDER).

### 4.2 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Terminals/ConnectorMating.cs` (nouveau) | appariement, contrôle, liste de connexions |
| `src/LammeCAD.Application/Terminals/ConnectorService.cs` (nouveau) | création, broches, appariement |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Connectors.cs` (nouveau) | `RegisterConnectorCommands()` |
| tests : `tests/LammeCAD.Domain.Tests/Terminals/ConnectorMatingTests.cs`, `tests/LammeCAD.Application.Tests/ConnectorServiceTests.cs`, `tests/LammeCAD.UI.Tests/ConnectorCommandsUiTests.cs` (nouveaux) | |

### 4.3 API et règles
```csharp
public enum ConnectorIssueKind { MateMissing, MateNotConnector, MateAsymmetric, SameGender, PinWithoutCounterpart, PinCountMismatch, MatedPinPotentialMismatch, UnnamedPin, DuplicatePin }
public sealed record ConnectorIssue(ConnectorIssueKind Kind, EntityId Subject, string Detail);
public sealed record MatedPin(string Pin, EntityId? PinA, EntityId? PinB, string TargetA, string TargetB, string WireA, string WireB);
public sealed record MatedPair(EntityId ConnectorA, EntityId ConnectorB, ValueList<MatedPin> Pins);   // A = Male, ou Id le plus petit si genres None
public sealed class ConnectorConnectionList { public static readonly ValueList<string> Columns; public IReadOnlyList<MatedPair> Pairs { get; } public IReadOnlyList<ConnectorIssue> Issues { get; }
    public static ConnectorConnectionList Build(IReadOnlyList<Entity> all, ConnectionReport connections); }
public sealed record StripEdit(EntityId Strip, TerminalStrip Before, TerminalStrip After);
public sealed record StripEditPlan(ValueList<StripEdit> Edits, ValueList<ConnectorIssue> Issues, ValueList<string> Refusals) { public bool IsRefused => Refusals.Count > 0; }
public static class ConnectorMating {
    public static StripEditPlan Mate(IReadOnlyList<Entity> all, EntityId a, EntityId b);   // met à jour les DEUX connecteurs
    public static StripEditPlan Unmate(IReadOnlyList<Entity> all, EntityId a);
    public static IReadOnlyList<ConnectorIssue> Check(IReadOnlyList<Entity> all); }
// ConnectorService : TerminalStrip Create(string tag, ConnectorGender gender, int pins, string firstPin = "1");
//                    void SetGender(EntityId connector, ConnectorGender gender); int Apply(StripEditPlan plan, string name);
//                    void AssignPin(EntityId pin, SymbolLink? link) (délègue à TerminalService.Link, niveau 1); ConnectorConnectionList BuildConnections();
```
- **Symétrie** (invariant [CRITIQUE]) : après toute commande, `A.MateId = B ⇔ B.MateId = A`. `Mate` écrit les deux côtés dans **une** transaction ; si A ou B était apparié ailleurs, l'ancien partenaire est libéré dans la même transaction (listé). Refus : A = B, non connecteur, genres identiques non `None` (`Male`/`Male`).
- **Paires de broches** : par nom normalisé (`Trim`, ordinal) ; broche sans homologue → `PinWithoutCounterpart` ; nombres différents → `PinCountMismatch` (information) ; nom vide → `UnnamedPin` ; doublon → `DuplicatePin` (déjà `DuplicateNumber`, relayé).
- **Potentiels** : une paire appariée ne **joint pas** les potentiels (le schéma doit dessiner la continuité) ; `MatedPinPotentialMismatch` si les deux broches sont raccordées et que les numéros de fil côté A et côté B diffèrent (avertissement, À VALIDER).
- Liste de connexions : une ligne par broche de chaque paire (`Pin`, cible et fil côté A, cible et fil côté B) tirée de `ConnectionReport.ForStrip` ; connecteurs non appariés listés seuls à la fin. Contrôle relayé en vérification par un adaptateur `connector.*` (ajout dans le bloc d'intégration de `BuiltInAdapters.cs`).

### 4.4 Commandes (menu « Borniers/Connecteurs », F-06)
`connector.create` (Créer un connecteur / Create connector : repère unique parmi les borniers, genre, nombre de broches 1-1 000, première broche ; 1 transaction), `connector.pin.assign` (Affecter une broche de connecteur / Assign connector pin : broche ↔ symbole sélectionné, broche du symbole choisie ; 1 transaction), `connector.mate` (Apparier les connecteurs / Mate connectors), `connector.unmate` (Désapparier / Unmate), `connector.connections.report` (Liste de connexions des connecteurs / Connector connection list : grille + export).

### 4.5 Critères d'acceptation L3-b
B1 `Mate(X10 mâle, X11 femelle)` → 2 mises à jour, 1 étape d'undo, symétrie vraie ; undo ≡ état initial. B2 `Mate(X10, X12)` alors que X10↔X11 → X11 libéré dans la même transaction. B3 FsCheck : suite aléatoire de `Mate`/`Unmate`/suppression de connecteur → symétrie vraie ou `MateMissing` signalé (jamais d'exception). B4 mâle/mâle → refus sans `ChangeSet`. B5 liste dorée : X10 (1, 2, 3) ↔ X11 (1, 2, 4) → 2 paires, 2 `PinWithoutCounterpart`. B6 `MatedPinPotentialMismatch` positif et négatif. B7 suppression d'un connecteur apparié : l'autre garde `MateId` pendant → `MateMissing` (I8).

## 5. L3-c Câbles multiconducteurs **[CRITIQUE]** (affectation)

### 5.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Cables/CableAssignment.cs` (nouveau) | plan d'affectation de fils aux âmes d'un câble existant |
| `src/LammeCAD.Domain/Cables/ConductorList.cs` (nouveau) | liste de conducteurs par câble, liste des câbles |
| `src/LammeCAD.Domain/Cables/CableCheck.cs` | nouvelle valeur `CableIssueKind.CoreEndStripMismatch` |
| `src/LammeCAD.Application/Cables/CableService.cs` | `PlanAssign`, `Apply(CableAssignmentPlan)`, `Unassign`, `BuildConductorList`, `BuildCableList` ; `AssignWires` existant conservé (délègue au plan, comportement identique : test existant vert) |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Cables.cs` (nouveau) | `RegisterCableCommands()` |
| tests : `tests/LammeCAD.Domain.Tests/Cables/CableAssignmentTests.cs`, `ConductorListTests.cs` ; `tests/LammeCAD.Application.Tests/CableAssignmentServiceTests.cs` ; `tests/LammeCAD.UI.Tests/CableCommandsUiTests.cs` (nouveaux) | |

### 5.2 API et règles
```csharp
public enum CoreChoice { FreeInIndexOrder, Explicit }
public sealed record CoreAssignment(EntityId Core, EntityId? OldWire, EntityId? NewWire, string Color);
public sealed record CableAssignmentPlan(EntityId Cable, ValueList<CoreAssignment> Changes, ValueList<CableIssue> Issues, ValueList<string> Refusals);
public static class CableAssignment {
    public static CableAssignmentPlan Plan(IReadOnlyList<Entity> all, PotentialResult potentials, EntityId cable, IReadOnlyList<EntityId> wires,
        bool wholePotential, IReadOnlyDictionary<EntityId, EntityId>? explicitCores = null);   // explicitCores : fil → âme
    public static CableAssignmentPlan Unassign(IReadOnlyList<Entity> all, EntityId cable, IReadOnlyList<EntityId> cores); }
public sealed record ConductorRow(int Index, string Color, string Marking, double Section, string WireNumber, string Potential, string From, string To, bool Spare);
public sealed class ConductorList { public static readonly ValueList<string> Columns; public EntityId Cable { get; } public IReadOnlyList<ConductorRow> Rows { get; }
    public int Used { get; } public int Spare { get; } public static ConductorList Build(IReadOnlyList<Entity> all, EntityId cable, ConnectionReport connections); }
```
- **Câble existant uniquement** (création = `cable.new` inchangé). Fils regroupés **par potentiel** : un potentiel = une âme (plusieurs segments d'un même potentiel ne consomment pas plusieurs âmes ; `CableCore.Wire` = premier fil du potentiel par (folio, Id), les autres sont listés). `wholePotential` : ajoute tous les fils des potentiels désignés (sinon seuls les fils sélectionnés définissent les potentiels, même résultat d'âme).
- **Choix des âmes** (`FreeInIndexOrder`) : âme libre = `Wire = null` (ou fil absent du document) ; potentiel PE (nom `PotentialEngine.EarthName`) → âme vert-jaune libre (`CoreColors.IsProtective`) ; autres potentiels → âmes libres non vert-jaune par indice croissant, potentiels pris dans l'ordre (folio, colonne, rangée, Id du premier fil). Jamais d'âme vert-jaune pour un potentiel non PE ; PE sans âme vert-jaune libre → refus.
- **Refus intégral** (aucun `ChangeSet`) : âmes libres insuffisantes (message : n nécessaires / m libres) ; fil déjà affecté à une âme **d'un autre** câble (sauf confirmation explicite qui libère l'ancienne âme dans la même transaction, listée) ; âme `Explicit` occupée ou d'un autre câble ; câble inconnu. Fil déjà sur ce câble → ignoré (idempotence : rejouer le plan sur l'état obtenu = plan vide).
- `Wire.Color` et `CableCore.Color` ne sont **pas** modifiés ; un écart (fil coloré ≠ âme) est un avertissement dans `Issues` (À VALIDER).
- `CoreEndStripMismatch` : extrémité d'âme (`From`/`To`) liée à une borne d'un bornier différent de `Cable.From`/`Cable.To` lorsque ceux-ci désignent un bornier (avertissement).
- **Liste de conducteurs** : une ligne par âme 1…`CoreCount` (âme absente = ligne « réserve » signalée), colonnes depuis `ConnectionReport.ForCable` ; totaux utilisées/réserve. **Liste des câbles** : réutilise `ReportTemplates.Cables` via `report.run` (clé `cables`) — `cable.list.report` ouvre ce modèle, sans nouveau `ReportSource`.
- **Faisceau** : en v1, « faisceau » = câble multiconducteur (`Cable` + `CableCore`). Le regroupement de fils/câbles en faisceau de câblage (gaine, dérivations, longueurs de branches) est **reporté** (§ 8).

### 5.3 Commandes (menu « Fils/Câbles », F-06)
`cable.wire.assign` (Affecter des fils à un câble / Assign wires to cable : choix d'un câble existant, option « tout le potentiel », aperçu âme ↔ potentiel ; 1 transaction « Affecter des fils au câble »), `cable.wire.unassign` (Libérer les âmes / Release cores), `cable.conductors.report` (Liste des conducteurs / Conductor list : grille + export), `cable.list.report` (Liste des câbles / Cable list : `report.run` clé `cables`). `cable.assign-cores` existant conservé.

### 5.4 Critères d'acceptation L3-c
C1 câble 5G (GNYE BU BN BK GY) + potentiels L1, L2, PE sélectionnés → PE sur âme 1, L1 sur 2, L2 sur 3 (ordre des potentiels) ; 1 étape d'undo. C2 câble 3 âmes libres 1, 4 potentiels → refus, aucun `ChangeSet`. C3 deux segments d'un même potentiel → une seule âme. C4 fil sur l'âme d'un autre câble → refus ; avec confirmation → ancienne âme libérée, 1 transaction. C5 rejouer le plan → plan vide (idempotence). C6 liste de conducteurs dorée (câble 4 âmes : 2 utilisées, 1 réserve, 1 âme manquante). C7 `CoreEndStripMismatch` positif/négatif. C8 aucune écriture de potentiel ni de couleur (I2, comparaison des entités `Wire` avant/après). C9 test existant d'`AssignWires` inchangé et vert.

## 6. L3-d Automates **[CRITIQUE]** (carte d'adresses, adresse manuelle)

### 6.1 Fichiers
| Fichier | Action |
|---|---|
| `src/LammeCAD.Domain/Plc/PlcAddressing.cs` | expose `public static IReadOnlyList<ModuleRange> Ranges(IEnumerable<Entity>, ISymbolCatalog?)` : plages calculées par **la même** routine que `Plan` (pas de second algorithme) |
| `src/LammeCAD.Domain/Plc/PlcAddressMap.cs` (nouveau) | rapport d'adresses |
| `src/LammeCAD.Domain/Plc/PlcEditPlans.cs` (nouveau) | déplacement de carte, édition et affectation de voie |
| `src/LammeCAD.Application/Plc/PlcService.cs` | `PlanMoveModule`, `PlanEditPoint`, `PlanAssignPoint`, `Apply(...)`, `BuildAddressMap` ; `AddModule`/`RemoveModule` existants réutilisés |
| `src/LammeCAD.UI/ViewModels/MainViewModel.Plc.cs` (nouveau) | `RegisterPlcCommands()` |
| tests : `tests/LammeCAD.Domain.Tests/Plc/PlcAddressMapTests.cs`, `PlcEditPlanTests.cs` ; `tests/LammeCAD.Application.Tests/PlcCommandsTests.cs` ; `tests/LammeCAD.UI.Tests/PlcCommandsUiTests.cs` (nouveaux) | |

### 6.2 API et règles
```csharp
public enum IoZone { Input, Output }
public sealed record ModuleRange(EntityId Plc, EntityId Module, IoZone Zone, int FirstByte, int LastByte, bool Imposed);   // LastByte < FirstByte : carte sans voie dans la zone
public sealed record AddressMapRow(string PlcTag, string ModuleLabel, int Rack, int Slot, IoZone Zone, int FirstByte, int LastByte,
    int DigitalUsed, int DigitalFree, int AnalogUsed, int AnalogFree, string FirstAddress, string LastAddress, string Issues);
public sealed class PlcAddressMap { public static readonly ValueList<string> Columns; public IReadOnlyList<AddressMapRow> Rows { get; } public IReadOnlyList<PlcIssue> Issues { get; }
    public static PlcAddressMap Build(IReadOnlyList<Entity> all, ISymbolCatalog? catalog); }
public static class PlcEditPlans {
    public static PlcEditPlan MoveModule(IReadOnlyList<Entity> all, EntityId module, int rack, int slot);
    public static PlcEditPlan EditPoint(IReadOnlyList<Entity> all, EntityId point, string signal, string comment, string? manualAddress);   // null = adresse automatique (verrou levé)
    public static PlcEditPlan AssignPoint(IReadOnlyList<Entity> all, ISymbolCatalog catalog, EntityId point, SymbolLink? link, bool force); }
```
`public sealed record PlcEdit(EntityId Id, Entity Before, Entity After); public sealed record PlcEditPlan(ValueList<PlcEdit> Edits, ValueList<PlcIssue> Issues, ValueList<string> Refusals);` — `Issues` = résultat de `PlcAddressing.Check` sur l'état après.
- **Carte d'adresses** : par automate (repère, Id), par zone (entrée puis sortie), par carte dans l'ordre d'adressage (`Rack`, `Slot`, `Id` — ADR-0006 § 8) ; plages issues de `PlcAddressing.Ranges` ; voies utilisées = `IoPoint` avec `Symbol` non nul ; libres = capacité des `Blocks` − utilisées ; première/dernière adresse par `PlcAddressing.Format`. Recouvrements (`ModuleOverlap`) et collisions (`DuplicateAddress`) **signalés**, jamais corrigés (ADR-0006 § 8). Test de cohérence : pour toute voie, son adresse calculée par `Plan` tombe dans la plage de sa carte (FsCheck).
- **Déplacement de carte** : (rack, slot) ∈ [0, 999] ; emplacement occupé par une autre carte du même automate → refus ; les adresses non verrouillées ne sont **pas** recalculées en silence : `Issues` signale les voies dont l'adresse devient périmée (`Unaddressed`/`DuplicateAddress` après) et l'UI propose `plc.address.auto`.
- **Adresse manuelle** : texte non vide ≤ 64 car. → `Address` + `AddressLocked = true` ; refus si la même adresse est déjà **verrouillée** sur une autre voie du même automate (I3) ; adresse non conforme au format de l'automate → avertissement (pas de refus : les notations varient, À VALIDER). `null` → verrou levé, adresse recalculée par le prochain `plc.address.auto`.
- **Affectation de voie** : une voie ↔ un symbole (broche facultative) ; rôle incompatible ou entrée/sortie inversée (`TypeMismatch`) → refus sauf `force` (listé) ; symbole déjà désigné par une autre voie → refus (`SymbolLinkedTwice`). `plc.assign-symbols` existant inchangé.

### 6.3 Commandes (menu « Automates », F-07)
`plc.module.add` (Ajouter un module d'automate / Add PLC module : modèle choisi dans `PlcTemplateLibrary`, rack, emplacement auto = suivant libre ; via `PlcService.AddModule`), `plc.module.move` (Déplacer la carte / Move module), `plc.module.remove` (Retirer la carte / Remove module : `RemoveModule`, voies en cascade, confirmation si voies affectées), `plc.io.assign` (Affecter une entrée/sortie / Assign I/O), `plc.io.edit` (Modifier la voie / Edit I/O channel : signal, commentaire, adresse manuelle), `plc.io.list.report` (Liste des entrées/sorties / I/O list : `IoTable` en grille + export), `plc.address.report` (Rapport d'adresses / Address report), `plc.io.check` (Vérifier les entrées/sorties / Check I/O : `PlcAddressing.Check` au panneau).

### 6.4 Critères d'acceptation L3-d
D1 automate 2 cartes DI16 + DO8 (format `Iec61131`) → carte d'adresses dorée (octets 0-1 en entrée, 0 en sortie, adresses %IX0.0…%IX1.7, %QX0.0…%QX0.7). D2 début imposé provoquant un recouvrement → `ModuleOverlap` sur les deux cartes, rien corrigé. D3 adresse manuelle déjà verrouillée ailleurs → refus sans `ChangeSet` ; vide → verrou levé. D4 déplacer une carte sur un emplacement occupé → refus ; sur un libre → 1 transaction, `Issues` listent les adresses périmées. D5 affecter une entrée à un symbole de sortie → refus ; `force` → appliqué + `TypeMismatch` dans `Issues`. D6 FsCheck : adresse de chaque voie ∈ plage de sa carte ; carte d'adresses invariante par permutation (I11). D7 undo de chaque commande ≡ état initial.

## 7. Revue [CRITIQUE] — points à vérifier par le `reviewer`
L3-a : `Order` réécrit sans perte de l'ordre relatif ; aucun pont/cavalier ne modifie un potentiel ; `Plan(strips)` ≡ plan filtré. L3-b : symétrie de `MateId` sous toute séquence (dont suppression, undo/redo) ; ancien partenaire libéré dans la même transaction. L3-c : jamais d'âme vert-jaune hors PE ; refus intégral ; idempotence ; `AssignWires` inchangé. L3-d : `Ranges` et `Plan` partagent la même routine ; aucune adresse verrouillée écrasée ; collisions signalées, pas contournées.

## 8. Reports décidés (hors P13)
Faisceaux de câblage (gaine, branches, longueurs, plan de faisceau) ; vue schéma des bornes interactive (`terminal.diagram.view`, le folio généré existant en tient lieu) ; cavaliers et appariement de connecteurs dessinés sur les folios générés (images de référence inchangées) ; cavaliers entre borniers différents ; copie des objets logiques au presse-papiers (ADR-0016) ; table de références croisées d'E/S (`plc.io.cross.reference`), lien de programme d'automate (`plc.program.link`) ; synchronisation automatique du repère affiché des symboles de bornes (T3 = rapport seul).

## 9. Décisions ouvertes (utilisateur)
1. Ordre des potentiels lors de l'affectation à un câble : ordre schéma (proposé) ou ordre de sélection ?
2. Appariement `None`/`Male` autorisé (proposé : oui, genre non précisé) ou exiger un genre sur les deux connecteurs ?
3. Pas d'`Order` après réordonnancement : 10 (proposé, laisse des places d'insertion) ou 1 ?
