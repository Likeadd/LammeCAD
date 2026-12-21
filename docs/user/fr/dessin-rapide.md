# Dessin rapide

Fonctions pour tracer un schéma vite et proprement. Chacune est **une seule étape d'annulation** (`edit.undo`). Les raccourcis sont ceux par défaut ; ils se changent dans `env.shortcuts.config` et la liste complète est dans [Raccourcis clavier](raccourcis.md).

## Poser un symbole sur un fil

Avec l'outil **Insérer un symbole** (`symbol.insert`), le fantôme qui survole un fil prend l'orientation du fil (contact, bobine, borne, fusible…) ; au clic, le fil est **coupé sous le symbole** et ses deux moitiés sont raccordées aux broches de traversée. Un contact à trois pôles coupe un fil par pôle. Un numéro de fil saisi reste sur la première moitié ; si la numérotation automatique des fils est active, les fils sont renumérotés aussitôt, **dans la même étape d'annulation** que la pose.

- **Alt** maintenu pendant le clic pose le symbole sans couper le fil.
- **Paramètres › Dessin › « Couper le fil quand un symbole est posé dessus »** (clé de réglage draw.insert.onwire) désactive la coupe pour toutes les poses ; la commande `draw.insert.onwire.toggle` bascule le réglage (aucun raccourci par défaut). Le réglage est mémorisé dans les préférences d'interface (jamais dans le projet).
- Un symbole dont une broche tombe sur une broche existante s'y accroche d'abord (les broches sont prioritaires sur tout autre point d'accrochage).
- Seul un fil orthogonal est coupé, et seulement si les deux broches de traversée tombent sur le même segment.

## Accrochage à la grille séparé

- `view.snap.toggle` (`F9`) : grille pour les fils et les formes (comportement historique).
- `view.snap.symbols.toggle` (`Shift+F9`) : grille pour le **matériel** (pose et déplacement de symboles). Désactivée, le symbole se pose librement, mais ses broches restent accrochées aux broches, extrémités de fils et milieux voisins.
- `view.snap.text.toggle` (`Ctrl+F9`) : grille pour les textes.

Touche rapide **`G`** (`view.snap.quick`) : bascule l'accrochage à la grille, comme `F9`, et affiche un bref message dans la barre d'état (« Grille : activée, pas 5 mm »). Maintenue plus de 0,4 s, elle n'agit que le temps de l'appui : au relâchement, l'état d'avant revient.

**`Maj+G`** (`view.grid.step.next`) : pas de grille du folio actif suivant (1 / 2,5 / 5 / 10 mm), enregistré avec le folio et annulable. La grille affichée s'éclaircit d'elle-même quand on dézoome.

**Accrochage au milieu des colonnes du cadre** (`view.snap.frame.toggle`, sans raccourci par défaut) : à la pose et au déplacement d'un symbole, le point d'insertion se cale sur le milieu de la colonne (et de la rangée) du cadre la plus proche, à moins d'un pas de grille. Désactivé par défaut.

Les trois réglages sont mémorisés dans les préférences d'interface (jamais dans le projet). Si la grille générale (`F9`) est coupée, aucune grille n'est appliquée.

## Fils multiples

**Fils multiples** (`draw.wire.multi`, `Shift+W`) trace d'un geste un jeu de conducteurs parallèles : **L1 L2 L3**, **L1 L2 L3 N**, **L1 L2 L3 N PE** ou **L+ M**. Le formulaire demande le jeu et le **pas** (1 à 100 mm, 5 mm par défaut ; 10 mm pour tomber sur les pôles d'un contacteur tripolaire).

Le geste est celui de l'outil Fil (coudes en L, `Ctrl` = vertical d'abord, clic sur une broche ou `Entrée` pour terminer, `Échap` pour annuler). Le premier conducteur suit le curseur, les autres sont décalés **à gauche du sens de tracé**, les coudes restent parallèles. Chaque conducteur reçoit la classe de fil de son rôle (puissance, neutre, PE, commande DC +, 0 V) et la couleur IEC 60757 de cette classe ; les conducteurs créés sont sélectionnés. Classes et couleurs sont des conventions de dessin : **À VALIDER** par le bureau d'études.

## Répéter à pas constant

**Répéter à pas constant…** (`edit.repeat.array`, `Ctrl+Maj+D`) copie la sélection N fois (1 à 200) avec un pas horizontal et vertical en mm (proposition : largeur de la sélection plus un pas de grille). Les repères en conflit reçoivent les prochains numéros libres selon les règles du projet (`-K1` → `-K2`, `-K3`…), comme au collage. Les **bornes** dont un niveau vise un symbole répété sont reproduites pour chaque copie, dans le même bornier, avec le **numéro incrémenté** (`5` → `6`, `7`… : le nombre final, au premier numéro libre du bornier ; `X-9` → `X-10`). Un numéro sans chiffre final (`PE`, `N`) donne une copie sans numéro, signalée. Les copies sont sélectionnées. Pour une copie simple décalée, `edit.duplicate` (`Ctrl+D`) ; pour réinsérer le dernier symbole, `symbol.last` (`Maj+S`).

## Contact depuis une bobine

Sélectionnez la bobine (ou l'un des contacts) d'un équipement repéré, puis **Poser un contact de l'équipement…** (`contact.from.coil`, `Maj+C`). La liste propose un contact par genre (NO, NF, inverseur, puissance) pris dans la bibliothèque de la norme de la bobine, avec le nombre déjà posé et la capacité déclarée (attribut `contacts`, ex. `2NO+1NF`) ; un genre dont la capacité est atteinte n'est plus proposé, un genre sans capacité déclarée reste proposé. Le contact se pose comme un symbole ordinaire (rotation `R`, miroir `M`, coupe d'un fil survolé) mais il **rejoint l'équipement** : repère repris, renvoi croisé bobine/contacts mis à jour.

**Libellés de broches des contacts successifs** (IEC 60445 / EN 50005) : le chiffre de rang (ordre du contact parmi les contacts auxiliaires de l'équipement) précède le chiffre de fonction de la définition : premier NO `13-14`, deuxième NO `23-24`, puis NF `31-32`, inverseur `41-42-44`… ; contacts de puissance : les pôles se suivent (`1-2`, `3-4`, `5-6`…). Les libellés sont portés par le **symbole posé** (attributs `pin.label.<broche>`), la définition de la bibliothèque n'est jamais modifiée ; ils sont repris à l'écran, sur le papier, dans le tableau de contacts sous la bobine et dans les listes de connexions. Le premier contact garde les libellés de sa définition. Convention de numérotation : **À VALIDER** par le bureau d'études.

## Aligner et répartir

Sur une sélection de symboles, textes et formes (les fils reliés aux broches suivent) :

| Commande | Raccourci |
|---|---|
| Aligner à gauche (`edit.align.left`) | `Alt+Maj+Gauche` |
| Aligner à droite (`edit.align.right`) | `Alt+Maj+Droite` |
| Aligner en haut (`edit.align.top`) | `Alt+Maj+Haut` |
| Aligner en bas (`edit.align.bottom`) | `Alt+Maj+Bas` |
| Centrer horizontalement (`edit.align.center.h`) | `Alt+Maj+H` |
| Centrer verticalement (`edit.align.center.v`) | `Alt+Maj+V` |
| Répartir horizontalement (`edit.distribute.h`) | `Alt+Maj+J` |
| Répartir verticalement (`edit.distribute.v`) | `Alt+Maj+K` |

L'alignement se fait sur l'enveloppe de la sélection ; la répartition égalise les espaces entre enveloppes (au moins trois éléments, les extrêmes ne bougent pas). Le contenu généré est refusé.

## Numérotation et repérage en direct

Déjà disponibles : `wire.number.auto` et l'option « numéroter les fils au tracé » numérotent les potentiels (un potentiel fusionné reçoit un seul numéro) ; le repérage automatique à la pose et au collage suit les règles du projet (`tag.settings`). Les fils posés par une macro, un collage ou une coupe sur symbole suivent les mêmes règles.

## Macros du projet

Voir [Macros](macros.md) : `macro.create.project` et `macro.project.save` embarquent une macro dans le fichier du projet ; macros multi-folios, mise à jour des occurrences, remplacement et renommage y sont décrits.

## Dessiner plus vite

- **Fil depuis une broche** : avec l'outil de sélection, un clic sur une broche libre démarre un fil ; le clic suivant (autre broche, fil ou point) le termine par un tracé orthogonal qui contourne les symboles. Échap l'abandonne. Une broche déjà raccordée se sélectionne comme avant.
- **Guides d'alignement** : en posant ou en déplaçant un symbole, des pointillés relient ses broches aux broches alignées des autres symboles.
- **Favoris sur les chiffres** : `1` à `9` posent le n-ième symbole favori de la bibliothèque (clic droit sur un symbole, Ajouter aux favoris) ; `Ctrl+1` à `Ctrl+9` restent les symboles récents, `Entrée` reprend le dernier symbole posé (repère suivant attribué automatiquement), `S` ouvre la recherche rapide.
- **Folios modèles** : `folio.add.power` crée un folio avec les barres L1, L2, L3, N et PE ; `folio.add.control` un folio avec 24 V en haut et 0 V au-dessus du cartouche. Les barres sont des fils numérotés (numéro verrouillé), de la classe de fil correspondante.
- Déjà disponibles : contact posé depuis la bobine (`contact.from.coil`, `Maj+C`), fils multiples (`Maj+W`), pose sur un fil qui le coupe, jonction en terminant un fil sur un autre, copier-coller qui renumérote les repères.
