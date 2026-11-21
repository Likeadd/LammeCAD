# Symboles

## Insérer un symbole

- **Insérer un symbole** (`symbol.insert`, partiel) : place un symbole de la bibliothèque sur le folio.
- **Parcourir la bibliothèque de symboles** (partiel).
- La bibliothèque contient 581 symboles au format JSON, dont 421 IEC, 80 ANSI, 50 JIC et 30 ISO.

## Remplacer

- **Remplacer le symbole** (`symbol.replace`, partiel) : change le symbole d'un élément en gardant son repère, son composant, sa position et ses fils. Les broches sont associées par leur nom ; si une broche raccordée n'existe plus, le remplacement est refusé, sauf confirmation (les liens sont alors détachés).
- **Remplacer le composant** (`component.replace`) : même opération sur toutes les occurrences d'un symbole dans la sélection, le folio ou le projet, en une étape d'annulation.

## Limites

- L'éditeur de symboles intégré (dessin vectoriel, broches) n'est pas encore disponible : les symboles ne se modifient pas dans VoltCAD.
- Les symboles n'ont pas fait l'objet d'une relecture normative par un électricien. Vérifier chaque symbole avant usage réel.
