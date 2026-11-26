# XML d'échange VoltCAD, version 1

Schéma : [`voltcad-exchange-1.xsd`](voltcad-exchange-1.xsd) (documentaire : l'application contrôle elle-même chaque valeur). Spec 18 § 8, ADR-0021 § 11.

- Racine `voltcad-exchange`, espace de noms `urn:voltcad:exchange:1`, `version="1"`, **UTF-8** (BOM admis). Export : `file.export.xml` ; import : `file.import.assistant`.
- L'import crée toujours un **nouveau projet** (non enregistré, sans chemin) ; jamais de fusion avec le projet courant.
- Unités : millimètres (section en mm², longueur de câble en m). Nombres au format invariant (`12.5`). Identifiants `[A-Za-z0-9_.-]{1,64}`, uniques dans tout le fichier.

## Éléments (à plat sous la racine, ordre libre)
| Élément | Contenu |
|---|---|
| `info` (un, obligatoire) | nom, client, affaire, norme, langue ; `attr` = réglages du projet |
| `folio` | format, grille, découpage ; `attr` = propriétés |
| `component` | équipement logique ; `attr` = attributs |
| `placement` | symbole posé sur un folio (`symbol` = clé du catalogue), lié ou non à un `component` |
| `wire` | fil orthogonal, au moins 2 `point` |
| `strip`, `terminal` (`level`) | bornier ou connecteur, bornes et niveaux |
| `cable`, `core` | câble et âmes |
| `plc`, `module` (`block`), `io` | automate, cartes, voies |
| `connection` | connexion déclarée entre deux broches : **contrôlée** contre la géométrie, jamais créée |
| `potential` | ignoré : les potentiels sont toujours recalculés |

## Refus intégral
DTD, entité externe ou non prédéfinie, autre encodage, version ou racine inconnue, document tronqué, plus de 50 Mio, profondeur 16, 500 000 éléments, 64 attributs par élément, 4 096 caractères par texte ou attribut, 10 000 folios, 100 000 attributs ou textes non reconnus ; balise de plus de 256 Kio, CDATA de plus de 16 Kio ; identifiant absent, invalide ou en double ; référence orpheline ; coordonnée non finie ou hors de ±1 000 000 mm ; fil de moins de 2 points ou non orthogonal ; énumération inconnue ; plus de 200 objets dans une même zone de 10 mm, ou dessin globalement trop dense ; toute règle d'intégrité du document.

## Rapport
Chaque élément source a exactement une issue : importé, converti, manquant, non reconnu, erreur. Symbole absent du catalogue : composant créé, placement « manquant », ses connexions perdues. Broche inconnue : relation perdue, jamais devinée. Connexion contredite par la géométrie : la géométrie prime, relation perdue. Calque réservé : ramené au calque « 0 » (converti). Nœud inconnu : compté, contenu ignoré.

## Hors périmètre de l'export (compté dans le journal)
Contenu généré (`gen.*`), formes, textes, définitions de calque, cartouches, tableaux et circuits, réseau, implantation, révisions, liens vers un objet absent. Un fichier que l'import refuserait n'est pas écrit.
