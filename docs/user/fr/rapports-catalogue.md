# Rapports et catalogue d'articles

## Rapports

- **Nomenclature** (`report.bom`, partiel) : regroupement, totaux, comparaison avant/après (`report.bom.compare`). Un prix inconnu reste vide.
- **Modèles de rapport** (`report.run`, partiel) : 11 modèles, dont câbles, bornes, E/S, fils et folios.
- **Définitions de rapport** (`report.definition.load`, partiel) : format `voltcad-report/1`. La création graphique de définitions n'est pas disponible.
- **Insérer un rapport en folios** (`report.insert`, partiel) : un avertissement signale que le texte ajouté à la main sur un folio généré est supprimé à la régénération.
- **Exporter** (`report.export`) : Excel (`.xlsx`, fait) et CSV (fait). Les cellules sont protégées contre l'injection de formules.

## Folios de fin de dossier

Espace « Rapports » du rail (tuiles « Fin de dossier » et « Mettre à jour ») et menu Rapports.

- **Générer les folios de fin de dossier** (`report.endfolios.generate`) : choisir les types, l'emplacement (en fin de projet, ou après le folio dont on donne le numéro) et le format (A3 paysage par défaut, A4, A2). Les folios portent le cadre et le cartouche du projet.
  - **Liste des folios** : numéro, désignation, type, révision de tous les folios, folios générés compris.
  - **Plan de bornier** : un par bornier. Réglette de bornes (une boîte par niveau, numéros, « RES. » pour les réserves, ponts reliés par des points), raccordements amont (au-dessus) et aval (en dessous) en texte vertical : cible avec son emplacement « /folio.colonne », numéro de fil, câble/âme et couleur. Un bornier long est réparti sur plusieurs folios.
  - **Nomenclature matériel** : repères, folio, désignation, référence, fabricant, quantité, d'après la base d'articles.
  - **Liste des câbles** : repère, type/section, nombre d'âmes, longueur si connue, origine, destination.
  - **Tableau des repères de fils** : numéro de fil, origine, destination, section/couleur, câble/âme, folio.
- Les tableaux sont répartis sur autant de folios que nécessaire ; l'en-tête est répété sur chaque folio.
- **Mettre à jour les folios générés** (`report.endfolios.update`) : régénère les folios déjà générés sans les dupliquer (pages ajoutées ou retirées, nouveaux borniers, numéros de folios renumérotés). Une génération ou une mise à jour est **une seule étape d'annulation** ; aucune écriture si tout est déjà à jour.
- Les folios générés sont repérés dans l'explorateur par l'icône d'engrenage. Ils s'exportent en PDF et s'impriment comme les autres folios ; leur contenu n'est pas compté dans les rapports.
- **Un folio généré n'est jamais écrasé s'il a été modifié à la main** (contenu ajouté, déplacé ou supprimé) : l'opération est refusée et les folios concernés sont listés. On peut alors **détacher** le groupe : ses folios deviennent des folios dessinés ordinaires (conservés tels quels) et de nouveaux folios sont générés.
- Numérotation : si les folios générés terminent le projet, les numéros des autres folios sont conservés ; sinon les folios sont renumérotés de 1 à n.
- Limites : les niveaux d'une même borne partagent ses raccordements (agrégés, au plus trois cibles puis « … (+n) ») ; l'origine et la destination d'un fil sont les deux premières extrémités (ordre alphabétique) trouvées dans les listes de raccordement ; la nomenclature est regroupée par article (pas une ligne par repère) ; la liste des folios est un tableau simple sans colonnes de révisions A/B/C. Aucune relecture normative ; mise en page vérifiée par rendu raster, pas à l'écran.

## Explorateur de données

- **Explorateur de données** (`window.data.explorer`, fait) : listes, recherche, tri, double-clic pour ouvrir, modification en masse avec aperçu.
- **Aller à un élément** (`window.goto`, Ctrl+G, fait) : par numéro de folio ou par élément.
- **Aller à l'élément lié** (`window.goto.related`, Ctrl+Maj+G) : depuis un symbole, une borne, un bornier, un câble ou un élément d'implantation, ouvre l'autre vue du même objet (schéma, bornier, implantation) ; choix dans une liste s'il y en a plusieurs.

## Catalogue d'articles

- Le catalogue est un fichier `.vlib`. Il contient 342 articles **fictifs** (préfixe `DEMO-`) fournis à titre d'exemple. Ils ne sont pas des références réelles de fabricant.
- **Mettre à jour la bibliothèque** (`library.update`, partiel) : met à jour les références du projet depuis le catalogue, après aperçu ; un plan périmé est refusé. La bibliothèque de symboles n'est pas concernée.
- Les écritures du catalogue ne passent pas par l'historique d'annulation du projet.

## Limites

- Création d'un rapport personnalisé (`report.custom.create`) non disponible.
- Édition visuelle des colonnes de la nomenclature non disponible.
- Une carte d'E/S ne peut pas porter d'article.
- Les fenêtres des rapports n'ont pas été vérifiées à l'écran.
