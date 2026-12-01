# Spécification phase 7 (partie 1) — moteur de calcul câbles et protections **[CRITIQUE]** (F-11, module « Expert »)

Décision d'architecture : ADR-0008. Code : `src/LammeCAD.Domain/Calc/` (moteurs) et `src/LammeCAD.Domain/Calc/Tables/` (tables normatives) · Tests : `tests/LammeCAD.Domain.Tests/Calc/`.

> **Avertissement (CLAUDE.md, règle « tables normatives »)** — Toutes les valeurs normatives ont été saisies de mémoire par l'architecte, sans accès au texte des normes pendant la rédaction. Chaque table porte `Source`, un niveau de confiance et le commentaire `// À VALIDER par un électricien/BE avant usage réel`. Aucun résultat n'est à présenter comme « conforme » à un utilisateur final avant relecture des tables (§ 7) par une personne compétente. Tout résultat porte `CalcConstants.CalcDisclaimer` : « Calculs d'aide à la conception, à valider par une personne compétente. »

## 1. Périmètre

Domain pur, fonctions statiques sans état, sans dépendance hors BCL, déterministes (aucune horloge, aucun aléa, aucune culture courante : messages formatés en fr-FR explicitement). **Aucune entité** n'est ajoutée à `Entity` : le moteur prend des valeurs, l'Application (ou `Power/CircuitTable`, ADR-0009) les extrait des entités.

| Moteur | Règle | Référence |
|---|---|---|
| `CableSizing` | Ib ≤ In ≤ Iz ; I2 ≤ 1,45 Iz ; Iz = Itab × facteurs | IEC 60364-4-43 § 433.1 ; IEC 60364-5-52 § 523 et annexe B ; NF C 15-100 § 433, § 523 |
| `VoltageDrop` | u = b (ρ L/S cos φ + λ L sin φ) Ib ; Δu % = 100 u / U0 ≤ limite | NF C 15-100 § 525 et annexe G ; guide UTE C 15-105 |
| `ShortCircuit.Impedance` | Ik3max, Ik2min, Ik1min par sommation d'impédances | IEC 60909-0 (simplifiée) ; guide UTE C 15-105 |
| `ShortCircuit.Conventional` | Id = 0,8 U0 / (ρ L (1/Sph + 1/Sret)) × majoration | guide UTE C 15-105 ; NF C 15-100 § 533.3 |
| `ThermalStress` | k²S² ≥ I²t, 0,1 s ≤ t ≤ 5 s | IEC 60364-4-43 § 434.5.2 et tableau 43A |
| `EarthFaultProtection` | TN/IT : L ≤ Lmax (méthode conventionnelle) ; TT : RA·IΔn ≤ UL | IEC 60364-4-41 § 411 ; NF C 15-100 § 411 |
| `BreakerSelection` | In normalisé ≥ Ib ; pouvoir de coupure ≥ Icc max ; Icc min ≥ seuil instantané haut | IEC 60364-4-43 § 434.5.1 ; IEC 60898-1 ; IEC 60269-1 |
| `Selectivity` | rapport des calibres ≥ 1,6 et bandes instantanées disjointes — **indicatif** | règle d'usage (pas de source normative chiffrée) |

Hors périmètre (→ `Verdict.NotEvaluable` ou non proposé) : méthodes E, F, G ; groupement enterré (B.52.18/19) ; harmoniques (§ 523.6) ; conducteurs en parallèle dans le dimensionnement ; PE (section, k IEC 60364-5-54) ; filiation ; contribution des moteurs à l'Icc ; sélectivité différentielle ; temps de coupure autres que « instantané à Ia » ; câbles HTA.

## 2. Modèle commun

```csharp
namespace LammeCAD.Domain.Calc;
static class CalcConstants { const string CalcDisclaimer; }
enum Verdict { Compliant, NonCompliant, NotEvaluable }
sealed record CalcResult<T>(T? Value, Verdict Verdict, ValueList<string> Reasons, ValueList<string> Assumptions) { string Disclaimer; }
enum Conductor { Copper, Aluminium }        enum Insulation { Pvc /*70 °C*/, Xlpe /*PRC/EPR 90 °C*/ }
enum InstallationMethod { A1, A2, B1, B2, C, D }   enum LoadedConductors { Two = 2, Three = 3 }
enum GroupingArrangement { Bunched /*B.52.17 l.1*/, SingleLayerOnWall /*l.2, méthode C*/ }
enum ProtectionKind { CircuitBreaker60898, CircuitBreaker60947, FuseGG }   enum TripCurve { B, C, D }
enum SupplySystem { SinglePhase, ThreePhase }
sealed record ProtectiveDevice(ProtectionKind Kind, double Rating, TripCurve Curve = C);
```

### Invariants
- **I1 — Entrées** : toute valeur `double` non finie (NaN, ±∞) → `ArgumentOutOfRangeException` dont le message contient « fini ». Grandeur physique hors bornes (courant ≤ 0, section ≤ 0, cos φ ∉ ]0 ; 1], `Circuits` < 1, température ∉ [−50 ; 100] °C, cmax/cmin ∉ [0,8 ; 1,2], énumération non définie, `CMin > CMax`, Icc min > Icc max, `BreakingCapacityKa` > 300 kA, `MaxShortCircuitCurrent` < Ib ou > 300 000 A (garde contre la confusion A/kA), transformateur avec RT > ZT, IT neutre distribué sans section de neutre) → `ArgumentException`/`ArgumentOutOfRangeException`. Une **sortie** non finie (entrées finies mais extrêmes) → `ArgumentOutOfRangeException` « résultat non fini ». Ce sont des erreurs de l'appelant.
- **I2 — Domaine** : une entrée valide mais hors domaine des tables/méthodes donne `Verdict.NotEvaluable`, `Value = null`, et au moins une raison qui nomme la table ou la règle. Jamais d'extrapolation silencieuse.
- **I3 — Verdict** : `NotEvaluable` l'emporte, puis `NonCompliant`, sinon `Compliant`. Un calcul **sans critère** (Icc sans pouvoir de coupure, méthode conventionnelle seule) rend `NotEvaluable` avec `Value` renseignée et la raison « valeurs seules ».
- **I4 — Traçabilité** : chaque règle vérifiée produit une raison (réussie ou échouée) citant le paragraphe ; chaque hypothèse simplificatrice **et chaque valeur prise par défaut** (cos φ, U0, Un, cmax/cmin, ρ, θ, nombre de circuits, résistivité du sol, section minimale) figure dans `Assumptions`, avec la mention « (défaut) » quand l'appelant ne l'a pas fournie. Une grandeur dont le défaut serait non conservateur est rendue obligatoire (`PowerFactor`).
- **I5 — Déterminisme** : même entrée ⇒ résultat égal (`==` structurel, `ValueList`).
- **I6 — Unités** : A, V, m, mm², Ω/m (λ), Ω·mm²/m (ρ), MVA (réseau), kVA/W (transformateur), kA (pouvoirs de coupure en entrée), A (en sortie), mΩ (impédances en sortie de `ShortCircuit`), s, A²s.

## 3. Dimensionnement (`CableSizing`)

```csharp
sealed record CableSizingInput { required double DesignCurrent; double? RatedCurrent; ProtectionKind Protection = CircuitBreaker60898;
  Conductor Conductor = Copper; Insulation Insulation = Pvc; InstallationMethod Method = B1; LoadedConductors Loaded = Three;
  double? AmbientTemperature /*air A1-C, sol D ; nul = 30 / 20 °C*/; double? SoilResistivity /*D ; nul = 2,5*/;
  GroupingArrangement Grouping = Bunched; int? Circuits /*nul = 1, tracé*/; double? MinimumSection /*nul = tableau 52.2*/; }
sealed record CableSizingValue(double Section, double RatedCurrent, double TabulatedCurrent, double CorrectionFactor, double Iz, double I2);
static CalcResult<CableSizingValue> CableSizing.Check(CableSizingInput, double section);
static CalcResult<CableSizingValue> CableSizing.Size(CableSizingInput);
```

### 3.1 Algorithme
1. In = `RatedCurrent` s'il est imposé (In < Ib ⇒ non conforme « Ib ≤ In » ; In hors de la série tabulée ⇒ hypothèse « hors série normalisée »), sinon plus petit calibre de la série du dispositif ≥ Ib ; Ib au-delà du plus grand calibre ⇒ non évaluable.
2. f = f_θ × f_g (A1 à C) ou f_θsol × f_ρ (D). D avec `Circuits` > 1 ⇒ non évaluable. Ligne 2 de B.52.17 hors méthode C ⇒ non évaluable.
3. `Size` : pour chaque section normalisée croissante ≥ section minimale et tabulée : Iz = Itab × f ; retenir la première telle que In ≤ Iz **et** I2 ≤ 1,45 Iz. Aucune ⇒ non conforme (« conducteurs en parallèle non traités »).
4. I2 : 1,45 In (IEC 60898-1), 1,30 In (IEC 60947-2), gG : 2,1 In (In ≤ 4 A), 1,9 In (4 < In < 16 A), 1,6 In (In ≥ 16 A).

### 3.2 Lecture des facteurs (conservatrice)
Pas d'interpolation : valeur non tabulée ⇒ ligne immédiatement **plus défavorable** (température supérieure, résistivité supérieure, nombre de circuits supérieur). θ < 10 °C ⇒ ligne 10 °C. Au-delà de la dernière ligne (PVC > 60 °C air, PRC > 80 °C, sol > 3 K·m/W, > 20 circuits jointifs) ⇒ non évaluable. Simple couche au-delà de 9 circuits : 0,70 (pas de réduction supplémentaire, B.52.17).

### 3.3 Cas limites
Ib exactement égal à un calibre ⇒ ce calibre. In = Iz exactement ⇒ conforme (inégalités larges). Aluminium < 2,5 mm² : non tabulé. Aluminium : section minimale 16 mm² par défaut (à valider, cf. § 7). Section non normalisée passée à `Check` ⇒ non évaluable.

## 4. Autres moteurs

### 4.1 Chute de tension
`VoltageDrop.Compute(VoltageDropInput{ required System, Conductor, Section, Length, Current, LimitPercent, PowerFactor; PhaseVoltage = 230; Reactance = 0,08e-3; Resistivity? ; UpstreamPercent = 0 })` → `VoltageDropValue(Volts, Percent, TotalPercent, Resistivity)`. b = 2 en monophasé, 1 en triphasé équilibré ; % rapporté à U0 (pour la chute entre phases en triphasé, multiplier `Volts` par √3). ρ par défaut = ρ1 = 1,25 ρ0. Conforme ssi `TotalPercent ≤ LimitPercent`. Limites prédéfinies `StandardValues.DropLimit*` (3/5/6/8 %) ; le choix (éclairage/autres, réseau public/poste privé) revient à l'appelant. Longueur nulle et courant nul admis (chute nulle). `PowerFactor` est **obligatoire** (revue P7, M2 : un défaut cos φ = 1 sous-estime la chute au-delà d'environ 95 mm²) ; cos φ, U0, ρ, λ et la chute amont sont repris dans `Assumptions`.

### 4.2 Courants de court-circuit — méthode des impédances
`ShortCircuit.Impedance(ShortCircuitInput{ required NetworkShortCircuitPowerMva; TransformerData? Transformer; ValueList<CableSegment> Cables; NominalVoltage = 400; CMax = StandardValues.DefaultCMax (1,10); CMin = StandardValues.DefaultCMin (0,95); double? BreakingCapacityKa })`.
- Facteurs de tension (revue P7, M3) : défaut cmax = **1,10** (IEC 60909-0 tableau 1, BT tolérance +10 %), retenu parce qu'il **majore** Ik3max, donc le pouvoir de coupure requis ; 1,05 (tolérance +6 %, valeur du guide UTE C 15-105) reste possible par paramètre. Un, cmax et cmin sont toujours tracés dans `Assumptions` avec `StandardValues.VoltageFactorSource`. Aucune conformité n'est affirmée : à valider par le BE (§ 7.8).
- Réseau : ZQ = Un²/SkQ ; XQ = 0,995 ZQ ; RQ = 0,1 XQ.
- Transformateur : ZT = ukr Un²/Sn ; RT = Pkr Un²/Sn² ; XT = √(ZT² − RT²).
- Tronçon : R = ρ L/(S n), X = λ L/n ; ρ0 pour Icc max, ρ1 = 1,25 ρ0 pour Icc min ; retour (neutre/PE) : R = ρ1 L/(Sret n), X = λ L/n.
- Ik3max = cmax Un / (√3 |Z(ρ0)|) ; Ik2min = cmin Un / (2 |Z(ρ1)|) ; Ik1min = cmin U0 / |Zsource + Zph(ρ1) + Zret(ρ1)| si tous les tronçons ont un retour ; **IkMin = min(Ik2min, Ik1min)** (Ik2min seul sans retour).
- Correction (revue P7, M1) : la version initiale prenait « Ik1min sinon Ik2min ». Or Ik1/Ik2 = (2/√3)·|Zph|/|Zboucle| dépasse 1 près de la source (retour de faible impédance) : 630 kVA seul, Ik1min = 20 945 A > Ik2min = 18 139 A. IkMin est comparé au seuil instantané haut : il doit être le vrai minimum.
- Invariants testés (FsCheck) : 0 < IkMin ≤ Ik3Max (cmin/2 < cmax/√3 ; |Z| croît avec ρ et le retour) ; IkMin ≤ Ik2Min ; IkMin ≤ Ik1Min.
- Hypothèses listées : pas de facteur c sur ZQ, pas de KT, Z0 = Z1 à la source, moteurs négligés. Écart attendu avec un calcul IEC 60909 complet : quelques %.

### 4.3 Méthode conventionnelle
`ShortCircuit.Conventional(conductor, phaseSection, returnSection, length, phaseVoltage = 230, resistivity = null)` : Id = 0,8 U0 / (k ρ1 L (1/Sph + 1/Sret)), k = 1 (< 150 mm²), 1,15 (150), 1,20 (185), 1,25 (240), > 240 mm² non évaluable. Verdict « valeurs seules ».

### 4.4 Contrainte thermique
`ThermalStress.Check(conductor, insulation, section, current, duration)` (0,1 s ≤ t ≤ 5 s, sinon non évaluable : au-dessous, utiliser l'I²t constructeur) et `CheckLetThrough(conductor, insulation, section, letThroughEnergy)`. Valeur : k, k²S², I²t, Smin = √(I²t)/k, tmax = (kS/I)². Égalité ⇒ conforme. tmax hors [0,1 ; 5] s ⇒ hypothèse « hors du domaine, valeur indicative ».

### 4.5 Protection contre les contacts indirects
- `Tn(conductor, Sph, SPE, length, tripCurrent, U0 = 230, ρ?)` : Lmax = 0,8 U0 Sph / (k ρ (1+m) Ia), m = Sph/SPE ; Uc = 0,8 U0 m/(1+m) ; Id à L.
- `It(…, neutralDistributed, neutralSection?)` (second défaut) : sans neutre Lmax = 0,8 U0 √3 Sph / (2 k ρ (1+m) Ia) ; avec neutre Lmax = 0,8 U0 S1 / (2 k ρ (1+m) Ia), **S1 = min(Sneutre, Sphase)**, m = S1/SPE. La formule suppose Sneutre ≤ Sphase ; prendre S1 = Sneutre > Sphase surestimait Lmax (revue P7, M4 : 56,8 m au lieu de 39,8 m conservateur, boucle réelle 46,8 m) ; le cas est tracé dans `Assumptions`.
- `Tt(RA, IΔn, UL = 50, U0 = 230, RB?)` : conforme ssi RA·IΔn ≤ UL ; RA max = UL/IΔn ; si RB : Id = U0/(RA+RB), Uc = RA·Id (informatif).
- Ia est fourni par l'appelant ; pour un disjoncteur, `TripCharacteristics.InstantaneousMax(courbe, In)` (B 5 In, C 10 In, D 20 In). Pour un fusible : Ia lu sur la courbe constructeur au temps du tableau 41.1 (non fourni).

### 4.6 Choix du dispositif
`BreakerSelection.Select(BreakerSelectionInput{ required DesignCurrent, MaxShortCircuitCurrent; Kind = 60898; Curve = C; MinShortCircuitCurrent?; Iz? })` → calibre, I2, seuils instantanés, pouvoir de coupure requis et normalisé (IEC 60898-1 : 1,5 à 25 kA ; > 25 kA ⇒ non conforme ; 60947-2 : valeur requise seulement ; gG : ≤ 50 kA supposé). Si Iz : In ≤ Iz et I2 ≤ 1,45 Iz. Si Icc min (disjoncteur) : Icc min ≥ seuil instantané haut. La courbe est un **choix de l'appelant** (pas d'heuristique de courbe).

### 4.7 Sélectivité (indicative)
`Selectivity.Check(upstream, downstream, downstreamMaxShortCircuitCurrent)` → `SelectivityValue(Level, Limit?, RatingRatio)`. Mixte fusible/disjoncteur ⇒ non évaluable. gG aval < 16 A ⇒ non évaluable (rapport 1,6 non usuel). Rapport < 1,6 ⇒ aucune. Fusibles ≥ 1,6 ⇒ totale. Disjoncteurs : Icc aval < seuil bas amont ⇒ totale (testé en premier) ; sinon seuil bas amont ≤ seuil haut aval ⇒ aucune ; sinon partielle jusqu'au seuil bas amont. `Selectivity.MinimumRatioSource` documente la règle. Toujours l'hypothèse « les tables constructeur font foi » ; un verdict « conforme » de ce moteur n'est **jamais** une preuve.

## 5. Tables normatives (`Calc/Tables`)

| Classe | Contenu | Source | Confiance |
|---|---|---|---|
| `CurrentCarryingCapacity` | Itab Cu/Al × PVC/PRC × 2/3 chargés × A1, A2, B1, B2, C, D ; 1,5-300 mm² | IEC 60364-5-52:2009 tableaux B.52.2-B.52.5 | Cu A1-C élevée ; Al moyenne ; D **faible** |
| `CorrectionFactors.AmbientAir` | 10-60 °C (PVC), 10-80 °C (PRC) | B.52.14 | élevée |
| `CorrectionFactors.GroundTemperature` | idem, sol | B.52.15 | moyenne |
| `CorrectionFactors.SoilResistivity` | 0,5-3 K·m/W (conduits enterrés) | B.52.16 | **faible** |
| `CorrectionFactors.Grouping` | lignes 1 et 2 | B.52.17 | élevée |
| `StandardValues.Sections` | 1,5 … 300 mm² | IEC 60228 | élevée |
| `StandardValues.MinimumSection*` | Cu 1,5 ; Al 16 | IEC 60364-5-52 tableau 52.2 | moyenne (Al) |
| `StandardValues.BreakerRatings60898` | 6 … 125 A | IEC 60898-1 § 5.3.2 | élevée |
| `StandardValues.BreakerRatings60947` | 16 … 630 A | **non normatif** (série usuelle) | faible |
| `StandardValues.FuseRatingsGG` | 2 … 630 A | IEC 60269-1 | moyenne |
| `StandardValues.BreakingCapacities60898` | 1,5 … 25 kA | IEC 60898-1 § 5.3.4 | moyenne |
| `StandardValues.FuseGGBreakingCapacity` | 50 kA | IEC 60269-2 | moyenne |
| `StandardValues.DropLimit*` | 3/5/6/8 % | NF C 15-100 § 525 | élevée (valeurs), n° de tableau à vérifier |
| `ConductorProperties.Rho20/RhoHot` | 0,01851/0,02941 ; × 1,25 | guide UTE C 15-105 | moyenne |
| `ConductorProperties.DefaultReactance` | 0,08 mΩ/m | guide UTE C 15-105 | moyenne |
| `ConductorProperties.K` | 115/103, 143, 76/68, 94 | IEC 60364-4-43 tableau 43A | élevée |
| `ConductorProperties.LargeSectionCorrection` | 1,15/1,20/1,25 | méthode conventionnelle (UTE C 15-105) | moyenne |
| `TripCharacteristics` | I2 ; bandes B/C/D | IEC 60898-1 ; 60947-2 ; 60269-1 | élevée ; hypothèse pour 60947-2 |

## 6. Critères d'acceptation
1. `dotnet build LammeCAD.slnx -warnaserror` sans avertissement ; aucune référence hors `LammeCAD.Domain` dans `Calc/`.
2. ≥ 30 cas dorés (`CalcGoldenTests` G01-G49, `CalcReviewRegressionTests` G50-G59), chacun commenté : source précise **ou** « calcul manuel, non vérifié contre une publication », et le calcul détaillé ; tolérance 0,1 % relative pour les valeurs calculées, égalité exacte pour les lectures de table ; valeurs attendues recalculées indépendamment par `tests/LammeCAD.Domain.Tests/Calc/golden_recalc.py` (versionné). Aucun cas n'est confronté à une valeur publiée.
3. Propriétés FsCheck : section non décroissante avec Ib (toutes méthodes) ; chute strictement décroissante avec la section ; 0 < IkMin ≤ Ik3Max ; IkMin ≤ min(Ik2Min, Ik1Min) ; déterminisme.
4. NaN/±∞ rejetés sur chaque moteur ; hors domaine ⇒ non évaluable avec raison ; cohérence interne des tables (croissance avec la section, 2 chargés ≥ 3, PRC > PVC).
5. 4 000 calculs < 2 s.

## 7. Valeurs incertaines (à faire valider en priorité)
1. **Colonne D** des courants admissibles (ancienne colonne D ; l'édition 2009 utilise D1 avec d'autres valeurs) et facteurs **B.52.16** (résistivité du sol).
2. Courants admissibles **aluminium** (toutes colonnes), en particulier méthode C ≥ 25 mm².
3. Section minimale aluminium (16 mm² ; l'édition en vigueur peut indiquer 10 mm²).
4. Résistivités : UTE C 15-105 ρ0 = 0,01851 (Cu) contre NF C 15-100 annexe G ρ1 = 0,0225 (≈ 1,25 × 0,018) : écart ≈ 3 % sur chute de tension et longueurs maximales ; ρ surchargeable.
5. Facteurs de majoration 1,15/1,20/1,25 et l'absence de valeur pour 300 mm².
6. Série de calibres 60947-2 (non normative) ; pouvoir de coupure gG 50 kA ; liste des Icn IEC 60898-1 au-delà de 10 kA.
7. Correspondance entre les tableaux IEC 60364-5-52 annexe B et ceux de NF C 15-100 partie 5-52 (lettres de sélection, facteur K) : **non vérifiée**.
8. Facteurs de tension : défaut cmax = 1,10 (prudent, IEC 60909-0 tableau 1 pour ±10 %) contre 1,05 du guide UTE C 15-105 ; cmin = 0,95 (0,90 possible pour ±10 % selon l'édition 2016, non vérifié) ; omission de c dans ZQ et de KT.
9. Résistivité de l'Icc min sous fusible : 1,25 ρ0 retenu ; le guide UTE C 15-105 indiquerait 1,5 ρ0 avec fusible (Icc min plus faible, relecteur, confiance moyenne).
10. Temps de coupure du tableau 41.1 : périmètre « circuits terminaux » (≤ 63 A prises / ≤ 32 A fixe selon IEC 60364-4-41 A1:2017) à confirmer.
