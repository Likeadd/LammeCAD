# Dessin et affichage

## Outils de dessin

- **Dessiner un fil** (`draw.wire`, partiel) : fil orthogonal entre deux points de connexion. Les fils suivent un symbole déplacé (voir [Câblage et potentiels](cablage-potentiels.md)).
- **Dessiner une polyligne** (`draw.polyline`, partiel).
- **Bus** (`draw.bus`) : tracé épais orthogonal (1 mm) qui représente un faisceau de conducteurs, nommé à la fin (nom facultatif). Il est graphique : les conducteurs qui le quittent se relient par des renvois de même label.
- **Tout sélectionner** (`edit.select.all`, partiel) et **Supprimer la sélection** (`edit.delete`, partiel, touche Suppr).
- **Déplacer la vue** : clic molette maintenu. Un déplacement de vue ne modifie pas le projet.
- **Dessiner vite** : touches d'outils (W, S, C, T, N…), répétition de la dernière commande (Entrée), derniers symboles (Maj+S, Ctrl+1 à 9), mode orthogonal (F8), zoom sur la sélection (Z) : voir [Paramètres et raccourcis de dessin](parametres.md).

## Grille et accrochage

- **Afficher la grille** (`view.grid.toggle`, F7) et **Accrochage à la grille** (`view.snap.toggle`, F9) : réglages de vue, conservés d'une session à l'autre, jamais enregistrés dans le projet. Sans accrochage à la grille, les broches et les extrémités de fil restent accrochées. La barre d'état indique « ACCR. : actif » ou « inactif ».
- **Règles graduées** (`view.rulers.toggle`, Ctrl+R) : règles en mm du folio en haut et à gauche.

## Édition

- **Couper**, **Copier**, **Coller** (Ctrl+X, Ctrl+C, Ctrl+V) : le collage suit le curseur ; R et Maj+R pivotent, M applique un miroir, un clic pose, Échap annule. **Coller en place** (Ctrl+Maj+V) garde les coordonnées. **Dupliquer** (Ctrl+D) colle une copie décalée de deux pas de grille sans toucher au presse-papiers.
- Les symboles collés forment toujours un **nouvel équipement** : un contact copié seul n'est pas rattaché à la bobine d'origine. Un repère libre est conservé (couper-coller), sinon il est recalculé. Les numéros de fil ne sont pas copiés. Les bornes, câbles et automates ne sont pas copiés : le nombre de liens perdus est affiché.
- **Pivoter** (R, Maj+R) et **Miroir** (M) transforment la sélection ; les fils reliés suivent les broches.
- **Renommer** (F2) : repère d'un équipement, contenu d'un texte, ou nom du folio si rien n'est sélectionné.
- **Inverser la sélection** (Ctrl+Maj+I), **Rechercher** (Ctrl+F), **Rechercher et remplacer** (Ctrl+H, aperçu avant application, une seule étape d'annulation).

## Sorties graphiques

- Export PDF et impression : voir [Import, export et impression](import-export-impression.md).

## Rendu

- Le dessin est calculé par le processeur (Skia). La carte graphique peut prendre le relais, en essai : Paramètres › Dessin › Affichage par la carte graphique. Le réglage se coupe tout seul sur un bureau à distance, une machine virtuelle ou une carte inadaptée.
- Le thème (clair, sombre, contraste élevé) s'applique au canevas et aux menus.
