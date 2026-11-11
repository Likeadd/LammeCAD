# ADR-0002 — Modèle de domaine

**Statut** : accepté

## Décision
Toutes les entités persistées dérivent de `Entity` (record **immuable**) avec un `EntityId` (GUID) stable. Le document est un dictionnaire `EntityId → Entity`. Les entités d'un folio dérivent de `FolioEntity` (porte `FolioId`).

| Entité | Portée | Rôle |
|---|---|---|
| `ProjectInfo` | projet | nom, client, affaire, norme, unités, langue, paramètres |
| `Folio` | projet | type, format (mm), numéro, titre, révision, grille, cartouche |
| `GraphicShape` | folio | ligne, rectangle, cercle, arc, polyligne (style : épaisseur, couleur, tiret) |
| `TextItem` | folio | texte, hauteur, rotation, ancrage |
| `SymbolInstance` | folio | clé de symbole, position, rotation (0/90/180/270), miroir, repère, attributs, `ComponentId?` |
| `Wire` | folio | polyligne **orthogonale**, type de fil, numéro |
| `Component` | projet | équipement logique (K1, Q1…) regroupant des `SymbolInstance` ; article lié |

Hors modèle persisté : `Potential` (calculé par `PotentialEngine`), index spatiaux, caches de rendu.

`SymbolDefinition` (bibliothèque) : primitives vectorielles, `ConnectionPoint`s (id, position, type : puissance/commande/signal/PE/bus, orientations autorisées), `InternalLink`s (broches équivalentes : borne, pont), attributs, variantes de norme.

## Invariants (testés, FsCheck)
1. Un point de connexion appartient à au plus un potentiel.
2. Le calcul des potentiels est **déterministe et indépendant de l'ordre d'insertion**.
3. Un `Component` ne référence que des `SymbolInstance` du même projet ; suppression en cascade cohérente.
4. Un `Wire` est orthogonal (segments horizontaux/verticaux) et ≥ 2 points.
5. Sérialisation aller-retour sans perte (`Equals` structurel).

## Géométrie
`Point2(double X, double Y)` en mm, axe Y vers le bas (convention écran/dessin). Rotation par quarts de tour, miroir horizontal.
