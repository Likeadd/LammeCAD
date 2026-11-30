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
- **Liste « À placer »** : liste tous les objets du schéma non placés (appareils, borniers, automates, avec ou sans article ; la mention « sans article » le signale).

## Synchronisation avec le schéma

- **Synchroniser avec le schéma** (`layout.bom.sync`, fait) : l'implantation lit toujours le schéma en direct (repère, article, encombrement) ; la commande n'écrit rien. Elle écrit dans le journal l'état : objets à placer (avec et sans article), encombrements inconnus, éléments orphelins, puis ouvre la fenêtre « Implantation ».
- **Élément orphelin** : si un composant, un bornier ou un automate est supprimé du schéma, son élément d'implantation n'est **jamais supprimé en silence** : il reste dessiné (marqueur « ? », couleur d'anomalie) et signalé « Cible absente ». **Supprimer les éléments orphelins** (`layout.orphans.remove`, fait) les retire après confirmation, en une étape d'annulation.

## Disposition automatique

- **Disposition automatique de la plaque** (`layout.auto.arrange`, fait) : range les appareils « À placer » sur des rails de la plaque de montage. Le formulaire demande l'espacement, la section du rail (hauteur, profondeur : **aucune valeur par défaut**, reprise de la dernière disposition ou d'un rail déjà posé), une section de goulotte facultative (vide = sans goulotte), l'ordre (repère, ou lettre de fonction puis repère) et une zone facultative qui borne la disposition.
- Méthode : les rails horizontaux existants sont d'abord complétés ; le reste est rangé en rangées sous l'existant, chaque rangée avec un rail neuf centré sur l'axe des appareils, une goulotte avant la première rangée et après chacune ; une rangée pleine ouvre la suivante.
- Un **aperçu** (rapport) liste ce qui sera posé et ce qui n'a pas tenu avec la raison : encombrement inconnu (article absent du catalogue ou sans dimension), trop large ou trop haut pour la plaque, profondeur utile dépassée, plus de place. Après confirmation, tout est écrit en **une seule étape d'annulation** ; si rien ne peut être placé, rien n'est écrit.
- **Placer l'appareil sélectionné sur la plaque (un clic)** (`layout.component.autoplace`, fait) : applique la dernière disposition de la session à l'objet choisi dans « À placer » (sans dernière disposition, le formulaire s'ouvre).

## Zones

- **Créer une zone** (`layout.zone.create`, fait) : rectangle nommé (par exemple « Puissance ») sur une face. Une zone ne produit ni ligne de nomenclature ni chevauchement ; seul un dépassement de la face est signalé. On la sélectionne par sa bande de titre. Une zone peut borner la disposition automatique.

## Encombrement et graphisme

- Chaque appareil est dessiné à la **taille de la fiche article** (largeur, hauteur, profondeur), avec son repère dedans. Sans dimension d'article, l'encombrement est **inconnu** : marqueur pointillé « ? » avec le repère dessous, signalé « Dimension inconnue » ; aucune valeur n'est inventée.
- Un graphisme générique par famille (disjoncteur, contacteur, relais, bornier, alimentation, automate) est dessiné à partir de primitives simples ; la famille vient de la clé de vue de l'article, sinon des mots de sa famille ou de sa désignation. Il est indicatif et omis quand l'emprise est trop petite à l'échelle.

## Impression et PDF du folio d'implantation

- Une vue d'implantation posée sur un folio s'imprime et s'exporte en PDF avec ses cotes (cotes hors-tout et cotes saisies) et une **nomenclature d'implantation** (repère, type, article, encombrement) placée à droite des vues, dans la zone libre du cadre. Un tableau qui ne tient pas est tronqué par une ligne qui l'indique ; l'export de la liste d'implantation donne la liste complète.

## Limites

- Contrôle des distances d'isolement (`layout.clearance.check`) non disponible ; les contrôles restent géométriques sur des seuils saisis, **ni IEC 61439 ni distance d'isolement**.
- Plusieurs plaques ou portes par armoire : une face avant et une plaque de fond par armoire (report).
- Taux de remplissage des goulottes : non calculé. Le projet ne rattache pas les fils à une goulotte (pas de cheminement) et ne connaît que la section du conducteur, pas le diamètre extérieur (report).
- La disposition automatique range des rails horizontaux sur la plaque de fond ; elle ne fait aucun calcul thermique et n'optimise pas l'accessibilité.
