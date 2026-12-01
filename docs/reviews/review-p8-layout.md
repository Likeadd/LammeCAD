# Revue indépendante P8 — implantation d'armoire (F-12)

Relecteur : agent `reviewer` (n'a écrit aucun des fichiers relus). Date : 2026-11-17.
Périmètre : `Domain/Entities/LayoutEntities.cs`, `Domain/Layout/**`, `Application/Layout/**`, `Application/Tools/LayoutPlaceTool.cs`, extensions `SelectTool.cs`, `SceneIndex.cs`, `SceneRenderer.cs`, `EntityEdit.cs`, `ProjectDocument.cs`, `Infrastructure/Export/LayoutExport.cs`, `Domain/Reports/Bom.cs` et `Domain/Catalog/ProjectArticles.cs` [CRITIQUE], tests `Domain.Tests/Layout/**`, `tests/_shared/LayoutKit.cs`, image de référence G5.

Tests exécutés : `dotnet test tests/LammeCAD.Domain.Tests --filter Layout` → 79/79 ; `dotnet test tests/LammeCAD.Application.Tests --filter Layout` → 86/86.
Sondes jetables : `artifacts/review-p8/probe/Program.cs` (console, DLL Debug copiées ; sections A à J citées ci-dessous). Aucun fichier de `src/` ni `tests/` modifié.

Bilan : **0 bloquant, 4 majeurs, 10 mineurs.**

---

## Bloquant

Aucun. Le module [CRITIQUE] « nomenclature » ne change pas le comportement P6/P7 pour un projet sans armoire (voir « Vérifié »). L'intégrité du document et l'undo/redo de la suppression d'armoire sont exacts.

---

## Majeur

### M1 — Sélection par fenêtre puis glisser : la vue ET ses éléments sont déplacés, les positions réelles (mm de face) sont modifiées
- **Fichier** : `src/LammeCAD.Application/Tools/SelectTool.cs:74-76` (translation de toute `FolioEntity` sélectionnée, dont `LayoutView`) puis `:110-121` (`MoveLayout` convertit le même delta papier en delta de face pour les `LayoutItem`/`LayoutDimension`).
- **Scénario reproductible** (sonde A) : projet G2 + vue du fond 1:5 en (20 ; 20). Sélection par fenêtre de (10 ; 10) à (200 ; 200) → 10 Id dont la vue et Q1. Glisser de +10 mm papier en X. Résultat : `LayoutView.Origin` (20 ; 20) → (30 ; 20) **et** Q1 (512 ; 300) → (562 ; 300) mm de face. À l'écran Q1 se déplace de 20 mm papier (2 × le geste) et, surtout, toute l'implantation réelle est décalée de 50 mm dans l'armoire : Q1 passe de 12 à 62 mm hors plaque, les autres éléments peuvent sortir de la face. L'utilisateur voulait déplacer le dessin sur le folio ; il a modifié la vérité géométrique (ADR-0010 § 1 : la vue n'est qu'une présentation). Annulable, mais silencieux.
- **Correction proposée** : dans `PointerUp`, si une `LayoutView` du folio est dans la sélection, exclure de `MoveLayout` les éléments et cotes portés par cette vue (vue de `C.Index.LayoutViewOf(folio, id)` sélectionnée) : déplacer la vue suffit à déplacer leur image. Même règle dans l'aperçu (`Preview`, `SelectTool.cs:197-202`). Test : fenêtre englobant vue + éléments, glisser, `LayoutItem` inchangés, `Origin` déplacée.

### M2 — Cible d'un équipement implicite (symboles sans `Component`) = Id d'un symbole : lien fantôme ou réaffecté à un autre équipement
- **Fichiers** : `src/LammeCAD.Domain/Layout/LayoutContext.cs:180` (« À placer » propose `Target = d.Id`), `src/LammeCAD.Domain/Tagging/Devices.cs:89` (`Device.Id` = plus petit Id de symbole membre en l'absence de composant), `LayoutContext.cs:133` (résolution par `DeviceOf(symbole)`).
- **Scénario reproductible** (sonde B) : deux symboles `k.coil` repérés K1, Id 0x32 et 0x3C, sans composant. « À placer » propose K1 avec `Target` = 0x32 ; on le place (aucune anomalie). (1) Suppression du symbole 0x32 (K1 existe toujours par 0x3C) → `MissingTarget`, K1 réapparaît dans « À placer » et sera compté `Unplaced` si sa localisation vaut celle de l'armoire. (2) Variante : renommer le symbole 0x32 en K9 → l'élément placé représente désormais **K9**, K1 est « à placer ». Dans les deux cas l'implantation perd ou change d'identité sans que l'utilisateur ait touché à l'armoire. Le cas « symboles sans composant » est le cas courant (outil d'insertion P2/P4).
- **Correction proposée** (la 1re est la plus sûre) : (a) `PlaceItem` sur un équipement sans composant crée un `Component` (repère, article repris de l'ancre) et y rattache les symboles dans la **même** transaction, puis cible le composant ; (b) à défaut, la suppression d'un symbole cible d'un `LayoutItem` reporte la cible sur un autre membre restant du même équipement dans la même transaction, et le renommage d'un symbole cible le signale. Ajouter les deux scénarios en tests Application.

### M3 — Quantité « au mètre » : la liste d'implantation et la nomenclature divergent (arrondi et multiplicateur)
- **Fichiers** : `src/LammeCAD.Domain/Layout/LayoutTable.cs:48` (`LayoutText.Fixed(Width / 1000, 3)` en `double`, arrondi `AwayFromZero`, premier article seulement, multiplicateur `n*` ignoré) contre `src/LammeCAD.Domain/Reports/Bom.cs:94` et `:157` (`Math.Round((decimal)l, 3)`, arrondi bancaire, × quantité d'entrée).
- **Scénario reproductible** (sonde C, article `DEMO-RAIL-TS35` au mètre) :

  | Rail | Liste d'implantation | Nomenclature |
  |---|---|---|
  | L = 1 234,5 mm | 1,235 m | 1,234 |
  | L = 1 000,5 mm | 1,001 m | 1,000 |
  | L = 2,5 mm | 0,003 m | 0,002 |
  | L = 1 000 mm, article « 2*DEMO-RAIL-TS35 » | 1,000 m | 2 |

  Les deux exports (G4 et G6) d'un même projet donnent des métrages différents ; le cas `2*` est un facteur 2.
- **Correction proposée** : une seule fonction Domain (p. ex. `BomBuilder.MetreQuantity(double lengthMm)`) utilisée par les deux, avec une règle d'arrondi écrite (ADR-0010 § 4 dit « arrondie au mm » : `Math.Round((decimal)mm, 0, AwayFromZero) / 1000`), et la cellule Quantité calculée comme la somme des entrées au mètre × leur quantité. Test doré croisé : pour chaque rail ou goulotte, cellule de la table = quantité de l'occurrence de nomenclature.

### M4 — Aucune commande pour créer une vue d'une armoire existante : armoire orpheline après suppression de ses vues ou de son folio
- **Fichiers** : `src/LammeCAD.Application/Layout/LayoutCommands.cs:68-90` (seul `PlaceEnclosure` crée des vues, avec une armoire neuve) ; `src/LammeCAD.UI/ViewModels/MainViewModel.Layout.cs:56-70` (aucune commande `layout.view.*`) ; `MainViewModel.Commands.cs:40-42` (`edit.select.all` sélectionne les `LayoutView`, `edit.delete` les supprime).
- **Scénario reproductible** : folio d'implantation, Ctrl+A puis Suppr (ou suppression du folio : `RemoveCascade(folio)` supprime les vues, comportement voulu). L'armoire, ses rails et appareils restent dans le projet, la nomenclature et les contrôles, mais ne peuvent plus être affichés, déplacés ni complétés (`layout.component.place` exige une vue sur le folio actif) ; seule l'annulation les rend visibles. La promesse de l'ADR-0010 § 1 (« supprimer une vue ou son folio ne perd aucun placement ; plusieurs vues d'une même face sont permises ») n'est pas atteignable depuis l'interface.
- **Correction proposée** : `LayoutCommands.AddView(enclosure, face, folio, origin, scale?)` (échelle par `ChooseScale` si nulle) + commande `layout.view.place` (registre, menu, liste des armoires de `LayoutWindow`). Test : suppression du folio puis `AddView` → mêmes `LayoutItem`, projection identique.

---

## Mineur

### m1 — Balayage sur X seul : O(n²) caché pour des éléments empilés en colonne
- `src/LammeCAD.Domain/Layout/LayoutChecker.cs:205-218`. Sonde D : 2 000 accessoires 500 × 15 mm empilés verticalement (même X, aucun chevauchement, aucune anomalie) → **431 ms** par `Check` (Debug), contre 200 ms exigés ; le test de performance (`LayoutCheckerTests.cs:340-361`) n'utilise qu'une grille 50 × 40 favorable au balayage. Correction : balayer sur l'axe de plus grande étendue (choix par face), ou `QuadTree`/grille uniforme, et ajouter le cas « colonne » au test de performance. (2 000 éléments tous chevauchants : 1,7 s et 558 247 anomalies ; c'est le terme k, acceptable, mais le panneau Résultats devrait plafonner l'affichage.)

### m2 — Rotation : quatre quarts de tour ne rendent pas l'élément identique
- `src/LammeCAD.Application/Layout/LayoutCommands.cs:229-232`. Sonde E : accessoire 33,3 × 17,7 en (0,1 ; 0,7) → après 4 rotations (0,10000000000000142 ; 0,6999999999999993). L'invariant 8 (« rendent l'élément d'origine ») n'est vrai qu'à 1e-9 près ; le test (`LayoutCommandsTests.cs:427`) a été écrit avec cette tolérance. Pas de dérive cumulée (404 rotations = 4). Correction : position = `Position + ((W − H)/2 ; (H − W)/2)` arrondie au nm, ou documenter la tolérance dans la spec.

### m3 — G5 : la tolérance de comparaison ne détecte pas la perte de la majeure partie du dessin
- `tests/LammeCAD.Rendering.Tests/LayoutRenderTests.cs:104-110`. Image 840 × 594 à 2 px/mm : 0,5 % = 2 495 pixels, alors que la vue entière ne compte qu'environ 3 864 pixels d'encre (mesure sur la référence). La hachure du rail ou les cadres de Q2 à Q6 pourraient disparaître sans faire échouer la comparaison ; seuls le contour, Q7 et Q1 sont contrôlés ponctuellement. Correction : comparer sur le rectangle de la vue (cotes comprises), rendre à 8 px/mm, ou exprimer la tolérance en fraction des pixels d'encre de la référence ; ajouter un contrôle ponctuel sur la hachure.
- **Validation à la main de la référence** (`tests/LammeCAD.Rendering.Tests/references/layout-g2-plate-1-5.png`, générée par `LAMMECAD_UPDATE_REFERENCES`) : contrôlée visuellement : rail haché à y = 40 mm papier, Q1 à cheval sur le bord droit de la plaque, Q5 à 2 mm du bord gauche, Q6 en couleur d'anomalie et Q7 en encre sur le rail, Q8 hors de l'axe, Q2/Q3 se chevauchent, Q3/Q4 rapprochés, contour 110 × 150 mm papier : conforme à G2. Défaut de la fixture : l'origine (20 ; 20) (`LayoutRenderTests.cs:38`) place les cotes hors-tout (8 mm hors de la face) **sur** les bandeaux de repérage du cadre ; la référence fige un dessin où « 550 » chevauche les numéros de colonnes. Utiliser l'origine de `PlaceEnclosure` (cadre intérieur + 12 mm) et régénérer.

### m4 — Test qui ne teste pas ce qu'il annonce (rendu après changement de catalogue)
- `tests/LammeCAD.Rendering.Tests/LayoutRenderTests.cs:180-192` : le nom promet que « le rendu suit un changement de cible sans transaction », mais après `InvalidateCatalog` seul `Png().Should().NotBeEmpty()` est vérifié, et le catalogue n'a pas changé. Correction : fournir un catalogue où `DEMO-NOSIZE` a des dimensions, invalider, vérifier que le marqueur « ? » a disparu et que le cadre réel est dessiné.

### m5 — Propriété « balayage = O(n²) » limitée aux accessoires
- `tests/LammeCAD.Domain.Tests/Layout/LayoutCheckerTests.cs:316-331` : 200 accessoires, aucun rail ni `MountedOn` ; les exclusions (élément ↔ son rail, même rail) ne sont pas exercées. Le visiteur est partagé, le risque est faible, mais la propriété ne couvre que la condition d'arrêt. Correction : réutiliser `LayoutScenario.Make` (rails, montages, rotations) avec n = 200.

### m6 — Coordonnées de `LayoutDimension` et `LayoutView.Origin` non bornées
- `src/LammeCAD.Domain/Entities/LayoutEntities.cs:136` et `:153` : seulement « fini », alors que `LayoutItem.Position` est bornée à 10⁶. Sonde I : cote forgée Start (1e308 ; 0), End (−1e308 ; 0) acceptée au chargement ; la longueur déborde (∞), la zone de sélection mesure 4e307 mm et capte tout clic proche de y = 20 sur le folio. Correction : `LayoutLimits.Point(..., MaxCoordinate)` pour `Start`, `End` et `Origin` (spec § 2 à compléter), test de refus au chargement.

### m7 — Articles au mètre dans la liste d'articles d'un appareil : largeur aberrante
- `src/LammeCAD.Domain/Layout/LayoutSizes.cs:75-81` : une entrée « 0.5*CABLE » d'article au mètre de `Size.Width` = 1 000 donne `Ceiling(0,5) × 1 000` = 1 000 mm de largeur d'appareil, sans anomalie. Correction : ignorer les entrées `Unit == Meter` (comme les accessoires) ou rendre `Unknown` avec la référence en cause.

### m8 — Messages et cas dégradés de la nomenclature pour les éléments propres
- `src/LammeCAD.Domain/Reports/Bom.cs:93-94` : pour un rail hors bornes (liste forgée passée directement à `BomBuilder`), l'erreur dit « longueur de câble hors bornes » ; une longueur NaN ou négative donne silencieusement une quantité 0 sans erreur. Le document refuse ces valeurs, donc pas d'impact en usage normal. Correction : libellé selon la source et erreur explicite pour une longueur non finie ou ≤ 0 d'un élément propre.

### m9 — Deux vues d'une même face sur un folio : seule la première est interactive
- `src/LammeCAD.Application/Scene/SceneIndex.cs:131-133` (décision du builder 9) : les éléments de la seconde vue sont dessinés mais ni sélectionnables ni déplaçables, sans indication. Acceptable en P8 si noté dans `docs/PROGRESS.md` ; sinon indexer `(folio, vue, source)`.

### m10 — Reconstructions et culling
- `src/LammeCAD.Application/Scene/SceneIndex.cs:84` et `:112` : tout changement d'un `SymbolInstance`/`Component`/`Terminal` (simple déplacement de symbole sur un folio de schéma) reconstruit le `LayoutContext` et toutes les projections dès qu'une vue existe. Correction : ne reconstruire que si l'Id modifié est une cible (ou membre d'un équipement cible) d'un `LayoutItem`.
- `src/LammeCAD.Rendering/SceneRenderer.cs:550` : la vue est écartée si sa face (+20 mm) est hors champ, alors qu'un élément `OutsideFace` ou une cote à grand décalage peut être visible au-delà. Correction : culling sur l'enveloppe des `Hits` de la vue.

---

## Vérifié et trouvé correct

- **Nomenclature [CRITIQUE], rétrocompatibilité P6/P7** : le diff de `Bom.cs` se limite à l'extraction de `TerminalArticleText` (même expression) et à deux boucles nouvelles, insérées avant le tri final (`Bom.cs:164`) : l'ordre des occurrences reste indépendant de l'entrée ; un projet sans `Enclosure`/`LayoutItem` produit exactement les mêmes occurrences. Sonde J : G2 sans implantation et G2 avec ses 8 éléments ciblés → `BomComparer` vide, ligne `DEMO-CT-45` = 8. Un élément ciblé ne produit aucune occurrence (`Bom.cs:155`) ; `ProjectArticleRefs` ne lit/écrit `LayoutItem.ArticleRef` que si `Target` est nul, et `LayoutItem.Error()` interdit `ArticleRef` sur un élément ciblé : pas de double comptage. Accessoires d'article : un niveau. Longueur bornée par `Size.Width ≤ 10⁵` mm (100 m) : aucun débordement.
- **Intégrité du document** : les 4 entités sont validées à l'ajout, à la mise à jour et au chargement (`ProjectDocument.cs:398-412`, chargement en deux passes donc indépendant de l'ordre) ; `Remove(enclosure)` refusé avec enfants ; `RemoveCascade(enclosure)` supprime éléments, vues et cotes ; `RemoveCascade(folio)` ne touche pas aux `LayoutItem` ; changement de folio d'une vue refusé (règle `FolioEntity`). Discriminants JSON ajoutés en fin de liste : un `.vcad` P7 se charge inchangé.
- **Undo/redo** (sonde F) : suppression d'une armoire G2 avec vue et cote → 0 entité d'implantation restante, composants intacts ; `Undo` rend l'état exact, `Redo` aussi. Refus d'un `Move` hors bornes (sonde G, delta 2·10⁶) : `ArgumentException`, aucune étape d'annulation, aucune transaction ouverte, rail et appareils posés inchangés. La propriété FsCheck d'undo couvre placer/déplacer/tourner/monter/démonter/supprimer/rail/cote/accessoire.
- **`edit.delete`** (`MainViewModel.Commands.cs:136-145`) : les Id hors implantation sont supprimés exactement comme avant (`Doc.Contains` puis `Remove`) ; les éléments et cotes passent par `DeleteItems` dans la même transaction (liens `MountedOn` vers un rail supprimé remis à nul) ; une erreur sur une entité annule l'ensemble.
- **mm réels / échelle** : `ToPaper`/`ToFace` inverses à l'arithmétique près ; aucune donnée de face ne dépend de l'échelle ; aucune commande ne change l'échelle d'une vue existante, donc aucune dérive ; le glisser convertit le delta par le n de la vue qui porte la zone (hors M1). Les contrôles ne lisent pas les vues (propriété FsCheck « vues/échelle »).
- **Contrôles** : bord exact (`Eps`) sans `OutsideFace`, jointifs sans `Overlap`, rail vertical, `MissingRail` (autre face, rail supprimé, non-rail), exclusion élément ↔ son rail et appareils d'un même rail, profondeur + rail porteur, dimensions extrêmes (10⁵) sans débordement, filtre par armoire, tri stable. Décision du builder 1 (G3 `DuplicateTag`) : correcte, un symbole et un composant de même repère forment un seul équipement selon `DeviceModel.Build` (`Devices.cs:180`) et donnent donc `DuplicatePlacement`.
- **Cotes** : valeur recalculée ; formats « 1 234 », « 12,3 », « 100 » pour 99,96 (sonde H).
- **Export** : neutralisation anti-formules par `ReportExport` (cellules texte), bandeau en dernière ligne et en en-tête de chaque page PDF, PNG non fiable contrôlé (taille, signature, IHDR, pixels) avant toute écriture, écriture atomique.
- **Divers** : `LayoutService` ne met rien en cache pendant une transaction et est invalidé par `InvalidateCatalog` (branché sur les changements de catalogue d'articles et de symboles dans l'UI) ; l'outil de placement n'écrit rien sur Échap ni sur refus ; `Unplaced`/« À placer » excluent les cartes d'E/S comme annoncé.

---

## Suites données

Tests : `tests/LammeCAD.Domain.Tests/Layout/LayoutReviewFixesTests.cs`, `tests/LammeCAD.Application.Tests/LayoutReviewFixesTests.cs`, `LayoutRenderTests.cs`, `LayoutUiTests.cs`.

| Point | Correction | Test |
|---|---|---|
| M1 | `SelectTool` : les éléments et cotes dont la vue est aussi sélectionnée ne sont plus déplacés en mm de face (ni dans l'aperçu) ; la vue seule se translate. | `M1_window_selection_of_a_view_and_its_items_moves_the_view_only` (fenêtre de la sonde A, glisser +10 mm : `Origin` (30 ; 20), `LayoutItem` inchangés, une étape d'annulation) |
| M2 | Option (a) : `LayoutCommands.PlaceItem` sur un équipement sans composant crée un `Component` (repère de l'équipement, sans article : l'article reste porté par les symboles), y rattache tous ses symboles et cible le composant, dans la même transaction (`LayoutContext.ImplicitDevice`, nouveau). Les anciens fichiers qui ciblent déjà un symbole ne sont pas migrés (voir reste à faire). | `M2_*` (K1 0x32/0x3C : placement, suppression du plus petit symbole, renommage en K9, annulation) |
| M3 | `BomBuilder.MetreQuantity` (public) : règle unique (mètres arrondis au mm, arrondi bancaire comme les câbles P6, longueur non finie, ≤ 0 ou hors bornes → 0). La cellule Quantité = Σ n × métrage des entrées au mètre. Les câbles gardent leur comportement exact (tests P6/P7 inchangés et verts). | `M3_table_quantity_and_bom_quantity_share_one_rule` (1 234,5 / 1 000,5 / 2,5 mm, « 2*REF »), `M3_metre_rule_*` |
| M4 | `LayoutCommands.AddView(enclosure, face, folio, origin?, scale?)` ; commande `layout.view.place` (menu, fenêtre d'implantation) qui recrée les vues des faces manquantes sur le folio actif sans toucher aux éléments ; paramètre `NewViewArgs`. | Application `M4_AddView_*` (suppression du folio, même projection, refus sans écriture), UI `M4_view_place_command_*` (Ctrl+A, Suppr, recréation, undo) |
| m1 | `LayoutChecker` balaye l'axe de plus grande étendue de la face (X ou Y). | `M1_column_*` (2 000 éléments en colonne : égalité avec l'exhaustif et < 200 ms) |
| m2 | Position recalculée arrondie au nanomètre (1e-6 mm) ; la propriété existante « quatre rotations » est ramenée à cette tolérance (une position quelconque en flottant est rendue au nm près). | `M2minor_four_quarter_turns_*` (0,1 ; 0,7 exact) |
| m3 | Tolérance exprimée en fraction de l'encre de la référence (1 % ≈ 40 pixels, au lieu de 0,5 % de l'image = 65 % de l'encre) + contrôle géométrique de la hachure du rail. Décalage de l'origine de la fixture (cote « 550 » sur le cadre) : **refusé** pour l'instant, il imposerait de régénérer la référence, ce que la consigne interdit pour faire passer un test ; à faire avec une validation visuelle. | `G5_plate_view_matches_*`, `G5_rail_hatching_*` |
| m4 | Le test remplace le catalogue (DEMO-NOSIZE reçoit des dimensions), invalide, et vérifie que le cadre réel est dessiné là où le marqueur « ? » ne l'était pas. | `Unknown_size_renders_a_dashed_marker_and_the_render_follows_*` |
| m5 | Propriété balayage = exhaustif refaite avec `LayoutScenario.Make` (rails, montages, rotations, armoires multiples), n = 200. | `M5_*` |
| m6 | `Start`, `End` et `Origin` bornés à 10^6 mm (`LayoutLimits.Point`). | Domain `M6_*`, Application `M6_load_refuses_*` (chargement refusé, document inchangé) |
| m7 | Les articles au mètre sont ignorés dans la largeur d'appareil ; seuls des articles au mètre : encombrement inconnu. | `M7_*` |
| m8 | `Bom.cs` : libellé « élément d'implantation » et erreur explicite pour une longueur non finie ou ≤ 0 d'un élément propre (les câbles restent inchangés). | `M8_own_item_with_a_forged_length_*` |
| m9 | **Refusé** (hors périmètre de cette passe : `SceneIndex.cs` appartient à une autre lot) ; décision builder 9 inchangée, à noter dans `docs/PROGRESS.md` par l'agent propriétaire. | — |
| m10 | **Refusé** (hors périmètre : `SceneIndex.cs`, `SceneRenderer.cs`) ; optimisations sans effet sur la justesse, à planifier. | — |

Reste à faire : migration des fichiers existants dont un `LayoutItem` cible encore un symbole (identité fragile tant que l'élément n'est pas replacé) ; plafonner l'affichage du panneau Résultats (remarque de m1).

