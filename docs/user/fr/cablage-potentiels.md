# Câblage et potentiels

## Fils

- **Dessiner un fil** (`draw.wire`, partiel) : fil orthogonal.
- **Repérage automatique des fils** (`wire.number.auto`) : voir [Repérage et renvois croisés](reperage.md).
- **Retenue de câblage** : un fil suit un symbole déplacé. Limite : les fils en T sur un fil retenu ne suivent pas.
- **Repérage manuel d'un fil** (`wire.number.manual`, F2 sur un fil) : le numéro est porté par le **potentiel** ; il est écrit et verrouillé sur tous ses fils. Un numéro déjà verrouillé sur un autre potentiel est refusé ; une valeur vide rend le potentiel à la numérotation automatique, qui ne modifie jamais un numéro verrouillé.
- **Couper un fil en deux** (`wire.break`, outil) : clic sur le fil = coupure au point accroché, les deux parties restent sur le même potentiel ; Maj+clic = coupure avec un écart d'un pas de grille (deux potentiels, la 2e partie perd son numéro). Refus sur une extrémité ou un coude. Une âme de câble affectée au fil reste sur la 1re partie (signalé).
- **Tracer un fil** (`wire.trace`) : surligne tous les membres du potentiel du fil, sur tous les folios, et les liste dans le journal ; Échap efface le tracé. Rien n'est écrit dans le projet.
- **Affecter une couleur de fil** (`wire.color.assign`) : code IEC 60757 (BK BN RD OG YE GN BU VT GY WH PK TQ GNYE), sur les fils sélectionnés ou tout leur potentiel. Vert-jaune hors potentiel PE : avertissement (règle de vérification « cable.wire-protective-color »). Table **À VALIDER** par un électricien/BE.
- **Calculer la longueur des fils** (`wire.length.calc`) : estimation **indicative, non conforme**, jamais enregistrée : distance de Manhattan entre les centres des éléments d'implantation des deux extrémités (même armoire, même face) + une réserve par extrémité (150 mm par défaut, réglage projet « wire.length.reserve »). Goulottes et cheminements non pris en compte. **À VALIDER** par un électricien/BE avant usage réel.

## Potentiels

- Les potentiels sont **calculés** à partir des jonctions et des broches ; ils ne sont jamais saisis ni enregistrés comme donnée du projet.
- Les anomalies liées aux potentiels apparaissent dans le panneau Résultats.
- Les potentiels couvrent les appareils à plusieurs broches.

## Limites

- **Dessiner un bus** (`draw.bus`) n'est pas encore disponible.
- La couleur d'un fil n'est pas encore rendue dans le trait.
