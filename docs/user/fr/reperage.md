# Repérage et renvois croisés

## Repérage automatique

- **Repérage automatique** (`tag.auto`, fait) : numérotation séquentielle, par folio, folio-colonne, IEC 81346, ANSI et JIC.
- Réglages du repérage (`tag.settings`) : gabarits de repérage, avec indication des champs non définis. Un gabarit invalide est refusé.
- Repérage d'une sélection (`tag.auto.selection`), effacement (`tag.clear`), verrouillage et déverrouillage (`tag.lock`, `tag.unlock`).
- Le renommage d'un repère est propagé aux renvois.
- La table de repérage ANSI est **À VALIDER** par un électricien.

## Renvois croisés

- Renvois bobine/contacts et renvois de potentiel, recalculés à chaque changement.

## Limites

- **Renuméroter par feuille** (`tag.renumber.sheet`) et **Repérage manuel d'un fil** (`wire.number.manual`) ne sont pas encore disponibles.
- Les renvois sont recalculés en entier à chaque changement (pas de mise à jour incrémentale).
