# Revue indépendante — Phase 7, moteur de calcul câbles et protections [CRITIQUE]

Relecteur : agent `reviewer` (n'a écrit aucun des fichiers relus) · Date : 2026-11-13
Périmètre : `src/LammeCAD.Domain/Calc/**`, `tests/LammeCAD.Domain.Tests/Calc/**`, ADR-0008, `docs/specs/phase-7-calc.md`.

Exécution : `dotnet test tests/LammeCAD.Domain.Tests --filter "FullyQualifiedName~LammeCAD.Domain.Tests.Calc"` → **63/63 réussis**.
Recalcul Python indépendant de G20 à G41 : `artifacts/review-p7-calc/recalc.py`.
Sondes contre la DLL compilée : `artifacts/review-p7-calc/probe/Program.cs` (aucun fichier de `src/` ni de `tests/` modifié).

Bilan : **0 bloquant, 4 majeurs, 10 mineurs.** Les formules implémentées sont justes et les tables cuivre A1-C correspondent à ce que je connais d'IEC 60364-5-52. Les défauts portent sur la sémantique de « Icc min », des valeurs par défaut non conservatrices et non tracées, et la robustesse de l'API.

---

## Bloquant

Aucun.

## Majeur

### M1 — `IkMin` n'est pas le minimum : Ik1 est retenu même quand Ik1 > Ik2 (non conservateur)
- `src/LammeCAD.Domain/Calc/ShortCircuit.cs:94-96` (`ik1 ?? ik2`). Le code suit fidèlement la spec § 4.2 (« IkMin = Ik1min sinon Ik2min ») : c'est un défaut de spécification.
- Scénario (sonde) : réseau 500 MVA + transformateur 630 kVA / 4 % / 6 500 W, aucun câble (`hasReturn` reste vrai par vacuité) : Ik2min = 18 139 A, Ik1min = 20 945 A, **IkMin = 20 945 A** (+15,5 %). Avec 10 m de Cu 240/240 mm² : Ik2 = 16 499 A, IkMin = 17 418 A (+5,6 %). Ik1/Ik2 = (2/√3)·|Zph|/|Zboucle| dépasse 1 dès que l'impédance du retour est faible devant celle de la source (près du TGBT, gros câbles).
- Conséquence : `IkMin` est la valeur naturelle à passer à `BreakerSelectionInput.MinShortCircuitCurrent`. Le contrôle « Icc min ≥ seuil instantané haut » peut être déclaré conforme alors qu'un défaut biphasé ne déclenche pas instantanément. Le message « Icc min = 20,95 kA » est faux.
- Correction : `IkMin = Math.Min(ik2, ik1 ?? double.PositiveInfinity)` ; corriger la spec § 4.2 ; ajouter un cas doré « transformateur seul » (IkMin = Ik2min = 18 138,95 A) et la propriété `IkMin ≤ Ik2Min`.

### M2 — Valeurs par défaut non conservatrices et absentes de `Assumptions` (verdict « conforme » trompeur, invariant I4)
- `src/LammeCAD.Domain/Calc/VoltageDrop.cs:19` (`PowerFactor = 1.0`) et `:57` (l'hypothèse liste ρ et λ, pas cos φ). Avec cos φ = 1 le terme réactif disparaît ; au-delà d'environ 95 mm² la chute est **sous-estimée**.
  Scénario (sonde) : triphasé, Cu 240 mm², 200 m, 350 A : cos φ par défaut → 2,93 % ; cos φ = 0,8 → 3,81 % (+30 %). Avec une limite de 3 % le premier est « Compliant », le second non (déduit des deux valeurs sondées, la sonde utilisait 5 %). Rien dans le résultat ne signale que cos φ = 1 a été supposé.
- `src/LammeCAD.Domain/Calc/CableSizing.cs:24` (`Circuits = 1`), `:119` (θ par défaut 30 °C air / 20 °C sol), `:130` (sol 2,5 K·m/W) : aucune de ces valeurs par défaut n'apparaît dans `Assumptions` (sonde : trois hypothèses génériques seulement). Un appelant qui oublie `Circuits` obtient f = 1 au lieu de 0,50 (9 circuits) sans trace.
- Correction : quand la valeur vient du défaut, ajouter `n.Assume(...)` pour cos φ, θ, nombre de circuits, résistivité du sol. Envisager de rendre `PowerFactor` `required`.

### M3 — cmax = 1,05 par défaut alors que le réseau BT français est à ±10 % (Ik3max sous-estimé d'environ 4,5 %)
- `src/LammeCAD.Domain/Calc/ShortCircuit.cs:22-23` ; le commentaire cite lui-même « tolérance +6 % ». À ma connaissance, IEC 60909-0 tableau 1 donne en BT cmax = 1,05 (tolérance +6 %) et **1,10 (tolérance +10 %)** ; le 230/400 V ±10 % relève du second cas. Confiance : moyenne à élevée.
- Scénario : G24 donne Ik3max = 23 150 A avec 1,05, soit 24 252 A avec 1,10. Un pouvoir de coupure de 24 kA est déclaré conforme à tort. C'est le contrôle du pouvoir de coupure, côté sécurité.
- Correction : défaut `CMax = 1.10` (conservateur) ou paramètre obligatoire ; tracer « c = … » dans `Assumptions` ; garder 1,05 en option documentée. Le point figure en spec § 7.8, mais le défaut retenu est le non conservateur.

### M4 — IT, neutre distribué avec Sneutre > Sphase : Lmax surestimée (faux « conforme »)
- `src/LammeCAD.Domain/Calc/EarthFaultProtection.cs:44` (`s1 = neutralSection`) et `:48`. La formule conventionnelle avec S1 = Sneutre suppose Sneutre ≤ Sphase ; aucune garde.
- Scénario (sonde) : Cu, Sph 4, SPE 4, Sn 10, Ia 200 A → Lmax = 56,80 m ; un circuit de 50 m est « Compliant ». Boucle réelle (phase du circuit 1 + deux PE + neutre du circuit 2) : R/m = ρ(1/4 + 1/10 + 2/4) = 0,85 ρ, soit Lmax = 184 / (0,0231375 × 0,85 × 200) = 46,78 m : non conforme.
- Correction : `s1 = Math.Min(neutralSection, phaseSection)` ou `ArgumentException` si Sn > Sph ; cas doré associé.

## Mineur

- **m1 — `MaximumDuration` hors domaine non signalé.** `ThermalStress.cs:33` : G30 renvoie tmax = 0,0092 s, sous la borne de 0,1 s que le même moteur refuse en entrée. Ajouter une raison « tmax < 0,1 s : utiliser l'I²t constructeur » ou renvoyer nul.
- **m2 — Sorties non finies.** `VoltageDrop.cs:61` : des entrées finies extrêmes (S = 1e-300, L = I = 1e300) donnent `Volts = ∞` et le message « ∞ % ». `ShortCircuit.cs:43-45` accepte CMax = 50 (36 085 kA). Contrôler `double.IsFinite` sur les sorties et borner CMax/CMin (par exemple 0,8 à 1,2).
- **m3 — Températures absurdes acceptées** (invariant I1). `CableSizing.cs:172` ne vérifie que la finitude : θ = −300 °C donne f = 1,22 et « Compliant ». Borner (par exemple −50 à 100 °C).
- **m4 — Calibre imposé hors série accepté sans remarque.** `CableSizing.cs:97-101` : `RatedCurrent = 17` (IEC 60898) → « Compliant » ; `RatedCurrent = 1000` avec un disjoncteur 60898 (série ≤ 125 A) est accepté. Ajouter une hypothèse « calibre hors série normalisée ». L'hypothèse 60947 (`:114`) n'est ajoutée que si le calibre est choisi automatiquement.
- **m5 — Unités kA / A piégeuses.** `ShortCircuitInput.BreakingCapacityKa` est en kA (`ShortCircuit.cs:26`), `BreakerSelectionInput.MaxShortCircuitCurrent` en A (`BreakerSelection.cs:11`). Sondes : `BreakingCapacityKa = 6000` → « 6000 kA ≥ 23,15 kA », « Compliant » ; `MaxShortCircuitCurrent = 6` → Icn 1,5 kA, « Compliant ». Suffixer les noms et rejeter l'invraisemblable (Icu > 300 kA, Icc max < In).
- **m6 — Sélectivité.** `Selectivity.cs:41-45` : le rapport 1,6 est appliqué aux petits gG (10 A / 6 A → « totale ») alors qu'il n'est usuel qu'à partir de 16 A environ (confiance moyenne). `:48` : C40/C25 avec Icc aval 150 A donne « None » alors que 150 A est sous le seuil bas amont (200 A) : conservateur mais incohérent avec la branche « totale ». Moteur indicatif, donc mineur.
- **m7 — Marquage normatif incomplet.** Commentaire `// À VALIDER` absent sur `TripCharacteristics.InstantaneousMin/Max` (`Tables/ConductorProperties.cs:74,77`, couvert seulement par l'en-tête de classe), `MinimumSectionCopper/Aluminium` (`Tables/StandardValues.cs:21-22`), `FuseGGBreakingCapacity` (`:37`). `Selectivity.MinimumRatio` (`Selectivity.cs:19`) n'a ni `Source` ni `À VALIDER`. Le test `CalcPropertyTests.cs:176-182` omet `MinimumSectionSource`, `IndustrialBreakerRatingsSource`, `FuseBreakingCapacitySource`, `LargeSectionCorrectionSource` et `CurrentCarryingCapacity.Confidence`.
- **m8 — Attributions de source imprécises.** `Tables/CurrentCarryingCapacity.cs:17-18` : la constante `Source` attribue la colonne D à l'édition 2009, alors que la remarque (`:13`) dit qu'il s'agit de l'ancienne colonne D. `:9` : « tableau récapitulatif B.52.1 » ; B.52.1 est le tableau des méthodes de référence, le tableau simplifié repris par le guide Schneider est à ma connaissance celui de l'annexe C (confiance moyenne).
- **m9 — Libellé de l'hypothèse TN.** `EarthFaultProtection.cs:26` « 0,4 s circuits terminaux ≤ 32 A » : IEC 60364-4-41 § 411.3.2.2 vise, dans son amendement de 2017, ≤ 63 A avec socles de prise et ≤ 32 A en alimentation fixe (confiance moyenne). À faire valider.
- **m10 — Tests.** (a) « recalculé indépendamment (script Python hors dépôt) » (`CalcGoldenTests.cs:12-13`) : non reproductible, versionner le script. (b) Aucun cas doré n'est confronté à une valeur publiée (déclaré honnêtement) : G20-G43 prouvent que le code applique les formules énoncées, pas que les formules sont celles des normes. (c) G22 ne vérifie pas le verdict ; aucun cas aluminium en chute de tension ni en longueur maximale ; la propriété de monotonie n'explore que la méthode C ; aucune propriété `IkMin ≤ Ik2Min` (elle aurait trouvé M1) ; aucun cas IT avec Sn ≠ Sph (M4).

---

## Valeurs normatives douteuses

| Emplacement | Valeur du code | Valeur attendue | Confiance |
|---|---|---|---|
| `ShortCircuit.cs:23` cmax BT | 1,05 | 1,10 pour un réseau à ±10 % (IEC 60909-0 tableau 1) | moyenne à élevée |
| `ShortCircuit.cs:24` cmin BT | 0,95 | 0,95 (édition 2001) ; 0,90 possible pour ±10 % en édition 2016 | faible |
| `CurrentCarryingCapacity`, colonne D (les 8 tableaux) | ancienne colonne D, ex. Cu PVC 2 chargés : 81 A (16 mm²), 408 A (300 mm²) | édition 2009 : D1 (conduits) et D2 (direct) ; mon souvenir de D1 est plus bas aux fortes sections (≈ 78 A à 16 mm², ≈ 379 A à 300 mm²), donc code possiblement optimiste de quelques % | faible |
| `StandardValues.MinimumSectionAluminium` | 16 mm² | 10 ou 16 mm² selon l'édition du tableau 52.2 ; je ne peux pas trancher | faible |
| `Selectivity.MinimumRatio` appliqué aux gG < 16 A | 1,6 | 1,6 usuel pour gG ≥ 16 A ; en dessous, courbes constructeur | moyenne |
| `ConductorProperties.HotFactor` pour l'Icc min sous fusible | 1,25 ρ0 | UTE C 15-105 : 1,25 ρ0 avec disjoncteur, 1,5 ρ0 avec fusible (Icc min plus faible) | moyenne |
| `EarthFaultProtection.cs:26` (libellé) | ≤ 32 A | ≤ 63 A prises / ≤ 32 A fixe | moyenne |

Je n'ai relevé **aucune** valeur que je pense fausse dans : les courants admissibles cuivre et aluminium A1, A2, B1, B2, C (8 tableaux × 5 colonnes × 16 lignes), B.52.14, B.52.15, B.52.16 (ligne conduits enterrés), B.52.17 lignes 1 et 2, k du tableau 43A, I2 et bandes B/C/D, calibres 60898 et gG, Icn 60898, limites 3/5/6/8 %, ρ0 UTE, majorations 1,15/1,20/1,25. Elles concordent avec mon souvenir des tableaux ; ce n'est pas une vérification contre le texte et cela ne remplace pas la relecture BE exigée. Ma confiance est plus faible sur l'aluminium et sur B.52.15/B.52.16.

Cohérence interne contrôlée par les tests existants et relue : croissance avec la section, 2 chargés ≥ 3 chargés, PRC > PVC, aluminium < cuivre à section égale (relu à l'œil sur les 8 tableaux, non testé), aucun facteur de groupement > 1, k entre 68 et 143.

## Vérifié et trouvé correct

- **Formules** (relues, puis recalculées en Python : concordance avec les valeurs attendues des tests à toutes les décimales données) :
  chute u = b(ρL/S·cos φ + λL·sin φ)Ib, b = 2 / 1, % rapporté à U0 (G20, G22) ;
  ZQ = Un²/SkQ, XQ = 0,995 ZQ, RQ = 0,1 XQ ; ZT = ukr·Un²/Sn, RT = Pkr·Un²/Sn², XT = √(ZT² − RT²) ;
  Ik3 = cmax·Un/(√3·|Z|), Ik2 = cmin·Un/(2·|Z|), Ik1 = cmin·U0/|Zboucle| (G24, G25, G27) ;
  méthode conventionnelle 0,8 U0 / (k·ρ·L·(1/Sph + 1/Sret)) (G28, G29) ;
  k²S² ≥ I²t, Smin, tmax (G30, G31) ;
  TN : Lmax = 0,8 U0·Sph / (k·ρ·(1+m)·Ia), Uc = 0,8 U0·m/(1+m) (G37, G39, G40) ; IT : facteurs √3/2 et 1/2 (G41).
  Relus sans recalcul machine (arithmétique triviale) : G13-G19, G23, G30-G32, G42-G47 ; règle Ib ≤ In ≤ Iz et I2 ≤ 1,45 Iz avec I2 = 1,45 / 1,30 / 2,1-1,9-1,6 In ; TT : RA·IΔn ≤ UL, RA max, Id, Uc.
- Unités : mm², m, Ω·mm²/m, λ en Ω/m (0,08e-3), MVA → VA, kVA → VA, sorties en mΩ (× 1e3) : conversions correctes.
- Invariant 0 < IkMin ≤ Ik3Max : vrai (cmin ≤ cmax, ρ1 ≥ ρ0, 1/2 < 1/√3), mais il ne garantit pas que IkMin soit le minimum (M1).
- Lecture conservatrice des facteurs (ligne supérieure ; < 10 °C → ligne 10 °C ; < 0,5 K·m/W → 0,5) ; hors table → `NotEvaluable` ; > 240 mm² en méthode conventionnelle → `NotEvaluable` ; t hors [0,1 ; 5] s → `NotEvaluable`.
- NaN et ±∞ rejetés à l'entrée de chaque moteur ; énumérations non définies rejetées ; priorité `NotEvaluable` > `NonCompliant` > `Compliant` (`CalcCommon.cs:59-62`) ; Icc seul et méthode conventionnelle seule → `NotEvaluable` avec valeurs.
- `Disclaimer` présent sur tout `CalcResult<T>` (propriété du record, `CalcCommon.cs:19`) ; messages formatés en fr-FR explicitement ; aucune dépendance hors BCL/Domain dans `Calc/`.
- Chaque table a une constante `Source` et un `// À VALIDER` au niveau classe ou tableau (exceptions : m7). Aucune référence de publication manifestement inventée ; les numéros cités (433.1, 434.5.1, 434.5.2, 411.5.3, § 525, § 523.6, B.52.14 à B.52.17, tableau 43A) concordent avec mon souvenir.
- Cas dorés : aucune valeur attendue ne semble copiée d'une sortie du code.

## Non vérifié

- Toutes les valeurs de tables contre le texte d'IEC 60364-5-52, IEC 60364-4-43, IEC 60898-1, IEC 60269, NF C 15-100 et UTE C 15-105 : je n'ai accès à aucun de ces textes, seulement à ma mémoire.
- Correspondance avec les lettres de sélection et facteurs K de NF C 15-100.
- Colonnes D1/D2 de l'édition 2009 et B.52.16 associé ; section minimale aluminium ; Icn > 10 kA d'IEC 60898-1 ; pouvoir de coupure gG 50 kA ; numéros de paragraphe 5.3.2 / 5.3.4 / 5.6.1 des normes produits.
- Majorations 1,15/1,20/1,25 contre le guide UTE C 15-105 (souvenir du guide Schneider seulement).
- Aucune longueur maximale publiée (tableaux UTE C 15-105 ou Schneider chapitre F) n'a été comparée : je ne les ai pas en mémoire avec une précision suffisante.
- Couverture de code (cible Domain > 90 %) non mesurée.
- Build `-warnaserror` de la solution complète non relancé (architectes actifs sur d'autres dossiers) ; seul `LammeCAD.Domain.Tests` a été compilé et exécuté, une fois, le 2026-11-12. Les sondes ont tourné contre la DLL de cette compilation.
- Critère de performance (4 000 calculs < 2 s) : seulement via le test existant, qui passe.

---

## Suites données (architecte, 2026-11-13)

Build `dotnet build LammeCAD.slnx -warnaserror` : 0 avertissement. `dotnet test tests/LammeCAD.Domain.Tests` : 510/510. Spec `docs/specs/phase-7-calc.md` corrigée (I1, I4, § 3, § 4.1, § 4.2, § 4.4, § 4.5, § 4.7, § 6, § 7). Valeurs attendues recalculées par `tests/LammeCAD.Domain.Tests/Calc/golden_recalc.py` (versionné, repris du script du relecteur) ; tous les cas restent « calcul manuel, non vérifié contre une publication ».

| Point | Suite | Test |
|---|---|---|
| M1 | Corrigé : `IkMin = Math.Min(ik2, ik1 ?? +∞)` ; spec § 4.2 corrigée (c'était la source du défaut). | G24 (transformateur seul : IkMin = Ik2min = 18 138,95 A, Ik1min = 20 945,06 A) ; G54 (10 m Cu 240/240 : IkMin = Ik2min = 16 498,94 A) ; propriété FsCheck `IkMin ≤ Ik2Min` et `≤ Ik1Min`. |
| M2 | Corrigé : `VoltageDropInput.PowerFactor` devient `required` ; cos φ, U0, ρ, λ, chute amont tracés. `CableSizingInput.Circuits` devient `int?` (nul = 1, tracé « (défaut) ») ; une hypothèse « Conditions » liste conducteur, isolant, méthode, conducteurs chargés, dispositif, θ, nombre de circuits, disposition, résistivité du sol, section minimale, avec « (défaut) ». Un, cmax, cmin (court-circuit) et U0 (TN, IT, TT, conventionnelle) tracés. | G50 (Cu 240, 200 m, 350 A, limite 3 % : 2,93 % conforme à cos φ 1, 3,81 % non conforme à 0,8) ; G56. |
| M3 | Non tranché de mémoire : facteur rendu explicite (`StandardValues.DefaultCMax = 1.10`, `DefaultCMin = 0.95`, `VoltageFactorSource`, commentaire « À VALIDER »). Défaut prudent 1,10 (majore Ik3max), 1,05 paramétrable ; tracé dans `Assumptions`. Spec § 4.2 et § 7.8. | G24 (24 252,17 A ; 23 149,80 A avec 1,05) ; G55 (24 kA : non conforme par défaut, conforme avec cmax 1,05). G25-G27 mis à jour. |
| M4 | Corrigé : `s1 = Math.Min(neutralSection, phaseSection)` + hypothèse tracée quand Sn > Sph ; spec § 4.5 corrigée. | G52 (Sph 4, SPE 4, Sn 10, Ia 200 A : Lmax = 39,76 m, 50 m non conforme). |
| m1 | Corrigé : tmax hors [0,1 ; 5] s ⇒ hypothèse « hors du domaine, valeur indicative, utiliser l'I²t constructeur » (valeur conservée). | G57. |
| m2 | Corrigé : `Guard.Output` sur toutes les sorties (chute, Ik, Id, Lmax, k²S², I²t, tmax) ⇒ `ArgumentOutOfRangeException` « résultat non fini » ; cmax/cmin bornés à [0,8 ; 1,2]. | `Implausible_inputs_are_rejected_m2_m3_m5`. |
| m3 | Corrigé : température bornée à [−50 ; 100] °C (exception). | idem. |
| m4 | Corrigé : calibre imposé hors série tabulée ⇒ hypothèse ; hypothèse 60947 ajoutée aussi quand le calibre est imposé. | G59. |
| m5 | Partiellement : noms **non** renommés (refus : API déjà consommée par l'intégration Power/SingleLine en cours, `BreakingCapacityKa` est déjà suffixé) ; documentation d'unité renforcée et rejet de l'invraisemblable : `BreakingCapacityKa` > 300 kA, `MaxShortCircuitCurrent` < Ib ou > 300 000 A. | idem. |
| m6 | Corrigé : gG aval < 16 A ⇒ non évaluable ; test « Icc aval < seuil bas amont ⇒ totale » placé avant la comparaison des bandes. | G58 (C40/C25 à 150 A : totale ; gG 10/6 : non évaluable). |
| m7 | Corrigé : `// À VALIDER` sur `InstantaneousMin/Max`, `MinimumSectionCopper/Aluminium`, `FuseGGBreakingCapacity`, `Selectivity.MinimumRatio` (+ `MinimumRatioSource`) ; test des sources complété (5 sources omises + `Confidence` + nouvelles). | `Tables_declare_their_source`. |
| m8 | Corrigé : `CurrentCarryingCapacity.Source` précise « ancienne colonne D, pas D1/D2 de 2009 » ; remarque B.52.1 remplacée par « tableau simplifié (annexe C selon le relecteur, numéro à confirmer) ». | — (texte). |
| m9 | Corrigé : libellé TN « ≤ 63 A avec socles de prise et ≤ 32 A en alimentation fixe selon IEC 60364-4-41:2005/A1:2017, à valider » ; spec § 7.10. | — (texte). |
| m10 | (a) script versionné `golden_recalc.py` ; (b) **refus motivé** : aucune publication normative n'est accessible à l'équipe, aucune valeur publiée ne peut être citée sans l'inventer ; l'en-tête des tests le déclare et la relecture BE reste exigée ; (c) G22 vérifie le verdict, G51 (chute aluminium) et G53 (Lmax aluminium) ajoutés, monotonie sur les six méthodes, propriété IkMin ajoutée, cas IT Sn ≠ Sph (G52). | G22, G51, G53, propriétés. |

Valeurs douteuses non numérotées : cmin 0,90 et ρ = 1,5 ρ0 sous fusible ajoutés à la spec § 7 (points 8 et 9) sans changement de code, faute de source vérifiable ; colonne D et section minimale aluminium restent au § 7.
