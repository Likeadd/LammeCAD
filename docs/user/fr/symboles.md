# Symboles

## Insérer un symbole

- **Insérer un symbole** (`symbol.insert`, partiel) : place un symbole de la bibliothèque sur le folio.
- **Parcourir la bibliothèque de symboles** (partiel).
- La bibliothèque contient 581 symboles au format JSON, dont 421 IEC, 80 ANSI, 50 JIC et 30 ISO.

## Remplacer

- **Remplacer le symbole** (`symbol.replace`) : change le symbole d'un élément en gardant son repère, son composant, sa position et ses fils. Les broches sont associées par leur nom ; si une broche raccordée n'existe plus, le remplacement est refusé, sauf confirmation (les liens sont alors détachés). Une fenêtre montre les symboles par leur dessin ; ceux qui gardent les fils raccordés sont proposés en premier.
- **Remplacer le composant** (`component.replace`) : même opération sur toutes les occurrences d'un symbole dans la sélection, le folio ou le projet, en une étape d'annulation.

## Bases de symboles

Une **base** est une collection de symboles, de blocs et de macros. Chaque projet choisit les siennes : seul leur contenu est proposé dans les listes et la recherche.

- **Ouvrir** : `symbol.bases` (espace Symboles du rail, menu ≡ Insertion) ; pour changer vite, bouton « Bases : … » en haut du panneau Bibliothèque.
- **Bases livrées** : IEC, ANSI, JIC et ISO, en lecture seule. **Ma base** : vos symboles, blocs et macros, sur ce poste (rien n'a été déplacé). **Nouvelle base…** : une base par client, par métier ou par machine. **Ajouter une base partagée…** : un dossier réseau ou synchronisé, lu et enrichi par toute l'équipe.
- **Case à cocher** : active la base dans le projet ouvert (une étape d'annulation). Les flèches fixent la priorité : à identifiant égal, la base la plus haute l'emporte. « Utiliser ce choix pour les nouveaux projets » le garde comme point de départ.
- **Contenu** : choisir Symboles, Blocs ou Macros, puis insérer, modifier ou renommer, copier ou déplacer vers une autre base, supprimer ; Ctrl ou Maj + clic pour en prendre plusieurs. « Comparer avec… » montre les écarts entre deux bases.
- **Retirer** une base locale met ses fichiers de côté dans le dossier `_retirees` ; une base partagée est seulement oubliée. Les symboles déjà utilisés restent enregistrés dans le projet.
- **Mettre à jour les symboles du projet** (`symbol.project.update`) : reprend la version des bases après confirmation. Un symbole dont une broche raccordée a changé est laissé tel quel et signalé.
- **Blocs et macros** : `block.create` et `macro.create` enregistrent dans la base par défaut ; si plusieurs de vos bases sont actives, le champ « Enregistrer dans » permet d'en choisir une autre. À nom égal, la base la plus haute l'emporte.
- Un bloc ou une macro **emporte les symboles personnels** qui manquent à la base où il est enregistré ou copié ; un symbole déjà présent n'est jamais remplacé.
- Les macros de départ suivent la base IEC : elles en utilisent les symboles. Elles se copient dans une de vos bases pour être modifiées.
- Dans le dossier d'une base : symboles à la racine, sous-dossiers `blocs` et `macros`.

## Modifier le dessin d'un symbole posé

`symbol.edit.drawing` (clic droit sur le symbole) ouvre l'éditeur. « Enregistrer dans » choisit **ce projet seulement** ou une base ; une case remplace toutes les occurrences identiques du projet. Un symbole livré n'est jamais modifié : c'est une copie qui le remplace.

## Lien et fiche technique

- **Lien** (`component.link.set`) : adresse http(s) ou document (PDF, image, Word, Excel, DXF…). Un document rangé dans le dossier du projet est enregistré en chemin relatif. `component.link.open` l'ouvre ; un document demande confirmation, un programme est toujours refusé.
- **Fiche technique** (`component.datasheet.open`) : ouvre l'adresse enregistrée dans l'article affecté.

## Créer ou modifier un symbole (éditeur de symboles)

- **Nouveau symbole** (`symbol.editor.new`) : tuile « Nouveau symbole » de l'espace Symboles du rail, clic droit dans la bibliothèque ou menu ≡ Insertion. Ouvre l'éditeur sur un symbole vide.
- **Modifier une copie du symbole** (`symbol.editor.copy`, clic droit « Modifier une copie… ») : copie n'importe quel symbole (livré ou utilisateur) sous un identifiant `user.…` libre. Un symbole livré n'est jamais modifié ni remplacé.
- **Modifier le symbole utilisateur** (`symbol.editor.edit`, clic droit « Modifier… ») : uniquement pour un symbole `user.…`.
- **Outils** : sélection, ligne, polyligne (double-clic, clic droit ou Entrée pour terminer), rectangle, cercle, arc (centre, départ, fin dans le sens horaire), texte, broche, point d'insertion. Grille affichée au pas de 1 mm (5 mm accentué), aimantation au choix 0,5 / 1 / 2,5 / 5 mm, molette = zoom, bouton du milieu ou Espace + glisser = panoramique, « Cadrer » = tout voir. L'origine (point d'insertion) est la croix bleue.
- **Broches** : toujours posées sur la grille de raccordement de 5 mm (une sélection contenant une broche se déplace par pas de 5 mm). Identifiant, libellé de borne (A1, 13…), position et type se règlent dans l'onglet **Propriétés**.
- **Propriétés** : coordonnées, rayon, angles, texte, hauteur, remplissage et épaisseur de la primitive sélectionnée ; une saisie invalide est refusée.
- **Métadonnées** : identifiant (`user.…`, unique), nom français et anglais, catégorie, norme, type (bobine, contact NO, NF, inverseur, contact de puissance… : pilote le tableau de contacts sous bobine), lettre de repère, famille d'appareil, symboles associés (informatif), mots-clés, point d'insertion.
- **Raccourcis de l'éditeur** (propres à sa fenêtre, mêmes sens que dans le folio) : Ctrl+Z / Ctrl+Y annuler / rétablir, Ctrl+C / Ctrl+X / Ctrl+V, Ctrl+A tout sélectionner, Suppr, R rotation de 90°, M miroir, Échap (abandon du tracé puis outil de sélection), Ctrl+S enregistrer, Ctrl+0 cadrer.
- **Anomalies** : liste mise à jour à chaque modification (broche hors grille de 5 mm, broche en double, primitive vide, symbole trop grand, identifiant invalide ou déjà pris, nombre de broches du rôle…). Un clic sélectionne l'élément fautif. **Enregistrer** est refusé tant qu'il reste une erreur ; une broche héritée d'un symbole livré sur la grille de 2,5 mm n'est qu'un avertissement tant qu'elle ne bouge pas.
- **Aperçu** : le repère (« -K1 ») et les numéros de bornes sont placés automatiquement par LammeCAD, comme sur le folio ; la case « Aperçu repère et bornes » les montre.
- **Symbole déjà utilisé dans le projet ouvert** : à l'enregistrement, chaque broche raccordée (fil, borne, âme de câble, voie d'automate) doit rester ; si elle disparaît, ou si elle bouge alors qu'un fil y aboutit, l'enregistrement est **refusé** avec la liste des fils concernés. Sinon LammeCAD demande s'il faut mettre à jour les occurrences (toutes suivent l'identifiant du symbole).
- **Bibliothèque utilisateur** : `%APPDATA%\LammeCAD\symbols` (un fichier `.vsym` par symbole, écriture atomique). Le symbole apparaît aussitôt dans la bibliothèque (vignette) et dans la recherche rapide (S).
- **Importer des symboles** (`symbol.user.import`) : un `.vsym` ou un lot `.json` (`lammecad-symbols/1`, 1 000 symboles au plus). Les fichiers sont contrôlés en entier ; un identifiant déjà présent refuse tout le lot.
- **Exporter des symboles** (`symbol.user.export`) : le symbole utilisateur sélectionné (`.vsym`) ou tous (`.json`). **Supprimer le symbole utilisateur** (`symbol.user.delete`) : refusé s'il est utilisé dans le projet ouvert.
- **Position du repère et des numéros de bornes** : dans les métadonnées, « Position du repère » (x;y, en mm dans le repère du symbole) fixe le point bas-droite du repère ; dans les propriétés d'une borne, « Position du numéro » fixe le point bas-gauche de son numéro. Vide : placement automatique. L'aperçu de l'éditeur, l'écran, l'impression, le PDF et le DXF utilisent la même position, déplacée, tournée et miroitée avec le symbole. Renommer une borne garde la position de son numéro.

## Limites

- La désignation n'est pas affichée sur le symbole.
- Les symboles associés et la famille d'appareil sont enregistrés mais pas encore exploités par le tableau de contacts.
- Les symboles utilisateur utilisés sont **enregistrés dans le projet** à chaque enregistrement : le projet s'ouvre à l'identique sur un autre poste. Sa version fait foi pour ce projet ; si votre bibliothèque locale en a une autre, elle n'est pas utilisée et la différence est signalée dans le journal à l'ouverture. Un projet contenant des symboles embarqués ne s'ouvre pas avec une version de LammeCAD antérieure à cette fonction. « Enregistrer une copie » et la copie de récupération n'embarquent que les symboles déjà présents dans le projet.
- Les symboles n'ont pas fait l'objet d'une relecture normative par un électricien. Vérifier chaque symbole avant usage réel.
