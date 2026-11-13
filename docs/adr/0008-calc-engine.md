# ADR-0008 — Moteur de calcul câbles et protections

**Statut** : accepté · **Date** : 2026-11-12 · **Module** : [CRITIQUE] (F-11, module « Expert ») · Spec : `docs/specs/phase-7-calc.md`

## Contexte
F-11 demande le dimensionnement des câbles et protections selon NF C 15-100 / IEC 60364 et le guide UTE C 15-105. Contraintes : Domain sans dépendance (ADR-0001), aucun calcul présenté comme conforme sans test doré (CLAUDE.md), honnêteté sur les normes (tables sourcées, « À VALIDER »), pas d'accès au texte des normes pendant la rédaction, et deux autres architectes modifient `Entity`, `Power` et `SingleLine` en parallèle.

## Décisions
1. **Fonctions pures sur des valeurs, pas sur des entités.** Les moteurs (`CableSizing`, `VoltageDrop`, `ShortCircuit`, `ThermalStress`, `EarthFaultProtection`, `BreakerSelection`, `Selectivity`) sont statiques et prennent des records d'entrée. Aucune entité n'est ajoutée ; l'extraction depuis le document (circuits, tableaux) appartient à l'Application ou à `Power` (ADR-0009). Le moteur reste testable par cas dorés isolés.
2. **Résultat uniforme** `CalcResult<T>(Value, Verdict, Reasons, Assumptions)` + `Disclaimer`. Trois verdicts ; `NotEvaluable` prime sur `NonCompliant`. Un calcul sans critère (Icc seul) est `NotEvaluable` avec valeurs : on n'affiche jamais « conforme » sans règle vérifiée.
3. **Erreur d'entrée ≠ hors domaine.** NaN/∞, grandeurs négatives, énumérations inconnues : exception (bug de l'appelant, l'UI valide avant). Entrée valide hors tables (température, circuits, méthode D groupée, section > 240 mm² en méthode conventionnelle) : `NotEvaluable` avec raison. Jamais d'extrapolation.
4. **Base IEC 60364-5-52 annexe B plutôt que les tableaux NF C 15-100 (lettres de sélection, facteur K).** Les deux décrivent les mêmes phénomènes, mais l'architecte connaît plus sûrement les valeurs IEC ; la correspondance avec NF C 15-100 est listée comme non vérifiée (spec § 7). Le libellé « NF C 15-100 » n'est utilisé que pour les règles dont la valeur est connue (limites de chute de tension, annexe G).
5. **Lecture conservatrice des facteurs**, sans interpolation (ligne plus défavorable). Simple, explicable, sûre ; coût : légère sur-section possible.
6. **Méthode des impédances simplifiée** (sommation R/X, réseau RQ = 0,1 XQ, transformateur ukr/Pkr, c = 1,05/0,95, ρ0 pour max, 1,25 ρ0 pour min, Z0 = Z1 à la source) **et méthode conventionnelle** (0,8 U0, majorations 15/20/25 %) : ce sont les deux méthodes du guide UTE C 15-105 usuelles en conception BT. IEC 60909 complète (KT, c dans ZQ, impédances homopolaires) écartée : données rarement disponibles en avant-projet ; hypothèses listées dans chaque résultat.
7. **Ia fourni par l'appelant** (aidé de `TripCharacteristics.InstantaneousMax`) plutôt que déduit d'une courbe de fusible : aucune courbe temps-courant de constructeur n'est embarquée.
8. **Sélectivité = règle indicative** (rapport 1,6, bandes instantanées) toujours accompagnée de l'hypothèse « tables constructeur font foi » ; elle ne remplace pas les tables de sélectivité.
9. **Tables en code C#** (`Calc/Tables`), constantes `Source` (+ `Confidence` pour les courants admissibles), commentaire `// À VALIDER…` sur chaque tableau. Pas de fichier JSON : valeurs normatives, pas de personnalisation utilisateur à ce stade ; un jeu surchargeable viendra si un BE fournit ses propres tables.
10. **Paramètres de calibrage exposés** : ρ (chute, méthode conventionnelle, longueurs), λ, cmax/cmin, limite de chute, section minimale, chute amont. Permettent à un BE d'aligner le calcul sur sa pratique (ex. ρ1 = 0,0225 de NF C 15-100 annexe G) sans modifier les tables.

## Conséquences
- Tests dorés : 49 cas numérotés, dont les lectures de table citent IEC 60364-5-52/4-43/60898-1 et les calculs sont des **calculs manuels non vérifiés contre une publication** (déclaré dans chaque commentaire). Une relecture par un électricien/BE est un préalable à toute mention « conforme » dans l'UI et les rapports.
- L'UI doit afficher `Disclaimer`, `Reasons` et `Assumptions` avec le verdict.
- Non couverts : méthodes E/F/G, groupement enterré, harmoniques, parallèles, PE, filiation, sélectivité différentielle, temps de coupure détaillés (tableau 41.1), HTA.

## Alternatives écartées
- Tables NF C 15-100 (lettres B-F, facteurs K1-K7) : non maîtrisées de mémoire avec une confiance suffisante.
- Interpolation linéaire des facteurs : non prévue par la norme, risque d'optimisme.
- Exceptions pour le hors domaine : un hors domaine est une information métier à afficher, pas une erreur.
