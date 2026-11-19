# Prise en main

## Projet

- **Nouveau projet** (`file.new`, partiel) et **Ouvrir un projet** (`file.open`, partiel) : un projet est un fichier `.vcad` (base SQLite).
- **Enregistrer** (`file.save`) et **Enregistrer sous** (`file.save.as`) : écriture atomique (fichier temporaire puis remplacement), vérification de l'intégrité à l'ouverture.
- **Liste des projets récents** (`file.recent.list`, partiel).
- Le projet ne peut pas encore être fermé par commande dédiée, ni enregistré automatiquement ou sauvegardé en secours (voir [Limites connues](limites.md)).

## Annuler et rétablir

- **Annuler** (`edit.undo`, Ctrl+Z) et **Rétablir** (`edit.redo`, Ctrl+Y, partiel).
- Chaque action de modification forme une étape d'annulation. L'annulation restaure exactement l'état précédent.
- L'historique d'annulation n'est pas conservé entre deux sessions.

## Affichage

- Zoom avant et arrière avec la molette de la souris (`view.zoom.in`, `view.zoom.out`, partiel).
- Ajuster à la feuille (`view.zoom.fit`, partiel).
- Déplacer la vue : clic molette maintenu (`view.pan`, partiel).

## Langue et thème

- **Choisir la langue** (`env.language.set`) : français ou anglais. La langue est appliquée au **prochain démarrage**. L'anglais ne couvre que l'interface ; les messages de calcul, d'exceptions et d'exports restent en français.
- **Choisir le thème** (`view.theme.toggle`) : le bouton fait défiler clair, sombre, contraste élevé et système. Il n'existe pas encore de sélecteur direct.

## Où se trouvent les commandes

Les commandes sont regroupées par menus, dont « Rapports », « Catalogue d'articles », « Tableaux et circuits » et « Implantation ». Chaque commande a un identifiant de registre (ex. `power.balance`), indiqué entre parenthèses dans cette documentation.
