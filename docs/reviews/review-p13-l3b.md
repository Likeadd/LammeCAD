# Revue [CRITIQUE] P13 L3-b — Connecteurs (commit d9af1e3)

Relecteur indépendant (n'a pas écrit le lot). Référentiel : spec 14 § 4 (L3-b), § 2 (I7-I12), ADR-0003, ADR-0017 (§ 1 plans, § 6 connecteurs), CLAUDE.md.
Fichiers relus : `src/LammeCAD.Domain/Terminals/ConnectorMating.cs`, `src/LammeCAD.Application/Terminals/ConnectorService.cs`,
adaptateur `connector.*` de `src/LammeCAD.Domain/Verification/BuiltInAdapters.cs`, `src/LammeCAD.UI/ViewModels/MainViewModel.Connectors.cs`,
tests `ConnectorMatingTests`, `ConnectorServiceTests`, `ConnectorCommandsUiTests` (noms).

Tests exécutés (ciblés) : `LammeCAD.Domain.Tests --filter ConnectorMating` 28/28 verts ; `LammeCAD.Application.Tests --filter ConnectorService` 19/19 verts.
Tentative de casse : programme jetable (scratchpad, contre les DLL compilées, aucun fichier du dépôt modifié) — scénario M1 reproduit.

**Bilan : 0 bloquant, 1 majeur, 5 mineurs.**

Points vérifiés sans anomalie : `Mate`/`Unmate` écrivent tous les côtés en un plan, appliqué en une transaction nommée (undo/redo exacts, testés) ;
anciens partenaires et pointeurs pendants/asymétriques vers A ou B libérés ; refus A = B, absent, non connecteur, Male/Male, Female/Female sans `ChangeSet` ;
`MateMissing` après suppression (I8) ; aucune mutation hors `Transaction` ; une paire appariée ne joint pas les potentiels (testé) ;
copier/coller : `ClipboardService` ne copie que des `FolioEntity` (+ composants) — un `TerminalStrip` n'est jamais collé, donc aucun `MateId` dupliqué
par le presse-papiers ; le panneau Propriétés n'expose ni `MateId` (type `EntityId?` non affiché) ni `Kind` (champ `Fixed`).

## Bloquants

Aucun.

## Majeurs

### M1 — Plan d'appariement appliqué alors qu'un nouveau pointeur vers A/B est apparu : symétrie rompue
- `src/LammeCAD.Application/Terminals/ConnectorService.cs:92` (détection de péremption limitée à `plan.Edits`) ;
  `src/LammeCAD.Domain/Terminals/ConnectorMating.cs:123` (ensemble des connecteurs à libérer figé sur l'instantané).
- Le plan `Mate(A, B)` n'est correct que si l'ensemble des connecteurs qui désignent A ou B est celui de l'instantané. Ce « garde » ne fait pas
  partie des `Edits`, donc la comparaison `Before` ne le protège pas. ADR-0017 § 1 (« entité visée ») est respectée à la lettre mais pas l'invariant [CRITIQUE].
- Scénario reproduit (API publique) :
  1. `Create(XA)`, `Create(XB)`, `Create(XC)` ; `Apply(PlanMate(XA, XC))` ;
  2. `TerminalService.RemoveStrip(XC)` → `XA.MateId = XC` pendant (licite, I8) ;
  3. `plan = PlanMate(XA, XB)` (aucun connecteur présent ne désigne XA : pas de libération prévue) ;
  4. `Doc.Undo()` → XC revient avec `MateId = XA` (XA inchangé) ;
  5. `Apply(plan)` → accepté (`apply=2`), état final `XA↔XB` et `XC.MateId = XA` : `Check` rend `MateAsymmetric XC → XA`.
  Même effet si, entre calcul et application, un autre chemin (import, restauration partielle) crée un connecteur désignant A ou B.
- Portée : l'UI calcule et applique immédiatement (`MainViewModel.Connectors.cs:115-116`, `127-128`), donc non atteignable par les commandes
  actuelles ; mais `PlanMate`/`Apply` sont publics et la spec (I7) prévoit l'application différée d'un plan. Aucun test (Domain/Application B3)
  ne couvre « plan calculé → undo/redo/autre écriture → Apply ».
- Écart non consigné : la ligne PROGRESS L3-b ne mentionne pas la détection par état « avant » au lieu de `Revision` (I7), contrairement à L3-a (4) et L3-d.
- Correction proposée (au choix) :
  a. dans `ConnectorService.Apply`, recalculer `ConnectorMating.Mate/Unmate` sur l'état courant et refuser (`StalePlanException`) si les `Edits`
     diffèrent — nécessite de porter dans `StripEditPlan` l'opération (A, B) ; ou
  b. ajouter au plan un garde `ValueList<StripEdit>`/`ValueList<EntityId>` « connecteurs désignant A ou B à l'instantané » et vérifier en `Apply`
     que l'ensemble courant est identique ; ou
  c. plus simple, enregistrer `Revision` à `PlanMate`/`PlanUnmate` et refuser si différente (I7 littéral).
  En défense, `Apply` peut vérifier après coup (avant `Commit`) que les connecteurs touchés sont symétriques, et annuler sinon.
  Ajouter le test du scénario ci-dessus et inclure « Plan puis Undo/Redo puis Apply » dans la propriété B3 Application.

## Mineurs

### m1 — Double signalement broches dupliquées / sans nom
- `ConnectorMating.cs:185-193` + `TerminalNumbering.cs:215-217` (relayé par l'adaptateur `terminal`).
- Une broche « 1 » en double sur un connecteur produit `terminal.duplicate-number` (sur les deux broches) **et** `connector.duplicate-pin`
  (seulement la 2ᵉ occurrence) ; une broche sans nom produit `terminal.unnumbered` (info) **et** `connector.unnamed-pin` (avertissement).
  La spec dit « déjà `DuplicateNumber`, relayé » : relayer plutôt que redétecter, ou exclure les connecteurs de l'une des deux règles ;
  au minimum marquer toutes les occurrences comme `DuplicateNumber` pour cohérence.

### m2 — `MateId` sur un bornier non connecteur : ni signalé, ni effaçable
- `ConnectorMating.cs:160,167` (seuls les `Kind = Connector` sont analysés) ; `ConnectorMating.cs:136` (`Unmate` refuse un non-connecteur) ;
  `ProjectDocument.cs:369` (seul l'auto-appariement est validé).
- Fichier importé/édité : bornier `X1` (`TerminalBlock`) avec `MateId = X10` → aucune anomalie (`Check` vide), et aucune commande ne peut nettoyer
  (`Unmate(X1)` refusé ; seul `Mate(X10, …)` libère X1 par effet de bord). I8 demande que l'anomalie soit signalée.
- Correction : signaler `MateNotConnector` (ou une valeur dédiée) pour tout `TerminalStrip` non connecteur portant `MateId`, et permettre à `Unmate`
  d'effacer ce `MateId` (ou le refuser dans `ValidateElectrical`, ce qui rendrait les anciens fichiers illisibles : moins bon).

### m3 — Propriétés B3 affaiblies
- `tests/LammeCAD.Application.Tests/ConnectorServiceTests.cs:292` : `catch (InvalidOperationException)` large — avale aussi `StalePlanException`
  et toute exception de document inattendue ; la spec B3 dit « jamais d'exception ». Restreindre aux refus attendus (cible absente / plan refusé)
  et compter les autres comme échec.
- `tests/LammeCAD.Domain.Tests/Terminals/ConnectorMatingTests.cs:370` : univers composé uniquement de connecteurs ; `MateNotConnector` et la libération
  d'un bornier désignant A/B ne sont jamais tirés. `:422` : condition partielle (ne vérifie A que s'il n'est pas édité) — quasi redondante avec `:423`.

### m4 — Déterminisme (I11) non testé par FsCheck
- `ConnectorMatingTests.cs:333-339` : une seule permutation `OrderBy(Guid.NewGuid())`, non reproductible, sur un unique cas à une paire.
  I11 exige une propriété FsCheck par permutation ; inclure des connecteurs non appariés, asymétriques et des broches en double (ordre des `Unmated`, des issues).

### m5 — UI : choix du partenaire par repère et contrôle affiché
- `src/LammeCAD.UI/ViewModels/MainViewModel.Connectors.cs:113` : `others.First(o => o.Tag == chosen.Trim())` — si deux connecteurs ont le même repère
  (possible via édition en masse du `Tag`), le premier est pris en silence ; proposer des libellés uniques (repère + Id court) ou refuser l'ambiguïté.
- `MainViewModel.Connectors.cs:99` : `connector.pin.assign` affiche le contrôle `terminal` et non `connector` (un `PinWithoutCounterpart`/
  `MatedPinPotentialMismatch` causé par l'affectation n'est pas montré).

---

## Traité / non traité (correctif fix(p12/l3b))
Test écrit d'abord et vu échouer pour M1, m1, m2 ; m5 (UI) : correctif puis test.
- **M1 traité** : `StripEditPlan.Revision` rempli par `PlanMate`/`PlanUnmate`, comparé dans `ConnectorService.Apply` (`StalePlanException`), en plus de la comparaison « avant ». Test du scénario XA↔XC, suppression de XC, `PlanMate(XA, XB)`, Undo, Apply.
- **m1 traité en partie** : `connector.duplicate-pin` signale toutes les occurrences (cohérent avec `DuplicateNumber`) ; le double signalement avec la règle `terminal` est conservé (écart assumé).
- **m2 traité** : `MateNotConnector` pour un bornier non connecteur portant `MateId` ; `Unmate` l'efface.
- **m5 traité** : partenaire ambigu par repère refusé (validation du formulaire) ; `connector.pin.assign` affiche le contrôle des connecteurs.
- **Non traités** : m3, m4 (tests B3 / FsCheck), ligne PROGRESS (la détection par `Revision` est maintenant en place).
