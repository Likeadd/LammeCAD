# Prise en main

## Projet

- **Au lancement**, la fenêtre s'ouvre en grand et l'écran d'accueil demande de créer ou d'ouvrir un projet. Un nouveau projet doit être enregistré sur l'ordinateur avant de commencer ; fermer l'écran d'accueil quitte LammeCAD. Un projet ouvert par double-clic passe outre cet écran ; une copie de récupération d'un projet jamais enregistré doit d'abord être enregistrée (refus : retour à l'écran d'accueil).
- **Taille de l'écran** : chaque fenêtre tient dans l'écran qui l'affiche (jamais plus grande, jamais en partie hors de l'écran) ; une fenêtre trop haute fait défiler son contenu. Sur un écran peu haut (moins de 700 points une fois l'échelle d'interface appliquée, par exemple 1366 × 768 à 125 % ou 1024 × 600), les panneaux empilés passent en onglets d'un même volet : Propriétés, Bibliothèque et Aperçu à droite, Explorateur, Historique et Calques à gauche. Une disposition enregistrée reste prioritaire.
- **Nouveau projet** (`file.new`, partiel) et **Ouvrir un projet** (`file.open`, partiel) : un projet est un fichier `.vcad` (base SQLite).
- **Enregistrer** (`file.save`) et **Enregistrer sous** (`file.save.as`) : écriture atomique (fichier temporaire puis remplacement), vérification de l'intégrité à l'ouverture.
- **Ouvrir en lecture seule** (`file.open.readonly`) : aucune modification possible (bandeau en haut, « (lecture seule) » dans le titre) ; navigation, recherche, export et impression restent possibles. Un projet déjà ouvert ailleurs est proposé en lecture seule ; un fichier en lecture seule sur le disque s'ouvre ainsi automatiquement. **Enregistrer** passe alors par **Enregistrer sous** : la copie enregistrée est modifiable, l'original n'est jamais écrasé.
- **Liste des projets récents** (partiel).
- Le projet ne peut pas encore être fermé par commande dédiée, ni enregistré automatiquement ou sauvegardé en secours (voir [Limites connues](limites.md)).

## Annuler et rétablir

- **Annuler** (`edit.undo`, Ctrl+Z) et **Rétablir** (`edit.redo`, Ctrl+Y, partiel).
- Chaque action de modification forme une étape d'annulation. L'annulation restaure exactement l'état précédent.
- L'historique d'annulation n'est pas conservé entre deux sessions.

## Affichage

- Zoom avant et arrière avec la molette de la souris (`view.zoom.in`, `view.zoom.out`, partiel).
- Ajuster à la feuille (`view.zoom.fit`, partiel).
- Déplacer la vue : clic molette maintenu (partiel).

## Langue et thème

- **Choisir la langue** (`env.language.set`) : français ou anglais. La langue est appliquée au **prochain démarrage**. L'anglais ne couvre que l'interface ; les messages de calcul, d'exceptions et d'exports restent en français.
- **Choisir le thème** (`view.theme.toggle`) : le bouton fait défiler clair, sombre, contraste élevé et système. Il n'existe pas encore de sélecteur direct.

## Où se trouvent les commandes

Les commandes sont regroupées par menus, dont « Rapports », « Catalogue d'articles », « Tableaux et circuits » et « Implantation ». Chaque commande a un identifiant de registre (ex. `power.balance`), indiqué entre parenthèses dans cette documentation.

## Dispositions de travail et panneaux

- **Disposition de travail** (`window.workspace.preset`, menu Fenêtre) : « Édition schématique », « Implantation armoire » (ouvre la fenêtre d'implantation), « Vérification » et « Câblage ». Les folios ouverts et le projet ne changent pas.
- **Dispositions personnelles** : `window.workspace.save`, `window.workspace.load`, `window.workspace.delete` ; `window.workspace.reset` rétablit la disposition par défaut. Les noms `schematic`, `layout`, `verification` et `wiring` sont réservés.
- **Afficher ou masquer un panneau** : `window.panel.explorer`, `window.panel.history`, `window.panel.layers`, `window.panel.results`, `window.panel.properties`, `window.panel.library`, `window.panel.preview` (menu Fenêtre).

## Interface épurée (rail et dock)

Au premier lancement, LammeCAD s'ouvre en interface **épurée** ; vos dispositions enregistrées ne sont pas modifiées. Le choix se fait dans Affichage › Interface (`view.interface.set`) : « Épuré » ou « Classique » (panneaux ancrés, deux rangées de domaines, barre d'état). Les dispositions « Édition schématique », « Implantation armoire », « Vérification » et « Câblage » reposent sur des panneaux ancrés et passent en habillage classique.

- **Barre supérieure** : projet et folio actifs (un clic renomme le folio, `folio.rename`), pastille d'enregistrement (verte : enregistré ; orange : modifié), recherche `tools.search` (Ctrl+K), annuler / rétablir, apparence, menu « ≡ » qui contient tous les menus.
- **Rail** (`window.space.toggle`) : Projet, Symboles, Bornes, Câbles, Automates, Implantation, Rapports, Contrôle. Un clic ouvre le panneau volant de l'espace, un second clic ou Échap le ferme. Les tuiles lancent des commandes existantes du registre.
- **Dock d'outils** : sélection, symbole, fil, câble, texte, repérage ; l'outil actif est surligné. Le bouton « + » ajoute ou retire toute commande du registre qui a une icône, un clic droit sur un bouton le déplace ou le retire ; `view.dock.reset` rétablit les outils par défaut.
- **Mini-barre contextuelle** près de la sélection, **carte de propriétés** en haut à droite (« Toutes les propriétés » ouvre l'inspecteur complet), **position, zoom et grille** en bas à gauche.
- **Options** (menu Affichage › Interface) : `view.dock.toggle`, `view.card.toggle`, `view.minibar.toggle`, `view.statusbar.toggle`, `view.rail.labels.toggle`. Tout reste accessible par Ctrl+K et par le menu « ≡ ».
