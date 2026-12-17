# Paramètres et raccourcis de dessin

## Fenêtre « Paramètres »

Ouverture : **Paramètres…** (`settings.open`, Ctrl+Virgule) ou menu ⚙ de la barre supérieure. La fenêtre reste ouverte pendant que vous travaillez : **chaque réglage est appliqué et enregistré à l'instant** (aucun bouton « Appliquer »). Le champ de recherche filtre les réglages de toutes les sections (casse et accents ignorés). Le bouton ↺ d'une ligne rétablit la valeur par défaut du réglage ; **Réinitialiser la section** rétablit toute la section visible. **Importer…** et **Exporter…** échangent un fichier JSON de paramètres (réglages et raccourcis) entre deux installations ; un fichier illisible ne change rien, les valeurs refusées sont ignorées une à une.

| Section | Réglages |
|---|---|
| Dessin | afficher la grille, accrochage à la grille, accrochage aux objets, règles graduées, pas de grille des nouveaux projets (mm), mode orthogonal, couleur des fils tracés (code IEC 60757), numérotation automatique des fils tracés, hauteur du texte saisi (mm), affichage des repères, numéros de fils, noms de broches, renvois, points de jonction et marqueurs de bornes non raccordées |
| Projet (nouveaux projets) | format de folio (A4 à A0), orientation, cartouche (standard ou étendu), règle de repérage, numérotation des fils, cadre des folios (bande de colonnes numérotées en haut, par défaut, ou colonnes et rangées sur les quatre côtés ; modifiable ensuite par `view.frame.style`, sans effet sur les colonnes ni les renvois), format des renvois (`/6.9`, `6-9` ou `6.9` ; modifiable ensuite par projet dans les réglages de repérage, les projets existants gardent `/6.9`) ; hauteurs des repères, des numéros de fil et des numéros de bornes (mm, de 1 à 10) **du projet ouvert**, appliquées à l'écran, à l'impression et aux exports, annulables par Ctrl+Z |
| Interface | habillage Épuré / Classique, dock d'outils, carte de propriétés, mini-barre, barre d'état, libellés du rail, langue (au prochain démarrage), lien vers la fenêtre **Apparence** (`appearance.open`), réinitialisation du dock |
| Fichiers | enregistrement automatique (activé, intervalle de 30 à 1 800 s), nombre de sauvegardes conservées par projet, dossier par défaut d'ouverture et d'enregistrement, base d'articles courante (ouvrir une base, charger la base de départ), dossier des bibliothèques de symboles (information) |
| Raccourcis | éditeur de raccourcis (voir ci-dessous) |

Les réglages de la section **Projet**, le pas de grille et la couleur de fil ne modifient pas les projets existants : le format, le pas de grille, le cartouche et les règles de repérage sont écrits dans chaque **nouveau** projet (propriétés du projet, modifiables ensuite) ; un projet neuf reste « non modifié ». La numérotation automatique d'un fil tracé est une opération d'annulation à part.

## Touches de dessin rapide

Ces touches sont actives quand le focus n'est ni dans un champ de texte ni dans une liste ou un arbre (où elles servent à la saisie et à la navigation). Les raccourcis à Ctrl restent actifs partout, sauf Ctrl+A, C, V, X, Y, Z et Ctrl+1 à 9 dans un champ de texte.

| Touche | Commande |
|---|---|
| W | Fil (`draw.wire`) |
| S | Symbole : recherche au curseur (`symbol.insert`), Entrée pose le symbole choisi |
| Maj+S | Insérer le dernier symbole (`symbol.last`) |
| Ctrl+1 à Ctrl+9 | Insérer le symbole récent n° 1 à 9 (`symbol.recent.1` à `symbol.recent.9`) |
| C | Nouveau câble (`cable.new`) |
| T | Texte (`draw.text`) |
| N | Repérer tout le projet (`tag.auto`) |
| B | Ajouter des bornes (`terminal.add`, nécessite un bornier) |
| Échap | Outil de sélection (`draw.select`) : annule l'outil en cours, puis vide la sélection |
| Entrée | Répéter la dernière commande (`edit.repeat`) : seulement sur un canevas vide (outil de sélection, rien de sélectionné) ; sinon Entrée valide l'outil en cours |
| R, Maj+R, M | Pivoter, pivoter en sens inverse, miroir : sur la sélection, ou sur le symbole en cours de placement |
| F8 | Mode orthogonal (`view.ortho.toggle`) pour Ligne et Polyligne ; les fils sont toujours orthogonaux |
| F7, F9 | Grille, accrochage à la grille |
| Z | Zoom sur la sélection (`view.zoom.selection`) ; sans sélection : zoom étendu |
| Ctrl+0 | Zoom étendu (`view.zoom.fit`) |
| Ctrl+D | Dupliquer, copie décalée de deux pas de grille (`edit.duplicate`) |
| Maj+F1 | Aide-mémoire imprimable (`help.shortcuts.sheet`) |

La barre espace maintenue sert toujours à déplacer la vue (avec le bouton gauche) ; elle n'est donc pas une commande. « Renvoi » n'a pas de touche : les renvois sont calculés, il n'existe pas d'outil de pose.

## Éditeur de raccourcis

Section **Raccourcis** des paramètres, ou **Configurer les raccourcis** (`env.shortcuts.config`) : liste recherchable de toutes les commandes (titre, menu, identifiant ou raccourci). Cliquez dans la case d'une commande puis appuyez sur la combinaison ; Retour arrière retire le raccourci, Échap abandonne. Si la touche appartient déjà à une autre commande, l'éditeur le dit et propose **Remplacer** (l'autre commande perd sa touche) ou **Annuler**. Les touches Échap (réservée à l'outil de sélection) et Alt+F4 ne sont pas affectables. ✕ retire le raccourci, ↺ rétablit celui d'origine, **Tout réinitialiser** rétablit tous les raccourcis. **Importer…** et **Exporter…** échangent un profil JSON ; les commandes inconnues, les raccourcis mal formés et les conflits sont ignorés et comptés. Le dock, les infobulles, les menus et l'aide-mémoire affichent toujours le raccourci réel.

Raccourcis par défaut : voir [Raccourcis clavier](raccourcis.md).

## Affichage, unités, norme et aide

- En interface classique, la **barre d'outils** se masque et se réaffiche par Affichage › Barre d'outils (`view.toolbar.toggle`) ; menus et recherche restent, le choix est mémorisé.
- **Rafraîchir l'affichage** (`view.refresh`, `F5`) recalcule potentiels et renvois et redessine les folios ouverts, sans rien écrire dans le projet.
- **Réglages généraux** (`env.settings.general`) et **Configurer les chemins** (`env.paths.config`) ouvrent les paramètres sur la section Général ou Fichiers.
- **Choisir les unités d'affichage** (`env.units.set`) : millimètres ou pouces pour les coordonnées du curseur et les longueurs du panneau Propriétés. Le projet, les cotes, les listes et les exports restent en millimètres.
- **Choisir la norme de dessin** (`env.standards.set`) : IEC, ANSI, JIC ou ISO. La base de symboles livrée de cette norme devient la seule base livrée active du projet ; vos bases personnelles restent actives et les symboles déjà posés sont conservés (copiés dans le projet). Une étape d'annulation.
- **Aide** : **Rechercher dans l'aide** (`help.search`, tous les mots dans une même section, accents ignorés ; la page choisie s'ouvre), **Nouveautés de la version** (`help.whats.new`), **Didacticiel : étape suivante** (`help.tutorial.start`, cinq étapes vérifiées sur votre projet : folio, symboles, fil, repères, bornier ; rien n'est modifié), **Signaler un problème** (`help.report.issue`, ouvre la page de ticket du dépôt préremplie avec la version, le système et la langue ; rien n'est envoyé sans vous), **Licences des composants tiers** (`help.license.thirdparty`, aussi par le bouton de la fenêtre « À propos » : ouvre THIRD-PARTY-NOTICES.txt).
- **Folios en mosaïque** (`window.tile`) place chaque folio ouvert dans son propre panneau, côte à côte ; **Regrouper les folios en onglets** (`window.cascade`) les remet dans un seul panneau. **Basculer vers un folio** (`window.switch.sheet`) ouvre le folio choisi dans la liste du projet.
