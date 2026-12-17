# Rapports et catalogue d'articles

## Rapports

- **Nomenclature** (`report.bom`, partiel) : regroupement, totaux, comparaison avant/après (`report.bom.compare`). Un prix inconnu reste vide.
- **Modèles de rapport** (`report.run`, partiel) : 16 modèles, dont câbles, bornes, E/S, fils et folios.
- **Listes de câblage et d'achat** (`report.run`) : liste d'achat chiffrée par fournisseur, câbles par localisation, types de câble avec longueur totale, carnet de filerie (un fil par ligne, tenant et aboutissant, trié par numéro de fil) et étiquettes de repérage de fil (une étiquette à chaque bout).
- **Définitions de rapport** (`report.definition.load`, partiel) : format `lammecad-report/1`. Pour en créer une sans écrire de JSON : **Créer un rapport personnalisé** (`report.custom.create`). Choisissez le titre et les données (composants, fils, câbles, bornes, E/S, nomenclature…), puis les colonnes (identifiants séparés par des virgules, préremplis avec tous les champs ; « attr.nom » pour un attribut), le tri, le regroupement et les totaux (somme des colonnes numériques). Le rapport s'ouvre aussitôt dans la fenêtre Rapports et peut être enregistré dans un fichier pour être rechargé dans un autre projet.
- **Insérer un rapport en folios** (`report.insert`, partiel) : un avertissement signale que le texte ajouté à la main sur un folio généré est supprimé à la régénération.
- **Exporter** (`report.export`) : Excel (`.xlsx`, fait) et CSV (fait). Les cellules sont protégées contre l'injection de formules.

## Folios de fin de dossier

Pour un dossier complet (page de garde, sommaire, classement par section, numérotation 1 à n, signets PDF hiérarchiques), voir [Dossier électrique complet](dossier.md) : `report.dossier.generate`.

Espace « Rapports » du rail (tuiles « Fin de dossier » et « Mettre à jour ») et menu Rapports.

- **Générer les folios de fin de dossier** (`report.endfolios.generate`) : choisir les types, l'emplacement (en fin de projet, ou après le folio dont on donne le numéro) et le format (A3 paysage par défaut, A4, A2). Les folios portent le cadre et le cartouche du projet.
  - **Liste des folios** : numéro, désignation, type, révision de tous les folios, folios générés compris.
  - **Plan de bornier** : un par bornier, au pas de 6 mm (60 bornes par folio A3). Réglette (une boîte par niveau, numéros, « RES. » des réserves, ponts reliés par des points avec renvoi de page). Au-dessus (amont) et en dessous (aval), quatre bandes à partir de la réglette : n° de fil, âme (n° et couleur), câble (accolade : repère, type, section) et renvoi (cible avec son emplacement « /folio.colonne », texte vertical de 2,5 mm ; un repère inconnu s'écrit « — »).
  - **Nomenclature** : une ligne par article (repères complets sur plusieurs lignes, folio, désignation, référence, fabricant, quantité), d'après la base d'articles.
  - **Liste des câbles** : repère, type/section, nombre d'âmes, longueur si connue, origine, destination.
  - **Repères de fils** : numéro de fil, origine (extrémité la plus en amont du schéma : folio, colonne, rangée), destination, section/couleur, câble/âme, folio ; « — » quand le fil n'est pas raccordé.
- Les tableaux sont répartis sur autant de folios que nécessaire ; l'en-tête est répété sur chaque folio.
- **Mettre à jour les folios générés** (`report.endfolios.update`) : régénère les folios déjà générés sans les dupliquer (pages ajoutées ou retirées, nouveaux borniers, numéros de folios renumérotés). Une génération ou une mise à jour est **une seule étape d'annulation** ; aucune écriture si tout est déjà à jour.
- Les folios générés sont repérés dans l'explorateur par l'icône d'engrenage. Ils s'exportent en PDF et s'impriment comme les autres folios ; leur contenu n'est pas compté dans les rapports.
- **Un folio généré n'est jamais écrasé s'il a été modifié à la main** (contenu ajouté, déplacé ou supprimé) : l'opération est refusée et les folios concernés sont listés. On peut alors **détacher** le groupe : ses folios deviennent des folios dessinés ordinaires (conservés tels quels) et de nouveaux folios sont générés.
- Numérotation : **les folios dessinés ne sont jamais renumérotés** (les repères et numéros de fils `{F}` et les renvois restent justes). Les folios générés prennent des numéros libres : dans le trou qui suit le folio choisi s'il est assez grand, sinon en fin de projet (un message le signale). À la mise à jour, chaque page garde son numéro ; les pages ajoutées prennent les numéros libres suivants. Le format (A3, A4, A2) choisi à la génération est conservé à la mise à jour.
- Limites : les niveaux d'une même borne partagent ses raccordements (au plus deux cibles par borne, puis « +n ») ; la liste des folios est un tableau simple sans colonnes de révisions A/B/C ; un pont qui change de page n'a qu'un renvoi de page ; aucune barre de progression (environ 1,5 s pour 2 000 fils). Détacher un groupe modifié : le folio et son contenu gardent leurs identifiants, le contenu généré passe sur le calque « 0 », un nouveau groupe est généré. Le contenu des folios générés n'est pas touché par « Rechercher et remplacer ». Aucune relecture normative ; mise en page vérifiée par rendu raster, pas à l'écran.

## Explorateur de données

- **Explorateur de données** (`window.data.explorer`, fait) : listes, recherche, tri, double-clic pour ouvrir, modification en masse avec aperçu.
- **Aller à un élément** (`window.goto`, Ctrl+G, fait) : par numéro de folio ou par élément.
- **Aller à l'élément lié** (`window.goto.related`, Ctrl+Maj+G) : depuis un symbole, une borne, un bornier, un câble ou un élément d'implantation, ouvre l'autre vue du même objet (schéma, bornier, implantation) ; choix dans une liste s'il y en a plusieurs.

## Catalogue d'articles

- Le catalogue est un fichier `.vlib`. Il contient 342 articles **fictifs** (préfixe `DEMO-`) fournis à titre d'exemple. Ils ne sont pas des références réelles de fabricant.
- **Mettre à jour la bibliothèque** (`library.update`, partiel) : met à jour les références du projet depuis le catalogue, après aperçu ; un plan périmé est refusé. La bibliothèque de symboles n'est pas concernée.
- **Importer un catalogue fabricant (BMEcat)** (`catalog.import.bmecat`) : lit un fichier BMEcat 1.2 ou 2005 (ETIM compris) en flux, sans DTD ni entité externe, taille bornée. Choisir la règle de fusion : *ajouter seulement*, *mettre à jour* (ajoute et fusionne, en gardant symboles, canaux, prix et implantation locaux) ou *remplacer* (écrase en entier). « Analyser » affiche le rapport (ajoutés, mis à jour, inchangés, ignorés avec la raison, avertissements). Les articles importés portent `Statut = À VALIDER` et la classe ETIM, les caractéristiques (nom, valeur, unité) et la fiche technique http(s). Le **prix** (`ARTICLE_PRICE` / `PRODUCT_PRICE`, type `net_customer`, sinon `net_list`, `gros_list`, `nrp` ; palier sans borne inférieure ou ≤ 1) est divisé par la quantité de base `PRICE_QUANTITY` ; un prix dans une autre devise que celle du catalogue est **ignoré** (jamais converti), et sans devise de catalogue la devise lue est signalée au rapport. Le **poids** et les **dimensions** (`ARTICLE_LOGISTIC_DETAILS` : `WEIGHT`, `WIDTH`, `HEIGHT`, `DEPTH` ; mètres et kilogrammes selon BMEcat, attribut `unit` facultatif : mm, cm, m, in ; g, kg, t, lb) sont convertis en mm et kg ; les dimensions ne sont retenues que si les trois cotes sont valides (`LENGTH` n'est jamais attribuée à une autre cote). Toute valeur illisible ou hors bornes est ignorée avec un avertissement : rien n'est inventé. La famille vient de la table `assets/etim/etim-classes-familles.json` (**livrée vide, à compléter et à valider** ; une classe absente de la table laisse la famille vide).
- L'import est une **version du catalogue** : fichier sauvegardé avant écriture, réversible par « Revenir à une version du catalogue » (pas par Ctrl+Z).
- **Import CSV/Excel** : toute colonne peut devenir une caractéristique libre (choix « Attribut:… » dans l'assistant) ; colonne « Articles associés » au format `[n*]RÉF; …`.
- **Articles associés** : articles *suggérés* (ex. contacteur → bloc auxiliaire), distincts des accessoires comptés d'office. Ils figurent dans la fiche de l'article (fenêtre du catalogue) et dans la carte de propriétés ; à l'affectation d'un article, LammeCAD propose de les ajouter à la référence du composant (donc à la nomenclature), dans la même étape d'annulation.
- Les écritures du catalogue ne passent pas par l'historique d'annulation du projet.

### Choisir le matériel

- **Double-clic sur un symbole** (outil Sélection) ou Alt+Entrée : fenêtre « Propriétés du composant ». On y modifie le nom (repère), les références et leurs quantités, le code fonction, la fonction et l'emplacement. « Enregistrer » écrit tout en une seule étape d'annulation. Double-clic sur un autre objet : l'inspecteur s'ouvre.
- **Ajouter…** (à côté des références), ou **Choisir le matériel** (`component.article.choose`, carte de propriétés, clic droit, module Composants) : fenêtre de choix.
  - En haut : taper une référence ou des mots-clés. Une référence absente du catalogue peut être utilisée telle quelle.
  - À gauche : catégories (disjoncteurs, disjoncteurs moteur, relais, contacteurs, variateurs, bornes, câbles, goulottes, coffrets…) avec leur nombre de matériels. La catégorie et le nombre de pôles viennent du symbole sélectionné quand ils sont connus.
  - Au centre : critères propres à la catégorie (pôles, calibre, courbe, tension de bobine, section, dimensions…). Seules les valeurs compatibles avec les autres choix sont proposées.
  - Un matériel dont une caractéristique est inconnue n'apparaît plus dès que ce critère est choisi.
- **Catalogue livré** : environ 10 300 références WAGO, Doepke et Fibox relevées sur le web, **À VALIDER** avant usage réel, plus la base de départ (Schneider, Siemens, ABB, Legrand…). Elles sont ajoutées une seule fois à la base articles.vlib ; un article existant n'est jamais modifié et un article supprimé ne revient pas. `catalog.starter` ajoute à nouveau les références manquantes.
- Aucune goulotte n'est livrée, et les seuls câbles sont des cordons préfabriqués : importer le catalogue officiel du fabricant (`catalog.import.bmecat`, Excel ou CSV).

### Connectivité de l'article

- Chaque canal d'un article peut porter les repères de bornes du matériel (A1, A2 ; 13, 14, 23, 24 pour deux contacts) et un canal peut être marqué maître.
- **Insérer par article** (`article.insert`) : pose d'un clic le symbole maître de l'article choisi, repéré, avec l'article et ses repères de broches.
- **Contrôler les repères de broches** (`article.pins.check`, aussi dans la vérification du projet, règle « repères de broches ») et **Appliquer les repères de l'article** (`article.pins.apply`, une étape d'annulation).

## Limites

- Création d'un rapport personnalisé (`report.custom.create`) non disponible.
- Édition visuelle des colonnes de la nomenclature non disponible.
- Une carte d'E/S ne peut pas porter d'article.
- Les fenêtres des rapports n'ont pas été vérifiées à l'écran.
