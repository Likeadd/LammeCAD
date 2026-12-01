# Installer LammeCAD

LammeCAD fonctionne sous Windows 64 bits. Aucun runtime .NET n'est à installer : il est inclus.

## Installateur (recommandé)

1. Lancez `LammeCAD-<version>-setup.exe`. L'installation se fait **pour l'utilisateur courant**, sans droits administrateur (dossier `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Choisissez la langue (français ou anglais) puis validez.
3. LammeCAD apparaît dans le menu Démarrer ; un raccourci bureau est proposé.

Les fichiers `.vcad` (projets), `.vlib` (bibliothèques) et `.vtb` (cartouches) sont associés à LammeCAD avec son icône. Double-cliquer sur un `.vcad` l'ouvre ; sur un `.vlib`, ouvre cette base d'articles à la place de la base courante (comme « Ouvrir une base d'articles ») ; sur un `.vtb`, importe le cartouche dans le nouveau projet (comme « Importer un cartouche »). Un fichier invalide ou introuvable affiche un message « Impossible d'ouvrir… » ou « Impossible d'importer… » avec le motif, sans rien modifier. Chaque double-clic lance une nouvelle fenêtre LammeCAD.

## Version portable

Décompressez `LammeCAD-<version>-win-x64-portable.zip` où vous voulez et lancez `LammeCAD.exe`. Le sous-dossier `cli` contient la ligne de commande lammecad.exe (voir [Ligne de commande](cli.md)).

## Avertissement Windows SmartScreen

Les paquets actuels ne sont **pas signés** : Windows peut afficher « Windows a protégé votre ordinateur ». Choisissez « Informations complémentaires » puis « Exécuter quand même » si vous avez obtenu le paquet auprès d'une source de confiance.

## Désinstallation

Paramètres Windows, Applications, LammeCAD, Désinstaller. Les associations de fichiers sont retirées ; vos projets et vos réglages (`%LOCALAPPDATA%\LammeCAD`) ne sont jamais supprimés.
