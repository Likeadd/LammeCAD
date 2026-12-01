# Revue [CRITIQUE] P13 — L3-a borniers (368caec), L3-c câbles (c27f773), L3-d automates (a29c711)

Relecteur indépendant (n'a écrit aucun des lots). Référentiel : spec 14, ADR-0003, ADR-0017, CLAUDE.md.
Périmètre lu : Domain/Application des trois lots (plans, rapports, services, validation `ProjectDocument`), tests Domain/Application associés, appels UI qui déclenchent les plans.
Aucun code modifié.

## Vérifications exécutées
- Tests ciblés, sans reconstruction (`--no-build`, binaires existants du 21/11 09:09, un autre agent travaille en parallèle) :
  Domain (TerminalEditPlan, TerminalStripReport, TerminalCoherence, ConnectorModel, CableAssignment, ConductorList, PlcAddressMap, PlcEditPlan) **57/57 verts** ;
  Application (TerminalCommands, CableAssignmentService, PlcCommands) **22/22 verts**.
- Sondes hors dépôt (console de travail liée à `LammeCAD.Domain.dll`) pour essayer de casser les plans : résultats cités ci-dessous (M1, m1, m2, m3, m8).

## Synthèse
| Sévérité | Nombre |
|---|---|
| Bloquant | 0 |
| Majeur | 2 |
| Mineur | 14 |

Points de la spec § 7 vérifiés et tenus : `Order` réécrit sans perte de l'ordre relatif (`TerminalOrderPlan.Move`, test A4 à plusieurs bornes) ; ponts et cavaliers n'écrivent que des `Terminal` (aucun potentiel) ; `Plan(strips)` ≡ plan filtré (FsCheck A5) ; jamais d'âme vert-jaune pour un potentiel non PE, que l'âme soit choisie automatiquement ou explicitement ; refus intégral ; idempotence (C5) ; `Ranges` produit par `Run` (même routine que `Plan`) ; aucune adresse verrouillée réécrite (`Run` conserve `Locked`, `EditPoint` ne touche que la voie visée) ; recouvrements et collisions signalés, pas corrigés. Toutes les écritures passent par une transaction nommée unique (`TerminalService.Apply`, `CableService.Write`, `PlcService.Apply`) ; aucun `Begin`/`Update` dans les ViewModels des lots ; undo/redo testés pour chaque commande (aides `OneStep`).

---

## Majeurs

### M1 — `BridgePlan.Add` refusé à tort à cause d'un pont invalide homonyme dans un AUTRE bornier
`src/LammeCAD.Domain/Terminals/TerminalEditPlans.cs:111`
```csharp
var invalid = plan.Issues.Where(i => i.Kind == TerminalIssueKind.InvalidBridge && i.Detail.Contains($"« {name} »", StringComparison.Ordinal))
```
`plan.Issues` vient de `TerminalNumbering.Check` sur **tout le projet**, mais le label par défaut est choisi parmi les labels du **seul** bornier visé (`FreeLabel(existing, "P1")`). Le filtre texte retient donc les anomalies de n'importe quel bornier.
Scénario reproduit : X2 contient un pont « P1 » orphelin (une seule borne : cas courant après suppression d'une borne, ou après `terminal.bridge` à label vide sur une partie du pont, voir m7). Dans X1, `terminal.bridge.add` sur X1:1-2 sans label → label « P1 » choisi → **refus** « X2 « P1 » : une seule borne ». Tant que X2 n'est pas corrigé, aucun pont par défaut ne peut être ajouté dans un autre bornier. Le même problème touche un label explicite.
Correction : ne retenir que les `InvalidBridge` dont `Subject` est une borne du bornier visé (ou rejouer `CheckBridges` sur les seules bornes de ce bornier), et identifier le label par le dictionnaire `Bridges(...)` plutôt que par `Detail.Contains`. Ajouter le test « pont orphelin P1 dans X2 → ajout de P1 dans X1 accepté ».

### M2 — Contrat « plan périmé » (I7) : les refus qui dépendent d'entités NON modifiées ne sont pas protégés
`src/LammeCAD.Application/Terminals/TerminalService.cs` (`Apply` : comparaison `Before` des seules bornes éditées) ; `src/LammeCAD.Application/Cables/CableService.cs` (`Write` : comparaison de `Wire` des seules âmes éditées) ; `src/LammeCAD.Application/Plc/PlcService.cs` (`Apply`).
La spec I7 demande le refus si `Revision` a changé ; ADR-0017 § 1 l'a remplacé par « une entité visée n'est plus égale à son état avant » (écart consigné dans PROGRESS pour L3-a et L3-d, **pas pour L3-c**). Or plusieurs refus dépendent d'entités que le plan ne modifie pas, donc ne contrôle pas à l'application :
- deux `PlanAssignPoint` calculés pour deux voies différentes vers le même symbole, puis appliqués à la suite → les deux passent → `SymbolLinkedTwice` ;
- deux `PlanEditPoint` qui verrouillent « %IX0.0 » sur deux voies du même automate, puis appliqués → deux adresses **verrouillées** identiques (exactement ce que la règle d'adresse manuelle doit refuser, I3) ;
- `PlanAssign(W1, fil a)` et `PlanAssign(W2, fil a)` calculés puis appliqués → le fil `a` sur deux câbles (`CoreAssignedTwice`) sans confirmation ;
- `BridgePlan.Add` (X1:4-5) calculé, puis un autre pont posé sur X1:3-6 (bornes non éditées par le premier plan) → application → ponts chevauchants ;
- `MoveModule` calculé, puis une autre carte posée sur le même emplacement → deux cartes au même (rack, slot).

L'UI actuelle recalcule le plan juste avant de l'appliquer (dialogue modal) : rien n'est atteignable par les commandes aujourd'hui. La faille est dans le contrat public des services (scripts, CLI, futures commandes par lot) de modules [CRITIQUE].
Correction : garder la comparaison « avant » ET ajouter la `Revision` au plan (champ rempli par le service au calcul, comparé dans `Apply`) ; à défaut, recalculer le plan dans `Apply` et refuser s'il diffère. Ajouter un test par service : « plan calculé, une AUTRE entité modifiée, application → `StalePlanException` ». Consigner l'écart L3-c dans PROGRESS, ou l'aligner.

---

## Mineurs

**m1 — `NeedsConfirmation = true` alors que la confirmation sera de toute façon refusée.** `src/LammeCAD.Domain/Cables/CableAssignment.cs:118` et `:133`. Le contrôle du nombre d'âmes n'est fait que si `refusals.Count == 0` ; avec un conflit d'autre câble il est sauté et `NeedsConfirmation` vaut vrai. Reproduit : W1 a 1 âme, fils a (sur W2) et b → question « libérer W2.1 ? », l'utilisateur confirme → second refus « 2 nécessaire(s) / 1 libre(s) ». Correction : contrôler la capacité indépendamment des conflits, et ne poser `NeedsConfirmation` que si le plan confirmé serait accepté.

**m2 — PE affecté explicitement à une âme non vert-jaune accepté.** `CableAssignment.cs:113` ne refuse que « vert-jaune pour non PE ». Reproduit : PE → âme BU explicite = accepté, seul `ProtectiveCoreMissing` dans `Issues`. La spec ne traite que le mode automatique ; l'identification du PE par le vert-jaune est une convention normative (À VALIDER). Proposition : refus symétrique (ou `force` explicite listé), avec un test.

**m3 — Âme d'indice > `CoreCount` (ou indice en double) utilisable par l'affectation mais absente de la liste de conducteurs.** `CableAssignment.cs:50` prend toutes les âmes du câble ; `ConductorList.cs:44-49` ne liste que 1…`CoreCount` et la première âme de chaque indice. Reproduit : câble 1 âme (occupée) + âme d'indice 9 libre → le fil va sur l'âme 9, invisible dans `cable.conductors.report`. Correction : n'offrir que les âmes d'indice 1…`CoreCount` (premier `Id` par indice), ou les lister en anomalie.

**m4 — `releaseOtherCables` + `wholePotential` libère des tronçons légitimes d'un autre câble.** `CableAssignment.cs:62-66` et `:85-88`. Avec « tout le potentiel », tous les fils du potentiel entrent dans le groupe ; un autre câble qui porte un autre tronçon du même potentiel (potentiel passant par deux câbles successifs) est compté en conflit, et la confirmation le libère. Proposition : ne compter en conflit que les fils sélectionnés, ou préciser dans le message qu'il s'agit d'un tronçon non sélectionné.

**m5 — `BuildCableList` et `ConductorList` ne comptent pas les âmes utilisées de la même façon.** `src/LammeCAD.Application/Cables/CableService.cs` (`BuildCableList` : `k.Wire != null`) contre `ConductorList.cs:58` (fil présent dans le document). Une âme pointant vers un fil supprimé est « utilisée » dans un rapport et « réserve » dans l'autre. Aligner sur `ConductorList`.

**m6 — `cable.assign-cores` (`AssignWires`) contourne toutes les règles L3-c.** `CableService.cs:90-101` : écrase par indice des âmes déjà affectées, peut mettre un fil non PE sur l'âme vert-jaune et le même fil sur deux câbles, sans refus. Écart consigné (sémantique conservée), mais c'est le chemin « affectation écrasant une âme » encore exposé au menu. Proposition : au minimum, confirmation si une âme occupée est écrasée et `CableCheck` affiché après l'opération ; à terme, passage par `CableAssignment.Plan` en mode `Explicit`.

**m7 — `SetBridge` à label vide reste une écriture directe hors plan et laisse des ponts orphelins.** `src/LammeCAD.Application/Terminals/TerminalService.cs:167-178`. Retirer le pont d'une partie des bornes d'un pont de 2 laisse un label sur une seule borne (`InvalidBridge`), ce qui alimente M1. Proposition : retrait par `BridgePlan.Remove` (label entier), ou refus d'un retrait partiel laissant moins de 2 bornes.

**m8 — Cavalier accepté sur une borne de réserve, sans avertissement.** `TerminalEditPlans.cs:130-164` (reproduit). Le pont refuse la réserve (§ 3.3) ; le cavalier, liaison filaire physique, ne la signale même pas. Proposition : avertissement dans `Issues` (ou refus, à décider), avec un test.

**m9 — `terminal.bridge` à label explicite ne permet plus d'étendre un pont existant.** `src/LammeCAD.UI/ViewModels/MainViewModel.Electrical.cs:203-204` → `BridgePlan.Add` refuse « existe déjà » et « déjà dans le pont ». Imposé par la spec, mais aucune commande d'extension ne le remplace : il faut retirer le pont puis le recréer. À consigner dans PROGRESS/PARITY, ou ajouter une extension par plan.

**m10 — Plan de bornes : `Distinct` sur les cibles jointes.** `src/LammeCAD.Domain/Terminals/TerminalStripReport.cs:49`. La spec demande « cibles multiples jointes par « ; » dans l'ordre du rapport » ; `Distinct` fusionne deux raccordements identiques (deux fils vers la même broche) et masque un double raccordement. Garder les doublons, ou documenter.

**m11 — Carte d'adresses : capacité, première et dernière adresse recalculées hors de `Run`.** `src/LammeCAD.Domain/Plc/PlcAddressMap.cs:57-59` (copie de la formule de capacité de `PlcAddressing.cs:149-151`), `:84-100` (copie de la formule d'octet de `PlcAddressing.cs:172-174`), `:65` (prédicat de recouvrement propre). Les plages viennent bien de `Run`, mais les colonnes dépendent d'une seconde copie de l'algorithme, que D6 ne compare pas (il contrôle seulement la plage, avec une tolérance `slack` sur `{N}` analogique). Proposition : exposer depuis `Run` (dans `ModuleRange`) capacité et bornes d'adresse, ou propriété FsCheck comparant `FirstAddress`/`LastAddress` aux adresses min/max produites par `Plan`.

**m12 — Adresse périmée signalée avec le type `Unaddressed`.** `src/LammeCAD.Domain/Plc/PlcEditPlans.cs:58`. Écart consigné, mais un consommateur qui filtre sur `Unaddressed` (panneau, compteurs) affichera « non adressée » pour une voie qui a une adresse. Proposition : valeur `StaleAddress` (titre et gravité dans `BuiltInAdapters`).

**m13 — Collision d'adresse verrouillée comparée en sensible à la casse.** `PlcEditPlans.cs:102` (`StringComparison.Ordinal`) : « %ix0.0 » est accepté alors que « %IX0.0 » est verrouillé sur une autre voie, soit la même adresse physique dans la plupart des notations. Cohérent avec `DuplicateAddress` (ordinal aussi), donc ni refusé ni signalé. Proposition : comparer après normalisation aux deux endroits, ou signaler `InvalidAddressFormat` quand la casse diffère du gabarit.

**m14 — Tests manquants ou faibles.**
- Aucun test pour M1 (pont orphelin homonyme dans un autre bornier) ni pour M2 (entité non visée modifiée entre plan et application).
- Pas de test « PE explicite sur âme non vert-jaune » (m2), « âme hors 1…CoreCount » (m3), « NeedsConfirmation puis refus » (m1), « cavalier sur réserve » (m8).
- `A9_plans_are_invariant_under_permutation_of_the_entities` repose sur un seul mélange `Guid.NewGuid()` (non reproductible) au lieu d'une propriété FsCheck à graine comme le demande I11.
- D6 : tolérance `slack` sur les gabarits `{N}` analogiques ; la propriété ne contrôle pas les adresses affichées par la carte (m11).
- Tests lancés sur des binaires existants non reconstruits (contrainte de parallélisme) : à relancer après le build qui suivra L3-b.

---

## Vérifié, conforme
- I8 : `MateId` vers une cible absente toléré ; auto-appariement et `Gender` hors connecteur refusés par `ValidateWhole` ; `Jumper` ≤ 64 caractères sans caractère de contrôle (test A8).
- I9 : mentions « À VALIDER » présentes (`ConnectorGender`, `TerminalCoherence`, `CableAssignment`, notation PLC) ; aucune règle présentée comme conforme.
- I12 : bornes de sélection (`CheckCount`, `MaxWires`) et de texte (`MaxText`, `MaxAddress`, labels 64) ; les exceptions remontent au gestionnaire générique des commandes. `explicitCores` n'est pas borné en taille (sans effet notable : entrées ignorées hors fils sélectionnés).
- Undo/redo : une étape nommée par commande ; undo ≡ état initial et redo testés dans les trois lots (ADR-0003).

---

## Traité / non traité (correctif fix(p12/l3))
Chaque défaut traité : test écrit d'abord, vu échouer, puis correctif.
- **M1 traité** : `BridgePlan.Add` ne retient que les `InvalidBridge` dont le sujet est une borne (ou le bornier) visé. Test `Review_M1_*`.
- **M2 traité** : les plans (`TerminalEditPlan`, `CableAssignmentPlan`, `PlcEditPlan`) portent `Revision` (remplie par le service au calcul) ; `Apply`/`Write` refusent (`StalePlanException`) si la révision du document a changé, en plus de la comparaison « avant » des entités visées (plan pur sans révision : comportement inchangé). Tests `L3ReviewFixesTests` (un par service). Conséquence : tout plan doit être recalculé après toute modification du document (l'UI le fait déjà).
- **m1 traité** (capacité contrôlée même avec conflit : `NeedsConfirmation` faux si la confirmation serait refusée), **m2 traité** (PE explicite sur âme non vert-jaune refusé ; l'ancien test qui l'acceptait est inversé), **m3 traité** (âmes offertes = indices 1…CoreCount, première par indice, comme `ConductorList`).
- **Non traités** : m4, m5, m6 (`AssignWires` hors plan : sémantique conservée), m7 (`SetBridge` à label vide : comportement conservé, utilisé par l'UI et les tests), m8, m9, m10, m11 (carte d'adresses hors `Run` : non trivial), m12, m13, m14 (hors tests ajoutés ci-dessus).
