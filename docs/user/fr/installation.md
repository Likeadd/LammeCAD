# Installer LammeCAD

LammeCAD fonctionne sous Windows 64 bits. Aucun runtime .NET n'est à installer : il est inclus.

## Installateur (recommandé)

1. Lancez `LammeCAD-<version>-setup.exe`. L'installation se fait **pour l'utilisateur courant**, sans droits administrateur (dossier `%LOCALAPPDATA%\Programs\LammeCAD`).
2. Choisissez la langue (français ou anglais) puis validez.
3. LammeCAD apparaît dans le menu Démarrer ; un raccourci bureau est proposé.

Les fichiers `.vcad` (projets), `.vlib` (bibliothèques) et `.vtb` (cartouches) sont associés à LammeCAD avec son icône. Double-cliquer sur un `.vcad` l'ouvre ; sur un `.vlib`, ouvre cette base d'articles à la place de la base courante (comme « Ouvrir une base d'articles ») ; sur un `.vtb`, importe le cartouche dans le nouveau projet (comme « Importer un cartouche »). Un fichier invalide ou introuvable affiche un message « Impossible d'ouvrir… » ou « Impossible d'importer… » avec le motif, sans rien modifier. Chaque double-clic lance une nouvelle fenêtre LammeCAD.

## Version portable

Décompressez `LammeCAD-<version>-win-x64-portable.zip` où vous voulez et lancez `LammeCAD.exe`. Le sous-dossier `cli` contient la ligne de commande lammecad.exe (voir [Ligne de commande](cli.md)).

## Mise à jour

Aide › **Rechercher une mise à jour…** (`help.update.check`, aussi dans Paramètres › Général) interroge les versions publiées sur GitHub (github.com/Likeadd/LammeCAD/releases). Si une version plus récente existe, LammeCAD affiche ses notes et propose de l'installer :

**Au démarrage**, LammeCAD cherche lui-même une nouvelle version (au plus une fois par jour, sans aucun message s'il est à jour ou hors ligne). Si une version plus récente est publiée, il propose : **Télécharger et installer maintenant** (l'application se ferme, se met à jour puis redémarre ; le projet non enregistré est d'abord proposé à l'enregistrement), **Plus tard** (reproposé au prochain démarrage) ou **Ignorer cette version** (plus proposée au démarrage ; la commande du menu Aide la propose toujours). La progression du téléchargement s'affiche dans le journal. Pour ne plus chercher au démarrage : Aide › Rechercher les mises à jour au démarrage (`help.update.auto`) ou Paramètres › Général.

1. le fichier adapté est téléchargé : l'installateur pour une version installée, le zip portable pour une version portable ;
2. sa taille et son empreinte SHA-256 sont comparées à celles publiées par GitHub ; au moindre écart, la mise à jour est annulée ;
3. LammeCAD propose d'enregistrer le projet, se ferme, applique la mise à jour puis redémarre.

Aucune désinstallation n'est nécessaire : l'installateur remplace l'installation existante dans le même dossier, et la version portable recopie les nouveaux fichiers par-dessus l'ancien dossier (vos fichiers ajoutés sont conservés). La version portable doit être dans un dossier modifiable. En cas d'échec, un message s'affiche et le journal « update.log » est écrit dans le dossier temporaire `LammeCAD-update`.

La recherche nécessite que les versions soient publiées dans un dépôt GitHub public : un dépôt privé répond « aucune version trouvée ».

## Avertissement Windows SmartScreen

Les paquets actuels ne sont **pas signés** : Windows peut afficher « Windows a protégé votre ordinateur ». Choisissez « Informations complémentaires » puis « Exécuter quand même » si vous avez obtenu le paquet auprès d'une source de confiance.

## Désinstallation

Paramètres Windows, Applications, LammeCAD, Désinstaller. Les associations de fichiers sont retirées ; vos projets et vos réglages (`%LOCALAPPDATA%\LammeCAD`) ne sont jamais supprimés.
