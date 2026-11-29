# Implantation d'armoire

## Armoire

- **Placer une armoire** (`layout.panel.place`, fait), **Modifier l'armoire** (`layout.panel.edit`, fait) : aucune dimension par défaut ; le formulaire reprend les dimensions de la dernière armoire.
- **Supprimer l'armoire** (`layout.panel.delete`, fait) : supprime en cascade les éléments d'implantation, en une étape d'annulation.

## Éléments

- **Placer un composant en implantation** (`layout.component.place`, fait) : l'encombrement vient de l'article affecté (largeur × hauteur × profondeur en mm, saisis dans la fiche article de la base) ; sans dimension d'article, l'encombrement reste inconnu tant qu'il n'est pas saisi sur l'élément.
- **Ajouter un rail DIN** (`layout.rail.add`), **une goulotte** (`layout.duct.add`), **un accessoire** (`layout.accessory.add`) : fait.
- **Ajouter une cote** (`layout.dimension.add`, fait).
- **Pivoter un élément** (`layout.item.rotate`, quart de tour) et **Poser un élément sur un rail** (`layout.item.mount`) : fait. Un rail entraîne ses appareils lors d'un déplacement.
- **Supprimer un élément** (`layout.item.delete`, fait).
- L'accrochage se fait sur le rail, puis sur les bords, puis sur la grille de 5 mm.

## Contrôle et export

- **Contrôler l'implantation** (`layout.check`, fait) : contrôle géométrique **indicatif** (19 types d'anomalies). Aucune distance d'isolement normative n'est vérifiée.
- **Exporter la liste d'implantation** (`layout.export`, fait) : Excel, CSV, PDF et PNG avec plan.
- **Exporter le plan d'implantation** (`layout.export.dxf`, fait) : DXF.
- **Afficher ou masquer la grille d'implantation** (`layout.grid.toggle`, fait).
- **Liste « À placer »** (partiel) : liste les cibles non placées.

## Limites

- Zones (`layout.zone.create`), disposition automatique (`layout.auto.arrange`) et contrôle des distances d'isolement (`layout.clearance.check`) non disponibles.
