# Votre premier schéma

Cette page s'adresse à quelqu'un qui n'a jamais utilisé LammeCAD. À la fin, vous aurez un bouton qui commande un voyant, avec ses repères.

## La mise en route

À l'ouverture, le panneau **Mise en route** (`help.gettingstarted.toggle`) s'affiche à droite de la feuille. Il a quatre onglets :

- **Dessiner** : les étapes du premier schéma. Elles se cochent toutes seules.
- **L'écran** : cliquez une ligne, la zone est entourée dans la fenêtre.
- **Automatique** : ce que LammeCAD fait à votre place.
- **Réglages** : les paramètres utiles au début.

Cochez **Ne plus afficher à l'ouverture** quand vous n'en avez plus besoin. Pour le revoir : menu **Aide**, **Mise en route**. Le réglage se trouve aussi dans **Paramètres**, section **Général**.

## Affichage simple et projet d'exemple

Au premier lancement, LammeCAD ne montre que les commandes utiles pour débuter. **Tout afficher**, en bas du menu, les rend toutes ; **Affichage simple**, dans le menu **Affichage**, fait le chemin inverse (`view.simple.toggle`). Même en affichage simple, `Ctrl+K` trouve toutes les commandes.

Pour voir un dossier terminé, ouvrez le **Projet d'exemple** depuis l'écran d'accueil ou le menu **Fichier** (`file.sample`) : alimentation et sécurité, pompe, convoyeur, éclairage. Vous pouvez tout y modifier, rien n'est enregistré sans votre accord.

## Les mots à connaître

| Mot | Ce que c'est |
|---|---|
| Folio | Une feuille du dossier |
| Symbole | Le dessin d'un appareil : bouton, relais, moteur |
| Broche | Le bout d'un symbole, là où arrive un fil |
| Repère | Le nom de l'appareil : S1, K1, M1 |
| Bornier | La rangée de bornes qui relie l'armoire à l'extérieur |
| Cartouche | Le cadre en bas de la feuille : titre, client, date |

## Dessiner

1. Appuyez sur `S`, tapez « bouton », choisissez un symbole et cliquez sur la feuille (`symbol.insert`).
2. Posez un voyant en dessous, de la même façon. `Échap` arrête la pose.
3. Cliquez la broche du bas du bouton, puis la broche du haut du voyant : le fil se termine tout seul (`draw.wire`, touche `W`, pour choisir soi-même les coudes).
4. Appuyez sur `N` : chaque appareil reçoit son repère (`tag.auto`). Pour en changer un, cliquez l'appareil et modifiez **Repère** dans Propriétés.
5. Enregistrez avec `Ctrl+S` (`file.save`).

Une erreur ? `Ctrl+Z` annule autant de fois que nécessaire (`edit.undo`).

## Comment faire pour…

- **Tourner un symbole** : `R`. Le retourner : `M`.
- **Ajouter un folio** : menu **Insertion**, **Nouveau folio** (`folio.add`). Avec les phases déjà tracées : **Nouveau folio de puissance** (`folio.add.power`). Avec le 24 V et le 0 V : **Nouveau folio de commande** (`folio.add.control`).
- **Tracer trois phases d'un coup** : `Maj+W` (`draw.wire.multi`).
- **Ajouter le contact d'un relais** : sélectionnez la bobine, puis `Maj+C` (`contact.from.coil`).
- **Voir toute la feuille** : `Ctrl+0`. Zoomer : la molette.
- **Trouver une commande** : `Ctrl+K`, puis écrivez ce que vous cherchez.
- **Donner le schéma à quelqu'un** : menu **Fichier**, **Exporter en PDF** (`file.export.pdf`).

## Ce que LammeCAD fait pour vous

- **Numéroter les fils** : `Maj+N` (`wire.number.auto`). Les fils reliés entre eux ont le même numéro.
- **Chercher les erreurs** : `F6` (`check.conformity`). Un double-clic va au défaut.
- **Essayer le schéma** : `Ctrl+F6` (`sim.toggle`). Cliquez le bouton : le voyant s'allume.
- **Préparer l'armoire** : menu **Implantation**, **Générer l'implantation** (`layout.generate`).
- **Créer le dossier** : menu **Rapports**, **Générer le dossier** (`report.dossier.generate`).

Les contrôles et les calculs sont indicatifs. Faites valider un schéma réel par un électricien ou un bureau d'études.

## Pour aller plus loin

- [Dessin rapide](dessin-rapide.md)
- [Symboles](symboles.md)
- [Bornes, câbles et automates](bornes-cables-automates.md)
- [Raccourcis clavier](raccourcis.md)
