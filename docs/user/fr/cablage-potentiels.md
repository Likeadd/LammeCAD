# Câblage et potentiels

## Fils

- **Dessiner un fil** (`draw.wire`, partiel) : fil orthogonal.
- **Repérage automatique des fils** (`wire.number.auto`) : voir [Repérage et renvois croisés](reperage.md).
- **Retenue de câblage** : un fil suit un symbole déplacé. Limite : les fils en T sur un fil retenu ne suivent pas.

## Potentiels

- Les potentiels sont **calculés** à partir des jonctions et des broches ; ils ne sont jamais saisis ni enregistrés comme donnée du projet.
- Les anomalies liées aux potentiels apparaissent dans le panneau Résultats.
- Les potentiels couvrent les appareils à plusieurs broches.

## Limites

- **Dessiner un bus** (`draw.bus`), **Couper un fil en deux** (`wire.break`), **Suivre un fil** (`wire.trace`) et **Affecter une couleur de fil** (`wire.color.assign`) ne sont pas encore disponibles.
- **Repérage manuel d'un fil** (`wire.number.manual`) n'est pas encore disponible.
- **Calculer la longueur des fils** (`wire.length.calc`) n'est pas encore disponible.
