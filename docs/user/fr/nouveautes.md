# Nouveautés

## Prochaine version

- **Longueur de câble et chute de tension** : la section des câbles dessinés tient compte de leur longueur, dans le départ-moteur assisté et dans le schéma depuis une liste. Un câble moteur trop long est signalé dans les propositions.

## 0.5.0

- **Automatismes guidés par la référence** : départ-moteur assisté (`auto.motor.feeder`), schéma complet depuis la liste des moteurs, de l'éclairage, des prises et du chauffage (`auto.installation`), propositions corrigées en un clic (`auto.proposals`), contacts restants d'un appareil (`auto.device.complete`), données des références reportées sur le schéma (`auto.reference.sync`). Voir [Automatismes de dessin](automatismes.md).
- **Démarrage** : application publiée précompilée et paquet allégé des langues inutilisées.
- **Schémas types** : le départ par variateur a son contacteur de ligne et sa commande marche/arrêt ; les libellés des départs inverseur et étoile-triangle ne se chevauchent plus.

## 0.4.0

- **Fichiers DWG** : import d'un dessin (`file.import.dxf`) et export des folios (`file.export.dwg`), sans autre logiciel.
- **Atelier en ligne** : son fichier s'ouvre directement (`file.open.web`), avec le cartouche, les câbles et les sections des fils ; aucun compte n'est nécessaire.
- **Carte graphique** : dessin accéléré en essai, à activer dans Paramètres › Dessin.
- **Mise en route** : un panneau accompagne le premier schéma, montre les zones de l'écran, les automatismes et les réglages utiles ; il s'ouvre à chaque lancement jusqu'à « Ne plus afficher à l'ouverture » (`help.gettingstarted.toggle`). L'aide (`F1`) s'affiche dans une fenêtre de LammeCAD, avec recherche et une page [Votre premier schéma](premiers-pas.md).
- **Débuter plus simplement** : l'**affichage simple** réduit les menus, la barre et le rail à l'essentiel ; il est actif au tout premier lancement et **Tout afficher** rend toutes les commandes (`view.simple.toggle`). **Projet d'exemple** en quatre folios, à explorer sans risque (`file.sample`).
- **Schémas types** : six macros de départ de plus (inverseur, étoile-triangle, démarreur progressif, pompe de relevage, télérupteur, relais de sécurité). La simulation gère les télérupteurs, les relais bistables et la double temporisation.
- **Comme dans un logiciel de schéma pro** : pastilles d'erreur sur le folio pendant la vérification en continu (rouge erreur, orange avertissement) ; saut par renvoi contact ↔ bobine et entre renvois de folio, Ctrl+Maj+X (`tag.xref.goto`, une bobine fait défiler ses contacts) ; tableur du projet (repères, fils, bornes, câbles), tri, filtre et modification en masse en une étape d'annulation (`window.data.table`).
- **Borniers** : ponts sur plusieurs rangs (gauche/droite), cavaliers convertis en ponts (`terminal.jumper.convert`), renumérotation à partir d'une borne (`terminal.renumber.from`), numérotation des étages (`terminal.levels.naming`), fils par côté (`terminal.capacity`), méthodes par racine (`terminal.method.edit`, `terminal.method.update`), configurations de folios de bornier (`terminal.genconfig`), pose d'une borne du bornier (`terminal.place`).
- **Articles** : repères de broches par canal, contrôle et application (`article.pins.check`, `article.pins.apply`), insertion par article (`article.insert`).
- **Repérage** : ordre des aspects IEC 81346 (`tag.aspects.settings`), sélecteur de fonction ou de localisation en arbre (`tag.aspect.pick`), vue par aspect (`tag.aspect.view`).
- **Macros** : familles de variantes, filtres et points d'option (`macro.smart.edit`, `macro.filter`, `macro.variant`, `macro.option.fill`) ; génération d'un projet depuis une description XML avec options (`project.recipe.run`).
- **Export** : sélection vers Excel (`file.export.selection`) et configurations d'export nommées (`file.export.config.save`, `file.export.config.run`).
- **Implantation** : génération automatique (`layout.generate`), cotes du matériel (`layout.dimension.auto`), goulottes dimensionnées d'après les fils, besoin de ventilation ou de climatisation dans le bilan thermique.
- **Automates** : châssis d'extension, bornes communes sur les folios de cartes, cartes en nomenclature, liaison d'un symbole à une voie (`plc.symbol.link`), références croisées des E/S (`plc.io.cross.reference`), comparaison avec une table de symboles du programme (`plc.program.link`).
- **Symboles** : position du repère et des numéros de bornes réglables dans l'éditeur.
- **Rapports** : création d'un rapport personnalisé par formulaire (`report.custom.create`).
- **Borniers** : vue schéma d'un bornier (`terminal.diagram.view`).
- **Vérification** : réparation des liens vers un symbole ou un fil disparu (`project.repair`).
- **Aide** : journal d'événements (`help.log.open`), recherche dans l'aide (`help.search`), didacticiel guidé (`help.tutorial.start`), signaler un problème (`help.report.issue`).
- **Affichage et réglages** : barre d'outils masquable (`view.toolbar.toggle`), rafraîchissement (`view.refresh`), unités d'affichage mm ou pouces (`env.units.set`), norme de dessin du projet (`env.standards.set`).
- **Catalogue de matériel** : aucun article de fabricant n'est plus livré, la base de départ est vide ; importez le fichier officiel du fabricant (BMEcat, Excel, CSV). Vos bases existantes ne changent pas. **Aide** : licences complètes des composants tiers (`help.license.thirdparty`).

## 0.2.1

- Boîtes de message et composants tiers dans la langue de l'interface.

## 0.2.0

- Recherche et installation des mises à jour depuis les versions publiées (`help.update.check`).
