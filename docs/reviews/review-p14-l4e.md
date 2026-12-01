# Revue indépendante [CRITIQUE] — P14 L4-e calques (commit 2ac16a6)

Référentiels : `docs/specs/15-projet-cartouche-blocs-calques.md` § 7, ADR-0018 § 7, ADR-0003, CLAUDE.md.
Relecteur : agent `reviewer` (n'a pas écrit le lot). Aucun code modifié.

Tests exécutés (ciblés, filtre `Layer`) : Domain 37/37, Application 12/12, Rendering 4/4, UI 8/8, Infrastructure 1/1 : tous verts.
Sonde hors dépôt (scratchpad, projet console référençant `LammeCAD.Application`) : les scénarios B1, M1, M4 et m1 ci-dessous sont **reproduits**.

**Bilan : 1 bloquant, 4 majeurs, 9 mineurs.**

---

## Bloquant

### B1 — Le contenu utilisateur peut passer sur un calque `gen.*` (ou `VC_*`) par `Delete(moveTo)` et `SetCurrent` : sortie des rapports (I15 violé) et suppression silencieuse à la régénération
- `src/LammeCAD.Domain/Layers/LayerPlans.cs:112` (`Delete` : `moveTo` validé par `t.Contains` seulement) ; `:153` (`SetCurrent` : idem) ; `src/LammeCAD.UI/ViewModels/MainViewModel.Layers.cs:126` (le formulaire de suppression propose **tous** les calques, `gen.*` et `VC_*` compris) ; `src/LammeCAD.UI/MainWindow.xaml.cs` `LayersList_DoubleClick` (double-clic sur une ligne `gen.*` = `layer.current`).
- `CheckName` refuse `VC_`/`gen.` en définition, renommage et affectation, mais pas comme **cible de réaffectation** ni comme **calque courant**, ce qui revient au même (affectation indirecte).
- Scénario reproduit : un rapport inséré crée des entités sur `gen.report.bom` ; l'utilisateur supprime « Notes » en choisissant `gen.report.bom` dans la liste → `GeneratedContent.IsGenerated(texte utilisateur) == True`. Conséquences : (1) ces entités sortent des rapports, de la nomenclature, des compteurs, de l'explorateur et de « Aller à » (prédicat unique `GeneratedContent`) : **une opération de calque change les rapports, I15 violé** ; (2) `Assign` les refuse ensuite (« contenu généré »), donc il n'y a plus de retour possible hors undo ; (3) sur un folio généré, `GeneratedFolios.Diff` (`src/LammeCAD.Domain/Terminals/GeneratedFolios.cs:98,113`) retire toute entité du calque `_layer` qui n'est pas du contenu voulu : **perte de données silencieuse** à la régénération suivante des borniers/automates/unifilaires. Même chemin avec `SetCurrent("gen.terminal...")` puis l'outil fil/texte, où chaque entité dessinée naît « générée ». `SetCurrent("VC_X")` est accepté lui aussi (reproduit).
- Correction : refuser dans `Delete` une cible `moveTo` dont le nom commence par `gen.` (ordinal) ou `VC_` (insensible à la casse) ; même refus dans `SetCurrent` ; filtrer ces noms de la liste `others` (`MainViewModel.Layers.cs:126`) ; `ToolContext.CurrentLayer` retombe sur « 0 » si le réglage lu porte un préfixe réservé (fichier externe). Tests : `Delete_refuses_generated_or_system_target`, `SetCurrent_refuses_reserved_prefixes`.

## Majeurs

### M1 — Identifiants de définition déterministes : après un renommage, le nom d'origine ne peut plus être défini ni rendu masquable
- `src/LammeCAD.Domain/Layers/LayerPlans.cs:32` (`DefinitionId = SHA-256("layer:" + NOM)`), `:55-56` (`Define`), `:76-77` (`Update` d'un calque implicite).
- `Rename` conserve l'`Id` de la définition (`d with { Name = to }`). L'`Id` dérivé de l'ancien nom reste donc occupé.
- Scénario reproduit : `Define("A")` → `Rename("A","B")` → `Define("A")` est refusé avec « le calque « A » existe déjà », alors qu'aucun calque A n'existe. Une entité ajoutée ensuite sur « A » (collage, DXF) donne un calque implicite que l'on ne peut ni masquer ni verrouiller : `Update("A", visible:false)` → « le calque « A » est incohérent ». Le panneau refuse la bascule.
- E8 ne peut pas le détecter : `tests/LammeCAD.Application.Tests/LayerServiceTests.cs:203` accepte tout refus (`if (plan.IsRefused) { ... continue; }`), ce qui rend ce test tautologique face aux refus à tort.
- Correction : garder des plans purs en dérivant l'`Id` de façon déterministe mais **libre** : `DefinitionId(name, salt)` en incrémentant `salt` tant que l'`Id` est occupé (fonction de `all`, donc toujours pure). Autre option : `Rename` = retrait de l'ancienne définition + ajout d'une définition d'`Id` `DefinitionId(to)`, en une seule transaction (undo exact conservé). Dans E8, exiger que tout refus de `Define` corresponde à un nom invalide ou déjà présent dans `LayerTable` (oracle indépendant), et ajouter le cas `Define/Rename/Define`.

### M2 — Entités masquées ou verrouillées sélectionnées par des chemins non graphiques, puis supprimables ou déplaçables
- `src/LammeCAD.UI/ViewModels/MainViewModel.cs:317` (`NavigateTo(EntityId)` : panneau Résultats, vérification, recherche), `src/LammeCAD.UI/ViewModels/MainViewModel.Reports.cs:368` (`NavigateTo(NavigationTarget)`), `src/LammeCAD.Application/Tools/PasteTool.cs:55` et `src/LammeCAD.UI/ViewModels/MainViewModel.Edit.cs:98,106` (sélection des entités collées), `src/LammeCAD.Application/Selection.cs` (`Set`/`Add`/`Toggle` ne filtrent pas).
- La purge de `Selection` n'a lieu que lors d'un changement de calque. Un `Set` direct contourne donc le verrou.
- Scénario : un fil sur le calque verrouillé « Puissance » porte une anomalie de vérification. Double-clic sur l'anomalie → fil sélectionné → `Suppr` ou glisser : le fil verrouillé est supprimé ou déplacé. Sur un calque masqué, la sélection est invisible et `Suppr` efface des entités que l'utilisateur ne voit pas. Même chose après un collage sur un calque masqué ou verrouillé (la spec ne prévoit qu'un avertissement, pas une sélection éditable).
- Spec § 7.3 : « non pointables ni sélectionnables... hors des commandes graphiques ».
- Correction : filtrer à la source, dans `Selection.Set/Add/Toggle` (via un prédicat injecté par `Attach`, par exemple `SceneIndex.IsPickable`) ou dans chaque appelant. Pour la navigation : cadrer sans sélectionner et journaliser « entité sur un calque masqué/verrouillé ». Ajouter un test UI `NavigateTo_does_not_select_locked_or_hidden`.

### M3 — E6 / I15 incomplet : seuls les potentiels sont comparés, et sur des agrégats
- `tests/LammeCAD.Application.Tests/LayerServiceTests.cs:149-164`.
- La spec E6 exige « potentiels, repères, rapport des fils et vérification identiques avec tous les calques masqués ». Le test ne compare que les `Id` de potentiels et le **nombre** d'anomalies. Il n'appelle ni le repérage, ni un rapport, ni la vérification, ni les références croisées. Une régression qui filtrerait par calque dans un rapport (B1 montre que le risque est réel via `GeneratedContent`) passerait inaperçue.
- Correction : calculer, avant puis après masquage + verrouillage de tous les calques (« 0 » compris), le résultat complet du moteur (égalité structurelle), le plan de numérotation, le rapport des fils, la vérification et les renvois croisés, puis comparer avec `Should().BeEquivalentTo`.

### M4 — Calques non conformes « tolérés » mais ingérables : la bascule du panneau lève une `ArgumentException`
- `src/LammeCAD.Application/Documents/ProjectDocument.cs:293` combiné avec `LayerPlans.cs:76` (`Update` d'un calque implicite crée une définition qui reprend le nom existant).
- Scénario reproduit : une entité lue d'un fichier ou importée sur un calque dont le nom commence par une espace (par exemple « Cotes » précédé d'une espace) ou sur `gen.report` ; masquer ce calque dans le panneau : `Apply` lève `ArgumentException` (motifs « espace en tête » / « préfixe gen. réservé »). Le plan n'est **pas** marqué refusé : l'API annonce un plan valide qui échoue à l'écriture. Rien n'est écrit (transaction annulée, message de refus côté UI), mais la spec § 7.3 dit « un nom existant non conforme lu d'un fichier est toléré ».
- Correction : dans `ProjectDocument`, n'appliquer `CheckName` qu'aux noms **nouveaux** pour le document (ni définis, ni utilisés par une `FolioEntity`). Sinon, pour ces calques, `Update` doit renvoyer un refus explicite (« renommez d'abord le calque ») au lieu d'un plan voué à l'échec. Couvrir les deux cas par un test.

## Mineurs

- **m1 — Cibles `VC_*` en réaffectation** (`LayerPlans.cs:112`) : reproduit, `Delete("C","VC_DXF")` est accepté. Corrigé avec B1.
- **m2 — Accrochage et caoutchouc sur calques masqués ou verrouillés** : `SelectTool.PointerUp` (`RubberBand`) étire un fil verrouillé quand on déplace un symbole déverrouillé ; `WireTool.cs:44` et le `Snapper` accrochent les extrémités de fils **masqués**, ce qui crée des connexions invisibles. L'écart (2) de PROGRESS mentionne `Query`, mais pas ces conséquences : à documenter dans l'aide, ou exclure les entités masquées de l'accrochage.
- **m3 — `LayoutView` ignore la visibilité** : `src/LammeCAD.Domain/Drawing/FolioDrawingBuilder.cs` exclut `LayoutView` de `onFolio` puis projette toutes les vues ; `SceneRenderer.DrawLayout` fait de même. Une vue d'implantation sur un calque masqué reste dessinée à l'écran et dans les sorties. Filtrer `LayerTable.IsVisible(v)` dans les deux boucles.
- **m4 — Aides de connectivité des entités masquées** : jonctions (écart 7, documenté) et croix « broche non connectée » (`SceneRenderer.DrawConnectivity`, non documenté) restent dessinées pour un fil ou un symbole masqué. Dans le PDF, une jonction flotte sans fil. À documenter au minimum.
- **m5 — `BlackInk` par `ReferenceEquals(_doc.Get(e.Id), e)`** (`src/LammeCAD.Rendering/SceneRenderer.cs`, section calques) : pendant un aperçu de déplacement (copies translatées), une forme colorée par calque repasse à l'encre du thème. Ce choix fragile (dépend de l'identité d'instance) serait plus sûr avec un drapeau explicite « entité du document ».
- **m6 — Performance** : `SceneRenderer.LayersFor` reconstruit `LayerTable` (O(N) sur tout le document) à **chaque** révision, donc après chaque édition, même sans `LayerDefinition` modifiée. `FolioDrawingBuilder.Build` reconstruit la table **par folio** (export PDF de F folios = O(F·N)). Le filtre de `HitTest`/`InRect` est O(1) par candidat avec un cache invalidé correctement : ce point est sans problème. Suggestion : invalider comme `SceneIndex` (changement de `LayerDefinition` seulement) et passer la table en entrée (`DrawingInputs`).
- **m7 — `LayerPlan.Revision`** : la spec dit `long`, `ProjectDocument.Revision` est `int` (`_layerRevision` aussi). C'est cohérent avec le document, mais l'écart n'est pas listé dans PROGRESS.
- **m8 — E9 faible** (`tests/LammeCAD.Rendering.Tests/LayerRenderTests.cs:131`) : le test définit un calque sans effet ; il ne recharge pas un fichier P13 et ne compare pas aux images de référence. Les images existantes inchangées couvrent en partie. Ajouter un `.vcad` P13 figé, rechargé et rendu, comparé à son PNG.
- **m9 — Hachage `ToUpperInvariant` vs comparaison `OrdinalIgnoreCase`** (`LayerPlans.cs:32`) : les deux casses ne coïncident pas pour quelques caractères Unicode, et deux noms jugés égaux pourraient produire deux `Id`. Sans conséquence aujourd'hui grâce à l'unicité vérifiée par `ProjectDocument`. Disparaît avec la correction de M1.

## Points vérifiés conformes
- Aucune mutation hors transaction : `LayerService.Apply` = 1 `Begin`/`Commit`. Contrôle de `Revision` puis contrôle entité par entité (`Before`). Refus et plan vide → aucun `ChangeSet`.
- Undo/redo exact : `LayerChange` est traduit en `Add`/`Remove`/`Update` dans la transaction, et le `ChangeSet` du document reste la vérité (ADR-0003). L'écart `LayerChange` vs `EntityChange` est **justifié** : `EntityChange` de la spec vit dans Application (`ChangeSet.cs`), le Domain ne peut pas en dépendre, et `Domain.Exchange.EntityChange` n'exprime ni insertion ni suppression. Il est documenté (PROGRESS, écart 1).
- Préfixe `gen.` refusé en définition, renommage et affectation (écart 3) : justifié, mais incomplet (voir B1).
- `Rename`/`Delete` atomiques (définition + entités + `layers.current` dans un même plan) ; « 0 » ni renommable ni supprimable ; casse ignorée ; refus de fusion.
- Compatibilité ascendante : aucune définition → `HasEffect == false` → rendu et pointage identiques à P13 ; `layers.current = "0"` retire la clé. Octets inchangés (test de persistance).
- `SceneIndex` : cache invalidé sur `Load` et sur changement de `LayerDefinition`. `Selection` purgée lors d'un masquage, d'un verrouillage ou d'une réaffectation. Tout sélectionner et inverser filtrés.
- Aucun filtre de calque dans `PotentialEngine` ni dans le Domain électrique (I15 côté moteur).
- Outils fil, symbole, formes et texte : `Layer = ToolContext.CurrentLayer` (E10 vert).

## Traité / non traité (commit « fix(p13): corrige les défauts des revues L4-a/b et L4-e »)

- **Traités** : B1 (`LayerTable.IsReserved` ; `Delete` et `SetCurrent` refusent `gen.*`/`VC_*`, liste de réaffectation filtrée, `ToolContext.CurrentLayer` retombe sur « 0 ») ; M1 (identifiant de définition à sel, fonction pure de la liste ; E8 avec oracle indépendant + cas Define/Rename/Define ; renommage sans changement parasite) ; M2 (`Selection.Set/Add/Toggle` filtrent les calques masqués ou verrouillés, quelle que soit la source) ; M3 (E6 compare potentiels, repérage, rapport des fils, erreurs, vérification et renvois croisés) ; M4 (nom non conforme déjà utilisé par une entité toléré par `ProjectDocument` : masquer/verrouiller OK, nouvelle définition non conforme toujours refusée) ; m1 ; m4 et m7 (documentés dans PROGRESS).
- **Non traités** : m2 (documenté seulement), m3, m5, m6, m8, m9.
