# Repérage et renvois croisés

## Repérage automatique

- **Repérage automatique** (`tag.auto`, fait) : numérotation séquentielle, par folio, folio-colonne, IEC 81346, ANSI et JIC.
- Réglages du repérage (`tag.settings`) : gabarits de repérage, avec indication des champs non définis. Un gabarit invalide est refusé.
- **Nouveau projet** (schéma séquentiel) : le gabarit « -{L}{N} » est écrit dans le projet (convention de désignation produit IEC 81346 : -Q1, -KM1, -X1). Un projet existant sans gabarit enregistré garde « {L}{N} » (Q1, K1) ; le gabarit reste modifiable dans `tag.settings` et ne vaut que pour le schéma séquentiel (un autre schéma choisi ensuite reprend son propre gabarit).
- Repérage d'une sélection (`tag.auto.selection`), effacement (`tag.clear`), verrouillage et déverrouillage (`tag.lock`, `tag.unlock`).
- **Renuméroter les repères du folio** (`tag.renumber.sheet`) : recalcule les repères du folio actif ; un repère verrouillé ne change pas.
- Le renommage d'un repère est propagé aux renvois.
- **Affecter un repère** (`component.tag.assign`) : rattache les symboles sélectionnés à l'équipement d'un repère existant ou nouveau (liste modifiable) ; les composants laissés sans symbole sont supprimés dans la même étape d'annulation.
- **Propriétés du composant** (`component.edit.properties`, Alt+Entrée) : repère (produit « − »), code fonction, article, fonction « = » et emplacement « + » (IEC 81346). En multi-sélection, les valeurs différentes s'affichent « (divers) » et seuls les champs modifiés sont écrits.
- **Modifier les attributs** (`component.attribute.edit`) : grille clé/valeur du composant et du symbole ; clé non vide (64 caractères au plus, unique), valeur de 4 096 caractères au plus, valeur vide = attribut retiré. Fonction, emplacement, verrou et article restent réservés à leurs commandes.
- La table de repérage ANSI est **À VALIDER** par un électricien.

## Aspects IEC 81346

- **Ordre des aspects** (`tag.aspects.settings`) : fonction puis localisation (=F+L-) ou l'inverse. Les préfixes restent ceux de la norme (« = », « + », « - »). Relancez le repérage pour l'appliquer.
- **Choisir une fonction ou une localisation** (`tag.aspect.pick`) : propose en arbre les valeurs déjà utilisées (niveaux séparés par « . ») ou une nouvelle, pour tous les équipements sélectionnés en une étape.
- **Vue par aspect** (`tag.aspect.view`) : équipements rangés par fonction ou par localisation, niveau par niveau, dans le journal.

## Renvois croisés

- Renvois bobine/contacts et renvois de potentiel, recalculés à chaque changement.

## Limites

- **Renuméroter par feuille** (`tag.renumber.sheet`) n'est pas encore disponible. Le repérage manuel d'un fil (`wire.number.manual`) est décrit dans [Câblage et potentiels](cablage-potentiels.md).
- Les renvois sont recalculés en entier à chaque changement (pas de mise à jour incrémentale).

- **Réinitialiser la numérotation des repères** (`component.number.reset`, menu Composants) renumérote depuis le début de chaque famille tous les repères non verrouillés du projet ; le nombre de repères changés est annoncé avant, une étape d'annulation.
