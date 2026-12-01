# Spécification phase 7 (partie 2) — tableaux, bilan de puissance, unifilaire **[CRITIQUE]** (F-10)

Décision d'architecture : ADR-0009. Code : `src/LammeCAD.Domain/Entities/PowerEntities.cs`, `src/LammeCAD.Domain/Power/`, `src/LammeCAD.Domain/SingleLine/` · Tests : `tests/LammeCAD.Domain.Tests/{Power,SingleLine}/`, `tests/LammeCAD.Application.Tests/PowerIntegrityTests.cs`.

Tout est **Domain pur**, sans état ni écriture. Entrée commune : `entities` = tout le document ; entité nulle ou identifiant en double → `ArgumentException`. Les moteurs ne lèvent jamais d'exception pour une donnée métier incohérente : ils la **signalent** (`PowerIssue`).

## Modèle (persisté)

```csharp
namespace LammeCAD.Domain.Entities;
enum EarthingSystem { TT, TNC, TNS, TNCS, IT }
[Flags] enum PhaseSet { None = 0, L1 = 1, L2 = 2, L3 = 4, All = 7 }
enum LoadKind { Other, Motor, Lighting, Socket, Heating }
enum ProtectionKind { None, CircuitBreaker, ResidualCurrentBreaker, MotorCircuitBreaker, Fuse, SwitchDisconnector }
enum ConductorMaterial { Copper, Aluminium }
enum InsulationKind { Pvc, Xlpe }
sealed record Board : Entity { string Tag = ""; string Location = ""; string Description = "";
    double Voltage = 400 /* U entre phases, V */; double PhaseVoltage = 230 /* V phase-neutre */; int PhaseCount = 3 /* 1 ou 3 */;
    EarthingSystem Earthing = TT; double Ks = 1; double RatedCurrent /* A, 0 = non contrôlé */; string Source = "";
    EntityId? SupplyCircuit /* lien faible */; ValueMap Attributes; string? Error(); }
sealed record CircuitLoad { LoadKind Kind; double Power /* kW, nominale (utile pour un moteur) */; double PowerFactor = 1;
    double Ku = 1; double Efficiency = 1; double? DesignCurrent /* A, imposé */; }
sealed record CircuitProtection { ProtectionKind Kind = CircuitBreaker; double Rating /* A */; string Curve = "" /* B, C, D, gG, aM… */;
    double BreakingCapacity /* kA */; double ResidualCurrent /* mA, 0 = sans DR */; }
sealed record CircuitCable { string Reference = ""; double CrossSection /* mm² */; double Length /* m */;
    string InstallationMethod = "" /* méthode de référence IEC 60364-5-52 : A1, B1, C, E… */; ConductorMaterial Conductor; InsulationKind Insulation; }
sealed record Circuit : Entity { required EntityId BoardId; string Tag = ""; string Designation = ""; int Order;
    CircuitLoad Load; CircuitProtection Protection; CircuitCable Cable; int PhaseCount = 1; PhaseSet Phases; bool PhasesLocked;
    EntityId? LoadRef /* Component ou SymbolInstance, lien faible */; ValueMap Attributes; string? Error(); }
```

### Intégrité (`Error()` ; vérifiée par `ProjectDocument` à l'ajout, la mise à jour et le chargement)
| Entité | Règle |
|---|---|
| `Board` | textes non nuls ; `Earthing` défini ; `PhaseCount` ∈ {1, 3} ; `Voltage`, `PhaseVoltage` ∈ [1, 10⁶] ; `Ks` ∈ ]0, 1] ; `RatedCurrent` ∈ [0, 10⁶] |
| `Circuit` | `BoardId` désigne un `Board` (document) ; textes non nuls ; `Load`, `Protection`, `Cable` non nuls ; `PhaseCount` ∈ {1, 2, 3} ; `Phases` ⊆ `All` ; nombre de phases de `Phases` ∈ {0, `PhaseCount`} ; `PhasesLocked` ⇒ nombre = `PhaseCount` |
| `CircuitLoad` | `Kind` défini ; `Power` ∈ [0, 10⁶] ; `PowerFactor`, `Efficiency` ∈ [0,05, 1] ; `Ku` ∈ [0, 1] ; `DesignCurrent` nul ou ∈ [0, 10⁶] |
| `CircuitProtection` | `Kind` défini ; `Curve` non nul ; `Rating`, `BreakingCapacity`, `ResidualCurrent` ∈ [0, 10⁶] |
| `CircuitCable` | textes non nuls ; enums définis ; `CrossSection`, `Length` ∈ [0, 10⁶] |

Toutes les valeurs réelles doivent être finies. `Remove(board)` refusé si un circuit y est rattaché ; `RemoveCascade(board)` supprime ses circuits. `SupplyCircuit` et `LoadRef` ne sont **pas** vérifiés par le document.

## Bilan de puissance (`PowerBalance`)

```csharp
namespace LammeCAD.Domain.Power;
enum PowerIssueKind { MissingBoard, InvalidBoard, InvalidCircuit, DuplicateBoardTag, DuplicateCircuitTag, MissingSupplyCircuit,
    SupplyCycle, MissingLoadRef, FeederLoadIgnored, PhaseMismatch, PhaseUnassigned, CircuitOverload, BoardOverload, PhaseImbalance,
    ProvisionalCurrent, SupplyMismatch, VoltageMismatch }   // ajoutés après revue P7 (en fin d'énumération)
sealed record PowerIssue(PowerIssueKind Kind, EntityId Subject, string Detail);
sealed record PowerOptions(double ImbalanceThreshold = 10 /* %, fini ≥ 0 sinon ArgumentException */);
sealed record PhaseValues(double L1, double L2, double L3) { double Total, Max, Average, Imbalance /* % */; static Zero; }
sealed record CircuitPower(EntityId Circuit, EntityId Board, double InstalledPower, double UsedPower, double ReactivePower,
    double ApparentPower, double DesignCurrent, PhaseValues Currents, double UnassignedCurrent, ValueList<EntityId> FeedsBoards);
sealed record BoardPower(EntityId Board, double InstalledPower, double UsedPower, double Ks, double DemandPower, double ReactivePower,
    double ApparentPower, double PowerFactor, double DesignCurrent, PhaseValues Currents, double UnassignedCurrent, double Imbalance);
sealed record PowerReport(ValueList<BoardPower> Boards, ValueList<CircuitPower> Circuits, ValueList<PowerIssue> Issues) {
    BoardPower? Board(EntityId); CircuitPower? Circuit(EntityId); }   // O(1) : index paresseux hors égalité, remis à zéro par `with`
static class PowerBalance { PowerReport Compute(IEnumerable<Entity> entities, PowerOptions? options = null);
    int CompareNatural(string a, string b); }
static class PhaseBalancer { PhasePlan Plan(IEnumerable<Entity> entities, bool rebalanceAssigned = true); }
sealed record PhaseChange(EntityId Circuit, PhaseSet Old, PhaseSet New);
sealed record PhasePlan(ValueList<PhaseChange> Changes) { bool IsEmpty; static Circuit Apply(Circuit, PhaseChange); IEnumerable<Entity> ApplyTo(IEnumerable<Entity>); }
```

### Ordre canonique
Tableaux : (repère naturel, Id). Circuits d'un tableau : (`Order`, repère naturel, Id). **Repère naturel** : `CompareNatural` compare par blocs, les suites de chiffres ASCII par valeur numérique (zéros de tête ignorés, puis la plus courte d'abord), le reste en ordinal (`C2` < `C10` < `D1`). Toute somme de réels suit cet ordre (résultats identiques bit à bit pour toute permutation).

### Circuit (k = 1 000 : kW → W)
- Circuit ou tableau invalide (`Error()` non nul) : `InvalidCircuit`/`InvalidBoard`, ignoré partout (bilan, table, unifilaire). Tableau absent : `MissingBoard` (sujet le circuit), ignoré.
- Puissance installée Pinst = `Power` / `Efficiency` ; utilisée Pu = `Ku` · Pinst ; S = Pu / cos φ ; Q = S · sin φ.
- Ib : 1 phase = S·k / `PhaseVoltage` ; 2 phases (entre phases) = S·k / `Voltage` ; 3 phases = S·k / (√3 · `Voltage`).
- `DesignCurrent` imposé : Ib = valeur imposée ; S en est déduit par les mêmes formules, Pu = S · cos φ, Q = S · sin φ ; Pinst inchangée.
- **Départ de tableau** (circuit valide désigné par `SupplyCircuit` d'un ou plusieurs tableaux valides hors boucle) : Pinst = Σ Pinst des tableaux aval ; Pu = Σ demande P ; Q = Σ Q ; S = √(Pu² + Q²). Tri : courants de phase = Σ courants de phase des tableaux aval **ramenés à la tension amont** (tableau aval tri : × U aval / U amont, L1 → L1… ; tableau aval mono : Ib aval × V aval / V amont sur L1, L2 et L3), courant non affecté = Σ non affectés aval (même facteur), Ib = max des phases. Mono/bi : Ib par la formule ci-dessus à partir de S (tension du tableau amont). Si `Power` > 0 : `FeederLoadIgnored`. Un courant imposé garde la priorité (Ib seul, sur chacune de ses phases ; Pinst, Pu, Q, S restent ceux de l'aval).
- **Courants de phase** du circuit : tri = Ib sur L1, L2, L3 (`Phases` ignoré) ; mono/bi = Ib sur chacune de ses phases ; sans phase (`Phases` = `None`) : **Ib sur L1, L2 et L3** (majorant) et `UnassignedCurrent` = Ib × `PhaseCount`. Sur un tableau monophasé (`PhaseCount` = 1), un circuit mono sans phase compte sur L1 (sans anomalie) ; un circuit à 2 ou 3 phases, ou mono verrouillé hors L1 : `PhaseMismatch` (courants comptés tels quels).

### Tableau
UsedPower = ΣPu ; DemandPower P = Ks · ΣPu ; Q = Ks · ΣQ ; S = √(P² + Q²) ; cos φ = P / S (1 si S = 0) ; courants de phase = Ks · Σ courants de phase des circuits ; non affecté = Ks · Σ ; Ib = max des phases ; déséquilibre = (max − moyenne) / moyenne × 100 (0 si moyenne nulle ; 0 pour un tableau monophasé). InstalledPower = Σ Pinst. Les courants de phase incluent le majorant des circuits sans phase : Ib du tableau ≥ tout Ib réel après affectation.

### Hiérarchie et boucles
Lien amont valide : `SupplyCircuit` désigne un circuit valide dont le tableau existe et est valide ; sinon `MissingSupplyCircuit` (sujet le tableau) et lien ignoré. Boucle (remonter les liens revient au tableau, y compris un circuit du tableau lui-même) : `SupplyCycle` sur chaque tableau de la boucle, liens de la boucle ignorés. Évaluation : tri topologique de Kahn (tableaux aval d'abord ; à égalité, ordre canonique).

### Anomalies (triées Kind, Subject, Detail ordinal)
`DuplicateBoardTag` (repère non blanc, Trim, ≥ 2 tableaux, sujet chacun) ; `DuplicateCircuitTag` (même tableau) ; `MissingLoadRef` (`LoadRef` ne désigne ni `Component` ni `SymbolInstance`) ; `PhaseUnassigned` (circuit mono/bi sans phase sur tableau tri) ; `CircuitOverload` (`Rating` > 0 et Ib > `Rating` + 1e-9) ; `BoardOverload` (`RatedCurrent` > 0 et Ib tableau > `RatedCurrent` + 1e-9) ; `PhaseImbalance` (tableau tri, déséquilibre > seuil + 1e-9, et aucun courant provisoire) ; `ProvisionalCurrent` (tableau portant n ≥ 1 circuits sans phase, lui-même ou en aval ; départ dont l'aval en porte) ; `SupplyMismatch` (sujet le tableau aval : départ tri ⇎ tableau tri, ou tension propre — U pour un tableau tri, V pour un mono — différente de plus de 2 % de la tension d'alimentation — U amont pour un tableau tri ou un départ bi, sinon V amont) ; `VoltageMismatch` (tableau tri, |U − √3·V| > 2 % U).

### Équilibrage (`PhaseBalancer.Plan`)
Tableaux dans l'ordre d'évaluation. Par tableau : charge fixe par phase = circuits tri, verrouillés, départs non affectables, et (si `rebalanceAssigned` = faux) circuits déjà affectés. Circuits **affectables** (mono/bi, non verrouillés, valides, tableau tri) triés par Ib décroissant puis ordre canonique. Objectif : minimiser le courant de phase max, puis Σ des carrés (égalités à 1e-9). ≤ 12 affectables : optimum exact (séparation-évaluation ; options en ordre glouton : mono → phase la moins chargée d'abord, bi → exclure la plus chargée d'abord, égalités → L1 < L2 < L3 ; première solution retenue à objectif égal). Au-delà : glouton LPT puis recherche locale (meilleur déplacement d'un circuit ou échange de deux circuits de même nombre de phases, l'un chargeant la phase la plus chargée ; arrêt sans amélioration stricte, ≤ n² pas). Tableau monophasé : mono non verrouillés → L1. Les départs prennent en compte l'affectation planifiée des tableaux aval. `Changes` = circuits dont `Phases` change, triés par Id. Idempotence : `Plan(Plan(e).ApplyTo(e))` vide.

## Interface avec le calcul normatif

```csharp
enum CalcVerdict { NotComputed, Ok, Warning, Fail }
sealed record CircuitCalcResult(EntityId Circuit, double? CrossSection = null, double? VoltageDrop /* % */ = null,
    CalcVerdict Verdict = NotComputed, ValueList<string> Assumptions = default, string Source = "");
```
Produit par `Domain/Calc` ou l'Application, passé **en entrée** ; `Power` ne référence pas `Calc`. Deux résultats pour un même circuit → `ArgumentException`. Résultat d'un circuit inconnu : ignoré.

## Table de circuits (`CircuitTable`)

```csharp
sealed record CircuitRow(EntityId Circuit, EntityId Board, string BoardTag, string Tag, string Designation, string Protection,
    string Breaking, string Cable, string InstallationMethod, double CrossSection, double Length, double Power, int PhaseCount,
    string Phases, double DesignCurrent, double? VoltageDrop, double? CalculatedSection, CalcVerdict Verdict, string Feeds) { ValueList<string> Cells(); }
sealed record CircuitTable(ValueList<CircuitRow> Rows) { static ValueList<string> Columns;
    static CircuitTable Build(IEnumerable<Entity> entities, PowerReport? report = null, IEnumerable<CircuitCalcResult>? calc = null, EntityId? board = null); }
```
`report` nul → calculé ; sinon il doit provenir du même instantané. Lignes : tableaux puis circuits dans l'ordre canonique (seulement `board` s'il est donné), circuits invalides exclus. `Power` = Pinst (kW). Textes : protection « Disj. C 16 A » (`CircuitBreaker` « Disj. », `ResidualCurrentBreaker` « DD », `MotorCircuitBreaker` « Disj. mot. », `Fuse` « Fus. », `SwitchDisconnector` « Inter. », `None` « ») ; `Breaking` « 6 kA / 30 mA » ; phases « L1 », « L1+L2 », « Tri », « ? » ; `Feeds` = repères des tableaux aval joints « , ». Nombres : virgule décimale, au plus 3 décimales (sections, longueurs), 2 (kW, A, %). Colonnes : Tableau, Circuit, Désignation, Protection, PdC / DR, Câble, Pose, Section (mm²), Longueur (m), Puissance (kW), Phases, Ib (A), ΔU (%), Section calculée (mm²), Verdict, Alimente.

## Unifilaire (`SingleLineGenerator`)

```csharp
namespace LammeCAD.Domain.SingleLine;
sealed record SingleLineOptions(double Width = 420, double Height = 297) { const double MinHeight = 265; int FeedersPerPage; }   // Width ∈ [200, 10⁵], Height ∈ [265, 10⁵] sinon ArgumentException
static class SingleLineGenerator { string LayerOf(EntityId board);    // « gen.sld.<N> »
    const double Pitch = 40;
    GeneratedFolioPlan Plan(IEnumerable<Entity> entities, EntityId boardId, SingleLineOptions? options = null,
        IEnumerable<CircuitCalcResult>? calc = null); }
```
- Tableau absent ou invalide → plan qui retire les pages générées (même règles que P5). Tableau sans circuit → une page (arrivée et jeu de barres).
- Pagination : `FeedersPerPage` = max(1, ⌊(Width − 30 − 50) / 40⌋) (A3 : 8). Folio `Kind = SingleLine`, nom `<repère> <p>/<n>`, titre « Unifilaire <repère> — page p/n » (reconnu comme généré).
- Géométrie (mm, Y vers le bas) : x₀ = 15 ; colonne c (0 = arrivée, 1…n = départs) en xc = x₀ + 30 + 40c ; jeu de barres yB = 65 : une tuile `iec.sld.busbar_h_40` centrée en (xc, yB) par colonne (tuiles jointives, broches communes). Arrivée (page 1) : `iec.sld.grid_source` en (x₀ + 30, yB − 10) et textes source/amont, tension, régime ; pages suivantes : texte « suite page p−1 ». Départ : protection en (xc, yB + 10) (`feeder_breaker` disjoncteurs, `fuse_3p`, `feeder_switch_disconnector` ; `None` → aucun symbole, câble et charge remontés de 20 mm : câble.1 sur la barre) ; `iec.sld.cable_section` en (xc, yB + 30) ; charge `iec.sld.motor_3p` (moteur) ou `iec.sld.load_generic` en (xc, yB + 50), ou `iec.sld.switchboard_frame` en (xc, yB + 60) pour un départ de tableau. Broches coïncidentes (pas de `Wire`).
- Symboles générés : `Tag` vide, attributs `tagLocked = true`, `sld.circuit = <Id>`, `sld.part = bus|source|protection|cable|load`, aucun `ComponentId`.
- Cartouche de valeurs : libellés en x₀ + 2, une ligne de 5 mm à partir de yB + 90 : Circuit, Protection, PdC / DR, Câble, Section (« 2,5 mm² », suivi de « (calc. 4) » si la section calculée diffère), Longueur, Puissance, Phases, Ib, ΔU, Vérif. ; désignation verticale (angle 90°) sous le cartouche, tronquée (« … ») à ⌊(Height − 15 − 210) / 1,76⌋ caractères. « Alimenté par » : seulement si le lien amont est retenu par le bilan. Valeurs tirées de `CircuitTable` (source unique).
- En-tête : titre, puis bilan du tableau (Pinst, Pu, Ks à 3 décimales, S, Ib suivi de « (provisoire : circuits sans phase) » si `ProvisionalCurrent`, courants L1/L2/L3, déséquilibre). Arrondis d'affichage : au plus loin de zéro. Colonne Phases : « L1 » pour un circuit mono sans phase sur tableau monophasé. Colonne Puissance = Pn / η (puissance absorbée), libellé à valider par un électricien/BE.
- Identifiants dérivés et diff : `PageBuilder` d'ADR-0006 § 11 (propriétaire = tableau). Ordre d'application : `Removed`, `Added`, `Updated`.

## Invariants
1. `PowerBalance`, `PhaseBalancer`, `CircuitTable`, `SingleLineGenerator` : identiques (égalité structurelle) pour toute permutation de l'entrée.
2. Par tableau : Σ courants de phase bruts + non affecté brut = Σ circuits (Σ phases + non affecté) ; Σ P = DemandPower / Ks.
3. Équilibrage : verrous et circuits tri inchangés ; après plan, aucun mono/bi non verrouillé sans phase sur un tableau tri ; idempotent.
4. Unifilaire : régénération idempotente ; aucun folio utilisateur modifié ou supprimé ; contenu utilisateur conservé ; le plan s'applique à `ProjectDocument` sans violation d'intégrité.
5. Aller-retour JSON sans perte de `Board` et `Circuit`.

## Critères d'acceptation
- Doré : TD de 12 circuits (9 mono, 3 tri ; Ku, Ks = 0,8) → valeurs de Pinst, Pu, S, Ib par circuit, courants par phase et déséquilibre calculés à la main (littéraux dans le test) ; équilibrage : répartition attendue.
- Équilibrage : 5-5-4-4-3-3-3 → 0 % ; propriété : max ≤ optimum exhaustif pour n ≤ 10 ; jamais pire que LPT au-delà de 12.
- Non affectés : 3 × 40 A sans phase sous un départ tri de 10 A → Ib 120 A (majorant), `BoardOverload`, `CircuitOverload`, `ProvisionalCurrent` ; tension : TD 230 V 10 kW tri sous TGBT 400 V → départ 14,434 A + `SupplyMismatch`.
- Doré : unifilaire d'un TD de 6 départs (moteur, prise, éclairage, chauffage, départ de sous-tableau, réserve sans protection) : 1 folio, 7 tuiles de barre, broches coïncidentes vérifiées contre `assets/symbols/iec/sld_*.json`.
- FsCheck : déterminisme, permutation, idempotence (équilibrage, unifilaire), somme par phase, régénération conservant le contenu utilisateur.
- Performance (médiane de 5, Debug, collection non parallèle) : 500 circuits (bilan, équilibrage, table, unifilaire) < 300 ms chacun. Mesuré : bilan 1 ms, équilibrage 1 ms, table 2 ms, unifilaire (63 pages) 26 ms, régénération 43 ms.

## Reports
- Synoptique multi-tableaux (arbre TGBT → TD) : le modèle (`SupplyCircuit`) et le bilan hiérarchique sont prêts ; générateur de folio synoptique à faire.
- Commandes Application (appliquer `PhasePlan` / plan d'unifilaire en une transaction ; **suppression d'un tableau** : `RemoveCascade` puis `SingleLineGenerator.Plan(…, idTableauSupprimé)` dans la **même transaction**, sinon ses pages générées restent orphelines ; **collage** d'une entité copiée depuis un folio généré : la reposer hors calque `gen.*`, sinon la régénération suivante la supprime), panneau table de circuits, exports Excel/PDF de `CircuitTable`, filtrage des anomalies de potentiel des folios unifilaires.
