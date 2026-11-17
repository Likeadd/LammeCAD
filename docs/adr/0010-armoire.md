# ADR-0010 — Implantation d'armoire (vues de face et de fond)

**Statut** : accepté · **Date** : 2026-11-17 · **Module** : F-12 (parties [CRITIQUE] : intégrité du fichier projet, undo/redo, liaison nomenclature) · Spec : `docs/specs/phase-8-armoire.md`

## Contexte
F-12 demande de placer des armoires et, dans celles-ci, les appareils, borniers, rails DIN et goulottes, sur une vue de face (porte) et une vue de fond (plaque de montage), avec contrôle des chevauchements et des distances. Les objets placés existent déjà (P4 `Component`/équipements, P5 `TerminalStrip`/`Terminal`, `PlcDevice`/`IoModule`, P6 articles avec encombrement `Article.Size`, P7 `Board`). Contraintes inchangées : Domain sans dépendance, entités immuables, moteurs = fonctions pures (ADR-0005/0006/0009), déterminisme et invariance par permutation (ADR-0002), aucune vérité dupliquée, aucun calcul présenté comme conforme (ADR-0008).

## Décisions
1. **La vérité de l'implantation est indépendante des folios.** Trois entités de portée projet / folio, discriminants JSON `enclosure`, `layoutItem`, `layoutView` :
   - `Enclosure` (projet) : l'armoire. Dimensions extérieures et dimensions de la plaque, en **mm réels**. Repère de localisation IEC 81346 (sans `+`), article optionnel, règles de distance de l'utilisateur.
   - `LayoutItem` (projet) : un objet placé sur une **face** (`Front` = porte, `MountingPlate` = fond) d'une armoire. Position en **mm réels dans le repère de la face** (origine coin haut-gauche, Y vers le bas). Composition `LayoutItem.EnclosureId → Enclosure` (mêmes règles que ADR-0006 § 2 : parent requis, `Remove` refusé, `RemoveCascade`).
   - `LayoutView` (`FolioEntity`) : **présentation seule** d'une face sur un folio `Layout` (origine papier, échelle 1:n). Supprimer une vue ou son folio ne perd aucun placement ; plusieurs vues d'une même face sont permises. Composition `LayoutView.EnclosureId → Enclosure`.
   Rejeté : objets d'implantation en coordonnées papier (`FolioEntity`). Les distances et chevauchements dépendraient de l'échelle, et la suppression d'un folio détruirait l'implantation.
2. **Aucune duplication.** Un `LayoutItem` qui représente un objet existant ne porte qu'un **lien faible** `Target` (`Component`, `SymbolInstance` sans composant, `TerminalStrip`, `PlcDevice`, `IoModule`). Son repère, son article et sa localisation se lisent toujours sur la cible. Seuls les objets propres à l'implantation (rail, goulotte, accessoire) portent un `ArticleRef` et des dimensions. Une cible supprimée laisse un lien pendant **signalé** (`MissingTarget`), comme les liens faibles de P5/P7.
3. **Encombrement résolu, jamais recopié** (`LayoutSizes.Resolve`) : surcharge explicite de l'élément, sinon dimensions des articles **par les mêmes entrées que la nomenclature** (`ChannelLinker.DeviceArticles`, `ProjectArticleRefs`), sinon somme des bornes pour un bornier. Dimension inconnue = `UnknownSize`, signalée : l'élément est dessiné comme marqueur « ? » et exclu des contrôles géométriques. Aucune valeur par défaut n'est inventée.
4. **Nomenclature** : un élément ciblé ne contribue **rien** (sa cible est déjà comptée par `BomBuilder`). Rails, goulottes, accessoires et l'armoire elle-même deviennent des occurrences `BomOccurrence` (article au mètre : quantité = longueur / 1 000, arrondie au mm ; à la pièce : 1). Localisation de l'occurrence = localisation de l'armoire.
5. **Contrôles = géométrie sur paramètres utilisateur.** `LayoutChecker` (Domain pur) rend des `LayoutIssue` triées : hors face, chevauchement, écart minimal, marge de bord, profondeur, non posé sur son rail, double placement, conflit de localisation, repère en double, non placé, cible manquante/invalide, dimension inconnue. Les seuils (`LayoutRules`) sont **saisis par l'utilisateur, défaut 0**, sans source normative. Ce ne sont **pas** des distances d'isolement ni de ligne de fuite (IEC 60664-1 / IEC 61439-1) : le panneau l'affiche en permanence.
6. **Rendu par projection.** `LayoutProjector` (Domain) produit, pour une vue, des primitives transitoires (`GraphicShape`, `TextItem` à Id dérivés, jamais persistées) et une table `Source → rectangle papier` pour la sélection. `SceneRenderer` et `SceneIndex` les dessinent et les indexent sans connaître l'implantation. Seules des primitives sont dessinées (cadre, rectangles, hachures, peigne de goulotte, cotes) : aucun asset ni format propriétaire.
7. **Cotes** : une `LayoutDimension` (projet, composition sous l'armoire) mémorise deux points de face et un décalage ; la **valeur affichée est recalculée** (jamais saisie). Les cotes hors-tout de l'armoire sont générées par la projection.
8. **Exports** : la liste d'implantation (`LayoutTable`, neutre, cellules texte au format français) est la source unique de l'export Excel/CSV/PDF via `ReportExport.From(ExportTable)` existant ; le plan est exporté en PNG par `SceneRenderer.RenderPng`, et le PDF « plan + liste » embarque ce PNG (l'Infrastructure reçoit des octets, elle ne dépend pas de Rendering).
9. **Modifications** : uniquement par `Transaction`. Déplacer un rail déplace ses appareils posés dans la **même** transaction (une étape d'annulation) ; supprimer une armoire = `RemoveCascade` (éléments, vues, cotes).

## Conséquences
- `ProjectDocument` : 4 nouveaux cas d'intégrité, `ChildrenOf` étendu (`LayoutItem`, `LayoutView`, `LayoutDimension` sous `Enclosure`), `Remove(Enclosure)` refusé s'il a des enfants ; `RemoveCascade(Folio)` supprime les vues sans toucher aux éléments.
- `BomBuilder.Occurrences`, `ProjectArticleRefs.Read/Write/CanHold` étendus à `Enclosure` et aux `LayoutItem` sans cible : la nomenclature P6 change pour un projet qui contient des rails/goulottes (comparaison avant/après P6 réutilisable).
- Le moteur de potentiels, le repérage et les renvois ignorent ces entités (aucun `SymbolInstance` créé).
- Un `.vcad` contenant ces discriminants n'est pas lisible par une version P7 ; l'ouverture doit échouer proprement (test).

## Alternatives écartées
- Symboles d'implantation `SymbolInstance` sur folio `Layout` : dupliquent repère et article, perturbent repérage et potentiels.
- Encombrement recopié dans l'élément au placement : périmé dès qu'un article change.
- Contrôle de distances d'isolement « normatif » : exige tension assignée, degré de pollution, groupe de matériau, altitude ; hors périmètre (F-22), et aucune table validée.
