# Dossier électrique complet

Un dossier regroupe, dans l'ordre : **page de garde, sommaire, schémas, borniers, câbles et fils, implantation, nomenclature**. VoltCAD gère les folios (créer, numéroter, ranger par section) et produit automatiquement la garde, le sommaire et les folios de fin ; l'export PDF reprend l'arborescence.

## Gérer les folios

Commandes du menu Insertion et Édition, et du menu contextuel d'un folio dans l'explorateur de projet. Chacune est **une seule étape d'annulation**.

- **Nouveau folio** (`folio.add`) : ajoute un folio en fin de projet.
- **Insérer un folio avant / après** (`folio.insert.before`, `folio.insert.after`) : insère à côté du folio courant. Le numéro voisin est pris s'il est libre ; sinon les folios suivants sont décalés de 1. Le nouveau folio reste dans la section explicite de son voisin.
- **Dupliquer le folio** (`folio.duplicate`) : copie format, cartouche, section et contenu juste après le folio. Les équipements copiés sont de nouveaux équipements (repères recalculés en cas de conflit, comme au collage). Un folio **généré** (dossier, tableaux) ne se duplique pas : il se régénère.
- **Monter / Descendre le folio** (`folio.move.up`, `folio.move.down`) : échange le folio avec son voisin ; les numéros libres (trous) sont conservés. Le glisser-déposer dans l'arbre n'est pas disponible.
- **Supprimer le folio** (`folio.delete`) : supprime le folio et son contenu (jamais le dernier folio du projet).
- **Renuméroter les folios** (`folio.renumber`) : numéros de 1 à n dans l'ordre actuel.

## Numérotation

Le **numéro** d'un folio est un entier (il sert à l'ordre, aux renvois et à l'impression). Le **numéro affiché** (cartouche, explorateur, sommaire, signets PDF) en est dérivé :

- **Préfixe et chiffres** : dans Paramètres du projet (`file.project.properties`), « Préfixe de numérotation des folios » (ex. `E-`) et « Chiffres du numéro de folio » (0 à 4 : 2 donne 01, 02…). Le numéro 2 s'affiche « E-02 ».
- **Indice** : `folio.number.set` ajoute un indice au numéro calculé (folio 2, indice « a » : « 2a »).
- **Numéro libre** : le même dialogue accepte un numéro affiché libre (« Annexe 1 ») qui remplace le numéro calculé.
- **Mode** : « libre » (défaut, comportement historique : les trous sont conservés, `folio.renumber` renumérote à la demande) ou « automatique » (insertion, duplication, déplacement et suppression renumérotent aussitôt de 1 à n dans la même étape d'annulation).

Les numéros de fils, les repères et les renvois croisés utilisent toujours le numéro entier.

## Sections

La **section** d'un folio est : celle que vous lui donnez (`folio.section.set`), sinon celle de son type (garde, schémas, borniers, implantation, nomenclature), sinon celle de son groupe pour un folio généré (câbles et fils, sommaire…). Une section libre (« Puissance », « Commande ») se range parmi les schémas. Saisir un nom de section intégrée (« Borniers ») ou son nom libre ; vide rétablit la section automatique.

L'explorateur de projet regroupe les folios par section, dans l'ordre du dossier ; le sommaire a une colonne « Section ».

## Générer le dossier

Espace « Rapports » du rail (tuiles « Dossier complet » et « Mettre à jour le dossier ») et menu Rapports.

- **Générer le dossier** (`report.dossier.generate`) : choisir les folios de fin voulus (plans de borniers, nomenclature, liste des câbles, repères de fils) et le format. La **page de garde** et le **sommaire** sont toujours produits. Une confirmation rappelle que **tous** les folios sont classés par section et renumérotés de 1 à n. Les folios d'implantation et les schémas existants sont repris dans le sommaire. Le tout est **une seule étape d'annulation**.
- **Mettre à jour le dossier** (`report.dossier.update`) : régénère les folios déjà générés (pages ajoutées ou retirées, nouveaux folios dessinés, nouveau client, nouvelle date), reclasse et renumérote. Aucune écriture si le dossier est à jour.
- **Page de garde** : nom du projet, client, affaire, adresse, auteur, date du jour de la génération, indice de révision courant (si le tableau de révisions n'est pas vide) et description du projet, d'après les propriétés du projet. Le **logo** est celui du cartouche (le cartouche « complet » en affiche un) ; la garde ne redessine pas de logo.
- **Nomenclature** : une ligne par article, regroupée par fabricant puis référence, avec repères complets, folios, désignation de la base d'articles, quantité (avec « m » pour les articles au mètre). Un article absent de la base est listé avec « (article inconnu) » ; rien n'est omis (équipements, bornes, câbles, automates, éléments d'implantation, accessoires). Un symbole sans article n'est pas du matériel et n'y figure pas.
- Comme tous les folios générés, la garde et les tableaux **ne sont jamais écrasés s'ils ont été modifiés à la main** : l'opération est refusée et les folios sont listés ; on peut les **détacher** (ils deviennent des folios ordinaires). Une garde détachée n'est plus mise à jour ; « Générer le dossier » en recrée une.
- Pour ne générer que des folios de fin **sans** renuméroter les folios dessinés, utiliser les commandes de [fin de dossier](rapports-catalogue.md#folios-de-fin-de-dossier).

## Export PDF

L'export PDF (`file.export.pdf`) avec l'option « signets » produit un plan **Section › folio** : un signet par section (page de garde, sommaire, schémas, sections libres, borniers, câbles et fils, implantation, nomenclature), dans l'ordre du dossier, et sous chacun les folios « 3 – Commande moteur » (numéro affiché et titre). Les liens de renvois croisés et l'option PDF/A restent disponibles.

Métadonnées du PDF : **titre** = nom du projet, **auteur** = auteur du projet, **sujet** = client – affaire.

## Limites

- Le glisser-déposer des folios dans l'arbre n'existe pas (utiliser monter / descendre).
- La numérotation affichée n'est pas reprise par la liste des folios des rapports, les renvois, l'impression (pied de page) ni la recherche « Aller à » : ils gardent le numéro entier.
- La génération d'un dossier ne trie pas les folios d'une même section : l'ordre actuel est conservé (monter / descendre pour le changer).
