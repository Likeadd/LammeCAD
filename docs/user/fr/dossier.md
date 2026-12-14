# Dossier électrique complet

Un dossier regroupe, dans l'ordre : **page de garde, sommaire, schémas, borniers, câbles et fils, implantation, nomenclature**. LammeCAD gère les folios (créer, numéroter, ranger par section) et produit automatiquement la garde, le sommaire et les folios de fin ; l'export PDF reprend l'arborescence.

## Gérer les folios

Commandes du menu Insertion et Édition, et du menu contextuel d'un folio dans l'explorateur de projet. Chacune est **une seule étape d'annulation**.

- **Nouveau folio** (`folio.add`) : une fenêtre propose le type — folios de dessin (schéma multifilaire, unifilaire, synoptique, implantation, automate, fluide, autre) ou folios générés (page de garde, liste des folios, nomenclature, plan de bornes, liste des câbles, liste des fils) — puis le nom et la position (à la fin ou après le folio actif).
- **Insérer un folio avant / après** (`folio.insert.before`, `folio.insert.after`) : insère à côté du folio courant. Le numéro voisin est pris s'il est libre ; sinon les folios suivants sont décalés de 1. Le nouveau folio reste dans la section explicite de son voisin.
- **Dupliquer le folio** (`folio.duplicate`) : copie format, cartouche, section et contenu juste après le folio. Les équipements copiés sont de nouveaux équipements (repères recalculés en cas de conflit, comme au collage). Un folio **généré** (dossier, tableaux) ne se duplique pas : il se régénère.
- **Monter / Descendre le folio** (`folio.move.up`, `folio.move.down`) : échange le folio avec son voisin ; les numéros libres (trous) sont conservés.
- **Glisser-déposer dans l'explorateur** : glisser un folio sur un autre folio le place à cet endroit (après la cible en descendant, avant en montant) **et le range dans la section de la cible** ; le glisser sur le nom d'une section le met **en fin de cette section**. Même logique de numéros que monter / descendre (les numéros restent ceux des positions ; en mode automatique, renumérotation immédiate), **une seule étape d'annulation**. Un dépôt qui ne change ni la place ni la section n'écrit rien.
- **Supprimer le folio** (`folio.delete`) : supprime le folio et son contenu (jamais le dernier folio du projet).
- **Renuméroter les folios** (`folio.renumber`) : numéros de 1 à n dans l'ordre actuel.

## Numérotation

Le **numéro** d'un folio est un entier (il sert à l'ordre, aux renvois et à l'impression). Le **numéro affiché** (cartouche, explorateur, sommaire, signets PDF) en est dérivé :

- **Préfixe et chiffres** : dans Paramètres du projet (`file.project.properties`), « Préfixe de numérotation des folios » (ex. `E-`) et « Chiffres du numéro de folio » (0 à 4 : 2 donne 01, 02…). Le numéro 2 s'affiche « E-02 ».
- **À partir d'un folio** (`folio.renumber.from`) : donne son numéro au folio choisi, puis numérote les suivants avec le pas voulu (100, 110, 120…). Les folios précédents ne changent pas ; la numérotation automatique est alors coupée.
- **Indice** : `folio.number.set` ajoute un indice au numéro calculé (folio 2, indice « a » : « 2a »).
- **Numéro libre** : le même dialogue accepte un numéro affiché libre (« Annexe 1 ») qui remplace le numéro calculé.
- **Mode** : « libre » (défaut, comportement historique : les trous sont conservés, `folio.renumber` renumérote à la demande) ou « automatique » (insertion, duplication, déplacement et suppression renumérotent aussitôt de 1 à n dans la même étape d'annulation).

Le numéro affiché est repris **partout** : cartouche, explorateur, sommaire, signets PDF, rapport « Liste des folios » (colonne « N° » ; le numéro d'ordre reste disponible, colonne « N° d'ordre »), **pied de page d'impression**, **textes des renvois croisés** (sous la bobine, sous les contacts, tableaux de contacts, renvois de potentiel, rapports, listes d'E/S, plans de borniers) et liens PDF des renvois. « Aller à » accepte le numéro affiché (`E-02`, `2a`) et l'emplacement `/E-02.3`, ainsi que le numéro d'ordre (`2`, `/2.3`). Le **calcul** des renvois (folio et colonne de la case) ne change pas : seul le texte change. Avec la numérotation par défaut, les textes sont identiques à ceux d'avant.

Les numéros de fils et les repères ne dépendent pas du numéro affiché.

## Sections

La **section** d'un folio est : celle que vous lui donnez (`folio.section.set`), sinon celle de son type (garde, schémas, borniers, implantation, nomenclature), sinon celle de son groupe pour un folio généré (câbles et fils, sommaire…). Une section libre (« Puissance », « Commande ») se range parmi les schémas. Saisir un nom de section intégrée (« Borniers ») ou son nom libre ; vide rétablit la section automatique.

L'explorateur de projet regroupe les folios par section, dans l'ordre du dossier ; le sommaire a une colonne « Section ».

## Générer le dossier

Espace « Rapports » du rail (tuiles « Dossier complet » et « Mettre à jour le dossier ») et menu Rapports.

- **Générer le dossier** (`report.dossier.generate`) : choisir les folios de fin voulus (plans de borniers, nomenclature, liste des câbles, repères de fils) et le format. La **page de garde** et le **sommaire** sont toujours produits. Une confirmation rappelle que **tous** les folios sont classés par section et renumérotés de 1 à n. Les folios d'implantation et les schémas existants sont repris dans le sommaire. Le tout est **une seule étape d'annulation**.
- **Trier les folios de chaque section par numéro affiché** (option du formulaire, « Non » par défaut) : avant la numérotation 1 à n, les folios dessinés d'une même section sont classés par numéro affiché en **ordre naturel** (2 avant 10, `E-2` avant `E-10`) ; les folios générés restent après. Le tri lit le numéro affiché **avant** la renumérotation : un numéro dérivé de l'ordre (sans numéro libre) change à chaque renumérotation, donc relancer le tri peut réordonner un mélange de numéros libres et calculés ; avec des numéros libres, le résultat est stable.
- **Plan de bornier à étages** : une borne à plusieurs niveaux occupe une **colonne de 6 mm par étage** ; fils, âmes, câbles et cibles de chaque étage se lisent dans leur colonne, sous une ligne « Étage » qui donne le nom de l'étage. Un **pont qui change de page** est dessiné jusqu'au bord de la page (trait et renvoi `P1 → 2`), repris au bord de la page suivante (`← 1 P1`) et traversant les pages intermédiaires.
- **Mettre à jour le dossier** (`report.dossier.update`) : régénère les folios déjà générés (pages ajoutées ou retirées, nouveaux folios dessinés, nouveau client, nouvelle date), reclasse et renumérote. Aucune écriture si le dossier est à jour.
- **Page de garde** : nom du projet, client, affaire, adresse, auteur, date du jour de la génération, indice de révision courant (si le tableau de révisions n'est pas vide) et description du projet, d'après les propriétés du projet. Le **logo** est celui du cartouche (le cartouche « complet » en affiche un) ; la garde ne redessine pas de logo.
- **Nomenclature** : une ligne par article, regroupée par fabricant puis référence, avec repères complets, folios, désignation de la base d'articles, quantité (avec « m » pour les articles au mètre). Un article absent de la base est listé avec « (article inconnu) » ; rien n'est omis (équipements, bornes, câbles, automates, éléments d'implantation, accessoires). Un symbole sans article n'est pas du matériel et n'y figure pas.
- Comme tous les folios générés, la garde et les tableaux **ne sont jamais écrasés s'ils ont été modifiés à la main** : l'opération est refusée et les folios sont listés ; on peut les **détacher** (ils deviennent des folios ordinaires). Une garde détachée n'est plus mise à jour ; si une garde détachée (ou modifiée à la main) existe, « Générer le dossier » **demande** : *Oui* la remplace par une nouvelle garde générée (l'ancienne est supprimée avec son contenu), *Non* la garde et ne génère pas de nouvelle garde, *Annuler* n'écrit rien. Jamais de doublon silencieux.
- Le choix **« Trier les folios de chaque section par numéro affiché »** du formulaire est un **réglage du projet** (enregistré avec la génération, dans la même étape d'annulation) : « Mettre à jour le dossier » l'applique ensuite sans redemander.
- Pour ne générer que des folios de fin **sans** renuméroter les folios dessinés, utiliser les commandes de [fin de dossier](rapports-catalogue.md#folios-de-fin-de-dossier).

## Variantes

Une **variante** est une version d'une même armoire : 4 kW ou 7,5 kW, avec ou sans option. Toutes restent dans un seul projet.

- **Créer** : `variant.manage` (menu Révisions), puis Nouvelle variante. Dupliquer reprend les absences et le matériel d'une variante existante.
- **Présence** : clic droit sur un symbole, un fil ou un folio, puis `variant.assign`. Sans réglage, un élément est présent partout ; un folio absent emporte son contenu.
- **Matériel** : `variant.article` donne un autre matériel à l'équipement sélectionné, dans la variante active seulement. Le même repère garde son matériel commun ailleurs.
- **Choisir** : bouton « Variante : … » de la barre d'état, ou la fenêtre. Les éléments absents sont atténués sur les folios ; ils restent sélectionnables.
- **Ce qui suit la variante active** : impression, PDF, DXF, XML, listes, nomenclature, folios générés, contrôles d'armoire et vérification. Un même repère utilisé dans deux variantes différentes n'est pas un doublon.
- **Comparer** : la fenêtre montre les écarts de nomenclature entre deux variantes et les exporte.
- **Séparer** : `variant.extract` écrit une variante dans son propre projet.
- **Cartouche** : la variable `VARIANTE` affiche le nom de la variante active.

À savoir :

- Un élément dessiné, copié ou dupliqué est présent partout tant que sa présence n'est pas réglée.
- Les numéros de folio ne changent pas : une variante peut avoir des numéros manquants. La renumérotation générale des folios générés est alors suspendue.
- Après un changement de variante, mettez à jour les folios de listes générées (menu Rapports).
- L'explorateur, la recherche et le contenu des vues d'armoire à l'écran montrent toujours tout le projet.

## Export PDF

L'export PDF (`file.export.pdf`) avec l'option « signets » produit un plan **Section › folio** : un signet par section (page de garde, sommaire, schémas, sections libres, borniers, câbles et fils, implantation, nomenclature), dans l'ordre du dossier, et sous chacun les folios « 3 – Commande moteur » (numéro affiché et titre). Les liens de renvois croisés et l'option PDF/A restent disponibles.

Métadonnées du PDF : **titre** = nom du projet, **auteur** = auteur du projet, **sujet** = client – affaire.

## Limites

- Les colonnes « Folio » des autres rapports (fils, anomalies, renvois croisés) restent le numéro d'ordre entier (tri et filtres numériques).
- Un lien PDF de renvoi n'est reconnu que si le numéro affiché cité est celui d'un folio exporté ; deux folios de même numéro affiché mènent au premier.
- Le tri par numéro affiché ne concerne pas les folios générés, qui suivent les folios dessinés de leur section.
- Un plan de bornier à étages tient moins de bornes par page (6 mm × nombre d'étages par borne) ; au-delà de 4 étages, les niveaux suivants sont lus dans la 4e colonne.
